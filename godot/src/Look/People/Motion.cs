using System;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look.People;

/** How a role stands about when it has nothing to do with its hands. */
public enum Stance { Loose, Pockets, Belt, Clasped, Crossed, Pouch, HipHand }

/**
 * Procedural animation for a person, deterministic from time and a seed. Feet are placed, not
 * swung: walking and running, each foot is planted and rolls heel to toe while the body passes over
 * it (the stride matched to the ground speed and direction, so nothing skates), then lifts and swings
 * through to the next strike; standing, each foot stays where it was put on the floor and steps back
 * under the body when it turns or shifts. Two-bone IK puts every foot and every busy hand. Over the
 * legs the pelvis bobs, sways and turns with the stride, the chest counters it, the arms swing and
 * the head stays level; standing breathes, shifts its weight and glances about; then working, dazed,
 * the fall and lying there. On top: one-shot acts (a jab or a hook, a shot and its kick, a flinch),
 * a pistol held low or aimed along the facing, and the head leading every turn. Coat tails swing on
 * springs.
 */
public sealed class Motion
{
	readonly Body _b;
	readonly Stance _stance;
	readonly bool _coat, _skirt, _scrub;
	readonly float _seed;
	readonly float _l1, _l2;

	readonly Vector3[] _e = new Vector3[Body.Bones];          // local euler targets
	readonly Quaternion?[] _ik = new Quaternion?[Body.Bones]; // overrides: IK, held hands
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
	float _t, _phase, _walkW, _runW, _glance, _blend = 1, _blendLen = 0.25f, _downT = 9, _lastStep;
	Pose _pose = Pose.Idle;
	bool _started, _legsBlend;
	Vector2 _lastPos;
	// Coat springs: fore/aft and sideways swing, and their velocities.
	float _coatX, _coatXv, _coatZ, _coatZv;

	/** Carrying a pistol (held low unless aiming), and holding it up along the facing. */
	public bool Armed, Aiming;
	float _aimW, _shootHold;
	string _act = "";
	float _actT = 9;
	int _acts;

	public Motion(Body body, Stance stance, bool coat, bool skirt, bool scrub, float seed)
	{
		_b = body;
		_stance = stance;
		_coat = coat;
		_skirt = skirt;
		_scrub = scrub;
		_seed = seed;
		_l1 = _b.Local((int)Bone.ShinL).Length();
		_l2 = _b.Local((int)Bone.FootL).Length();
		for (var i = 0; i < Body.Bones; i++) Rot[i] = _from[i] = Quaternion.Identity;
		HipsPos = _b.Local((int)Bone.Hips);
		_t = seed * 37f;
		_phase = seed;
	}

	/** People hold their heads a touch up: the camera looks down, and faces need the pixels. */
	const float ChinUp = 0.2f;

	/** Heads are drawn a size up (Person3D scales the head bone). */
	public const float HeadScale = 1.2f;

	const float AnkleY = 0.088f;
	/** Heel to the ball of the foot, along the sole. */
	const float Ball = 0.17f;
	const float StepTime = 0.2f;

	static readonly (float Side, Bone Thigh, Bone Shin, Bone Foot)[] Legs = [(1f, Bone.ThighL, Bone.ShinL, Bone.FootL), (-1f, Bone.ThighR, Bone.ShinR, Bone.FootR)];
	static readonly (float Side, Bone Upper, Bone Fore)[] Arms = [(1f, Bone.ArmL, Bone.ForeL), (-1f, Bone.ArmR, Bone.ForeR)];

	static float Smooth(float x) => x * x * (3 - 2 * x);

	static float Hash(float n)
	{
		var h = MathF.Sin(n * 127.1f + 311.7f) * 43758.5453f;
		return h - MathF.Floor(h);
	}

	static float Wrap(float a)
	{
		while (a > MathF.PI) a -= Mathf.Tau;
		while (a < -MathF.PI) a += Mathf.Tau;
		return a;
	}

	/** Rotate a floor vector (x, z) by a yaw, as a node's Y rotation does. */
	static Vector2 Turn(Vector2 v, float yaw)
	{
		var (s, c) = MathF.SinCos(yaw);
		return new Vector2(v.X * c + v.Y * s, -v.X * s + v.Y * c);
	}

	/** A one-shot act: "punch" (a jab, then a hook, alternating), "shoot" (the kick), "hit" (a flinch). */
	public void Act(string act)
	{
		if (act is not ("punch" or "shoot" or "hit")) return;
		_act = act;
		_actT = 0;
		_acts++;
		if (act == "shoot") _shootHold = 0.6f;
	}

	/**
	 * Advance by dt. `vel` is the ground velocity in the person's own frame (x to their left, y
	 * ahead; m/s), `turn` the yaw rate, `lead` how far the facing they're turning to is ahead of the
	 * body; `pos` and `yaw` place the body on the floor (for planted feet) and `wantYaw` is the facing
	 * it's turning to.
	 */
	public void Update(float dt, Pose pose, Vector2 vel, float turn, float lead, Vector2 pos, float yaw, float wantYaw)
	{
		_t += dt;
		var speed = vel.Length();
		if (!_started)
		{
			_started = true;
			_pose = pose;
			_downT = pose == Pose.Down ? 9 : 0;
			Plant(pos, wantYaw);
			_lastPos = pos;
		}
		// A jump (a placement, a new loop) isn't a walk: the feet go with it.
		if ((pos - _lastPos).Length() > 0.8f) Plant(pos, wantYaw);
		_lastPos = pos;
		if (pose != _pose)
		{
			Array.Copy(Rot, _from, Rot.Length);
			_fromHips = HipsPos;
			_fromRootPos = RootPos;
			_fromRootRot = RootRot;
			_blend = 0;
			_legsBlend = pose == Pose.Down || _pose == Pose.Down;
			_blendLen = pose == Pose.Down ? 0.1f : _pose == Pose.Down ? 0.45f : 0.2f;
			if (pose == Pose.Down) _downT = 0;
			if (_pose == Pose.Down) Plant(pos, wantYaw);
			_pose = pose;
		}
		Array.Clear(_e);
		Array.Clear(_ik);
		_hip = Vector3.Zero;
		var rootPos = Vector3.Zero;
		var rootRot = Quaternion.Identity;

		var moving = pose == Pose.Walk && speed > 0.2f;
		_walkW = Mathf.MoveToward(_walkW, moving ? 1 : 0, dt * 6f);
		_runW = Mathf.Lerp(_runW, Math.Clamp((speed - 1.9f) / 1.1f, 0f, 1f), 1 - MathF.Exp(-dt * 8));
		_shootHold = Math.Max(0, _shootHold - dt);
		_aimW = Mathf.MoveToward(_aimW, (Aiming || _shootHold > 0) && pose is not (Pose.Down or Pose.Dazed) ? 1 : 0, dt * 9f);
		_actT += dt;
		if (_walkW > 0) Stride(dt, vel, speed);

		switch (pose)
		{
			case Pose.Use:
				Work();
				break;
			case Pose.Dazed:
				Dazed();
				break;
			case Pose.Down:
				_downT += dt;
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
					Walk(speed, turn);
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

		var standing = pose != Pose.Down;
		if (standing)
		{
			Layers(lead);
			_e[(int)Bone.Head].X -= ChinUp;
		}
		CoatSprings(dt, pose, speed, turn);
		for (var i = 0; i < Body.Bones; i++)
			Rot[i] = _ik[i] ?? Quaternion.FromEuler(_e[i]);
		if (standing) Stand(dt, pos, yaw, wantYaw);
		var hipsPos = _b.Local((int)Bone.Hips) + _hip;
		if (standing) hipsPos.Y = Reachable(hipsPos, Rot[(int)Bone.Hips]);

		// Blending from the last pose: the legs only when lying down is involved (standing, the planted feet carry over).
		var k = 1f;
		if (_blend < 1)
		{
			_blend = Math.Min(1, _blend + dt / _blendLen);
			k = Smooth(_blend);
			for (var i = 0; i < Body.Bones; i++)
				if (!standing || !IsLeg(i)) Rot[i] = _from[i].Slerp(Rot[i], k);
			hipsPos = _fromHips.Lerp(hipsPos, k);
			rootPos = _fromRootPos.Lerp(rootPos, k);
			rootRot = _fromRootRot.Slerp(rootRot, k);
		}
		HipsPos = hipsPos;
		RootPos = rootPos;
		RootRot = rootRot;
		if (standing)
		{
			for (var i = 0; i < 2; i++) LegIk(i);
			if (k < 1 && _legsBlend)
				for (var i = 0; i < Body.Bones; i++)
					if (IsLeg(i)) Rot[i] = _from[i].Slerp(Rot[i], k);
		}
	}

	static bool IsLeg(int b) => b is >= (int)Bone.ThighL and <= (int)Bone.FootR;

	void Set(Bone b, float x, float y = 0, float z = 0) => _e[(int)b] = new Vector3(x, y, z);
	void Add(Bone b, float x, float y = 0, float z = 0) => _e[(int)b] += new Vector3(x, y, z);

	// ------------------------------------------------------------------ the stride

	/** One foot's place in the stride: the ankle (model space), the foot's turn, the knee's way, and whether it bears weight. */
	readonly (Vector3 Ankle, Quaternion Rot, Vector3 Pole, bool Down, float Load)[] _gait = new (Vector3, Quaternion, Vector3, bool, float)[2];

	/**
	 * Advance the stride and place both feet in it. Walking, each foot is down six tenths of the
	 * cycle; running, about a third, with a flight between. Moving backwards, the walk plays in reverse.
	 */
	void Stride(float dt, Vector2 vel, float speed)
	{
		var r = _runW;
		var dir = speed > 0.05f ? vel / speed : new Vector2(0, 1);
		var back = dir.Y < -0.25f;
		var f = back ? -dir : dir;
		// Sideways, shorter quicker steps, so the legs don't cross.
		var cycle = Mathf.Lerp(0.75f + 0.4f * speed, 1.25f + 0.3f * speed, r) * (_skirt ? 0.9f : 1f) * (0.55f + 0.45f * MathF.Abs(f.Y));
		_phase = ((_phase + dt * speed / cycle * (back ? -1 : 1)) % 1 + 1) % 1;
		var duty = Mathf.Lerp(0.6f, 0.36f, r);
		var len = duty * cycle;
		var lift = Mathf.Lerp(0.08f, 0.26f, r);
		var strike = Mathf.Lerp(0.3f, 0.08f, r);
		var off = Mathf.Lerp(-0.55f, -0.8f, r);
		var yaw = Math.Clamp(MathF.Atan2(f.X, f.Y), -0.55f, 0.55f);
		var fw = new Vector3(f.X, 0, f.Y);
		for (var i = 0; i < 2; i++)
		{
			var side = i == 0 ? 1f : -1f;
			var q = (_phase + i * 0.5f) % 1;
			var (z, y, pitch, down, load) = Step(q, duty, len, lift, strike, off, r);
			var fy = yaw + side * 0.07f;
			_gait[i] = (new Vector3(side * (LX + 0.012f), y, 0) + fw * z, Quaternion.FromEuler(new Vector3(-pitch, fy, 0)), new Vector3(MathF.Sin(fy), 0, MathF.Cos(fy)), down, load);
		}
	}

	float LX => MathF.Abs(_b.J(Bone.ThighL).X);

	/** A foot at phase q of its stride (striking at 0): along the stride, height, pitch (toes up +), on the floor, how loaded. */
	static (float Z, float Y, float Pitch, bool Down, float Load) Step(float q, float duty, float len, float lift, float strike, float off, float run)
	{
		var heel0 = len / 2 - 0.09f;
		if (q < duty)
		{
			// Planted: the heel (then the ball) stays put on the floor while the body passes over it.
			var u = q / duty;
			var (z, y, p) = Roll(heel0 - u * len, u, strike, off, run);
			return (z, y, p, true, MathF.Sin(MathF.PI * u));
		}
		// Swinging through: off the toe, up (a heel kick when running), forward, down onto the heel.
		var s = (q - duty) / (1 - duty);
		var a = Roll(heel0 - len, 1, strike, off, run);
		var b = Roll(heel0, 0, strike, off, run);
		var e = Smooth(Math.Clamp((s - 0.12f * run) / (1 - 0.12f * run), 0f, 1f));
		var h = lift * MathF.Sin(MathF.PI * MathF.Pow(s, Mathf.Lerp(0.9f, 0.65f, run)));
		return (Mathf.Lerp(a.Z, b.Z, e), Mathf.Lerp(a.Y, b.Y, s) + h, Mathf.Lerp(a.Pitch, b.Pitch, Smooth(s)), false, 0);
	}

	/** The ankle over a planted foot with its heel at z: rocking on the heel, flat, then up onto the ball, as u goes through the stance. */
	static (float Z, float Y, float Pitch) Roll(float heel, float u, float strike, float off, float run)
	{
		var flat0 = Mathf.Lerp(0.18f, 0.1f, run);
		var flat1 = Mathf.Lerp(0.6f, 0.45f, run);
		if (u < flat0)
		{
			var p = strike * (1 - u / flat0);
			var (s, c) = MathF.SinCos(p);
			return (heel + 0.058f * c - AnkleY * s, 0.058f * s + AnkleY * c, p);
		}
		if (u <= flat1) return (heel + 0.058f, AnkleY, 0);
		var k = (u - flat1) / (1 - flat1);
		var pb = off * k * k;
		var (sb, cb) = MathF.SinCos(pb);
		return (heel + Ball - 0.112f * cb - AnkleY * sb, -0.112f * sb + AnkleY * cb, pb);
	}

	// ------------------------------------------------------------------ standing feet

	/** A foot planted on the floor (world metres and yaw), or a step under way, and this frame's target. */
	sealed class Foot(float side)
	{
		public readonly float Side = side;
		public Vector2 At, From, To;
		public float Yaw, FromYaw, ToYaw, Step = -1;
		public Vector3 Ankle;
		public Quaternion Rot = Quaternion.Identity;
		public Vector3 Pole = Vector3.Back;
		public bool Down = true;
	}

	readonly Foot[] _feet = [new(1), new(-1)];

	/** Where the stance wants a foot, in the body's frame, and its toe-out. */
	(Vector3 At, float Yaw) Want(float side)
	{
		var w = LX + 0.024f;
		var z = 0f;
		var yaw = side * 0.14f;
		if (_pose == Pose.Dazed) w += 0.05f;
		else if (_pose == Pose.Use && _scrub) { w += 0.07f; z = side * 0.07f; }
		var aim = Smooth(_aimW);
		w += 0.03f * aim;
		z += aim * (side > 0 ? 0.09f : -0.07f);
		return (new Vector3(side * w, AnkleY, z), yaw);
	}

	/** Both feet straight onto their places, no steps. */
	void Plant(Vector2 pos, float yaw)
	{
		foreach (var f in _feet)
		{
			var (w, wy) = Want(f.Side);
			f.At = pos + Turn(new Vector2(w.X, w.Z), yaw);
			f.Yaw = yaw + wy;
			f.Step = -1;
		}
	}

	/**
	 * The standing feet: each keeps its place on the floor until the body turns or moves off it, then
	 * steps back to where the stance wants it, one foot at a time, the weight shifting onto the other.
	 * While walking they follow the stride, so a stop leaves them where they were and a step tidies up.
	 */
	void Stand(float dt, Vector2 pos, float yaw, float wantYaw)
	{
		var walking = _walkW > 0.5f;
		for (var i = 0; i < 2; i++)
		{
			var f = _feet[i];
			if (walking)
			{
				var g = _gait[i];
				f.At = pos + Turn(new Vector2(g.Ankle.X, g.Ankle.Z), yaw);
				f.Yaw = yaw + g.Rot.GetEuler().Y;
				f.Step = -1;
				continue;
			}
			if (f.Step < 0) continue;
			f.Step += dt / StepTime;
			if (f.Step < 1) continue;
			f.Step = -1;
			f.At = f.To;
			f.Yaw = f.ToYaw;
			_lastStep = _t;
		}
		if (!walking && _feet[0].Step < 0 && _feet[1].Step < 0 && _t - _lastStep > 0.05f)
		{
			Foot? worst = null;
			var most = 0f;
			foreach (var f in _feet)
			{
				var (w, wy) = Want(f.Side);
				var to = pos + Turn(new Vector2(w.X, w.Z), wantYaw);
				var err = (f.At - to).Length() + 0.12f * MathF.Abs(Wrap(f.Yaw - wantYaw - wy));
				if (err <= most) continue;
				most = err;
				worst = f;
				f.To = to;
				f.ToYaw = wantYaw + wy;
			}
			if (worst != null && most > 0.09f)
			{
				worst.Step = 0;
				worst.From = worst.At;
				worst.FromYaw = worst.Yaw;
			}
		}
		var gw = Smooth(_walkW);
		for (var i = 0; i < 2; i++)
		{
			var f = _feet[i];
			Vector2 at;
			float fy, lift = 0, pitch = 0;
			if (f.Step >= 0)
			{
				var k = Smooth(f.Step);
				at = f.From.Lerp(f.To, k);
				fy = Mathf.LerpAngle(f.FromYaw, f.ToYaw, k);
				lift = 0.06f * MathF.Sin(MathF.PI * f.Step);
				pitch = -0.2f * MathF.Sin(MathF.PI * f.Step);
				// The weight goes onto the other foot while this one's up.
				_hip.X -= f.Side * 0.02f * MathF.Sin(MathF.PI * f.Step);
			}
			else
			{
				at = f.At;
				fy = f.Yaw;
			}
			var l = Turn(at - pos, -yaw);
			var ly = Wrap(fy - yaw);
			f.Ankle = new Vector3(l.X, AnkleY + lift, l.Y);
			f.Rot = Quaternion.FromEuler(new Vector3(-pitch, ly, 0));
			f.Pole = new Vector3(MathF.Sin(ly), 0, MathF.Cos(ly));
			f.Down = f.Step < 0;
			if (gw > 0)
			{
				var g = _gait[i];
				f.Ankle = f.Ankle.Lerp(g.Ankle, gw);
				f.Rot = f.Rot.Slerp(g.Rot, gw);
				f.Pole = f.Pole.Lerp(g.Pole, gw);
				f.Down = gw > 0.5f ? g.Down : f.Down;
			}
		}
	}

	/** The highest the hips can be with every foot that's down still on the floor (the bob comes from here). */
	float Reachable(Vector3 hips, Quaternion rot)
	{
		var y = hips.Y;
		var reach = _l1 + _l2 - 0.006f;
		for (var i = 0; i < 2; i++)
		{
			var f = _feet[i];
			if (!f.Down) continue;
			var o = rot * _b.Local((int)Legs[i].Thigh);
			var dx = f.Ankle.X - hips.X - o.X;
			var dz = f.Ankle.Z - hips.Z - o.Z;
			var up = reach * reach - dx * dx - dz * dz;
			if (up > 0) y = MathF.Min(y, f.Ankle.Y + MathF.Sqrt(up) - o.Y);
		}
		return MathF.Max(y, 0.72f);
	}

	/** Two-bone IK for a leg: hip to the ankle target, the knee toward the foot's way, the foot turned as it should be. */
	void LegIk(int i)
	{
		var (_, thigh, shin, foot) = Legs[i];
		var f = _feet[i];
		var hips = new Transform3D(new Basis(Rot[(int)Bone.Hips]), HipsPos);
		var inv = hips.AffineInverse();
		var t = inv * f.Ankle;
		var s = _b.Local((int)thigh);
		var d = t - s;
		var dist = Math.Clamp(d.Length(), MathF.Abs(_l1 - _l2) + 0.01f, _l1 + _l2 - 0.001f);
		var u = d.Normalized();
		var pole = inv.Basis * (f.Pole + new Vector3(0, 0.15f, 0));
		var v = pole - u * pole.Dot(u);
		if (v.LengthSquared() < 1e-6f) v = new Vector3(0, 0, 1) - u * u.Z;
		v = v.Normalized();
		var cosA = Math.Clamp((_l1 * _l1 + dist * dist - _l2 * _l2) / (2 * _l1 * dist), -1f, 1f);
		var sinA = MathF.Sqrt(1 - cosA * cosA);
		var knee = s + (u * cosA + v * sinA) * _l1;
		var ankle = s + u * dist;
		var q1 = Arc(_b.Local((int)shin).Normalized(), (knee - s).Normalized());
		var q2 = Arc(_b.Local((int)foot).Normalized(), q1.Inverse() * (ankle - knee).Normalized());
		Rot[(int)thigh] = q1;
		Rot[(int)shin] = q2;
		Rot[(int)foot] = (Rot[(int)Bone.Hips] * q1 * q2).Inverse() * f.Rot;
	}

	// ------------------------------------------------------------------ the walk and the run, above the legs

	void Walk(float speed, float turn)
	{
		var r = _runW;
		var amp = Math.Clamp(speed / 1.4f, 0.5f, 1.3f) * (_skirt ? 0.85f : 1f);
		var p = _phase * Mathf.Tau;
		// The weight goes over each foot in turn: the pelvis sways toward it and drops on the free side; running, it sinks into each stride.
		float sway = 0, press = 0;
		for (var i = 0; i < 2; i++)
		{
			if (!_gait[i].Down) continue;
			sway += (i == 0 ? 1 : -1) * _gait[i].Load;
			press = MathF.Max(press, _gait[i].Load);
		}
		_hip += new Vector3(0.024f * (1 - 0.7f * r) * sway, -0.01f - 0.035f * r - 0.045f * r * press, 0);
		var yaw = -(0.12f + 0.06f * r) * amp * MathF.Cos(p);
		Set(Bone.Hips, 0.03f + 0.06f * r, yaw, 0.045f * (1 - 0.5f * r) * sway);
		Set(Bone.Spine, 0.03f + 0.07f * r, -yaw * 0.6f, -0.03f * sway);
		Set(Bone.Chest, 0.02f + 0.05f * r - 0.012f * MathF.Cos(2 * p), -yaw * 0.9f, -0.015f * sway);
		// The head stays level and looks where it's going.
		var net = yaw * (1 - 0.6f - 0.9f);
		Set(Bone.Neck, -0.03f - 0.05f * r, -net * 0.4f);
		Set(Bone.Head, -0.03f - 0.07f * r + 0.015f * MathF.Cos(2 * p), -net * 0.6f + Math.Clamp(turn * 0.1f, -0.35f, 0.35f));
		// Arms swing against the legs; running, elbows bent square and the hands across a little.
		var arm = (0.34f + 0.22f * r) * amp;
		foreach (var (side, upper, fore) in Arms)
		{
			var a = side * arm * MathF.Cos(p);
			Set(upper, a + 0.08f * r, -side * 0.15f * r, side * (0.08f + 0.04f * r));
			Set(fore, -0.24f - 1.15f * r - 0.25f * MathF.Max(0, -a) * (1 - r), 0, 0);
		}
		if (_stance == Stance.Pockets && r < 0.5f) StanceArms(0.7f * (1 - 2 * r));
		// Lean into turns.
		Add(Bone.Hips, 0, 0, Math.Clamp(-turn * 0.03f * speed, -0.12f, 0.12f));
	}

	// ------------------------------------------------------------------ standing about

	void Idle(float dt)
	{
		var t = _t;
		var breathe = MathF.Sin(t * Mathf.Tau / (3.6f + _seed * 1.4f));
		// Weight on one leg, then the other, every several seconds: a soft contrapposto, the free knee bending.
		var period = 7f + _seed * 5f;
		var ws = MathF.Tanh(3f * MathF.Sin(t * Mathf.Tau / period + _seed * 9f));
		var roll = 0.04f * ws;
		_hip += new Vector3(0.024f * ws, -0.012f - 0.008f * MathF.Abs(ws) + 0.003f * breathe, 0);
		Set(Bone.Hips, 0, 0.05f * ws, roll);
		Set(Bone.Spine, -0.01f + 0.006f * breathe, -0.025f * ws, -roll * 0.75f);
		Set(Bone.Chest, -0.018f * breathe, -0.02f * ws, -roll * 0.4f);
		// Now and then, a glance: somewhere off to the side for a moment, then back.
		var slot = MathF.Floor(t / 2.7f + _seed * 5);
		var r = Hash(slot + _seed * 13);
		var target = r < 0.5f ? 0 : r < 0.68f ? -0.55f : r < 0.86f ? 0.5f : r < 0.93f ? -0.25f : 0.3f;
		_glance = Mathf.Lerp(_glance, target, 1 - MathF.Exp(-dt * 5f));
		Set(Bone.Neck, 0.02f, _glance * 0.4f);
		Set(Bone.Head, 0.04f + 0.012f * breathe, _glance * 0.6f, -0.04f * _glance + roll * 0.5f);
		// Arms: loose, shoulders rising with each breath, or held as the role holds them.
		foreach (var (side, upper, fore) in Arms)
		{
			Set(upper, -0.04f, 0, side * (0.11f + 0.015f * breathe));
			Set(fore, -0.2f, 0, -side * 0.04f);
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
			// Wiping a surface down: bent over, knees bent, one hand circling, the other braced.
			_hip += new Vector3(0, -0.07f, -0.05f);
			Set(Bone.Hips, 0.14f);
			Set(Bone.Spine, 0.2f);
			Set(Bone.Chest, 0.12f, 0.08f * MathF.Sin(t * 4.2f));
			Set(Bone.Head, 0.25f, -0.1f);
			var c = new Vector3(-0.1f + 0.09f * MathF.Cos(t * 4.2f), 0.86f + 0.035f * MathF.Sin(t * 4.2f), 0.5f);
			Reach(-1, c, 1, new Vector3(-1, -0.2f, -0.6f), wrist: new Vector3(-0.9f, 0, 0));
			Reach(1, new Vector3(0.2f, 0.86f, 0.36f), 1, new Vector3(1, -0.1f, -0.5f), wrist: new Vector3(-1.1f, 0, 0));
			return;
		}
		// At a desk or a console: leaning in, forearms forward, fingers busy.
		var nod = 0.03f * MathF.Sin(t * 0.7f + _seed * 4);
		_hip += new Vector3(0.01f * MathF.Sin(t * 0.4f + _seed * 2), -0.012f, -0.01f);
		Set(Bone.Hips, 0.04f);
		Set(Bone.Spine, 0.08f);
		Set(Bone.Chest, 0.05f, 0.04f * MathF.Sin(t * 0.33f + _seed));
		Set(Bone.Neck, 0.1f);
		Set(Bone.Head, 0.18f + nod, 0.12f * MathF.Sin(t * 0.21f + _seed * 3));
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
		// Reeling: knees soft, the body circling over the feet, the head lolling, a hand to the temple.
		var t = _t;
		var sx = MathF.Sin(t * 1.6f + _seed);
		var sz = MathF.Sin(t * 1.05f + 1 + _seed);
		_hip += new Vector3(0.05f * sx, -0.07f + 0.012f * MathF.Sin(t * 3.2f), 0.035f * sz);
		Set(Bone.Hips, 0.06f + 0.04f * sz, 0.05f * sx, 0.08f * sx);
		Set(Bone.Spine, 0.1f, 0, -0.06f * sx);
		Set(Bone.Chest, 0.08f, 0.06f * sz, 0.08f * MathF.Sin(t * 1.3f));
		Set(Bone.Neck, 0.08f);
		Set(Bone.Head, 0.28f + 0.08f * sz, -0.18f, 0.24f * MathF.Sin(t * 0.9f));
		Reach(-1, HeadPoint(new Vector3(-0.115f, 0.11f, 0.02f)), 1, new Vector3(-0.5f, -0.9f, 0.45f), wrist: new Vector3(-0.3f, 0, -0.5f));
		Set(Bone.ArmL, -0.15f + 0.1f * sz, 0, 0.36f + 0.14f * sx);
		Set(Bone.ForeL, -0.4f);
	}

	/**
	 * Down: the fall, then lying there on the back, head away from where they faced. The knees go and
	 * the arms fly up, the body tips back like a felled post (slow, then all at once) while the feet
	 * kick out, it lands with a small bounce, and the limbs settle where they fell.
	 */
	void Down(ref Vector3 rootPos, ref Quaternion rootRot)
	{
		var t = _downT;
		var p = Math.Clamp((t - 0.06f) / 0.42f, 0f, 1f);
		var th = MathF.PI / 2 * p * p;
		var bounce = t is > 0.48f and < 0.66f ? MathF.Sin((t - 0.48f) / 0.18f * MathF.PI) : 0;
		var rest = _coat ? 0.13f : 0.112f;
		rootRot = Quaternion.FromEuler(new Vector3(-th + 0.07f * bounce, 0, 0));
		rootPos = new Vector3(0, rest * p * p + 0.025f * bounce, 0.95f * MathF.Sin(th));
		var buckle = MathF.Sin(MathF.PI * Math.Clamp(t / 0.46f, 0f, 1f));
		var lie = Smooth(Math.Clamp((t - 0.32f) / 0.32f, 0f, 1f));
		var s = _seed > 0.5f ? 1f : -1f;
		void Lay(Bone b, Vector3 lying, Vector3 falling) => _e[(int)b] = lying * lie + falling * buckle;
		Lay(Bone.Hips, new(0, 0, 0.04f * s), new(-0.1f, 0, 0));
		Lay(Bone.Spine, new(-0.03f, 0, 0.05f * s), new(0.15f, 0, 0));
		Lay(Bone.Chest, new(-0.02f, 0.06f * s, 0.04f * s), new(0.12f, 0, 0));
		Lay(Bone.Neck, new(-0.15f, 0, 0), new(0.25f, 0, 0));
		Lay(Bone.Head, new(-0.05f, 0.85f * s, 0.15f * s), new(0.3f, 0, 0));
		Lay(Bone.ArmL, new(0.16f, 0, 0.95f), new(-1.5f, 0, 0.5f));
		Lay(Bone.ForeL, new(0, 0, 1.05f), new(-0.7f, 0, 0));
		Lay(Bone.HandL, new(0, 0, 0.3f), Vector3.Zero);
		Lay(Bone.ArmR, new(0.18f, 0, -0.42f), new(-1.25f, 0, -0.6f));
		Lay(Bone.ForeR, new(0, 0, -0.35f), new(-0.5f, 0, 0));
		Lay(Bone.ThighL, new(0.1f, 0.3f, 0.17f), new(-0.55f, 0, 0.05f));
		Lay(Bone.ShinL, new(0.08f, 0, 0), new(0.95f, 0, 0));
		Lay(Bone.FootL, new(0.5f, 0, 0.5f), new(-0.25f, 0, 0));
		Lay(Bone.ThighR, new(0.04f, -0.35f, -0.34f), new(-0.35f, 0, -0.05f));
		Lay(Bone.ShinR, new(0.05f, 0, 0.62f), new(0.65f, 0, 0));
		Lay(Bone.FootR, new(0.45f, 0, -0.55f), new(-0.2f, 0, 0));
	}

	// ------------------------------------------------------------------ acts, the gun, turning

	/** What goes on over the base pose: the head leading a turn, an act, the pistol held low or aimed. */
	void Layers(float lead)
	{
		var lk = Math.Clamp(lead, -1.3f, 1.3f);
		Add(Bone.Chest, 0, lk * 0.12f);
		Add(Bone.Neck, 0, lk * 0.2f);
		Add(Bone.Head, 0, lk * 0.3f);
		switch (_act)
		{
			case "punch":
				if (_actT > 0.3f) _act = "";
				else
				{
					Punch(_actT);
					return;
				}
				break;
			case "hit":
				if (_actT > 0.42f) _act = "";
				else Flinch(_actT);
				break;
			case "shoot":
				if (_actT > 0.3f) _act = "";
				break;
		}
		if (_aimW > 0) Aim();
		else if (Armed) Reach(-1, new Vector3(-0.15f, 0.97f, 0.17f), 1, new Vector3(-1, -0.2f, -0.8f), handRot: Quaternion.FromEuler(new Vector3(-0.75f, 0, 0)));
	}

	/** A shot's kick: up at once, gone in a tenth of a second. */
	static float Kick(float t) => Math.Min(1, t / 0.015f) * MathF.Exp(-MathF.Max(0, t - 0.015f) / 0.06f);

	/** The pistol up in both hands along the facing, the body squared behind it, the head down to the sights; a shot kicks it up. */
	void Aim()
	{
		var w = Smooth(_aimW);
		var kick = _act == "shoot" ? Kick(_actT) : 0;
		Add(Bone.Spine, 0.02f * w, -0.06f * w);
		Add(Bone.Chest, (0.03f - 0.12f * kick) * w, -0.08f * w);
		Add(Bone.Neck, 0, 0.06f * w);
		Add(Bone.Head, (0.08f - 0.08f * kick) * w, 0.08f * w);
		var grip = new Vector3(-0.05f, 1.37f + 0.05f * kick, 0.46f - 0.08f * kick);
		var gun = Quaternion.FromEuler(new Vector3(-MathF.PI / 2 - 0.55f * kick, 0, 0));
		Reach(-1, grip, w, new Vector3(-1, -0.5f, -0.4f), handRot: gun);
		Reach(1, grip + new Vector3(0.04f, -0.035f, -0.035f), w, new Vector3(1, -0.7f, -0.2f), handRot: gun);
	}

	/**
	 * A punch: a straight right, then a left hook, alternating. The guard comes up, the fist is out
	 * in a tenth of a second with the hips and shoulders turning into it and the weight going
	 * forward, holds a moment, and is back by 0.28.
	 */
	void Punch(float t)
	{
		var hook = _acts % 2 == 0;
		var side = hook ? 1f : -1f;
		var e = t < 0.04f ? 0 : t < 0.1f ? 1 - (1 - (t - 0.04f) / 0.06f) * (1 - (t - 0.04f) / 0.06f) : t < 0.15f ? 1 : 1 - Smooth(Math.Min(1, (t - 0.15f) / 0.13f));
		var up = Smooth(Math.Min(1, t / 0.05f)) * (1 - Smooth(Math.Clamp((t - 0.2f) / 0.1f, 0f, 1f)));
		var wind = t < 0.05f ? MathF.Sin(t / 0.05f * MathF.PI) : 0;
		var twist = -side * (hook ? 0.55f : 0.38f) * e + side * 0.12f * wind;
		Add(Bone.Hips, 0, twist * 0.3f);
		Add(Bone.Spine, 0.04f * e, twist * 0.3f);
		Add(Bone.Chest, 0.05f * e, twist * 0.5f);
		Add(Bone.Head, 0.04f * e, -twist * 0.9f);
		_hip += new Vector3(0, -0.025f * up, 0.05f * e);
		var guard = new Vector3(side * 0.1f, 1.3f, 0.2f);
		var strike = hook ? new Vector3(-0.02f, 1.42f, 0.44f) : new Vector3(-0.05f, 1.42f, 0.6f);
		Vector3 fist;
		if (hook)
		{
			// The hook swings round from out at the side.
			var wide = new Vector3(0.36f, 1.42f, 0.3f);
			fist = guard.Lerp(wide, e).Lerp(wide.Lerp(strike, e), e);
		}
		else fist = guard.Lerp(strike, e) - new Vector3(0, 0, 0.05f * wind);
		var knuckles = Quaternion.FromEuler(new Vector3(-MathF.PI / 2, 0, side * 0.6f));
		// The hook's elbow comes up level with the shoulder, out to the side; the jab's stays down.
		Reach(side, fist, up, hook ? new Vector3(1, 0.05f, -0.25f) : new Vector3(side, -0.5f, -0.4f), handRot: knuckles);
		Reach(-side, new Vector3(-side * 0.09f, 1.33f, 0.22f), up * 0.9f, new Vector3(-side, -0.6f, -0.3f), handRot: knuckles);
	}

	/** A flinch: snapped back and twisted, hands up to cover, then recovering over a third of a second. */
	void Flinch(float t)
	{
		var e = t < 0.04f ? Smooth(t / 0.04f) : MathF.Exp(-(t - 0.04f) / 0.1f);
		var s = _acts % 2 == 0 ? 1f : -1f;
		Add(Bone.Hips, -0.03f * e, 0.05f * s * e);
		Add(Bone.Spine, -0.07f * e, 0.08f * s * e);
		Add(Bone.Chest, -0.11f * e, 0.12f * s * e, 0.06f * s * e);
		Add(Bone.Neck, -0.06f * e);
		Add(Bone.Head, -0.18f * e, -0.1f * s * e, 0.16f * s * e);
		_hip += new Vector3(0.02f * s * e, -0.04f * e, -0.06f * e);
		foreach (var (side, _, _) in Arms)
			Reach(side, new Vector3(side * 0.13f, 1.45f, 0.17f), e * 0.85f, new Vector3(side, -0.8f, -0.2f));
	}

	// ------------------------------------------------------------------ arms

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
	 * blended in by `w` over whatever the arm was doing. The hand bends by `wrist`, or is turned to
	 * `handRot` in model space (a gun along the facing, a fist).
	 */
	void Reach(float side, Vector3 target, float w, Vector3 pole, Vector3 wrist = default, Quaternion? handRot = null)
	{
		if (w <= 0) return;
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
		if (handRot is { } h)
		{
			var local = (chest.Basis.GetRotationQuaternion() * q1 * q2).Inverse() * h;
			_ik[(int)hand] = (_ik[(int)hand] ?? Quaternion.FromEuler(_e[(int)hand])).Slerp(local, w);
		}
		else _e[(int)hand] = _e[(int)hand].Lerp(wrist, w);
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
		if (pose == Pose.Down)
		{
			Set(Bone.CoatFL, 0.25f, 0, 0.32f);
			Set(Bone.CoatFR, 0.25f, 0, -0.22f);
			Set(Bone.CoatBL, 0.1f, 0, 0.12f);
			Set(Bone.CoatBR, 0.1f, 0, -0.12f);
			return;
		}
		// The legs as they were last frame: fronts follow the thighs forward and trail behind; backs are kicked by the thighs going back.
		var thL = Rot[(int)Bone.ThighL].GetEuler().X;
		var thR = Rot[(int)Bone.ThighR].GetEuler().X;
		var flare = drag * 0.03f + MathF.Abs(_coatX) * 0.15f;
		var bob = 0.04f * MathF.Sin(_phase * Mathf.Tau * 2 + 0.8f) * Math.Min(1, drag);
		Set(Bone.CoatFL, Math.Min(thL, 0) * 0.3f + _coatX * 0.4f + bob, -0.18f * Math.Min(1, drag), flare + 0.03f + _coatZ);
		Set(Bone.CoatFR, Math.Min(thR, 0) * 0.3f + _coatX * 0.4f + bob, 0.18f * Math.Min(1, drag), -flare - 0.03f + _coatZ);
		Set(Bone.CoatBL, Math.Max(thL, 0) * 0.3f + _coatX * 0.8f + bob, 0, flare * 0.5f + 0.02f + _coatZ);
		Set(Bone.CoatBR, Math.Max(thR, 0) * 0.3f + _coatX * 0.8f + bob, 0, -flare * 0.5f - 0.02f + _coatZ);
	}
}
