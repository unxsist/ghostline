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

	/** Send the ring's guards home for a test, so nobody walks into it. */
	static void NoPatrols(Night n)
	{
		foreach (var a in n.Agents)
			if (a.Def?.Id is "contractor_mateus_brandt" or "contractor_noor_haddad") a.Mode = Mode.Gone;
	}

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
		NoPatrols(n);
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
		Assert.Contains(events, e => e.Kind == EventKind.AiLine);

		// Dead stays dead.
		for (var t = 0; t < 40 * Night.TPS; t++) n.Step([]);
		Assert.Equal(Mode.Down, victim.Mode);
	}

	[Fact]
	public void BareHandsKnockOutAndTheyComeToLater()
	{
		var n = NightAt("22:30");
		NoPatrols(n);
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

	/** Agnes swings at the air (now she's fair game), standing in front of a contractor on the bridge. */
	static (Night N, Agent Guard, Agent Agnes) Standoff()
	{
		var n = NightAt("22:30");
		var agnes = n.Host!;
		var guard = n.Agents[Resident("contractor_noor_haddad")];
		n.DebugPlaceHost(new Cell(34, 17));
		Put(guard, new Cell(30, 17), facing: 0);
		n.Step([new Command(CommandKind.Face, 0), new Command(CommandKind.Attack)]);
		Assert.True(agnes.Hostile(n.Tick));
		return (n, guard, agnes);
	}

	[Fact]
	public void AGuardTelegraphsThenShootsAndYouAreThrownOut()
	{
		var (n, guard, agnes) = Standoff();
		// Whoever fires first (another patrol may see her too) has had her in its sights for the whole telegraph.
		var aiming = new int[n.Agents.Count];
		var seen = new List<SimEvent>();
		var shooter = -1;
		for (var t = 0; t < 3 * Night.TPS && shooter < 0; t++)
		{
			var events = n.Step([]);
			seen.AddRange(events);
			foreach (var e in events)
				if (e.Kind == EventKind.Shot && e.B == agnes.Index) shooter = e.A;
			if (shooter >= 0) break;
			Assert.NotEqual(Mode.Down, agnes.Mode);
			foreach (var a in n.Agents) aiming[a.Index] = a.AimTimer > 0 && a.Target == agnes.Index ? aiming[a.Index] + 1 : 0;
		}
		Assert.True(shooter >= 0, "a guard should shoot her");
		Assert.True(aiming[shooter] >= Night.AimTicks - 1, $"{n.Agents[shooter].Name} fired after {aiming[shooter]} ticks of aim");
		Assert.True(n.Agents[shooter].Armed && n.Agents[shooter].Role == "security");
		Assert.Contains(seen, e => e.Kind == EventKind.Engage && e.A == guard.Index && e.B == agnes.Index);
		Assert.Contains(seen, e => e.Kind == EventKind.HostKilled && e.A == agnes.Index);
		Assert.True(agnes.Dead);
		Assert.Equal(HostKind.None, n.Ghost.Kind);
		Assert.Equal(agnes.Index, n.Ghost.Index);
		Assert.Equal(Night.EjectTicks, n.Ghost.Ejected);
		Assert.True(n.CanHop);
		Assert.Equal(agnes.Cell, n.Eyes);
		Assert.Contains(n.HopTargets(), t => t.Kind == HostKind.Agent && t.Index == guard.Index);
	}

	[Fact]
	public void HoppingOutOfTheBodyInTimeSavesYou()
	{
		var (n, guard, _) = Standoff();
		var seen = new List<SimEvent>();
		Assert.True(Run(n, n => n.Ghost.Ejected > 0, 3 * Night.TPS, seen));
		for (var t = 0; t < 5; t++) n.Step([]);
		n.Step([new Command(CommandKind.Hop, guard.Index)]);
		Assert.Equal(HostKind.Agent, n.Ghost.Kind);
		Assert.Equal(guard.Index, n.Ghost.Index);
		Assert.Equal(0, n.Ghost.Ejected);
		Assert.Equal(-1, guard.Target);
		Assert.Equal(0, guard.AimTimer);
		for (var t = 0; t < 2 * Night.TPS; t++) n.Step([]);
		Assert.Equal(Phase.Night, n.Phase);
	}

	[Fact]
	public void StayingInTheBodyEndsTheLoop()
	{
		var (n, _, _) = Standoff();
		var seen = new List<SimEvent>();
		Assert.True(Run(n, n => n.Ghost.Ejected > 0, 3 * Night.TPS, seen));
		Assert.True(Run(n, n => n.Phase == Phase.Ended, Night.EjectTicks + 1, seen));
		Assert.Equal(LoopEnd.Killed, n.Ended);
		Assert.Contains(seen, e => e.Kind == EventKind.LoopEnd && e.A == (int)LoopEnd.Killed);
		Assert.Contains(seen, e => e.Kind == EventKind.AiLine && e.Text != null);
	}

	[Fact]
	public void AnArmedTrespasserGetsOneWarning()
	{
		// A gun in Agnes's hand, in the server room (not hers), with a contractor watching from the door.
		var n = NightAt("22:30");
		var agnes = n.Host!;
		agnes.Armed = true;
		var guard = n.Agents[Resident("contractor_yusuf_demir")];
		n.DebugPlaceHost(new Cell(50, 14));
		Put(guard, new Cell(47, 14), facing: 0);
		n.DoorOpen[World.Value.Floor.DoorAt(new Cell(48, 14))] = 30 * Night.TPS;
		var seen = new List<SimEvent>();
		Assert.True(Run(n, n => guard.Mode == Mode.Engage, 4 * Night.TPS, seen));
		Assert.Contains(seen, e => e.Kind == EventKind.Suspicious && e.A == guard.Index);
		var warned = seen.FindIndex(e => e.Kind == EventKind.Suspicious && e.A == guard.Index);
		var drawn = seen.FindIndex(e => e.Kind == EventKind.Engage && e.A == guard.Index);
		Assert.True(drawn > warned);
		Assert.True(agnes.Hostile(n.Tick));
	}

	[Fact]
	public void GunshotsBringTheGuardsRunning()
	{
		var n = NightAt("22:30");
		n.DebugTakeHost(Resident("contractor_mateus_brandt"));
		var h = n.Host!;
		n.DebugPlaceHost(new Cell(40, 17));
		var events = n.Step([new Command(CommandKind.Face, 64), new Command(CommandKind.Attack)]).ToList();
		Assert.Contains(events, e => e.Kind == EventKind.Shot && e.A == h.Index);
		var hunters = n.Agents.Where(a => a.Mode == Mode.Engage).ToList();
		Assert.NotEmpty(hunters);
		Assert.All(hunters, a => Assert.True(a.Armed && a.Running));
		Assert.All(n.Agents.Where(a => a.Kind == AgentKind.Resident && !a.Armed && a.Mode == Mode.Flee), a => Assert.True(a.Running));
	}

	[Fact]
	public void TheShooterIsOnTheBridgeAt2203()
	{
		var n = Night.Start(World.Value, new Meta());
		var shooter = n.Agents[n.ShooterIndex];
		while (n.Phase == Phase.Opening)
		{
			var events = n.Step([]);
			if (events.Any(e => e.Kind == EventKind.Shot)) break;
		}
		Assert.Equal(World.Value.Opening.ShooterMark, shooter.Cell);
		Assert.Equal(Phase.Night, n.Phase);
		Assert.InRange(n.Tick, 13 * Night.TPS, 15 * Night.TPS); // a 14-second opening
		// Short as it is, the shooter stands on the bridge for a good second before firing (two ticks a frame).
		var onMark = n.Footage.Take(n.FootageShotFrame).Count(f => f.Any(a => a.Index == shooter.Index && new Cell(a.X >> 8, a.Y >> 8) == World.Value.Opening.ShooterMark));
		Assert.True(onMark * 2 >= Night.TPS, $"on the bridge for only {onMark * 2} ticks");
	}

	[Fact]
	public void AGuardComesRunningToTheBodyAt2203()
	{
		// Right after the shot, someone you can take is on the way: within a few seconds a guard is in Agnes's sight.
		var n = Night.Start(World.Value, new Meta { Loop = 2 });
		Assert.Contains(n.Agents, a => a.Armed && a.Mode == Mode.Engage && a.Target < 0);
		var ticks = 0;
		while (!n.HopTargets().Any(t => t.Kind == HostKind.Agent && n.Agents[t.Index].Role == "security") && ticks++ < 6 * Night.TPS) n.Step([]);
		Assert.True(ticks < 6 * Night.TPS, "no guard in sight of Agnes 6 s after 22:03");
	}

	[Fact]
	public void AnUntouchedNightNeverComesToBlows()
	{
		foreach (var loop in new[] { 1, 2 })
		{
			var n = Night.Start(World.Value, new Meta { Loop = loop });
			var bad = new List<SimEvent>();
			while (n.Phase != Phase.Ended)
				bad.AddRange(n.Step([]).Where(e => e.Kind is EventKind.Killed or EventKind.KnockedOut or EventKind.Strike or EventKind.HostKilled
					|| (e.Kind == EventKind.Engage && e.B >= 0)
					|| (e.Kind == EventKind.Shot && n.Phase == Phase.Night && e.A != n.ShooterIndex)));
			Assert.Equal(LoopEnd.Dawn, n.Ended);
			Assert.Empty(bad);
			Assert.DoesNotContain(n.Agents, a => a.Mode == Mode.Engage || (a.Mode == Mode.Down && a.Kind == AgentKind.Resident));
		}
	}
}
