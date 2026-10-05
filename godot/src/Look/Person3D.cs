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
 * animated in code (People/Motion): a walk and a run whose feet plant without sliding, standing
 * feet that step round when the body turns, an idle that breathes and shifts its weight, working,
 * dazed, the fall and lying down; one-shot acts (Act) and a pistol held low or aimed (SetArmed,
 * SetAiming). One mesh, three shared materials and an ink pass. The cyan glint at the nape is the
 * implant (what makes someone wearable); the rim shell shows whose eyes you're behind.
 */
public partial class Person3D : Node3D
{
	readonly Skeleton3D _sk;
	readonly MeshInstance3D _mesh;
	readonly Motion _motion;
	readonly string _roleId;
	readonly Color _role;
	float _yaw, _turn, _flash;
	Vector2 _vel;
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
		_roleId = look.Role;
		_role = Paint.RoleColour(look.Role);
		_mesh = new MeshInstance3D
		{
			Mesh = m.Commit(k => Mat(k, _roleId, _role)),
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

	static float Wrap(float a)
	{
		while (a > MathF.PI) a -= Mathf.Tau;
		while (a < -MathF.PI) a += Mathf.Tau;
		return a;
	}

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
		var moved = new Vector2(at.X - _last.X, at.Z - _last.Z);
		var inst = dt > 0 && moved.Length() < 1f ? moved / dt : Vector2.Zero;
		_vel = _vel.Lerp(inst, 1f - MathF.Exp(-dt * 14f));
		_last = at;

		var prev = _yaw;
		_yaw = Mathf.LerpAngle(_yaw, target, 1f - MathF.Exp(-dt * 10f));
		var d = Wrap(_yaw - prev);
		_turn = Mathf.Lerp(_turn, dt > 0 ? d / dt : 0, 1f - MathF.Exp(-dt * 10f));

		Position = at;
		Rotation = new Vector3(0, _yaw, 0);
		Pose = pose;
		// The ground velocity in the body's own frame (x to its left, y ahead).
		var (s, c) = MathF.SinCos(-_yaw);
		var local = new Vector2(_vel.X * c + _vel.Y * s, -_vel.X * s + _vel.Y * c);
		_motion.Update(dt, pose, local, _turn, Wrap(target - _yaw), new Vector2(at.X, at.Z), _yaw, target);
		var rot = _motion.Rot;
		for (var i = 1; i < Body.Bones; i++) _sk.SetBonePoseRotation(i, rot[i]);
		_sk.SetBonePosePosition((int)Bone.Hips, _motion.HipsPos);
		_sk.SetBonePoseRotation((int)Bone.Root, _motion.RootRot);
		_sk.SetBonePosePosition((int)Bone.Root, _motion.RootPos);
		_flash = Math.Max(0, _flash - dt);
		if (_muzzle != null) _muzzle.Visible = _flash > 0 && _gun!.Visible;
	}

	/**
	 * A one-shot act: "punch" (a straight right, then a left hook, alternating; about a quarter
	 * second), "shoot" (the pistol up along the facing, a kick and a muzzle flash, then held up a
	 * moment), "hit" (a flinch). The fall comes by itself when the pose goes to Down.
	 */
	public void Act(string act)
	{
		_motion.Act(act);
		if (act == "shoot") _flash = 0.05f;
	}

	/** Hold the pistol up in both hands along the facing (guards drawing on someone, your armed host), or lower it. */
	public void SetAiming(bool on) => _motion.Aiming = on;

	BoneAttachment3D? _gun;
	MeshInstance3D? _muzzle;

	/** A pistol in the right hand while they carry one (guards, or anyone who picked one up): held low, pointing at the floor ahead. */
	public void SetArmed(bool on)
	{
		_motion.Armed = on;
		if (_gun == null)
		{
			if (!on) return;
			_gun = new BoneAttachment3D { BoneIdx = (int)Bone.HandR };
			_sk.AddChild(_gun);
			_gun.AddChild(new MeshInstance3D { Mesh = Pistol(_roleId, _role) });
			_muzzle = new MeshInstance3D { Mesh = Flash(_roleId, _role), Visible = false };
			_gun.AddChild(_muzzle);
		}
		_gun.Visible = on;
	}

	/**
	 * The pistol, in the hand's frame: the hand's fingers run along -Y and its thumb is +Z, so the
	 * slide sits along -Y on the thumb side of the fist and the grip goes down into it. Aimed, the
	 * fingers point along the facing and the thumb is up.
	 */
	static ArrayMesh Pistol(string roleId, Color role)
	{
		var b = new MeshBuilder();
		var metal = new Color(0.2f, 0.21f, 0.25f);
		b.Box("trim", new Vector3(-0.017f, -0.2f, 0.036f), new Vector3(0.017f, 0.012f, 0.076f), metal);    // the slide
		b.Box("trim", new Vector3(-0.015f, -0.045f, -0.03f), new Vector3(0.015f, 0.008f, 0.04f), metal);   // the grip
		return b.Commit(k => Mat(k, roleId, role));
	}

	/** A muzzle flash: a hot star a few texels across at the end of the slide. */
	static ArrayMesh Flash(string roleId, Color role)
	{
		var b = new MeshBuilder();
		var hot = new Color(1f, 0.86f, 0.4f);
		b.BoxC("emit", new Vector3(0, -0.25f, 0.056f), new Vector3(0.05f, 0.1f, 0.05f), hot);
		b.BoxC("emit", new Vector3(0, -0.23f, 0.056f), new Vector3(0.11f, 0.04f, 0.11f), hot);
		return b.Commit(k => Mat(k, roleId, role));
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
