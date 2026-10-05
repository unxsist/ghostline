using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look;

/**
 * Floor 99 as a painted dollhouse, built from the same map the sim walks on (a cell is a metre).
 * The camera looks north-west, so every wall with a room north or west of it is cut down to its
 * base and the back walls stand full height: every room is open to you. Each area is painted in
 * its own colours (Paint), the light is painted on, and the atrium falls away floor by floor into
 * the dark.
 */
public partial class Stage : Node3D
{
	public const float WallH = 2.2f;
	/** Walls in front of a room are just their base: you see straight in. */
	public const float LowH = 0.3f;
	public const float FloorDrop = 4.2f;

	WorldDef _def = null!;
	readonly List<(Node3D Panel, MeshInstance3D Led, int Door, bool Horizontal, Vector3 Closed)> _doors = [];
	bool[] _ledOpen = [];
	ShaderMaterial? _city;
	double _nextFlash = 6;
	double _flash;
	/** The atrium shaft's floor plan (x, z in metres). */
	public Rect2 Atrium { get; private set; }

	public void Build(WorldDef def)
	{
		_def = def;
		Paint.Bake(def);
		var f = def.Floor;
		BuildFloors(f);
		BuildWalls(f);
		BuildAtrium(f);
		BuildProps();
		BuildSky();
	}

	static readonly Dictionary<string, ShaderMaterial> Mats = [];

	/** Materials by key: plain painted surfaces, glows, screens, glass, and each area's walls and floors. */
	ShaderMaterial Mat(string key)
	{
		if (Mats.TryGetValue(key, out var m)) return m;
		m = key switch
		{
			"emit" or "blink" => Paint.World(emit: 1.25f),
			"screen" => Paint.World(new Color(0.55f, 1f, 0.65f), emit: 1.1f),
			"window" => Paint.World(new Color(0.12f, 0.16f, 0.3f), emit: 1f),
			"glass" => Paint.Glass(),
			_ when key.StartsWith("wall:") => Wall(key[5..]),
			_ => Paint.World(),
		};
		Mats[key] = m;
		return m;
	}

	static ShaderMaterial Wall(string room)
	{
		var z = Paint.ZoneOf(room);
		return Paint.World(z.Wall, trim: z.Trim, wall: true);
	}

	MeshInstance3D Add(MeshBuilder b, Func<string, Material>? mat = null)
	{
		var mi = new MeshInstance3D { Mesh = b.Commit(mat ?? (k => Mat(k))), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
		AddChild(mi);
		return mi;
	}

	// ------------------------------------------------------------------ floors

	static int Pattern(string floor) => floor switch
	{
		"marble" => 1,
		"tile" => 2,
		"concrete" => 3,
		"carpet" => 4,
		"grate" => 5,
		_ => 0,
	};

	void BuildFloors(Ghostline.Sim.Floor f)
	{
		var byRoom = new Dictionary<int, MeshBuilder>();
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var t = f[c];
				if (t is Tile.Wall or Tile.Window or Tile.Void or Tile.Bridge or Tile.Elevator or Tile.Stairs) continue;
				var r = RoomNear(c);
				if (!byRoom.TryGetValue(r, out var b)) byRoom[r] = b = new MeshBuilder();
				b.Quad("f", new(x, 0, y + 1), new(x + 1, 0, y + 1), new(x + 1, 0, y), new(x, 0, y), Colors.White);
			}
		foreach (var (r, b) in byRoom)
		{
			var room = r >= 0 ? _def.Rooms[r] : null;
			var z = Paint.ZoneOf(room?.Id ?? "ring");
			var mat = Paint.World(z.Floor, Pattern(room?.Floor ?? "marble"));
			Add(b, _ => mat);
		}
	}

	/** The room a cell belongs to, or the one it faces (walls and doors take the room in front of them). */
	int RoomNear(Cell c)
	{
		var r = _def.Floor.RoomAt(c);
		if (r >= 0) return r;
		foreach (var d in (int[])[2, 0, 6, 4, 1, 3, 5, 7])
		{
			r = _def.Floor.RoomAt(c + ((Dir8)d).Step());
			if (r >= 0) return r;
		}
		return -1;
	}

	string RoomId(Cell c) => RoomNear(c) is var r and >= 0 ? _def.Rooms[r].Id : "ring";

	// ------------------------------------------------------------------ walls, glass, doors

	static bool WallLike(Tile t) => t is Tile.Wall or Tile.Window or Tile.Elevator;

	/** Ground you look across: a wall just south or east of it would hide it. */
	static bool Open(Tile t) => t is Tile.Floor or Tile.Threshold or Tile.Glass or Tile.Void or Tile.Bridge or Tile.Stairs or Tile.Door or Tile.LockedDoor;

	/** A wall with open floor north, west or north-west of it stands between you and a room: built as its base only. */
	float Height(Cell c)
	{
		var f = _def.Floor;
		return Open(f[new Cell(c.X, c.Y - 1)]) || Open(f[new Cell(c.X - 1, c.Y)]) || Open(f[new Cell(c.X - 1, c.Y - 1)]) ? LowH : WallH;
	}

	void BuildWalls(Ghostline.Sim.Floor f)
	{
		var walls = new MeshBuilder();
		var glass = new MeshBuilder();
		var frames = new MeshBuilder();
		var stairs = new MeshBuilder();
		var glow = new MeshBuilder();
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var t = f[c];
				var horizontal = WallLike(f[new Cell(x - 1, y)]) || WallLike(f[new Cell(x + 1, y)]);
				var top = Height(c);
				var wall = "wall:" + RoomId(c);
				switch (t)
				{
					case Tile.Wall:
					case Tile.Window when top < WallH:
						walls.Box(wall, new(x, 0, y), new(x + 1, top, y + 1), Colors.White);
						break;
					case Tile.Window:
						// A window onto Port Ossian: a sill, the night in the glass, a head.
						walls.Box(wall, new(x, 0, y), new(x + 1, 0.85f, y + 1), Colors.White);
						walls.Box(wall, new(x, 1.95f, y), new(x + 1, WallH, y + 1), Colors.White);
						frames.Box("solid", new(x, 0.85f, y + 0.4f), new(x + 0.06f, 1.95f, y + 0.6f), new Color(0.2f, 0.22f, 0.28f));
						frames.Box("window", new(x + 0.06f, 0.85f, y + 0.46f), new(x + 1, 1.95f, y + 0.54f), Colors.White);
						if ((x + y) % 3 == 0) frames.Box("emit", new(x + 0.3f, 1.3f, y + 0.55f), new(x + 0.42f, 1.42f, y + 0.56f), new Color(1f, 0.75f, 0.4f));
						break;
					case Tile.Elevator:
						walls.Box(wall, new(x, 0, y), new(x + 1, top, y + 1), new Color(0.78f, 0.8f, 0.86f));
						if (f[new Cell(x + 1, y)] != Tile.Elevator)
						{
							// The doors face east: a steel sill and a lit call strip on the floor say where.
							frames.Box("solid", new(x + 1, 0, y + 0.05f), new(x + 1.04f, top - 0.2f, y + 0.95f), new Color(0.7f, 0.72f, 0.78f));
							frames.Box("solid", new(x + 1, 0, y + 0.1f), new(x + 1.3f, 0.02f, y + 0.9f), new Color(0.55f, 0.58f, 0.64f));
							if (y % 2 == 0) glow.Box("emit", new(x + 1.02f, 0.02f, y + 0.85f), new(x + 1.12f, 0.04f, y + 1.15f), new Color(1f, 0.6f, 0.2f));
						}
						break;
					case Tile.Glass:
						var railing = Near(f, c, Tile.Void);
						var h = railing ? 1.0f : Math.Min(top, 1.6f);
						static bool Joins(Tile n) => n is Tile.Glass or Tile.Wall or Tile.Window or Tile.Door or Tile.LockedDoor;
						var along = Joins(f[new Cell(x - 1, y)]) || Joins(f[new Cell(x + 1, y)]);
						var (g0, g1) = along
							? (new Vector3(x, 0, y + 0.45f), new Vector3(x + 1, h, y + 0.55f))
							: (new Vector3(x + 0.45f, 0, y), new Vector3(x + 0.55f, h, y + 1));
						glass.Box("glass", g0, g1, Colors.White);
						frames.Box("solid", new(g0.X - 0.02f, h, g0.Z - 0.02f), new(g1.X + 0.02f, h + 0.05f, g1.Z + 0.02f), new Color(0.82f, 0.85f, 0.9f));
						frames.Box("solid", new(g0.X, 0, g0.Z), new(g1.X, 0.06f, g1.Z), new Color(0.3f, 0.32f, 0.38f));
						break;
					case Tile.Door or Tile.LockedDoor:
						Frame(frames, x, y, horizontal, top, Paint.ZoneOf(RoomId(c)).Trim);
						if (t == Tile.LockedDoor) LockedDoor(f, x, y, horizontal, top);
						break;
					case Tile.Stairs:
						// Up to the Crown Room: steps climbing west.
						var step = 6 - x;
						var rise = 0.15f + step * 0.2f;
						stairs.Box("solid", new(x, 0, y), new(x + 1, rise, y + 1), new Color(0.66f, 0.68f, 0.72f));
						break;
					case Tile.Bridge:
						glass.Box("glass", new(x, -0.08f, y), new(x + 1, 0f, y + 1), Colors.White);
						foreach (var (z0, z1) in new[] { (0f, 0.08f), (0.92f, 1f) })
						{
							var edge = z0 == 0 ? f[new Cell(x, y - 1)] != Tile.Bridge : f[new Cell(x, y + 1)] != Tile.Bridge;
							if (!edge) continue;
							frames.Box("solid", new(x, -0.3f, y + z0), new(x + 1, 0.02f, y + z1), new Color(0.32f, 0.35f, 0.42f));
							frames.Box("solid", new(x, 0.95f, y + z0), new(x + 1, 1.0f, y + z1), new Color(0.85f, 0.88f, 0.92f));
							if (x % 2 == 0) frames.Box("solid", new(x, 0f, y + z0), new(x + 0.05f, 0.95f, y + z0 + 0.05f), new Color(0.85f, 0.88f, 0.92f));
						}
						if (x % 3 == 0) glow.Box("emit", new(x + 0.4f, 0.01f, y + 0.15f), new(x + 0.6f, 0.03f, y + 0.85f), new Color(0.35f, 0.9f, 1f));
						break;
				}
			}
		Add(glow);
		Add(walls);
		Add(frames);
		Add(stairs);
		Add(glass);
	}

	static bool Near(Ghostline.Sim.Floor f, Cell c, Tile t)
	{
		for (var d = 0; d < 8; d++) if (f[c + ((Dir8)d).Step()] == t) return true;
		return false;
	}

	/** A door frame `h` tall, in the area's trim colour. */
	static void Frame(MeshBuilder b, int x, int y, bool horizontal, float h, Color trim)
	{
		var post = trim.Darkened(0.2f);
		h = Math.Max(h, 0.4f);
		if (horizontal)
		{
			b.Box("solid", new(x, 0, y + 0.3f), new(x + 0.1f, h, y + 0.7f), post);
			b.Box("solid", new(x + 0.9f, 0, y + 0.3f), new(x + 1, h, y + 0.7f), post);
		}
		else
		{
			b.Box("solid", new(x + 0.3f, 0, y), new(x + 0.7f, h, y + 0.1f), post);
			b.Box("solid", new(x + 0.3f, 0, y + 0.9f), new(x + 0.7f, h, y + 1), post);
		}
	}

	/** A sliding steel slab as tall as its frame, its lock light on top where the camera sees it. */
	void LockedDoor(Ghostline.Sim.Floor f, int x, int y, bool horizontal, float h)
	{
		var b = new MeshBuilder();
		var steel = new Color(0.62f, 0.66f, 0.72f);
		var tall = Math.Max(h, 0.4f) - 0.04f;
		var size = horizontal ? new Vector3(0.82f, tall, 0.12f) : new Vector3(0.12f, tall, 0.82f);
		b.BoxC("solid", new Vector3(0, tall / 2, 0), size, steel);
		b.BoxC("solid", new Vector3(0, tall * 0.55f, 0), horizontal ? new Vector3(0.6f, 0.05f, 0.14f) : new Vector3(0.14f, 0.05f, 0.6f), new Color(0.3f, 0.32f, 0.38f));
		var panel = new Node3D();
		panel.AddChild(new MeshInstance3D { Mesh = b.Commit(k => Mat(k)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
		var closed = new Vector3(x + 0.5f, 0, y + 0.5f);
		panel.Position = closed;
		AddChild(panel);
		var led = new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.08f, 0.14f) },
			MaterialOverride = LedMat(false),
			Position = horizontal ? new Vector3(x + 0.95f, Math.Max(h, 0.4f) + 0.04f, y + 0.5f) : new Vector3(x + 0.5f, Math.Max(h, 0.4f) + 0.04f, y + 0.95f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
		};
		AddChild(led);
		_doors.Add((panel, led, f.DoorAt(new Cell(x, y)), horizontal, closed));
		_ledOpen = new bool[_doors.Count];
	}

	// ------------------------------------------------------------------ the atrium

	void BuildAtrium(Ghostline.Sim.Floor f)
	{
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
		var rnd = new Random(99);
		const float R = 1.2f;
		Atrium = new Rect2(x0 - R - 0.5f, z0 - R - 0.5f, x1 - x0 + 2 * R + 1f, z1 - z0 + 2 * R + 1f);
		// The edge of our own slab, seen from the void.
		slabs.Box("solid", new(x0, -0.5f, z0), new(x1, 0f, z0 + 0.02f), new Color(0.75f, 0.78f, 0.84f));
		for (var k = 1; k <= 8; k++)
		{
			var top = -k * FloorDrop;
			var stone = new Color(0.7f, 0.72f, 0.78f);
			slabs.Box("solid", new(x0 - R, top - 0.4f, z0 - R), new(x1 + R, top, z0), stone);
			slabs.Box("solid", new(x0 - R, top - 0.4f, z1), new(x1 + R, top, z1 + R), stone);
			slabs.Box("solid", new(x0 - R, top - 0.4f, z0), new(x0, top, z1), stone);
			slabs.Box("solid", new(x1, top - 0.4f, z0), new(x1 + R, top, z1), stone);
			// The far walls of each floor below, with lit windows.
			var wallCol = new Color(0.55f, 0.58f, 0.66f);
			slabs.Box("solid", new(x0 - R, top, z0 - R - 0.2f), new(x1 + R, top + FloorDrop - 0.4f, z0 - R), wallCol);
			slabs.Box("solid", new(x0 - R - 0.2f, top, z0 - R), new(x0 - R, top + FloorDrop - 0.4f, z1 + R), wallCol);
			// Each floor below: its slab edge in a pale band, and a row of office windows, some lit.
			slabs.Box("solid", new(x0 - R, top + FloorDrop - 0.7f, z0 - R - 0.01f), new(x1 + R, top + FloorDrop - 0.4f, z0 - R + 0.02f), new Color(0.82f, 0.84f, 0.88f));
			slabs.Box("solid", new(x0 - R - 0.01f, top + FloorDrop - 0.7f, z0 - R), new(x0 - R + 0.02f, top + FloorDrop - 0.4f, z1 + R), new Color(0.82f, 0.84f, 0.88f));
			for (var wx = x0 - R + 0.3f; wx < x1 + R - 0.6f; wx += 0.8f)
			{
				var lit = rnd.NextSingle() < 0.45f;
				var col = !lit ? new Color(0.2f, 0.24f, 0.34f) : rnd.Next(5) == 0 ? new Color(0.5f, 0.92f, 1f) : rnd.Next(9) == 0 ? new Color(1f, 0.45f, 0.78f) : new Color(1f, 0.82f, 0.5f);
				(lit ? glow : slabs).Box(lit ? "emit" : "solid", new(wx, top + 1.1f, z0 - R), new(wx + 0.5f, top + 2.1f, z0 - R + 0.03f), col);
			}
			for (var wz = z0 - R + 0.3f; wz < z1 + R - 0.6f; wz += 0.8f)
			{
				var lit = rnd.NextSingle() < 0.45f;
				var col = !lit ? new Color(0.2f, 0.24f, 0.34f) : rnd.Next(5) == 0 ? new Color(0.5f, 0.92f, 1f) : new Color(1f, 0.82f, 0.5f);
				(lit ? glow : slabs).Box(lit ? "emit" : "solid", new(x0 - R, top + 1.1f, wz), new(x0 - R + 0.03f, top + 2.1f, wz + 0.5f), col);
			}
			// Railings with a lit edge.
			var edge = rnd.Next(4) == 0 ? new Color(1f, 0.4f, 0.75f) : new Color(0.4f, 0.85f, 1f);
			glow.Box("emit", new(x0, top - 0.04f, z1), new(x1, top, z1 + 0.04f), edge);
			glow.Box("emit", new(x1, top - 0.04f, z0), new(x1 + 0.04f, top, z1), edge);
			if (k % 3 == 1)
			{
				var bz = z0 + 2 + rnd.Next(z1 - z0 - 4);
				slabs.Box("solid", new(x0, top - 0.3f, bz), new(x1, top, bz + 1.6f), stone.Darkened(0.15f));
				glow.Box("emit", new(x0, top + 0.01f, bz + 0.7f), new(x1, top + 0.03f, bz + 0.9f), new Color(0.35f, 0.9f, 1f));
			}
		}
		Add(slabs);
		Add(glow);
		// The bottom of the shaft, far down: the Warrens' warm glow.
		var floorDeep = new MeshBuilder();
		floorDeep.Box("emit", new(x0 - R, -9 * FloorDrop - 0.2f, z0 - R), new(x1 + R, -9 * FloorDrop, z1 + R), new Color(0.35f, 0.14f, 0.08f));
		Add(floorDeep);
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
				// Posters and signs hang on back walls only; a cut wall has nowhere to hang them.
				if (Height(p.At) < WallH) continue;
				b.Xf = new Transform3D(Basis.Identity, new Vector3(p.At.X, 0, p.At.Y));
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
			// A camera on a short post at the wall: grey housing, a red eye.
			var at = new Vector3(c.At.X + 0.5f, 2.0f, c.At.Y + 0.5f);
			var step = c.Facing.Step();
			b.Xf = Transform3D.Identity;
			b.BoxC("solid", at, new Vector3(0.28f, 0.2f, 0.28f), new Color(0.82f, 0.84f, 0.88f));
			b.BoxC("blink", at + new Vector3(step.X, 0, step.Y) * 0.15f + new Vector3(0, 0.03f, 0), new Vector3(0.08f, 0.08f, 0.08f), new Color(1f, 0.2f, 0.15f));
		}
		b.Xf = Transform3D.Identity;
		Add(b);
	}

	// ------------------------------------------------------------------ outside

	void BuildSky()
	{
		var fl = _def.Floor;
		// Straight down past the outer walls: the city, ninety-nine floors below.
		_city = Shaders.City();
		AddChild(new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(600, 600) }, MaterialOverride = _city,
			Position = new Vector3(fl.W / 2f, -140, fl.H / 2f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
		});
		// The tower's face below our floor on the south side, the one the camera sees.
		var skin = new MeshBuilder();
		skin.Box("solid", new(-0.3f, -0.6f, fl.H), new(fl.W + 0.3f, 0f, fl.H + 0.3f), new Color(0.55f, 0.58f, 0.66f));
		skin.Box("solid", new(fl.W, -0.6f, -0.3f), new(fl.W + 0.3f, 0f, fl.H), new Color(0.55f, 0.58f, 0.66f));
		Add(skin);
	}

	// ------------------------------------------------------------------ per frame

	/** Doors slide, LEDs change, lightning comes and goes over the city. */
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
		_city?.SetShaderParameter("lightning", k);
	}

	public event Action? Flashed;

	/** Nothing casts shadows in the painted look; kept for the quality ladder. */
	public void ShadowsOnly(int keep) { }

	static readonly Dictionary<bool, ShaderMaterial> Leds = [];

	/** The lock light: red, or green when open. */
	static ShaderMaterial LedMat(bool open)
	{
		if (!Leds.TryGetValue(open, out var m))
		{
			m = Paint.World(open ? new Color(0.3f, 1f, 0.45f) : new Color(1f, 0.2f, 0.15f), emit: 1.3f);
			Leds[open] = m;
		}
		return m;
	}
}
