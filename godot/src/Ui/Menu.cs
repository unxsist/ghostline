using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Ghostline.Ui;

/**
 * A modal list-and-reader: entries on the left (keyboard, mouse or pad), the selected entry's text
 * on the right. Used for reading a mind, a terminal's mail, the case board, the mesh and help.
 *
 * It dresses itself for what it shows (from the title, unless told): a terminal is an old green
 * mail client, a mind is an inner voice in italics, the case board is an evidence board with
 * pinned cards and red string, the pause menu is big type.
 */
public partial class Menu : Control
{
	public enum Look { Auto, Plain, Terminal, Mind, Board, Mesh, Pause }

	readonly ScrollContainer _scroll;
	readonly VBoxContainer _list;
	readonly RichTextLabel _body;
	readonly ScrollContainer _boardScroll;
	readonly BoardView _board;
	readonly Scanlines _scan;
	Action? _onClose;
	Look _look;
	string _title = "", _sub = "", _login = "", _foot = "", _host = "";
	int _mails, _unread;
	Rect2 _panel, _reader;
	readonly HashSet<string> _read = [];
	static readonly Regex MailHeader = new(@"^\[color=#9fb0c8\](.*?)\[/color\]\n\n", RegexOptions.Singleline);

	/** An entry shows `Open()` when focused; pressing it runs `Activate` (or just shows it). */
	public sealed record Entry(string Label, Func<string> Open, Color? Color = null, Action? Activate = null);

	public Menu(Theme theme)
	{
		Theme = theme;
		Visible = false;
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Stop;

		_scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
		AddChild(_scroll);
		_list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_list.AddThemeConstantOverride("separation", 1);
		_scroll.AddChild(_list);

		_body = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = false, SelectionEnabled = false, FocusMode = FocusModeEnum.None };
		AddChild(_body);

		_boardScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Visible = false };
		AddChild(_boardScroll);
		_board = new BoardView { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_boardScroll.AddChild(_board);

		_scan = new Scanlines();
		AddChild(_scan);
		Resized += Layout;
	}

	public bool Open(string title, IReadOnlyList<Entry> entries, string empty = "", Action? onClose = null, string foot = "Esc / B to close") =>
		Open(title, entries, Look.Auto, empty, onClose, foot);

	public bool Open(string title, IReadOnlyList<Entry> entries, Look look, string empty = "", Action? onClose = null, string foot = "Esc / B to close")
	{
		_look = look != Look.Auto ? look
			: title.StartsWith("INSIDE ") ? Look.Mind
			: title.StartsWith("CASE BOARD") ? Look.Board
			: title.StartsWith("THE MESH") ? Look.Mesh
			: title == "PAUSED" ? Look.Pause
			: title.Contains("//") || title.Contains("   [") ? Look.Terminal
			: Look.Plain;
		SplitTitle(title);
		_foot = foot;
		_onClose = onClose;
		foreach (var c in _list.GetChildren()) c.QueueFree();
		Style();

		_mails = _unread = 0;
		Button? first = null;
		var n = 0;
		foreach (var e in entries)
		{
			var isMail = e.Label.StartsWith("✉ ");
			if (isMail)
			{
				_mails++;
				if (!_read.Contains(Key(e))) _unread++;
			}
			var b = new Button { Alignment = HorizontalAlignment.Left, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
			if (isMail) n++;
			b.Text = LabelFor(e, n, isMail);
			b.ThemeTypeVariation = _look switch
			{
				Look.Terminal => "TermButton",
				Look.Pause or Look.Board => "BigButton",
				_ => "",
			};
			if (_look == Look.Pause || _look == Look.Board) b.Text = b.Text.ToUpperInvariant();
			if (_look == Look.Mind && e.Label.StartsWith("thought"))
			{
				b.AddThemeFontOverride("font", PixelFont.Italic);
				b.AddThemeColorOverride("font_color", Skin.Thought);
			}
			if (e.Color is { } col)
			{
				b.AddThemeColorOverride("font_color", col);
				if (_look != Look.Terminal)
				{
					b.AddThemeColorOverride("font_focus_color", col.Lerp(Colors.White, 0.35f));
					b.AddThemeColorOverride("font_hover_color", col.Lerp(Colors.White, 0.2f));
				}
			}
			var entry = e;
			var num = n;
			b.FocusEntered += () =>
			{
				Show(entry.Open(), entry);
				if (isMail && _read.Add(Key(entry)))
				{
					_unread--;
					b.Text = LabelFor(entry, num, true);
					QueueRedraw();
				}
			};
			b.Pressed += () =>
			{
				if (entry.Activate != null) entry.Activate();
				else Show(entry.Open(), entry);
			};
			b.MouseEntered += b.GrabFocus;
			_list.AddChild(b);
			first ??= b;
		}
		if (entries.Count == 0) Show(empty, null);
		Visible = true;
		Layout();
		if (first != null) first.CallDeferred(Control.MethodName.GrabFocus);
		return true;
	}

	string Key(Entry e) => _title + "|" + e.Label;

	string LabelFor(Entry e, int n, bool isMail)
	{
		if (_look == Look.Terminal && isMail)
		{
			var unread = !_read.Contains(Key(e));
			return $"{n:00} {(unread ? "N" : " ")} {e.Label[2..]}";
		}
		if (_look == Look.Mind && e.Label.StartsWith("thought "))
			return "\uE000 thought " + e.Label["thought ".Length..];
		return e.Label;
	}

	void SplitTitle(string title)
	{
		_login = "";
		_sub = "";
		_host = "";
		var t = title;
		var lb = t.IndexOf("   [", StringComparison.Ordinal);
		if (lb >= 0)
		{
			_login = t[(lb + 4)..].TrimEnd(']');
			t = t[..lb];
		}
		if (_look != Look.Terminal)
		{
			var colon = t.IndexOf(": ", StringComparison.Ordinal);
			if (colon > 0)
			{
				_sub = t[(colon + 2)..];
				t = t[..colon];
			}
		}
		_title = t.Trim();
		if (_look == Look.Mind) _host = _title.StartsWith("INSIDE ") ? _title[7..] : "";
	}

	void Style()
	{
		var term = _look == Look.Terminal;
		_body.AddThemeFontOverride("normal_font", PixelFont.Regular);
		_body.AddThemeColorOverride("default_color", term ? Skin.Phosphor : _look == Look.Mind ? Skin.Ink : Skin.Ink);
		_body.AddThemeConstantOverride("line_separation", term ? 2 : 3);
		_scan.Visible = term;
		_boardScroll.Visible = false;
		_body.Visible = true;
	}

	void Show(string bbcode, Entry? e)
	{
		if (_look == Look.Board && e != null && _board.TryShow(e.Label, bbcode))
		{
			_body.Visible = false;
			_boardScroll.Visible = true;
			_boardScroll.ScrollVertical = 0;
			return;
		}
		_boardScroll.Visible = false;
		_body.Visible = true;
		_body.Clear();
		var isThought = bbcode.StartsWith("[i]");
		var mail = MailHeader.Match(bbcode);
		if (_look == Look.Mind && isThought)
		{
			Label(Skin.A(Skin.Thought, 0.6f), "INNER VOICE" + (_host != "" ? " · " + _host : ""));
			_body.PushColor(Skin.Thought);
			_body.AppendText(bbcode);
			_body.Pop();
		}
		else if (mail.Success)
		{
			// A mail: header in the dim colour, a rule, then the body.
			var term = _look == Look.Terminal;
			var dim = term ? Skin.PhosphorDim : Skin.Faint;
			if (!term) Label(Skin.A(Skin.Dim, 0.7f), _look == Look.Mind ? "MESSAGE" : "MAIL");
			_body.AppendText($"[color=#{Skin.Hex(dim)}]{mail.Groups[1].Value}[/color]\n");
			var ruleW = (int)(_reader.Size.X / (term ? 6 : 6)) - 1;
			_body.PushColor(Skin.A(dim, 0.8f));
			_body.AddText(new string('─', Math.Max(4, ruleW)));
			_body.Pop();
			_body.AppendText("\n" + bbcode[mail.Length..]);
		}
		else
		{
			if (_look == Look.Mesh) Label(Skin.A(Skin.Cyan, 0.7f), "CAMERA FEED");
			_body.AppendText(bbcode);
		}
		_body.ScrollToLine(0);
	}

	void Label(Color c, string text)
	{
		_body.PushFont(PixelFont.Micro, PixelFont.Size);
		_body.PushColor(c);
		_body.AddText(text);
		_body.Pop();
		_body.Pop();
		_body.AppendText("\n\n");
	}

	public void Close()
	{
		if (!Visible) return;
		Visible = false;
		var cb = _onClose;
		_onClose = null;
		cb?.Invoke();
	}

	void Layout()
	{
		if (!Visible) return;
		var w = Size.X;
		var h = Size.Y;
		var pw = MathF.Round(Math.Clamp(w * 0.78f, Math.Min(w - 24, 560), 640));
		var ph = MathF.Round(Math.Clamp(h * 0.74f, Math.Min(h - 28, 300), 360));
		_panel = new Rect2(MathF.Round((w - pw) / 2), MathF.Round((h - ph) / 2), pw, ph);
		var top = _panel.Position.Y + (_look == Look.Terminal ? 32 : 28);
		var bottom = _panel.End.Y - 20;
		var listW = MathF.Round(Math.Clamp(pw * 0.33f, 150, 210));
		if (_look == Look.Pause) listW = MathF.Round(Math.Clamp(pw * 0.3f, 150, 200));
		var lx = _panel.Position.X + 8;
		_scroll.Position = new Vector2(lx, top);
		_scroll.Size = new Vector2(listW, bottom - top);
		_list.CustomMinimumSize = new Vector2(listW - 4, 0);
		var rx = lx + listW + 13;
		_reader = new Rect2(rx, top + 1, _panel.End.X - rx - 10, bottom - top - 1);
		_body.Position = _reader.Position;
		_body.Size = _reader.Size;
		_boardScroll.Position = new Vector2(rx - 3, top - 2);
		_boardScroll.Size = new Vector2(_panel.End.X - rx - 4, bottom - top + 3);
		_board.MinHeight = _boardScroll.Size.Y;
		_board.CustomMinimumSize = new Vector2(_boardScroll.Size.X - 4, Math.Max(_board.CustomMinimumSize.Y, _boardScroll.Size.Y));
		_scan.Position = _panel.Position;
		_scan.Size = _panel.Size;
		QueueRedraw();
	}

	public override void _Process(double delta)
	{
		if (Visible) QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = GetCanvasItem();
		Skin.Rect(ci, new Rect2(Vector2.Zero, Size), new Color(0, 0.004f, 0.01f, 0.5f));
		var p = _panel;
		var now = Time.GetTicksMsec() / 1000f;
		if (_look == Look.Terminal)
		{
			DrawTerminal(ci, p, now);
			return;
		}
		var accent = _look switch
		{
			Look.Mind => Skin.Thought,
			Look.Board => Skin.Amber,
			_ => Skin.Cyan,
		};
		Skin.Rect(ci, p, new Color(0.01f, 0.016f, 0.026f, 0.93f));
		Skin.Outline(ci, p, Skin.A(accent, 0.16f));
		Skin.Brackets(ci, p, Skin.A(accent, 0.9f), 7, 2);
		// Header: the title in the display face, what it's about after it.
		var hx = p.Position.X + 10;
		var hy = p.Position.Y + 8;
		var icon = _look switch
		{
			Look.Mind => "..###..|.#...#.|#..#..#|#.#.#.#|#..#..#|.#...#.|..###..",
			Look.Board => "#######|#.....#|#.###.#|#.....#|#.##..#|#.....#|#######",
			Look.Mesh => ".#.#.|#...#|..#..|#...#|.#.#.",
			Look.Pause => "##.##|##.##|##.##|##.##|##.##|##.##|##.##",
			_ => "#####|#...#|#...#|#####",
		};
		Skin.Bitmap(ci, new Vector2(hx, hy + 1), icon, accent);
		hx += Skin.BitmapWidth(icon) + 6;
		var tw = Skin.Text(ci, PixelFont.Display, new Vector2(hx, hy), _title.ToUpperInvariant(), accent, 1, Skin.Shadow);
		if (_sub != "")
			Skin.Text(ci, _look == Look.Mind ? PixelFont.Italic : PixelFont.Regular, new Vector2(hx + tw + 8, hy + 2), _sub, Skin.A(Skin.Ink, 0.7f));
		var ly = p.Position.Y + 22;
		Skin.Rect(ci, p.Position.X + 8, ly, p.Size.X - 16, 1, Skin.A(accent, 0.22f));
		Skin.Rect(ci, p.Position.X + 8, ly, 24, 1, Skin.A(accent, 0.8f));
		// Divider between list and reader.
		var dx = _scroll.Position.X + _scroll.Size.X + 6;
		for (var y = _scroll.Position.Y; y < _scroll.Position.Y + _scroll.Size.Y; y += 2)
			Skin.Rect(ci, dx, y, 1, 1, Skin.A(accent, 0.2f));
		Foot(ci, p, Skin.A(accent, 0.8f), Skin.Dim);
	}

	void DrawTerminal(Rid ci, Rect2 p, float now)
	{
		var g = Skin.Phosphor;
		var gd = Skin.PhosphorDim;
		Skin.Rect(ci, p, Skin.PhosphorBg);
		Skin.Outline(ci, p, Skin.A(gd, 0.7f));
		Skin.Brackets(ci, p, Skin.A(g, 0.8f), 7, 2);
		// Inverted title bar, the login on the right.
		var bar = new Rect2(p.Position.X + 4, p.Position.Y + 4, p.Size.X - 8, 13);
		Skin.Rect(ci, bar, g);
		var mono = PixelFont.Mono;
		Skin.Text(ci, mono, new Vector2(bar.Position.X + 4, bar.Position.Y + 3), _title, Skin.PhosphorBg);
		if (_login != "")
		{
			var who = $"USER {_login}";
			Skin.Text(ci, mono, new Vector2(bar.End.X - 4 - Skin.Width(mono, who), bar.Position.Y + 3), who, Skin.PhosphorBg);
		}
		var status = _mails > 0 ? $"MAIL  {_mails} message{(_mails == 1 ? "" : "s")}, {_unread} unread" : "MAIL  no messages";
		Skin.Text(ci, mono, new Vector2(p.Position.X + 8, p.Position.Y + 20), status, gd);
		var cursorOn = (int)(now * 2) % 2 == 0;
		var sx = p.Position.X + 8 + Skin.Width(mono, status) + 3;
		if (cursorOn) Skin.Rect(ci, sx, p.Position.Y + 20, 4, 7, g);
		var dx = _scroll.Position.X + _scroll.Size.X + 6;
		Skin.Rect(ci, dx, _scroll.Position.Y, 1, _scroll.Size.Y, Skin.A(gd, 0.6f));
		Skin.Rect(ci, p.Position.X + 4, p.Position.Y + 29, p.Size.X - 8, 1, Skin.A(gd, 0.6f));
		Foot(ci, p, g, gd);
	}

	void Foot(Rid ci, Rect2 p, Color key, Color text)
	{
		var y = p.End.Y - 15;
		var hint = _foot + (_look == Look.Terminal ? " · ↑↓ select" : "");
		var w = Skin.Hints(ci, hint, 0, y, key, text, draw: false);
		Skin.Hints(ci, hint, p.End.X - 10 - w / 2, y, key, text);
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

/** Faint CRT scan lines over a terminal (every other UI pixel row). */
public partial class Scanlines : Painted
{
	public override void _Draw()
	{
		var ci = Ci;
		for (var y = 1; y < Size.Y; y += 2) Skin.Rect(ci, 0, y, Size.X, 1, new Color(0, 0, 0, 0.16f));
	}
}
