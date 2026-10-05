using System;
using System.Collections.Generic;
using Ghostline.Sim;
using Ghostline.View;
using Godot;

namespace Ghostline.Ui;

/**
 * Everything drawn crisp over the pixel world: the clock and the pressure meters, the host you're
 * in, the AI's voice, bubbles over people's heads, toasts, hints, menus and full-screen cards.
 *
 * Crispness: the project stretches the canvas (canvas_items, 1280x720 base, expand), which would
 * put pixel type at fractional sizes. So this layer undoes the stretch and applies its own whole
 * number scale instead: one UI pixel is exactly `UiScale` x `UiScale` screen pixels, chosen from the
 * real window height (about 480 UI pixels tall: 2 at 720p to 1200p, 3 at 1440p, 4 at 2160p).
 * Everything under `Root` is laid out in UI pixels; positions from the world view (canvas
 * coordinates) go through `CanvasToUi`.
 */
public partial class Hud : CanvasLayer
{
	public static readonly Color Cyan = Skin.Cyan;
	public static readonly Color Amber = Skin.Amber;
	public static readonly Color Red = Skin.Red;
	public static readonly Color Dim = Skin.Dim;

	/** Screen pixels per UI pixel (a whole number). */
	public static int UiScale { get; private set; } = 2;

	Control _root = null!, _world = null!;
	StatusPanel _status = null!;
	PurgeBanner _purge = null!;
	EjectBanner _eject = null!;
	MarkerLayer _markers = null!;
	HostPanel _host = null!;
	AiFeed _ai = null!;
	VBoxContainer _toasts = null!;
	HintBar _hint = null!;
	CommsPanel _comms = null!;
	Control _bubbles = null!;
	FootageOverlay _footage = null!;
	ColorRect _flash = null!;
	WorldView? _view;
	readonly List<BubbleItem> _bubbleList = [];
	int _forcedScale;

	public Menu Menu { get; private set; } = null!;
	public Card Card { get; private set; } = null!;
	public TitleScreen Title { get; private set; } = null!;
	public Theme Theme { get; private set; } = null!;
	/** The UI-pixel root (its size is the window in UI pixels). */
	public Control Root => _root;

	public override void _Ready()
	{
		Layer = 10;
		if (Main.Args.TryGetValue("ui-scale", out var us) && int.TryParse(us, out var forced)) _forcedScale = forced;
		Theme = Skin.MakeTheme();
		_root = new Control { Theme = Theme, MouseFilter = Control.MouseFilterEnum.Ignore };
		AddChild(_root);
		Fit();

		// Everything that belongs to the world view (hidden for cards, footage and the title).
		_world = Full(new Control { MouseFilter = Control.MouseFilterEnum.Ignore });
		_root.AddChild(_world);
		_markers = Full(new MarkerLayer());
		_world.AddChild(_markers);
		_bubbles = Full(new Control { MouseFilter = Control.MouseFilterEnum.Ignore });
		_world.AddChild(_bubbles);

		_status = new StatusPanel { Position = new Vector2(8, 8) };
		_world.AddChild(_status);

		// Under the clock, clear of its LOCKDOWN tag, on a dark plate so it reads over anything.
		_objective = new PanelContainer { Position = new Vector2(8, 80), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
		_objective.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = new Color(0.008f, 0.014f, 0.024f, 0.8f), ContentMarginLeft = 5, ContentMarginRight = 5, ContentMarginTop = 3, ContentMarginBottom = 4,
			BorderWidthLeft = 1, BorderColor = Skin.A(Skin.Amber, 0.8f),
		});
		var lines = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		lines.AddThemeConstantOverride("separation", 2);
		_objective.AddChild(lines);
		var head = Text("OBJECTIVE", 10, Skin.Amber);
		head.AddThemeFontOverride("font", PixelFont.Micro);
		lines.AddChild(head);
		_objectiveText = Text("", 12, Skin.Ink);
		_objectiveText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_objectiveText.CustomMinimumSize = new Vector2(132, 0);
		_objectiveText.AddThemeColorOverride("font_shadow_color", Skin.Shadow);
		_objectiveText.AddThemeConstantOverride("shadow_offset_x", 1);
		_objectiveText.AddThemeConstantOverride("shadow_offset_y", 1);
		lines.AddChild(_objectiveText);
		_world.AddChild(_objective);

		_comms = new CommsPanel { Visible = false };
		_comms.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_comms.OffsetTop = 8;
		_world.AddChild(_comms);

		_purge = new PurgeBanner { Visible = false };
		_purge.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		(_purge.OffsetLeft, _purge.OffsetRight, _purge.OffsetTop, _purge.OffsetBottom) = (-104, 104, 64, 92);
		_world.AddChild(_purge);

		_eject = new EjectBanner { Visible = false };
		_eject.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		(_eject.OffsetLeft, _eject.OffsetRight, _eject.OffsetTop, _eject.OffsetBottom) = (-80, 80, 64, 94);
		_world.AddChild(_eject);

		_host = new HostPanel();
		_host.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
		_host.OffsetLeft = 8;
		_world.AddChild(_host);

		_ai = new AiFeed();
		_ai.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		_ai.OffsetTop = 8;
		_world.AddChild(_ai);

		_toasts = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End, MouseFilter = Control.MouseFilterEnum.Ignore };
		_toasts.AddThemeConstantOverride("separation", 3);
		_toasts.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
		(_toasts.OffsetLeft, _toasts.OffsetRight, _toasts.OffsetTop, _toasts.OffsetBottom) = (-300, -8, -260, -21);
		_world.AddChild(_toasts);

		_hint = new HintBar();
		_hint.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
		(_hint.OffsetLeft, _hint.OffsetRight, _hint.OffsetTop, _hint.OffsetBottom) = (0, 0, -16, -3);
		_world.AddChild(_hint);

		_footage = Full(new FootageOverlay { Visible = false });
		_root.AddChild(_footage);
		_flash = Full(new ColorRect { Color = new Color(1, 1, 1, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
		_root.AddChild(_flash);

		Title = Full(new TitleScreen());
		_root.AddChild(Title);
		Menu = new Menu(Theme);
		_root.AddChild(Menu);
		Card = new Card();
		_root.AddChild(Card);
	}

	static T Full<T>(T c) where T : Control
	{
		c.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		return c;
	}

	public override void _Process(double delta) => Fit();

	/** Undo the canvas stretch and scale by a whole number instead; size the root in UI pixels. */
	void Fit()
	{
		var win = GetTree().Root.Size;
		if (win.X <= 0 || win.Y <= 0) return;
		var k = _forcedScale > 0 ? _forcedScale : Math.Max(1, (int)MathF.Round(win.Y / 480f));
		UiScale = k;
		var stretch = GetViewport().GetFinalTransform();
		Transform = stretch.AffineInverse() * Transform2D.Identity.Scaled(new Vector2(k, k));
		var size = new Vector2(win.X / k, win.Y / k);
		if (_root.Size != size)
		{
			_root.Position = Vector2.Zero;
			_root.Size = size;
		}
	}

	/** A point in canvas coordinates (what the world view reports) to UI pixels. */
	public Vector2 CanvasToUi(Vector2 canvas) => Transform.AffineInverse() * canvas;

	/** Kept for older callers: a label in the pixel type (size 30+ is the display face at 2x). */
	public static Label Text(string s, int size, Color col)
	{
		var l = new Label { Text = s, MouseFilter = Control.MouseFilterEnum.Ignore };
		var (font, scale) = size >= 30 ? (PixelFont.Display, 2) : size >= 20 ? (PixelFont.Display, 1) : (PixelFont.Regular, 1);
		l.AddThemeFontOverride("font", font);
		l.AddThemeFontSizeOverride("font_size", PixelFont.Size * scale);
		l.AddThemeColorOverride("font_color", col);
		return l;
	}

	/** Per frame: clock, meters, host panel, and age the bubbles and the AI's lines. */
	public void Sync(Night n, WorldView view, double delta)
	{
		_view = view;
		var dt = (float)delta;
		_status.Set(n);
		_purge.Set(n.PurgeTicks);
		_host.Set(n);
		_ai.Tick(dt, Card.Visible, _root.Size.X);
		_comms.Tick(dt, _root.Size.X);
		_hint.Visible = !Menu.Visible && !Card.Visible;

		for (var i = _bubbleList.Count - 1; i >= 0; i--)
		{
			var b = _bubbleList[i];
			b.Age += dt;
			var a = n.Agents[b.Agent];
			if (b.Age > 4.2f || !a.Present)
			{
				b.QueueFree();
				_bubbleList.RemoveAt(i);
				continue;
			}
			var p = CanvasToUi(view.ScreenOfAgent(a));
			// Someone off screen says nothing here (your own host is always heard, pinned to the edge).
			if (!b.Host && !new Rect2(Vector2.Zero, _root.Size).Grow(-8).HasPoint(p))
			{
				b.Modulate = Colors.Transparent;
				continue;
			}
			var pos = new Vector2(MathF.Round(p.X - b.Size.X / 2), MathF.Round(p.Y - b.Size.Y - 4));
			pos.X = Math.Clamp(pos.X, 4, Math.Max(4, _root.Size.X - b.Size.X - 4));
			pos.Y = Math.Clamp(pos.Y, 4, Math.Max(4, _root.Size.Y - b.Size.Y - 8));
			b.Position = pos;
			b.TailX = p.X - pos.X;
			var pop = Math.Clamp(b.Age / 0.08f, 0, 1);
			b.Modulate = new Color(1, 1, 1, Math.Clamp((4.2f - b.Age) * 2f, 0, 1) * pop);
			b.QueueRedraw();
		}
	}

	public void Hint(string s) => _hint.Text = s;

	/** Where the HUD points this frame (canvas coordinates, converted here). */
	public void Markers(IEnumerable<HudMarker> marks)
	{
		var ui = new List<HudMarker>();
		foreach (var m in marks) ui.Add(m with { At = CanvasToUi(m.At) });
		_markers.Set(ui);
	}

	/** The key prompt by whatever you can use (null hides it). */
	public void Prompt(Vector2? canvas, string key = "", string text = "") =>
		_markers.Prompt(canvas is { } c ? CanvasToUi(c) : null, key, text);

	/** The aim reticle at the mouse (null hides it). */
	public void Reticle(Vector2? canvas, bool armed, float ready) =>
		_markers.Reticle(canvas is { } c ? CanvasToUi(c) : null, armed, ready);

	/** Your host is down: how much of the window to jump out is left (below 0 hides it). */
	public void Ejected(float left) => _eject.Set(left);

	/** The CCTV readout over the footage: camera, timestamp, and the tag on the shooter. */
	public void Footage(string? text, Vector2? tagAt = null, string tag = "")
	{
		_footage.Visible = text != null;
		_footage.Readout = text ?? "";
		_footage.Tag = tagAt is { } p ? CanvasToUi(p) : null;
		_footage.TagText = tag;
		if (_view != null)
		{
			var a = CanvasToUi(_view.ScreenOf(Vector3.Zero));
			var b = CanvasToUi(_view.ScreenOf(Vector3.Up));
			_footage.Metre = Math.Abs(a.Y - b.Y);
		}
	}

	public void Flash(float strength)
	{
		_flash.Color = new Color(1, 1, 1, strength);
		var tw = _flash.CreateTween();
		tw.TweenProperty(_flash, "color:a", 0f, 0.5);
	}

	public void Comms(string s) => _comms.Say(s);

	/** The standing goal, under the clock (empty hides it). */
	public void Objective(string s)
	{
		_objectiveText.Text = s;
		_objective.Visible = s != "";
	}

	PanelContainer _objective = null!;
	Label _objectiveText = null!;

	public void Bubble(int agent, string text, Color col)
	{
		for (var i = _bubbleList.Count - 1; i >= 0; i--)
			if (_bubbleList[i].Agent == agent)
			{
				_bubbleList[i].QueueFree();
				_bubbleList.RemoveAt(i);
			}
		var b = new BubbleItem(agent, text, col, col == Cyan);
		_bubbles.AddChild(b);
		_bubbleList.Add(b);
	}

	/** The AI speaks: a typed line in the corner. */
	public void Ai(string text) => _ai.Add(text);

	public void Toast(string text, Color col)
	{
		var t = new ToastItem(text, col, Math.Clamp(_root.Size.X * 0.36f, 180, 260));
		_toasts.AddChild(t);
		while (_toasts.GetChildCount() > 5) _toasts.GetChild(0).Free();
	}

	public void ClearTransient()
	{
		foreach (var b in _bubbleList) b.QueueFree();
		_bubbleList.Clear();
		_ai.Clear();
		foreach (var c in _toasts.GetChildren()) c.QueueFree();
		_comms.Clear();
		_markers.Set([]);
		_markers.Prompt(null);
		_eject.Set(-1);
	}

	public void SetWorldUiVisible(bool on) => _world.Visible = on;
}
