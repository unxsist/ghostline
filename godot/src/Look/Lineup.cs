using System;
using System.Collections.Generic;
using Ghostline.Sim;
using Ghostline.View;
using Godot;

namespace Ghostline.Look;

/**
 * Look-dev for people: one of each role in a row on a plain light floor, at the game's camera and
 * zoom (isometric, the same texels per metre, the same outlines), one row per facing. It plays each
 * state on a fixed clock and saves the low-res frame 1:1 (a texel a pixel) into a folder, then quits:
 * `--lineup <dir>`. Contact sheets are built from those with ImageMagick.
 */
public partial class Lineup : Node
{
	/** The cast, left to right. */
	static readonly (string Name, PersonLook Look)[] Cast =
	[
		("agent", new PersonLook("agent", 1, 0, 0, 0, 0, 1, false, true)),
		("shooter", new PersonLook("shooter", 1, 0, 0, 0, 2, 1, false, false)),
		("staff", new PersonLook("staff", 3, 2, 4, 0, 2, 1, false, true)),
		("staff2", new PersonLook("staff", 1, 1, 5, 0, 3, 0, false, true)),
		("exec", new PersonLook("exec", 0, 1, 1, 1, 4, 0, false, true)),
		("guard", new PersonLook("security", 4, 0, 0, 2, 1, 2, true, true)),
		("contractor", new PersonLook("security", 2, 2, 5, 2, 5, 1, true, true)),
		("netops", new PersonLook("netops", 4, 0, 0, 5, 3, 1, false, true)),
		("caterer", new PersonLook("caterer", 3, 3, 0, 4, 4, 1, false, true)),
		("janitor", new PersonLook("janitor", 1, 5, 3, 3, 1, 2, false, true)),
	];

	/** Rows, top to bottom: facing the camera, three-quarters each way, side on, and away (brads, 0 east, 64 north). */
	static readonly int[] Facings = [224, 192, 0, 32, 96];

	/**
	 * A frame to save: its name, the pose and ground speed, and how many seconds into it. Everyone
	 * stands for a moment first (after `Pre`), then `Setup` runs and the pose plays, facing turned by
	 * `Turn` brads.
	 */
	readonly record struct Shot(string Name, Pose Pose, float Speed, float Time, Action<Person3D>? Pre = null, Action<Person3D>? Setup = null, int Turn = 0, int Heading = 0);

	static List<Shot> Shots()
	{
		Action<Person3D> armed = p => p.SetArmed(true), aim = p => { p.SetArmed(true); p.SetAiming(true); };
		var s = new List<Shot> { new("idle", Pose.Idle, 0, 1.2f) };
		for (var i = 0; i < 8; i++) s.Add(new($"walk{i}", Pose.Walk, 1.41f, 1.2f + i * 0.116f));
		for (var i = 0; i < 8; i++) s.Add(new($"run{i}", Pose.Walk, 3.4f, 1.2f + i * 0.083f));
		for (var i = 0; i < 6; i++) s.Add(new($"fall{i}", Pose.Down, 0, 0.06f + i * 0.1f));
		s.Add(new("down", Pose.Down, 0, 2f));
		s.Add(new("dazed", Pose.Dazed, 0, 1.2f));
		s.Add(new("use", Pose.Use, 0, 1.2f));
		s.Add(new("armed", Pose.Idle, 0, 1.2f, armed));
		s.Add(new("aim", Pose.Idle, 0, 1.2f, aim));
		for (var i = 0; i < 4; i++) s.Add(new($"armedwalk{i}", Pose.Walk, 1.41f, 1.2f + i * 0.23f, armed));
		for (var i = 0; i < 4; i++) s.Add(new($"aimwalk{i}", Pose.Walk, 1.41f, 1.2f + i * 0.23f, aim));
		foreach (var (i, t) in new[] { (0, 0.03f), (1, 0.07f), (2, 0.1f), (3, 0.14f), (4, 0.2f), (5, 0.27f) })
			s.Add(new($"punch{i}", Pose.Idle, 0, t, Setup: p => p.Act("punch")));
		foreach (var (i, t) in new[] { (0, 0.05f), (1, 0.08f), (2, 0.12f), (3, 0.2f) })
			s.Add(new($"hook{i}", Pose.Idle, 0, t, Setup: p => { p.Act("punch"); p.Act("punch"); }));
		foreach (var (i, t) in new[] { (0, 0.008f), (1, 0.03f), (2, 0.08f), (3, 0.16f) })
			s.Add(new($"shoot{i}", Pose.Idle, 0, t, aim, p => p.Act("shoot")));
		foreach (var (i, t) in new[] { (0, 0.03f), (1, 0.07f), (2, 0.14f), (3, 0.26f) })
			s.Add(new($"hit{i}", Pose.Idle, 0, t, Setup: p => p.Act("hit")));
		for (var i = 0; i < 6; i++) s.Add(new($"turn{i}", Pose.Idle, 0, 0.08f + i * 0.1f, Turn: 96));
		// Aiming one way and moving another (your host, mouse-aimed): sideways, and backing off.
		for (var i = 0; i < 4; i++) s.Add(new($"strafe{i}", Pose.Walk, 3.4f, 1.2f + i * 0.06f, aim, Heading: 64));
		for (var i = 0; i < 4; i++) s.Add(new($"back{i}", Pose.Walk, 1.41f, 1.2f + i * 0.2f, aim, Heading: 128));
		return s;
	}

	const int W = 680, H = 520;
	const float Dt = 1f / 60;
	/** Columns along the screen's x, rows down it (metres on the floor). */
	const float Across = 1.3f, Down = 4.2f;

	readonly string _dir;
	SubViewport _port = null!;
	Node3D _stage = null!;
	readonly List<Shot> _shots = Shots();
	readonly List<(Person3D P, Vector3 At, int Facing)> _people = [];
	int _shot = -1, _wait;

	public Lineup(string dir) => _dir = dir;

	static readonly Basis View = Basis.FromEuler(new Vector3(Mathf.DegToRad(-WorldView.Pitch), Mathf.DegToRad(WorldView.Yaw), 0));

	public override void _Ready()
	{
		DirAccess.MakeDirRecursiveAbsolute(_dir);
		_port = new SubViewport
		{
			Size = new Vector2I(W, H), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Disabled,
			ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
		};
		AddChild(_port);
		AddChild(new TextureRect { Texture = _port.GetTexture(), TextureFilter = CanvasItem.TextureFilterEnum.Nearest, Size = new Vector2(W, H) * 2, StretchMode = TextureRect.StretchModeEnum.Scale });
		var root = new Node3D();
		_port.AddChild(root);
		root.AddChild(new WorldEnvironment
		{
			Environment = new Godot.Environment
			{
				BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Paint.Background,
				AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
				TonemapMode = Godot.Environment.ToneMapper.Linear,
			},
		});
		RenderingServer.GlobalShaderParameterSet("texel_origin", Vector2.Zero);

		// The middle of the grid, and the camera on it at the game's scale (a texel is 1/PxPerMetre).
		var right = new Vector3(1, 0, -1).Normalized();
		var down = new Vector3(1, 0, 1).Normalized();
		var centre = right * (Cast.Length - 1) * Across / 2 + down * (Facings.Length - 1) * Down / 2 + new Vector3(0, 0.9f, 0);
		var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = H / WorldView.PxPerMetre, Far = 300, Near = 0.05f };
		root.AddChild(cam);
		cam.GlobalTransform = new Transform3D(View, centre + View.Z * 20f);
		cam.AddChild(new MeshInstance3D
		{
			Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = Paint.Post(), ExtraCullMargin = 16384,
			Position = new Vector3(0, 0, -1), Visible = !Main.Args.ContainsKey("nopost"),
		});
		// A plain light floor with a faint metre grid, so feet can be seen to plant.
		var floor = new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(60, 60) },
			MaterialOverride = new ShaderMaterial
			{
				Shader = new Shader
				{
					Code = """
						shader_type spatial;
						render_mode unshaded, fog_disabled, shadows_disabled;
						varying vec3 wpos;
						void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
						void fragment() {
							vec2 f = fract(wpos.xz);
							float line = max(step(f.x, 1.0 / 32.0), step(f.y, 1.0 / 32.0));
							ALBEDO = pow(mix(vec3(0.86, 0.85, 0.8), vec3(0.78, 0.77, 0.72), line), vec3(2.2));
						}
						""",
				},
			},
			Position = new Vector3(centre.X, 0, centre.Z),
		};
		root.AddChild(floor);
		_stage = new Node3D();
		root.AddChild(_stage);
	}

	/** The slot for role `i` in row `r`. */
	static Vector3 Slot(int i, int r) => new Vector3(1, 0, -1).Normalized() * i * Across + new Vector3(1, 0, 1).Normalized() * r * Down;

	/** Fresh people for a shot, played from rest to the shot's moment on a fixed clock. */
	void Play(Shot s)
	{
		foreach (var (p, _, _) in _people) p.QueueFree();
		_people.Clear();
		for (var r = 0; r < Facings.Length; r++)
			for (var i = 0; i < Cast.Length; i++)
			{
				var p = new Person3D(Cast[i].Look);
				_stage.AddChild(p);
				_people.Add((p, Slot(i, r), Facings[r]));
			}
		var steps = (int)MathF.Round(s.Time / Dt);
		foreach (var (p, at, facing) in _people)
		{
			var ang = (facing + s.Heading) / 256f * Mathf.Tau;
			var dir = new Vector3(MathF.Cos(ang), 0, -MathF.Sin(ang));
			// Walkers come in from behind their slot so they arrive on it at the shot's moment.
			var from = at - dir * s.Speed * steps * Dt;
			// Everyone stands a moment first, so a fall, an act or a turn starts from standing.
			s.Pre?.Invoke(p);
			for (var k = 0; k < 36; k++) p.Show(from, facing, Pose.Idle, Dt);
			s.Setup?.Invoke(p);
			for (var k = 1; k <= steps; k++) p.Show(from + dir * s.Speed * k * Dt, (facing + s.Turn) & 255, s.Pose, Dt);
		}
	}

	public override void _Process(double delta)
	{
		if (_wait > 0 && --_wait > 0) return;
		if (_shot >= 0)
		{
			var name = _shots[_shot].Name;
			_port.GetTexture().GetImage().SavePng($"{_dir}/{name}.png");
			GD.Print($"[lineup] {name}");
		}
		if (++_shot >= _shots.Count)
		{
			GD.Print($"[lineup] {Triangles()}");
			GetTree().Quit();
			new System.Threading.Thread(() =>
			{
				System.Threading.Thread.Sleep(4000);
				System.Environment.Exit(0);
			}) { IsBackground = true }.Start();
			return;
		}
		Play(_shots[_shot]);
		_wait = 3;
	}

	/** Triangles per person, for the budget. */
	static string Triangles()
	{
		var parts = new List<string>();
		foreach (var (name, look) in Cast)
		{
			var p = new Person3D(look);
			parts.Add($"{name} {p.Triangles}");
			p.Free();
		}
		return "triangles: " + string.Join(", ", parts);
	}
}
