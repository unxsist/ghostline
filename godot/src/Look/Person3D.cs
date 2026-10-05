using System;
using System.Collections.Generic;
using Ghostline.Look.People;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look;

/** How a person is dressed and built: role decides the outfit, the indices vary everything else. */
public sealed record PersonLook(string Role, int Skin, int Hair, int HairColor, int Outfit, int Accent, int Build, bool Armed, bool Implant);

/**
 * A person: a skinned low-poly figure on a small skeleton, dressed by role (People/Tailor) and
 * animated in code (People/Motion): a speed-matched walk and run, an idle that breathes and
 * glances about, working, dazed, down. One mesh, a handful of shared materials. The cyan glint at
 * the nape is the implant (what makes someone wearable); the rim shell shows whose eyes you're
 * behind.
 */
public partial class Person3D : Node3D
{
	readonly Skeleton3D _sk;
	readonly MeshInstance3D _mesh;
	readonly Motion _motion;
	float _yaw, _speed, _turn;
	Vector3 _last;
	bool _placed;
	int _rim = -1;
	public Pose Pose = Pose.Idle;

	public Person3D(PersonLook look)
	{
		// PersonLook carries no frame; the cast's softer-framed people wear buns, shaved heads and high-tops.
		var soft = look.Role == "agent" || (look.Role != "shooter" && look.Hair is 2 or 3 or 4);
		var body = new Body(Math.Clamp(look.Build, 0, 2), soft);
		var seed = Seed(look);
		_sk = body.Skeleton();
		_sk.Scale = Vector3.One * (look.Role is "agent" or "shooter" ? 1.01f : 0.965f + 0.06f * Hash(seed * 7.3f));
		AddChild(_sk);

		var m = Tailor.Dress(look, body, out var fit);
		if (look.Implant)
		{
			m.Binder = _ => Body.Rigid(Bone.Head);
			m.BoxC("implant", fit.Nape, new Vector3(0.034f, 0.034f, 0.03f), new Color(0.3f, 1f, 1f));
		}
		Triangles = m.Triangles;
		var role = Paint.RoleColour(look.Role);
		_mesh = new MeshInstance3D
		{
			Mesh = m.Commit(k => Mat(k, look.Role, role)),
			Skin = _sk.CreateSkinFromRestTransforms(),
			CustomAabb = new Aabb(new Vector3(-1.4f, -0.2f, -1.4f), new Vector3(2.8f, 2.4f, 2.8f)),
		};
		_sk.AddChild(_mesh);
		_mesh.Skeleton = new NodePath("..");
		_motion = new Motion(body, fit.Stance, fit.Coat, fit.Skirt, look.Role == "janitor", seed);
	}

	/** Triangles in this person's mesh (for budgets). */
	internal int Triangles { get; }

	static float Hash(float n)
	{
		var h = MathF.Sin(n * 91.345f + 47.853f) * 43758.5453f;
		return h - MathF.Floor(h);
	}

	static float Seed(PersonLook l)
	{
		var h = 17;
		foreach (var c in l.Role) h = h * 31 + c;
		h = h * 31 + l.Skin; h = h * 31 + l.Hair; h = h * 31 + l.HairColor;
		h = h * 31 + l.Outfit; h = h * 31 + l.Accent; h = h * 31 + l.Build;
		return Hash(h % 10007);
	}

	// ------------------------------------------------------------------ shared materials

	static readonly Dictionary<(string, string), Material> Mats = [];

	/**
	 * Painted flat; clothes ("cloth") are dyed in the role's colour, everything else ("skin", "hair",
	 * "gloss", "pale", "trim": badges, shoes, the mask) keeps its own. Keys that paint alike share a
	 * material, so they share a surface (one draw).
	 */
	static Material Mat(string key, string roleId, Color role)
	{
		var kind = key switch
		{
			"emit" or "implant" => key,
			"skin" or "hair" or "gloss" or "pale" or "trim" => "plain",
			_ => "cloth",
		};
		if (Mats.TryGetValue((kind, roleId), out var m)) return m;
		m = kind switch
		{
			"emit" => Paint.Person(role, 0f, emit: 1.3f),
			"implant" => ImplantMat,
			"plain" => Paint.Person(role, 0f),
			_ => Paint.Person(role, 1f),
		};
		if (kind is "plain" or "cloth" && !Main.Args.ContainsKey("noink")) m.NextPass = InkMat;
		Mats[(kind, roleId)] = m;
		return m;
	}

	/**
	 * The ink line inside the figure: the mesh's back faces drawn again a texel proud of the
	 * silhouette, in the outline's ink. Where an arm crosses the chest or one leg the other, its rim
	 * lands on the part behind and draws a one-pixel line there, so limbs read apart in one colour.
	 */
	static readonly ShaderMaterial InkMat = new()
	{
		Shader = new Shader
		{
			Code = """
				shader_type spatial;
				render_mode unshaded, cull_front, fog_disabled, shadows_disabled;
				uniform vec3 ink : source_color = vec3(0.06, 0.05, 0.09);
				void vertex() {
					vec4 clip = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(VERTEX, 1.0));
					vec2 d = (MODELVIEW_MATRIX * vec4(NORMAL, 0.0)).xy;
					float l = length(d);
					if (l > 1e-4) d /= max(l, 0.35);
					clip.xy += d * 2.0 / VIEWPORT_SIZE * clip.w;
					POSITION = clip;
				}
				void fragment() { ALBEDO = pow(ink, vec3(2.2)); }
				""",
		},
	};

	static readonly ShaderMaterial ImplantMat = new()
	{
		Shader = new Shader { Code = "shader_type spatial; render_mode specular_disabled, fog_disabled; void fragment(){ ALBEDO = vec3(0.0); EMISSION = vec3(0.3, 1.0, 1.0) * (3.0 + 1.5 * sin(TIME * 3.0)); }" },
	};

	static ShaderMaterial? _rimCyan, _rimAmber;

	static ShaderMaterial RimMat(bool struggle)
	{
		ref var slot = ref struggle ? ref _rimAmber : ref _rimCyan;
		if (slot is null)
		{
			slot = Shaders.Rim();
			slot.SetShaderParameter("color", struggle ? new Color(1f, 0.45f, 0.15f) : new Color(0.35f, 0.95f, 1f));
		}
		return slot;
	}

	// ------------------------------------------------------------------ per frame

	/** Place and animate: position in metres, facing in brads (0 east, 64 north). */
	public void Show(Vector3 at, int facing, Pose pose, double delta)
	{
		var dt = (float)Math.Clamp(delta, 0, 0.1);
		var ang = facing / 256f * Mathf.Tau;
		var target = MathF.Atan2(MathF.Cos(ang), -MathF.Sin(ang)); // the face is +Z
		if (!_placed)
		{
			_placed = true;
			_last = at;
			_yaw = target;
			// Stylised: heads, hands and feet a size up, so they read at seventy pixels.
			_sk.SetBonePoseScale((int)Bone.Head, Vector3.One * Motion.HeadScale);
			foreach (var b in new[] { Bone.HandL, Bone.HandR }) _sk.SetBonePoseScale((int)b, Vector3.One * 1.15f);
			foreach (var b in new[] { Bone.FootL, Bone.FootR }) _sk.SetBonePoseScale((int)b, Vector3.One * 1.08f);
		}
		var moved = new Vector2(at.X - _last.X, at.Z - _last.Z).Length();
		var inst = dt > 0 && moved < 1f ? moved / dt : 0;
		_speed = Mathf.Lerp(_speed, inst, 1f - MathF.Exp(-dt * 7f));
		_last = at;

		var prev = _yaw;
		_yaw = Mathf.LerpAngle(_yaw, target, 1f - MathF.Exp(-dt * 11f));
		var d = _yaw - prev;
		while (d > MathF.PI) d -= Mathf.Tau;
		while (d < -MathF.PI) d += Mathf.Tau;
		_turn = Mathf.Lerp(_turn, dt > 0 ? d / dt : 0, 1f - MathF.Exp(-dt * 10f));

		Position = at;
		Rotation = new Vector3(0, _yaw, 0);
		Pose = pose;
		_motion.Update(dt, pose, _speed, _turn);
		var rot = _motion.Rot;
		for (var i = 1; i < Body.Bones; i++) _sk.SetBonePoseRotation(i, rot[i]);
		_sk.SetBonePosePosition((int)Bone.Hips, _motion.HipsPos);
		_sk.SetBonePoseRotation((int)Bone.Root, _motion.RootRot);
		_sk.SetBonePosePosition((int)Bone.Root, _motion.RootPos);
	}

	BoneAttachment3D? _gun;

	/** A pistol in the right hand while they carry one (guards, or anyone who picked one up). */
	public void SetArmed(bool on)
	{
		if (_gun == null)
		{
			if (!on) return;
			var dark = new StandardMaterial3D { AlbedoColor = new Color(0.1f, 0.1f, 0.12f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
			_gun = new BoneAttachment3D { BoneIdx = (int)Bone.HandR };
			_sk.AddChild(_gun);
			var body = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.045f, 0.07f, 0.24f) }, MaterialOverride = dark, Position = new Vector3(0, -0.06f, 0.08f) };
			_gun.AddChild(body);
			_gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.11f, 0.06f) }, MaterialOverride = dark, Position = new Vector3(0, -0.03f, -0.02f) });
		}
		_gun.Visible = on;
	}

	/** 0 off, 1 the host you're in; `struggle` turns it hot. */
	public void SetRim(bool on, bool struggle)
	{
		var want = on ? (struggle ? 2 : 1) : 0;
		if (want == _rim) return;
		_rim = want;
		_mesh.MaterialOverlay = want == 0 ? null : RimMat(want == 2);
	}
}
