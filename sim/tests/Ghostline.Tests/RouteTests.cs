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
			var h = n.Host!;
			if (h.Cell == goal) return true;
			var path = n.Floor.Path(h.Cell, goal, c => n.Floor.Open(c) && (n.Floor.DoorAt(c) is var d && (d < 0 || n.Meta.Knows(World.Value.Doors[d].Code) || World.Value.Doors[d].Roles.Contains(h.Role))));
			if (path == null || path.Count == 0) return false;
			var next = path[0];
			var tx = next.X * 256 + 128;
			var ty = next.Y * 256 + 128;
			var dx = Math.Abs(tx - h.X) > 20 ? Math.Sign(tx - h.X) : 0;
			var dy = Math.Abs(ty - h.Y) > 20 ? Math.Sign(ty - h.Y) : 0;
			n.Step([new Command(CommandKind.Move, dx, dy)]);
		}
		return n.Host!.Cell == goal;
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
}
