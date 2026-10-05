using Ghostline.Core;
using Ghostline.Sim;

// `ghl`: GHOSTLINE's command line. Commands:
//   content validate <dir>         parse every content file and check the world compiles
//   sim run <dir> [--loop n]       run a whole night headless: where everyone is each hour, events, hash
return Cli.Run(args);

static class Cli
{
	public static int Run(string[] args)
	{
		if (args is ["content", "validate", var dir]) return ValidateContent(dir);
		if (args is ["sim", "run", var simDir, ..]) return SimRun(simDir, args.Contains("--loop") ? int.Parse(args[Array.IndexOf(args, "--loop") + 1]) : 1);
		Console.Error.WriteLine("usage: ghl content validate <dir> | sim run <dir> [--loop n]");
		return 2;
	}

	static int ValidateContent(string dir)
	{
		var bad = 0;
		foreach (var f in Directory.EnumerateFiles(dir, "*.jsonc", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
		{
			try { using var _ = Jsonc.Parse(File.ReadAllText(f)); }
			catch (System.Text.Json.JsonException e)
			{
				Console.Error.WriteLine($"{f}: {e.Message}");
				bad++;
			}
		}
		if (bad == 0 && File.Exists(Path.Combine(dir, "residents", "..", "terminals.jsonc")))
		{
			try
			{
				var w = ContentLoader.Load(new DirectorySource(dir));
				Console.WriteLine($"world: {w.Rooms.Length} rooms, {w.Residents.Length} residents, {w.Terminals.Length} terminals, {w.Facts.Length} facts, {w.AiLines.Length} AI lines");
			}
			catch (Exception e) when (e is ContentException or FormatException or KeyNotFoundException or InvalidOperationException)
			{
				Console.Error.WriteLine(e.Message);
				bad++;
			}
		}
		Console.WriteLine(bad == 0 ? "content OK" : $"{bad} problem(s)");
		return bad == 0 ? 0 : 1;
	}

	static int SimRun(string dir, int loop)
	{
		var world = ContentLoader.Load(new DirectorySource(dir));
		var meta = new Meta { Loop = loop };
		var night = Night.Start(world, meta);
		var counts = new Dictionary<EventKind, int>();
		var nextHour = 0;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		while (night.Phase != Phase.Ended)
		{
			foreach (var e in night.Step([])) counts[e.Kind] = counts.GetValueOrDefault(e.Kind) + 1;
			if (night.GameSeconds >= nextHour)
			{
				Console.WriteLine($"-- {night.Clock()}  alert {night.Alert} trace {night.Trace}");
				foreach (var a in night.Agents.Where(a => a.Kind == AgentKind.Resident))
				{
					var room = night.Floor.RoomAt(a.Cell);
					Console.WriteLine($"   {a.Def!.Id,-20} {a.Mode,-10} {(room >= 0 ? world.Rooms[room].Id : "-"),-12} {a.Act}");
				}
				nextHour += 3600;
			}
		}
		Console.WriteLine($"ended: {night.Ended} at {night.Clock()} after {night.Tick} ticks ({sw.ElapsedMilliseconds} ms), hash {night.Hash():x16}");
		Console.WriteLine("events: " + string.Join(", ", counts.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
		Console.WriteLine($"footage frames: {night.Footage.Count}");
		foreach (var p in night.Problems.Take(40)) Console.WriteLine($"problem: {p}");
		return night.Problems.Count == 0 ? 0 : 1;
	}
}
