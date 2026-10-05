using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Ui;

/**
 * The look of the interface: the palette, the theme, and a handful of pixel-exact drawing
 * helpers. Everything is drawn in UI pixels (the HUD layer is scaled by whole screen pixels), so
 * a 1-pixel line here is one crisp UI pixel on any window.
 *
 * The idiom is augmented vision: near-black translucent panels, thin lines, corner brackets,
 * small capital labels sitting in the frame. Cyan is you and the mesh, amber is a warning, red is
 * danger, green phosphor is the building's terminals.
 */
public static class Skin
{
	public static readonly Color Cyan = new(0.45f, 0.95f, 1f);
	public static readonly Color CyanDeep = new(0.16f, 0.5f, 0.6f);
	public static readonly Color Amber = new(1f, 0.72f, 0.25f);
	public static readonly Color Red = new(1f, 0.32f, 0.3f);
	public static readonly Color Dim = new(0.62f, 0.7f, 0.8f);
	public static readonly Color Faint = new(0.36f, 0.43f, 0.52f);
	public static readonly Color Ink = new(0.9f, 0.93f, 0.95f);
	public static readonly Color Panel = new(0.012f, 0.02f, 0.032f, 0.86f);
	public static readonly Color PanelSoft = new(0.012f, 0.02f, 0.032f, 0.62f);
	public static readonly Color Shadow = new(0, 0, 0, 0.75f);
	public static readonly Color Phosphor = new(0.52f, 1f, 0.6f);
	public static readonly Color PhosphorDim = new(0.27f, 0.6f, 0.36f);
	public static readonly Color PhosphorBg = new(0.01f, 0.035f, 0.02f, 0.96f);
	public static readonly Color Thought = new(0.8f, 0.8f, 1f);
	public static readonly Color Paper = new(0.84f, 0.81f, 0.73f);
	public static readonly Color PaperInk = new(0.12f, 0.11f, 0.12f);
	public static readonly Color Cork = new(0.09f, 0.07f, 0.06f, 0.97f);

	public const int S = PixelFont.Size;

	public static Color A(Color c, float a) => new(c.R, c.G, c.B, a);
	public static string Hex(Color c) => c.ToHtml(false);

	// ------------------------------------------------------------------ the theme

	public static Theme MakeTheme()
	{
		var t = new Theme { DefaultFont = PixelFont.Regular, DefaultFontSize = S };

		t.SetColor("font_color", "Label", Ink);
		t.SetColor("font_shadow_color", "Label", Shadow);
		t.SetConstant("shadow_offset_x", "Label", 1);
		t.SetConstant("shadow_offset_y", "Label", 1);
		t.SetConstant("line_spacing", "Label", 2);

		t.SetFont("normal_font", "RichTextLabel", PixelFont.Regular);
		t.SetFont("italics_font", "RichTextLabel", PixelFont.Italic);
		t.SetFont("bold_font", "RichTextLabel", PixelFont.Display);
		t.SetFont("bold_italics_font", "RichTextLabel", PixelFont.Display);
		t.SetFont("mono_font", "RichTextLabel", PixelFont.Mono);
		foreach (var n in new[] { "normal_font_size", "italics_font_size", "bold_font_size", "bold_italics_font_size", "mono_font_size" })
			t.SetFontSize(n, "RichTextLabel", S);
		t.SetColor("default_color", "RichTextLabel", Ink);
		t.SetConstant("line_separation", "RichTextLabel", 3);
		t.SetStylebox("normal", "RichTextLabel", new StyleBoxEmpty());
		t.SetStylebox("focus", "RichTextLabel", new StyleBoxEmpty());

		// List buttons: flat; focus is a cyan wash with a bar on the left.
		var normal = new StyleBoxEmpty { ContentMarginLeft = 7, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2 };
		var focus = new Frame { Fill = A(Cyan, 0.13f), Bar = Cyan, BarWidth = 2, Corner = new Color(0, 0, 0, 0) };
		focus.SetContentMargins(7, 2, 4, 2);
		var hover = new Frame { Fill = A(Cyan, 0.07f), Bar = A(Cyan, 0.5f), BarWidth = 1, Corner = new Color(0, 0, 0, 0) };
		hover.SetContentMargins(7, 2, 4, 2);
		t.SetStylebox("normal", "Button", normal);
		t.SetStylebox("hover", "Button", hover);
		t.SetStylebox("pressed", "Button", focus);
		t.SetStylebox("focus", "Button", focus);
		t.SetStylebox("hover_pressed", "Button", focus);
		t.SetStylebox("disabled", "Button", normal);
		t.SetColor("font_color", "Button", new Color(0.76f, 0.82f, 0.88f));
		t.SetColor("font_hover_color", "Button", Ink);
		t.SetColor("font_focus_color", "Button", Colors.White);
		t.SetColor("font_pressed_color", "Button", Colors.White);
		t.SetColor("font_hover_pressed_color", "Button", Colors.White);
		t.SetConstant("h_separation", "Button", 4);
		t.SetConstant("outline_size", "Button", 0);

		// Terminal rows: green phosphor, the selection inverted.
		t.SetTypeVariation("TermButton", "Button");
		var tnormal = new StyleBoxEmpty { ContentMarginLeft = 3, ContentMarginRight = 3, ContentMarginTop = 2, ContentMarginBottom = 2 };
		var tfocus = new Frame { Fill = Phosphor, Corner = new Color(0, 0, 0, 0) };
		tfocus.SetContentMargins(3, 2, 3, 2);
		var thover = new Frame { Fill = A(Phosphor, 0.14f), Corner = new Color(0, 0, 0, 0) };
		thover.SetContentMargins(3, 2, 3, 2);
		t.SetStylebox("normal", "TermButton", tnormal);
		t.SetStylebox("hover", "TermButton", thover);
		t.SetStylebox("pressed", "TermButton", tfocus);
		t.SetStylebox("focus", "TermButton", tfocus);
		t.SetStylebox("hover_pressed", "TermButton", tfocus);
		t.SetColor("font_color", "TermButton", Phosphor);
		t.SetColor("font_hover_color", "TermButton", Phosphor);
		t.SetColor("font_focus_color", "TermButton", PhosphorBg);
		t.SetColor("font_pressed_color", "TermButton", PhosphorBg);
		t.SetColor("font_hover_pressed_color", "TermButton", PhosphorBg);

		// Big menu words (pause, title): the display face.
		t.SetTypeVariation("BigButton", "Button");
		t.SetFont("font", "BigButton", PixelFont.Display);
		var bnormal = new StyleBoxEmpty { ContentMarginLeft = 12, ContentMarginRight = 6, ContentMarginTop = 3, ContentMarginBottom = 3 };
		var bfocus = new Frame { Fill = A(Cyan, 0.12f), Bar = Cyan, BarWidth = 2, Corner = new Color(0, 0, 0, 0) };
		bfocus.SetContentMargins(12, 3, 6, 3);
		t.SetStylebox("normal", "BigButton", bnormal);
		t.SetStylebox("hover", "BigButton", bfocus);
		t.SetStylebox("pressed", "BigButton", bfocus);
		t.SetStylebox("focus", "BigButton", bfocus);
		t.SetStylebox("hover_pressed", "BigButton", bfocus);
		t.SetColor("font_focus_color", "BigButton", Cyan);
		t.SetColor("font_hover_color", "BigButton", Cyan);
		t.SetColor("font_pressed_color", "BigButton", Cyan);

		var panel = new Frame { Fill = Panel, Line = A(Cyan, 0.22f), Corner = A(Cyan, 0.85f), CornerLen = 4 };
		panel.SetContentMargins(8, 6, 8, 6);
		t.SetStylebox("panel", "PanelContainer", panel);
		t.SetStylebox("panel", "Panel", panel);

		// Thin scroll bars: a 2-pixel track and grabber, no arrows.
		var track = new StyleBoxFlat { BgColor = A(Cyan, 0.07f), ContentMarginLeft = 1, ContentMarginRight = 1 };
		var grab = new StyleBoxFlat { BgColor = A(Cyan, 0.55f), ContentMarginLeft = 1, ContentMarginRight = 1 };
		var grabHi = new StyleBoxFlat { BgColor = Cyan, ContentMarginLeft = 1, ContentMarginRight = 1 };
		var empty = new ImageTexture();
		t.SetStylebox("scroll", "VScrollBar", track);
		t.SetStylebox("scroll_focus", "VScrollBar", track);
		t.SetStylebox("grabber", "VScrollBar", grab);
		t.SetStylebox("grabber_highlight", "VScrollBar", grabHi);
		t.SetStylebox("grabber_pressed", "VScrollBar", grabHi);
		foreach (var icon in new[] { "increment", "increment_highlight", "increment_pressed", "decrement", "decrement_highlight", "decrement_pressed" })
			t.SetIcon(icon, "VScrollBar", empty);
		t.SetStylebox("panel", "ScrollContainer", new StyleBoxEmpty());
		return t;
	}

	// ------------------------------------------------------------------ pixel drawing

	public static void Rect(Rid ci, Rect2 r, Color c)
	{
		if (c.A <= 0.001f || r.Size.X <= 0 || r.Size.Y <= 0) return;
		RenderingServer.CanvasItemAddRect(ci, r, c);
	}

	public static void Rect(Rid ci, float x, float y, float w, float h, Color c) => Rect(ci, new Rect2(x, y, w, h), c);

	/** A 1-pixel outline just inside the rect. */
	public static void Outline(Rid ci, Rect2 r, Color c)
	{
		var p = r.Position;
		var s = r.Size;
		Rect(ci, p.X, p.Y, s.X, 1, c);
		Rect(ci, p.X, p.Y + s.Y - 1, s.X, 1, c);
		Rect(ci, p.X, p.Y + 1, 1, s.Y - 2, c);
		Rect(ci, p.X + s.X - 1, p.Y + 1, 1, s.Y - 2, c);
	}

	/** Corner brackets: four little L's, `len` pixels each way, pushed `out` pixels outside the rect. */
	public static void Brackets(Rid ci, Rect2 r, Color c, int len, int @out = 0)
	{
		var x0 = r.Position.X - @out;
		var y0 = r.Position.Y - @out;
		var x1 = r.End.X + @out - 1;
		var y1 = r.End.Y + @out - 1;
		Rect(ci, x0, y0, len, 1, c);
		Rect(ci, x0, y0 + 1, 1, len - 1, c);
		Rect(ci, x1 - len + 1, y0, len, 1, c);
		Rect(ci, x1, y0 + 1, 1, len - 1, c);
		Rect(ci, x0, y1, len, 1, c);
		Rect(ci, x0, y1 - len + 1, 1, len - 1, c);
		Rect(ci, x1 - len + 1, y1, len, 1, c);
		Rect(ci, x1, y1 - len + 1, 1, len - 1, c);
	}

	/** A run of segments, `filled` of `count` lit; the rest drawn as faint slots. */
	public static void Segments(Rid ci, float x, float y, int count, int segW, int h, int filled, Color on, Color off)
	{
		for (var i = 0; i < count; i++)
			Rect(ci, x + i * (segW + 1), y, segW, h, i < filled ? on : off);
	}

	/** A '#'/'.' bitmap (rows split by '|') drawn at a scale. */
	public static void Bitmap(Rid ci, Vector2 at, string rows, Color c, int scale = 1)
	{
		var y = 0;
		foreach (var row in rows.Split('|'))
		{
			var x = 0;
			while (x < row.Length)
			{
				if (row[x] != '#')
				{
					x++;
					continue;
				}
				var run = x;
				while (run < row.Length && row[run] == '#') run++;
				Rect(ci, at.X + x * scale, at.Y + y * scale, (run - x) * scale, scale, c);
				x = run;
			}
			y++;
		}
	}

	public static int BitmapWidth(string rows) => rows.Split('|')[0].Length;

	// ------------------------------------------------------------------ text

	/** The cap height in font pixels of a face. */
	public static int Cap(Font f) => f == PixelFont.Display ? 9 : f == PixelFont.Micro ? 5 : 7;

	/** Draw text with its capitals' top-left at `at` (so layouts can think in cap heights). */
	public static float Text(Rid ci, Font f, Vector2 at, string s, Color c, int scale = 1, Color? shadow = null)
	{
		var size = S * scale;
		var baseline = new Vector2(at.X, at.Y + Cap(f) * scale);
		if (shadow is { } sh) f.DrawString(ci, baseline + new Vector2(scale, scale), s, HorizontalAlignment.Left, -1, size, sh);
		f.DrawString(ci, baseline, s, HorizontalAlignment.Left, -1, size, c);
		return f.GetStringSize(s, HorizontalAlignment.Left, -1, size).X;
	}

	public static float Width(Font f, string s, int scale = 1) => s.Length == 0 ? 0 : f.GetStringSize(s, HorizontalAlignment.Left, -1, S * scale).X;

	/** Greedy word wrap to a pixel width; keeps explicit newlines. */
	public static List<string> Wrap(Font f, string text, float maxW, int scale = 1)
	{
		var lines = new List<string>();
		foreach (var para in text.Split('\n'))
		{
			var line = "";
			foreach (var word in para.Split(' '))
			{
				var tryLine = line.Length == 0 ? word : line + " " + word;
				if (line.Length > 0 && Width(f, tryLine, scale) > maxW)
				{
					lines.Add(line);
					line = word;
				}
				else line = tryLine;
			}
			lines.Add(line);
		}
		return lines;
	}

	/**
	 * A keycap: the key's name in small capitals in a 1-pixel box with clipped corners.
	 * Returns its width.
	 */
	public static float Key(Rid ci, Vector2 at, string key, Color c, Color? fill = null)
	{
		var label = key.ToUpperInvariant();
		var w = Width(PixelFont.Micro, label) + 5;
		const int h = 9;
		Rect(ci, at.X + 1, at.Y + 1, w - 2, h - 2, fill ?? new Color(0.02f, 0.03f, 0.045f, 0.9f));
		Rect(ci, at.X + 1, at.Y, w - 2, 1, c);
		Rect(ci, at.X + 1, at.Y + h - 1, w - 2, 1, A(c, c.A * 0.6f));
		Rect(ci, at.X, at.Y + 1, 1, h - 2, c);
		Rect(ci, at.X + w - 1, at.Y + 1, 1, h - 2, c);
		Text(ci, PixelFont.Micro, new Vector2(at.X + 3, at.Y + 2), label, c);
		return w;
	}

	/** A rough key/label split for hint strings like "Space hop" or "Esc / B to close". */
	static readonly HashSet<string> Keys = ["WASD", "Space", "Tab", "E", "Q", "M", "C", "T", "F", "Esc", "A/D", "B", "A", "X", "Y", "Shift", "Enter", "LB", "RB", "LT", "RT", "Start", "Back", "↑↓"];

	public static (List<string> Keys, string Label) SplitHint(string seg)
	{
		var words = seg.Trim().Split(' ');
		var keys = new List<string>();
		var i = 0;
		while (i < words.Length)
		{
			if (Keys.Contains(words[i])) keys.Add(words[i++]);
			else if (words[i] == "/" && keys.Count > 0 && i + 1 < words.Length && Keys.Contains(words[i + 1])) i++;
			else break;
		}
		if (keys.Count == 0) return (keys, seg.Trim());
		return (keys, string.Join(' ', words[i..]));
	}

	/** Draw a hint line ("Key action · Key action"), centred on `cx`; returns the width. */
	public static float Hints(Rid ci, string text, float cx, float y, Color keyCol, Color textCol, bool draw = true)
	{
		var segs = text.Split(" · ");
		var parts = new List<(List<string> Keys, string Label)>();
		foreach (var s in segs) parts.Add(SplitHint(s));
		float total = 0;
		for (var i = 0; i < parts.Count; i++)
		{
			if (i > 0) total += 9;
			foreach (var k in parts[i].Keys) total += Width(PixelFont.Micro, k.ToUpperInvariant()) + 5 + 3;
			total += Width(PixelFont.Regular, parts[i].Label);
		}
		if (!draw) return total;
		var x = MathF.Round(cx - total / 2);
		for (var i = 0; i < parts.Count; i++)
		{
			if (i > 0)
			{
				Rect(ci, x + 4, y + 4, 1, 1, A(textCol, 0.5f));
				x += 9;
			}
			foreach (var k in parts[i].Keys) x += Key(ci, new Vector2(x, y), k, keyCol) + 3;
			x += Text(ci, PixelFont.Regular, new Vector2(x, y + 1), parts[i].Label, textCol, 1, Shadow);
		}
		return total;
	}

	// ------------------------------------------------------------------ dithered gradients

	static readonly int[] Bayer4 = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

	/** Ordered dither threshold (0..1) for a pixel. */
	public static float Dither(int x, int y) => (Bayer4[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;

	/**
	 * A darkening texture at UI resolution: `alpha(x, y)` (0..1) quantised into a few steps with an
	 * ordered dither, so gradients look like the world's dithered light, not a smooth airbrush.
	 */
	public static ImageTexture DitherTexture(int w, int h, Func<float, float, float> alpha, float[] levels)
	{
		w = Math.Max(1, w);
		h = Math.Max(1, h);
		var data = new byte[w * h * 2];
		for (var y = 0; y < h; y++)
			for (var x = 0; x < w; x++)
			{
				var a = Math.Clamp(alpha((x + 0.5f) / w, (y + 0.5f) / h), 0, 1) * (levels.Length - 1);
				var lo = (int)MathF.Floor(a);
				var f = a - lo;
				var idx = Math.Min(levels.Length - 1, lo + (f > Dither(x, y) ? 1 : 0));
				var o = (y * w + x) * 2;
				data[o] = 0;
				data[o + 1] = (byte)(levels[idx] * 255);
			}
		return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.La8, data));
	}
}

/**
 * The panel style: a translucent fill, an optional 1-pixel border, corner brackets, and an
 * optional accent bar down the left side. Pixel-exact, so it stays crisp at any UI scale.
 */
public partial class Frame : StyleBox
{
	public Color Fill = Skin.Panel;
	public Color Line = new(0, 0, 0, 0);
	public Color Corner = Skin.A(Skin.Cyan, 0.85f);
	public int CornerLen = 4;
	public int CornerOut;
	public Color Bar = new(0, 0, 0, 0);
	public int BarWidth;

	public void SetContentMargins(float left, float top, float right, float bottom)
	{
		ContentMarginLeft = left;
		ContentMarginTop = top;
		ContentMarginRight = right;
		ContentMarginBottom = bottom;
	}

	public override void _Draw(Rid ci, Rect2 r)
	{
		r = new Rect2(r.Position.Round(), r.Size.Round());
		Skin.Rect(ci, r, Fill);
		if (Line.A > 0) Skin.Outline(ci, r, Line);
		if (BarWidth > 0) Skin.Rect(ci, r.Position.X, r.Position.Y, BarWidth, r.Size.Y, Bar);
		if (Corner.A > 0 && CornerLen > 0) Skin.Brackets(ci, r, Corner, CornerLen, CornerOut);
	}
}
