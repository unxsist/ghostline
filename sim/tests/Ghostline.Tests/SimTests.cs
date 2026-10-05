using Ghostline.Core;
using Ghostline.Sim;

namespace Ghostline.Tests;

/** The night against the real content in content/: it loads, it repeats exactly, and its rules hold. */
public class SimTests
{
	static readonly Lazy<WorldDef> World = new(() => ContentLoader.Load(new DirectorySource(Repo.Content)));

	static Night Run(Meta meta, Func<Night, IReadOnlyList<Command>>? input = null, int maxTicks = int.MaxValue)
	{
		var n = Night.Start(World.Value, meta);
		while (n.Phase != Phase.Ended && n.Tick < maxTicks) n.Step(input?.Invoke(n) ?? []);
		return n;
	}

	[Fact]
	public void TheContentLoads()
	{
		var w = World.Value;
		Assert.Equal(15, w.Residents.Length);
		Assert.Contains(w.Terminals, t => t.Id == "term_security_cctv");
		foreach (var d in w.Doors) Assert.NotNull(w.Fact(d.Code));
	}

	[Fact]
	public void EveryScheduledSpotIsReachable()
	{
		var n = Run(new Meta());
		Assert.Empty(n.Problems);
	}

	[Fact]
	public void TheShotComesAt2203AndTheAiCatchesYou()
	{
		var n = Night.Start(World.Value, new Meta());
		Assert.True(n.Ghost.InBody);
		while (n.Phase == Phase.Opening) n.Step([]);
		Assert.Equal(Mode.Down, n.Agents[n.BodyIndex].Mode);
		Assert.False(n.Ghost.InBody);
		Assert.Equal(HostKind.Agent, n.Ghost.Kind);
		Assert.True(n.Host!.Implant);
		Assert.True(n.GameSeconds >= Night.ShotAt);
	}

	[Fact]
	public void ANightRepeatsExactly()
	{
		static IReadOnlyList<Command> Wiggle(Night n) =>
			n.Tick % 90 < 45 ? [new Command(CommandKind.Move, 0, 256)] : [new Command(CommandKind.Move, 192, 256)];
		var a = Run(new Meta(), Wiggle);
		var b = Run(new Meta(), Wiggle);
		Assert.Equal(a.Hash(), b.Hash());
		Assert.Equal(LoopEnd.Dawn, a.Ended);
	}

	[Fact]
	public void LaterLoopsOpenAt2203AsAGhost()
	{
		var n = Night.Start(World.Value, new Meta { Loop = 2 });
		Assert.Equal(Phase.Night, n.Phase);
		Assert.Equal(HostKind.Agent, n.Ghost.Kind);
		Assert.NotEmpty(n.Footage);
	}

	[Fact]
	public void StrongWillsLockYouOutUntilYouKnowTheirSecret()
	{
		var w = World.Value;
		var chief = w.Residents.OrderByDescending(r => r.Will).First();
		Assert.True(chief.Will >= 85, "the security chief should be too strong-willed to take without leverage");
		var n = Night.Start(w, new Meta { Loop = 2 });
		var agent = n.Agents[chief.Index];
		Assert.Equal(HopOdds.LockedOut, n.Odds(agent));
		var leverage = w.Facts.First(f => f.Unlocks == $"leverage:{chief.Id}");
		n.Meta.Learn(leverage.Id);
		Assert.Equal(HopOdds.Clean, n.Odds(agent));
	}

	[Fact]
	public void EveryLockedDoorHasACodeSomewhereInTheWorld()
	{
		var w = World.Value;
		var sources = w.Residents.SelectMany(r => r.Thoughts.Select(t => t.Fact).Concat(r.Messages.Select(m => m.Fact)))
			.Concat(w.Terminals.SelectMany(t => t.Mails.Select(m => m.Fact))).OfType<string>().ToHashSet();
		foreach (var d in w.Doors) Assert.Contains(d.Code, sources);
		Assert.Contains("camnet", sources);
	}

	[Fact]
	public void EarlyAiLinesOnlyQuoteTheBuilding()
	{
		// The bible's lint: in loops 1-3 the AI has no words of its own. Every fragment is verbatim
		// (case aside) from the rest of content, and nothing stands outside the quotes.
		var corpus = string.Join("\n", Directory.EnumerateFiles(Repo.Content, "*.jsonc", SearchOption.AllDirectories)
			.Where(f => Path.GetFileName(f) != "ai_lines.jsonc").Order(StringComparer.Ordinal).Select(File.ReadAllText)).ToLowerInvariant();
		foreach (var l in World.Value.AiLines.Where(l => l.LoopMax <= 3))
		{
			var parts = l.Text.Split('"');
			Assert.True(parts.Length % 2 == 1, $"{l.Id}: unbalanced quotes");
			for (var i = 0; i < parts.Length; i++)
			{
				if (i % 2 == 0)
				{
					Assert.True(string.IsNullOrWhiteSpace(parts[i]), $"{l.Id}: unquoted words '{parts[i]}'");
					continue;
				}
				var core = parts[i].Trim().Trim('.').Trim().ToLowerInvariant();
				Assert.True(core.Length > 0 && corpus.Contains(core), $"{l.Id}: '{parts[i]}' isn't anywhere in the building's words");
			}
		}
	}

	[Fact]
	public void TheBaselineNightStaysCalm()
	{
		var n = Run(new Meta { Loop = 2 });
		Assert.Equal(LoopEnd.Dawn, n.Ended);
		Assert.True(n.Alert < 60, $"alert {n.Alert} with nobody doing anything");
	}
}

public class FloorTests
{
	[Fact]
	public void PathsRespectKeycards()
	{
		var w = ContentLoader.Load(new DirectorySource(Repo.Content));
		var f = w.Floor;
		var lobby = w.Rooms[w.RoomIndex("lobby")].Seed;
		var security = w.Rooms[w.RoomIndex("security")].Seed;
		var door = w.Doors.First(d => d.Id == "door_security");
		Assert.NotNull(f.Path(lobby, security, c => f.Open(c) && (f.DoorAt(c) < 0 || door.Roles.Contains("security"))));
		Assert.Null(f.Path(lobby, security, c => f.Open(c) && f.DoorAt(c) < 0));
	}

	[Fact]
	public void YouCanSeeAcrossTheAtrium()
	{
		var w = ContentLoader.Load(new DirectorySource(Repo.Content));
		Assert.True(w.Floor.Sees(new Cell(30, 9), new Cell(30, 26)));   // north ring to south ring, over the void
		Assert.False(w.Floor.Sees(new Cell(6, 18), new Cell(6, 3)));    // lobby to washroom, through walls
	}

	[Fact]
	public void AnglesAreIntegerAndSane()
	{
		Assert.Equal(0, Dirs.Atan2Brads(0, 5));
		Assert.Equal(64, Dirs.Atan2Brads(-5, 0));   // north is -y on screen
		Assert.Equal(128, Dirs.Atan2Brads(0, -5));
		Assert.Equal(192, Dirs.Atan2Brads(5, 0));
		Assert.Equal(32, Dirs.Atan2Brads(-5, 5));
	}

	[Fact]
	public void TrigIsIntegerAndPointsTheRightWay()
	{
		Assert.Equal(256, Dirs.Cos(0));
		Assert.Equal(0, Dirs.Sin(0));
		Assert.Equal(256, Dirs.Sin(64));
		Assert.Equal(-256, Dirs.Cos(128));
		Assert.Equal((0, -29), Dirs.Step(64, 29));  // north is -y
		Assert.Equal((0, 29), Dirs.Step(192, 29));
		Assert.Equal((-29, 0), Dirs.Step(128, 29));
		Assert.Equal((21, -21), Dirs.Step(32, 29));
		for (var b = 0; b < 256; b++)
		{
			var len2 = Dirs.Cos(b) * Dirs.Cos(b) + Dirs.Sin(b) * Dirs.Sin(b);
			Assert.InRange(len2, 255 * 255, 257 * 257);
			Assert.True(Dirs.AngleDiff(Dirs.Atan2Brads(-Dirs.Sin(b), Dirs.Cos(b)), b) <= 1, $"atan2 of the step at {b}");
		}
	}
}

static class Repo
{
	public static string Content
	{
		get
		{
			var d = new DirectoryInfo(AppContext.BaseDirectory);
			while (d != null && !Directory.Exists(Path.Combine(d.FullName, "content", "floors"))) d = d.Parent;
			return Path.Combine(d?.FullName ?? throw new DirectoryNotFoundException("content/"), "content");
		}
	}
}
