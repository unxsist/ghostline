using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Ui;

/**
 * A modal list-and-reader: entries on the left (keyboard, mouse or pad), the selected entry's text
 * on the right. Used for reading a mind, a terminal's mail, the case board, the mesh and help.
 */
public partial class Menu : PanelContainer
{
	readonly Label _title;
	readonly VBoxContainer _list;
	readonly RichTextLabel _body;
	readonly Label _foot;
	Action? _onClose;

	/** An entry shows `Open()` when focused; pressing it runs `Activate` (or just shows it). */
	public sealed record Entry(string Label, Func<string> Open, Color? Color = null, Action? Activate = null);

	public Menu(Theme theme)
	{
		Theme = theme;
		Visible = false;
		SetAnchorsPreset(LayoutPreset.Center);
		CustomMinimumSize = new Vector2(980, 560);
		OffsetLeft = -490;
		OffsetRight = 490;
		OffsetTop = -280;
		OffsetBottom = 280;
		var v = new VBoxContainer();
		v.AddThemeConstantOverride("separation", 10);
		AddChild(v);
		_title = Hud.Text("", 22, Hud.Cyan);
		v.AddChild(_title);
		var h = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
		h.AddThemeConstantOverride("separation", 16);
		v.AddChild(h);
		var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(330, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
		h.AddChild(scroll);
		_list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_list.AddThemeConstantOverride("separation", 4);
		scroll.AddChild(_list);
		_body = new RichTextLabel { BbcodeEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, ScrollFollowing = false };
		_body.AddThemeFontSizeOverride("normal_font_size", 17);
		_body.AddThemeFontSizeOverride("bold_font_size", 17);
		h.AddChild(_body);
		_foot = Hud.Text("Esc / B to close", 13, Hud.Dim);
		v.AddChild(_foot);
	}

	public bool Open(string title, IReadOnlyList<Entry> entries, string empty = "", Action? onClose = null, string foot = "Esc / B to close")
	{
		_title.Text = title;
		_foot.Text = foot;
		_onClose = onClose;
		foreach (var c in _list.GetChildren()) c.QueueFree();
		_body.Text = entries.Count == 0 ? empty : "";
		Button? first = null;
		foreach (var e in entries)
		{
			var b = new Button { Text = e.Label, Alignment = HorizontalAlignment.Left, ClipText = true, CustomMinimumSize = new Vector2(310, 0) };
			if (e.Color is { } col) b.AddThemeColorOverride("font_color", col);
			b.FocusEntered += () => _body.Text = e.Open();
			b.Pressed += () =>
			{
				if (e.Activate != null) e.Activate();
				else _body.Text = e.Open();
			};
			b.MouseEntered += b.GrabFocus;
			_list.AddChild(b);
			first ??= b;
		}
		Visible = true;
		if (first != null) first.CallDeferred(Control.MethodName.GrabFocus);
		return true;
	}

	public void Close()
	{
		if (!Visible) return;
		Visible = false;
		var cb = _onClose;
		_onClose = null;
		cb?.Invoke();
	}

	public override void _Input(InputEvent e)
	{
		if (!Visible) return;
		if (e.IsActionPressed("ui_cancel") || e.IsActionPressed("menu_close"))
		{
			Close();
			GetViewport().SetInputAsHandled();
		}
	}
}

/**
 * A full-screen card: title and lines typed out on black (the briefing, your death, the reset,
 * the demo's end). Any key finishes the typing, then closes it.
 */
public partial class Card : ColorRect
{
	readonly Label _title;
	readonly RichTextLabel _text;
	readonly Label _prompt;
	Action? _done;
	double _t;
	int _chars;
	double _openedAt;

	public Card()
	{
		Color = new Color(0.01f, 0.015f, 0.025f, 0.94f);
		Visible = false;
		SetAnchorsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Stop;
		var v = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		v.SetAnchorsPreset(LayoutPreset.FullRect);
		v.OffsetLeft = 180;
		v.OffsetRight = -180;
		v.AddThemeConstantOverride("separation", 22);
		AddChild(v);
		_title = Hud.Text("", 40, Hud.Cyan);
		_title.HorizontalAlignment = HorizontalAlignment.Center;
		v.AddChild(_title);
		_text = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, CustomMinimumSize = new Vector2(900, 0) };
		_text.AddThemeFontSizeOverride("normal_font_size", 20);
		_text.AddThemeFontSizeOverride("italics_font_size", 20);
		_text.AddThemeColorOverride("default_color", new Color(0.85f, 0.9f, 0.96f));
		_text.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
		v.AddChild(_text);
		_prompt = Hud.Text("", 14, Hud.Dim);
		_prompt.HorizontalAlignment = HorizontalAlignment.Center;
		v.AddChild(_prompt);
	}

	public void Show(string title, IEnumerable<string> lines, Action done, string prompt = "press any key")
	{
		_title.Text = title;
		_text.Text = "[center]" + string.Join("\n\n", lines) + "[/center]";
		_text.VisibleCharacters = 0;
		_chars = _text.GetTotalCharacterCount();
		_prompt.Text = "";
		_prompt.SetMeta("text", prompt);
		_done = done;
		_t = 0;
		_openedAt = Time.GetTicksMsec() / 1000.0;
		Visible = true;
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		_t += delta;
		var shown = (int)(_t * 45);
		_text.VisibleCharacters = shown;
		if (shown >= _chars) _prompt.Text = (string)_prompt.GetMeta("text");
	}

	public override void _Input(InputEvent e)
	{
		if (!Visible || !e.IsPressed() || e.IsEcho() || e is InputEventMouseMotion or InputEventJoypadMotion) return;
		GetViewport().SetInputAsHandled();
		if (Time.GetTicksMsec() / 1000.0 - _openedAt < 0.35) return;
		if (_text.VisibleCharacters < _chars)
		{
			_t = _chars / 45.0 + 0.01;
			return;
		}
		Visible = false;
		var cb = _done;
		_done = null;
		cb?.Invoke();
	}
}
