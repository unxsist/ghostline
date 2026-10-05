using System.Text.Json;
using Ghostline.Core;

namespace Ghostline.Sim;

/** Where content comes from: the repo's content/ on disk, or the Godot export's packed copy. */
public interface IContentSource
{
	string Read(string path);
	IEnumerable<string> List(string dir);
}

public sealed class DirectorySource(string root) : IContentSource
{
	public string Read(string path) => File.ReadAllText(Path.Combine(root, path));

	public IEnumerable<string> List(string dir) =>
		Directory.EnumerateFiles(Path.Combine(root, dir), "*.jsonc").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal);
}

/** A content problem, with the file it came from. */
public sealed class ContentException(string file, string message) : Exception($"{file}: {message}");

/** Reads content/ into a WorldDef, checking references as it goes. */
public static class ContentLoader
{
	public static WorldDef Load(IContentSource src)
	{
		var props = ReadProps(src);
		using var floorDoc = Doc(src, "floors/corp.jsonc");
		var fr = floorDoc.RootElement;
		var floor = new Floor(fr.GetProperty("map").EnumerateArray().Select(e => e.GetString()!).ToArray());

		var rooms = fr.GetProperty("rooms").EnumerateArray().Select((e, i) => new RoomDef(
			i, Str(e, "id"), Str(e, "name"), Str(e, "floor"), CellOf(e.GetProperty("seed")),
			e.TryGetProperty("allowed", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [])).ToArray();
		Wrap("floors/corp.jsonc", () => floor.FloodRooms(rooms));
		int Room(string file, string id)
		{
			var i = Array.FindIndex(rooms, r => r.Id == id);
			return i >= 0 ? i : throw new ContentException(file, $"unknown room '{id}'");
		}

		var doors = fr.GetProperty("doors").EnumerateArray().Select((e, i) => new DoorDef(
			i, Str(e, "id"), CellOf(e.GetProperty("at")), e.GetProperty("roles").EnumerateArray().Select(x => x.GetString()!).ToArray(), Str(e, "code"))).ToArray();
		foreach (var d in doors) Wrap("floors/corp.jsonc", () => floor.MarkDoor(d));
		var cameras = fr.GetProperty("cameras").EnumerateArray().Select((e, i) => new CameraDef(
			i, Str(e, "id"), CellOf(e.GetProperty("at")), Dirs.Parse(Str(e, "facing")))).ToArray();
		var placed = fr.GetProperty("props").EnumerateArray().Select((e, i) =>
		{
			var id = Str(e, "id");
			return new PropDef(i, props.TryGetValue(id, out var k) ? k : throw new ContentException("floors/corp.jsonc", $"unknown prop '{id}'"), CellOf(e.GetProperty("at")));
		}).ToArray();
		foreach (var p in placed) Wrap("floors/corp.jsonc", () => floor.StampProp(p));
		var lights = fr.GetProperty("lights").EnumerateArray().Select(e => new LightDef(
			CellOf(e.GetProperty("at")), Str(e, "color"), e.GetProperty("radius").GetInt32(),
			Bool(e, "shadows"), Bool(e, "flicker"))).ToArray();
		var op = fr.GetProperty("opening");
		var opening = new OpeningDef(CellOf(op.GetProperty("agent_spawn")), CellOf(op.GetProperty("agent_mark")),
			CellOf(op.GetProperty("shooter_spawn")), CellOf(op.GetProperty("shooter_mark")), CellOf(op.GetProperty("exit_up")));
		var termAt = fr.GetProperty("terminals").EnumerateArray().ToDictionary(e => Str(e, "id"), e => CellOf(e.GetProperty("at")));
		foreach (var (id, at) in termAt) Wrap("floors/corp.jsonc", () => floor.StampProp(new PropDef(-1, new PropKind("terminal", 1, 1, true, "work", false), at)));

		var facts = ReadFacts(src);
		string? Fact(string file, JsonElement e)
		{
			if (!e.TryGetProperty("fact", out var f) || f.ValueKind == JsonValueKind.Null) return null;
			var id = f.GetString()!;
			return Array.Exists(facts, x => x.Id == id) ? id : throw new ContentException(file, $"unknown fact '{id}'");
		}

		// Residents: one file each.
		var files = src.List("residents").ToArray();
		var ids = new List<string>();
		var docs = new List<(string File, JsonDocument Doc)>();
		foreach (var f in files)
		{
			var d = Doc(src, $"residents/{f}");
			docs.Add(($"residents/{f}", d));
			ids.Add(Str(d.RootElement, "id"));
		}
		var residents = new ResidentDef[docs.Count];
		for (var i = 0; i < docs.Count; i++)
		{
			var (file, d) = docs[i];
			var r = d.RootElement;
			var look = r.GetProperty("look");
			var schedule = r.GetProperty("schedule").EnumerateArray().Select(b =>
			{
				var act = ParseActivity(file, Str(b, "do"));
				var with = -1;
				if (b.TryGetProperty("with", out var w))
				{
					with = ids.IndexOf(w.GetString()!);
					if (with < 0) throw new ContentException(file, $"talk partner '{w.GetString()}' is not a resident");
				}
				// Patrol stops: a room id (anywhere in it) or a fixed cell [x, y] on open floor.
				var route = b.TryGetProperty("route", out var rt) ? rt.EnumerateArray().Select(x =>
				{
					if (x.ValueKind == JsonValueKind.String) return new RouteStop(Room(file, x.GetString()!), null);
					var at = CellOf(x);
					if (!floor.Open(at) || floor.RoomAt(at) < 0) throw new ContentException(file, $"patrol stop {at} is not open floor in a room");
					return new RouteStop(floor.RoomAt(at), at);
				}).ToArray() : [];
				return new BlockDef(Clock(file, Str(b, "at")), Room(file, Str(b, "room")), act, with, route);
			}).ToArray();
			for (var k = 1; k < schedule.Length; k++)
				if (schedule[k].AtSec <= schedule[k - 1].AtSec) throw new ContentException(file, $"schedule times must ascend (block {k})");
			var barks = r.GetProperty("barks");
			residents[i] = new ResidentDef(
				i, ids[i], Str(r, "name"), Str(r, "role"), Str(r, "title"), Bool(r, "implant", true), r.GetProperty("will").GetInt32(),
				Bool(r, "armed"),
				new LookDef(Int(look, "skin"), Int(look, "hair"), Int(look, "hair_color"), Int(look, "outfit"), Int(look, "accent"), Int(look, "build")),
				Room(file, Str(r, "start")), schedule,
				new BarkSet(Strs(barks, "idle"), Strs(barks, "gap"), Strs(barks, "suspicious"), Strs(barks, "deflect"), Strs(barks, "alarm")),
				r.TryGetProperty("thoughts", out var th) ? th.EnumerateArray().Select(t => new ThoughtDef(Str(t, "text"), Fact(file, t),
					t.TryGetProperty("after", out var af) ? Clock(file, af.GetString()!) : 0)).ToArray() : [],
				r.TryGetProperty("messages", out var ms) ? ms.EnumerateArray().Select(m => new MessageDef(Str(m, "from"), Str(m, "subject"), Str(m, "body"), Fact(file, m))).ToArray() : [],
				r.TryGetProperty("secret", out var s) ? s.GetString()! : "");
			d.Dispose();
		}

		using var termDoc = Doc(src, "terminals.jsonc");
		var terminals = termDoc.RootElement.GetProperty("terminals").EnumerateArray().Select((e, i) =>
		{
			var id = Str(e, "id");
			if (!termAt.TryGetValue(id, out var at)) throw new ContentException("terminals.jsonc", $"terminal '{id}' has no place in floors/corp.jsonc");
			return new TerminalDef(i, id, Room("terminals.jsonc", Str(e, "room")), at, Str(e, "title"), e.TryGetProperty("login", out var l) ? l.GetString()! : "",
				e.GetProperty("mails").EnumerateArray().Select(m => new MailDef(Str(m, "from"), Str(m, "to"), Str(m, "subject"), Str(m, "body"), Fact("terminals.jsonc", m))).ToArray());
		}).ToArray();

		using var aiDoc = Doc(src, "ai_lines.jsonc");
		var ai = aiDoc.RootElement.GetProperty("lines").EnumerateArray().Select(e => new AiLineDef(
			Str(e, "id"), Str(e, "trigger"), e.TryGetProperty("loop_min", out var a) ? a.GetInt32() : 1,
			e.TryGetProperty("loop_max", out var b) ? b.GetInt32() : 99, Str(e, "text"),
			e.TryGetProperty("band", out var c) ? c.GetString() : null)).ToArray();

		using var brDoc = Doc(src, "briefing.jsonc");
		var br = brDoc.RootElement;
		var demoEnd = br.GetProperty("demo_end");
		var briefing = new BriefingDef(Str(br.GetProperty("agent"), "name"), Str(br.GetProperty("agent"), "codename"),
			Str(br.GetProperty("handler"), "name"), Strs(br, "briefing"), Str(br, "last_words"), Strs(br, "death_card"),
			Str(demoEnd, "title"), Strs(demoEnd, "lines"), Strs(br, "loop_card"));

		using var nightDoc = Doc(src, "night.jsonc");
		var nr = nightDoc.RootElement;
		var night = new NightDef(Int(nr, "opening_real_seconds"), Int(nr, "night_real_seconds"), (ulong)nr.GetProperty("seed").GetInt64());

		foreach (var d in doors)
			if (!Array.Exists(facts, f => f.Id == d.Code)) throw new ContentException("floors/corp.jsonc", $"door {d.Id}: unknown code fact '{d.Code}'");

		return new WorldDef
		{
			Floor = floor, Rooms = rooms, Doors = doors, Cameras = cameras, Props = placed, Lights = lights, Opening = opening,
			Residents = residents, Terminals = terminals, Facts = facts, AiLines = ai, Briefing = briefing, Night = night,
		};
	}

	static Dictionary<string, PropKind> ReadProps(IContentSource src)
	{
		using var d = Doc(src, "props.jsonc");
		var dict = new Dictionary<string, PropKind>(StringComparer.Ordinal);
		foreach (var p in d.RootElement.EnumerateObject())
			dict[p.Name] = new PropKind(p.Name, Int(p.Value, "w"), Int(p.Value, "h"), Bool(p.Value, "blocks", true),
				p.Value.TryGetProperty("use", out var u) ? u.GetString() : null, Bool(p.Value, "wall"));
		return dict;
	}

	static FactDef[] ReadFacts(IContentSource src)
	{
		using var d = Doc(src, "facts.jsonc");
		return d.RootElement.GetProperty("facts").EnumerateArray().Select((e, i) => new FactDef(i, Str(e, "id"), Str(e, "text"),
			e.TryGetProperty("unlocks", out var u) ? u.GetString() : null, e.TryGetProperty("code", out var c) ? c.GetString() : null)).ToArray();
	}

	static JsonDocument Doc(IContentSource src, string path)
	{
		try { return Jsonc.Parse(src.Read(path)); }
		catch (JsonException e) { throw new ContentException(path, e.Message); }
		catch (IOException e) { throw new ContentException(path, e.Message); }
	}

	static void Wrap(string file, Action a)
	{
		try { a(); }
		catch (FormatException e) { throw new ContentException(file, e.Message); }
	}

	static Activity ParseActivity(string file, string s) => s switch
	{
		"work" => Activity.Work, "coffee" => Activity.Coffee, "smoke" => Activity.Smoke, "wander" => Activity.Wander,
		"clean" => Activity.Clean, "meeting" => Activity.Meeting, "talk" => Activity.Talk, "patrol" => Activity.Patrol,
		"guard" => Activity.Guard, "sleep" => Activity.Sleep, "leave" => Activity.Leave,
		_ => throw new ContentException(file, $"unknown activity '{s}'"),
	};

	/** "HH:MM" to game seconds after 22:00 (times after midnight wrap into the same night). */
	public static int Clock(string file, string hhmm)
	{
		var p = hhmm.Split(':');
		if (p.Length != 2 || !int.TryParse(p[0], out var h) || !int.TryParse(p[1], out var m)) throw new ContentException(file, $"bad time '{hhmm}'");
		var min = h * 60 + m - 22 * 60;
		if (min < 0) min += 24 * 60;
		if (min > 7 * 60) throw new ContentException(file, $"time '{hhmm}' is outside the night (22:00-05:00)");
		return min * 60;
	}

	static Cell CellOf(JsonElement e) => new(e[0].GetInt32(), e[1].GetInt32());
	static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetString() ?? "" : throw new FormatException($"missing '{k}'");
	static string[] Strs(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
	static int Int(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetInt32() : 0;
	static bool Bool(JsonElement e, string k, bool fallback = false) => e.TryGetProperty(k, out var v) ? v.GetBoolean() : fallback;
}
