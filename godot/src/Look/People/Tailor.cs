using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Look.People;

/**
 * Dresses a body: the figure (trunk, limbs, a face that reads in a handful of pixels), the hair,
 * and each role's clothes. Shape language first: who someone is should read from the silhouette
 * (the guard's peaked cap and duty belt, the janitor's cap and bib, the caterer's long apron, the
 * headset, the trench coat, the bird mask), then the colour masses (a light top over dark legs),
 * then the details (collars, cuffs, belts, pockets, badges, a face).
 *
 * Clothes ("cloth") are authored as grey values and dyed in the role's colour by the person shader:
 * Deep is the role's darkest shade, Mid the colour itself, Light and Pale tints of it. Whatever keeps
 * its own colour (shoes, belts, badges, ties, gloves, the mask) is painted on "trim". Every part is
 * one flat colour: the shader's three tones do the shading.
 */
public sealed class Tailor
{
	public static readonly Color[] Skins = [new(0.96f, 0.8f, 0.68f), new(0.86f, 0.66f, 0.5f), new(0.7f, 0.5f, 0.36f), new(0.55f, 0.38f, 0.26f), new(0.4f, 0.27f, 0.18f), new(0.28f, 0.19f, 0.13f)];
	public static readonly Color[] Hairs = [new(0.07f, 0.06f, 0.065f), new(0.3f, 0.18f, 0.1f), new(0.72f, 0.56f, 0.32f), new(0.72f, 0.72f, 0.72f), new(0.58f, 0.17f, 0.09f), new(0.22f, 0.32f, 0.62f)];
	public static readonly Color[] Accents = [new(0.72f, 0.12f, 0.14f), new(0.16f, 0.4f, 0.78f), new(0.86f, 0.64f, 0.16f), new(0.2f, 0.56f, 0.36f), new(0.56f, 0.26f, 0.62f), new(0.9f, 0.9f, 0.9f)];

	const float Eighth = MathF.PI / 8;
	const float Sixth = MathF.PI / 6;
	static readonly Color Ink = new(0.05f, 0.04f, 0.06f);

	static Color G(float v) => new(v, v, v);
	/** Values for the dye. */
	static readonly Color Deep = G(0.1f), Dark = G(0.3f), Mid = G(0.5f), Light = G(0.72f), Pale = G(0.9f);
	/** Trim, in its own colours. */
	static readonly Color Black = new(0.14f, 0.13f, 0.15f), Leather = new(0.36f, 0.22f, 0.12f), Gold = new(0.97f, 0.77f, 0.3f),
		White = new(0.95f, 0.94f, 0.91f), Steel = new(0.66f, 0.68f, 0.72f), Shirt = new(0.17f, 0.16f, 0.2f);

	readonly BodyMesh _m = new();
	readonly Body _b;
	readonly PersonLook _l;
	readonly Color _skin, _hair, _accent;
	Ring[] _trunk = [];
	/** The lofts of the trunk and the hips, for laying details flush on the front. */
	readonly List<(Ring[] Rings, int Seg, float Phase)> _front = [];

	/** Where the back of the head ends at the nape, for the implant to sit proud of the hair. */
	public float NapeZ { get; private set; } = -0.075f;
	public float NapeY { get; private set; } = 1.555f;

	Tailor(PersonLook look, Body body)
	{
		_l = look;
		_b = body;
		_skin = Skins[Math.Clamp(look.Skin, 0, 5)];
		_hair = Hairs[Math.Clamp(look.HairColor, 0, 5)];
		_accent = Accents[Math.Clamp(look.Accent, 0, 5)];
	}

	/** What the animation needs to know about the clothes: where the implant sits, how they stand. */
	public readonly record struct Fit(Vector3 Nape, Stance Stance, bool Coat, bool Skirt);

	Stance _stance = Stance.Loose;
	bool _coat, _skirt;

	/** Build the whole person into a skinned mesh builder. */
	public static BodyMesh Dress(PersonLook look, Body body, out Fit fit)
	{
		var t = new Tailor(look, body);
		switch (look.Role)
		{
			case "agent": t.Agent(); break;
			case "shooter": t.Shooter(); break;
			case "exec": t.Exec(); break;
			case "security": t.Security(); break;
			case "janitor": t.Janitor(); break;
			case "netops": t.Netops(); break;
			case "caterer": t.Caterer(); break;
			default: t.Staff(); break;
		}
		fit = new Fit(new Vector3(0, t.NapeY, t.NapeZ), t._stance, t._coat, t._skirt);
		return t._m;
	}

	int V => Math.Clamp(_l.Outfit, 0, 5);
	float LX => MathF.Abs(_b.J(Bone.ThighL).X);
	float AX => MathF.Abs(_b.J(Bone.ArmL).X);

	// ================================================================== roles

	void Staff()
	{
		// Office wear in the staff's blue, varied by outfit, hair and accent so the open office isn't a
		// uniform: always a lighter top over dark legs.
		var v = (_l.Outfit + _l.Hair * 2 + _l.Accent) % 6;
		var skirt = _b.Soft && v is 0 or 2 or 3;
		_skirt = skirt;
		_stance = new[] { Stance.Clasped, Stance.Loose, Stance.HipHand, Stance.Crossed, Stance.Loose, Stance.Loose }[v];
		var (top, sleeve, inner) = v switch
		{
			0 => (Mid, Mid, Pale),      // a cardigan over a pale blouse
			1 => (Mid, Light, Pale),    // a sweater vest over a shirt
			2 => (Light, Light, Pale),  // a blouse, tucked in
			3 => (Mid, Mid, Mid),       // a roll neck
			4 => (Mid, Mid, Pale),      // a blazer over a tee
			_ => (Pale, Pale, Pale),    // the intern: a white shirt, sleeves rolled, a thin tie
		};
		var tucked = v is 2 or 5;
		Figure(top, sleeve, v == 5 ? Dark : Deep, rolled: v == 5, tucked: tucked, skirtHem: skirt ? 0.5f : 0, jacket: v == 4);
		Shoes(v is 1 or 5 ? Leather : Black, heel: skirt);
		Hands(_skin);
		switch (v)
		{
			case 0:
				Strip("cloth", inner, [(1.1f, -0.026f, 0.026f), (1.3f, -0.03f, 0.03f), (1.44f, -0.05f, 0.05f)], 0.004f);
				Buttons("trim", Gold, 1.12f, 1.34f, 3, 0, 0.034f);
				CollarPoints(inner);
				Cuffs(inner);
				break;
			case 1:
				Strip("cloth", inner, [(1.26f, -0.008f, 0.008f), (1.44f, -0.052f, 0.052f)], 0.004f);
				CollarPoints(inner);
				break;
			case 2:
				CollarPoints(Pale);
				Buttons("cloth", Mid, 1.08f, 1.36f, 4, 0);
				break;
			case 3:
				Collar(top, 0.06f, 1.535f); // the roll neck
				break;
			case 4:
				Strip("cloth", inner, [(1.12f, -0.03f, 0.03f), (1.3f, -0.036f, 0.036f), (1.44f, -0.05f, 0.05f)], 0.004f);
				Lapels(G(0.6f), 1.16f);
				Pocket(0.085f, 1.29f, Dark);
				break;
			case 5:
				CollarPoints(Pale);
				Strip("trim", _accent, [(1.12f, -0.006f, 0.006f), (1.38f, -0.01f, 0.01f), (1.43f, -0.014f, 0.014f)], 0.007f); // a thin tie
				break;
		}
		if (tucked) Belt(v == 5 ? Leather : Black, 0.995f, 1.03f, Steel);
		Lanyard();
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Exec()
	{
		// The white suit: a dark shirt in the V, a tie in the accent (or a mandarin collar when the
		// accent is white), charcoal trousers, glossy black shoes.
		var skirt = _b.Soft;
		_skirt = skirt;
		_stance = _b.Soft ? Stance.Crossed : Stance.Pockets;
		Figure(Mid, Mid, Deep, rolled: false, tucked: false, skirtHem: skirt ? 0.5f : 0, jacket: true);
		Shoes(Black, heel: skirt);
		Hands(_skin);
		Strip("trim", Shirt, [(1.17f, -0.004f, 0.004f), (1.3f, -0.042f, 0.042f), (1.42f, -0.056f, 0.056f), (1.45f, -0.058f, 0.058f)], 0.004f);
		if (_l.Accent == 5) Collar(Pale, 0.054f, 1.5f, "cloth");
		else
		{
			Strip("trim", _accent, [(1.19f, -0.001f, 0.001f), (1.22f, -0.018f, 0.018f), (1.4f, -0.014f, 0.014f), (1.44f, -0.018f, 0.018f)], 0.008f);
			Strip("trim", _accent, [(1.43f, -0.024f, 0.024f), (1.455f, -0.026f, 0.026f)], 0.01f); // the knot
		}
		Lapels(G(0.62f), 1.17f);
		Strip("trim", _accent, [(1.31f, 0.088f, 0.122f), (1.335f, 0.088f, 0.122f)], 0.008f); // pocket square
		Buttons("trim", Shirt, 1.08f, 1.14f, 2, 0f);
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Security()
	{
		// LSS: a red tunic over dark trousers, the duty belt and holster, a radio and a gold badge on
		// the chest, amber-lit epaulettes, boots, and the black peaked cap.
		_stance = Stance.Belt;
		Figure(Mid, Mid, Deep, rolled: false, tucked: true, skirtHem: 0, grow: 0.006f);
		Shoes(Black, boots: true);
		Hands(_skin);
		Cuffs(Dark, grow: 0.008f);
		Strip("cloth", Dark, [(1.04f, -0.006f, 0.006f), (1.44f, -0.006f, 0.006f)], 0.005f); // the zip
		Pocket(0.075f, 1.3f, Dark);
		Pocket(-0.075f, 1.3f, Dark);
		Strip("trim", Gold, [(1.27f, 0.058f, 0.092f), (1.32f, 0.06f, 0.09f)], 0.01f); // badge
		Belt(Black, 0.95f, 1.035f, Steel, grow: 0.022f);
		_m.Binder = _ => Body.Rigid(Bone.Hips);
		var hx = -(_b.Wa + 0.05f);
		_m.Box("trim", new Vector3(hx - 0.026f, 0.82f, -0.03f), new Vector3(hx + 0.022f, 1.0f, 0.05f), Black); // holster
		_m.Box("trim", new Vector3(_b.Wa + 0.022f, 0.9f, -0.05f), new Vector3(_b.Wa + 0.058f, 0.99f, 0.0f), Black); // cuff case
		_m.Binder = _ => Body.Rigid(Bone.Chest);
		_m.BoxC("trim", new Vector3(-0.085f, 1.345f, 0.118f), new Vector3(0.042f, 0.06f, 0.03f), Black); // radio
		_m.BoxC("trim", new Vector3(-0.098f, 1.4f, 0.118f), new Vector3(0.01f, 0.05f, 0.01f), Black);   // its aerial
		_m.Poly("emit", new Color(0.3f, 1f, 0.4f), Vector3.Back, new(-0.08f, 1.36f, 0.134f), new(-0.068f, 1.36f, 0.134f), new(-0.068f, 1.372f, 0.134f), new(-0.08f, 1.372f, 0.134f));
		Collar(Mid, 0.062f, 1.51f);
		// Epaulettes with the LSS amber light strip: "we're the light that's watching".
		foreach (var s in new[] { 1f, -1f })
		{
			var xi = s * 0.11f;
			var xo = s * (AX + 0.02f);
			_m.Poly("emit", new Color(1f, 0.58f, 0.14f), Vector3.Up, new(xi, 1.452f, -0.016f), new(xo, 1.474f, -0.02f), new(xo, 1.474f, 0.008f), new(xi, 1.452f, 0.01f));
		}
		Head();
		Hair(_l.Hair, under: true);
		Cap();
	}

	void Janitor()
	{
		// Work shirt and trousers under a dark bib apron, a cap with a bill, yellow rubber gloves, a
		// spray bottle and a rag on the belt.
		_stance = Stance.HipHand;
		Figure(Mid, Mid, Deep, rolled: true, tucked: false, skirtHem: 0, grow: 0.006f);
		Shoes(Leather, boots: true);
		var glove = new Color(0.95f, 0.78f, 0.2f);
		Hands(glove, glove: true);
		// The bib, its straps, and the apron hanging to the knee.
		Strip("cloth", Dark, [(1.0f, -0.1f, 0.1f), (1.2f, -0.092f, 0.092f), (1.37f, -0.08f, 0.08f)], 0.007f);
		Strip("cloth", Dark, [(1.37f, 0.056f, 0.08f), (1.45f, 0.07f, 0.094f)], 0.007f);
		Strip("cloth", Dark, [(1.37f, -0.08f, -0.056f), (1.45f, -0.094f, -0.07f)], 0.007f);
		Strip("cloth", Deep, [(1.2f, -0.05f, 0.05f), (1.27f, -0.05f, 0.05f)], 0.01f); // the bib pocket
		_m.Binder = Body.Skirt(0.5f, 0.75f);
		_m.Loft("cloth",
		[
			new(new(0, 0.5f, 0.02f), _b.Hi + 0.03f, 0.14f, Dark),
			new(new(0, 0.8f, 0.012f), _b.Hi + 0.02f, 0.125f, Dark),
			new(new(0, 1.01f, 0.006f), _b.Wa + 0.026f, 0.112f, Dark),
		], 6, arc0: -1.05f, arc1: 1.05f, lining: Deep);
		Belt(Leather, 0.965f, 1.01f, Steel, grow: 0.024f);
		_m.Binder = _ => Body.Rigid(Bone.Hips);
		var bx = -(_b.Wa + 0.056f);
		_m.Box("trim", new Vector3(bx - 0.026f, 0.9f, 0.0f), new Vector3(bx + 0.026f, 1.05f, 0.05f), _accent); // spray bottle
		_m.Box("trim", new Vector3(bx - 0.012f, 1.05f, 0.014f), new Vector3(bx + 0.012f, 1.09f, 0.04f), White);
		_m.Box("trim", new Vector3(_b.Wa + 0.01f, 0.86f, -0.07f), new Vector3(_b.Wa + 0.04f, 1.0f, -0.01f), new Color(0.8f, 0.22f, 0.2f)); // a rag
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair, under: true);
		BallCap(Dark);
	}

	void Netops()
	{
		// The hoodie (hood up on some), its pouch and drawstrings, cargo trousers with side pockets,
		// white sneakers, and the headset with its live green light.
		_stance = Stance.Pouch;
		Figure(Mid, Mid, Deep, rolled: false, tucked: false, skirtHem: 0, grow: 0.012f, hoodie: true);
		Shoes(White);
		Hands(_skin);
		Cuffs(Dark, grow: 0.012f);
		Strip("cloth", Dark, [(1.0f, -0.086f, 0.086f), (1.13f, -0.072f, 0.072f)], 0.008f); // the pouch
		Strip("trim", White, [(1.3f, 0.026f, 0.036f), (1.42f, 0.03f, 0.04f)], 0.008f);     // drawstrings
		Strip("trim", White, [(1.3f, -0.036f, -0.026f), (1.42f, -0.04f, -0.03f)], 0.008f);
		foreach (var s in new[] { 1f, -1f })
		{
			// Cargo pockets on the outside of each thigh.
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.ThighL : Bone.ThighR);
			var x = s * (LX + 0.003f + 0.074f * _b.Limb + 0.004f);
			_m.Poly("cloth", Dark, new Vector3(s, 0, 0), new(x, 0.6f, -0.035f), new(x, 0.6f, 0.035f), new(x, 0.72f, 0.035f), new(x, 0.72f, -0.035f));
		}
		Lanyard();
		var up = _l.Outfit % 2 == 1;
		Head(bare: !up && _l.Hair == 3, ears: !up);
		if (!up) Hair(_l.Hair);
		if (up) Hood(Mid, Deep, deep: false);
		else HoodDown(Mid);
		Headset(up);
	}

	void Caterer()
	{
		// A gold waiter's jacket, double-breasted, a white collar and a black bow tie, the long black
		// bistro apron.
		_stance = Stance.Clasped;
		_skirt = true;
		Figure(Mid, Mid, Deep, rolled: false, tucked: false, skirtHem: 0);
		Shoes(Black);
		Hands(_skin);
		Cuffs(White, "trim");
		Collar(White, 0.056f, 1.5f, "trim");
		Buttons("trim", Black, 1.1f, 1.36f, 3, 0.05f);
		// The bow tie: two wings and a knot.
		_m.Binder = _ => Body.Rigid(Bone.Chest);
		var z = FrontZ(0, 1.44f) + 0.008f;
		_m.Hexa("trim", Black,
		[
			new(-0.046f, 1.425f, z - 0.012f), new(0.046f, 1.425f, z - 0.012f), new(0.046f, 1.425f, z + 0.008f), new(-0.046f, 1.425f, z + 0.008f),
			new(-0.046f, 1.462f, z - 0.012f), new(0.046f, 1.462f, z - 0.012f), new(0.046f, 1.462f, z + 0.008f), new(-0.046f, 1.462f, z + 0.008f),
		]);
		_m.Binder = Body.Skirt(0.36f, 0.7f);
		_m.Loft("trim",
		[
			new(new(0, 0.36f, 0.006f), _b.Hi + 0.05f, 0.155f, Black),
			new(new(0, 0.75f, 0.0f), _b.Hi + 0.03f, 0.13f, Black),
			new(new(0, 1.03f, 0.004f), _b.Wa + 0.026f, 0.112f, Black),
		], 7, arc0: -1.3f, arc1: 1.3f, lining: Black);
		Belt(Black, 1.0f, 1.045f, Black, grow: 0.024f);
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Agent()
	{
		// Ellis Harrow: the long trench coat, collar up, belted and buttoned, over a black shirt;
		// gloves, shades, hair slicked back.
		_stance = Stance.Pockets;
		_coat = true;
		Figure(Mid, Mid, Deep, rolled: false, tucked: false, skirtHem: 0, grow: 0.014f, coatHem: 0.3f);
		Shoes(Black);
		Hands(Black, glove: true);
		Cuffs(Dark, grow: 0.016f);
		Strip("trim", Shirt, [(1.22f, -0.003f, 0.003f), (1.36f, -0.05f, 0.05f), (1.45f, -0.06f, 0.06f)], 0.004f);
		Lapels(G(0.64f), 1.2f, wide: true);
		PoppedCollar(Mid);
		Buttons("trim", Black, 1.12f, 1.2f, 2, 0.09f);
		Belt(Deep, 1.02f, 1.07f, Steel, key: "cloth", grow: 0.03f);
		// Epaulettes, buttoned down.
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(Bone.Chest);
			_m.Poly("cloth", Dark, Vector3.Up, new(s * 0.1f, 1.462f, -0.03f), new(s * (AX + 0.02f), 1.482f, -0.03f), new(s * (AX + 0.02f), 1.482f, 0.01f), new(s * 0.1f, 1.462f, 0.01f));
		}
		Head(eyes: false);
		Hair(-1);
		Shades();
	}

	void Shooter()
	{
		// The Nightjar: a gala guest in a black overcoat, hood up, gloved, behind a white bird mask
		// with a gold brow and a beak.
		_stance = Stance.Clasped;
		_coat = true;
		Figure(Mid, Mid, Deep, rolled: false, tucked: false, skirtHem: 0, grow: 0.012f, coatHem: 0.46f);
		Shoes(Black);
		Hands(Black, glove: true);
		Strip("trim", White, [(1.3f, -0.004f, 0.004f), (1.42f, -0.042f, 0.042f), (1.45f, -0.046f, 0.046f)], 0.004f);
		Lapels(G(0.7f), 1.28f);
		Head(face: false, ears: false, skin: Black); // a balaclava under the hood
		Hood(Mid, Deep, deep: true);
		Mask();
	}

	// ================================================================== the figure

	Color Tights() => _skin.Lerp(new Color(0.1f, 0.09f, 0.11f), 0.6f);

	/**
	 * The trunk, legs and arms, in grey values for the dye. `skirtHem` > 0 dresses the hips in a skirt
	 * to that height (tights below); `coatHem` > 0 hangs coat tails to that height; `jacket` drops the
	 * top's hem over the hips, `tucked` tucks it in at the waist.
	 */
	void Figure(Color top, Color sleeve, Color bottom, bool rolled, bool tucked, float skirtHem, float grow = 0,
		bool jacket = false, bool hoodie = false, float coatHem = 0)
	{
		var L = _b.Limb;
		var lx = LX;
		var bare = skirtHem > 0;
		// Legs: trousers, or tights under a skirt.
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = Body.Leg(s);
			var (key, c) = bare ? ("trim", Tights()) : ("cloth", bottom);
			_m.Loft(key,
			[
				new(new(s * (lx + 0.006f), 0.1f, -0.004f), (bare ? 0.044f : 0.052f) * L, (bare ? 0.047f : 0.055f) * L, c),
				new(new(s * (lx + 0.004f), 0.5f, 0.008f), (bare ? 0.05f : 0.058f) * L, (bare ? 0.055f : 0.062f) * L, c),
				new(new(s * (lx + 0.002f), 0.78f, 0.0f), 0.078f * L, 0.085f * L, c),
				new(new(s * lx, 0.97f, 0.0f), 0.084f * L, 0.094f * L, c),
			], 6, phase: Sixth);
		}
		// Pelvis, in the bottom garment (a long coat hides it).
		_m.Binder = Body.Trunk;
		if (coatHem <= 0)
		{
			Ring[] pelvis =
			[
				new(new(0, 0.835f, 0.0f), 0.115f, 0.08f, bottom),
				new(new(0, 0.93f, 0.0f), _b.Hi * 1.04f, 0.106f, bottom),
				new(new(0, 1.03f, 0.003f + _b.Belly), _b.Wa * 1.06f + _b.Belly * 0.5f, 0.1f + _b.Belly, bottom),
			];
			_m.Loft("cloth", pelvis, 6, phase: Sixth);
			_front.Add((pelvis, 6, Sixth));
		}
		if (bare)
		{
			_m.Binder = Body.Skirt(skirtHem);
			Ring[] skirt =
			[
				new(new(0, skirtHem, 0.006f), _b.Hi + 0.035f, 0.135f, bottom),
				new(new(0, 0.78f, 0.004f), _b.Hi + 0.025f, 0.125f, bottom),
				new(new(0, 0.93f, 0.0f), _b.Hi + 0.008f, 0.108f, bottom),
				new(new(0, 1.05f, 0.003f), _b.Wa * 1.03f + 0.006f, 0.1f, bottom),
			];
			_m.Loft("cloth", skirt, 8, phase: Eighth);
			_front.Add((skirt, 8, Eighth));
		}
		// Trunk, in the top.
		_m.Binder = Body.Trunk;
		var g = grow;
		var chestZ = _b.Soft ? 0.016f : 0.008f;
		var chestRz = (_b.Soft ? 0.12f : 0.112f) + g;
		var hemY = jacket || hoodie ? 0.86f : tucked ? 1.0f : 0.95f;
		var hemRx = jacket ? _b.Hi + 0.018f : hoodie ? _b.Hi + 0.02f : tucked ? _b.Wa * 1.04f : _b.Hi + 0.006f;
		var hemRz = jacket || hoodie ? 0.118f : tucked ? 0.1f : 0.108f;
		_trunk =
		[
			new(new(0, hemY, 0.002f), hemRx + g, hemRz + g + _b.Belly, top),
			new(new(0, 1.08f, 0.004f + _b.Belly), _b.Wa + g + _b.Belly * 0.5f, 0.096f + g + _b.Belly, top),
			new(new(0, 1.24f, chestZ), _b.Ch + g, chestRz, top),
			new(new(0, 1.365f, -0.006f), _b.Sh + g, 0.104f + g, top),
			new(new(0, 1.448f, -0.014f), 0.118f + g, 0.08f + g, top),
		];
		_m.Loft("cloth", _trunk, 8, phase: Eighth, capTop: true);
		_front.Add((_trunk, 8, Eighth));
		if (coatHem > 0) CoatTails(top, coatHem, g);
		// Neck, a step darker than the face so the jaw reads.
		_m.Binder = p => p.Y < 1.44f ? Body.Rigid(Bone.Chest) : p.Y < 1.5f ? new Bind((int)Bone.Chest, (int)Bone.Neck, (p.Y - 1.44f) / 0.06f) : new Bind((int)Bone.Neck, (int)Bone.Head, Math.Clamp((p.Y - 1.5f) / 0.05f, 0f, 1f));
		_m.Loft("skin", [new(new(0, 1.42f, -0.014f), 0.05f, 0.048f, _skin.Darkened(0.16f)), new(new(0, 1.565f, -0.008f), 0.044f, 0.044f, _skin.Darkened(0.16f))], 6, phase: Sixth);
		// Arms.
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = Body.Arm(s);
			var w = (jacket ? 0.006f : 0f) + g * 0.6f;
			var cuffY = rolled ? 1.1f : 0.895f;
			_m.Loft("cloth",
			[
				new(ArmAt(s, cuffY), (rolled ? 0.046f : 0.042f) * L + w, (rolled ? 0.048f : 0.044f) * L + w, sleeve),
				new(ArmAt(s, 1.125f), 0.046f * L + w, 0.048f * L + w, sleeve),
				new(ArmAt(s, 1.36f), 0.058f * L + w, 0.06f * L + w, sleeve),
				new(ArmAt(s, 1.445f) + new Vector3(-s * 0.01f, 0, 0), 0.045f * L + w, 0.048f * L + w, sleeve),
			], 6, phase: Sixth, capTop: true);
			if (rolled)
			{
				// Forearms bare below a turned-up band.
				_m.Loft("skin", [new(ArmAt(s, 0.9f), 0.04f * L, 0.042f * L, _skin), new(ArmAt(s, 1.1f), 0.044f * L, 0.046f * L, _skin)], 6, phase: Sixth);
				_m.Loft("cloth", [new(ArmAt(s, 1.085f), 0.052f * L, 0.054f * L, sleeve), new(ArmAt(s, 1.12f), 0.052f * L, 0.054f * L, sleeve)], 6, phase: Sixth);
			}
		}
	}

	/** The middle of the arm at height y, at rest. */
	Vector3 ArmAt(float s, float y)
	{
		var ax = AX;
		var t = Math.Clamp((1.405f - y) / 0.28f, 0f, 1f);
		var u = Math.Clamp((1.125f - y) / 0.245f, 0f, 1f);
		var x = y > 1.125f ? ax + 0.014f * t : ax + 0.014f + 0.008f * u;
		var z = y > 1.125f ? -0.012f - 0.006f * t : -0.018f + 0.014f * u;
		return new Vector3(s * x, y, z);
	}

	/** Coat tails from the waist to `hem`, open at the front, lined; each quarter swings on its own bone. */
	void CoatTails(Color coat, float hem, float g)
	{
		_m.Binder = Body.Coat(hem);
		var flare = (1.02f - hem) * 0.05f;
		_m.Loft("cloth",
		[
			new(new(0, hem, -0.014f), _b.Hi + 0.03f + flare, 0.135f + flare * 0.6f, coat),
			new(new(0, 0.93f, 0.0f), _b.Hi + 0.022f + g, 0.118f + g, coat),
			new(new(0, 1.06f, 0.004f + _b.Belly), _b.Wa + g + 0.012f, 0.104f + g, coat),
		], 7, arc0: 0.3f, arc1: Mathf.Tau - 0.3f, lining: Deep);
	}

	/** Shoes or boots in their own colour: a wedge from heel to toe, a size big. */
	void Shoes(Color c, bool boots = false, bool heel = false)
	{
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.FootL : Bone.FootR);
			var x = s * (LX + 0.006f);
			var lift = heel ? 0.035f : 0f;
			_m.Hexa("trim", c,
			[
				new(x - 0.047f, lift, -0.07f), new(x + 0.047f, lift, -0.07f), new(x + 0.052f, 0, 0.19f), new(x - 0.052f, 0, 0.19f),
				new(x - 0.045f, 0.104f, -0.064f), new(x + 0.045f, 0.104f, -0.064f), new(x + 0.043f, 0.062f, 0.175f), new(x - 0.043f, 0.062f, 0.175f),
			]);
			if (boots)
				_m.Loft("trim", [new(new(x, 0.08f, -0.012f), 0.058f, 0.062f, c), new(new(x, 0.2f, -0.01f), 0.06f, 0.064f, c)], 6, phase: Sixth);
		}
	}

	/** Hands: chunky mitts, a touch big so they read; gloves keep their own colour. */
	void Hands(Color c, bool glove = false)
	{
		var L = _b.Limb;
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.HandL : Bone.HandR);
			var hx = s * (AX + 0.024f);
			_m.Hexa(glove ? "trim" : "skin", c,
			[
				new(hx - 0.023f * L, 0.77f, -0.03f), new(hx + 0.023f * L, 0.77f, -0.03f), new(hx + 0.023f * L, 0.77f, 0.04f), new(hx - 0.023f * L, 0.77f, 0.04f),
				new(hx - 0.028f * L, 0.905f, -0.04f), new(hx + 0.028f * L, 0.905f, -0.04f), new(hx + 0.028f * L, 0.905f, 0.04f), new(hx - 0.028f * L, 0.905f, 0.04f),
			]);
		}
	}

	/** A band at each wrist, standing proud of the sleeve: shirt cuffs, ribbing, cuff straps. */
	void Cuffs(Color c, string key = "cloth", float grow = 0)
	{
		var L = _b.Limb;
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.ForeL : Bone.ForeR);
			var at = ArmAt(s, 0.9f);
			_m.Loft(key, [new(at with { Y = 0.885f }, 0.047f * L + grow, 0.049f * L + grow, c), new(at with { Y = 0.925f }, 0.048f * L + grow, 0.05f * L + grow, c)], 6, phase: Sixth);
		}
	}

	// ================================================================== the head

	static readonly Ring[] HeadRings =
	[
		new(new(0, 1.518f, 0.058f), 0.04f, 0.034f, default),
		new(new(0, 1.56f, 0.022f), 0.083f, 0.088f, default),
		new(new(0, 1.625f, 0.004f), 0.1f, 0.11f, default),
		new(new(0, 1.69f, -0.006f), 0.102f, 0.113f, default),
		new(new(0, 1.752f, -0.014f), 0.088f, 0.1f, default),
		new(new(0, 1.79f, -0.018f), 0.048f, 0.058f, default),
	];

	/**
	 * The head: a rounded eight-sided loft, ears standing proud, and a face drawn for a few pixels:
	 * two dark eyes two pixels tall, brows a pixel above them, a nose whose underside shades, a mouth.
	 */
	void Head(bool face = true, bool eyes = true, bool bare = false, bool ears = true, Color? skin = null)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var rings = new Ring[bare ? HeadRings.Length : HeadRings.Length - 1];
		for (var i = 0; i < rings.Length; i++) rings[i] = HeadRings[i] with { Col = skin ?? _skin };
		_m.Loft("skin", rings, 8, capTop: true);
		var ear = _skin.Darkened(0.1f);
		foreach (var s in ears ? new[] { 1f, -1f } : [])
		{
			var x0 = s * 0.094f;
			var x1 = s * 0.118f;
			_m.Hexa("skin", ear,
			[
				new(x0, 1.596f, -0.034f), new(x1, 1.6f, -0.03f), new(x1, 1.6f, 0.008f), new(x0, 1.596f, 0.012f),
				new(x0, 1.672f, -0.04f), new(x1, 1.668f, -0.036f), new(x1, 1.668f, 0.004f), new(x0, 1.672f, 0.008f),
			]);
		}
		if (!face) return;
		var cheek = HeadRings[2];
		var brow = HeadRings[3];
		var top = HeadRings[4];
		var brows = _l.Hair == 3 ? _skin.Darkened(0.4f) : _hair.Darkened(0.3f).Lerp(Ink, 0.25f);
		if (eyes)
			foreach (var s in new[] { 1f, -1f })
			{
				Decal("skin", Ink, cheek, brow, s * 0.34f, 0.24f, 0.028f, 0.046f, 8, 0);
				Decal("skin", brows, brow, top, s * 0.37f, 0.06f, 0.042f, 0.02f, 8, 0, 0.004f);
			}
		// The nose: a small wedge on the ridge; its underside falls in shade, a pixel's hint.
		var jaw = HeadRings[1];
		var zb = BodyMesh.OnLoft(jaw, cheek, 0.62f, 0, 8, 0).Z;
		var zt = BodyMesh.OnLoft(cheek, brow, 0.3f, 0, 8, 0).Z;
		var bl = new Vector3(-0.018f, 1.598f, zb - 0.004f);
		var br = new Vector3(0.018f, 1.598f, zb - 0.004f);
		var tip = new Vector3(0, 1.6f, zb + 0.026f);
		var root = new Vector3(0, 1.645f, zt);
		_m.Poly("skin", _skin, new Vector3(1, 0.3f, 1), br, root, tip);
		_m.Poly("skin", _skin, new Vector3(-1, 0.3f, 1), bl, tip, root);
		_m.Poly("skin", _skin.Darkened(0.3f), new Vector3(0, -1, 0.3f), bl, br, tip);
		// The mouth: a short darker line.
		var zm = BodyMesh.OnLoft(jaw, cheek, 0.1f, 0, 8, 0).Z;
		var lip = _skin.Darkened(0.42f).Lerp(new Color(0.45f, 0.1f, 0.12f), 0.25f);
		_m.Poly("skin", lip, Vector3.Back, new Vector3(-0.022f, 1.56f, zm + 0.004f), new Vector3(0.022f, 1.56f, zm + 0.004f), new Vector3(0.022f, 1.577f, zm + 0.005f), new Vector3(-0.022f, 1.577f, zm + 0.005f));
	}

	/** A small flat mark laid on a loft between two rings, at angle `a` and height fraction `t`. */
	void Decal(string mat, Color col, in Ring lo, in Ring hi, float a, float t, float w, float h, int seg, float phase, float off = 0.003f)
	{
		var c = BodyMesh.OnLoft(lo, hi, t, a, seg, phase);
		var right = BodyMesh.OnLoft(lo, hi, t, a + 0.05f, seg, phase) - BodyMesh.OnLoft(lo, hi, t, a - 0.05f, seg, phase);
		right = right.Normalized();
		var up = (BodyMesh.OnLoft(lo, hi, Math.Min(1, t + 0.1f), a, seg, phase) - BodyMesh.OnLoft(lo, hi, Math.Max(0, t - 0.1f), a, seg, phase)).Normalized();
		var n = right.Cross(up).Normalized();
		if (n.Z < 0) n = -n;
		c += n * off;
		var r = right * (w / 2);
		var u = up * (h / 2);
		_m.Poly(mat, col, n, c - r - u, c + r - u, c + r + u, c - r + u);
	}

	/**
	 * Hair, with volume, so each style reads by its outline: 0 short crop, 1 long (to the shoulders
	 * on a softer frame, a bob with a fringe otherwise), 2 a bun up at the back, 3 shaved (the ears
	 * show), 4 a high-top fade, 5 curls; -1 is the agent's slicked-back hair with a low knot. `under`
	 * keeps it under a cap or hood.
	 */
	void Hair(int style, bool under = false)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var h = _hair;
		void Scalp(float o, float back, Color c, string mat = "hair", float front = 0.1f, float lift = 0, bool low = false)
		{
			if (low)
			{
				_m.Loft(mat, [new(new(0, 1.625f, -0.006f), 0.101f + o, 0.112f + o, c, front, back, 0.6f), new(new(0, 1.72f, -0.008f), 0.103f + o, 0.115f + o, c, lift)], 8);
				return;
			}
			_m.Loft(mat,
			[
				new(new(0, 1.625f, -0.006f), 0.101f + o, 0.112f + o, c, front, back, 0.6f),
				new(new(0, 1.715f, -0.008f), 0.104f + o, 0.116f + o, c, lift),
				new(new(0, 1.77f + o * 0.6f, -0.014f), 0.088f + o, 0.101f + o, c, lift * 0.5f),
				new(new(0, 1.802f + o, -0.018f), 0.045f + o * 0.5f, 0.055f + o * 0.5f, c),
			], 8, capTop: true);
		}
		switch (style)
		{
			case -1: // slicked back, glossy, with a low knot
				Scalp(0.007f, -0.05f, h, "gloss", 0.105f);
				_m.Loft("gloss", [new(new(0, 1.565f, -0.118f), 0.02f, 0.016f, h), new(new(0, 1.595f, -0.124f), 0.04f, 0.034f, h), new(new(0, 1.635f, -0.112f), 0.026f, 0.022f, h)], 5, capTop: true);
				NapeY = 1.535f;
				NapeZ = -0.085f;
				break;
			case 0: // short crop, a little height at the front
				Scalp(0.013f, -0.035f, h, lift: 0.022f, low: under);
				NapeZ = -0.1f;
				break;
			case 1: // long and straight to the shoulders, or a bob with a fringe
				var bob = !_b.Soft;
				Scalp(0.016f, -0.02f, h, front: bob ? 0.078f : 0.088f, low: under);
				if (under) { NapeZ = -0.1f; break; }
				var end = bob ? 1.535f : 1.43f;
				_m.Loft("hair",
				[
					new(new(0, end, bob ? -0.026f : -0.04f), bob ? 0.128f : 0.122f, bob ? 0.124f : 0.11f, h, bob ? 0.03f : 0.42f),
					new(new(0, 1.6f, -0.022f), 0.126f, 0.13f, h, 0.04f),
					new(new(0, 1.7f, -0.01f), 0.119f, 0.13f, h),
				], 7, arc0: 0.95f, arc1: Mathf.Tau - 0.95f, lining: h.Darkened(0.45f));
				NapeY = 1.56f;
				NapeZ = -0.16f;
				break;
			case 2: // a round bun up on the crown, pinched at its base: a ball the outline can't miss
				Scalp(0.009f, -0.03f, h, low: under);
				var (by, bz) = under ? (1.66f, -0.14f) : (1.875f, -0.06f);
				_m.Loft("hair",
				[
					new(new(0, by - 0.07f, bz + 0.006f), 0.03f, 0.03f, h),
					new(new(0, by - 0.035f, bz), 0.058f, 0.056f, h),
					new(new(0, by + 0.01f, bz), 0.062f, 0.06f, h),
					new(new(0, by + 0.045f, bz), 0.03f, 0.03f, h),
				], 7, capTop: true);
				NapeZ = -0.09f;
				break;
			case 3: // shaved close: a shadow of stubble, the ears in the clear
				Scalp(0.003f, -0.03f, _skin.Lerp(h, 0.35f).Darkened(0.12f), front: 0.11f, low: true);
				NapeZ = -0.08f;
				break;
			case 4: // high-top fade: tight dark sides, a tall flat top
				Scalp(0.006f, -0.03f, h.Darkened(0.35f));
				if (!under)
					_m.Loft("hair",
					[
						new(new(0, 1.7f, -0.008f), 0.098f, 0.11f, h, 0.012f),
						new(new(0, 1.79f, -0.004f), 0.108f, 0.12f, h),
						new(new(0, 1.86f, 0.002f), 0.106f, 0.118f, h),
					], 8, smooth: false, phase: Eighth, capTop: true);
				NapeZ = -0.085f;
				break;
			default: // curls: a big rounded, lumpy mass
				if (under)
				{
					// Curls spilling out under a cap at the sides and back.
					_m.Loft("hair", [new(new(0, 1.58f, -0.03f), 0.13f, 0.13f, h, 0.1f, 0, 1), new(new(0, 1.7f, -0.02f), 0.135f, 0.14f, h, 0.02f)], 8, arc0: 0.9f, arc1: Mathf.Tau - 0.9f, lining: h.Darkened(0.4f), jitter: 0.12f);
					NapeZ = -0.14f;
					break;
				}
				_m.Loft("hair",
				[
					new(new(0, 1.575f, -0.045f), 0.104f, 0.1f, h, 0.135f),
					new(new(0, 1.65f, -0.022f), 0.138f, 0.142f, h, 0.07f),
					new(new(0, 1.745f, -0.014f), 0.148f, 0.152f, h),
					new(new(0, 1.825f, -0.014f), 0.122f, 0.13f, h),
					new(new(0, 1.872f, -0.016f), 0.05f, 0.056f, h),
				], 8, capTop: true, jitter: 0.1f);
				NapeY = 1.56f;
				NapeZ = -0.15f;
				break;
		}
	}

	/** The LSS peaked cap: a black crown wider than the head, a dark red band, a black peak, a gold badge. */
	void Cap()
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		_m.Loft("cloth", [new(new(0, 1.69f, -0.006f), 0.113f, 0.124f, Deep, 0.016f, -0.02f), new(new(0, 1.735f, -0.006f), 0.115f, 0.126f, Deep, 0.016f, -0.02f)], 8);
		_m.Loft("trim", [new(new(0, 1.735f, -0.006f), 0.115f, 0.126f, Black, 0.016f, -0.02f), new(new(0, 1.8f, 0.004f), 0.134f, 0.146f, Black, 0.014f), new(new(0, 1.818f, 0.004f), 0.13f, 0.142f, Black, 0.012f)], 8, capTop: true);
		_m.Hexa("trim", Black,
		[
			new(-0.094f, 1.7f, 0.1f), new(0.094f, 1.7f, 0.1f), new(0.074f, 1.69f, 0.172f), new(-0.074f, 1.69f, 0.172f),
			new(-0.094f, 1.714f, 0.1f), new(0.094f, 1.714f, 0.1f), new(0.074f, 1.702f, 0.172f), new(-0.074f, 1.702f, 0.172f),
		]);
		_m.Poly("trim", Gold, new Vector3(0, 0.2f, 1), new(-0.018f, 1.752f, 0.13f), new(0.018f, 1.752f, 0.13f), new(0.018f, 1.786f, 0.138f), new(-0.018f, 1.786f, 0.138f));
		NapeZ = Math.Min(NapeZ, -0.1f);
	}

	/** A cap with a long bill: a close round crown and a button on top. */
	void BallCap(Color c)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		_m.Loft("cloth",
		[
			new(new(0, 1.685f, -0.006f), 0.112f, 0.123f, c, 0.03f, -0.025f),
			new(new(0, 1.765f, -0.01f), 0.106f, 0.118f, c, 0.012f),
			new(new(0, 1.815f, -0.016f), 0.07f, 0.08f, c),
			new(new(0, 1.835f, -0.018f), 0.02f, 0.024f, c),
		], 8, capTop: true);
		// The bill, short and high enough that the eyes show under it from the camera's height.
		_m.Hexa("cloth", c,
		[
			new(-0.08f, 1.708f, 0.1f), new(0.08f, 1.708f, 0.1f), new(0.068f, 1.7f, 0.178f), new(-0.068f, 1.7f, 0.178f),
			new(-0.08f, 1.722f, 0.1f), new(0.08f, 1.722f, 0.1f), new(0.068f, 1.712f, 0.178f), new(-0.068f, 1.712f, 0.178f),
		]);
		NapeZ = Math.Min(NapeZ, -0.1f);
	}

	/** A hood up: open at the face, lined dark; the shooter's is deeper with a peak. */
	void Hood(Color c, Color lining, bool deep)
	{
		_m.Binder = p => p.Y < 1.5f ? new Bind((int)Bone.Chest, (int)Bone.Head, Math.Clamp((p.Y - 1.42f) / 0.08f, 0f, 1f)) : Body.Rigid(Bone.Head);
		var k = deep ? 1.06f : 1f;
		var f = deep ? 0.008f : 0f;
		var open = deep ? 0.78f : 0.82f;
		_m.Loft("cloth",
		[
			new(new(0, 1.45f, -0.04f), 0.15f * k, 0.13f * k, c),
			new(new(0, 1.58f, -0.022f + f), 0.132f * k, 0.142f * k, c),
			new(new(0, 1.7f, -0.012f + f), 0.13f * k, 0.142f * k, c, 0.035f, 0, 1),
		], 7, arc0: open, arc1: Mathf.Tau - open, lining: lining);
		_m.Loft("cloth",
		[
			new(new(0, 1.7f, -0.012f + f), 0.13f * k, 0.142f * k, c, 0.035f, 0, 1),
			new(new(0, 1.79f, -0.026f), 0.106f * k, 0.118f * k, c, 0.012f),
			new(new(0, deep ? 1.86f : 1.845f, -0.04f), 0.035f, 0.045f, c),
		], 7, capTop: true);
		NapeZ = -0.17f;
		NapeY = 1.55f;
	}

	/** A hood down, bunched on the upper back. */
	void HoodDown(Color c)
	{
		_m.Binder = _ => Body.Rigid(Bone.Chest);
		_m.Loft("cloth",
		[
			new(new(0, 1.39f, -0.06f), 0.14f, 0.1f, c),
			new(new(0, 1.47f, -0.07f), 0.13f, 0.1f, c),
			new(new(0, 1.5f, -0.09f), 0.1f, 0.075f, c),
		], 8, arc0: 1.7f, arc1: Mathf.Tau - 1.7f, capTop: false, lining: Deep);
	}

	/** Netops' headset: a band over the top, cans on the ears, a boom mic with a live green light. */
	void Headset(bool overHood)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var o = overHood ? 0.03f : 0.008f;
		var dark = new Color(0.1f, 0.1f, 0.12f);
		_m.Box("trim", new Vector3(-0.1f - o, 1.806f + o, -0.03f), new Vector3(0.1f + o, 1.83f + o, -0.004f), dark);
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Hexa("trim", dark,
			[
				new(s * (0.112f + o), 1.65f, -0.03f), new(s * (0.122f + o), 1.65f, -0.03f), new(s * (0.122f + o), 1.65f, -0.004f), new(s * (0.112f + o), 1.65f, -0.004f),
				new(s * (0.092f + o), 1.82f + o, -0.03f), new(s * (0.106f + o), 1.82f + o, -0.03f), new(s * (0.106f + o), 1.82f + o, -0.004f), new(s * (0.092f + o), 1.82f + o, -0.004f),
			]);
			_m.Box("trim", new Vector3(s > 0 ? 0.108f + o : -0.152f - o, 1.58f, -0.048f), new Vector3(s > 0 ? 0.152f + o : -0.108f - o, 1.672f, 0.032f), _accent.Darkened(0.2f));
		}
		var m0 = new Vector3(0.13f + o, 1.6f, 0.02f);
		var m1 = new Vector3(0.05f, 1.565f, 0.125f);
		_m.Hexa("trim", dark,
		[
			m0 + new Vector3(0, -0.009f, -0.007f), m0 + new Vector3(0, -0.009f, 0.007f), m1 + new Vector3(0, -0.009f, 0.007f), m1 + new Vector3(0, -0.009f, -0.007f),
			m0 + new Vector3(0, 0.009f, -0.007f), m0 + new Vector3(0, 0.009f, 0.007f), m1 + new Vector3(0, 0.009f, 0.007f), m1 + new Vector3(0, 0.009f, -0.007f),
		]);
		_m.Poly("emit", new Color(0.3f, 1f, 0.45f), new Vector3(0, 0.5f, 1), m1 + new Vector3(-0.02f, -0.01f, 0.009f), m1 + new Vector3(0.006f, -0.01f, 0.009f), m1 + new Vector3(0.006f, 0.013f, 0.009f), m1 + new Vector3(-0.02f, 0.013f, 0.009f));
	}

	/** Ellis's mirrored shades: a glossy black wrap with a sharp cold glint along the top. */
	void Shades()
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var lens = new Color(0.04f, 0.045f, 0.06f);
		_m.Loft("trim",
		[
			new(new(0, 1.622f, -0.002f), 0.107f, 0.122f, lens),
			new(new(0, 1.672f, -0.004f), 0.108f, 0.123f, lens),
		], 8, smooth: false, arc0: -1.1f, arc1: 1.1f);
		var top = new Ring(new(0, 1.66f, -0.004f), 0.1105f, 0.1255f, default);
		var top2 = new Ring(new(0, 1.672f, -0.004f), 0.1105f, 0.1255f, default);
		void Glint(float a0, float a1, Color c)
		{
			var p0 = BodyMesh.At(top, a0); var p1 = BodyMesh.At(top, a1);
			var q0 = BodyMesh.At(top2, a0); var q1 = BodyMesh.At(top2, a1);
			_m.Poly("emit", c, new Vector3(MathF.Sin((a0 + a1) / 2), 0.2f, MathF.Cos((a0 + a1) / 2)), p0, p1, q1, q0);
		}
		Glint(-0.75f, -0.12f, new Color(0.45f, 0.9f, 1f));
		Glint(0.22f, 0.5f, new Color(1f, 0.35f, 0.75f) * 0.6f);
	}

	/**
	 * The Nightjar's mask: a white porcelain face filling the hood's opening, dark slanted eyes, a
	 * gold brow sweeping up from a short gold beak.
	 */
	void Mask()
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var gold = Gold;
		Ring[] r =
		[
			new(new(0, 1.505f, 0.03f), 0.07f, 0.09f, White),
			new(new(0, 1.545f, 0.008f), 0.094f, 0.116f, White),
			new(new(0, 1.6f, 0.002f), 0.108f, 0.128f, White),
			new(new(0, 1.68f, -0.004f), 0.11f, 0.13f, White),
			new(new(0, 1.75f, -0.012f), 0.1f, 0.12f, White),
		];
		_m.Loft("pale", r, 8, arc0: -1.25f, arc1: 1.25f);
		foreach (var s in new[] { 1f, -1f })
		{
			// The eyes: dark slants, wider at the outside.
			var c = BodyMesh.At(r[2] with { C = r[2].C + new Vector3(0, 0.05f, 0) }, s * 0.4f);
			var n = new Vector3(MathF.Sin(s * 0.4f), 0, MathF.Cos(s * 0.4f));
			var t = new Vector3(n.Z, 0, -n.X) * s;
			c += n * 0.006f;
			_m.Poly("pale", Ink, n, c - t * 0.03f, c + t * 0.03f + new Vector3(0, 0.012f, 0), c + t * 0.03f + new Vector3(0, 0.03f, 0), c - t * 0.026f + new Vector3(0, 0.016f, 0));
			// The gold brow: from the beak's root up and out toward the temple, inside the hood's opening.
			var a = BodyMesh.At(r[3], s * 0.08f) + new Vector3(0, 0.004f, 0.006f);
			var b = BodyMesh.At(r[4], s * 0.5f) + new Vector3(0, -0.01f, 0.004f);
			var up = new Vector3(0, 0.02f, 0);
			_m.Poly("pale", gold, new Vector3(s * 0.3f, 0.3f, 1), a, b, b + up, a + up * 0.8f);
		}
		// The beak.
		var bl = new Vector3(-0.024f, 1.598f, 0.128f);
		var br = new Vector3(0.024f, 1.598f, 0.128f);
		var bt = new Vector3(0, 1.66f, 0.13f);
		var tip = new Vector3(0, 1.575f, 0.212f);
		_m.Poly("pale", gold, new Vector3(1, 0.4f, 1), br, bt, tip);
		_m.Poly("pale", gold, new Vector3(-1, 0.4f, 1), bl, tip, bt);
		_m.Poly("pale", gold.Darkened(0.35f), new Vector3(0, -1, 0.2f), bl, br, tip);
	}

	// ================================================================== garment details

	/** The front surface of the clothes at (x, y), whichever loft stands out there: for laying details flush. */
	float FrontZ(float x, float y)
	{
		var best = float.NegativeInfinity;
		foreach (var (r, seg, phase) in _front)
		{
			if (y < r[0].C.Y - 0.001f || y > r[^1].C.Y + 0.001f) continue;
			var i = 0;
			while (i < r.Length - 2 && y > r[i + 1].C.Y) i++;
			var t = Math.Clamp((y - r[i].C.Y) / (r[i + 1].C.Y - r[i].C.Y), 0f, 1f);
			best = MathF.Max(best, Mathf.Lerp(RingZ(r[i], x, seg, phase), RingZ(r[i + 1], x, seg, phase), t));
		}
		return float.IsNegativeInfinity(best) ? 0.1f : best;
	}

	static float RingZ(in Ring ring, float x, int seg, float phase)
	{
		for (var j = 0; j < seg; j++)
		{
			var a0 = phase + Mathf.Tau * j / seg;
			var a1 = phase + Mathf.Tau * (j + 1) / seg;
			if (MathF.Cos((a0 + a1) / 2) <= 0) continue;
			var p0 = BodyMesh.At(ring, a0);
			var p1 = BodyMesh.At(ring, a1);
			var lo = MathF.Min(p0.X, p1.X);
			var hi = MathF.Max(p0.X, p1.X);
			if (x < lo || x > hi || hi - lo < 1e-6f) continue;
			return Mathf.Lerp(p0.Z, p1.Z, (x - p0.X) / (p1.X - p0.X));
		}
		return ring.C.Z;
	}

	/** A strip on the front of the clothes, row by row: (height, left x, right x). */
	void Strip(string mat, Color col, (float Y, float X0, float X1)[] rows, float off)
	{
		_m.Binder = Body.Trunk;
		for (var k = 0; k < rows.Length - 1; k++)
		{
			var (y0, a0, b0) = rows[k];
			var (y1, a1, b1) = rows[k + 1];
			_m.Poly(mat, col, Vector3.Back,
				new Vector3(a0, y0, FrontZ(a0, y0) + off), new Vector3(b0, y0, FrontZ(b0, y0) + off),
				new Vector3(b1, y1, FrontZ(b1, y1) + off), new Vector3(a1, y1, FrontZ(a1, y1) + off));
		}
	}

	/** Lapels: two flaps along the V, a shade lighter than the jacket. */
	void Lapels(Color c, float bottom, bool wide = false)
	{
		var w = wide ? 0.05f : 0.034f;
		foreach (var s in new[] { 1f, -1f })
		{
			(float, float, float)[] rows = s > 0
				? [(bottom, 0.004f, 0.012f), (1.3f, 0.036f, 0.036f + w), (1.4f, 0.052f, 0.06f + w * 0.8f), (1.45f, 0.056f, 0.075f)]
				: [(bottom, -0.012f, -0.004f), (1.3f, -0.036f - w, -0.036f), (1.4f, -0.06f - w * 0.8f, -0.052f), (1.45f, -0.075f, -0.056f)];
			Strip("cloth", c, rows, 0.009f);
		}
	}

	/** Shirt collar points either side of the neck. */
	void CollarPoints(Color c)
	{
		foreach (var s in new[] { 1f, -1f })
			Strip("cloth", c, s > 0 ? [(1.39f, 0.008f, 0.02f), (1.45f, 0.022f, 0.068f)] : [(1.39f, -0.02f, -0.008f), (1.45f, -0.068f, -0.022f)], 0.009f);
	}

	/** A chest pocket with its flap, a darker patch two pixels square. */
	void Pocket(float x, float y, Color c) =>
		Strip("cloth", c, [(y - 0.03f, x - 0.026f, x + 0.026f), (y + 0.022f, x - 0.028f, x + 0.028f)], 0.006f);

	/** A vertical row (or two) of buttons down the front. */
	void Buttons(string key, Color c, float y0, float y1, int n, float apart, float at = 0)
	{
		for (var i = 0; i < n; i++)
		{
			var y = n == 1 ? y0 : Mathf.Lerp(y0, y1, i / (float)(n - 1));
			foreach (var x in apart > 0 ? new[] { at - apart / 2, at + apart / 2 } : new[] { at })
				Strip(key, c, [(y - 0.009f, x - 0.009f, x + 0.009f), (y + 0.009f, x - 0.009f, x + 0.009f)], 0.008f);
		}
	}

	/** A belt round the waist, standing proud of whatever is there, with its buckle. */
	void Belt(Color c, float y0, float y1, Color buckle, string key = "trim", float grow = 0.008f)
	{
		_m.Binder = Body.Trunk;
		var lo = Girth(y0);
		var hi = Girth(y1);
		_m.Loft(key, [new(new(0, y0, lo.C.Z), lo.Rx + grow, lo.Rz + grow, c), new(new(0, y1, hi.C.Z), hi.Rx + grow, hi.Rz + grow, c)], 8, phase: Eighth);
		var z = MathF.Max(lo.C.Z + lo.Rz, hi.C.Z + hi.Rz) + grow + 0.008f;
		var ym = (y0 + y1) / 2;
		var h = (y1 - y0) * 0.42f;
		_m.Poly("trim", buckle, Vector3.Back, new(-0.022f, ym - h, z), new(0.022f, ym - h, z), new(0.022f, ym + h, z), new(-0.022f, ym + h, z));
	}

	/** The widest of the clothes' rings at a height. */
	Ring Girth(float y)
	{
		var best = new Ring(new Vector3(0, y, 0), 0, 0, default);
		foreach (var (r, _, _) in _front)
		{
			if (y < r[0].C.Y - 0.02f || y > r[^1].C.Y + 0.02f) continue;
			var i = 0;
			while (i < r.Length - 2 && y > r[i + 1].C.Y) i++;
			var t = Math.Clamp((y - r[i].C.Y) / (r[i + 1].C.Y - r[i].C.Y), 0f, 1f);
			var ring = new Ring(r[i].C.Lerp(r[i + 1].C, t), Mathf.Lerp(r[i].Rx, r[i + 1].Rx, t), Mathf.Lerp(r[i].Rz, r[i + 1].Rz, t), default);
			if (ring.Rx > best.Rx) best = ring;
		}
		return best;
	}

	/** A close collar around the neck (roll necks, mandarin collars, uniform collars). */
	void Collar(Color c, float r, float top, string key = "cloth")
	{
		_m.Binder = p => p.Y < 1.47f ? Body.Rigid(Bone.Chest) : new Bind((int)Bone.Chest, (int)Bone.Neck, 0.6f);
		_m.Loft(key, [new(new(0, 1.43f, -0.014f), r + 0.012f, r + 0.008f, c), new(new(0, top, -0.01f), r, r - 0.002f, c)], 8, capTop: false);
	}

	/** Ellis's collar, turned up and flared: the noir silhouette. */
	void PoppedCollar(Color c)
	{
		_m.Binder = p => p.Y < 1.47f ? Body.Rigid(Bone.Chest) : new Bind((int)Bone.Chest, (int)Bone.Neck, 0.5f);
		_m.Loft("cloth",
		[
			new(new(0, 1.425f, -0.02f), 0.115f, 0.092f, c),
			new(new(0, 1.6f, -0.03f), 0.112f, 0.098f, c, -0.08f),
		], 7, arc0: 0.62f, arc1: Mathf.Tau - 0.62f, lining: Deep);
	}

	/** A staff lanyard and its white card. */
	void Lanyard()
	{
		var strap = _accent.Darkened(0.15f);
		Strip("trim", strap, [(1.2f, 0.022f, 0.034f), (1.43f, 0.045f, 0.057f)], 0.008f);
		Strip("trim", strap, [(1.2f, -0.034f, -0.022f), (1.43f, -0.057f, -0.045f)], 0.008f);
		Strip("trim", White, [(1.12f, -0.028f, 0.028f), (1.2f, -0.028f, 0.028f)], 0.011f);
	}
}
