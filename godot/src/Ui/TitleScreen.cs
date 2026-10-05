using System;
using Godot;

namespace Ghostline.Ui;

/**
 * The title, over the live world: the GHOSTLINE logo in hand-drawn display type (split and
 * glitching now and then, a signal line running under it), the tagline, and a short menu that
 * works with keys, mouse and pad. The background stays mostly see-through: a dithered shade
 * darkens the left and the edges so the type reads over whatever the camera drifts past.
 */
public partial class TitleScreen : Control
{
	Action? _onBegin;
	readonly GlitchText _logo;
	readonly VBoxContainer _items;
	readonly Button _begin, _controls, _quit;
	readonly PanelContainer _help;
	readonly ScrollContainer _helpScroll;
	ImageTexture? _shade;
	Vector2 _shadeSize;
	float _t;
	float _leaving = -1;
	float _x0, _lineY, _tagY;
	const string Tagline = "You have no body. You have until dawn.";
	int TagScale => _logo.PxScale >= 5 ? 2 : 1;

	public TitleScreen()
	{
		Visible = false;
		MouseFilter = MouseFilterEnum.Stop;
		_logo = new GlitchText { Text = "GHOSTLINE", Color = Skin.Ink, Bursts = true, RestSplit = 1 };
		AddChild(_logo);

		_help = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Stop };
		_helpScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
		_help.AddChild(_helpScroll);
		var help = new RichTextLabel
		{
			BbcodeEnabled = true, FitContent = true, ScrollActive = false, Text = Game.Controls.Help,
			MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		_helpScroll.AddChild(help);

		_items = new VBoxContainer();
		_items.AddThemeConstantOverride("separation", 3);
		AddChild(_items);
		_begin = Item("Begin the night");
		_controls = Item("Controls");
		_quit = Item("Quit");
		_begin.Pressed += Begin;
		_controls.Pressed += () =>
		{
			_help.Visible = !_help.Visible;
			Layout();
		};
		_quit.Pressed += () => GetTree().Quit();
		AddChild(_help);
		Resized += Layout;
	}

	Button Item(string text)
	{
		var b = new Button { Text = text.ToUpperInvariant(), ThemeTypeVariation = "BigButton", Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(150, 0) };
		b.MouseEntered += b.GrabFocus;
		b.FocusEntered += () => QueueRedraw();
		_items.AddChild(b);
		return b;
	}

	/** Show the title; `onBegin` runs when the player begins the night (the title has closed). */
	public void Open(Action onBegin)
	{
		_onBegin = onBegin;
		_leaving = -1;
		_t = 0;
		Modulate = Colors.White;
		_help.Visible = false;
		Visible = true;
		Layout();
		_logo.Kick(1.2f);
		_begin.CallDeferred(Control.MethodName.GrabFocus);
	}

	public void Close()
	{
		Visible = false;
		_leaving = -1;
		_help.Visible = false;
	}

	void Begin()
	{
		if (_leaving >= 0) return;
		_leaving = 0;
		_logo.Kick(1.4f);
	}

	void Layout()
	{
		if (!Visible) return;
		var w = Size.X;
		var h = Size.Y;
		_x0 = MathF.Round(Math.Max(16, w * 0.085f));
		_logo.PxScale = 1;
		var lw = _logo.Measure().X;
		_logo.PxScale = Math.Clamp((int)(w * 0.52f / lw), 3, Math.Max(3, (int)(h * 0.16f / 9)));
		_logo.RowGap = 0;
		_logo.StripeRow = 4;
		_logo.StripeH = Math.Max(1, _logo.PxScale / 3);
		var ls = _logo.Measure();
		var top = MathF.Round(h * 0.25f);
		_logo.Position = new Vector2(_x0, top);
		_logo.Size = ls;
		var s = _logo.PxScale;
		_lineY = top + 4 * s + (s - _logo.StripeH) / 2;
		_tagY = top + ls.Y + Math.Max(8, s * 2);
		_items.Position = new Vector2(_x0 - 12, MathF.Round(_tagY + 14 * TagScale + 22));
		_items.Size = new Vector2(170, 0);
		// Controls: a panel over the right of the screen, scrolling if the window is short.
		var hw = MathF.Round(Math.Min(w - 40, 470));
		var hh = MathF.Round(Math.Min(h - 56, 340));
		var hx = MathF.Round(Math.Max((w - hw) / 2, Math.Min(w - hw - 20, _x0 + 200)));
		_help.Position = new Vector2(hx, MathF.Round((h - hh) / 2));
		_help.Size = new Vector2(hw, hh);
		_helpScroll.CustomMinimumSize = new Vector2(hw - 16, hh - 12);
		QueueRedraw();
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		var dt = (float)delta;
		_t += dt;
		if (_shade == null || _shadeSize != Size) RebuildShade();
		// With the controls open, the logo steps back.
		_logo.Modulate = new Color(1, 1, 1, Mathf.MoveToward(_logo.Modulate.A, _help.Visible ? 0.15f : 1f, dt * 6));
		if (_leaving >= 0)
		{
			_leaving += dt;
			Modulate = new Color(1, 1, 1, Math.Clamp(1 - _leaving / 0.5f, 0, 1));
			if (_leaving >= 0.5f)
			{
				Visible = false;
				Modulate = Colors.White;
				_leaving = -1;
				var cb = _onBegin;
				_onBegin = null;
				cb?.Invoke();
				return;
			}
		}
		QueueRedraw();
	}

	void RebuildShade()
	{
		_shadeSize = Size;
		_shade = Skin.DitherTexture((int)Size.X, (int)Size.Y, (u, v) =>
		{
			var left = MathF.Pow(Math.Clamp(1.15f - u * 1.5f, 0, 1), 1.1f);
			var dx = (u - 0.5f) * 1.7f;
			var dy = (v - 0.5f) * 2.0f;
			var vignette = Math.Clamp(dx * dx + dy * dy - 0.45f, 0, 1) * 1.2f;
			var bottom = Math.Clamp((v - 0.78f) * 3f, 0, 1) * 0.7f;
			return Math.Max(left, Math.Max(vignette, bottom));
		}, [0f, 0.3f, 0.55f, 0.75f, 0.9f]);
	}

	public override void _Draw()
	{
		var ci = GetCanvasItem();
		var w = Size.X;
		var h = Size.Y;
		if (_shade != null) DrawTexture(_shade, Vector2.Zero, new Color(0.004f, 0.008f, 0.016f, 1));

		// The line: a signal running the width of the screen and threaded through the letters (the
		// logo draws its own stretch of it), a pulse travelling along it.
		var ls = _logo.Measure();
		var y = _lineY;
		var th = _logo.StripeH;
		Skin.Rect(ci, 0, y, _x0 - 3, th, Skin.A(Skin.Cyan, 0.35f));
		Skin.Rect(ci, _x0 + ls.X + 3, y, w - _x0 - ls.X - 3, th, Skin.A(Skin.Cyan, 0.2f));
		var pulse = (_t * 220f) % (w + 300) - 150;
		for (var i = 0; i < 60; i++)
		{
			var px = MathF.Round(pulse - i);
			if (px >= _x0 - 3 && px < _x0 + ls.X + 3) continue;
			Skin.Rect(ci, px, y, 1, th, Skin.A(Skin.Cyan, (1 - i / 60f) * 0.9f));
		}

		// The tagline, typed in once.
		var ts = TagScale;
		var shown = Math.Clamp((int)((_t - 0.4f) * 30), 0, Tagline.Length);
		Skin.Text(ci, PixelFont.Italic, new Vector2(_x0, _tagY), Tagline[..shown], Skin.A(Skin.Ink, 0.94f * _logo.Modulate.A), ts, Skin.A(Skin.Shadow, 0.75f * _logo.Modulate.A));
		if (shown < Tagline.Length && (int)(_t * 8) % 2 == 0)
			Skin.Rect(ci, _x0 + Skin.Width(PixelFont.Italic, Tagline[..shown], ts) + ts, _tagY, 4 * ts, 7 * ts, Skin.Cyan);

		// Small print.
		Skin.Text(ci, PixelFont.Micro, new Vector2(_x0, h - 26), "AN EARLY DEMO", Skin.A(Skin.Ink, 0.75f));
		Skin.Text(ci, PixelFont.Micro, new Vector2(_x0, h - 17), "FLOOR 99 · THE LANTERN · PORT OSSIAN", Skin.A(Skin.Faint, 0.9f));
		var status = "OREAD · ADVISORY MODE · SABBATH LOCK ENGAGED";
		var sw = Skin.Width(PixelFont.Micro, status);
		Skin.Text(ci, PixelFont.Micro, new Vector2(w - 16 - sw - 6, h - 17), status, Skin.A(Skin.Faint, 0.9f));
		if ((int)(_t * 2) % 2 == 0) Skin.Rect(ci, w - 16 - 3, h - 17, 3, 5, Skin.A(Skin.Cyan, 0.8f));
		Skin.Hints(ci, "↑↓ choose · Enter select", w - 16 - Skin.Hints(ci, "↑↓ choose · Enter select", 0, 0, Skin.Cyan, Skin.Dim, false) / 2, h - 30, Skin.A(Skin.Cyan, 0.6f), Skin.A(Skin.Dim, 0.8f));
		Skin.Brackets(ci, new Rect2(8, 8, w - 16, h - 16), Skin.A(Skin.Cyan, 0.22f), 10);
	}

	public override void _Input(InputEvent e)
	{
		if (!Visible) return;
		if (_help.Visible && (e.IsActionPressed("ui_cancel") || e.IsActionPressed("menu_close")))
		{
			_help.Visible = false;
			_controls.GrabFocus();
			GetViewport().SetInputAsHandled();
		}
	}
}
