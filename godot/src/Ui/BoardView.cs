using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Ghostline.Ui;

/**
 * The case board, as an evidence board: what you know pinned up as paper cards on a dark board,
 * red string from pin to pin, codes stamped on. And OREAD's reading of you as a chart.
 */
public partial class BoardView : Painted
{
	enum Mode { None, Cards, Profile }

	Mode _mode;
	string _group = "";
	readonly List<(List<string> Lines, string? Code, Rect2 R, int Tilt)> _cards = [];
	string _intro = "", _leaning = "";
	int _care, _use, _ingenuity, _violence;
	float _laidOutFor = -1;
	/** The visible height of the board (the menu's reader); the board is never shorter. */
	public float MinHeight;
	readonly List<(string Text, string? Code)> _source = [];

	static readonly Regex Code = new(@"\s*\[color=#ffb840\](.+?)\[/color\]");
	static readonly Regex Profile = new(@"care (\d+).*?use (\d+).*?ingenuity (\d+).*?violence (\d+)", RegexOptions.Singleline);
	static readonly Regex Leaning = new(@"Leaning: (.+)$", RegexOptions.Multiline);

	/** Show an entry's text as a board if it looks like one; false to let the menu show it as text. */
	public bool TryShow(string label, string text)
	{
		if (Profile.Match(text) is { Success: true } m)
		{
			_mode = Mode.Profile;
			_care = int.Parse(m.Groups[1].Value);
			_use = int.Parse(m.Groups[2].Value);
			_ingenuity = int.Parse(m.Groups[3].Value);
			_violence = int.Parse(m.Groups[4].Value);
			_intro = text.Split('\n')[0];
			_leaning = Leaning.Match(text) is { Success: true } l ? l.Groups[1].Value : "";
			_group = label;
			CustomMinimumSize = new Vector2(CustomMinimumSize.X, MinHeight);
			QueueRedraw();
			return true;
		}
		if (!text.Contains("• ")) return false;
		_mode = Mode.Cards;
		_group = Regex.Replace(label, @"\s*\(\d+\)$", "");
		_source.Clear();
		foreach (var item in text.Split("\n\n"))
		{
			var s = item.Trim();
			if (s.StartsWith("• ")) s = s[2..];
			string? code = null;
			if (Code.Match(s) is { Success: true } cm)
			{
				code = cm.Groups[1].Value;
				s = Code.Replace(s, "");
			}
			_source.Add((s.Replace("[lb]", "["), code));
		}
		_laidOutFor = -1;
		LayoutCards();
		QueueRedraw();
		return true;
	}

	void LayoutCards()
	{
		var w = Math.Max(120, CustomMinimumSize.X);
		_laidOutFor = w;
		_cards.Clear();
		var cols = w > 330 ? 2 : 1;
		const int gap = 10, top = 22;
		var cw = MathF.Floor((w - 12 - gap * (cols - 1)) / cols);
		var colY = new float[cols];
		for (var c = 0; c < cols; c++) colY[c] = top + (c % 2) * 6;
		for (var i = 0; i < _source.Count; i++)
		{
			var (text, code) = _source[i];
			var lines = Skin.Wrap(PixelFont.Regular, text, cw - 14);
			var h = 10 + lines.Count * 11 + (code != null ? 17 : 0) + 4;
			// Shortest column next, so the board fills evenly.
			var c = 0;
			for (var k = 1; k < cols; k++) if (colY[k] < colY[c]) c = k;
			var jx = Hash(i, 5) % 5 - 2;
			var x = 6 + c * (cw + gap) + jx;
			var r = new Rect2(x, colY[c], cw, h);
			var tilt = Hash(i, 9) % 3 - 1;
			_cards.Add((lines, code, r, tilt));
			colY[c] += h + 9 + Hash(i, 2) % 4;
		}
		var bottom = top;
		foreach (var y in colY) bottom = (int)Math.Max(bottom, y);
		CustomMinimumSize = new Vector2(CustomMinimumSize.X, Math.Max(MinHeight, bottom + 6));
	}

	public override void _Draw()
	{
		if (_mode == Mode.Cards && Math.Abs(_laidOutFor - CustomMinimumSize.X) > 0.5f) LayoutCards();
		var ci = Ci;
		var w = Size.X;
		var h = Math.Max(Size.Y, CustomMinimumSize.Y);
		// The board: dark cork with a scatter of pin holes.
		Skin.Rect(ci, new Rect2(0, 0, w, h), Skin.Cork);
		for (var y = 2; y < h; y += 5)
			for (var x = (y / 5) % 2 * 3 + 2; x < w; x += 6)
				if (Hash(x, y) % 3 == 0) Skin.Rect(ci, x, y, 1, 1, new Color(0.16f, 0.12f, 0.1f, 0.6f));
		Skin.Outline(ci, new Rect2(0, 0, w, h), new Color(0.22f, 0.16f, 0.12f, 1));

		// The group's name on a strip of tape.
		var tag = _group.ToUpperInvariant();
		var tw = Skin.Width(PixelFont.Display, tag) + 10;
		Skin.Rect(ci, 6, 5, tw, 13, new Color(0.9f, 0.86f, 0.62f, 0.9f));
		Skin.Text(ci, PixelFont.Display, new Vector2(11, 7), tag, Skin.PaperInk);

		if (_mode == Mode.Profile)
		{
			DrawProfile(ci, w, h);
			return;
		}

		// Red string, pin to pin, sagging a little; under the cards so it never crosses the writing.
		var pins = new List<Vector2>();
		foreach (var (_, _, r, tilt) in _cards) pins.Add(new Vector2(MathF.Round(r.Position.X + r.Size.X / 2 + tilt), r.Position.Y + 1));
		var red = new Color(0.85f, 0.12f, 0.12f, 0.9f);
		for (var i = 1; i < pins.Count; i++)
		{
			var a = pins[i - 1];
			var b = pins[i];
			var mid = (a + b) / 2 + new Vector2(0, 10);
			Line(ci, a, mid, red);
			Line(ci, mid, b, red);
		}
		foreach (var (lines, code, r, tilt) in _cards)
		{
			// Paper, its top half nudged a pixel: a card pinned a little crooked.
			var half = MathF.Floor(r.Size.Y / 2);
			Skin.Rect(ci, r.Position.X + 2, r.Position.Y + 2, r.Size.X, r.Size.Y, new Color(0, 0, 0, 0.45f));
			Skin.Rect(ci, r.Position.X + tilt, r.Position.Y, r.Size.X, half, Skin.Paper);
			Skin.Rect(ci, r.Position.X, r.Position.Y + half, r.Size.X, r.Size.Y - half, Skin.Paper);
			Skin.Rect(ci, r.Position.X, r.End.Y - 1, r.Size.X, 1, Skin.Paper.Darkened(0.18f));
			var y = r.Position.Y + 8;
			foreach (var l in lines)
			{
				var off = y < r.Position.Y + half ? tilt : 0;
				Skin.Text(ci, PixelFont.Regular, new Vector2(r.Position.X + 7 + off, y), l, Skin.PaperInk);
				y += 11;
			}
			if (code != null)
			{
				// Stamped.
				var stamp = new Color(0.78f, 0.22f, 0.12f, 0.92f);
				var sw = Skin.Width(PixelFont.Display, code) + 8;
				var sx = r.End.X - sw - 6;
				var sy = r.End.Y - 17;
				Skin.Outline(ci, new Rect2(sx, sy, sw, 13), stamp);
				Skin.Text(ci, PixelFont.Display, new Vector2(sx + 4, sy + 2), code, stamp);
				Skin.Text(ci, PixelFont.Micro, new Vector2(r.Position.X + 7, sy + 4), "CODE", Skin.A(Skin.PaperInk, 0.6f));
			}
		}
		foreach (var pin in pins)
		{
			Skin.Rect(ci, pin.X - 1, pin.Y + 2, 4, 2, new Color(0, 0, 0, 0.35f));
			Skin.Bitmap(ci, new Vector2(pin.X - 2, pin.Y - 3), ".###.|#####|#####|#####|.###.", new Color(0.72f, 0.09f, 0.09f));
			Skin.Rect(ci, pin.X - 1, pin.Y - 2, 2, 1, new Color(1f, 0.55f, 0.5f));
			Skin.Rect(ci, pin.X - 1, pin.Y - 1, 1, 1, new Color(1f, 0.4f, 0.35f));
		}
	}

	void DrawProfile(Rid ci, float w, float h)
	{
		Skin.Text(ci, PixelFont.Italic, new Vector2(10, 26), _intro, Skin.A(Skin.Paper, 0.85f));
		// Care <-> Use across, Ingenuity <-> Violence down.
		var size = MathF.Round(Math.Min(w - 120, h - 92));
		size = Math.Max(60, size - size % 2);
		var ox = MathF.Round((w - size) / 2);
		var oy = 50f;
		var cx = ox + size / 2;
		var cy = oy + size / 2;
		var grid = new Color(0.4f, 0.32f, 0.26f, 0.6f);
		Skin.Outline(ci, new Rect2(ox, oy, size, size), grid);
		for (var i = 2; i < size; i += 3)
		{
			Skin.Rect(ci, ox + i, cy, 1, 1, grid);
			Skin.Rect(ci, cx, oy + i, 1, 1, grid);
		}
		var col = Skin.A(Skin.Paper, 0.85f);
		void Label(string t, float x, float y) => Skin.Text(ci, PixelFont.Micro, new Vector2(MathF.Round(x), MathF.Round(y)), t, col);
		var lc = $"CARE {_care}";
		var lu = $"USE {_use}";
		var li = $"INGENUITY {_ingenuity}";
		var lv = $"VIOLENCE {_violence}";
		Label(lc, ox - 6 - Skin.Width(PixelFont.Micro, lc), cy - 2);
		Label(lu, ox + size + 6, cy - 2);
		Label(li, cx - Skin.Width(PixelFont.Micro, li) / 2, oy - 9);
		Label(lv, cx - Skin.Width(PixelFont.Micro, lv) / 2, oy + size + 4);
		var sx = Math.Clamp((_use - _care) / (float)Math.Max(10, Math.Abs(_use) + Math.Abs(_care)), -1, 1);
		var sy = Math.Clamp((_violence - _ingenuity) / (float)Math.Max(10, Math.Abs(_violence) + Math.Abs(_ingenuity)), -1, 1);
		var px = MathF.Round(cx + sx * (size / 2 - 4));
		var py = MathF.Round(cy + sy * (size / 2 - 4));
		Skin.Rect(ci, px - 4, py, 9, 1, Skin.A(Skin.Cyan, 0.6f));
		Skin.Rect(ci, px, py - 4, 1, 9, Skin.A(Skin.Cyan, 0.6f));
		Skin.Rect(ci, px - 1, py - 1, 3, 3, Skin.Cyan);
		if (_leaning != "")
		{
			var t = "OREAD SEES: " + _leaning.ToUpperInvariant();
			Skin.Text(ci, PixelFont.Micro, new Vector2(MathF.Round((w - Skin.Width(PixelFont.Micro, t)) / 2), oy + size + 16), t, Skin.Cyan);
		}
	}

	/** A 1-pixel line, stepped (no smoothing). */
	static void Line(Rid ci, Vector2 a, Vector2 b, Color c)
	{
		var d = b - a;
		var n = (int)Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
		for (var i = 0; i <= n; i++)
		{
			var p = n == 0 ? a : a + d * (i / (float)n);
			Skin.Rect(ci, MathF.Round(p.X), MathF.Round(p.Y), 1, 1, c);
		}
	}
}
