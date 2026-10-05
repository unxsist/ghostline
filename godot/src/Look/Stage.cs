using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look;

/**
 * Floor 99 in 3D, built from the same map the sim walks on: a cell is a metre. Floors, walls built
 * like a cut-away model (low wherever they stand in front of a room), glass, doors, the elevator
 * and stairs, props, hanging lights, the rain-streaked windows onto Port Ossian, and the atrium:
 * twenty floors falling away to the Warrens' glow.
 */
public partial class Stage : Node3D
{
	public const float WallH = 2.4f;
	/** Walls in front of a room stop here: you look over them into it, and a 1.75 m person always reads. */
	public const float LowH = 1.0f;
	public const float FloorDrop = 4.2f;
	/** The render layer for everything below our floor (the moon doesn't light it). */
	const uint Below = 2;

	WorldDef _def = null!;
	ShaderMaterial _wall = null!;
	readonly List<(Node3D Panel, MeshInstance3D Led, int Door, bool Horizontal, Vector3 Closed)> _doors = [];
	bool[] _ledOpen = [];
	DirectionalLight3D _moon = null!;
	ShaderMaterial _skyline = null!;
	double _nextFlash = 6;
	double _flash;
	public List<OmniLight3D> Lights { get; } = [];

	static readonly Color WallPanel = new(0.66f, 0.7f, 0.76f);
	static readonly Color WallTop = new(0.13f, 0.14f, 0.18f);
	static readonly Color Skirting = new(0.16f, 0.18f, 0.22f);

	public void Build(WorldDef def)
	{
		_def = def;
		var f = def.Floor;
		_wall = Shaders.Wall(HeightMap(f));
		BuildFloors(f);
		BuildWalls(f);
		BuildAtrium(f);
		BuildProps();
		BuildLights();
		BuildSky();
	}

	ShaderMaterial Mat(string key) => key switch
	{
		"gloss" => Shaders.Solid(0.12f, 0.7f),
		"metal" => Shaders.Solid(0.25f, 0.7f, metal: 0.7f),
		"screen" => Shaders.Screen(GD.Randf() * 10),
		"emit" => Shaders.Emit(3.2f),
		"blink" => Shaders.Emit(3.5f, 0.4f + GD.Randf(), GD.Randf()),
		"glass" => Shaders.Glass(new Color(0.55f, 0.8f, 0.95f)),
		"cut" => _wall,
		_ => Shaders.Solid(0.75f, 0.45f),
	};

	MeshInstance3D Add(MeshBuilder b, Func<string, Material>? mat = null, GeometryInstance3D.ShadowCastingSetting shadows = GeometryInstance3D.ShadowCastingSetting.On, uint layers = 1)
	{
		var mi = new MeshInstance3D { Mesh = b.Commit(mat ?? (k => Mat(k))), CastShadow = shadows, Layers = layers };
		AddChild(mi);
		return mi;
	}

	// ------------------------------------------------------------------ floors

	static (int Kind, Color Base, Color Accent) FloorLook(string floor) => floor switch
	{
		"marble" => (0, new Color(0.17f, 0.18f, 0.21f), new Color(0.75f, 0.58f, 0.32f)),
		"tile" => (1, new Color(0.5f, 0.56f, 0.55f), new Color(0.24f, 0.28f, 0.28f)),
		"concrete" => (2, new Color(0.3f, 0.29f, 0.28f), new Color(0.16f, 0.15f, 0.15f)),
		"carpet" => (3, new Color(0.035f, 0.1f, 0.12f), new Color(0.09f, 0.22f, 0.24f)),
		_ => (4, new Color(0.11f, 0.12f, 0.14f), new Color(0.05f, 0.06f, 0.07f)),
	};

	void BuildFloors(Ghostline.Sim.Floor f)
	{
		var byKind = new Dictionary<string, MeshBuilder>();
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var t = f[c];
				if (t is Tile.Wall or Tile.Window or Tile.Void or Tile.Bridge or Tile.Elevator or Tile.Stairs) continue;
				var kind = RoomFloor(c);
				if (!byKind.TryGetValue(kind, out var b)) byKind[kind] = b = new MeshBuilder();
				b.Quad("f", new(x, 0, y + 1), new(x + 1, 0, y + 1), new(x + 1, 0, y), new(x, 0, y), Colors.White);
			}
		foreach (var (kind, b) in byKind)
		{
			var (k, @base, accent) = FloorLook(kind);
			var mat = Shaders.Floor(k, @base, accent);
			Add(b, _ => mat, GeometryInstance3D.ShadowCastingSetting.Off);
		}
	}

	string RoomFloor(Cell c)
	{
		var r = _def.Floor.RoomAt(c);
		if (r < 0)
			foreach (var d in (int[])[6, 2, 0, 4])
			{
				r = _def.Floor.RoomAt(c + ((Dir8)d).Step());
				if (r >= 0) break;
			}
		return r >= 0 ? _def.Rooms[r].Floor : "marble";
	}

	// ------------------------------------------------------------------ walls, glass, doors

	static bool WallLike(Tile t) => t is Tile.Wall or Tile.Window or Tile.Elevator;

	/** Ground you look across: a wall standing just south of it would hide it, so that wall is built low. */
	static bool Open(Tile t) => t is Tile.Floor or Tile.Threshold or Tile.Glass or Tile.Void or Tile.Bridge or Tile.Stairs;

	/**
	 * How tall a wall, door or glass pane stands. The camera looks north, so a wall with open floor
	 * just north of it stands between you and a room: it's built low. Back walls (floor only to the
	 * south) and the walls running north-south (they hide only themselves) stay full height.
	 */
	float Height(Cell c) => Open(_def.Floor[new Cell(c.X, c.Y - 1)]) ? LowH : WallH;

	/** Each cell's wall height for the wall shader's lips: 0 open, 0.5 low, 1 full. */
	ImageTexture HeightMap(Ghostline.Sim.Floor f)
	{
		var img = Image.CreateEmpty(f.W, f.H, false, Image.Format.R8);
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var v = WallLike(f[c]) ? (Height(c) < WallH ? 0.5f : 1f) : 0f;
				img.SetPixel(x, y, new Color(v, 0, 0));
			}
		return ImageTexture.CreateFromImage(img);
	}

	void BuildWalls(Ghostline.Sim.Floor f)
	{
		var walls = new MeshBuilder();
		var glass = new MeshBuilder();
		var frames = new MeshBuilder();
		var stairs = new MeshBuilder();
		var windows = new MeshBuilder();
		var lights = new MeshBuilder();
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var t = f[c];
				var horizontal = WallLike(f[new Cell(x - 1, y)]) || WallLike(f[new Cell(x + 1, y)]);
				var top = Height(c);
				switch (t)
				{
					case Tile.Wall:
					case Tile.Window when top < WallH:
						// A window in front of a room is just a low sill: the rain and the city beyond it.
						walls.Box("cut", new(x, 0, y), new(x + 1, top, y + 1), Colors.White, top: Colors.White);
						break;
					case Tile.Window:
						walls.Box("cut", new(x, 0, y), new(x + 1, 0.7f, y + 1), Colors.White, top: new Color(0.6f, 0.6f, 0.6f));
						walls.Box("cut", new(x, 2.2f, y), new(x + 1, WallH, y + 1), Colors.White, top: Colors.White);
						frames.Box("metal", new(x, 0.7f, y + 0.4f), new(x + 0.08f, 2.2f, y + 0.6f), Props3D.DarkSteel);
						frames.Box("metal", new(x + 0.92f, 0.7f, y + 0.4f), new(x + 1, 2.2f, y + 0.6f), Props3D.DarkSteel);
						windows.Box("window", new(x + 0.08f, 0.7f, y + 0.47f), new(x + 0.92f, 2.2f, y + 0.53f), Colors.White);
						break;
					case Tile.Elevator:
						walls.Box("cut", new(x, 0, y), new(x + 1, top, y + 1), new Color(0.55f, 0.55f, 0.6f), top: Colors.White);
						if (f[new Cell(x + 1, y)] != Tile.Elevator)
						{
							// The doors face east, edge-on to the camera: a steel sill and a lit call strip on the floor say where.
							frames.Box("metal", new(x + 1, 0, y + 0.05f), new(x + 1.04f, top - 0.2f, y + 0.95f), new Color(0.55f, 0.58f, 0.62f));
							frames.Box("metal", new(x + 1, 0, y + 0.1f), new(x + 1.3f, 0.02f, y + 0.9f), Props3D.Steel);
							if (y % 2 == 0) lights.Box("emit", new(x + 1.02f, 0.02f, y + 0.85f), new(x + 1.12f, 0.04f, y + 1.15f), new Color(1f, 0.55f, 0.2f));
						}
						break;
					case Tile.Glass:
						var railing = Near(f, c, Tile.Void);
						var h = railing ? 1.1f : top;
						static bool Joins(Tile n) => n is Tile.Glass or Tile.Wall or Tile.Window or Tile.Door or Tile.LockedDoor;
						var along = Joins(f[new Cell(x - 1, y)]) || Joins(f[new Cell(x + 1, y)]);
						var (g0, g1) = along
							? (new Vector3(x, 0, y + 0.45f), new Vector3(x + 1, h, y + 0.55f))
							: (new Vector3(x + 0.45f, 0, y), new Vector3(x + 0.55f, h, y + 1));
						glass.Box("glass", g0, g1, Colors.White);
						frames.Box("metal", new(g0.X - 0.02f, h, g0.Z - 0.02f), new(g1.X + 0.02f, h + 0.06f, g1.Z + 0.02f), new Color(0.6f, 0.63f, 0.68f));
						frames.Box("metal", new(g0.X, 0, g0.Z), new(g1.X, 0.08f, g1.Z), Props3D.DarkSteel);
						break;
					case Tile.Door or Tile.LockedDoor:
						Frame(frames, x, y, horizontal, top);
						if (t == Tile.LockedDoor) LockedDoor(f, x, y, horizontal, top);
						break;
					case Tile.Stairs:
						// Up to the Crown Room: steps climbing west.
						var step = 6 - x;
						var rise = 0.2f + step * 0.22f;
						stairs.Box("solid", new(x, 0, y), new(x + 1, rise, y + 1), new Color(0.32f, 0.33f, 0.35f), top: new Color(0.4f, 0.41f, 0.43f));
						if (y == 25) stairs.Box("metal", new(x, rise + 0.9f, y), new(x + 1, rise + 0.95f, y + 0.08f), Props3D.Steel);
						break;
					case Tile.Bridge:
						glass.Box("glass", new(x, -0.1f, y), new(x + 1, 0f, y + 1), Colors.White);
						if (f[new Cell(x, y - 1)] != Tile.Bridge)
						{
							frames.Box("metal", new(x, -0.35f, y), new(x + 1, 0.02f, y + 0.12f), Props3D.DarkSteel);
							frames.Box("metal", new(x, 1.0f, y), new(x + 1, 1.05f, y + 0.06f), Props3D.Steel);
							if (x % 2 == 0) frames.Box("metal", new(x, 0f, y), new(x + 0.05f, 1.0f, y + 0.05f), Props3D.Steel);
						}
						if (f[new Cell(x, y + 1)] != Tile.Bridge)
						{
							frames.Box("metal", new(x, -0.35f, y + 0.88f), new(x + 1, 0.02f, y + 1), Props3D.DarkSteel);
							frames.Box("metal", new(x, 1.0f, y + 0.94f), new(x + 1, 1.05f, y + 1), Props3D.Steel);
							if (x % 2 == 0) frames.Box("metal", new(x, 0f, y + 0.95f), new(x + 0.05f, 1.0f, y + 1), Props3D.Steel);
						}
						if (x % 3 == 0) lights.Box("emit", new(x + 0.4f, 0.01f, y + 0.1f), new(x + 0.6f, 0.03f, y + 0.9f), new Color(0.3f, 0.85f, 1f));
						break;
				}
			}
		// Floor-level light strips wherever the lobby and the ring meet a wall: the floor at night.
		var strips = new MeshBuilder();
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				if (f[c] is not (Tile.Floor or Tile.Threshold)) continue;
				var room = f.RoomAt(c);
				if (room < 0 || _def.Rooms[room].Id is not ("ring" or "lobby")) continue;
				var col = new Color(0.55f, 0.85f, 1f);
				if (WallLike(f[new Cell(x, y - 1)])) strips.Box("emit", new(x, 0.03f, y), new(x + 1, 0.07f, y + 0.04f), col);
				if (WallLike(f[new Cell(x, y + 1)])) strips.Box("emit", new(x, 0.03f, y + 0.96f), new(x + 1, 0.07f, y + 1), col);
				if (WallLike(f[new Cell(x - 1, y)])) strips.Box("emit", new(x, 0.03f, y), new(x + 0.04f, 0.07f, y + 1), col);
				if (WallLike(f[new Cell(x + 1, y)])) strips.Box("emit", new(x + 0.96f, 0.03f, y), new(x + 1, 0.07f, y + 1), col);
			}
		Add(strips, _ => Shaders.Emit(1.6f), GeometryInstance3D.ShadowCastingSetting.Off);
		Add(lights, _ => Shaders.Emit(2.2f), GeometryInstance3D.ShadowCastingSetting.Off);
		Add(walls);
		Add(frames);
		Add(stairs);
		Add(glass, k => Mat(k), GeometryInstance3D.ShadowCastingSetting.Off);
		// The windows show Port Ossian in the rain (and let the moon through).
		_skyline = Shaders.Skyline();
		Add(windows, _ => _skyline, GeometryInstance3D.ShadowCastingSetting.Off);
	}

	static bool Near(Ghostline.Sim.Floor f, Cell c, Tile t)
	{
		for (var d = 0; d < 8; d++) if (f[c + ((Dir8)d).Step()] == t) return true;
		return false;
	}

	/** A door frame `h` tall. Only a full-height door gets a lintel: from above, a doorway in a side wall is a gap in its top. */
	void Frame(MeshBuilder b, int x, int y, bool horizontal, float h)
	{
		var post = Props3D.DarkSteel;
		if (horizontal)
		{
			b.Box("solid", new(x, 0, y + 0.3f), new(x + 0.1f, h, y + 0.7f), post);
			b.Box("solid", new(x + 0.9f, 0, y + 0.3f), new(x + 1, h, y + 0.7f), post);
			if (h >= WallH) b.Box("cut", new(x, 2.1f, y), new(x + 1, WallH, y + 1), Colors.White, top: Colors.White);
		}
		else
		{
			b.Box("solid", new(x + 0.3f, 0, y), new(x + 0.7f, h, y + 0.1f), post);
			b.Box("solid", new(x + 0.3f, 0, y + 0.9f), new(x + 0.7f, h, y + 1), post);
		}
	}

	/** A sliding steel slab as tall as its frame, its lock light on top of the frame where the camera sees it. */
	void LockedDoor(Ghostline.Sim.Floor f, int x, int y, bool horizontal, float h)
	{
		var b = new MeshBuilder();
		var steel = new Color(0.42f, 0.45f, 0.5f);
		var tall = h >= WallH ? 2.18f : h - 0.04f;
		var size = horizontal ? new Vector3(0.82f, tall, 0.12f) : new Vector3(0.12f, tall, 0.82f);
		b.BoxC("metal", new Vector3(0, tall / 2, 0), size, steel);
		b.BoxC("solid", new Vector3(0, tall * 0.55f, 0), horizontal ? new Vector3(0.6f, 0.05f, 0.14f) : new Vector3(0.14f, 0.05f, 0.6f), Props3D.DarkSteel);
		var panel = new Node3D();
		panel.AddChild(new MeshInstance3D { Mesh = b.Commit(k => Mat(k)) });
		var closed = new Vector3(x + 0.5f, 0, y + 0.5f);
		panel.Position = closed;
		AddChild(panel);
		var led = new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(0.1f, 0.06f, 0.1f) },
			MaterialOverride = LedMat(false),
			Position = horizontal ? new Vector3(x + 0.95f, h + 0.03f, y + 0.5f) : new Vector3(x + 0.5f, h + 0.03f, y + 0.95f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
		};
		AddChild(led);
		_doors.Add((panel, led, f.DoorAt(new Cell(x, y)), horizontal, closed));
		_ledOpen = new bool[_doors.Count];
	}

	// ------------------------------------------------------------------ the atrium

	void BuildAtrium(Ghostline.Sim.Floor f)
	{
		// The void's extent.
		int x0 = f.W, z0 = f.H, x1 = 0, z1 = 0;
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
				if (f[new Cell(x, y)] is Tile.Void or Tile.Bridge)
				{
					x0 = Math.Min(x0, x); z0 = Math.Min(z0, y);
					x1 = Math.Max(x1, x + 1); z1 = Math.Max(z1, y + 1);
				}
		if (x1 <= x0) return;
		var slabs = new MeshBuilder();
		var glow = new MeshBuilder();
		var glass = new MeshBuilder();
		var rnd = new Random(99);
		// Our own slab's edge, seen from inside the void.
		slabs.Box("solid", new(x0 - 0.02f, -0.6f, z0 - 0.02f), new(x1 + 0.02f, 0f, z0), new Color(0.3f, 0.32f, 0.35f));
		const float R = 1.2f; // how far each floor below reaches out over its own edge
		for (var k = 1; k <= 22; k++)
		{
			var top = -k * FloorDrop;
			var warm = Math.Clamp(k / 10f, 0f, 1f);
			var concrete = new Color(0.045f, 0.045f, 0.055f).Lerp(new Color(0.07f, 0.045f, 0.035f), warm);
			// The ring of each floor below, a few metres deep around the void.
			slabs.Box("solid", new(x0 - R, top - 0.5f, z0 - R), new(x1 + R, top, z0), concrete);
			slabs.Box("solid", new(x0 - R, top - 0.5f, z1), new(x1 + R, top, z1 + R), concrete);
			slabs.Box("solid", new(x0 - R, top - 0.5f, z0), new(x0, top, z1), concrete);
			slabs.Box("solid", new(x1, top - 0.5f, z0), new(x1 + R, top, z1), concrete);
			// Their walls and lit windows, behind the ring.
			var wallCol = new Color(0.035f, 0.035f, 0.045f).Lerp(new Color(0.06f, 0.035f, 0.025f), warm);
			slabs.Box("solid", new(x0 - R, top, z0 - R - 0.2f), new(x1 + R, top + FloorDrop - 0.5f, z0 - R), wallCol);
			slabs.Box("solid", new(x0 - R - 0.2f, top, z0 - R), new(x0 - R, top + FloorDrop - 0.5f, z1 + R), wallCol);
			slabs.Box("solid", new(x1 + R, top, z0 - R), new(x1 + R + 0.2f, top + FloorDrop - 0.5f, z1 + R), wallCol);
			// Lit windows of the flats and offices around the shaft, on every side.
			for (var i = 0; i < 26; i++)
			{
				if (rnd.NextSingle() > 0.3f + warm * 0.45f) continue;
				var col = rnd.Next(6) == 0 ? new Color(0.4f, 0.9f, 1f) : rnd.Next(9) == 0 ? new Color(1f, 0.3f, 0.7f) : new Color(1f, 0.72f, 0.42f).Lerp(new Color(1f, 0.5f, 0.22f), warm);
				var wy0 = top + 0.9f;
				var wy1 = top + 2.0f + rnd.NextSingle() * 0.4f;
				switch (i % 3)
				{
					case 0:
						var wx = x0 - 2 + rnd.NextSingle() * (x1 - x0 + 3);
						glow.Box("emit", new(wx, wy0, z0 - R), new(wx + 0.8f, wy1, z0 - R + 0.03f), col);
						break;
					case 1:
						var wz = z0 - 2 + rnd.NextSingle() * (z1 - z0 + 3);
						glow.Box("emit", new(x0 - R, wy0, wz), new(x0 - R + 0.03f, wy1, wz + 0.8f), col);
						break;
					default:
						var wz2 = z0 - 2 + rnd.NextSingle() * (z1 - z0 + 3);
						glow.Box("emit", new(x1 + R - 0.03f, wy0, wz2), new(x1 + R, wy1, wz2 + 0.8f), col);
						break;
				}
			}
			// Railings with a lit edge.
			var edge = rnd.Next(6) == 0 ? new Color(1f, 0.3f, 0.75f) : new Color(1f, 0.62f, 0.3f).Lerp(new Color(0.4f, 0.8f, 1f), rnd.NextSingle() * 0.4f);
			glow.Box("emit", new(x0, top - 0.04f, z0 - 0.03f), new(x1, top, z0), edge);
			glow.Box("emit", new(x0, top - 0.04f, z1), new(x1, top, z1 + 0.03f), edge);
			glow.Box("emit", new(x0 - 0.03f, top - 0.04f, z0), new(x0, top, z1), edge);
			glow.Box("emit", new(x1, top - 0.04f, z0), new(x1 + 0.03f, top, z1), edge);
			glass.Box("glass", new(x0, top, z1 - 0.05f), new(x1, top + 1.1f, z1), Colors.White);
			glass.Box("glass", new(x0, top, z0), new(x1, top + 1.1f, z0 + 0.05f), Colors.White);
			// Now and then a bridge like ours, criss-crossing the shaft.
			if (k % 3 == 1)
			{
				var bz = z0 + 2 + rnd.Next(z1 - z0 - 4);
				slabs.Box("solid", new(x0, top - 0.3f, bz), new(x1, top, bz + 1.6f), concrete.Darkened(0.2f));
				glow.Box("emit", new(x0, top + 0.01f, bz + 0.7f), new(x1, top + 0.03f, bz + 0.9f), new Color(0.3f, 0.85f, 1f));
			}
		}
		Add(slabs, null, GeometryInstance3D.ShadowCastingSetting.Off, Below);
		Add(glow, k => Shaders.Emit(2.4f), GeometryInstance3D.ShadowCastingSetting.Off, Below);
		Add(glass, k => Mat(k), GeometryInstance3D.ShadowCastingSetting.Off, Below);

		var depths = new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(x1 - x0 + 8, z1 - z0 + 8) },
			MaterialOverride = Shaders.Depths(),
			Position = new Vector3((x0 + x1) / 2f, -23 * FloorDrop, (z0 + z1) / 2f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = Below,
		};
		AddChild(depths);

		// The Lantern's light, rising.
		var centre = new Vector3((x0 + x1) / 2f, 0, (z0 + z1) / 2f);
		// Haze down the shaft in three layers: faint and cool near us, warm and glowing far below.
		foreach (var (top, bottom, density, emission) in new[]
		{
			(0f, -30f, 0.004f, new Color(0.02f, 0.025f, 0.05f)),
			(-30f, -62f, 0.008f, new Color(0.09f, 0.04f, 0.015f)),
			(-62f, -100f, 0.014f, new Color(0.3f, 0.11f, 0.03f)),
		})
			AddChild(new FogVolume
			{
				Position = centre + new Vector3(0, (top + bottom) / 2, 0), Size = new Vector3(x1 - x0 + 6, top - bottom, z1 - z0 + 6), Shape = RenderingServer.FogVolumeShape.Box,
				Material = new FogMaterial { Density = density, Albedo = new Color(1f, 0.7f, 0.5f), Emission = emission, EdgeFade = 0.15f },
			});
		AddChild(new SpotLight3D
		{
			Position = centre + new Vector3(0, -60, 0), RotationDegrees = new Vector3(90, 0, 0), SpotRange = 80, SpotAngle = 22,
			LightEnergy = 10, LightColor = new Color(1f, 0.55f, 0.25f), LightVolumetricFogEnergy = 6f,
		});
	}

	// ------------------------------------------------------------------ props

	void BuildProps()
	{
		var b = new MeshBuilder();
		var seed = 1;
		foreach (var p in _def.Props)
		{
			if (p.Kind.Wall)
			{
				// On a low wall a sign stands on its top instead; a poster has nowhere to hang.
				var low = Height(p.At) < WallH;
				if (low && p.Kind.Id != "neon_sign") continue;
				b.Xf = new Transform3D(Basis.Identity, new Vector3(p.At.X, low ? LowH + 0.04f - 2.0f : 0, p.At.Y - (low ? 0.55f : 0)));
				Props3D.BuildWall(b, p.Kind.Id, seed++);
				continue;
			}
			b.Xf = new Transform3D(Basis.Identity, new Vector3(p.At.X, 0, p.At.Y));
			Props3D.Build(b, p.Kind.Id, p.Kind.W, p.Kind.H, seed++);
		}
		foreach (var t in _def.Terminals)
		{
			b.Xf = new Transform3D(Basis.Identity, new Vector3(t.At.X, 0, t.At.Y));
			Props3D.Build(b, "terminal", 1, 1, seed++);
		}
		foreach (var c in _def.Cameras)
		{
			// A ceiling camera: a little housing on a stem, its red light blinking.
			var at = new Vector3(c.At.X + 0.5f, 2.35f, c.At.Y + 0.5f);
			var step = c.Facing.Step();
			var back = at - new Vector3(step.X, 0, step.Y) * 0.15f;
			b.Xf = Transform3D.Identity;
			b.Box("solid", back + new Vector3(-0.025f, 0, -0.025f), back + new Vector3(0.025f, 0.95f, 0.025f), Props3D.DarkSteel);
			b.BoxC("solid", at, new Vector3(0.26f, 0.2f, 0.26f), new Color(0.75f, 0.77f, 0.8f));
			b.BoxC("blink", at + new Vector3(step.X, 0, step.Y) * 0.14f + new Vector3(0, 0.05f, 0), new Vector3(0.06f, 0.06f, 0.06f), new Color(1f, 0.15f, 0.1f));
		}
		b.Xf = Transform3D.Identity;
		Add(b);
	}

	// ------------------------------------------------------------------ light

	void BuildLights()
	{
		var fixtures = new MeshBuilder();
		foreach (var l in _def.Lights)
		{
			var (color, energy) = l.Color switch
			{
				"warm" => (new Color(1.0f, 0.62f, 0.3f), 17f),
				"dim" => (new Color(0.55f, 0.62f, 0.95f), 16f),
				"server" => (new Color(0.2f, 0.6f, 1.0f), 20f),
				"green" => (new Color(0.35f, 1.0f, 0.55f), 26f),
				"neon" => (new Color(1.0f, 0.3f, 0.85f), 6f),
				_ => (new Color(0.8f, 0.88f, 1.0f), 30f),
			};
			var pos = new Vector3(l.At.X + 0.5f, 2.75f, l.At.Y + 0.5f);
			if (l.Color == "neon")
			{
				// Over the atrium: the shaft's own glow, no fixture.
				AddChild(new OmniLight3D { Position = pos + new Vector3(0, -3, 0), LightColor = color, LightEnergy = 1.2f, OmniRange = l.Radius * 0.7f, LightVolumetricFogEnergy = 0f });
				continue;
			}
			// A pendant over the room: a cone of light down through the haze; only the lights the map asks for cast shadows.
			var spot = new SpotLight3D
			{
				Position = pos, RotationDegrees = new Vector3(-90, 0, 0), LightColor = color, LightEnergy = energy,
				SpotRange = 7f, SpotAngle = 66f, SpotAngleAttenuation = 1.2f, SpotAttenuation = 0.9f,
				ShadowEnabled = l.Shadows, ShadowBlur = 1.5f, LightVolumetricFogEnergy = 0.12f, LightSize = 0.15f, LightSpecular = 0f,
			};
			if (l.Flicker) _flicker.Add(spot);
			AddChild(spot);
			// A little fill so the room's edges aren't black.
			AddChild(new OmniLight3D { Position = pos + new Vector3(0, -0.6f, 0), LightColor = color, LightEnergy = 0.35f, OmniRange = l.Radius * 0.9f, LightVolumetricFogEnergy = 0f, LightSpecular = 0.05f });
			fixtures.Box("solid", pos + new Vector3(-0.012f, 0.1f, -0.012f), pos + new Vector3(0.012f, 0.9f, 0.012f), Props3D.DarkSteel);
			fixtures.Box("solid", pos + new Vector3(-0.3f, 0.08f, -0.22f), pos + new Vector3(0.3f, 0.16f, 0.22f), new Color(0.15f, 0.16f, 0.18f));
			fixtures.Box("emit", pos + new Vector3(-0.26f, 0.05f, -0.18f), pos + new Vector3(0.26f, 0.08f, 0.18f), color);
		}
		Add(fixtures, k => k == "emit" ? Shaders.Emit(1.3f) : Mat(k), GeometryInstance3D.ShadowCastingSetting.Off);

		// Small lights where things glow: desk lamps, every screen's spill, the lobby's neon, the reception strip.
		foreach (var p in _def.Props)
		{
			var c = new Vector3(p.At.X + p.Kind.W / 2f, 0, p.At.Y + p.Kind.H / 2f);
			switch (p.Kind.Id)
			{
				case "desk_exec":
					AddChild(new OmniLight3D { Position = new Vector3(p.At.X + p.Kind.W - 0.35f, 1.3f, p.At.Y + 0.3f), LightColor = new Color(1f, 0.7f, 0.38f), LightEnergy = 1.3f, OmniRange = 3.2f, LightVolumetricFogEnergy = 0.15f });
					break;
				case "desk":
				case "reception_desk":
					AddChild(new OmniLight3D { Position = c + new Vector3(0.2f, 1.05f, 0.1f), LightColor = new Color(0.4f, 1f, 0.55f), LightEnergy = 0.7f, OmniRange = 1.8f, LightVolumetricFogEnergy = 0f });
					if (p.Kind.Id == "reception_desk")
						AddChild(new OmniLight3D { Position = c + new Vector3(0, 0.15f, 0.8f), LightColor = new Color(0.3f, 0.9f, 1f), LightEnergy = 1.4f, OmniRange = 2.5f, LightVolumetricFogEnergy = 0.1f });
					break;
				case "vending_machine":
					AddChild(new OmniLight3D { Position = c + new Vector3(0, 1.2f, 0.9f), LightColor = new Color(0.6f, 0.85f, 1f), LightEnergy = 1.6f, OmniRange = 3f, LightVolumetricFogEnergy = 0f });
					break;
				case "neon_sign":
					AddChild(new OmniLight3D { Position = new Vector3(p.At.X + 0.5f, Height(p.At) < WallH ? 1.5f : 2.3f, p.At.Y + 1.6f), LightColor = new Color(1f, 0.25f, 0.75f), LightEnergy = 3.5f, OmniRange = 7f, LightVolumetricFogEnergy = 0.2f });
					break;
				case "cctv_wall":
					AddChild(new OmniLight3D { Position = c + new Vector3(0, 1.3f, 1.0f), LightColor = new Color(0.4f, 1f, 0.7f), LightEnergy = 2f, OmniRange = 4f, LightVolumetricFogEnergy = 0.15f });
					break;
				case "server_rack":
					if ((p.At.X + p.At.Y) % 4 == 3) AddChild(new OmniLight3D { Position = c + new Vector3(0, 1.2f, 0.9f), LightColor = new Color(0.25f, 0.6f, 1f), LightEnergy = 0.6f, OmniRange = 2.5f, LightVolumetricFogEnergy = 0f });
					break;
			}
		}
		foreach (var t in _def.Terminals)
			AddChild(new OmniLight3D { Position = new Vector3(t.At.X + 0.5f, 1.2f, t.At.Y + 0.9f), LightColor = new Color(0.4f, 1f, 0.55f), LightEnergy = 0.9f, OmniRange = 2f, LightVolumetricFogEnergy = 0f });

		// A ceiling that only casts shadows: the moon and the storm come in through the windows only.
		var f = _def.Floor;
		var ceiling = new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(f.W + 2, 0.2f, f.H + 2) },
			Position = new Vector3(f.W / 2f, 3.4f, f.H / 2f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
		};
		AddChild(ceiling);
		// The rest of the tower below us, as shadow only: the moon can't light the shaft from underneath.
		foreach (var (pos, size) in new[]
		{
			(new Vector3(f.W / 2f, -50, -1), new Vector3(f.W + 4, 100, 2)), (new Vector3(f.W / 2f, -50, f.H + 1), new Vector3(f.W + 4, 100, 2)),
			(new Vector3(-1, -50, f.H / 2f), new Vector3(2, 100, f.H + 4)), (new Vector3(f.W + 1, -50, f.H / 2f), new Vector3(2, 100, f.H + 4)),
		})
			AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = pos, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly });
		// The moon: shadows over what's on screen (the camera sits 20 m back), and nothing below our floor.
		_moon = new DirectionalLight3D
		{
			LightColor = new Color(0.45f, 0.58f, 1f), LightEnergy = 0.9f, ShadowEnabled = true, LightVolumetricFogEnergy = 2.5f, LightSpecular = 0.3f,
			DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal, DirectionalShadowMaxDistance = 30, DirectionalShadowFadeStart = 1f,
			ShadowBlur = 1.2f, LightCullMask = ~Below,
		};
		_moon.LookAtFromPosition(Vector3.Zero, new Vector3(0.3f, -0.42f, 1f), Vector3.Up);
		AddChild(_moon);

		// Dust in the light, drifting.
		var dust = new GpuParticles3D
		{
			Amount = 260, Lifetime = 14, Preprocess = 14, Position = new Vector3(f.W / 2f, 1.4f, f.H / 2f),
			VisibilityAabb = new Aabb(new Vector3(-f.W, -10, -f.H), new Vector3(f.W * 2, 20, f.H * 2)),
			ProcessMaterial = new ParticleProcessMaterial
			{
				EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(f.W / 2f, 1.3f, f.H / 2f),
				Gravity = new Vector3(0, -0.01f, 0), InitialVelocityMin = 0.02f, InitialVelocityMax = 0.08f, Direction = new Vector3(1, 0.3f, 0.2f), Spread = 180,
				TurbulenceEnabled = true, TurbulenceNoiseStrength = 0.4f, TurbulenceNoiseScale = 4f,
				Color = new Color(0.85f, 0.85f, 0.75f),
			},
			DrawPass1 = new QuadMesh { Size = new Vector2(0.035f, 0.035f), Material = Shaders.Dust() },
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
		};
		AddChild(dust);
	}

	readonly List<SpotLight3D> _flicker = [];

	void BuildSky()
	{
		// A thin haze through the rooms, so lamps and the moon leave shafts.
		var fl = _def.Floor;
		AddChild(new FogVolume
		{
			Position = new Vector3(fl.W / 2f, 1.5f, fl.H / 2f), Size = new Vector3(fl.W, 3f, fl.H), Shape = RenderingServer.FogVolumeShape.Box,
			Material = new FogMaterial { Density = 0.005f, Albedo = new Color(0.6f, 0.68f, 0.85f), EdgeFade = 0.1f },
		});
		// Straight down past the outer walls: the city, ninety-nine floors below.
		_city = Shaders.City();
		AddChild(new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(600, 600) }, MaterialOverride = _city,
			Position = new Vector3(fl.W / 2f, -140, fl.H / 2f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = Below,
		});
		// The tower's outer skin just below us, so the floor reads as a slab hung over the drop.
		var skin = new MeshBuilder();
		var dark = new Color(0.05f, 0.055f, 0.07f);
		skin.Box("solid", new(-0.3f, -6f, -0.3f), new(fl.W + 0.3f, 0f, 0f), dark);
		skin.Box("solid", new(-0.3f, -6f, fl.H), new(fl.W + 0.3f, 0f, fl.H + 0.3f), dark);
		skin.Box("solid", new(-0.3f, -6f, 0f), new(0f, 0f, fl.H), dark);
		skin.Box("solid", new(fl.W, -6f, 0f), new(fl.W + 0.3f, 0f, fl.H), dark);
		for (var x = 1; x < fl.W; x += 4)
		{
			skin.Box("emit", new(x, -4.2f, fl.H + 0.3f), new(x + 1.2f, -3.2f, fl.H + 0.32f), new Color(1f, 0.7f, 0.4f) * (x % 3 == 0 ? 1 : 0.3f));
			skin.Box("emit", new(fl.W + 0.3f, -4.2f, x % fl.H), new(fl.W + 0.32f, -3.2f, x % fl.H + 1.2f), new Color(0.5f, 0.8f, 1f) * (x % 5 == 0 ? 1 : 0.25f));
		}
		Add(skin, k => k == "emit" ? Shaders.Emit(1.5f) : Mat(k), GeometryInstance3D.ShadowCastingSetting.Off, Below);
		// Rain, falling past the walls on every side.
		var rainMat = Shaders.Dust();
		foreach (var (pos, ext) in new[]
		{
			(new Vector3(fl.W / 2f, -8, -6), new Vector3(fl.W / 2f + 8, 14, 5)), (new Vector3(fl.W / 2f, -8, fl.H + 6), new Vector3(fl.W / 2f + 8, 14, 5)),
			(new Vector3(-6, -8, fl.H / 2f), new Vector3(5, 14, fl.H / 2f)), (new Vector3(fl.W + 6, -8, fl.H / 2f), new Vector3(5, 14, fl.H / 2f)),
		})
			AddChild(new GpuParticles3D
			{
				Amount = 500, Lifetime = 1.6f, Preprocess = 2, Position = pos, VisibilityAabb = new Aabb(-ext * 2, ext * 4),
				ProcessMaterial = new ParticleProcessMaterial
				{
					EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = ext,
					Direction = new Vector3(0.15f, -1, 0.1f), Spread = 2, InitialVelocityMin = 16, InitialVelocityMax = 20, Gravity = Vector3.Zero,
					Color = new Color(0.45f, 0.55f, 0.75f),
				},
				DrawPass1 = new BoxMesh { Size = new Vector3(0.025f, 0.55f, 0.025f), Material = rainMat },
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			});
	}

	ShaderMaterial _city = null!;

	// ------------------------------------------------------------------ per frame

	/** Doors slide, LEDs change, lightning comes and goes. */
	public void Sync(Night? n, double delta)
	{
		if (n != null)
			for (var i = 0; i < _doors.Count; i++)
			{
				var (panel, led, door, horizontal, closed) = _doors[i];
				var open = door >= 0 && n.DoorOpen[door] > 0;
				var target = closed + (open ? (horizontal ? new Vector3(0.85f, 0, 0) : new Vector3(0, 0, 0.85f)) : Vector3.Zero);
				panel.Position = panel.Position.Lerp(target, 1f - MathF.Exp(-(float)delta * 10f));
				if (open == _ledOpen[i]) continue;
				_ledOpen[i] = open;
				led.MaterialOverride = LedMat(open);
			}

		// The storm: now and then the sky goes white and the moonlight floods in.
		_nextFlash -= delta;
		if (_nextFlash <= 0)
		{
			_flash = 0.35;
			_nextFlash = 9 + GD.Randf() * 18;
			Flashed?.Invoke();
		}
		var k = 0f;
		if (_flash > 0)
		{
			_flash -= delta;
			k = (float)(_flash > 0.22 ? 1 : _flash > 0.12 ? 0.25 : _flash > 0.05 ? 0.8 : 0);
		}
		_moon.LightEnergy = 0.9f + k * 6f;
		foreach (var fl in _flicker) fl.LightEnergy = GD.Randf() < 0.08f ? 4f : 30f;
		_skyline.SetShaderParameter("lightning", k);
		_city.SetShaderParameter("lightning", k);
	}

	public event Action? Flashed;

	/** Low quality: keep shadows on only the first few lights. */
	public void ShadowsOnly(int keep)
	{
		var i = 0;
		foreach (var c in GetChildren())
			if (c is Light3D l && l is not DirectionalLight3D && l.ShadowEnabled && i++ >= keep) l.ShadowEnabled = false;
	}

	static readonly Dictionary<bool, ShaderMaterial> Leds = [];

	/** The lock light: red, or green when open. */
	static ShaderMaterial LedMat(bool open)
	{
		if (!Leds.TryGetValue(open, out var m))
		{
			m = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial; render_mode specular_disabled, fog_disabled; uniform vec3 col : source_color; void fragment(){ ALBEDO = vec3(0.0); EMISSION = col * 4.0; }" } };
			m.SetShaderParameter("col", open ? new Color(0.2f, 1f, 0.4f) : new Color(1f, 0.15f, 0.1f));
			Leds[open] = m;
		}
		return m;
	}
}
