using System;
using Godot;

namespace Ghostline.Look.People;

/** The bones of a person. The four coat bones swing a long coat's tails (and skirts' hems don't need them). */
public enum Bone
{
	Root, Hips, Spine, Chest, Neck, Head,
	ArmL, ForeL, HandL, ArmR, ForeR, HandR,
	ThighL, ShinL, FootL, ThighR, ShinR, FootR,
	CoatFL, CoatFR, CoatBL, CoatBR,
}

/**
 * Proportions for one person, at rest: feet at the origin, facing +Z, arms down, the person's left
 * at +X. A stylised 1.8 m figure: the head about a sixth of the height (Person3D draws it a size up),
 * hands and feet a touch large, shoulders wider than the waist, so the shape reads at seventy pixels.
 */
public sealed class Body
{
	public const int Bones = 22;

	public static readonly int[] Parent =
	[
		-1, (int)Bone.Root, (int)Bone.Hips, (int)Bone.Spine, (int)Bone.Chest, (int)Bone.Neck,
		(int)Bone.Chest, (int)Bone.ArmL, (int)Bone.ForeL, (int)Bone.Chest, (int)Bone.ArmR, (int)Bone.ForeR,
		(int)Bone.Hips, (int)Bone.ThighL, (int)Bone.ShinL, (int)Bone.Hips, (int)Bone.ThighR, (int)Bone.ShinR,
		(int)Bone.Hips, (int)Bone.Hips, (int)Bone.Hips, (int)Bone.Hips,
	];

	/** Joint positions in model space at rest. */
	public readonly Vector3[] Joint = new Vector3[Bones];

	/** Half-widths of the torso's rings: shoulders, chest, waist, hips; and how stout the limbs are. */
	public readonly float Sh, Ch, Wa, Hi, Limb, Belly;
	public readonly bool Soft;

	public Body(int build, bool soft)
	{
		Soft = soft;
		var w = build switch { 0 => 0.93f, 2 => 1.1f, _ => 1f };
		Sh = (soft ? 0.19f : 0.212f) * w;
		Ch = (soft ? 0.146f : 0.158f) * w;
		Wa = (soft ? 0.112f : 0.126f) * (build == 2 ? 1.18f : w);
		Hi = (soft ? 0.158f : 0.148f) * w;
		Belly = build == 2 ? 0.02f : 0f;
		Limb = build switch { 0 => 0.92f, 2 => 1.12f, _ => 1f };

		// The arms hang just clear of the chest, so a sleeve reads apart from the body it's dyed like.
		var ax = Sh - 0.012f;
		var lx = 0.088f * (0.5f + 0.5f * w);
		Set(Bone.Root, 0, 0, 0);
		Set(Bone.Hips, 0, 0.95f, 0);
		Set(Bone.Spine, 0, 1.08f, 0);
		Set(Bone.Chest, 0, 1.24f, 0);
		Set(Bone.Neck, 0, 1.455f, -0.012f);
		Set(Bone.Head, 0, 1.535f, -0.005f);
		foreach (var (s, arm, fore, hand) in new[] { (1f, Bone.ArmL, Bone.ForeL, Bone.HandL), (-1f, Bone.ArmR, Bone.ForeR, Bone.HandR) })
		{
			Set(arm, s * ax, 1.405f, -0.012f);
			Set(fore, s * (ax + 0.014f), 1.125f, -0.018f);
			Set(hand, s * (ax + 0.022f), 0.88f, -0.004f);
		}
		foreach (var (s, thigh, shin, foot) in new[] { (1f, Bone.ThighL, Bone.ShinL, Bone.FootL), (-1f, Bone.ThighR, Bone.ShinR, Bone.FootR) })
		{
			Set(thigh, s * lx, 0.93f, 0);
			Set(shin, s * (lx + 0.004f), 0.5f, 0.006f);
			Set(foot, s * (lx + 0.006f), 0.088f, -0.012f);
		}
		Set(Bone.CoatFL, 0.08f, 1.0f, 0.06f);
		Set(Bone.CoatFR, -0.08f, 1.0f, 0.06f);
		Set(Bone.CoatBL, 0.08f, 1.0f, -0.06f);
		Set(Bone.CoatBR, -0.08f, 1.0f, -0.06f);
	}

	void Set(Bone b, float x, float y, float z) => Joint[(int)b] = new Vector3(x, y, z);

	public Vector3 J(Bone b) => Joint[(int)b];

	/** A bone's offset from its parent at rest. */
	public Vector3 Local(int b) => Parent[b] < 0 ? Joint[b] : Joint[b] - Joint[Parent[b]];

	/** Build the skeleton for these proportions. */
	public Skeleton3D Skeleton()
	{
		var sk = new Skeleton3D();
		for (var b = 0; b < Bones; b++)
		{
			sk.AddBone(((Bone)b).ToString());
			if (Parent[b] >= 0) sk.SetBoneParent(b, Parent[b]);
			sk.SetBoneRest(b, new Transform3D(Basis.Identity, Local(b)));
		}
		sk.ResetBonePoses();
		return sk;
	}

	// ------------------------------------------------------------------ binders: which bones a point follows

	public static Bind Rigid(Bone b) => Bind.Rigid((int)b);

	static Bind Blend(Bone a, Bone b, float t) => new((int)a, (int)b, Math.Clamp(t, 0f, 1f));

	/** The trunk: hips below the belt, the spine through the waist, the chest above. */
	public static Bind Trunk(Vector3 p)
	{
		var y = p.Y;
		if (y >= 1.22f) return Rigid(Bone.Chest);
		if (y >= 1.12f) return Blend(Bone.Spine, Bone.Chest, (y - 1.12f) / 0.1f);
		if (y >= 1.03f) return Rigid(Bone.Spine);
		if (y >= 0.96f) return Blend(Bone.Hips, Bone.Spine, (y - 0.96f) / 0.07f);
		return Rigid(Bone.Hips);
	}

	/** A leg on one side, bending at the hip and the knee. */
	public static Func<Vector3, Bind> Leg(float side) => p =>
	{
		var (thigh, shin) = side > 0 ? (Bone.ThighL, Bone.ShinL) : (Bone.ThighR, Bone.ShinR);
		var y = p.Y;
		if (y >= 0.98f) return Rigid(Bone.Hips);
		if (y >= 0.88f) return Blend(Bone.Hips, thigh, (0.98f - y) / 0.1f);
		if (y >= 0.535f) return Rigid(thigh);
		if (y >= 0.465f) return Blend(thigh, shin, (0.535f - y) / 0.07f);
		return Rigid(shin);
	};

	/** An arm on one side, bending at the shoulder and the elbow (hands are rigid on their own). */
	public static Func<Vector3, Bind> Arm(float side) => p =>
	{
		var (arm, fore) = side > 0 ? (Bone.ArmL, Bone.ForeL) : (Bone.ArmR, Bone.ForeR);
		var y = p.Y;
		if (y >= 1.165f) return Rigid(arm);
		if (y >= 1.085f) return Blend(arm, fore, (1.165f - y) / 0.08f);
		return Rigid(fore);
	};

	/** A skirt or apron: the hem follows the thigh on its side, more the lower it hangs. */
	public static Func<Vector3, Bind> Skirt(float hem, float follow = 0.8f) => p =>
	{
		var thigh = p.X >= 0 ? Bone.ThighL : Bone.ThighR;
		var t = Math.Clamp((0.96f - p.Y) / (0.96f - hem), 0f, 1f);
		var side = Math.Clamp(MathF.Abs(p.X) / 0.07f, 0.35f, 1f);
		return Blend(Bone.Hips, thigh, t * t * follow * side + t * (1 - t) * 0.25f * side);
	};

	/** A long coat's tails: each quarter on its own bone, more the lower it hangs. */
	public static Func<Vector3, Bind> Coat(float hem) => p =>
	{
		var bone = p.Z >= -0.01f ? (p.X >= 0 ? Bone.CoatFL : Bone.CoatFR) : (p.X >= 0 ? Bone.CoatBL : Bone.CoatBR);
		var t = Math.Clamp((1.02f - p.Y) / (1.02f - hem), 0f, 1f);
		return Blend(Bone.Hips, bone, MathF.Sqrt(t));
	};
}
