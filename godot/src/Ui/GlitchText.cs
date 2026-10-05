using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Ui;

/**
 * Big type drawn pixel by pixel from the font's own bitmaps, so it can misbehave the way a signal
 * does: rows of pixels slip sideways in bands, a cyan and a red copy split off behind it, and now
 * and then the whole word drops a frame. Used for the logo and the cards' titles.
 */
public partial class GlitchText : Painted
{
	string _text = "";
	readonly List<(bool[,] Bits, int X)> _glyphs = [];
	int _w, _rows;
	public int PxScale = 4;
	public Color Color = Skin.Ink;
	public Color SplitA = Skin.Cyan;
	public Color SplitB = Skin.Red;
	public PixelFont.Face Face = PixelFont.Face.Display;
	/** Leave this many UI pixels dark at the bottom of every font pixel row (a scanned look). */
	public int RowGap;
	/** Glitch now and then on its own. */
	public bool Bursts;
	/** Always show a slight split (the logo's resting state). */
	public float RestSplit;
	/** A line threaded through the letters: this font row gets a band of `Stripe` colour across its middle. */
	public int StripeRow = -1;
	public int StripeH = 2;
	public Color Stripe = Skin.Cyan;
	float _glitch;
	float _next = 1.5f;
	readonly int[] _band = new int[16];
	float _reroll;
	int _split;

	public string Text
	{
		get => _text;
		set
		{
			if (_text == value) return;
			_text = value;
			Build();
		}
	}

	void Build()
	{
		_glyphs.Clear();
		var x = 0;
		_rows = Face == PixelFont.Face.Display ? 9 : Face == PixelFont.Face.Micro ? 5 : 9;
		foreach (var ch in _text)
		{
			var bits = PixelFont.Glyph(Face, ch);
			if (bits == null)
			{
				x += 4;
				continue;
			}
			_glyphs.Add((bits, x));
			x += bits.GetLength(1) + 1;
		}
		_w = Math.Max(0, x - 1);
		QueueRedraw();
	}

	/** Size in UI pixels at the current scale. */
	public Vector2 Measure() => new(_w * PxScale, _rows * PxScale);

	public void Kick(float amount) => _glitch = Math.Max(_glitch, amount);

	public override void _Process(double delta)
	{
		if (!IsVisibleInTree()) return;
		var dt = (float)delta;
		_glitch = Math.Max(0, _glitch - dt * 1.6f);
		if (Bursts)
		{
			_next -= dt;
			if (_next <= 0)
			{
				Kick(0.35f + GD.Randf() * 0.4f);
				_next = 2.5f + GD.Randf() * 4.5f;
			}
		}
		_reroll -= dt;
		if (_reroll <= 0)
		{
			_reroll = 0.05f + GD.Randf() * 0.06f;
			Array.Clear(_band);
			_split = 0;
			if (_glitch > 0)
			{
				var bands = 1 + (int)(GD.Randf() * 3);
				for (var b = 0; b < bands; b++)
				{
					var start = (int)(GD.Randf() * _rows);
					var len = 1 + (int)(GD.Randf() * 3);
					var off = (GD.Randf() < 0.5f ? -1 : 1) * (1 + (int)(GD.Randf() * 3 * _glitch));
					for (var r = start; r < Math.Min(_rows + 2, start + len); r++) _band[r] = off;
				}
				_split = 1 + (int)(_glitch * 2.5f);
			}
		}
		QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var split = Math.Max(_split * PxScale / 2, RestSplit > 0 ? (int)Math.Max(1, RestSplit) : 0);
		if (split > 0)
		{
			var a = Math.Clamp(0.35f + _glitch * 0.5f, 0, 0.8f) * Color.A;
			Pass(ci, new Vector2(-split, 0), Skin.A(SplitA, a), true);
			Pass(ci, new Vector2(split, 0), Skin.A(SplitB, a * 0.8f), true);
		}
		Pass(ci, Vector2.Zero, Color, false);
	}

	void Pass(Rid ci, Vector2 off, Color c, bool ghost)
	{
		var s = PxScale;
		var h = Math.Max(1, s - RowGap);
		foreach (var (bits, gx) in _glyphs)
		{
			var rows = Math.Min(bits.GetLength(0), _rows + 2);
			var cols = bits.GetLength(1);
			for (var r = 0; r < rows; r++)
			{
				var dx = _band[Math.Min(r, _band.Length - 1)] * s;
				var c0 = 0;
				while (c0 < cols)
				{
					if (!bits[r, c0])
					{
						c0++;
						continue;
					}
					var c1 = c0;
					while (c1 < cols && bits[r, c1]) c1++;
					var rx = off.X + (gx + c0) * s + dx;
					Skin.Rect(ci, rx, off.Y + r * s, (c1 - c0) * s, ghost ? s : h, c);
					if (!ghost && r == StripeRow)
						Skin.Rect(ci, rx, off.Y + r * s + (s - StripeH) / 2, (c1 - c0) * s, StripeH, Skin.A(Stripe, c.A));
					c0 = c1;
				}
			}
		}
	}
}
