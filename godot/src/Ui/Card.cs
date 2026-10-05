using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Ghostline.Ui;

/**
 * A full-screen card: a big title that glitches in, then lines typed out on black (the briefing,
 * your death, the reset, the demo's end). One key closes it; a card can also close itself.
 */
public partial class Card : Control
{
	readonly GlitchText _title;
	readonly RichTextLabel _text;
	string _prompt = "";
	Action? _done;
	double _t;
	int _chars;
	double _openedAt;
	ImageTexture? _shade;
	Vector2 _shadeSize;
	int _textScale = 1;
	string[] _lines = [];
	double _auto;
	const double Cps = 120;

	public Card()
	{
		Visible = false;
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Stop;
		_title = new GlitchText { PxScale = 4, RowGap = 0 };
		AddChild(_title);
		_text = new RichTextLabel
		{
			BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
		};
		AddChild(_text);
		Resized += Layout;
	}

	/** `auto` > 0 closes it on its own after that many seconds (a key still closes it sooner). */
	public void Show(string title, IEnumerable<string> lines, Action done, string prompt = "press any key", double auto = 0)
	{
		_auto = auto;
		_title.Text = title;
		var t = title.Trim();
		(_title.Color, _title.SplitA, _title.SplitB) = t switch
		{
			"22:03" or "PURGED" => (Skin.Red, Skin.Cyan, Skin.Red),
			"NO SIGNAL" => (Skin.Amber, Skin.Cyan, Skin.Red),
			"GHOSTLINE" => (Skin.Ink, Skin.Cyan, Skin.Red),
			_ => (Skin.Cyan, Skin.Cyan, Skin.Red),
		};
		_title.RestSplit = t == "GHOSTLINE" ? 1 : 0;
		_title.StripeRow = t == "GHOSTLINE" ? 4 : -1;
		_lines = [.. lines];
		_prompt = prompt;
		_done = done;
		_t = 0;
		_openedAt = Time.GetTicksMsec() / 1000.0;
		Visible = true;
		Layout();
		_title.Kick(1f);
	}

	void Layout()
	{
		if (!Visible) return;
		var w = Size.X;
		var h = Size.Y;
		// Title: as big as fits, whole pixels only.
		_title.PxScale = 1;
		var tw = Math.Max(1, _title.Measure().X);
		_title.PxScale = Math.Clamp((int)(w * 0.5f / tw), 2, Math.Max(2, (int)(h / 62)));
		_title.StripeH = Math.Max(1, _title.PxScale / 3);
		var ts = _title.Measure();

		// Body: twice the size when it fits the screen comfortably, else 1x.
		var maxW = MathF.Round(Math.Min(w - 48, 520));
		_textScale = EstimateHeight(2, maxW) <= h * 0.5f ? 2 : 1;
		if (_textScale == 2) maxW = MathF.Round(Math.Min(w - 48, 760));
		var size = PixelFont.Size * _textScale;
		foreach (var n in new[] { "normal_font_size", "italics_font_size", "bold_font_size", "mono_font_size" })
			_text.AddThemeFontSizeOverride(n, size);
		_text.AddThemeConstantOverride("line_separation", 3 * _textScale);
		_text.AddThemeColorOverride("default_color", new Color(0.82f, 0.87f, 0.92f));
		_text.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
		_text.AddThemeConstantOverride("shadow_offset_x", _textScale);
		_text.AddThemeConstantOverride("shadow_offset_y", _textScale);
		_text.Text = "[center]" + string.Join("\n\n", _lines) + "[/center]";
		_text.VisibleCharacters = (int)(_t * Cps);
		_chars = _text.GetTotalCharacterCount();
		var textH = EstimateHeight(_textScale, maxW);
		var total = ts.Y + 18 * _textScale + textH;
		var top = MathF.Round(Math.Max(24, (h - total) / 2 - 10));
		_title.Position = new Vector2(MathF.Round((w - ts.X) / 2), top);
		_title.Size = ts;
		_text.Position = new Vector2(MathF.Round((w - maxW) / 2), top + ts.Y + 16 * _textScale);
		_text.Size = new Vector2(maxW, textH);
		_text.CustomMinimumSize = new Vector2(maxW, 0);
		QueueRedraw();
	}

	static readonly Regex Tags = new(@"\[/?[a-z]+(=[^\]]*)?\]");

	float EstimateHeight(int scale, float width)
	{
		var lh = (11 + 3) * scale;
		var lines = 0;
		foreach (var l in _lines)
		{
			lines += Skin.Wrap(PixelFont.Regular, Tags.Replace(l, ""), width - 8 * scale, scale).Count + 1;
		}
		return Math.Max(0, lines - 1) * lh + 11 * scale;
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		_t += delta;
		if (_auto > 0 && _t >= _auto)
		{
			Close();
			return;
		}
		var shown = (int)(_t * Cps);
		_text.VisibleCharacters = shown;
		var sz = Size;
		if (_shade == null || _shadeSize != sz) RebuildShade();
		QueueRedraw();
	}

	void RebuildShade()
	{
		_shadeSize = Size;
		var w = (int)Size.X;
		var h = (int)Size.Y;
		_shade = Skin.DitherTexture(w, h, (u, v) =>
		{
			var dx = (u - 0.5f) * 1.6f;
			var dy = (v - 0.5f) * 1.9f;
			return Math.Clamp(dx * dx + dy * dy - 0.25f, 0, 1);
		}, [0f, 0.35f, 0.65f, 1f]);
	}

	public override void _Draw()
	{
		var ci = GetCanvasItem();
		var w = Size.X;
		var h = Size.Y;
		Skin.Rect(ci, new Rect2(0, 0, w, h), new Color(0.006f, 0.01f, 0.018f, 0.93f));
		if (_shade != null) DrawTexture(_shade, Vector2.Zero, new Color(0, 0, 0, 0.9f));
		var now = Time.GetTicksMsec() / 1000f;
		// The eye's frame.
		Skin.Brackets(ci, new Rect2(10, 10, w - 20, h - 20), Skin.A(Skin.Cyan, 0.25f), 10);
		if (_title.StripeRow >= 0)
		{
			// The logo's line runs on out to the edges of the screen.
			var s = _title.PxScale;
			var ly = _title.Position.Y + _title.StripeRow * s + (s - _title.StripeH) / 2;
			var lx0 = _title.Position.X - 3;
			var lx1 = _title.Position.X + _title.Measure().X + 3;
			Skin.Rect(ci, 0, ly, lx0, _title.StripeH, Skin.A(Skin.Cyan, 0.3f));
			Skin.Rect(ci, lx1, ly, w - lx1, _title.StripeH, Skin.A(Skin.Cyan, 0.3f));
		}
		// A rule under the title.
		var ty = _title.Position.Y + _title.Measure().Y + 7 * _textScale;
		var rw = MathF.Round(Math.Min(w * 0.4f, 260));
		var rx = MathF.Round((w - rw) / 2);
		Skin.Rect(ci, rx, ty, rw, 1, Skin.A(_title.Color, 0.25f));
		Skin.Rect(ci, rx + rw / 2 - 8, ty, 16, 1, Skin.A(_title.Color, 0.8f));

		if (_auto <= 0 && _text.VisibleCharacters >= _chars && _chars >= 0)
		{
			var a = 0.55f + 0.45f * MathF.Sin(now * 4f);
			var lw = Skin.Width(PixelFont.Regular, _prompt) + 10;
			var x = MathF.Round((w - lw) / 2);
			var y = MathF.Round(Math.Min(h - 32, _text.Position.Y + _text.Size.Y + 18 * _textScale));
			Skin.Bitmap(ci, new Vector2(x, y + 1), "#..|##.|###|##.|#..", Skin.A(Skin.Cyan, a));
			Skin.Text(ci, PixelFont.Regular, new Vector2(x + 8, y), _prompt, Skin.A(Skin.Dim, 0.6f + 0.4f * a));
		}
	}

	public override void _Input(InputEvent e)
	{
		if (!Visible || !e.IsPressed() || e.IsEcho() || e is InputEventMouseMotion or InputEventJoypadMotion) return;
		GetViewport().SetInputAsHandled();
		if (Time.GetTicksMsec() / 1000.0 - _openedAt < 0.25) return;
		Close();
	}

	void Close()
	{
		Visible = false;
		var cb = _done;
		_done = null;
		cb?.Invoke();
	}
}
