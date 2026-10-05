using Ghostline.Core;
using Ghostline.Sim;

namespace Ghostline.Tests;

/**
 * Bots that play the demo's routes to the 22:03 footage through the real sim, with the same
 * commands the game sends: walk the host you're in, hop, jump through the camera mesh, watch.
 */
public class RouteTests
{
	static readonly Lazy<WorldDef> World = new(() => ContentLoader.Load(new DirectorySource(Repo.Content)));

	static int Resident(string id) => Array.FindIndex(World.Value.Residents, r => r.Id == id);
	static int Terminal(string id) => Array.FindIndex(World.Value.Terminals, t => t.Id == id);
	static int Camera(string id) => Array.FindIndex(World.Value.Cameras, c => c.Id == id);

	static Night NightAt(Meta meta, string hhmm)
	{
		var n = Night.Start(World.Value, meta);
		var t = ContentLoader.Clock("test", hhmm);
		while (n.GameSeconds < t && n.Phase == Phase.Night) n.Step([]);
		return n;
	}

	/** Walk the host you're in to a cell next to the terminal, the way a player would. */
	static bool WalkTo(Night n, Cell goal, int maxTicks = 40 * Night.TPS)
	{
		for (var t = 0; t < maxTicks && n.Phase == Phase.Night; t++)
		{
			if (n.Host!.Cell == goal) return true;
			if (Toward(n, goal) is not { } move) return false;
			n.Step([move]);
		}
		return n.Host!.Cell == goal;
	}

	/** This tick's stick: full tilt at the next cell's centre on a path the host could take, or null if there's none. */
	static Command? Toward(Night n, Cell goal)
	{
		var h = n.Host!;
		var path = n.Floor.Path(h.Cell, goal, c => n.Floor.Open(c) && (n.Floor.DoorAt(c) is var d && (d < 0 || n.Meta.Knows(World.Value.Doors[d].Code) || World.Value.Doors[d].Roles.Contains(h.Role))));
		if (path == null || path.Count == 0) return null;
		var next = path[0];
		return new Command(CommandKind.Move, Dirs.Atan2Brads(next.Y * 256 + 128 - h.Y, next.X * 256 + 128 - h.X), 256);
	}

	static bool Contractor(Night n, int i) => n.Agents[i].Def?.Id.StartsWith("contractor_") == true;

	/** Walk toward the nearest Halcyon contractor until one is a clean hop, then hop into it. */
	static int HopIntoAContractor(Night n, int maxTicks = 40 * Night.TPS)
	{
		for (var t = 0; t < maxTicks && n.Phase == Phase.Night; t++)
		{
			var hop = n.HopTargets().FirstOrDefault(x => x.Kind == HostKind.Agent && Contractor(n, x.Index) && x.Odds == HopOdds.Clean);
			if (hop.Kind == HostKind.Agent)
			{
				n.Step([new Command(CommandKind.Hop, hop.Index)]);
				return n.Ghost.Kind == HostKind.Agent && n.Ghost.Index == hop.Index ? hop.Index : -1;
			}
			var h = n.Host!;
			var nearest = n.Agents.Where(a => Contractor(n, a.Index) && a.Possessable).OrderBy(a => a.Cell.DistSq(h.Cell)).ThenBy(a => a.Index).First();
			n.Step(Toward(n, nearest.Cell) is { } move ? [move] : []);
		}
		return -1;
	}

	static Cell BesideTerminal(string id)
	{
		var t = World.Value.Terminals[Terminal(id)];
		foreach (var d in (int[])[2, 6, 0, 4])
		{
			var c = t.At + ((Dir8)d).Step();
			if (World.Value.Floor.Open(c)) return c;
		}
		throw new InvalidOperationException("no free cell beside " + id);
	}

	static void Watch(Night n)
	{
		var events = n.Step([new Command(CommandKind.WatchFootage)]);
		Assert.Contains(events, e => e.Kind == EventKind.FootageWatched);
		Assert.True(n.Meta.FootageFound);
	}

	[Fact]
	public void TheDoorCodeRoute_WalkTheReceptionistIn()
	{
		// Loop 2+, you remember the code from the janitor's head: walk Agnes from the lobby to Security.
		var meta = new Meta { Loop = 2 };
		meta.Learn("code_security");
		var n = NightAt(meta, "22:10");
		Assert.Equal(Resident("agnes_pillai"), n.Ghost.Index);
		Assert.True(WalkTo(n, BesideTerminal("term_security_cctv")), $"stuck at {n.Host!.Cell}; alert {n.Alert}");
		Watch(n);
	}

	[Fact]
	public void TheCameraRoute_IntoTheChiefWithHerSecret()
	{
		// You know the camera login and the chief's secret: jump into the security camera, then into her.
		var meta = new Meta { Loop = 2 };
		meta.Learn("camnet");
		meta.Learn("leverage_ingrid_vasko");
		var n = NightAt(meta, "23:20");
		n.Step([new Command(CommandKind.HopCamera, Camera("cam_security"), 1)]);
		for (var i = 0; i < Night.TPS; i++) n.Step([]);
		Assert.Equal(HostKind.Camera, n.Ghost.Kind);
		var chief = Resident("ingrid_vasko");
		var tries = 0;
		while (!n.HopTargets().Any(t => t.Kind == HostKind.Agent && t.Index == chief) && tries++ < 256)
			n.Step([new Command(CommandKind.Pan, 1)]);
		Assert.Contains(n.HopTargets(), t => t.Index == chief && t.Odds == HopOdds.Clean);
		n.Step([new Command(CommandKind.Hop, chief)]);
		Assert.Equal(chief, n.Ghost.Index);
		Assert.True(WalkTo(n, BesideTerminal("term_security_cctv")), $"stuck at {n.Host!.Cell}");
		Watch(n);
	}

	[Fact]
	public void TheJanitorRoute_WearHimWhileHeCleansSecurity()
	{
		// Tomas cleans Security from 00:55. Wear him there and the terminal is yours.
		var n = NightAt(new Meta { Loop = 2 }, "00:55");
		var tomas = n.Agents[Resident("tomas_varga")];
		var security = World.Value.RoomIndex("security");
		while (n.Floor.RoomAt(tomas.Cell) != security && n.GameSeconds < ContentLoader.Clock("test", "01:29")) n.Step([]);
		Assert.Equal(security, n.Floor.RoomAt(tomas.Cell));
		n.DebugTakeHost(tomas.Index);
		Assert.True(WalkTo(n, BesideTerminal("term_security_cctv")), $"stuck at {n.Host!.Cell}");
		Watch(n);
	}

	[Fact]
	public void WithoutAnyKnowledgeTheDoorStaysShut()
	{
		var n = NightAt(new Meta { Loop = 2 }, "22:10");
		Assert.False(WalkTo(n, BesideTerminal("term_security_cctv"), 20 * Night.TPS));
	}

	[Fact]
	public void TheLoudRoute_HopIntoAContractor()
	{
		// Loop 2, nothing known: walk Agnes out to the Halcyon detail, hop into one, and its card opens Security.
		var n = NightAt(new Meta { Loop = 2 }, "22:10");
		var c = HopIntoAContractor(n);
		Assert.True(c >= 0, $"no contractor to hop into from {n.Host?.Cell}");
		Assert.Equal("security", n.Host!.Role);
		Assert.True(WalkTo(n, BesideTerminal("term_security_cctv")), $"stuck at {n.Host!.Cell}; alert {n.Alert}");
		Watch(n);
	}

	[Fact]
	public void TheLoudRoute_ShootYourWayIn()
	{
		// The same, but the contractor you wear opens fire on the way. Whether you make it or not, the
		// night stays whole: every death in a host throws you out, and you hop or the loop ends.
		var n = NightAt(new Meta { Loop = 2 }, "22:10");
		Assert.True(HopIntoAContractor(n) >= 0);
		var events = new List<SimEvent>();
		var fired = false;
		var goal = BesideTerminal("term_security_cctv");
		for (var t = 0; t < 60 * Night.TPS && n.Phase == Phase.Night; t++)
		{
			var commands = new List<Command>();
			if (n.Ghost.Ejected > 0)
			{
				var hop = n.HopTargets().Where(x => x.Kind == HostKind.Agent && x.Odds != HopOdds.LockedOut).OrderBy(x => Contractor(n, x.Index) ? 0 : 1).ThenBy(x => x.Index).FirstOrDefault();
				if (hop.Kind == HostKind.Agent) commands.Add(new Command(CommandKind.Hop, hop.Index));
			}
			else if (n.Host is { } h)
			{
				if (h.Cell == goal)
				{
					commands.Add(new Command(CommandKind.WatchFootage));
				}
				else
				{
					if (Toward(n, goal) is { } move) commands.Add(move);
					// The first person in sight gets shot: aim the stick at them and pull the trigger.
					var mark = n.Agents.FirstOrDefault(a => a != h && a.Kind == AgentKind.Resident && a.Mode != Mode.Down && a.Cell.ChebyshevTo(h.Cell) <= 8 && n.Floor.Sees(h.Cell, a.Cell));
					if (!fired && h.Armed && mark != null)
					{
						commands.Add(new Command(CommandKind.Face, Dirs.Atan2Brads(mark.Y - h.Y, mark.X - h.X)));
						commands.Add(new Command(CommandKind.Attack));
						fired = true;
					}
				}
			}
			var tick = n.Step(commands).ToList();
			events.AddRange(tick);
			if (tick.Any(e => e.Kind == EventKind.HostKilled))
			{
				Assert.Equal(HostKind.None, n.Ghost.Kind);
				Assert.Equal(Night.EjectTicks, n.Ghost.Ejected);
				Assert.True(n.CanHop);
			}
			if (tick.Any(e => e.Kind == EventKind.FootageWatched)) break;
		}
		Assert.True(fired, "never had anyone to shoot");
		Assert.Contains(events, e => e.Kind == EventKind.Shot && e.A >= 0 && n.Agents[e.A].Def?.Id.StartsWith("contractor_") == true);
		Assert.Contains(events, e => e.Kind == EventKind.Engage);
		// Every time a host died under you, you either landed in someone else or the loop ended there.
		var killed = events.Select((e, i) => (e, i)).Where(x => x.e.Kind == EventKind.HostKilled).Select(x => x.i).ToList();
		foreach (var k in killed)
			Assert.Contains(events.Skip(k), e => e.Kind == EventKind.Possess || (e.Kind == EventKind.LoopEnd && e.A == (int)LoopEnd.Killed));
		Assert.True(n.Phase == Phase.Night || n.Ended is LoopEnd.Killed or LoopEnd.Purged, $"ended {n.Ended}");
		Assert.True(events.Any(e => e.Kind == EventKind.FootageWatched) || killed.Count > 0 || n.Phase == Phase.Night);
		Assert.NotEqual(0UL, n.Hash());
	}
}
