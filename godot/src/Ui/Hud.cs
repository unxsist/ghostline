using System;
using System.Collections.Generic;
using Ghostline.Sim;
using Ghostline.View;
using Godot;

namespace Ghostline.Ui;

/**
 * Everything drawn crisp over the pixel world: the clock and the pressure meters, the host you're
 * in, the AI's voice, bubbles over people's heads, toasts, hints, menus and full-screen cards.
 */
public partial class Hud : CanvasLayer
{
	public static readonly Color Cyan = new(0.45f, 0.95f, 1f);
	public static readonly Color Amber = new(1f, 0.72f, 0.3f);
	public static readonly Color Red = new(1f, 0.32f, 0.3f);
	public static readonly Color Dim = new(0.62f, 0.7f, 0.8f);

	Control _root = null!;
	Label _clock = null!, _loop = null!, _purge = null!, _hint = null!, _comms = null!;
	Meter _alert = null!, _trace = null!;
	Label _hostName = null!, _hostInfo = null!;
	PanelContainer _hostPanel = null!;
	VBoxContainer _aiBox = null!, _toasts = null!;
	Control _bubbles = null!;
	Label _footage = null!, _footageTag = null!;
	ColorRect _flash = null!;
	public Menu Menu { get; private set; } = null!;
	public Card Card { get; private set; } = null!;
	readonly List<(Label Label, int Agent, float Age)> _bubbleList = [];
	readonly List<(RichTextLabel Label, string Text, float Age)> _aiLines = [];
	public Theme Theme { get; private set; } = null!;

	public override void _Ready()
	{
		Layer = 10;
		Theme = MakeTheme();
		_root = new Control { Theme = Theme, MouseFilter = Control.MouseFilterEnum.Ignore };
		_root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(_root);

		_bubbles = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		_bubbles.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_root.AddChild(_bubbles);

		// Top: the clock, the loop, the pressure.
		var top = new HBoxContainer { Position = new Vector2(24, 16) };
		top.AddThemeConstantOverride("separation", 22);
		_root.AddChild(top);
		_clock = Text("22:00", 34, Colors.White);
		top.AddChild(_clock);
		var meters = new VBoxContainer();
		meters.AddThemeConstantOverride("separation", 4);
		top.AddChild(meters);
		_loop = Text("LOOP 1", 13, Dim);
		meters.AddChild(_loop);
		_alert = new Meter("ALERT", Amber);
		meters.AddChild(_alert);
		_trace = new Meter("TRACE", Cyan);
		meters.AddChild(_trace);
		_purge = Text("", 22, Red);
		top.AddChild(_purge);

		_comms = Text("", 17, new Color(0.8f, 0.9f, 1f));
		_comms.HorizontalAlignment = HorizontalAlignment.Center;
		_comms.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_comms.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_comms.OffsetLeft = -360;
		_comms.OffsetRight = 360;
		_comms.OffsetTop = 92;
		_root.AddChild(_comms);

		// Bottom left: whose eyes you're behind.
		_hostPanel = new PanelContainer();
		_hostPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
		_hostPanel.OffsetLeft = 20;
		_hostPanel.OffsetTop = -138;
		_hostPanel.OffsetBottom = -46;
		_hostPanel.OffsetRight = 360;
		_root.AddChild(_hostPanel);
		var hv = new VBoxContainer();
		_hostPanel.AddChild(hv);
		_hostName = Text("", 20, Cyan);
		_hostInfo = Text("", 14, Dim);
		hv.AddChild(_hostName);
		hv.AddChild(_hostInfo);

		// Right: the AI.
		_aiBox = new VBoxContainer { CustomMinimumSize = new Vector2(400, 0) };
		_aiBox.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		_aiBox.OffsetLeft = -430;
		_aiBox.OffsetTop = 20;
		_aiBox.OffsetRight = -24;
		_aiBox.AddThemeConstantOverride("separation", 8);
		_root.AddChild(_aiBox);

		_toasts = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
		_toasts.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
		_toasts.OffsetLeft = -460;
		_toasts.OffsetTop = -260;
		_toasts.OffsetRight = -24;
		_toasts.OffsetBottom = -70;
		_root.AddChild(_toasts);

		_hint = Text("", 14, Dim);
		_hint.HorizontalAlignment = HorizontalAlignment.Center;
		_hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		_hint.OffsetLeft = -420;
		_hint.OffsetRight = 420;
		_hint.OffsetTop = -32;
		_root.AddChild(_hint);

		_footage = Text("", 20, new Color(0.6f, 1f, 0.7f));
		_footage.Position = new Vector2(36, 28);
		_footage.Visible = false;
		_root.AddChild(_footage);
		_footageTag = Text("", 15, Amber);
		_footageTag.Visible = false;
		_root.AddChild(_footageTag);
		_flash = new ColorRect { Color = new Color(1, 1, 1, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
		_flash.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_root.AddChild(_flash);

		Menu = new Menu(Theme);
		_root.AddChild(Menu);
		Card = new Card();
		_root.AddChild(Card);
	}

	public static Label Text(string s, int size, Color col)
	{
		var l = new Label { Text = s, MouseFilter = Control.MouseFilterEnum.Ignore };
		l.AddThemeFontSizeOverride("font_size", size);
		l.AddThemeColorOverride("font_color", col);
		l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
		l.AddThemeConstantOverride("shadow_offset_x", 2);
		l.AddThemeConstantOverride("shadow_offset_y", 2);
		return l;
	}

	static Theme MakeTheme()
	{
		var t = new Theme { DefaultFontSize = 16 };
		var panel = new StyleBoxFlat
		{
			BgColor = new Color(0.04f, 0.06f, 0.09f, 0.88f), BorderColor = new Color(0.45f, 0.95f, 1f, 0.35f),
			ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10,
		};
		panel.SetBorderWidthAll(1);
		t.SetStylebox("panel", "PanelContainer", panel);
		var btn = new StyleBoxFlat { BgColor = new Color(0.08f, 0.11f, 0.15f, 0.9f), ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 5, ContentMarginBottom = 5 };
		var focus = (StyleBoxFlat)btn.Duplicate();
		focus.BgColor = new Color(0.1f, 0.3f, 0.36f, 0.95f);
		focus.BorderColor = Cyan;
		focus.SetBorderWidthAll(1);
		t.SetStylebox("normal", "Button", btn);
		t.SetStylebox("hover", "Button", focus);
		t.SetStylebox("pressed", "Button", focus);
		t.SetStylebox("focus", "Button", focus);
		t.SetColor("font_color", "Button", new Color(0.82f, 0.9f, 1f));
		t.SetColor("font_focus_color", "Button", Colors.White);
		t.SetColor("font_hover_color", "Button", Colors.White);
		t.SetConstant("h_separation", "Button", 8);
		t.SetColor("default_color", "RichTextLabel", new Color(0.85f, 0.9f, 0.95f));
		return t;
	}

	/** Per frame: clock, meters, host panel, and age the bubbles and the AI's lines. */
	public void Sync(Night n, WorldView view, double delta)
	{
		_clock.Text = n.Clock();
		_loop.Text = $"LOOP {n.Meta.Loop}";
		_alert.Value = n.Alert;
		_trace.Value = n.Trace;
		_alert.Visible = _trace.Visible = n.Phase == Phase.Night;
		_purge.Text = n.PurgeTicks >= 0 ? $"MESH PURGE {n.PurgeTicks / Night.TPS + 1}s" : n.Alert >= 60 ? "LOCKDOWN" : "";
		_purge.Modulate = new Color(1, 1, 1, n.PurgeTicks >= 0 ? 0.55f + 0.45f * MathF.Sin((float)Time.GetTicksMsec() / 90f) : 1);

		if (n.Ghost.Kind == HostKind.Camera)
		{
			_hostName.Text = $"CAMERA  {n.World.Cameras[n.Ghost.Index].Id}";
			_hostInfo.Text = "A/D to pan · Space to hop to someone in view";
		}
		else if (n.Host is { } h)
		{
			_hostName.Text = n.Ghost.InBody ? $"{h.Name}  (you)" : h.Name;
			var will = h.Def != null ? $" · will {h.Will}" : "";
			var armed = h.Armed ? " · ARMED" : "";
			var str = n.Ghost.Struggle > 0 ? $"\nRESISTING YOU: {n.Ghost.Struggle / Night.TPS + 1}s" : "";
			_hostInfo.Text = $"{h.Title} · {h.Role}{will}{armed}{str}";
			_hostInfo.AddThemeColorOverride("font_color", n.Ghost.Struggle > 0 ? Amber : Dim);
		}

		for (var i = _bubbleList.Count - 1; i >= 0; i--)
		{
			var (label, agent, age) = _bubbleList[i];
			age += (float)delta;
			var a = n.Agents[agent];
			if (age > 4.2f || !a.Present)
			{
				label.QueueFree();
				_bubbleList.RemoveAt(i);
				continue;
			}
			_bubbleList[i] = (label, agent, age);
			var p = view.ScreenOfAgent(a);
			label.Position = (p - new Vector2(label.Size.X / 2, label.Size.Y)).Round();
			label.Modulate = new Color(1, 1, 1, Math.Clamp((4.2f - age) * 2f, 0, 1));
		}
		for (var i = _aiLines.Count - 1; i >= 0; i--)
		{
			var (label, text, age) = _aiLines[i];
			if (!Card.Visible) age += (float)delta;
			label.VisibleCharacters = (int)(age * 38);
			label.Modulate = new Color(1, 1, 1, Math.Clamp((14f - age) / 2f, 0, 1));
			if (age > 14f)
			{
				label.QueueFree();
				_aiLines.RemoveAt(i);
			}
			else _aiLines[i] = (label, text, age);
		}
	}

	public void Hint(string s) => _hint.Text = s;

	/** The CCTV readout over the footage: camera, timestamp, and the tag on the shooter. */
	public void Footage(string? text, Vector2? tagAt = null, string tag = "")
	{
		_footage.Visible = text != null;
		_footage.Text = text ?? "";
		_footageTag.Visible = tagAt != null;
		if (tagAt is { } p)
		{
			_footageTag.Text = tag;
			_footageTag.Position = (p - new Vector2(_footageTag.Size.X / 2, 0)).Round();
		}
	}

	public void Flash(float strength)
	{
		_flash.Color = new Color(1, 1, 1, strength);
		var tw = _flash.CreateTween();
		tw.TweenProperty(_flash, "color:a", 0f, 0.5);
	}
	public void Comms(string s) => _comms.Text = s;

	public void Bubble(int agent, string text, Color col)
	{
		for (var i = _bubbleList.Count - 1; i >= 0; i--)
			if (_bubbleList[i].Agent == agent)
			{
				_bubbleList[i].Label.QueueFree();
				_bubbleList.RemoveAt(i);
			}
		var l = Text(text, 14, col);
		l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		l.HorizontalAlignment = HorizontalAlignment.Center;
		l.CustomMinimumSize = new Vector2(Math.Min(300, 40 + text.Length * 7), 0);
		l.Size = l.CustomMinimumSize;
		_bubbles.AddChild(l);
		_bubbleList.Add((l, agent, 0));
	}

	/** The AI speaks: a typed line in the corner. */
	public void Ai(string text)
	{
		var l = new RichTextLabel { BbcodeEnabled = false, FitContent = true, ScrollActive = false, Text = text, CustomMinimumSize = new Vector2(400, 0), VisibleCharacters = 0 };
		l.AddThemeColorOverride("default_color", Cyan);
		l.AddThemeFontSizeOverride("normal_font_size", 16);
		l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.9f));
		_aiBox.AddChild(l);
		_aiLines.Add((l, text, 0));
		while (_aiLines.Count > 3)
		{
			_aiLines[0].Label.QueueFree();
			_aiLines.RemoveAt(0);
		}
	}

	public void Toast(string text, Color col)
	{
		var p = new PanelContainer();
		var l = Text(text, 15, col);
		l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		l.CustomMinimumSize = new Vector2(400, 0);
		p.AddChild(l);
		_toasts.AddChild(p);
		var tw = p.CreateTween();
		tw.TweenInterval(4.5);
		tw.TweenProperty(p, "modulate:a", 0f, 0.8);
		tw.TweenCallback(Callable.From(p.QueueFree));
		while (_toasts.GetChildCount() > 5) _toasts.GetChild(0).Free();
	}

	public void ClearTransient()
	{
		foreach (var (l, _, _) in _bubbleList) l.QueueFree();
		_bubbleList.Clear();
		foreach (var (l, _, _) in _aiLines) l.QueueFree();
		_aiLines.Clear();
		foreach (var c in _toasts.GetChildren()) c.QueueFree();
		_comms.Text = "";
	}

	public void SetWorldUiVisible(bool on)
	{
		foreach (var c in _root.GetChildren())
			if (c is CanvasItem ci && c != Menu && c != Card && c != _footage && c != _footageTag && c != _flash) ci.Visible = on;
	}
}

/** A labelled 0..100 bar. */
public partial class Meter : HBoxContainer
{
	readonly ColorRect _fill;
	const int W = 150;

	public Meter(string name, Color col)
	{
		AddThemeConstantOverride("separation", 8);
		var l = Hud.Text(name, 12, Hud.Dim);
		l.CustomMinimumSize = new Vector2(48, 0);
		AddChild(l);
		var back = new ColorRect { Color = new Color(1, 1, 1, 0.1f), CustomMinimumSize = new Vector2(W, 8) };
		_fill = new ColorRect { Color = col, Size = new Vector2(0, 8) };
		back.AddChild(_fill);
		AddChild(back);
	}

	public int Value
	{
		set => _fill.Size = new Vector2(W * Math.Clamp(value, 0, 100) / 100f, 8);
	}
}
