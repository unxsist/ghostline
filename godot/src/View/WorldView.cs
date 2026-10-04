using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.PixelGen;
using Ghostline.Sim;
using Godot;
using PFloor = Ghostline.PixelGen.Floor;
using SimFloor = Ghostline.Sim.Floor;

namespace Ghostline.View;

/**
 * The world, drawn at 640x360-ish into a SubViewport and scaled up by whole pixels: the floor,
 * y-sorted walls, props and people, 2D lights with shadows over normal-mapped pixel art, vision
 * cones, and the overlays for hopping. It only reads the Night; it never changes it.
 */
public partial class WorldView : SubViewportContainer
{
	public const int Px = 16;
	public const int Shrink = 2;

	public SubViewport Port { get; private set; } = null!;
	public Camera2D Cam { get; private set; } = null!;
	Node2D _world = null!;
	FloorDraw _floor = null!;
	Node2D _actors = null!;
	ConeDraw _cones = null!;
	public OverlayDraw Overlay { get; private set; } = null!;
	CanvasModulate _ambient = null!;
	ColorRect _cctv = null!;

	WorldDef _def = null!;
	Night? _night;
	readonly List<AgentSprite> _agents = [];
	readonly List<(Sprite2D Sprite, int Door, bool Horizontal)> _doors = [];
	readonly List<(PointLight2D Light, float Energy, bool Flicker, int Seed)> _lights = [];
	readonly List<Sprite2D> _cameraSprites = [];
	Vector2 _camPos;
	bool _camSnap = true;

	/** Replaying CCTV footage instead of the live night. */
	public bool Replay { get; private set; }

	public override void _Ready()
	{
		Stretch = true;
		StretchShrink = Shrink;
		TextureFilter = TextureFilterEnum.Nearest;
		SetAnchorsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
		Port = new SubViewport
		{
			Disable3D = true, Snap2DTransformsToPixel = true, Snap2DVerticesToPixel = true,
			CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest,
			HandleInputLocally = false,
		};
		AddChild(Port);
		_world = new Node2D { Name = "World" };
		Port.AddChild(_world);
		_ambient = new CanvasModulate { Color = new Color(0.20f, 0.23f, 0.32f) };
		_world.AddChild(_ambient);
		_floor = new FloorDraw { ZIndex = -10 };
		_world.AddChild(_floor);
		_cones = new ConeDraw { ZIndex = -5, Material = Unshaded() };
		_world.AddChild(_cones);
		_actors = new Node2D { Name = "Actors", YSortEnabled = true };
		_world.AddChild(_actors);
		Overlay = new OverlayDraw { ZIndex = 20, Material = Unshaded() };
		_world.AddChild(Overlay);
		Cam = new Camera2D();
		_world.AddChild(Cam);
		Cam.MakeCurrent();

		// The CCTV look for footage: a green, scanlined screen over the whole view.
		var layer = new CanvasLayer { Layer = 5 };
		Port.AddChild(layer);
		_cctv = new ColorRect { Visible = false, MouseFilter = MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = new Shader { Code = CctvShader } } };
		_cctv.SetAnchorsPreset(LayoutPreset.FullRect);
		layer.AddChild(_cctv);
	}

	static CanvasItemMaterial Unshaded() => new() { LightMode = CanvasItemMaterial.LightModeEnum.Unshaded };
	static CanvasItemMaterial Additive() => new() { LightMode = CanvasItemMaterial.LightModeEnum.Unshaded, BlendMode = CanvasItemMaterial.BlendModeEnum.Add };

	public static Vector2 CellCentre(Cell c) => new(c.X * Px + Px / 2, c.Y * Px + Px / 2);
	public static Vector2 FromQ8(int x, int y) => new(x * Px / 256f, y * Px / 256f);

	/** Build the static floor once: tiles, walls, doors, props, lights, occluders, cameras. */
	public void Build(WorldDef def)
	{
		_def = def;
		var f = def.Floor;
		_floor.Setup(def);

		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var t = f[c];
				Art.Lit? lit = t switch
				{
					Tile.Wall => WallLike(f[new Cell(x, y + 1)]) ? Art.Get("walltop", Tiles.WallTop) : Art.Get($"wallfront:{BelowFloor(c)}", () => Tiles.WallFront(BelowFloor(c))),
					Tile.Window => WallLike(f[new Cell(x, y + 1)]) ? Art.Get("walltop", Tiles.WallTop) : Art.Get("window", Tiles.Window),
					Tile.Glass => Art.Get("glass", Tiles.Glass),
					Tile.Elevator => Art.Get($"elevator:{y % 2}", () => Tiles.Elevator(y % 2)),
					_ => null,
				};
				if (lit != null) AddTile(lit, c);
				if (t is Tile.LockedDoor)
				{
					var horizontal = WallLike(f[new Cell(x - 1, y)]) && WallLike(f[new Cell(x + 1, y)]);
					var s = AddTile(DoorArt(horizontal, false), c);
					_doors.Add((s, f.DoorAt(c), horizontal));
				}
				else if (t is Tile.Door)
				{
					var horizontal = WallLike(f[new Cell(x - 1, y)]) && WallLike(f[new Cell(x + 1, y)]);
					AddTile(horizontal ? Art.Get("door:open", () => Tiles.Door(true, false)) : Art.Get("doorside:open", () => Tiles.DoorSide(true, false)), c);
				}
			}

		foreach (var p in def.Props) AddProp(Art.Prop(p.Kind.Id), p.At, p.Kind.W, p.Kind.H, p.Kind.Wall);
		foreach (var t in def.Terminals) AddProp(Art.Prop("terminal"), t.At, 1, 1, false);
		foreach (var cam in def.Cameras)
		{
			var lit = Art.Prop($"camera_{cam.Facing}");
			var s = MakeSprite(lit);
			s.Position = new Vector2(cam.At.X * Px + Px / 2, cam.At.Y * Px + 3);
			_actors.AddChild(s);
			_cameraSprites.Add(s);
		}

		var lightTex = Art.LightTexture();
		var seed = 0;
		foreach (var l in def.Lights)
		{
			var (color, energy) = l.Color switch
			{
				"warm" => (new Color(1.0f, 0.78f, 0.52f), 1.1f),
				"dim" => (new Color(0.62f, 0.68f, 0.8f), 0.6f),
				"server" => (new Color(0.3f, 0.75f, 1.0f), 1.2f),
				"green" => (new Color(0.45f, 1.0f, 0.55f), 0.9f),
				"neon" => (new Color(0.85f, 0.35f, 1.0f), 0.9f),
				_ => (new Color(0.78f, 0.88f, 1.0f), 1.0f),
			};
			var light = new PointLight2D
			{
				Texture = lightTex, TextureScale = l.Radius * Px * 2f / 256f, Color = color, Energy = energy,
				ShadowEnabled = l.Shadows, ShadowFilter = Light2D.ShadowFilterEnum.Pcf5, ShadowFilterSmooth = 1.5f,
				Height = 40, Position = CellCentre(l.At),
			};
			_world.AddChild(light);
			_lights.Add((light, energy, l.Flicker, seed++));
		}

		// Shadows come from the walls' footprints, merged along each row.
		for (var y = 0; y < f.H; y++)
		{
			var x = 0;
			while (x < f.W)
			{
				if (!Occludes(f[new Cell(x, y)])) { x++; continue; }
				var x0 = x;
				while (x < f.W && Occludes(f[new Cell(x, y)])) x++;
				var occ = new LightOccluder2D
				{
					Occluder = new OccluderPolygon2D
					{
						Polygon = [new(x0 * Px, y * Px), new(x * Px, y * Px), new(x * Px, (y + 1) * Px), new(x0 * Px, (y + 1) * Px)],
					},
				};
				_world.AddChild(occ);
			}
		}
	}

	static bool WallLike(Tile t) => t is Tile.Wall or Tile.Window or Tile.Elevator;
	static bool Occludes(Tile t) => t is Tile.Wall or Tile.Window or Tile.Elevator;

	PFloor BelowFloor(Cell c)
	{
		var below = new Cell(c.X, c.Y + 1);
		var r = _def.Floor.RoomAt(below);
		return r >= 0 ? FloorOf(_def.Rooms[r].Floor) : PFloor.Marble;
	}

	public static PFloor FloorOf(string s) => s switch
	{
		"tile" => PFloor.Tile, "concrete" => PFloor.Concrete, "carpet" => PFloor.Carpet, "grate" => PFloor.Grate, _ => PFloor.Marble,
	};

	static Art.Lit DoorArt(bool horizontal, bool open) =>
		horizontal ? Art.Get($"door:{open}:locked", () => Tiles.Door(open, true)) : Art.Get($"doorside:{open}:locked", () => Tiles.DoorSide(open, true));

	Sprite2D AddTile(Art.Lit lit, Cell c)
	{
		var s = MakeSprite(lit, anchored: false);
		s.Position = new Vector2(c.X * Px, (c.Y + 1) * Px);
		s.Offset = new Vector2(0, -lit.H);
		if (s.GetChildCount() > 0 && s.GetChild(0) is Sprite2D glow) glow.Offset = s.Offset;
		_actors.AddChild(s);
		return s;
	}

	void AddProp(Art.Lit lit, Cell at, int w, int h, bool wall)
	{
		var s = MakeSprite(lit);
		s.Position = wall
			? new Vector2(at.X * Px + w * Px / 2, (at.Y + 1) * Px - 3 + 0.5f)
			: new Vector2(at.X * Px + w * Px / 2, (at.Y + h) * Px);
		_actors.AddChild(s);
	}

	/** A lit sprite (albedo + normals) with its unlit glow layer on top. */
	static Sprite2D MakeSprite(Art.Lit lit, bool anchored = true)
	{
		var s = new Sprite2D { Texture = lit.Texture, Centered = false };
		if (anchored) s.Offset = new Vector2(-lit.AnchorX, -lit.AnchorY);
		if (lit.Glow != null) s.AddChild(new Sprite2D { Texture = lit.Glow, Centered = false, Offset = s.Offset, Material = Additive() });
		return s;
	}

	/** Bind a fresh night: one sprite per agent. */
	public void Bind(Night night)
	{
		_night = night;
		foreach (var a in _agents) a.QueueFree();
		_agents.Clear();
		foreach (var a in night.Agents)
		{
			var look = a.Kind switch
			{
				AgentKind.Body => new CharacterLook("agent", 2, 0, 0, 0, 0, 1, false, 7),
				AgentKind.Shooter => new CharacterLook("shooter", 1, 3, 1, 0, 2, 1, false, 13),
				_ => new CharacterLook(a.Role, a.Def!.Look.Skin, a.Def.Look.Hair, a.Def.Look.HairColor, a.Def.Look.Outfit, a.Def.Look.Accent, a.Def.Look.Build, a.Armed, a.Index),
			};
			var sprite = new AgentSprite(Art.Character(look));
			_actors.AddChild(sprite);
			_agents.Add(sprite);
		}
		_cones.Bind(night);
		Overlay.Bind(night);
		_camSnap = true;
		SetReplay(false);
	}

	public AgentSprite AgentSprite(int i) => _agents[i];

	/** Per frame: move sprites to the sim's positions, animate, light, follow your eyes. */
	public void Sync(double delta, bool aiming)
	{
		if (_night is not { } n || Replay) return;
		var tick = n.Tick;
		for (var i = 0; i < n.Agents.Count; i++)
		{
			var a = n.Agents[i];
			var s = _agents[i];
			s.Visible = a.Present;
			if (!a.Present) continue;
			s.Show(FromQ8(a.X, a.Y), a.Pose, a.Facing, tick + i * 7);
			var possessed = n.Ghost.Kind == HostKind.Agent && n.Ghost.Index == i && !n.Ghost.InBody;
			s.SetRim(possessed ? 1 : 0, n.Ghost.Struggle > 0);
		}
		for (var d = 0; d < _doors.Count; d++)
		{
			var (sprite, door, horizontal) = _doors[d];
			var open = door >= 0 && n.DoorOpen[door] > 0;
			sprite.Texture = DoorArt(horizontal, open).Texture;
		}
		for (var c = 0; c < _cameraSprites.Count; c++)
			_cameraSprites[c].Modulate = n.Ghost.Kind == HostKind.Camera && n.Ghost.Index == c ? new Color(0.6f, 1.6f, 1.8f) : Colors.White;
		foreach (var (light, energy, flicker, seed) in _lights)
			if (flicker) light.Energy = energy * (Rng.Range(1, seed, 9, tick / 3, 10) < 2 ? 0.25f : 1f);

		// The camera follows your eyes, snapped to whole pixels.
		var eyes = n.Ghost.Kind == HostKind.Camera ? CellCentre(n.World.Cameras[n.Ghost.Index].At)
			: n.Host is { } h ? FromQ8(h.X, h.Y) : CellCentre(n.Eyes);
		_camPos = _camSnap ? eyes : _camPos.Lerp(eyes, 1f - MathF.Exp(-(float)delta * 6f));
		_camSnap = false;
		Cam.Position = _camPos.Round();
		_cones.QueueRedraw();
		Overlay.Aiming = aiming;
		Overlay.QueueRedraw();
	}

	/** World pixel coordinates to the main window's canvas coordinates (for UI bubbles). */
	public Vector2 WorldToScreen(Vector2 world)
	{
		var canvas = Port.CanvasTransform * world;
		return GetGlobalTransformWithCanvas() * (canvas * Shrink);
	}

	public Vector2 ScreenToWorld(Vector2 screen)
	{
		var local = GetGlobalTransformWithCanvas().AffineInverse() * screen / Shrink;
		return Port.CanvasTransform.AffineInverse() * local;
	}

	public void Noise(Vector2 at, float radiusCells) => Overlay.Ring(at, radiusCells * Px);

	// ------------------------------------------------------------------ CCTV footage replay

	public void SetReplay(bool on)
	{
		Replay = on;
		_cctv.Visible = on;
		_cones.Visible = !on;
		Overlay.Visible = !on;
	}

	/** Show one recorded frame of the 22:03 footage, seen from a fixed camera. */
	public void ShowFootage(FootageAgent[] frame, Vector2 camAt, long tick)
	{
		if (_night is not { } n) return;
		foreach (var s in _agents) s.Visible = false;
		foreach (var f in frame)
		{
			var s = _agents[f.Index];
			s.Visible = true;
			s.Show(FromQ8(f.X, f.Y), f.Pose, f.Facing, tick);
			s.SetRim(0, false);
		}
		Cam.Position = camAt.Round();
		((ShaderMaterial)_cctv.Material).SetShaderParameter("time", (float)tick / Night.TPS);
	}

	const string CctvShader = """
		shader_type canvas_item;
		uniform sampler2D screen : hint_screen_texture, filter_nearest;
		uniform float time = 0.0;
		void fragment() {
			vec3 c = texture(screen, SCREEN_UV).rgb;
			float l = dot(c, vec3(0.3, 0.55, 0.15));
			float scan = 0.82 + 0.18 * step(0.5, fract(FRAGCOORD.y * 0.5));
			float noise = fract(sin(dot(floor(FRAGCOORD.xy * 0.5) + floor(time * 12.0), vec2(12.9898, 78.233))) * 43758.5453);
			float v = (l * 1.6 + 0.06) * scan + (noise - 0.5) * 0.08;
			float edge = smoothstep(0.75, 0.35, distance(SCREEN_UV, vec2(0.5)));
			COLOR = vec4(vec3(0.35, 1.0, 0.55) * v * mix(0.55, 1.0, edge), 1.0);
		}
		""";
}

/** The floor tiles, drawn in one pass under everything (normal-mapped, so lights shade them). */
public partial class FloorDraw : Node2D
{
	WorldDef _def = null!;

	public void Setup(WorldDef def)
	{
		_def = def;
		QueueRedraw();
	}

	public override void _Draw()
	{
		if (_def == null) return;
		var f = _def.Floor;
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				var v = (x * 7 + y * 13) & 3;
				var t = f[c];
				Art.Lit? lit = t switch
				{
					Tile.Void => Art.Get($"void:{v}", () => Tiles.Void(v)),
					Tile.Bridge => Art.Get($"bridge:{v & 1}", () => Tiles.Bridge(v & 1)),
					Tile.Stairs => Art.Get($"stairs:{y % 2}", () => Tiles.Stairs(y % 2)),
					Tile.Floor => Art.FloorTile(WorldView.FloorOf(RoomFloor(c)), v),
					Tile.Threshold => Art.Get("threshold", Tiles.Threshold),
					Tile.Door or Tile.LockedDoor => Art.FloorTile(WorldView.FloorOf(RoomFloor(c)), v),
					_ => null,
				};
				if (lit != null) DrawTexture(lit.Texture, new Vector2(x * WorldView.Px, y * WorldView.Px));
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
}
