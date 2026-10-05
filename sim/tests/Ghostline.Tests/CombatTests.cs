using Ghostline.Core;
using Ghostline.Sim;

namespace Ghostline.Tests;

/** The fast half of the night: guns, fists, dropped guns, guards that shoot back, and dying in a host. */
public class CombatTests
{
	static readonly Lazy<WorldDef> World = new(() => ContentLoader.Load(new DirectorySource(Repo.Content)));

	static int Resident(string id) => Array.FindIndex(World.Value.Residents, r => r.Id == id);

	static Night NightAt(string hhmm, Meta? meta = null)
	{
		var n = Night.Start(World.Value, meta ?? new Meta { Loop = 2 });
		var t = ContentLoader.Clock("test", hhmm);
		while (n.GameSeconds < t && n.Phase == Phase.Night) n.Step([]);
		return n;
	}

	static Command Move(int brads, int magnitude = 256, bool sneak = false) => new(CommandKind.Move, brads, magnitude, sneak ? 1 : 0);

	/** Put a resident somewhere for a test, standing still. */
	static void Put(Agent a, Cell c, int facing = 0)
	{
		a.PlaceAt(c);
		a.Path.Clear();
		a.PathAt = 0;
		a.Facing = facing;
	}

	/** Steps until `until` holds, collecting the events; false if it never did within `ticks`. */
	static bool Run(Night n, Func<Night, bool> until, int ticks, List<SimEvent> seen, Func<Night, IReadOnlyList<Command>>? input = null)
	{
		for (var t = 0; t < ticks && n.Phase != Phase.Ended; t++)
		{
			seen.AddRange(n.Step(input?.Invoke(n) ?? []));
			if (until(n)) return true;
		}
		return until(n);
	}

	[Fact]
	public void AnArmedHostKillsWhatsInLineButNotThroughAWall()
	{
		var n = NightAt("22:30");
		n.DebugTakeHost(Resident("desmond_pike"));
		var h = n.Host!;
		Assert.True(h.Armed);
		var victim = n.Agents[Resident("tomas_varga")];

		// Through a wall: from the west ring at the lobby's wall.
		n.DebugPlaceHost(new Cell(16, 13));
		Put(victim, new Cell(11, 13));
		var events = n.Step([new Command(CommandKind.Face, 128), new Command(CommandKind.Attack)]).ToList();
		var shot = Assert.Single(events, e => e.Kind == EventKind.Shot);
		Assert.Equal(-1, shot.B);
		Assert.InRange(shot.X, 13 * 256, 14 * 256 - 1); // the tracer ends on the wall
		Assert.NotEqual(Mode.Down, victim.Mode);
		Assert.True(h.Hostile(n.Tick));

		// In line: along the bridge. The fire cooldown has to pass first.
		for (var t = 0; t < Night.FireTicks; t++) n.Step([]);
		n.DebugPlaceHost(new Cell(20, 17));
		Put(victim, new Cell(27, 17));
		events = n.Step([new Command(CommandKind.Face, 0), new Command(CommandKind.Attack)]).ToList();
		shot = Assert.Single(events, e => e.Kind == EventKind.Shot);
		Assert.Equal(victim.Index, shot.B);
		Assert.Contains(events, e => e.Kind == EventKind.Killed && e.A == victim.Index && e.B == h.Index);
		Assert.Equal(Mode.Down, victim.Mode);
		Assert.True(victim.Dead);
		Assert.True(n.Meta.Violence >= 3);

		// Dead stays dead.
		for (var t = 0; t < 40 * Night.TPS; t++) n.Step([]);
		Assert.Equal(Mode.Down, victim.Mode);
	}

	[Fact]
	public void BareHandsKnockOutAndTheyComeToLater()
	{
		var n = NightAt("22:30");
		var h = n.Host!;
		Assert.False(h.Armed);
		var victim = n.Agents[Resident("tomas_varga")];
		n.DebugPlaceHost(new Cell(20, 17));
		Put(victim, new Cell(21, 17));
		var events = n.Step([new Command(CommandKind.Face, 0), new Command(CommandKind.Attack)]).ToList();
		Assert.Contains(events, e => e.Kind == EventKind.Strike && e.A == h.Index && e.B == victim.Index);
		Assert.Contains(events, e => e.Kind == EventKind.KnockedOut && e.A == victim.Index);
		Assert.Equal(Mode.Down, victim.Mode);
		Assert.False(victim.Dead);
		for (var t = 0; t < Night.KnockoutTicks - 2; t++) n.Step([]);
		Assert.Equal(Mode.Down, victim.Mode);
		for (var t = 0; t < 4; t++) n.Step([]);
		Assert.Equal(Mode.Dazed, victim.Mode);
		// Out of arm's reach, a swing hits nothing (and still marks you).
		for (var t = 0; t < Night.StrikeTicks; t++) n.Step([]);
		events = n.Step([new Command(CommandKind.Face, 128), new Command(CommandKind.Attack)]).ToList();
		Assert.Contains(events, e => e.Kind == EventKind.Strike && e.B == -1);
	}

	[Fact]
	public void AGuardsGunDropsAndYourHostPicksItUp()
	{
		var n = NightAt("22:30");
		var h = n.Host!;
		var guard = n.Agents[Resident("desmond_pike")];
		n.DebugPlaceHost(new Cell(20, 17));
		Put(guard, new Cell(21, 17), facing: 64);
		n.Step([new Command(CommandKind.Face, 0), new Command(CommandKind.Attack)]);
		Assert.Equal(Mode.Down, guard.Mode);
		Assert.False(guard.Armed);
		var gun = Assert.Single(n.Guns);
		Assert.Equal((guard.X, guard.Y), (gun.X, gun.Y));
		var seen = new List<SimEvent>();
		Assert.True(Run(n, n => n.Host!.Armed, Night.TPS, seen, _ => [Move(0)]));
		Assert.Empty(n.Guns);
		Assert.Contains(seen, e => e.Kind == EventKind.GunPickup && e.A == h.Index);
	}
}
