using System;
using Godot;

namespace Ghostline.Look;

/**
 * Every prop on Floor 99, modelled in code from blocks. Local space: origin at the footprint's
 * north-west corner, x east, z south, y up, in metres. Material keys: "solid", "gloss", "metal",
 * "screen", "emit", "glass", "blink".
 */
public static class Props3D
{
	public static readonly Color Steel = new(0.34f, 0.37f, 0.42f);
	public static readonly Color DarkSteel = new(0.13f, 0.14f, 0.17f);
	public static readonly Color Walnut = new(0.24f, 0.14f, 0.09f);
	public static readonly Color Laminate = new(0.32f, 0.34f, 0.38f);
	public static readonly Color Beige = new(0.7f, 0.66f, 0.56f);
	public static readonly Color Leather = new(0.1f, 0.11f, 0.14f);
	public static readonly Color Porcelain = new(0.85f, 0.88f, 0.9f);
	public static readonly Color Leaf = new(0.12f, 0.32f, 0.2f);

	public static void Build(MeshBuilder m, string id, float w, float d, int seed)
	{
		var rnd = new Random(seed);
		switch (id)
		{
			case "desk":
				Legs(m, w, d, 0.72f, DarkSteel);
				m.Box("solid", new(0.02f, 0.7f, 0.05f), new(w - 0.02f, 0.76f, d - 0.05f), Laminate);
				m.Box("solid", new(0.1f, 0.76f, 0.1f), new(0.55f, 0.79f, 0.45f), new Color(0.9f, 0.9f, 0.85f)); // papers
				Monitor(m, new Vector3(w * 0.62f, 0.76f, 0.18f), seed);
				m.Box("solid", new(w * 0.45f, 0.76f, d - 0.42f), new(w * 0.8f, 0.79f, d - 0.25f), DarkSteel); // keyboard
				break;
			case "desk_exec":
				m.Box("solid", new(0.0f, 0.0f, 0.1f), new(w, 0.74f, d - 0.15f), Walnut.Darkened(0.2f));
				m.Box("gloss", new(-0.05f, 0.74f, 0.0f), new(w + 0.05f, 0.8f, d), Walnut);
				m.Box("solid", new(0.25f, 0.8f, 0.25f), new(w - 0.6f, 0.81f, d - 0.25f), new Color(0.12f, 0.25f, 0.18f)); // leather blotter
				m.Box("solid", new(w - 0.45f, 0.8f, 0.2f), new(w - 0.25f, 1.15f, 0.4f), new Color(0.75f, 0.6f, 0.3f)); // lamp stem
				m.Box("emit", new(w - 0.55f, 1.12f, 0.12f), new(w - 0.15f, 1.18f, 0.48f), new Color(1f, 0.8f, 0.5f));
				break;
			case "office_chair":
				m.Box("solid", new(0.3f, 0.42f, 0.3f), new(0.7f, 0.5f, 0.7f), Leather);
				m.Box("solid", new(0.3f, 0.5f, 0.62f), new(0.7f, 1.0f, 0.7f), Leather);
				break;
			case "terminal":
				m.Box("solid", new(0.08f, 0f, 0.1f), new(0.92f, 0.72f, 0.9f), DarkSteel); // pedestal
				Monitor(m, new Vector3(0.5f, 0.72f, 0.3f), seed, big: true);
				break;
			case "server_rack":
				m.Box("solid", new(0.06f, 0f, 0.05f), new(0.94f, 2.05f, 0.95f), new Color(0.05f, 0.055f, 0.07f));
				for (var i = 0; i < 9; i++)
				{
					var y = 0.25f + i * 0.2f;
					m.Box("solid", new(0.12f, y, 0.95f), new(0.88f, y + 0.15f, 0.97f), new Color(0.1f, 0.11f, 0.14f));
					var led = rnd.Next(3) switch { 0 => new Color(0.2f, 1f, 0.5f), 1 => new Color(0.3f, 0.7f, 1f), _ => new Color(1f, 0.6f, 0.2f) };
					m.Box(rnd.Next(2) == 0 ? "blink" : "emit", new(0.16f + rnd.NextSingle() * 0.4f, y + 0.05f, 0.97f), new(0.24f + rnd.NextSingle() * 0.4f, y + 0.09f, 0.98f), led);
				}
				break;
			case "plant":
				m.Cylinder("solid", new(0.5f, 0, 0.5f), 0.24f, 0.2f, 0.45f, 8, new Color(0.3f, 0.29f, 0.3f));
				for (var i = 0; i < 7; i++)
				{
					var a = i * 0.9f + seed;
					var r = 0.08f + (i % 3) * 0.08f;
					var c = new Vector3(0.5f + MathF.Cos(a) * r, 0.45f, 0.5f + MathF.Sin(a) * r);
					m.Cylinder("solid", c, 0.13f, 0.0f, 0.55f + (i % 4) * 0.22f, 5, Leaf.Lightened((i % 3) * 0.08f), cap: false);
				}
				break;
			case "sofa":
				m.Box("solid", new(0.05f, 0.15f, 0.25f), new(w - 0.05f, 0.45f, d - 0.05f), Leather.Lightened(0.05f));
				m.Box("solid", new(0.05f, 0.15f, 0.05f), new(w - 0.05f, 0.85f, 0.3f), Leather);
				m.Box("solid", new(0.0f, 0.15f, 0.05f), new(0.15f, 0.62f, d - 0.05f), Leather);
				m.Box("solid", new(w - 0.15f, 0.15f, 0.05f), new(w, 0.62f, d - 0.05f), Leather);
				break;
			case "armchair":
				m.Box("solid", new(0.1f, 0.15f, 0.3f), new(0.9f, 0.45f, 0.9f), new Color(0.15f, 0.22f, 0.26f));
				m.Box("solid", new(0.1f, 0.15f, 0.1f), new(0.9f, 0.9f, 0.32f), new Color(0.12f, 0.18f, 0.22f));
				break;
			case "coffee_table":
				m.Box("solid", new(0.1f, 0f, 0.1f), new(0.9f, 0.38f, 0.9f), Walnut);
				m.Box("solid", new(0.3f, 0.38f, 0.35f), new(0.45f, 0.5f, 0.5f), Porcelain); // a mug
				break;
			case "vending_machine":
				m.Box("solid", new(0.05f, 0f, 0.1f), new(0.95f, 1.9f, 0.95f), new Color(0.5f, 0.08f, 0.14f));
				m.Box("emit", new(0.12f, 0.6f, 0.95f), new(0.65f, 1.75f, 0.97f), new Color(0.6f, 0.9f, 1f));
				m.Box("emit", new(0.7f, 1.2f, 0.95f), new(0.85f, 1.5f, 0.97f), new Color(1f, 0.4f, 0.5f));
				break;
			case "coffee_machine":
				m.Box("solid", new(0.1f, 0f, 0.1f), new(0.9f, 0.85f, 0.9f), DarkSteel);
				m.Box("metal", new(0.2f, 0.85f, 0.25f), new(0.8f, 1.35f, 0.85f), Steel);
				m.Box("blink", new(0.6f, 1.2f, 0.85f), new(0.68f, 1.26f, 0.87f), new Color(1f, 0.2f, 0.1f));
				break;
			case "water_cooler":
				m.Box("solid", new(0.25f, 0f, 0.25f), new(0.75f, 1.0f, 0.75f), Porcelain);
				m.Cylinder("glass", new(0.5f, 1.0f, 0.5f), 0.18f, 0.16f, 0.45f, 8, new Color(0.4f, 0.7f, 1f));
				break;
			case "reception_desk":
				m.Box("solid", new(0.0f, 0f, 0.15f), new(w, 1.0f, d), new Color(0.14f, 0.15f, 0.18f));
				m.Box("gloss", new(-0.05f, 1.0f, 0.1f), new(w + 0.05f, 1.08f, d + 0.05f), new Color(0.88f, 0.9f, 0.92f));
				m.Box("emit", new(0.05f, 0.08f, d + 0.0f), new(w - 0.05f, 0.12f, d + 0.02f), new Color(0.3f, 0.9f, 1f));
				m.Box("solid", new(0.0f, 0.72f, 0.0f), new(w, 0.78f, 0.35f), Walnut);
				Monitor(m, new Vector3(w * 0.3f, 0.78f, 0.15f), seed);
				break;
			case "meeting_table":
				m.Box("solid", new(w / 2 - 0.25f, 0f, d / 2 - 0.25f), new(w / 2 + 0.25f, 0.7f, d / 2 + 0.25f), DarkSteel);
				m.Box("glass", new(0.05f, 0.7f, 0.15f), new(w - 0.05f, 0.76f, d - 0.15f), new Color(0.2f, 0.25f, 0.3f));
				for (var i = 0; i < 3; i++)
				{
					Chair(m, new Vector3(0.5f + i * 1.0f, 0, -0.25f));
					Chair(m, new Vector3(0.5f + i * 1.0f, 0, d + 0.25f));
				}
				break;
			case "toilet":
				m.Box("solid", new(0.3f, 0f, 0.05f), new(0.7f, 0.75f, 0.25f), Porcelain);
				m.Box("solid", new(0.25f, 0f, 0.25f), new(0.75f, 0.42f, 0.8f), Porcelain);
				m.Box("solid", new(0.0f, 0f, 0.9f), new(0.05f, 1.6f, 1.0f), Steel.Darkened(0.2f)); // stall divider
				break;
			case "sink":
				m.Box("gloss", new(0.15f, 0.75f, 0.05f), new(0.85f, 0.88f, 0.55f), Porcelain);
				m.Box("metal", new(0.45f, 0.88f, 0.08f), new(0.55f, 1.05f, 0.18f), Steel);
				m.Box("glass", new(0.1f, 1.2f, 0.0f), new(0.9f, 1.9f, 0.04f), new Color(0.6f, 0.75f, 0.9f)); // mirror
				break;
			case "mop_bucket":
				m.Cylinder("solid", new(0.5f, 0, 0.5f), 0.22f, 0.25f, 0.35f, 8, new Color(0.9f, 0.7f, 0.1f));
				m.Box("solid", new(0.48f, 0.3f, 0.48f), new(0.54f, 1.4f, 0.54f), new Color(0.6f, 0.45f, 0.25f));
				break;
			case "cleaning_cart":
				m.Box("solid", new(0.1f, 0.1f, 0.15f), new(0.9f, 0.95f, 0.85f), new Color(0.25f, 0.3f, 0.3f));
				m.Box("solid", new(0.15f, 0.95f, 0.2f), new(0.5f, 1.15f, 0.5f), new Color(0.9f, 0.75f, 0.1f));
				m.Box("solid", new(0.55f, 0.95f, 0.3f), new(0.85f, 1.1f, 0.8f), new Color(0.2f, 0.5f, 0.7f));
				break;
			case "cctv_wall":
				m.Box("solid", new(0f, 0f, 0.1f), new(w, 2.2f, 0.5f), new Color(0.06f, 0.06f, 0.08f));
				for (var y = 0; y < 3; y++)
					for (var x = 0; x < 4; x++)
					{
						var mx = 0.12f + x * (w - 0.24f) / 4;
						var my = 0.5f + y * 0.55f;
						m.Box("screen", new(mx + 0.03f, my, 0.5f), new(mx + (w - 0.24f) / 4 - 0.03f, my + 0.48f, 0.52f), Colors.White);
					}
				break;
			case "filing_cabinet":
				m.Box("solid", new(0.1f, 0f, 0.15f), new(0.9f, 1.3f, 0.9f), new Color(0.32f, 0.35f, 0.38f));
				for (var i = 0; i < 4; i++)
					m.Box("metal", new(0.4f, 0.2f + i * 0.3f, 0.9f), new(0.6f, 0.24f + i * 0.3f, 0.93f), Steel.Lightened(0.3f));
				break;
			case "trash_bin":
				m.Cylinder("solid", new(0.5f, 0, 0.5f), 0.2f, 0.22f, 0.55f, 8, DarkSteel);
				break;
			case "crate":
				m.Box("solid", new(0.08f, 0f, 0.08f), new(0.92f, 0.8f, 0.92f), new Color(0.42f, 0.32f, 0.2f));
				m.Box("solid", new(0.05f, 0.35f, 0.05f), new(0.95f, 0.45f, 0.95f), new Color(0.3f, 0.22f, 0.13f));
				break;
			case "printer":
				m.Box("solid", new(0.1f, 0f, 0.1f), new(0.9f, 0.7f, 0.9f), new Color(0.55f, 0.56f, 0.58f));
				m.Box("solid", new(0.15f, 0.7f, 0.2f), new(0.85f, 1.0f, 0.85f), new Color(0.75f, 0.76f, 0.78f));
				m.Box("blink", new(0.7f, 1.0f, 0.75f), new(0.78f, 1.02f, 0.82f), new Color(0.2f, 1f, 0.4f));
				break;
			case "whiteboard":
				m.Box("solid", new(0.1f, 0f, 0.4f), new(0.15f, 1.0f, 0.5f), Steel);
				m.Box("solid", new(0.85f, 0f, 0.4f), new(0.9f, 1.0f, 0.5f), Steel);
				m.Box("solid", new(0.0f, 0.9f, 0.42f), new(1.0f, 1.8f, 0.48f), new Color(0.93f, 0.94f, 0.96f));
				m.Box("solid", new(0.15f, 1.3f, 0.48f), new(0.7f, 1.33f, 0.49f), new Color(0.2f, 0.3f, 0.8f));
				m.Box("solid", new(0.2f, 1.45f, 0.48f), new(0.8f, 1.48f, 0.49f), new Color(0.8f, 0.2f, 0.2f));
				break;
			case "champagne_cart":
				m.Box("solid", new(0.1f, 0.1f, 0.15f), new(0.9f, 0.8f, 0.85f), new Color(0.8f, 0.8f, 0.82f));
				for (var i = 0; i < 4; i++)
					m.Cylinder("glass", new(0.25f + i * 0.17f, 0.8f, 0.45f), 0.05f, 0.03f, 0.35f, 6, new Color(0.2f, 0.6f, 0.3f));
				break;
			case "lamp":
				m.Box("solid", new(0.45f, 0f, 0.45f), new(0.55f, 1.4f, 0.55f), Steel);
				m.Box("emit", new(0.35f, 1.4f, 0.35f), new(0.65f, 1.6f, 0.65f), new Color(1f, 0.85f, 0.6f));
				break;
			case "catering_tray":
				m.Box("metal", new(0.2f, 0.9f, 0.3f), new(0.8f, 0.93f, 0.7f), Steel.Lightened(0.3f));
				break;
			default:
				m.Box("solid", new(0.1f, 0f, 0.1f), new(w - 0.1f, 0.8f, d - 0.1f), Laminate);
				break;
		}
	}

	/** A wall-hung piece on a wall cell's south face. */
	public static void BuildWall(MeshBuilder m, string id, int seed)
	{
		switch (id)
		{
			case "neon_sign":
				// LIVE HIGHER, as a frame and a row of glowing bars: Sorensen-Vale's logo.
				m.Box("emit", new(-0.6f, 2.0f, 1.02f), new(1.6f, 2.05f, 1.05f), new Color(1f, 0.25f, 0.75f));
				m.Box("emit", new(-0.6f, 2.55f, 1.02f), new(1.6f, 2.6f, 1.05f), new Color(1f, 0.25f, 0.75f));
				for (var i = 0; i < 8; i++)
					m.Box("emit", new(-0.45f + i * 0.26f, 2.15f, 1.02f), new(-0.33f + i * 0.26f, 2.15f + (i % 3 + 1) * 0.11f, 1.05f), new Color(0.3f, 0.95f, 1f));
				break;
			case "poster":
				m.Box("solid", new(0.15f, 1.2f, 1.0f), new(0.85f, 2.1f, 1.03f), new Color(0.15f, 0.3f, 0.55f));
				m.Box("solid", new(0.25f, 1.7f, 1.03f), new(0.75f, 1.95f, 1.04f), new Color(0.95f, 0.85f, 0.4f));
				break;
		}
	}

	static void Legs(MeshBuilder m, float w, float d, float h, Color c)
	{
		foreach (var (x, z) in new[] { (0.06f, 0.1f), (w - 0.12f, 0.1f), (0.06f, d - 0.16f), (w - 0.12f, d - 0.16f) })
			m.Box("solid", new(x, 0, z), new(x + 0.06f, h, z + 0.06f), c);
	}

	static void Chair(MeshBuilder m, Vector3 at)
	{
		m.Box("solid", at + new Vector3(-0.2f, 0.42f, -0.2f), at + new Vector3(0.2f, 0.48f, 0.2f), Leather);
		m.Box("solid", at + new Vector3(-0.04f, 0f, -0.04f), at + new Vector3(0.04f, 0.42f, 0.04f), DarkSteel);
	}

	/** A chunky beige CRT with a live screen, standing on a surface at `at` (centre-back). */
	static void Monitor(MeshBuilder m, Vector3 at, int seed, bool big = false)
	{
		var s = big ? 1.25f : 1f;
		m.Box("solid", at + new Vector3(-0.24f * s, 0f, -0.12f), at + new Vector3(0.24f * s, 0.42f * s, 0.3f * s), Beige);
		m.Box("screen", at + new Vector3(-0.19f * s, 0.07f * s, 0.3f * s), at + new Vector3(0.19f * s, 0.37f * s, 0.31f * s), Colors.White);
	}
}
