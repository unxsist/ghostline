using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Look;
using Ghostline.Sim;
using Godot;

namespace Ghostline.View;

/**
 * The world, rendered as real 3D at a low resolution and shown scaled up by whole pixels: the
 * pixel-art look comes from the resolution, the banded light, the outlines and the dither, not
 * from sprites. The camera looks straight north (walls run along the pixel grid), snaps to the
 * texel grid, and the display shifts by the leftover in whole screen pixels, so scrolling is
 * smooth but pixels never swim. It only reads the Night; it never changes it.
 *
 * The rest of the game speaks in "world pixels" (16 per cell, the sim's plane); this view turns
 * them into metres.
 */
public partial class WorldView : Control
{
	public const int Px = 16;
	public const float PxPerMetre = 32f;
	public const float Pitch = 55f;
	/** Straight on: the camera looks north, so walls and corridors are exact pixel rows and columns. */
	public const float Yaw = 0f;
	/** How far back the camera sits along its view (metres): just clear of everything in the room. */
	const float Back = 20f;
	const float Texel = 1f / PxPerMetre;

	SubViewport _port = null!;
	Node2D _screen = null!;
	TextureRect _display = null!;
	Camera3D _cam = null!;
	Node3D _root = null!;
	Stage _stage = null!;
	ShaderMaterial _post = null!;
	public Marks Overlay { get; private set; } = null!;
	readonly List<Person3D> _people = [];
	WorldDef _def = null!;
	Night? _night;
	int _scale = 2;
	int _zoom = 1;
	Vector3 _focus;
	bool _snap = true;
	float _meshMode;
	float _glitch;
	Vector2 _offset;
	float _shake;
	float _hurt;
	float _meshHold;
	bool _attract;
	float _attractT;
	Godot.Environment _env = null!;
	Label _fps = null!;
	double _fpsAcc;
	int _fpsFrames;
	bool _fpsClean = true;
	ulong _lastTick, _born;
	int _quality = 2;

	public bool Replay { get; private set; }
	/** When set, the camera frames this spot instead of your eyes (cinematic beats). */
	public Vector3? FocusOverride;
	public event Action? Lightning;

	public override void _Ready()
	{
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
		ClipContents = true;
		_port = new SubViewport
		{
			OwnWorld3D = true, Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Always, PositionalShadowAtlasSize = 2048,
		};
		AddChild(_port);
		// The display lives in real screen pixels: this node undoes the canvas stretch, so whole-pixel offsets stay whole.
		_screen = new Node2D();
		AddChild(_screen);
		_display = new TextureRect { Texture = _port.GetTexture(), TextureFilter = TextureFilterEnum.Nearest, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
		_screen.AddChild(_display);

		_root = new Node3D();
		_port.AddChild(_root);
		var env = MakeEnvironment();
		if (Main.Args.ContainsKey("nossr")) env.SsrEnabled = false;
		if (Main.Args.ContainsKey("noglow")) env.GlowEnabled = false;
		if (Main.Args.ContainsKey("nofog")) env.VolumetricFogEnabled = false;
		_env = env;
		_root.AddChild(new WorldEnvironment { Environment = env });
		_cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 12, Far = 300, Near = 0.05f };
		_root.AddChild(_cam);
		_post = Shaders.Post();
		_cam.AddChild(new MeshInstance3D
		{
			Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = _post, ExtraCullMargin = 16384,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(0, 0, -1),
			Visible = !Main.Args.ContainsKey("nopost"),
		});
		_stage = new Stage();
		_root.AddChild(_stage);
		_stage.Flashed += () => Lightning?.Invoke();
		Overlay = new Marks();
		_root.AddChild(Overlay);
		_fps = new Label { Visible = false, Position = new Vector2(8, 8), MouseFilter = MouseFilterEnum.Ignore };
		_fps.AddThemeColorOverride("font_color", new Color(0.45f, 0.95f, 1f));
		AddChild(_fps);
		_born = _lastTick = Time.GetTicksUsec();
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F3 }) _fps.Visible = !_fps.Visible;
	}

	/**
	 * Keep it smooth on whatever it runs on: measure the real frame rate once things settle (after
	 * five seconds, never while time is slowed), and drop the expensive effects (bounce light,
	 * reflections, then haze and AO) if it can't keep up. F3 shows the numbers.
	 */
	void Quality()
	{
		var now = Time.GetTicksUsec();
		var real = (now - _lastTick) / 1e6;
		_lastTick = now;
		if (Engine.TimeScale < 1) _fpsClean = false;
		_fpsAcc += real;
		_fpsFrames++;
		if (_fpsAcc < 1.0) return;
		var fps = _fpsFrames / _fpsAcc;
		var clean = _fpsClean && now - _born > 5_000_000;
		_fpsAcc = 0;
		_fpsFrames = 0;
		_fpsClean = true;
		var rid = _port.GetViewportRid();
		long Draws(RenderingServer.ViewportRenderInfoType t) => RenderingServer.ViewportGetRenderInfo(rid, t, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
		var (seen, shadow) = (Draws(RenderingServer.ViewportRenderInfoType.Visible), Draws(RenderingServer.ViewportRenderInfoType.Shadow));
		_fps.Text = $"{fps:0} fps  {_port.Size.X}x{_port.Size.Y} x{_scale}  quality {_quality}\n{seen + shadow} draws ({seen} seen, {shadow} shadow)";
		if (Main.Args.ContainsKey("stats")) GD.Print($"[stats] {_fps.Text.Replace('\n', ' ')}");
		if (!clean || Main.Args.ContainsKey("shot") || Main.Args.ContainsKey("tour")) return;
		if (fps < 40 && _quality == 2)
		{
			_quality = 1;
			_env.SsilEnabled = false;
			_env.SsrEnabled = false;
			GD.Print($"[quality] {fps:0} fps: bounce light and reflections off");
		}
		else if (fps < 26 && _quality == 1)
		{
			_quality = 0;
			_env.VolumetricFogEnabled = false;
			_env.SsaoEnabled = false;
			_stage.ShadowsOnly(4);
			GD.Print($"[quality] {fps:0} fps: haze, AO and most shadows off");
		}
	}

	static Godot.Environment MakeEnvironment() => new()
	{
		BackgroundMode = Godot.Environment.BGMode.Color,
		BackgroundColor = new Color(0.008f, 0.01f, 0.02f),
		AmbientLightSource = Godot.Environment.AmbientSource.Color,
		AmbientLightColor = new Color(0.25f, 0.3f, 0.55f),
		AmbientLightEnergy = 0.85f,
		TonemapMode = Godot.Environment.ToneMapper.Agx,
		TonemapExposure = 1.25f,
		GlowEnabled = true,
		GlowIntensity = 0.7f,
		GlowStrength = 1.0f,
		GlowBloom = 0.02f,
		GlowHdrThreshold = 1.2f,
		GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Additive,
		SsaoEnabled = true,
		SsaoRadius = 1.2f,
		SsaoIntensity = 2.0f,
		SsilEnabled = true,
		SsilRadius = 4f,
		SsilIntensity = 1.4f,
		SsrEnabled = true,
		SsrMaxSteps = 48,
		SsrFadeIn = 0.15f,
		SsrFadeOut = 2.0f,
		VolumetricFogEnabled = true,
		VolumetricFogDensity = 0.0f,
		VolumetricFogAlbedo = new Color(0.55f, 0.62f, 0.8f),
		VolumetricFogAnisotropy = 0.45f,
		VolumetricFogLength = 90,
		VolumetricFogGIInject = 0,
		VolumetricFogAmbientInject = 0,
		AdjustmentEnabled = true,
		AdjustmentContrast = 1.08f,
		AdjustmentSaturation = 1.2f,
	};

	public static Vector2 CellCentre(Cell c) => new(c.X * Px + Px / 2, c.Y * Px + Px / 2);
	public static Vector2 FromQ8(int x, int y) => new(x * Px / 256f, y * Px / 256f);
	static Vector3 To3(Vector2 worldPx, float h = 0) => new(worldPx.X / Px, h, worldPx.Y / Px);
	public static Vector3 Q8To3(int x, int y, float h = 0) => new(x / 256f, h, y / 256f);

	public void Build(WorldDef def)
	{
		_def = def;
		_stage.Build(def);
	}

	public void Bind(Night night)
	{
		_night = night;
		foreach (var p in _people) p.QueueFree();
		_people.Clear();
		foreach (var a in night.Agents)
		{
			var look = a.Kind switch
			{
				AgentKind.Body => new PersonLook("agent", 1, 0, 0, 0, 0, 1, false, true),
				AgentKind.Shooter => new PersonLook("shooter", 1, 0, 0, 0, 2, 1, false, false),
				_ => new PersonLook(a.Role, a.Def!.Look.Skin, a.Def.Look.Hair, a.Def.Look.HairColor, a.Def.Look.Outfit, a.Def.Look.Accent, a.Def.Look.Build, a.Armed, a.Implant),
			};
			var p = new Person3D(look);
			_root.AddChild(p);
			_people.Add(p);
		}
		Overlay.Bind(night);
		_snap = true;
		SetReplay(false);
	}

	/** Per frame: people to the sim's positions, the camera to your eyes, the effects to the moment. */
	public void Sync(double delta, bool aiming)
	{
		var dt = (float)delta;
		Quality();
		Layout();
		if (_night is not { } n) return;
		if (!Replay)
			for (var i = 0; i < n.Agents.Count; i++)
			{
				var a = n.Agents[i];
				var p = _people[i];
				p.Visible = a.Present;
				if (!a.Present) continue;
				p.Show(Q8To3(a.X, a.Y), a.Facing, a.Pose, delta);
				p.SetRim(n.Ghost.Kind == HostKind.Agent && n.Ghost.Index == i && !n.Ghost.InBody, n.Ghost.Struggle > 0);
			}

		var eyes = n.Ghost.Kind == HostKind.Camera ? To3(CellCentre(n.World.Cameras[n.Ghost.Index].At))
			: n.Host is { } h ? Q8To3(h.X, h.Y) : To3(CellCentre(n.Eyes));
		_shake = Mathf.MoveToward(_shake, 0f, dt * 2f);
		if (_attract)
		{
			// The title: a slow pan back and forth across the atrium and the floor around it.
			_attractT += dt;
			var c = AtriumCentre();
			_focus = c + new Vector3(MathF.Sin(_attractT * 0.045f) * 12f, 0, MathF.Sin(_attractT * 0.031f) * 4f - 1f);
			PlaceCamera(_focus);
		}
		else if (!Replay) Follow(FocusOverride ?? eyes, delta);

		_meshHold = Math.Max(0, _meshHold - dt);
		_meshMode = Mathf.MoveToward(_meshMode, aiming || _meshHold > 0 ? 1f : 0f, dt * 5f);
		_glitch = Mathf.MoveToward(_glitch, 0f, dt * 2.5f);
		_hurt = Mathf.MoveToward(_hurt, 0f, dt * 1.2f);
		_post.SetShaderParameter("mesh_mode", _meshMode);
		_post.SetShaderParameter("glitch", _glitch);
		_post.SetShaderParameter("hurt", _hurt);
		var focusScreen = _cam.UnprojectPosition(_focus + new Vector3(0, 0.9f, 0));
		var fwd = -_cam.GlobalBasis.Z;
		_stage.Sync(n, delta, focusScreen, _focus, new Vector3(fwd.X, 0, fwd.Z).Normalized(), 3.4f * PxPerMetre);
		Overlay.Aiming = aiming;
		Overlay.Draw(delta);
	}

	/** A jolt of mesh static (hops, purges). */
	public void Glitch(float amount) => _glitch = Math.Max(_glitch, amount);

	/** Shake the camera (a shot, a slam): it jumps by whole texels. */
	public void Shake(float amount) => _shake = Math.Max(_shake, amount);

	/** Bleed red at the edges (you're hit). */
	public void Hurt(float amount) => _hurt = Math.Max(_hurt, amount);

	/** Drop into the mesh for a moment (the AI catching you). */
	public void MeshPulse(float seconds) => _meshHold = Math.Max(_meshHold, seconds);

	/**
	 * Closer, in whole steps: 2 shows every texel twice as big (the port halves), 3 three times,
	 * and so on; it snaps at once, so nothing is ever resampled. Anything under 1 is 1.
	 */
	public void Zoom(float z) => _zoom = Math.Max(1, (int)MathF.Round(z));

	/** The title's slow pan across the atrium. */
	public void Attract(bool on)
	{
		_attract = on;
		_attractT = 0;
		if (!on) _snap = true;
	}

	Vector3 AtriumCentre()
	{
		var f = _def.Floor;
		float sx = 0, sz = 0;
		var n = 0;
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
				if (f[new Cell(x, y)] == Tile.Bridge)
				{
					sx += x + 0.5f;
					sz += y + 0.5f;
					n++;
				}
		return n > 0 ? new Vector3(sx / n, 0, sz / n) : new Vector3(f.W / 2f, 0, f.H / 2f);
	}

	/** A gun going off: a hard white light for a moment, and the room jumps. */
	public void MuzzleFlash(Vector3 at)
	{
		var light = new OmniLight3D { Position = at + new Vector3(0, 1.4f, 0), LightColor = new Color(1f, 0.85f, 0.6f), LightEnergy = 7f, OmniRange = 6f, ShadowEnabled = true, LightVolumetricFogEnergy = 0.6f };
		_root.AddChild(light);
		var tw = light.CreateTween();
		tw.TweenProperty(light, "light_energy", 0f, 0.18f);
		tw.TweenCallback(Callable.From(light.QueueFree));
		Shake(1f);
	}

	/** World pixels (the sim plane) at a height, in metres. */
	public static Vector3 At3(Agent a, float h) => Q8To3(a.X, a.Y, h);

	void Follow(Vector3 target, double delta)
	{
		_focus = _snap ? target : _focus.Lerp(target, 1f - MathF.Exp(-(float)delta * (FocusOverride != null ? 2.2f : 5f)));
		_snap = false;
		var kick = Vector2I.Zero;
		if (_shake > 0)
		{
			var k = _shake * 3f;
			kick = new Vector2I((int)MathF.Round((GD.Randf() - 0.5f) * 2f * k), (int)MathF.Round((GD.Randf() - 0.5f) * 2f * k));
		}
		PlaceCamera(_focus, kick);
	}

	static readonly Basis View = Basis.FromEuler(new Vector3(Mathf.DegToRad(-Pitch), Mathf.DegToRad(Yaw), 0));

	/**
	 * Point the camera at a spot, snapped to whole texels (plus `kick` whole texels of shake); the
	 * display carries the remainder. The texel grid's origin goes to the shaders, so dither
	 * patterns stay put on the world instead of crawling with the screen.
	 */
	void PlaceCamera(Vector3 focus, Vector2I kick = default)
	{
		var pos = focus + View.Z * Back;
		var r = pos.Dot(View.X) / Texel;
		var u = pos.Dot(View.Y) / Texel;
		var (rs, us) = (MathF.Round(r), MathF.Round(u));
		var (rk, uk) = (rs + kick.X, us + kick.Y);
		_cam.GlobalTransform = new Transform3D(View, pos + View.X * ((rk - r) * Texel) + View.Y * ((uk - u) * Texel));
		_offset = new Vector2(-(r - rs), u - us) * _scale;
		RenderingServer.GlobalShaderParameterSet("texel_origin", new Vector2(rk, -uk));
		Place();
	}

	/** Size the low-res port to the window: about 360 rows, a whole-pixel scale, a texel of margin for the scroll. */
	void Layout()
	{
		var win = GetTree().Root.Size;
		if (win.X <= 0 || win.Y <= 0) return;
		_scale = Math.Max(1, (int)MathF.Round(win.Y / 360f)) * _zoom;
		// Even sizes put the camera on a texel corner, so texel centres never sit on a grid line.
		var w = ((win.X + _scale - 1) / _scale + 3) & ~1;
		var h = ((win.Y + _scale - 1) / _scale + 3) & ~1;
		if (_port.Size.X != w || _port.Size.Y != h) _port.Size = new Vector2I(w, h);
		_cam.Size = h / PxPerMetre;
		_screen.Transform = (GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas()).AffineInverse();
		Place();
	}

	/** The display, centred on the window plus the camera's leftover, on whole screen pixels. */
	void Place()
	{
		var win = GetTree().Root.Size;
		var size = new Vector2(_port.Size.X, _port.Size.Y) * _scale;
		var origin = (new Vector2(win.X, win.Y) - size) / 2 + _offset;
		_display.Position = new Vector2(MathF.Round(origin.X), MathF.Round(origin.Y));
		_display.Size = size;
	}

	// ------------------------------------------------------------------ between the world and the screen

	/** Canvas coordinates (what the HUD works in) to real screen pixels, and back. */
	Transform2D CanvasToScreen => GetViewport().GetFinalTransform();

	/** A point in the 3D world to the window's (virtual) canvas coordinates. */
	public Vector2 ScreenOf(Vector3 p) => CanvasToScreen.AffineInverse() * (_display.Position + _cam.UnprojectPosition(p) * _scale);

	/** A spot above an agent's head (metres up) on screen. */
	public Vector2 ScreenOfAgent(Agent a, float height = 2.15f) => ScreenOf(Q8To3(a.X, a.Y, height));

	/** World pixels to screen (on the floor). */
	public Vector2 WorldToScreen(Vector2 worldPx) => ScreenOf(To3(worldPx));

	/** Screen to world pixels, on the floor plane. */
	public Vector2 ScreenToWorld(Vector2 screen)
	{
		var px = (CanvasToScreen * screen - _display.Position) / _scale;
		var o = _cam.ProjectRayOrigin(px);
		var d = _cam.ProjectRayNormal(px);
		if (MathF.Abs(d.Y) < 1e-4f) return Vector2.Zero;
		var t = -o.Y / d.Y;
		var hit = o + d * t;
		return new Vector2(hit.X * Px, hit.Z * Px);
	}

	/** Screen-relative input (x right, y down) to a sim step direction on the grid. */
	public (int Dx, int Dy) MapMove(Vector2 input)
	{
		if (input.LengthSquared() < 0.14f) return (0, 0);
		var yaw = Mathf.DegToRad(Yaw);
		var right = new Vector2(MathF.Cos(yaw), -MathF.Sin(yaw));
		var down = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
		var w = right * input.X + down * input.Y;
		var oct = (int)MathF.Round(MathF.Atan2(w.Y, w.X) / (MathF.PI / 4));
		var dirs = new (int, int)[] { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };
		return dirs[((oct % 8) + 8) % 8];
	}

	public void Noise(Vector2 atPx, float radiusCells) => Overlay.Ring(To3(atPx), radiusCells);

	// ------------------------------------------------------------------ CCTV footage replay

	public void SetReplay(bool on)
	{
		Replay = on;
		_post.SetShaderParameter("footage", on ? 1f : 0f);
		Overlay.Visible = !on;
		Zoom(on ? 2f : 1f);
		_snap = true;
	}

	public void ShowFootage(FootageAgent[] frame, Vector2 camAtPx, long tick)
	{
		if (_night is not { } n) return;
		foreach (var p in _people) p.Visible = false;
		foreach (var f in frame)
		{
			var p = _people[f.Index];
			p.Visible = true;
			p.Show(Q8To3(f.X, f.Y), f.Facing, f.Pose, 1.0 / 30);
			p.SetRim(false, false);
		}
		var target = To3(camAtPx);
		_focus = _snap ? target : _focus.Lerp(target, 0.08f);
		_snap = false;
		Layout();
		PlaceCamera(_focus);
	}
}
