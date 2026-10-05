using System;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look;

/** How a person is dressed and built: role decides the outfit, the indices vary everything else. */
public sealed record PersonLook(string Role, int Skin, int Hair, int HairColor, int Outfit, int Accent, int Build, bool Armed, bool Implant);

/**
 * A person, built from blocks on a little rig and animated in code: walk, idle, typing, dazed,
 * down. About 1.8 m tall with a slightly big head, so they read at thirty-odd pixels. The cyan
 * glint at the back of the neck is the implant; the rim shell shows whose eyes you're behind.
 */
public partial class Person3D : Node3D
{
	static readonly Color[] Skins = [new(0.96f, 0.8f, 0.68f), new(0.86f, 0.66f, 0.5f), new(0.7f, 0.5f, 0.36f), new(0.55f, 0.38f, 0.26f), new(0.4f, 0.27f, 0.18f), new(0.28f, 0.19f, 0.13f)];
	static readonly Color[] Hairs = [new(0.08f, 0.07f, 0.07f), new(0.3f, 0.18f, 0.1f), new(0.62f, 0.45f, 0.25f), new(0.75f, 0.74f, 0.72f), new(0.55f, 0.15f, 0.1f), new(0.2f, 0.25f, 0.5f)];
	static readonly Color[] Accents = [new(0.7f, 0.12f, 0.15f), new(0.15f, 0.4f, 0.75f), new(0.85f, 0.65f, 0.15f), new(0.2f, 0.55f, 0.35f), new(0.55f, 0.25f, 0.6f), new(0.9f, 0.9f, 0.9f)];

	readonly Node3D _hips, _torso, _head, _armL, _armR, _foreL, _foreR, _legL, _legR, _shinL, _shinR;
	readonly MeshInstance3D[] _parts;
	readonly ShaderMaterial _rim;
	readonly MeshInstance3D? _implant;
	float _phase;
	float _yaw;
	Vector3 _last;
	float _speed;
	public Pose Pose = Pose.Idle;

	public Person3D(PersonLook look)
	{
		var skin = Skins[Math.Clamp(look.Skin, 0, 5)];
		var hair = Hairs[Math.Clamp(look.HairColor, 0, 5)];
		var accent = Accents[Math.Clamp(look.Accent, 0, 5)];
		var wide = 1f + (look.Build - 1) * 0.12f;
		var (top, bottom, shoes) = Outfit(look, accent);

		var mats = new Func<string, Material>(k => k switch
		{
			"emit" => Shaders.Emit(3.5f),
			_ => Shaders.Solid(0.65f, 0.4f, emit: 0.02f, rim: 0.18f),
		});
		_rim = Shaders.Rim();

		_hips = Pivot(this, new Vector3(0, 0.92f, 0));
		_torso = Pivot(_hips, new Vector3(0, 0.02f, 0));
		_head = Pivot(_torso, new Vector3(0, 0.62f, 0));
		_armL = Pivot(_torso, new Vector3(-0.27f * wide, 0.56f, 0));
		_armR = Pivot(_torso, new Vector3(0.27f * wide, 0.56f, 0));
		_foreL = Pivot(_armL, new Vector3(0, -0.3f, 0));
		_foreR = Pivot(_armR, new Vector3(0, -0.3f, 0));
		_legL = Pivot(_hips, new Vector3(-0.11f * wide, 0, 0));
		_legR = Pivot(_hips, new Vector3(0.11f * wide, 0, 0));
		_shinL = Pivot(_legL, new Vector3(0, -0.45f, 0));
		_shinR = Pivot(_legR, new Vector3(0, -0.45f, 0));

		var parts = new System.Collections.Generic.List<MeshInstance3D>();
		void Part(Node3D at, Action<MeshBuilder> build)
		{
			var b = new MeshBuilder();
			build(b);
			var mi = new MeshInstance3D { Mesh = b.Commit(mats), MaterialOverlay = null };
			at.AddChild(mi);
			parts.Add(mi);
		}

		// Torso: shoulders, chest, waist, plus role details.
		Part(_torso, b =>
		{
			b.Box("solid", new(-0.23f * wide, 0.02f, -0.12f), new(0.23f * wide, 0.6f, 0.13f), top);
			b.Box("solid", new(-0.2f * wide, -0.06f, -0.11f), new(0.2f * wide, 0.06f, 0.12f), bottom); // belt line
			b.Box("solid", new(-0.07f, 0.56f, -0.07f), new(0.07f, 0.64f, 0.07f), skin.Darkened(0.1f)); // neck
			Details(b, look, accent, wide, top);
		});
		// Head, face and hair.
		Part(_head, b =>
		{
			b.Box("solid", new(-0.14f, 0.0f, -0.13f), new(0.14f, 0.3f, 0.15f), skin);
			b.Box("solid", new(-0.1f, 0.13f, 0.15f), new(-0.04f, 0.17f, 0.16f), new Color(0.08f, 0.07f, 0.08f)); // eyes
			b.Box("solid", new(0.04f, 0.13f, 0.15f), new(0.1f, 0.17f, 0.16f), new Color(0.08f, 0.07f, 0.08f));
			Hair(b, look, hair);
			if (look.Role == "agent") b.Box("solid", new(-0.13f, 0.12f, 0.15f), new(0.13f, 0.18f, 0.17f), new Color(0.03f, 0.03f, 0.05f)); // shades
			if (look.Role == "shooter")
			{
				b.Box("solid", new(-0.15f, 0.06f, 0.14f), new(0.15f, 0.27f, 0.19f), new Color(0.92f, 0.88f, 0.78f)); // the nightjar mask
				b.Box("solid", new(-0.2f, 0.2f, 0.12f), new(-0.13f, 0.32f, 0.17f), new Color(0.75f, 0.6f, 0.3f));
				b.Box("solid", new(0.13f, 0.2f, 0.12f), new(0.2f, 0.32f, 0.17f), new Color(0.75f, 0.6f, 0.3f));
				b.Box("solid", new(-0.1f, 0.15f, 0.19f), new(-0.04f, 0.18f, 0.2f), new Color(0.05f, 0.05f, 0.05f));
				b.Box("solid", new(0.04f, 0.15f, 0.19f), new(0.1f, 0.18f, 0.2f), new Color(0.05f, 0.05f, 0.05f));
			}
		});
		var sleeve = look.Role is "agent" or "shooter" ? top : look.Role == "janitor" ? top : top;
		foreach (var (arm, fore, side) in new[] { (_armL, _foreL, -1f), (_armR, _foreR, 1f) })
		{
			Part(arm, b => b.Box("solid", new(-0.07f, -0.32f, -0.07f), new(0.07f, 0.02f, 0.07f), sleeve));
			Part(fore, b =>
			{
				b.Box("solid", new(-0.06f, -0.27f, -0.06f), new(0.06f, 0f, 0.06f), sleeve.Darkened(0.05f));
				b.Box("solid", new(-0.055f, -0.36f, -0.05f), new(0.055f, -0.27f, 0.06f), look.Role == "shooter" ? new Color(0.05f, 0.05f, 0.06f) : skin);
			});
		}
		foreach (var (leg, shin) in new[] { (_legL, _shinL), (_legR, _shinR) })
		{
			Part(leg, b => b.Box("solid", new(-0.09f, -0.47f, -0.09f), new(0.09f, 0f, 0.09f), bottom));
			Part(shin, b =>
			{
				b.Box("solid", new(-0.08f, -0.4f, -0.08f), new(0.08f, 0f, 0.08f), bottom.Darkened(0.06f));
				b.Box("solid", new(-0.09f, -0.47f, -0.09f), new(0.09f, -0.38f, 0.14f), shoes);
			});
		}
		_parts = [.. parts];

		if (look.Implant)
		{
			_implant = new MeshInstance3D
			{
				Mesh = new BoxMesh { Size = new Vector3(0.06f, 0.06f, 0.06f) },
				MaterialOverride = Shaders.Emit(5f),
				Position = new Vector3(0.0f, 0.04f, -0.14f),
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			};
			((ShaderMaterial)_implant.MaterialOverride).SetShaderParameter("strength", 5f);
			_implant.MaterialOverride = ImplantMat;
			_head.AddChild(_implant);
		}
	}

	static readonly ShaderMaterial ImplantMat = new()
	{
		Shader = new Shader { Code = "shader_type spatial; render_mode specular_disabled, fog_disabled; void fragment(){ ALBEDO = vec3(0.0); EMISSION = vec3(0.3, 1.0, 1.0) * (3.0 + 1.5 * sin(TIME * 3.0)); }" },
	};

	static Node3D Pivot(Node3D parent, Vector3 at)
	{
		var n = new Node3D { Position = at };
		parent.AddChild(n);
		return n;
	}

	static (Color Top, Color Bottom, Color Shoes) Outfit(PersonLook l, Color accent)
	{
		var v = Math.Clamp(l.Outfit, 0, 5);
		return l.Role switch
		{
			"security" => (new Color(0.09f, 0.12f, 0.2f), new Color(0.07f, 0.08f, 0.12f), new Color(0.03f, 0.03f, 0.04f)),
			"exec" => (new[] { new Color(0.12f, 0.13f, 0.16f), new Color(0.16f, 0.17f, 0.24f), new Color(0.24f, 0.24f, 0.26f), new Color(0.3f, 0.25f, 0.2f), new Color(0.1f, 0.1f, 0.1f), new Color(0.35f, 0.33f, 0.36f) }[v],
				new Color(0.1f, 0.1f, 0.12f), new Color(0.05f, 0.03f, 0.03f)),
			"janitor" => (new Color(0.32f, 0.38f, 0.33f), new Color(0.3f, 0.36f, 0.31f), new Color(0.15f, 0.12f, 0.1f)),
			"netops" => (new[] { new Color(0.2f, 0.22f, 0.26f), new Color(0.35f, 0.15f, 0.18f), new Color(0.15f, 0.3f, 0.3f), new Color(0.4f, 0.35f, 0.25f), new Color(0.12f, 0.12f, 0.14f), new Color(0.3f, 0.3f, 0.45f) }[v],
				new Color(0.15f, 0.17f, 0.22f), new Color(0.85f, 0.85f, 0.85f)),
			"caterer" => (new Color(0.92f, 0.92f, 0.9f), new Color(0.06f, 0.06f, 0.07f), new Color(0.03f, 0.03f, 0.03f)),
			"agent" => (new Color(0.07f, 0.07f, 0.09f), new Color(0.06f, 0.06f, 0.08f), new Color(0.02f, 0.02f, 0.03f)),
			"shooter" => (new Color(0.05f, 0.05f, 0.06f), new Color(0.04f, 0.04f, 0.05f), new Color(0.02f, 0.02f, 0.02f)),
			_ => (new[] { new Color(0.85f, 0.86f, 0.88f), new Color(0.55f, 0.68f, 0.8f), new Color(0.75f, 0.55f, 0.55f), new Color(0.6f, 0.7f, 0.55f), new Color(0.9f, 0.82f, 0.6f), new Color(0.45f, 0.45f, 0.55f) }[v],
				new[] { new Color(0.15f, 0.16f, 0.2f), new Color(0.25f, 0.22f, 0.18f), new Color(0.1f, 0.1f, 0.12f) }[v % 3], new Color(0.08f, 0.06f, 0.05f)),
		};
	}

	static void Details(MeshBuilder b, PersonLook l, Color accent, float wide, Color top)
	{
		switch (l.Role)
		{
			case "exec":
				b.Box("solid", new(-0.08f, 0.38f, 0.13f), new(0.08f, 0.6f, 0.14f), new Color(0.9f, 0.9f, 0.92f)); // shirt
				b.Box("solid", new(-0.03f, 0.18f, 0.135f), new(0.03f, 0.56f, 0.15f), accent); // tie
				break;
			case "security":
				b.Box("emit", new(-0.24f * wide, 0.54f, -0.04f), new(-0.17f * wide, 0.58f, 0.06f), new Color(1f, 0.6f, 0.15f)); // shoulder lights
				b.Box("emit", new(0.17f * wide, 0.54f, -0.04f), new(0.24f * wide, 0.58f, 0.06f), new Color(1f, 0.6f, 0.15f));
				b.Box("solid", new(0.06f, 0.4f, 0.13f), new(0.14f, 0.47f, 0.14f), new Color(0.8f, 0.7f, 0.3f)); // badge
				if (l.Armed) b.Box("solid", new(0.2f * wide, -0.15f, -0.04f), new(0.28f * wide, 0.06f, 0.08f), new Color(0.04f, 0.04f, 0.05f)); // holster
				break;
			case "staff":
			case "netops":
				b.Box("solid", new(-0.02f, 0.2f, 0.13f), new(0.02f, 0.55f, 0.14f), accent); // lanyard
				b.Box("solid", new(-0.05f, 0.14f, 0.13f), new(0.05f, 0.24f, 0.145f), new Color(0.9f, 0.9f, 0.9f));
				if (l.Role == "netops") b.Box("solid", new(-0.2f * wide, 0.5f, -0.16f), new(0.2f * wide, 0.62f, -0.1f), top.Darkened(0.15f)); // hood
				break;
			case "janitor":
				b.Box("solid", new(-0.15f, 0.25f, 0.13f), new(0.15f, 0.5f, 0.14f), top.Lightened(0.1f)); // bib
				break;
			case "caterer":
				b.Box("solid", new(-0.04f, 0.15f, 0.13f), new(0.04f, 0.55f, 0.14f), new Color(0.75f, 0.75f, 0.73f)); // buttons
				break;
			case "agent":
			case "shooter":
				// The long coat: skirts down to the knees, open at the front.
				b.Box("solid", new(-0.25f * wide, -0.55f, -0.14f), new(-0.04f, 0.1f, 0.14f), top);
				b.Box("solid", new(0.04f, -0.55f, -0.14f), new(0.25f * wide, 0.1f, 0.14f), top);
				b.Box("solid", new(-0.24f * wide, 0.45f, 0.12f), new(0.24f * wide, 0.62f, 0.16f), top.Lightened(0.06f)); // collar
				break;
		}
	}

	static void Hair(MeshBuilder b, PersonLook l, Color hair)
	{
		if (l.Role == "security")
		{
			b.Box("solid", new(-0.16f, 0.26f, -0.15f), new(0.16f, 0.36f, 0.16f), new Color(0.08f, 0.1f, 0.18f)); // cap
			b.Box("solid", new(-0.15f, 0.26f, 0.15f), new(0.15f, 0.29f, 0.26f), new Color(0.05f, 0.06f, 0.1f)); // peak
			return;
		}
		if (l.Role == "shooter")
		{
			b.Box("solid", new(-0.16f, 0.24f, -0.15f), new(0.16f, 0.36f, 0.15f), new Color(0.05f, 0.05f, 0.06f)); // hood
			return;
		}
		switch (l.Role == "agent" ? 0 : Math.Clamp(l.Hair, 0, 5))
		{
			case 0: // short
				b.Box("solid", new(-0.15f, 0.22f, -0.15f), new(0.15f, 0.34f, 0.12f), hair);
				b.Box("solid", new(-0.15f, 0.08f, -0.15f), new(0.15f, 0.24f, -0.08f), hair);
				break;
			case 1: // long
				b.Box("solid", new(-0.16f, 0.2f, -0.16f), new(0.16f, 0.35f, 0.12f), hair);
				b.Box("solid", new(-0.16f, -0.15f, -0.17f), new(0.16f, 0.22f, -0.06f), hair);
				break;
			case 2: // bun
				b.Box("solid", new(-0.15f, 0.22f, -0.15f), new(0.15f, 0.33f, 0.12f), hair);
				b.Box("solid", new(-0.08f, 0.24f, -0.24f), new(0.08f, 0.38f, -0.12f), hair);
				break;
			case 3: // bald: a sheen, nothing else
				break;
			case 4: // crest
				b.Box("solid", new(-0.04f, 0.28f, -0.16f), new(0.04f, 0.42f, 0.12f), hair);
				break;
			default: // curls
				b.Box("solid", new(-0.18f, 0.18f, -0.17f), new(0.18f, 0.4f, 0.14f), hair);
				break;
		}
	}

	/** Place and animate: position in metres, facing in brads (0 east, 64 north). */
	public void Show(Vector3 at, int facing, Pose pose, double delta)
	{
		var dt = (float)delta;
		var moved = at.DistanceTo(_last);
		_speed = Mathf.Lerp(_speed, dt > 0 ? moved / dt : 0, 0.3f);
		_last = at;
		Position = at;
		Pose = pose;
		var ang = facing / 256f * Mathf.Tau;
		var target = MathF.Atan2(MathF.Cos(ang), -MathF.Sin(ang)); // the face is +Z
		_yaw = Mathf.LerpAngle(_yaw, target, 1f - MathF.Exp(-dt * 14f));
		Rotation = new Vector3(0, _yaw, 0);

		var walking = pose == Pose.Walk && _speed > 0.2f;
		_phase += dt * (walking ? 2.2f + _speed * 3.2f : 1.4f);
		var s = MathF.Sin(_phase);
		var c = MathF.Cos(_phase);
		Reset();
		switch (pose)
		{
			case Pose.Walk when walking:
				var swing = Math.Min(0.75f, 0.35f + _speed * 0.15f);
				_legL.Rotation = new Vector3(s * swing, 0, 0);
				_legR.Rotation = new Vector3(-s * swing, 0, 0);
				_shinL.Rotation = new Vector3(-Math.Max(0, -c) * swing * 1.2f, 0, 0);
				_shinR.Rotation = new Vector3(-Math.Max(0, c) * swing * 1.2f, 0, 0);
				_armL.Rotation = new Vector3(-s * swing * 0.8f, 0, 0.06f);
				_armR.Rotation = new Vector3(s * swing * 0.8f, 0, -0.06f);
				_foreL.Rotation = new Vector3(-0.3f, 0, 0);
				_foreR.Rotation = new Vector3(-0.3f, 0, 0);
				_hips.Position = new Vector3(0, 0.92f + MathF.Abs(c) * 0.04f, 0);
				_torso.Rotation = new Vector3(0.06f, s * 0.08f, 0);
				break;
			case Pose.Use:
				_armL.Rotation = new Vector3(-1.0f, 0, 0.1f);
				_armR.Rotation = new Vector3(-1.0f, 0, -0.1f);
				_foreL.Rotation = new Vector3(-0.5f + MathF.Sin(_phase * 7) * 0.12f, 0, 0);
				_foreR.Rotation = new Vector3(-0.5f + MathF.Cos(_phase * 6) * 0.12f, 0, 0);
				_torso.Rotation = new Vector3(0.12f, 0, 0);
				_head.Rotation = new Vector3(0.15f, 0, 0);
				break;
			case Pose.Dazed:
				_armR.Rotation = new Vector3(-2.4f, 0, -0.3f);
				_foreR.Rotation = new Vector3(-1.6f, 0, 0);
				_head.Rotation = new Vector3(0.2f, 0, s * 0.25f);
				_torso.Rotation = new Vector3(0, 0, s * 0.08f);
				break;
			case Pose.Down:
				Rotation = new Vector3(-Mathf.Pi / 2, _yaw, 0);
				Position = at + new Vector3(0, 0.15f, 0);
				_armL.Rotation = new Vector3(-0.3f, 0, 0.9f);
				_armR.Rotation = new Vector3(0.2f, 0, -0.5f);
				_legL.Rotation = new Vector3(0.1f, 0, 0.15f);
				break;
			default:
				_torso.Scale = new Vector3(1, 1 + s * 0.012f, 1);
				_armL.Rotation = new Vector3(0, 0, 0.05f + s * 0.02f);
				_armR.Rotation = new Vector3(0, 0, -0.05f - s * 0.02f);
				break;
		}
	}

	void Reset()
	{
		foreach (var n in new[] { _hips, _torso, _head, _armL, _armR, _foreL, _foreR, _legL, _legR, _shinL, _shinR }) n.Rotation = Vector3.Zero;
		_torso.Scale = Vector3.One;
		_hips.Position = new Vector3(0, 0.92f, 0);
	}

	/** 0 off, 1 the host you're in; `struggle` turns it hot. */
	public void SetRim(bool on, bool struggle)
	{
		_rim.SetShaderParameter("color", struggle ? new Color(1f, 0.45f, 0.15f) : new Color(0.35f, 0.95f, 1f));
		foreach (var p in _parts) p.MaterialOverlay = on ? _rim : null;
	}
}
