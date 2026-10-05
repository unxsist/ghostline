using System;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look.People;

/** How a role stands about when it has nothing to do with its hands. */
public enum Stance { Loose, Pockets, Belt, Clasped, Crossed, Pouch, HipHand }

/**
 * Procedural animation for a person: a walk cycle with real contact and passing poses (stride
 * matched to the ground speed, so feet don't skate), a run, an idle that breathes, shifts its weight
 * and glances about, working at a desk, dazed, and lying down. Arms that hold something use a
 * two-bone IK; coat tails hang on springs. Everything is deterministic from time and a seed.
 */
public sealed class Motion
{
	readonly Body _b;
	readonly Stance _stance;
	readonly bool _coat, _skirt, _scrub;
	readonly float _seed;

	readonly Vector3[] _e = new Vector3[Body.Bones];           // local euler targets
	readonly Quaternion?[] _ik = new Quaternion?[Body.Bones];  // arm overrides
	public readonly Quaternion[] Rot = new Quaternion[Body.Bones];
	readonly Quaternion[] _from = new Quaternion[Body.Bones];
	public Vector3 HipsPos;
	Vector3 _fromHips;
	public Vector3 RootPos;
	public Quaternion RootRot = Quaternion.Identity;
	Vector3 _fromRootPos;
	Quaternion _fromRootRot = Quaternion.Identity;

	readonly Vector3[] _idleE = new Vector3[Body.Bones];
	readonly Quaternion?[] _idleIk = new Quaternion?[Body.Bones];
	Vector3 _hip;
	float _t, _phase, _walkW, _runW, _glance, _blend = 1, _blendLen = 0.25f;
	Pose _pose = Pose.Idle;
	bool _started;
	// Coat springs: fore/aft and sideways swing, and their velocities.
	float _coatX, _coatXv, _coatZ, _coatZv;

	public Motion(Body body, Stance stance, bool coat, bool skirt, bool scrub, float seed)
	{
		_b = body;
		_stance = stance;
		_coat = coat;
		_skirt = skirt;
		_scrub = scrub;
		_seed = seed;
		for (var i = 0; i < Body.Bones; i++) Rot[i] = _from[i] = Quaternion.Identity;
		HipsPos = _b.Local((int)Bone.Hips);
		_t = seed * 37f;
	}

	/** People hold their heads a touch up: the camera looks down steeply, and faces need the pixels. */
	const float ChinUp = 0.2f;

	/** Heads are drawn a size up (Person3D scales the head bone). */
	public const float HeadScale = 1.12f;

	static readonly (float Side, Bone Thigh, Bone Shin, Bone Foot)[] Legs = [(1f, Bone.ThighL, Bone.ShinL, Bone.FootL), (-1f, Bone.ThighR, Bone.ShinR, Bone.FootR)];
	static readonly (float Side, Bone Upper, Bone Fore)[] Arms = [(1f, Bone.ArmL, Bone.ForeL), (-1f, Bone.ArmR, Bone.ForeR)];

	static float Smooth(float x) => x * x * (3 - 2 * x);

	static float Hash(float n)
	{
		var h = MathF.Sin(n * 127.1f + 311.7f) * 43758.5453f;
		return h - MathF.Floor(h);
	}

	/** Advance by dt. `speed` is ground speed (m/s), `turn` the yaw rate (rad/s). */
	public void Update(float dt, Pose pose, float speed, float turn)
	{
		_t += dt;
		if (!_started)
		{
			_started = true;
			_pose = pose;
		}
		if (pose != _pose)
		{
			Array.Copy(Rot, _from, Rot.Length);
			_fromHips = HipsPos;
			_fromRootPos = RootPos;
			_fromRootRot = RootRot;
			_blend = 0;
			_blendLen = pose == Pose.Down || _pose == Pose.Down ? 0.45f : 0.22f;
			_pose = pose;
		}
		Array.Clear(_e);
		Array.Clear(_ik);
		_hip = Vector3.Zero;
		var rootPos = Vector3.Zero;
		var rootRot = Quaternion.Identity;

		var moving = pose == Pose.Walk && speed > 0.15f;
		_walkW = Mathf.MoveToward(_walkW, moving ? 1 : 0, dt * 5f);
		_runW = Mathf.Lerp(_runW, Math.Clamp((speed - 1.7f) / 0.7f, 0f, 1f), 1 - MathF.Exp(-dt * 6));

		switch (pose)
		{
			case Pose.Use:
				Work();
				break;
			case Pose.Dazed:
				Dazed();
				break;
			case Pose.Down:
				Down(ref rootPos, ref rootRot);
				break;
			default:
				Idle(dt);
				if (_walkW > 0.001f)
				{
					Array.Copy(_e, _idleE, _e.Length);
					Array.Copy(_ik, _idleIk, _ik.Length);
					var idleHip = _hip;
					Array.Clear(_e);
					Array.Clear(_ik);
					_hip = Vector3.Zero;
					Walk(dt, Math.Max(speed, 0.6f), turn);
					var w = Smooth(_walkW);
					for (var i = 0; i < Body.Bones; i++)
					{
						if (_idleIk[i] is not null || _ik[i] is not null)
						{
							var qi = _idleIk[i] ?? Quaternion.FromEuler(_idleE[i]);
							var qw = _ik[i] ?? Quaternion.FromEuler(_e[i]);
							_ik[i] = qi.Slerp(qw, w);
						}
						_e[i] = _idleE[i].Lerp(_e[i], w);
					}
					_hip = idleHip.Lerp(_hip, w);
				}
				break;
		}

		CoatSprings(dt, pose, speed, turn);
		if (pose != Pose.Down) _e[(int)Bone.Head].X -= ChinUp;

		for (var i = 0; i < Body.Bones; i++)
			Rot[i] = _ik[i] ?? Quaternion.FromEuler(_e[i]);
		var hipsPos = _b.Local((int)Bone.Hips) + _hip;
		if (_blend < 1)
		{
			_blend = Math.Min(1, _blend + dt / _blendLen);
			var k = Smooth(_blend);
			for (var i = 0; i < Body.Bones; i++) Rot[i] = _from[i].Slerp(Rot[i], k);
			hipsPos = _fromHips.Lerp(hipsPos, k);
			rootPos = _fromRootPos.Lerp(rootPos, k);
			rootRot = _fromRootRot.Slerp(rootRot, k);
		}
		HipsPos = hipsPos;
		RootPos = rootPos;
		RootRot = rootRot;
	}

	void Set(Bone b, float x, float y = 0, float z = 0) => _e[(int)b] = new Vector3(x, y, z);
	void Add(Bone b, float x, float y = 0, float z = 0) => _e[(int)b] += new Vector3(x, y, z);

	// ------------------------------------------------------------------ the walk and the run

	void Walk(float dt, float speed, float turn)
	{
		var run = _runW;
		var cycle = Mathf.Lerp(1.42f, 2.05f, run) * (_skirt ? 0.9f : 1f);
		_phase = (_phase + dt * speed / cycle * Mathf.Tau) % Mathf.Tau;
		var amp = Math.Clamp(speed / 1.4f, 0.45f, 1.15f) * (_skirt ? 0.85f : 1f);
		var p = _phase;
		foreach (var (side, thigh, shin, foot) in Legs)
		{
			var q = (p + (side > 0 ? 0 : MathF.PI)) % Mathf.Tau;
			var swing = (0.34f + 0.2f * run) * amp;
			var th = -swing * MathF.Sin(q) - (0.07f + 0.1f * run) * amp;   // forward is negative; hips flex more than they extend
			var flex = MathF.Max(0, MathF.Cos(q + 0.62f));            // the knee folds from heel-off, peaking early in the swing
			var load = MathF.Exp(-MathF.Pow(Wrap(q - 1.95f), 2) / 0.18f); // a soft knee as weight comes on
			var knee = (0.95f + 0.8f * run) * amp * MathF.Pow(flex, 1.4f) + (0.12f + 0.2f * run) * load;
			var ankle = -0.2f * amp * MathF.Pow(MathF.Max(0, MathF.Sin(q)), 3)            // heel strike: toes up
				+ 0.5f * amp * MathF.Pow(MathF.Max(0, -MathF.Sin(q + 0.5f)), 3);           // toe-off: toes down
			Set(thigh, th - 0.08f * run, 0, side * 0.02f);
			Set(shin, knee);
			Set(foot, ankle - th - knee);
		}
		// The pelvis: lowest at contact, highest passing; swaying over the stance foot, turning with the stride.
		var bob = (0.022f + 0.03f * run) * amp;
		_hip += new Vector3(-0.022f * amp * (1 - run * 0.5f) * MathF.Cos(p), bob * MathF.Cos(2 * p) - 0.03f * run - 0.008f, 0);
		var yaw = 0.11f * amp * MathF.Sin(p);
		Set(Bone.Hips, 0.04f * run, -yaw, -0.05f * amp * MathF.Cos(p));
		Set(Bone.Spine, 0.05f + 0.1f * run, yaw * 0.5f, 0.03f * amp * MathF.Cos(p));
		Set(Bone.Chest, 0.02f + 0.06f * run - 0.015f * MathF.Cos(2 * p), yaw * 0.9f, 0.015f * amp * MathF.Cos(p));
		Set(Bone.Neck, -0.03f - 0.06f * run, -yaw * 0.6f);
		Set(Bone.Head, -0.02f - 0.05f * run + 0.02f * MathF.Cos(2 * p), -yaw * 0.6f + Math.Clamp(turn * 0.12f, -0.4f, 0.4f));
		// Arms swing against the legs; elbows fold more as it becomes a run.
		var arm = (0.34f + 0.1f * run) * amp;
		var pockets = _stance == Stance.Pockets && run < 0.5f;
		foreach (var (side, upper, fore) in Arms)
		{
			var a = arm * MathF.Sin(p) * side + 0.1f * run;
			Set(upper, a, 0, side * (0.07f + 0.05f * run));
			Set(fore, -0.22f - 0.95f * run - 0.15f * MathF.Max(0, -a), 0, 0);
		}
		if (pockets) StanceArms(0.7f);
		// Lean into turns.
		Add(Bone.Hips, 0, 0, Math.Clamp(-turn * 0.03f * speed, -0.12f, 0.12f));
	}

	static float Wrap(float a)
	{
		while (a > MathF.PI) a -= Mathf.Tau;
		while (a < -MathF.PI) a += Mathf.Tau;
		return a;
	}

	// ------------------------------------------------------------------ standing about

	void Idle(float dt)
	{
		var t = _t;
		var breathe = MathF.Sin(t * Mathf.Tau / (3.8f + _seed * 1.2f));
		// Weight on one leg, then the other, every several seconds: a soft contrapposto.
		var period = 7f + _seed * 5f;
		var ws = MathF.Tanh(3f * MathF.Sin(t * Mathf.Tau / period + _seed * 9f));
		var roll = 0.045f * ws;
		_hip += new Vector3(0.026f * ws, -0.006f - 0.004f * MathF.Abs(ws), 0);
		Set(Bone.Hips, 0, 0.04f * ws, roll);
		Set(Bone.Spine, -0.01f, -0.02f * ws, -roll * 0.7f);
		Set(Bone.Chest, -0.012f * breathe, -0.015f * ws, -roll * 0.35f);
		var relaxL = MathF.Max(0, -ws);
		var relaxR = MathF.Max(0, ws);
		Set(Bone.ThighL, -0.04f * relaxL, 0.05f * relaxL, -roll - 0.03f * ws + 0.035f);
		Set(Bone.ShinL, 0.14f * relaxL);
		Set(Bone.FootL, -0.06f * relaxL, 0.12f, roll * 0.5f - 0.035f);
		Set(Bone.ThighR, -0.04f * relaxR, -0.05f * relaxR, -roll - 0.03f * ws - 0.035f);
		Set(Bone.ShinR, 0.14f * relaxR);
		Set(Bone.FootR, -0.06f * relaxR, -0.12f, roll * 0.5f + 0.035f);
		// Now and then, a glance: somewhere off to the side for a moment, then back.
		var slot = MathF.Floor(t / 2.7f + _seed * 5);
		var r = Hash(slot + _seed * 13);
		var target = r < 0.5f ? 0 : r < 0.68f ? -0.55f : r < 0.86f ? 0.5f : r < 0.93f ? -0.25f : 0.3f;
		_glance = Mathf.Lerp(_glance, target, 1 - MathF.Exp(-dt * 5f));
		Set(Bone.Neck, 0.02f, _glance * 0.4f);
		Set(Bone.Head, 0.04f + 0.01f * breathe, _glance * 0.6f, -0.04f * _glance + roll * 0.4f);
		// Arms: loose, or held as the role holds them.
		foreach (var (side, upper, fore) in Arms)
		{
			Set(upper, -0.03f, 0, side * (0.1f + 0.012f * breathe));
			Set(fore, -0.16f, 0, -side * 0.04f);
		}
		StanceArms(1);
	}

	/** Hands where the stance keeps them, through the arm IK. */
	void StanceArms(float w)
	{
		var k = _b.Wa / 0.135f;
		switch (_stance)
		{
			case Stance.Pockets:
				Reach(1, new Vector3(0.155f * k, 0.9f, 0.075f), w, new Vector3(0.5f, 0, -1), wrist: new Vector3(0.1f, 0, -0.15f));
				Reach(-1, new Vector3(-0.155f * k, 0.9f, 0.075f), w, new Vector3(-0.5f, 0, -1), wrist: new Vector3(0.1f, 0, 0.15f));
				break;
			case Stance.Belt:
				Reach(1, new Vector3(0.12f * k, 1.0f, 0.12f), w, new Vector3(1, -0.2f, -0.6f), wrist: new Vector3(-0.3f, 0, 0.2f));
				Reach(-1, new Vector3(-0.12f * k, 1.0f, 0.12f), w, new Vector3(-1, -0.2f, -0.6f), wrist: new Vector3(-0.3f, 0, -0.2f));
				break;
			case Stance.Clasped:
				Reach(1, new Vector3(0.035f, 0.98f, 0.15f * k), w, new Vector3(1, -0.4f, -0.5f), wrist: new Vector3(-0.4f, 0, -0.5f));
				Reach(-1, new Vector3(-0.025f, 0.99f, 0.16f * k), w, new Vector3(-1, -0.4f, -0.5f), wrist: new Vector3(-0.4f, 0, 0.5f));
				break;
			case Stance.Crossed:
				Reach(1, new Vector3(-0.12f * k, 1.2f, 0.16f * k), w, new Vector3(1, -0.6f, -0.2f), wrist: new Vector3(-0.2f, 0, -1.2f));
				Reach(-1, new Vector3(0.11f * k, 1.24f, 0.18f * k), w, new Vector3(-1, -0.6f, -0.2f), wrist: new Vector3(-0.2f, 0, 1.2f));
				break;
			case Stance.Pouch:
				Reach(1, new Vector3(0.05f, 1.09f, 0.14f * k), w, new Vector3(1, -0.3f, -0.4f), wrist: new Vector3(-0.2f, 0, -0.8f));
				Reach(-1, new Vector3(-0.05f, 1.09f, 0.14f * k), w, new Vector3(-1, -0.3f, -0.4f), wrist: new Vector3(-0.2f, 0, 0.8f));
				break;
			case Stance.HipHand:
				Reach(1, new Vector3(_b.Wa + 0.06f, 1.03f, 0.0f), w, new Vector3(1, 0.1f, -0.6f), wrist: new Vector3(0, 0, 0.6f));
				break;
		}
	}

	// ------------------------------------------------------------------ working, dazed, down

	void Work()
	{
		var t = _t;
		if (_scrub)
		{
			// Wiping a surface down: bent over, one hand circling, the other braced.
			_hip += new Vector3(0, -0.05f, -0.04f);
			Set(Bone.Hips, 0.12f);
			Set(Bone.Spine, 0.2f);
			Set(Bone.Chest, 0.12f, 0.08f * MathF.Sin(t * 4.2f));
			Set(Bone.Head, 0.25f, -0.1f);
			foreach (var (_, thigh, shin, foot) in Legs)
			{
				Set(thigh, -0.32f);
				Set(shin, 0.38f);
				Set(foot, -0.06f);
			}
			var c = new Vector3(-0.1f + 0.09f * MathF.Cos(t * 4.2f), 0.86f + 0.035f * MathF.Sin(t * 4.2f), 0.5f);
			Reach(-1, c, 1, new Vector3(-1, -0.2f, -0.6f), wrist: new Vector3(-0.9f, 0, 0));
			Reach(1, new Vector3(0.2f, 0.86f, 0.36f), 1, new Vector3(1, -0.1f, -0.5f), wrist: new Vector3(-1.1f, 0, 0));
			return;
		}
		// At a desk or a console: leaning in, forearms forward, fingers busy.
		var nod = 0.03f * MathF.Sin(t * 0.7f + _seed * 4);
		Set(Bone.Hips, 0.04f);
		Set(Bone.Spine, 0.08f);
		Set(Bone.Chest, 0.05f, 0.04f * MathF.Sin(t * 0.33f + _seed));
		Set(Bone.Neck, 0.1f);
		Set(Bone.Head, 0.18f + nod, 0.12f * MathF.Sin(t * 0.21f + _seed * 3));
		Set(Bone.ThighL, -0.02f); Set(Bone.ThighR, 0.02f);
		Set(Bone.ShinL, 0.06f); Set(Bone.ShinR, 0.04f);
		foreach (var (s, _, _) in Arms)
		{
			var k = s > 0 ? 0f : 1.7f;
			var tap = 0.016f * MathF.Pow(MathF.Max(0, MathF.Sin(t * 13f + k + _seed * 3)), 6);
			var drift = 0.025f * MathF.Sin(t * 1.1f + k * 2);
			var target = new Vector3(s * 0.12f + drift, 1.0f + tap, 0.36f);
			Reach(s, target, 1, new Vector3(s, -0.4f, -0.5f), wrist: new Vector3(-0.15f, 0, 0));
		}
	}

	void Dazed()
	{
		var t = _t;
		var sx = MathF.Sin(t * 1.6f + _seed);
		var sz = MathF.Sin(t * 1.05f + 1 + _seed);
		_hip += new Vector3(0.045f * sx, -0.05f + 0.01f * MathF.Sin(t * 3.2f), 0.03f * sz);
		Set(Bone.Hips, 0.05f + 0.04f * sz, 0.05f * sx, 0.07f * sx);
		Set(Bone.Spine, 0.07f, 0, -0.05f * sx);
		Set(Bone.Chest, 0.05f, 0.06f * sz, 0.07f * MathF.Sin(t * 1.3f));
		Set(Bone.Neck, 0.06f);
		Set(Bone.Head, 0.22f + 0.06f * sz, -0.15f, 0.2f * MathF.Sin(t * 0.9f));
		foreach (var (side, thigh, shin, foot) in Legs)
		{
			Set(thigh, -0.2f - 0.04f * side * sz, side * 0.12f, -0.07f * sx + side * 0.05f);
			Set(shin, 0.34f + 0.05f * side * sz);
			Set(foot, -0.12f, 0, 0.04f * sx);
		}
		// One hand to the temple; the other out a little, for balance.
		Reach(-1, HeadPoint(new Vector3(-0.115f, 0.11f, 0.02f)), 1, new Vector3(-0.5f, -0.9f, 0.45f), wrist: new Vector3(-0.3f, 0, -0.5f));
		Set(Bone.ArmL, -0.15f + 0.1f * sz, 0, 0.32f + 0.12f * sx);
		Set(Bone.ForeL, -0.4f);
	}

	void Down(ref Vector3 rootPos, ref Quaternion rootRot)
	{
		// On the back, head away from where they faced, limbs fallen where they fell.
		rootRot = Quaternion.FromEuler(new Vector3(-MathF.PI / 2, 0, 0));
		rootPos = new Vector3(0, _coat ? 0.13f : 0.112f, 0.95f);
		var s = _seed > 0.5f ? 1f : -1f;
		Set(Bone.Hips, 0, 0, 0.04f * s);
		Set(Bone.Spine, -0.03f, 0, 0.05f * s);
		Set(Bone.Chest, -0.02f, 0.06f * s, 0.04f * s);
		Set(Bone.Neck, -0.15f);
		Set(Bone.Head, -0.05f, 0.85f * s, 0.15f * s);
		Set(Bone.ArmL, 0.16f, 0, 0.95f);
		Set(Bone.ForeL, 0, 0, 1.05f);
		Set(Bone.HandL, 0, 0, 0.3f);
		Set(Bone.ArmR, 0.18f, 0, -0.42f);
		Set(Bone.ForeR, 0, 0, -0.35f);
		Set(Bone.ThighL, 0.1f, 0.3f, 0.17f);
		Set(Bone.ShinL, 0.08f);
		Set(Bone.FootL, 0.5f, 0, 0.5f);
		Set(Bone.ThighR, 0.04f, -0.35f, -0.34f);
		Set(Bone.ShinR, 0.05f, 0, 0.62f);
		Set(Bone.FootR, 0.45f, 0, -0.55f);
	}

	/** A point given in the head's frame, in model space, from this frame's (partial) pose. */
	Vector3 HeadPoint(Vector3 local)
	{
		var x = Chain(Bone.Chest);
		x *= Xf(Bone.Neck);
		x *= Xf(Bone.Head);
		return x * (local * HeadScale);
	}

	Transform3D Xf(Bone b) => new(new Basis(Quaternion.FromEuler(_e[(int)b])), _b.Local((int)b));

	/** The model-space transform of the chest (through hips and spine), for this frame's targets. */
	Transform3D Chain(Bone upTo)
	{
		var x = new Transform3D(new Basis(Quaternion.FromEuler(_e[(int)Bone.Hips])), _b.Local((int)Bone.Hips) + _hip);
		x *= Xf(Bone.Spine);
		if (upTo == Bone.Chest) x *= Xf(Bone.Chest);
		return x;
	}

	/**
	 * Two-bone IK: put the wrist on `target` (model space), the elbow toward `pole` (chest space);
	 * blended in by `w` over whatever the arm was doing.
	 */
	void Reach(float side, Vector3 target, float w, Vector3 pole, Vector3 wrist = default)
	{
		var (arm, fore, hand) = side > 0 ? (Bone.ArmL, Bone.ForeL, Bone.HandL) : (Bone.ArmR, Bone.ForeR, Bone.HandR);
		var chest = Chain(Bone.Chest);
		var t = chest.AffineInverse() * target;
		var s = _b.J(arm) - _b.J(Bone.Chest);
		var l1 = (_b.J(fore) - _b.J(arm)).Length();
		var l2 = (_b.J(hand) - _b.J(fore)).Length();
		var d = t - s;
		var dist = Math.Clamp(d.Length(), MathF.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.002f);
		var u = d.Normalized();
		var v = pole - u * pole.Dot(u);
		if (v.LengthSquared() < 1e-6f) v = new Vector3(0, 0, -1) - u * -u.Z;
		v = v.Normalized();
		var cosA = Math.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2 * l1 * dist), -1f, 1f);
		var sinA = MathF.Sqrt(1 - cosA * cosA);
		var elbow = s + (u * cosA + v * sinA) * l1;
		var wristP = s + u * dist;
		var restUpper = (_b.J(fore) - _b.J(arm)).Normalized();
		var restFore = (_b.J(hand) - _b.J(fore)).Normalized();
		var q1 = Arc(restUpper, (elbow - s).Normalized());
		var q2 = Arc(restFore, q1.Inverse() * (wristP - elbow).Normalized());
		var cur1 = Quaternion.FromEuler(_e[(int)arm]);
		var cur2 = Quaternion.FromEuler(_e[(int)fore]);
		_ik[(int)arm] = (_ik[(int)arm] ?? cur1).Slerp(q1, w);
		_ik[(int)fore] = (_ik[(int)fore] ?? cur2).Slerp(q2, w);
		_e[(int)hand] = _e[(int)hand].Lerp(wrist, w);
	}

	static Quaternion Arc(Vector3 from, Vector3 to)
	{
		var c = from.Cross(to);
		var d = from.Dot(to);
		if (c.LengthSquared() < 1e-10f) return d > 0 ? Quaternion.Identity : new Quaternion(new Vector3(1, 0, 0), MathF.PI);
		return new Quaternion(c.Normalized(), MathF.Acos(Math.Clamp(d, -1f, 1f)));
	}

	// ------------------------------------------------------------------ the coat on springs

	void CoatSprings(float dt, Pose pose, float speed, float turn)
	{
		if (!_coat) return;
		var drag = pose == Pose.Walk ? Math.Min(speed, 3f) : 0f;
		var targetX = drag * 0.045f;
		var targetZ = Math.Clamp(turn * 0.05f, -0.25f, 0.25f);
		var k = 70f;
		var c = 7f;
		dt = Math.Min(dt, 1f / 30);
		_coatXv += (k * (targetX - _coatX) - c * _coatXv) * dt;
		_coatX += _coatXv * dt;
		_coatZv += (k * (targetZ - _coatZ) - c * _coatZv) * dt;
		_coatZ += _coatZv * dt;
		var thL = _e[(int)Bone.ThighL].X;
		var thR = _e[(int)Bone.ThighR].X;
		var flare = drag * 0.03f + MathF.Abs(_coatX) * 0.15f;
		var bob = 0.04f * MathF.Sin(_phase * 2 + 0.8f) * Math.Min(1, drag);
		if (pose == Pose.Down)
		{
			Set(Bone.CoatFL, 0.25f, 0, 0.32f);
			Set(Bone.CoatFR, 0.25f, 0, -0.22f);
			Set(Bone.CoatBL, 0.1f, 0, 0.12f);
			Set(Bone.CoatBR, 0.1f, 0, -0.12f);
			return;
		}
		// Fronts follow the thighs forward and trail behind; backs are kicked by the thighs going back.
		Set(Bone.CoatFL, Math.Min(thL, 0) * 0.3f + _coatX * 0.4f + bob, -0.18f * Math.Min(1, drag), flare + 0.03f + _coatZ);
		Set(Bone.CoatFR, Math.Min(thR, 0) * 0.3f + _coatX * 0.4f + bob, 0.18f * Math.Min(1, drag), -flare - 0.03f + _coatZ);
		Set(Bone.CoatBL, Math.Max(thL, 0) * 0.3f + _coatX * 0.8f + bob, 0, flare * 0.5f + 0.02f + _coatZ);
		Set(Bone.CoatBR, Math.Max(thR, 0) * 0.3f + _coatX * 0.8f + bob, 0, -flare * 0.5f - 0.02f + _coatZ);
	}
}
