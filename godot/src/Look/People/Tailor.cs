using System;
using Godot;

namespace Ghostline.Look.People;

/**
 * Dresses a body: the figure (trunk, limbs, a face that reads in a handful of pixels), the hair,
 * and each role's clothes. Shape language first: who someone is should read from the silhouette
 * (the cap and duty belt, the hood and headset, the apron, the long coat), then the colour masses,
 * then the details.
 */
public sealed class Tailor
{
	public static readonly Color[] Skins = [new(0.96f, 0.8f, 0.68f), new(0.86f, 0.66f, 0.5f), new(0.7f, 0.5f, 0.36f), new(0.55f, 0.38f, 0.26f), new(0.4f, 0.27f, 0.18f), new(0.28f, 0.19f, 0.13f)];
	public static readonly Color[] Hairs = [new(0.07f, 0.06f, 0.065f), new(0.3f, 0.18f, 0.1f), new(0.72f, 0.56f, 0.32f), new(0.72f, 0.72f, 0.72f), new(0.58f, 0.17f, 0.09f), new(0.22f, 0.32f, 0.62f)];
	public static readonly Color[] Accents = [new(0.72f, 0.12f, 0.14f), new(0.16f, 0.4f, 0.78f), new(0.86f, 0.64f, 0.16f), new(0.2f, 0.56f, 0.36f), new(0.56f, 0.26f, 0.62f), new(0.9f, 0.9f, 0.9f)];

	const float Eighth = MathF.PI / 8;
	static readonly Color Ink = new(0.05f, 0.04f, 0.05f);

	readonly BodyMesh _m = new();
	readonly Body _b;
	readonly PersonLook _l;
	readonly Color _skin, _hair, _accent;
	Ring[] _trunk = [];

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
		// Office wear, varied by outfit, hair and accent so the open office isn't a uniform.
		var v = (_l.Outfit + _l.Hair * 2 + _l.Accent) % 6;
		var skirt = _b.Soft && v is 0 or 2 or 3;
		_skirt = skirt;
		_stance = new[] { Stance.Clasped, Stance.Loose, Stance.HipHand, Stance.Crossed, Stance.Loose, Stance.Loose }[v];
		var dark = new[] { new Color(0.13f, 0.14f, 0.18f), new Color(0.24f, 0.2f, 0.16f), new Color(0.1f, 0.1f, 0.11f), new Color(0.2f, 0.22f, 0.28f), new Color(0.32f, 0.3f, 0.26f), new Color(0.42f, 0.36f, 0.27f) }[(v + _l.Skin) % 6];
		Color top, sleeve, inner;
		switch (v)
		{
			case 0: // cardigan over a blouse
				top = Mute(_accent, 0.55f); sleeve = top; inner = new Color(0.9f, 0.86f, 0.78f); break;
			case 1: // shirt and sweater vest
				top = Mute(_accent, 0.45f); sleeve = new Color(0.72f, 0.8f, 0.9f); inner = sleeve; break;
			case 2: // a blouse in the accent
				top = Mute(_accent, 0.85f); sleeve = top; inner = top; break;
			case 3: // turtleneck
				top = Mute(_accent, 0.35f).Darkened(0.25f); sleeve = top; inner = top; break;
			case 4: // blazer over a tee
				top = Mute(_accent, 0.5f).Darkened(0.15f); sleeve = top; inner = new Color(0.88f, 0.88f, 0.86f); break;
			default: // the intern: white shirt, sleeves rolled, a thin tie
				top = new Color(0.86f, 0.87f, 0.9f); sleeve = top; inner = top; break;
		}
		Figure(top, sleeve, dark, skirt ? Tights() : dark, rolled: v == 5, tucked: v is 2 or 5, skirtHem: skirt ? 0.52f : 0);
		Shoes(v == 5 ? new Color(0.35f, 0.24f, 0.16f) : new Color(0.06f, 0.05f, 0.05f), boots: false, heel: skirt);
		Hands(_skin);
		switch (v)
		{
			case 0:
				Strip("cloth", inner, [(1.08f, -0.03f, 0.03f), (1.3f, -0.032f, 0.032f), (1.42f, -0.048f, 0.048f)], 0.004f);
				Buttons(new Color(0.85f, 0.75f, 0.45f), 1.12f, 1.36f, 3, 0, 0.036f);
				break;
			case 1:
				Strip("cloth", inner, [(1.3f, -0.01f, 0.01f), (1.42f, -0.05f, 0.05f)], 0.004f);
				break;
			case 3:
				Collar(top, 0.058f, 1.53f); // the roll neck
				break;
			case 4:
				Strip("cloth", inner, [(1.1f, -0.035f, 0.035f), (1.3f, -0.038f, 0.038f), (1.42f, -0.05f, 0.05f)], 0.004f);
				Lapels(top.Lightened(0.08f), 1.16f);
				break;
			case 5:
				Strip("cloth", Mute(_accent, 0.8f), [(1.12f, -0.012f, 0.012f), (1.36f, -0.01f, 0.01f), (1.43f, -0.016f, 0.016f)], 0.006f); // loose tie
				break;
		}
		if (v is 0 or 2)
			foreach (var s in new[] { 1f, -1f })
				Strip("cloth", inner.Lightened(0.1f), s > 0 ? [(1.4f, 0.012f, 0.05f), (1.45f, 0.01f, 0.06f)] : [(1.4f, -0.05f, -0.012f), (1.45f, -0.06f, -0.01f)], 0.008f); // collar points
		Lanyard();
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Exec()
	{
		var suit = new[] { new Color(0.13f, 0.14f, 0.17f), new Color(0.12f, 0.15f, 0.27f), new Color(0.44f, 0.45f, 0.48f), new Color(0.42f, 0.33f, 0.23f), new Color(0.06f, 0.06f, 0.07f), new Color(0.3f, 0.1f, 0.13f) }[(_l.Outfit + _l.Hair) % 6];
		var shirt = _l.Accent == 1 ? new Color(0.8f, 0.86f, 0.95f) : new Color(0.93f, 0.93f, 0.92f);
		var skirt = _b.Soft;
		_skirt = skirt;
		_stance = _b.Soft ? Stance.Crossed : Stance.Pockets;
		Figure(suit, suit, suit, skirt ? Tights() : suit, rolled: false, tucked: false, skirtHem: skirt ? 0.5f : 0, jacket: true);
		Shoes(new Color(0.05f, 0.03f, 0.03f), boots: false, heel: skirt, gloss: true);
		Hands(_skin);
		Cuffs(shirt);
		// The shirt in the jacket's V, the tie (or a mandarin collar when the accent is white), lapels.
		Strip("cloth", shirt, [(1.17f, -0.004f, 0.004f), (1.3f, -0.04f, 0.04f), (1.42f, -0.054f, 0.054f), (1.45f, -0.056f, 0.056f)], 0.004f);
		if (_l.Accent == 5) Collar(shirt, 0.054f, 1.5f);
		else Strip("gloss", _accent.Darkened(0.1f), [(1.19f, -0.001f, 0.001f), (1.22f, -0.016f, 0.016f), (1.4f, -0.012f, 0.012f), (1.44f, -0.016f, 0.016f)], 0.008f);
		Lapels(suit.Lightened(0.1f), 1.17f);
		Strip("cloth", _accent, [(1.315f, 0.085f, 0.115f), (1.33f, 0.085f, 0.115f)], 0.006f); // pocket square
		Buttons(suit.Darkened(0.4f), 1.08f, 1.14f, 2, 0f);
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Security()
	{
		var navy = new Color(0.1f, 0.13f, 0.23f);
		var trousers = new Color(0.07f, 0.09f, 0.15f);
		_stance = Stance.Belt;
		Figure(navy, navy, trousers, trousers, rolled: false, tucked: true, skirtHem: 0, grow: 0.006f);
		Shoes(new Color(0.03f, 0.03f, 0.035f), boots: true, heel: false, gloss: true);
		Hands(_skin);
		// The duty belt: wide, black, with pouches, and the holster when armed.
		_m.Binder = Body.Trunk;
		var belt = new Color(0.05f, 0.05f, 0.06f);
		Band(belt, 0.955f, 1.03f, 0.022f);
		_m.Binder = _ => Body.Rigid(Bone.Hips);
		if (_l.Armed)
		{
			var hx = -(_b.Wa + 0.045f);
			_m.Box("gloss", new Vector3(hx - 0.025f, 0.84f, -0.02f), new Vector3(hx + 0.022f, 1.0f, 0.06f), new Color(0.04f, 0.04f, 0.045f));
			_m.Box("gloss", new Vector3(hx - 0.018f, 1.0f, 0.0f), new Vector3(hx + 0.016f, 1.06f, 0.045f), new Color(0.12f, 0.12f, 0.13f)); // the grip
		}
		_m.Binder = Body.Trunk;
		Strip("cloth", navy.Lightened(0.18f), [(1.04f, -0.006f, 0.006f), (1.44f, -0.006f, 0.006f)], 0.005f); // zip
		Strip("gloss", new Color(0.85f, 0.68f, 0.28f), [(1.28f, 0.055f, 0.09f), (1.32f, 0.058f, 0.088f)], 0.007f); // badge
		_m.BoxC("gloss", new Vector3(-0.08f, 1.33f, 0.115f), new Vector3(0.035f, 0.05f, 0.025f), new Color(0.08f, 0.08f, 0.09f)); // radio
		_m.Poly("emit", new Color(0.3f, 1f, 0.4f), Vector3.Back, new(-0.075f, 1.35f, 0.129f), new(-0.065f, 1.35f, 0.129f), new(-0.065f, 1.36f, 0.129f), new(-0.075f, 1.36f, 0.129f));
		Collar(navy.Darkened(0.2f), 0.062f, 1.51f);
		// Epaulettes with the LSS amber light strip: "we're the light that's watching".
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(Bone.Chest);
			var xi = s * 0.11f;
			var xo = s * (AX + 0.015f);
			_m.Poly("emit", new Color(1f, 0.58f, 0.14f), Vector3.Up, new(xi, 1.452f, -0.016f), new(xo, 1.472f, -0.02f), new(xo, 1.472f, 0.004f), new(xi, 1.452f, 0.008f));
		}
		Head();
		Hair(_l.Hair, under: true);
		Cap(_l.Accent == 5 ? new Color(0.75f, 0.76f, 0.8f) : new Color(0.04f, 0.04f, 0.06f));
	}

	void Janitor()
	{
		var suit = new[] { new Color(0.3f, 0.38f, 0.33f), new Color(0.26f, 0.32f, 0.42f), new Color(0.4f, 0.32f, 0.22f), new Color(0.32f, 0.38f, 0.34f), new Color(0.36f, 0.36f, 0.38f), new Color(0.44f, 0.3f, 0.18f) }[V];
		_stance = Stance.HipHand;
		Figure(suit, suit, suit, suit, rolled: true, tucked: false, skirtHem: 0, grow: 0.006f);
		Shoes(new Color(0.16f, 0.12f, 0.09f), boots: true, heel: false);
		var glove = new Color(0.92f, 0.72f, 0.16f);
		Hands(glove, cuff: glove.Darkened(0.1f));
		// The bib, the pockets, the tool belt with a spray bottle.
		Strip("cloth", suit.Lightened(0.12f), [(1.05f, -0.09f, 0.09f), (1.35f, -0.085f, 0.085f)], 0.006f);
		Strip("cloth", suit.Darkened(0.2f), [(1.25f, -0.06f, -0.015f), (1.3f, -0.06f, -0.015f)], 0.009f);
		_m.Binder = Body.Trunk;
		Band(new Color(0.3f, 0.2f, 0.12f), 0.965f, 1.01f, 0.02f);
		_m.Binder = _ => Body.Rigid(Bone.Hips);
		var bx = -(_b.Wa + 0.05f);
		_m.Box("gloss", new Vector3(bx - 0.025f, 0.9f, 0.005f), new Vector3(bx + 0.025f, 1.05f, 0.055f), _accent, top: new Color(0.9f, 0.9f, 0.9f));
		_m.Box("cloth", new Vector3(_b.Wa - 0.01f, 0.88f, -0.07f), new Vector3(_b.Wa + 0.035f, 1.0f, 0.0f), new Color(0.75f, 0.2f, 0.2f)); // a rag
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Netops()
	{
		var hoodie = new[] { new Color(0.2f, 0.22f, 0.27f), new Color(0.38f, 0.14f, 0.18f), new Color(0.13f, 0.3f, 0.3f), new Color(0.42f, 0.36f, 0.25f), new Color(0.12f, 0.12f, 0.14f), new Color(0.27f, 0.27f, 0.44f) }[V];
		var cargo = new Color(0.16f, 0.17f, 0.15f);
		_stance = Stance.Pouch;
		Figure(hoodie, hoodie, cargo, cargo, rolled: false, tucked: false, skirtHem: 0, grow: 0.012f, hoodie: true);
		Shoes(new Color(0.86f, 0.86f, 0.84f), boots: false, heel: false);
		Hands(_skin, cuff: hoodie.Darkened(0.2f));
		Strip("cloth", hoodie.Darkened(0.18f), [(1.04f, -0.085f, 0.085f), (1.15f, -0.07f, 0.07f)], 0.006f); // the pouch
		Strip("cloth", new Color(0.9f, 0.9f, 0.88f), [(1.3f, 0.028f, 0.036f), (1.42f, 0.03f, 0.038f)], 0.007f); // drawstrings
		Strip("cloth", new Color(0.9f, 0.9f, 0.88f), [(1.3f, -0.036f, -0.028f), (1.42f, -0.038f, -0.03f)], 0.007f);
		Lanyard();
		var up = _l.Outfit % 2 == 1;
		Head(bare: !up && _l.Hair == 3);
		if (!up) Hair(_l.Hair);
		if (up) Hood(hoodie, hoodie.Darkened(0.5f), deep: false);
		else HoodDown(hoodie);
		Headset(up);
	}

	void Caterer()
	{
		var white = new Color(0.9f, 0.9f, 0.87f);
		var black = new Color(0.06f, 0.06f, 0.07f);
		_stance = Stance.Clasped;
		_skirt = true;
		Figure(white, white, black, black, rolled: false, tucked: false, skirtHem: 0);
		Shoes(new Color(0.03f, 0.03f, 0.03f), boots: false, heel: false, gloss: true);
		Hands(_skin);
		Collar(white, 0.056f, 1.5f);
		// Double-breasted: two columns of dark buttons; the long black waist apron.
		Buttons(new Color(0.15f, 0.15f, 0.17f), 1.1f, 1.38f, 3, 0.045f);
		_m.Binder = Body.Skirt(0.42f, 0.7f);
		_m.Loft("cloth",
		[
			new(new(0, 0.42f, 0.0f), _b.Hi + 0.05f, 0.16f, black),
			new(new(0, 0.75f, 0.0f), _b.Hi + 0.03f, 0.13f, black),
			new(new(0, 1.03f, 0.004f), _b.Wa + 0.025f, 0.112f, black),
		], 7, arc0: -1.25f, arc1: 1.25f, lining: black.Darkened(0.3f));
		_m.Binder = Body.Trunk;
		Band(black, 1.01f, 1.045f, 0.018f);
		Head(bare: _l.Hair == 3);
		Hair(_l.Hair);
	}

	void Agent()
	{
		// Ellis Harrow: the long dark coat, collar up, belted; shades; hair slicked back.
		var coat = new Color(0.075f, 0.08f, 0.1f);
		var under = new Color(0.04f, 0.04f, 0.05f);
		var trousers = new Color(0.055f, 0.055f, 0.065f);
		_stance = Stance.Pockets;
		_coat = true;
		Figure(coat, coat, trousers, trousers, rolled: false, tucked: false, skirtHem: 0, grow: 0.014f, coatHem: 0.3f);
		Shoes(new Color(0.03f, 0.03f, 0.035f), boots: false, heel: false, gloss: true);
		Hands(new Color(0.04f, 0.04f, 0.045f), glove: true);
		Strip("cloth", under, [(1.22f, -0.003f, 0.003f), (1.36f, -0.05f, 0.05f), (1.45f, -0.06f, 0.06f)], 0.004f);
		Lapels(coat.Lightened(0.1f), 1.2f, wide: true);
		PoppedCollar(coat);
		_m.Binder = Body.Trunk;
		Band(coat.Darkened(0.3f), 1.02f, 1.07f, 0.03f);
		Strip("gloss", new Color(0.5f, 0.48f, 0.42f), [(1.03f, -0.018f, 0.018f), (1.06f, -0.018f, 0.018f)], 0.036f); // buckle
		Head(eyes: false);
		Hair(-1);
		Shades();
	}

	void Shooter()
	{
		// The Nightjar: a gala guest in a dark overcoat, hood up, gloved, behind a white and gold bird.
		var coat = new Color(0.05f, 0.05f, 0.06f);
		_stance = Stance.Clasped;
		_coat = true;
		Figure(coat, coat, coat, coat, rolled: false, tucked: false, skirtHem: 0, grow: 0.012f, coatHem: 0.46f);
		Shoes(new Color(0.02f, 0.02f, 0.02f), boots: false, heel: false, gloss: true);
		Hands(new Color(0.03f, 0.03f, 0.035f), glove: true);
		Strip("cloth", new Color(0.92f, 0.92f, 0.9f), [(1.3f, -0.004f, 0.004f), (1.42f, -0.04f, 0.04f), (1.45f, -0.045f, 0.045f)], 0.004f);
		Lapels(coat.Lightened(0.08f), 1.28f);
		Head(face: false);
		Hood(coat, new Color(0.01f, 0.01f, 0.012f), deep: true);
		Mask();
	}

	// ================================================================== the figure

	static Color Mute(Color c, float sat)
	{
		var grey = (c.R + c.G + c.B) / 3;
		return new Color(grey + (c.R - grey) * sat, grey + (c.G - grey) * sat, grey + (c.B - grey) * sat);
	}

	Color Tights() => _skin.Lerp(new Color(0.08f, 0.07f, 0.08f), 0.55f);

	/**
	 * The trunk, legs and arms. `skirtHem` > 0 dresses the hips in a skirt to that height; `coatHem`
	 * > 0 hangs coat tails to that height; `jacket` drops the top's hem over the hips.
	 */
	void Figure(Color top, Color sleeve, Color bottom, Color legs, bool rolled, bool tucked, float skirtHem, float grow = 0,
		bool jacket = false, bool hoodie = false, float coatHem = 0)
	{
		var L = _b.Limb;
		var lx = LX;
		// Legs.
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = Body.Leg(s);
			var bare = skirtHem > 0;
			var low = bare ? legs : bottom.Darkened(0.06f);
			_m.Loft("cloth",
			[
				new(new(s * (lx + 0.006f), 0.1f, -0.004f), 0.05f * L, 0.053f * L, low),
				new(new(s * (lx + 0.004f), 0.5f, 0.008f), (bare ? 0.05f : 0.058f) * L, (bare ? 0.055f : 0.062f) * L, bare ? legs : bottom),
				new(new(s * (lx + 0.002f), 0.78f, 0.0f), 0.078f * L, 0.085f * L, bare ? legs : bottom),
				new(new(s * lx, 0.97f, 0.0f), 0.084f * L, 0.094f * L, bare ? legs : bottom),
			], 6, phase: MathF.PI / 6);
		}
		// Pelvis, in the bottom garment (a long coat hides it).
		_m.Binder = Body.Trunk;
		if (coatHem <= 0)
			_m.Loft("cloth",
			[
				new(new(0, 0.835f, 0.0f), 0.115f, 0.08f, bottom),
				new(new(0, 0.93f, 0.0f), _b.Hi * 1.04f, 0.106f, bottom),
				new(new(0, 1.03f, 0.003f + _b.Belly), _b.Wa * 1.06f + _b.Belly * 0.5f, 0.1f + _b.Belly, bottom),
			], 6, phase: MathF.PI / 6);
		if (skirtHem > 0)
		{
			_m.Binder = Body.Skirt(skirtHem);
			_m.Loft("cloth",
			[
				new(new(0, skirtHem, 0.006f), _b.Hi + 0.035f, 0.135f, bottom.Darkened(0.08f)),
				new(new(0, 0.78f, 0.004f), _b.Hi + 0.025f, 0.125f, bottom),
				new(new(0, 0.93f, 0.0f), _b.Hi + 0.008f, 0.108f, bottom),
				new(new(0, 1.05f, 0.003f), _b.Wa * 1.03f + 0.006f, 0.1f, bottom),
			], 8, phase: Eighth, capBottom: false);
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
			new(new(0, hemY, 0.002f), hemRx + g, hemRz + g + _b.Belly, top.Darkened(0.06f)),
			new(new(0, 1.08f, 0.004f + _b.Belly), _b.Wa + g + _b.Belly * 0.5f, 0.096f + g + _b.Belly, top),
			new(new(0, 1.24f, chestZ), _b.Ch + g, chestRz, top),
			new(new(0, 1.365f, -0.006f), _b.Sh + g, 0.104f + g, top.Lightened(0.03f)),
			new(new(0, 1.448f, -0.014f), 0.118f + g, 0.08f + g, top.Lightened(0.05f)),
		];
		_m.Loft("cloth", _trunk, 8, phase: Eighth, capTop: true);
		if (coatHem > 0) CoatTails(top, coatHem, g);
		// Neck.
		_m.Binder = p => p.Y < 1.44f ? Body.Rigid(Bone.Chest) : p.Y < 1.5f ? new Bind((int)Bone.Chest, (int)Bone.Neck, (p.Y - 1.44f) / 0.06f) : new Bind((int)Bone.Neck, (int)Bone.Head, Math.Clamp((p.Y - 1.5f) / 0.05f, 0f, 1f));
		_m.Loft("skin", [new(new(0, 1.42f, -0.014f), 0.05f, 0.048f, _skin.Darkened(0.18f)), new(new(0, 1.565f, -0.008f), 0.044f, 0.044f, _skin.Darkened(0.1f))], 6, phase: MathF.PI / 6);
		// Arms.
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = Body.Arm(s);
			var ax = AX;
			Vector3 C(float y)
			{
				var t = Math.Clamp((1.405f - y) / 0.28f, 0f, 1f);
				var u = Math.Clamp((1.125f - y) / 0.245f, 0f, 1f);
				var x = y > 1.125f ? ax + 0.014f * t : ax + 0.014f + 0.008f * u;
				var z = y > 1.125f ? -0.012f - 0.006f * t : -0.018f + 0.014f * u;
				return new Vector3(s * x, y, z);
			}
			var w = (jacket ? 0.006f : 0f) + g * 0.6f;
			var cuffY = rolled ? 1.09f : 0.895f;
			var sl = new System.Collections.Generic.List<Ring>
			{
				new(C(cuffY), (rolled ? 0.05f : 0.042f) * L + w, (rolled ? 0.052f : 0.044f) * L + w, rolled ? sleeve.Lightened(0.1f) : sleeve.Darkened(0.05f)),
			};
			sl.Add(new(C(1.125f), 0.046f * L + w, 0.048f * L + w, sleeve));
			sl.Add(new(C(1.36f), 0.06f * L + w, 0.062f * L + w, sleeve.Lightened(0.03f)));
			sl.Add(new(C(1.445f) + new Vector3(-s * 0.01f, 0, 0), 0.045f * L + w, 0.048f * L + w, sleeve.Lightened(0.05f)));
			_m.Loft("cloth", sl, 6, phase: MathF.PI / 6, capTop: true);
			if (rolled)
				_m.Loft("skin", [new(C(0.9f), 0.038f * L, 0.04f * L, _skin), new(C(1.1f), 0.042f * L, 0.044f * L, _skin)], 6, phase: MathF.PI / 6);
		}
	}

	/** Coat tails from the waist to `hem`, open at the front, lined; each quarter swings on its own bone. */
	void CoatTails(Color coat, float hem, float g)
	{
		_m.Binder = Body.Coat(hem);
		var flare = (1.02f - hem) * 0.05f;
		var lining = new Color(0.03f, 0.08f, 0.09f);
		_m.Loft("cloth",
		[
			new(new(0, hem, -0.014f), _b.Hi + 0.03f + flare, 0.135f + flare * 0.6f, coat.Darkened(0.12f)),
			new(new(0, 0.93f, 0.0f), _b.Hi + 0.022f + g, 0.118f + g, coat),
			new(new(0, 1.06f, 0.004f + _b.Belly), _b.Wa + g + 0.012f, 0.104f + g, coat),
		], 7, arc0: 0.3f, arc1: Mathf.Tau - 0.3f, lining: lining);
	}

	/** Shoes or boots: a wedge from heel to toe, slightly big, with a darker sole. */
	void Shoes(Color c, bool boots, bool heel, bool gloss = false)
	{
		var mat = gloss ? "gloss" : "cloth";
		c = c.Darkened(0.35f);
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.FootL : Bone.FootR);
			var x = s * (LX + 0.006f);
			var lift = heel ? 0.035f : 0f;
			_m.Hexa(mat, c,
			[
				new(x - 0.046f, lift, -0.068f), new(x + 0.046f, lift, -0.068f), new(x + 0.05f, 0, 0.185f), new(x - 0.05f, 0, 0.185f),
				new(x - 0.044f, 0.1f, -0.062f), new(x + 0.044f, 0.1f, -0.062f), new(x + 0.042f, 0.058f, 0.17f), new(x - 0.042f, 0.058f, 0.17f),
			], c);
			if (boots)
				_m.Loft(mat, [new(new(x, 0.08f, -0.012f), 0.056f, 0.06f, c), new(new(x, 0.19f, -0.01f), 0.058f, 0.062f, c.Lightened(0.05f))], 6, phase: MathF.PI / 6);
		}
	}

	/** Hands: chunky mitts, a touch big so they read; gloves are glossy. */
	void Hands(Color c, Color? cuff = null, bool glove = false)
	{
		var L = _b.Limb;
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.HandL : Bone.HandR);
			var hx = s * (AX + 0.024f);
			var mat = glove ? "gloss" : c == _skin ? "skin" : "cloth";
			_m.Hexa(mat, c,
			[
				new(hx - 0.017f * L, 0.772f, -0.024f), new(hx + 0.017f * L, 0.772f, -0.024f), new(hx + 0.017f * L, 0.772f, 0.036f), new(hx - 0.017f * L, 0.772f, 0.036f),
				new(hx - 0.023f * L, 0.905f, -0.036f), new(hx + 0.023f * L, 0.905f, -0.036f), new(hx + 0.023f * L, 0.905f, 0.036f), new(hx - 0.023f * L, 0.905f, 0.036f),
			], c.Lightened(0.08f));
			if (cuff is { } k) _m.Loft("cloth", [new(new(hx, 0.88f, -0.004f), 0.03f, 0.044f, k), new(new(hx, 0.925f, -0.006f), 0.032f, 0.046f, k)], 5);
		}
	}

	/** White shirt cuffs peeking out of jacket sleeves. */
	void Cuffs(Color c)
	{
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Binder = _ => Body.Rigid(s > 0 ? Bone.ForeL : Bone.ForeR);
			var hx = s * (AX + 0.022f);
			_m.Loft("cloth", [new(new(hx, 0.885f, -0.006f), 0.038f, 0.04f, c), new(new(hx, 0.905f, -0.006f), 0.039f, 0.041f, c)], 6);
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

	/** The head: a rounded eight-sided loft with a nose ridge, two dark eyes, brows, a mouth, ears. */
	void Head(bool face = true, bool eyes = true, bool bare = false)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var rings = new Ring[bare ? HeadRings.Length : HeadRings.Length - 1];
		for (var i = 0; i < rings.Length; i++)
			rings[i] = HeadRings[i] with { Col = i == rings.Length - 1 ? _skin.Lightened(0.06f) : i == 0 ? _skin.Darkened(0.08f) : _skin };
		_m.Loft("skin", rings, 8, capTop: true);
		var ear = _skin.Darkened(0.1f);
		foreach (var s in new[] { 1f, -1f })
			_m.Poly("skin", ear, new Vector3(s, 0, 0.2f), new Vector3(s * 0.106f, 1.598f, -0.024f), new Vector3(s * 0.108f, 1.598f, 0.012f), new Vector3(s * 0.108f, 1.664f, 0.014f), new Vector3(s * 0.106f, 1.664f, -0.026f));
		if (!face) return;
		var cheek = HeadRings[2];
		var brow = HeadRings[3];
		var brows = _l.Hair == 3 ? _skin.Darkened(0.35f) : _hair.Darkened(0.35f);
		if (eyes)
			foreach (var s in new[] { 1f, -1f })
			{
				Decal("skin", Ink, cheek, brow, s * 0.36f, 0.34f, 0.032f, 0.044f, 8, 0);
				Decal("skin", brows, cheek, brow, s * 0.38f, 0.86f, 0.042f, 0.016f, 8, 0, 0.004f);
			}
		// The nose: a small wedge on the ridge that catches the light from above.
		var jaw = HeadRings[1];
		var zb = BodyMesh.OnLoft(jaw, cheek, 0.62f, 0, 8, 0).Z;
		var zt = BodyMesh.OnLoft(cheek, brow, 0.3f, 0, 8, 0).Z;
		var bl = new Vector3(-0.016f, 1.6f, zb - 0.004f);
		var br = new Vector3(0.016f, 1.6f, zb - 0.004f);
		var top = new Vector3(0, 1.645f, zt);
		var tip = new Vector3(0, 1.603f, zb + 0.024f);
		var nose = _skin.Lightened(0.04f);
		_m.Poly("skin", nose, new Vector3(1, 0.3f, 1), br, top, tip);
		_m.Poly("skin", nose, new Vector3(-1, 0.3f, 1), bl, tip, top);
		_m.Poly("skin", _skin.Darkened(0.25f), new Vector3(0, -1, 0.3f), bl, br, tip);
		// The mouth: a darker line.
		var zm = BodyMesh.OnLoft(jaw, cheek, 0.12f, 0, 8, 0).Z;
		var lip = _skin.Darkened(0.32f).Lerp(new Color(0.45f, 0.12f, 0.12f), 0.2f);
		_m.Poly("skin", lip, Vector3.Back, new Vector3(-0.02f, 1.563f, zm + 0.003f), new Vector3(0.02f, 1.563f, zm + 0.003f), new Vector3(0.02f, 1.574f, zm + 0.004f), new Vector3(-0.02f, 1.574f, zm + 0.004f));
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
	 * Hair, with volume: 0 short crop, 1 long, 2 bun, 3 bald, 4 high-top fade, 5 curls; -1 is the
	 * agent's slicked-back hair with a low knot. `under` keeps it under a cap or hood.
	 */
	void Hair(int style, bool under = false)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var h = _hair;
		var sheen = h.Lightened(0.14f);
		void Scalp(float o, float back, Color c, string mat = "hair", float front = 0.1f, float lift = 0, bool low = false)
		{
			if (low)
			{
				_m.Loft(mat, [new(new(0, 1.625f, -0.006f), 0.101f + o, 0.112f + o, c.Darkened(0.08f), front, back, 0.6f), new(new(0, 1.72f, -0.008f), 0.103f + o, 0.115f + o, c, lift)], 8);
				return;
			}
			_m.Loft(mat,
			[
				new(new(0, 1.625f, -0.006f), 0.101f + o, 0.112f + o, c.Darkened(0.08f), front, back, 0.6f),
				new(new(0, 1.715f, -0.008f), 0.104f + o, 0.116f + o, c, lift),
				new(new(0, 1.77f + o * 0.6f, -0.014f), 0.088f + o, 0.101f + o, c.Lightened(0.06f), lift * 0.5f),
				new(new(0, 1.802f + o, -0.018f), 0.045f + o * 0.5f, 0.055f + o * 0.5f, sheen),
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
			case 0: // short crop
				Scalp(0.014f, -0.035f, h, lift: 0.02f, low: under);
				NapeZ = -0.1f;
				break;
			case 1: // long and straight; to the shoulders on a softer frame, the collar otherwise
				Scalp(0.016f, -0.02f, h, front: 0.07f);
				var end = _b.Soft ? 1.43f : 1.49f;
				_m.Loft("hair",
				[
					new(new(0, end, -0.04f), 0.122f, 0.11f, h.Darkened(0.1f), 0.42f),
					new(new(0, 1.585f, -0.022f), 0.124f, 0.128f, h, 0.05f),
					new(new(0, 1.7f, -0.01f), 0.118f, 0.13f, h),
				], 7, arc0: 0.95f, arc1: Mathf.Tau - 0.95f, lining: h.Darkened(0.45f));
				NapeY = 1.56f;
				NapeZ = -0.16f;
				break;
			case 2: // bun
				Scalp(0.009f, -0.03f, h, low: under);
				var by = under ? 1.66f : 1.735f;
				_m.Loft("hair",
				[
					new(new(0, by - 0.04f, -0.128f), 0.03f, 0.026f, h.Darkened(0.1f)),
					new(new(0, by - 0.005f, -0.142f), 0.057f, 0.051f, h),
					new(new(0, by + 0.045f, -0.134f), 0.034f, 0.03f, sheen),
				], 6, capTop: true);
				NapeZ = -0.09f;
				break;
			case 3: // bald: the head's own sheen does the work
				NapeZ = -0.075f;
				break;
			case 4: // high-top fade: tight dark sides, a tall flat top
				Scalp(0.006f, -0.03f, h.Darkened(0.45f));
				if (!under)
					_m.Loft("hair",
					[
						new(new(0, 1.7f, -0.008f), 0.098f, 0.11f, h.Darkened(0.06f), 0.012f),
						new(new(0, 1.79f, -0.004f), 0.108f, 0.12f, h),
						new(new(0, 1.855f, 0.002f), 0.106f, 0.118f, sheen),
					], 8, smooth: false, phase: Eighth, capTop: true);
				NapeZ = -0.085f;
				break;
			default: // curls: a big rounded, lumpy mass
				if (under) { Scalp(0.012f, -0.035f, h, low: true); NapeZ = -0.1f; break; }
				_m.Loft("hair",
				[
					new(new(0, 1.575f, -0.045f), 0.104f, 0.1f, h.Darkened(0.15f), 0.135f),
					new(new(0, 1.65f, -0.022f), 0.138f, 0.142f, h.Darkened(0.05f), 0.07f),
					new(new(0, 1.745f, -0.014f), 0.148f, 0.152f, h),
					new(new(0, 1.825f, -0.014f), 0.122f, 0.13f, sheen),
					new(new(0, 1.872f, -0.016f), 0.05f, 0.056f, sheen),
				], 8, capTop: true, jitter: 0.1f);
				NapeY = 1.56f;
				NapeZ = -0.15f;
				break;
		}
	}

	/** The LSS peaked cap: a band, a flat crown, a glossy peak and a small gold badge. */
	void Cap(Color band)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var crown = new Color(0.08f, 0.1f, 0.19f);
		_m.Loft("cloth", [new(new(0, 1.695f, -0.006f), 0.113f, 0.124f, band, 0.016f, -0.02f), new(new(0, 1.735f, -0.006f), 0.115f, 0.126f, band, 0.016f, -0.02f)], 8);
		_m.Loft("cloth", [new(new(0, 1.735f, -0.006f), 0.115f, 0.126f, crown, 0.016f, -0.02f), new(new(0, 1.815f, 0.004f), 0.128f, 0.14f, crown.Lightened(0.06f), 0.014f)], 8, capTop: true);
		_m.Hexa("gloss", new Color(0.02f, 0.02f, 0.03f),
		[
			new(-0.092f, 1.698f, 0.105f), new(0.092f, 1.698f, 0.105f), new(0.072f, 1.69f, 0.168f), new(-0.072f, 1.69f, 0.168f),
			new(-0.092f, 1.71f, 0.105f), new(0.092f, 1.71f, 0.105f), new(0.072f, 1.7f, 0.168f), new(-0.072f, 1.7f, 0.168f),
		]);
		_m.Poly("gloss", new Color(0.9f, 0.72f, 0.3f), new Vector3(0, 0.2f, 1), new(-0.015f, 1.755f, 0.126f), new(0.015f, 1.755f, 0.126f), new(0.015f, 1.785f, 0.133f), new(-0.015f, 1.785f, 0.133f));
		NapeZ = Math.Min(NapeZ, -0.1f);
	}

	/** A hood up: open at the face, lined dark; the shooter's is deeper with a peak. */
	void Hood(Color c, Color lining, bool deep)
	{
		_m.Binder = p => p.Y < 1.5f ? new Bind((int)Bone.Chest, (int)Bone.Head, Math.Clamp((p.Y - 1.42f) / 0.08f, 0f, 1f)) : Body.Rigid(Bone.Head);
		var k = deep ? 1.06f : 1f;
		var f = deep ? 0.008f : 0f;
		_m.Loft("cloth",
		[
			new(new(0, 1.45f, -0.04f), 0.15f * k, 0.13f * k, c.Darkened(0.1f)),
			new(new(0, 1.58f, -0.022f + f), 0.132f * k, 0.142f * k, c),
			new(new(0, 1.7f, -0.012f + f), 0.13f * k, 0.142f * k, c.Lightened(0.03f), 0.035f, 0, 1),
		], 7, arc0: deep ? 0.72f : 0.82f, arc1: Mathf.Tau - (deep ? 0.72f : 0.82f), lining: lining);
		_m.Loft("cloth",
		[
			new(new(0, 1.7f, -0.012f + f), 0.13f * k, 0.142f * k, c.Lightened(0.03f), 0.035f, 0, 1),
			new(new(0, 1.79f, -0.026f), 0.106f * k, 0.118f * k, c.Lightened(0.06f), 0.012f),
			new(new(0, deep ? 1.86f : 1.845f, -0.04f), 0.035f, 0.045f, c.Lightened(0.08f)),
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
			new(new(0, 1.39f, -0.06f), 0.14f, 0.1f, c.Darkened(0.12f)),
			new(new(0, 1.47f, -0.07f), 0.13f, 0.1f, c),
			new(new(0, 1.5f, -0.09f), 0.1f, 0.075f, c.Lightened(0.06f)),
		], 8, arc0: 1.7f, arc1: Mathf.Tau - 1.7f, capTop: false, lining: c.Darkened(0.4f));
	}

	/** Netops' headset: a band over the top, cans on the ears, a boom mic with a live green light. */
	void Headset(bool overHood)
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var o = overHood ? 0.03f : 0.008f;
		var dark = new Color(0.08f, 0.08f, 0.09f);
		_m.Box("gloss", new Vector3(-0.1f - o, 1.806f + o, -0.03f), new Vector3(0.1f + o, 1.83f + o, -0.004f), dark);
		foreach (var s in new[] { 1f, -1f })
		{
			_m.Hexa("gloss", dark,
			[
				new(s * (0.112f + o), 1.65f, -0.03f), new(s * (0.122f + o), 1.65f, -0.03f), new(s * (0.122f + o), 1.65f, -0.004f), new(s * (0.112f + o), 1.65f, -0.004f),
				new(s * (0.092f + o), 1.82f + o, -0.03f), new(s * (0.106f + o), 1.82f + o, -0.03f), new(s * (0.106f + o), 1.82f + o, -0.004f), new(s * (0.092f + o), 1.82f + o, -0.004f),
			]);
			_m.Box("gloss", new Vector3(s > 0 ? 0.108f + o : -0.15f - o, 1.585f, -0.045f), new Vector3(s > 0 ? 0.15f + o : -0.108f - o, 1.67f, 0.03f), _accent.Darkened(0.35f));
		}
		var m0 = new Vector3(0.13f + o, 1.6f, 0.02f);
		var m1 = new Vector3(0.05f, 1.565f, 0.125f);
		_m.Hexa("gloss", dark,
		[
			m0 + new Vector3(0, -0.008f, -0.006f), m0 + new Vector3(0, -0.008f, 0.006f), m1 + new Vector3(0, -0.008f, 0.006f), m1 + new Vector3(0, -0.008f, -0.006f),
			m0 + new Vector3(0, 0.008f, -0.006f), m0 + new Vector3(0, 0.008f, 0.006f), m1 + new Vector3(0, 0.008f, 0.006f), m1 + new Vector3(0, 0.008f, -0.006f),
		]);
		_m.Poly("emit", new Color(0.3f, 1f, 0.45f), new Vector3(0, 0.5f, 1), m1 + new Vector3(-0.018f, -0.01f, 0.008f), m1 + new Vector3(0.006f, -0.01f, 0.008f), m1 + new Vector3(0.006f, 0.012f, 0.008f), m1 + new Vector3(-0.018f, 0.012f, 0.008f));
	}

	/** Ellis's mirrored shades: a glossy black wrap with a sharp cold glint along the top. */
	void Shades()
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var lens = new Color(0.02f, 0.025f, 0.035f);
		_m.Loft("gloss",
		[
			new(new(0, 1.628f, -0.002f), 0.107f, 0.122f, lens),
			new(new(0, 1.672f, -0.004f), 0.108f, 0.123f, lens.Lightened(0.06f)),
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

	/** The Nightjar's mask: a white porcelain face with a short beak, dark eyes and gold sweeps. */
	void Mask()
	{
		_m.Binder = _ => Body.Rigid(Bone.Head);
		var white = new Color(0.94f, 0.92f, 0.86f);
		var gold = Accents[2];
		Ring[] r =
		[
			new(new(0, 1.565f, 0.004f), 0.098f, 0.12f, white.Darkened(0.06f)),
			new(new(0, 1.64f, 0.0f), 0.11f, 0.131f, white),
			new(new(0, 1.725f, -0.006f), 0.106f, 0.127f, white),
		];
		_m.Loft("pale", r, 8, arc0: -1.3f, arc1: 1.3f);
		foreach (var s in new[] { 1f, -1f })
		{
			var c = BodyMesh.At(r[1], s * 0.42f) + new Vector3(0, 0.016f, 0);
			var n = new Vector3(MathF.Sin(s * 0.42f), 0, MathF.Cos(s * 0.42f));
			var t = new Vector3(n.Z, 0, -n.X);
			c += n * 0.004f;
			_m.Poly("skin", Ink, n, c - t * 0.026f, c + t * 0.022f - new Vector3(0, 0.006f, 0), c + t * 0.026f + new Vector3(0, 0.014f, 0), c - t * 0.018f + new Vector3(0, 0.018f, 0));
			// Gold feather sweeps from the temples, up and back.
			var a = BodyMesh.At(r[2], s * 1.05f);
			var b = BodyMesh.At(r[1], s * 1.2f);
			var tipA = new Vector3(s * 0.17f, 1.82f, -0.07f);
			_m.Poly("pale", gold, new Vector3(s, 0.4f, 0.3f), a, b, tipA);
			_m.Poly("pale", gold.Darkened(0.3f), new Vector3(-s, -0.4f, -0.3f), a, b, tipA);
		}
		// The beak.
		var bl = new Vector3(-0.02f, 1.6f, 0.13f);
		var br = new Vector3(0.02f, 1.6f, 0.13f);
		var bt = new Vector3(0, 1.645f, 0.13f);
		var tip = new Vector3(0, 1.585f, 0.19f);
		_m.Poly("pale", gold.Lightened(0.2f), new Vector3(1, 0.4f, 1), br, bt, tip);
		_m.Poly("pale", gold.Lightened(0.2f), new Vector3(-1, 0.4f, 1), bl, tip, bt);
		_m.Poly("pale", gold.Darkened(0.2f), new Vector3(0, -1, 0.2f), bl, br, tip);
	}

	// ================================================================== garment details

	/** The front surface of the trunk at (x, y): for laying strips flush. */
	float FrontZ(float x, float y)
	{
		var r = _trunk;
		var i = 0;
		while (i < r.Length - 2 && y > r[i + 1].C.Y) i++;
		var t = Math.Clamp((y - r[i].C.Y) / (r[i + 1].C.Y - r[i].C.Y), 0f, 1f);
		return Mathf.Lerp(RingZ(r[i], x), RingZ(r[i + 1], x), t);
	}

	static float RingZ(in Ring ring, float x)
	{
		const int seg = 8;
		var best = ring.C.Z;
		for (var j = 0; j < seg; j++)
		{
			var a0 = Eighth + Mathf.Tau * j / seg;
			var a1 = Eighth + Mathf.Tau * (j + 1) / seg;
			var p0 = BodyMesh.At(ring, a0);
			var p1 = BodyMesh.At(ring, a1);
			if (MathF.Cos((a0 + a1) / 2) <= 0) continue;
			var lo = MathF.Min(p0.X, p1.X);
			var hi = MathF.Max(p0.X, p1.X);
			if (x < lo || x > hi || hi - lo < 1e-6f) continue;
			var u = (x - p0.X) / (p1.X - p0.X);
			return Mathf.Lerp(p0.Z, p1.Z, u);
		}
		return best;
	}

	/** A strip on the trunk's front, row by row: (height, left x, right x). */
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

	/** Lapels: two raised flaps along the V, so the post pass gives them a lit edge. */
	void Lapels(Color c, float bottom, bool wide = false)
	{
		var w = wide ? 0.05f : 0.032f;
		foreach (var s in new[] { 1f, -1f })
		{
			(float, float, float)[] rows = s > 0
				? [(bottom, 0.004f, 0.012f), (1.3f, 0.036f, 0.036f + w), (1.4f, 0.052f, 0.06f + w * 0.8f), (1.45f, 0.056f, 0.075f)]
				: [(bottom, -0.012f, -0.004f), (1.3f, -0.036f - w, -0.036f), (1.4f, -0.06f - w * 0.8f, -0.052f), (1.45f, -0.075f, -0.056f)];
			Strip("cloth", c, rows, 0.009f);
		}
	}

	/** A vertical row (or two) of buttons down the front. */
	void Buttons(Color c, float y0, float y1, int n, float apart, float at = 0)
	{
		for (var i = 0; i < n; i++)
		{
			var y = n == 1 ? y0 : Mathf.Lerp(y0, y1, i / (float)(n - 1));
			foreach (var x in apart > 0 ? new[] { at - apart / 2, at + apart / 2 } : new[] { at })
				Strip("cloth", c, [(y - 0.008f, x - 0.008f, x + 0.008f), (y + 0.008f, x - 0.008f, x + 0.008f)], 0.007f);
		}
	}

	/** A band around the waist (belts). */
	void Band(Color c, float y0, float y1, float grow)
	{
		var lo = FindTrunk(y0);
		var hi = FindTrunk(y1);
		_m.Loft("gloss", [new(new(0, y0, lo.C.Z), lo.Rx + grow, lo.Rz + grow, c), new(new(0, y1, hi.C.Z), hi.Rx + grow, hi.Rz + grow, c.Lightened(0.06f))], 8, phase: Eighth);
	}

	Ring FindTrunk(float y)
	{
		var r = _trunk;
		var i = 0;
		while (i < r.Length - 2 && y > r[i + 1].C.Y) i++;
		var t = Math.Clamp((y - r[i].C.Y) / (r[i + 1].C.Y - r[i].C.Y), 0f, 1f);
		return new Ring(r[i].C.Lerp(r[i + 1].C, t), Mathf.Lerp(r[i].Rx, r[i + 1].Rx, t), Mathf.Lerp(r[i].Rz, r[i + 1].Rz, t), default);
	}

	/** A close collar around the neck (roll necks, mandarin collars, uniform collars). */
	void Collar(Color c, float r, float top)
	{
		_m.Binder = p => p.Y < 1.47f ? Body.Rigid(Bone.Chest) : new Bind((int)Bone.Chest, (int)Bone.Neck, 0.6f);
		_m.Loft("cloth", [new(new(0, 1.43f, -0.014f), r + 0.012f, r + 0.008f, c), new(new(0, top, -0.01f), r, r - 0.002f, c.Lightened(0.06f))], 8, capTop: false);
	}

	/** Ellis's collar, turned up and flared: the noir silhouette. */
	void PoppedCollar(Color c)
	{
		_m.Binder = p => p.Y < 1.47f ? Body.Rigid(Bone.Chest) : new Bind((int)Bone.Chest, (int)Bone.Neck, 0.5f);
		_m.Loft("cloth",
		[
			new(new(0, 1.425f, -0.02f), 0.115f, 0.092f, c),
			new(new(0, 1.6f, -0.03f), 0.112f, 0.098f, c.Lightened(0.1f), -0.08f),
		], 7, arc0: 0.62f, arc1: Mathf.Tau - 0.62f, lining: c.Darkened(0.4f));
	}

	/** A staff lanyard and badge. */
	void Lanyard()
	{
		var strap = _accent.Darkened(0.2f);
		Strip("cloth", strap, [(1.2f, 0.022f, 0.032f), (1.43f, 0.045f, 0.055f)], 0.007f);
		Strip("cloth", strap, [(1.2f, -0.032f, -0.022f), (1.43f, -0.055f, -0.045f)], 0.007f);
		Strip("cloth", new Color(0.93f, 0.93f, 0.95f), [(1.13f, -0.026f, 0.026f), (1.2f, -0.026f, 0.026f)], 0.01f);
	}
}
