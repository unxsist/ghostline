using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Ui;

/** Something in the world the HUD points at: where (UI pixels), what, and how far (metres; <0 hides it). */
public readonly record struct HudMarker(Vector2 At, string Label, Color Col, float Metres = -1, bool Edge = true);

/**
 * Pointing into the world: the objective's diamond (or an arrow at the screen's edge when it's
 * off screen), the key prompt next to whatever you can use, and the reticle where you aim.
 */
public partial class MarkerLayer : Painted
{
	readonly List<HudMarker> _marks = [];
	Vector2? _promptAt;
	string _promptKey = "", _promptText = "";
	Vector2? _reticle;
	bool _armed;
	float _ready = 1;

	public void Set(IReadOnlyList<HudMarker> marks)
	{
		_marks.Clear();
		_marks.AddRange(marks);
	}

	public void Prompt(Vector2? at, string key = "", string text = "")
	{
		_promptAt = at;
		_promptKey = key;
		_promptText = text;
	}

	/** The aim point; `ready` is 0..1 while a weapon or a fist recovers. */
	public void Reticle(Vector2? at, bool armed, float ready)
	{
		_reticle = at;
		_armed = armed;
		_ready = ready;
	}

	public override void _Process(double delta) => QueueRedraw();

	public override void _Draw()
	{
		var ci = Ci;
		foreach (var m in _marks) Marker(ci, m);
		if (_promptAt is { } p && _promptKey != "")
		{
			var kw = Skin.Width(PixelFont.Micro, _promptKey.ToUpperInvariant()) + 5;
			var w = kw + 4 + Skin.Width(PixelFont.Regular, _promptText);
			var x = MathF.Round(p.X - w / 2);
			var y = MathF.Round(p.Y);
			Skin.Rect(ci, x - 4, y - 3, w + 8, 15, new Color(0.01f, 0.016f, 0.026f, 0.85f));
			Skin.Brackets(ci, new Rect2(x - 4, y - 3, w + 8, 15), Skin.A(Skin.Cyan, 0.8f), 3);
			Skin.Key(ci, new Vector2(x, y), _promptKey, Skin.Cyan);
			Skin.Text(ci, PixelFont.Regular, new Vector2(x + kw + 4, y + 1), _promptText, Skin.Ink, 1, Skin.Shadow);
		}
		if (_reticle is { } r) Reticle(ci, r.Round());
	}

	void Marker(Rid ci, HudMarker m)
	{
		var size = Size;
		var inset = new Rect2(14, 14, size.X - 28, size.Y - 40);
		var bob = MathF.Round(MathF.Sin(Now * 4f) * 1.5f);
		var a = 0.75f + 0.25f * MathF.Sin(Now * 6f);
		if (inset.HasPoint(m.At) || !m.Edge)
		{
			// A diamond over the target, the label and the distance under it.
			var c = new Vector2(MathF.Round(m.At.X), MathF.Round(m.At.Y) - 10 + bob);
			Diamond(ci, c, 5, Skin.A(m.Col, a));
			Diamond(ci, c, 3, new Color(0.02f, 0.02f, 0.03f, 0.9f));
			Diamond(ci, c, 1, Skin.A(m.Col, a));
			var label = m.Metres >= 0 ? $"{m.Label}  {m.Metres:0}M" : m.Label;
			if (label == "") return;
			var lw = Skin.Width(PixelFont.Micro, label);
			Skin.Text(ci, PixelFont.Micro, new Vector2(MathF.Round(c.X - lw / 2), c.Y - 17), label, m.Col, 1, Skin.Shadow);
			return;
		}
		// Off screen: an arrow on the edge, pointing at it, with the label beside.
		var centre = size / 2;
		var d = m.At - centre;
		var t = Math.Min(Math.Abs(d.X) > 0.01f ? (inset.Size.X / 2) / Math.Abs(d.X) : float.MaxValue,
			Math.Abs(d.Y) > 0.01f ? (inset.Size.Y / 2) / Math.Abs(d.Y) : float.MaxValue);
		var at = (centre + d * t).Round();
		var dir = d.Normalized();
		for (var i = 0; i < 6; i++)
		{
			// A filled chevron, six pixels deep, pointing out.
			var back = at - dir * i;
			var half = (int)(i * 0.8f);
			var side = new Vector2(-dir.Y, dir.X);
			for (var s = -half; s <= half; s++)
			{
				var px = (back + side * s).Round();
				Skin.Rect(ci, px.X, px.Y, 1, 1, Skin.A(m.Col, a));
			}
		}
		var text = m.Metres >= 0 ? $"{m.Label} {m.Metres:0}M" : m.Label;
		if (text == "") return;
		var tw = Skin.Width(PixelFont.Micro, text);
		var tp = at - dir * 14;
		var tx = Math.Clamp(tp.X - tw / 2, 4, Math.Max(4, size.X - tw - 4));
		var ty = Math.Clamp(tp.Y - 3, 4, Math.Max(4, size.Y - 30));
		Skin.Text(ci, PixelFont.Micro, new Vector2(MathF.Round(tx), MathF.Round(ty)), text, m.Col, 1, Skin.Shadow);
	}

	static void Diamond(Rid ci, Vector2 c, int r, Color col)
	{
		for (var y = -r; y <= r; y++)
		{
			var w = r - Math.Abs(y);
			Skin.Rect(ci, c.X - w, c.Y + y, w * 2 + 1, 1, col);
		}
	}

	void Reticle(Rid ci, Vector2 c)
	{
		var col = _armed ? Skin.Red : Skin.Cyan;
		var gap = _armed ? 3 : 2;
		var len = _armed ? 4 : 3;
		var sh = new Color(0, 0, 0, 0.7f);
		foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
			for (var i = gap; i < gap + len; i++)
			{
				Skin.Rect(ci, c.X + dx * i + 1, c.Y + dy * i + 1, 1, 1, sh);
				Skin.Rect(ci, c.X + dx * i, c.Y + dy * i, 1, 1, col);
			}
		Skin.Rect(ci, c.X, c.Y, 1, 1, col);
		if (_ready < 1)
		{
			// Recovering: a short bar under the cross fills back up.
			var w = 9;
			Skin.Rect(ci, c.X - 4, c.Y + gap + len + 2, w, 1, Skin.A(Skin.Faint, 0.8f));
			Skin.Rect(ci, c.X - 4, c.Y + gap + len + 2, MathF.Round(w * _ready), 1, col);
		}
	}
}

/** Your host just died: a breath of slow time to jump out before the mesh loses you. */
public partial class EjectBanner : Painted
{
	float _left = -1;

	/** 0..1 of the window left; below 0 hides it. */
	public void Set(float left)
	{
		_left = left;
		Visible = left >= 0;
		if (Visible) QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var w = Size.X;
		var h = Size.Y;
		var a = 0.7f + 0.3f * MathF.Sin(Now * 14f);
		Skin.Rect(ci, new Rect2(0, 0, w, h), new Color(0.0f, 0.06f, 0.08f, 0.88f));
		Skin.Outline(ci, new Rect2(0, 0, w, h), Skin.A(Skin.Cyan, a));
		var title = "YOUR HOST IS DOWN";
		Skin.Text(ci, PixelFont.Display, new Vector2(MathF.Round((w - Skin.Width(PixelFont.Display, title)) / 2), 5), title, Skin.Cyan, 1, Skin.Shadow);
		var sub = "HOP INTO SOMEONE NOW";
		Skin.Text(ci, PixelFont.Micro, new Vector2(MathF.Round((w - Skin.Width(PixelFont.Micro, sub)) / 2), 18), sub, Skin.A(Skin.Ink, a));
		var bw = w - 16;
		Skin.Rect(ci, 8, h - 6, bw, 2, Skin.A(Skin.Faint, 0.7f));
		Skin.Rect(ci, 8, h - 6, MathF.Round(bw * Math.Clamp(_left, 0, 1)), 2, Skin.A(Skin.Cyan, a));
	}
}
