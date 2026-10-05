using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Ui;

/** A control that paints itself in UI pixels and never eats the mouse. */
public abstract partial class Painted : Control
{
	protected Painted() => MouseFilter = MouseFilterEnum.Ignore;
	protected Rid Ci => GetCanvasItem();
	protected static float Now => Time.GetTicksMsec() / 1000f;

	/** A cheap stable hash for per-item pixel jitter. */
	protected static int Hash(int a, int b = 0)
	{
		unchecked
		{
			var h = (uint)(a * 374761393 + b * 668265263);
			h = (h ^ (h >> 13)) * 1274126177;
			return (int)((h ^ (h >> 16)) & 0x7fffffff);
		}
	}
}

// ------------------------------------------------------------------ top left: the night

/** The clock, the loop, the night running out towards dawn, and the ALERT and TRACE meters. */
public partial class StatusPanel : Painted
{
	string _clock = "22:00";
	int _loop = 1, _alert, _trace, _seconds, _purge = -1;
	bool _meters;
	const int W = 132;

	public void Set(Night n)
	{
		_clock = n.Clock();
		_loop = n.Meta.Loop;
		_alert = n.Alert;
		_trace = n.Trace;
		_seconds = n.GameSeconds;
		_purge = n.PurgeTicks;
		_meters = n.Phase == Phase.Night;
		var size = new Vector2(W, _meters ? 55 : 36);
		if (Size != size) Size = size;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var r = new Rect2(Vector2.Zero, Size);
		Skin.Rect(ci, r, new Color(0.008f, 0.014f, 0.024f, 0.8f));
		Skin.Brackets(ci, r, Skin.A(Skin.Cyan, 0.75f), 5);

		// The clock: big, with a faint cyan fringe like a HUD projected on the eye.
		Skin.Text(ci, PixelFont.Display, new Vector2(6, 6), _clock, Skin.A(Skin.Cyan, 0.4f), 2);
		Skin.Text(ci, PixelFont.Display, new Vector2(7, 6), _clock, Skin.Ink, 2, Skin.Shadow);

		// The loop counter.
		Skin.Rect(ci, 75, 6, 1, 18, Skin.A(Skin.Cyan, 0.3f));
		Skin.Text(ci, PixelFont.Micro, new Vector2(80, 6), "LOOP", Skin.Dim);
		Skin.Text(ci, PixelFont.Display, new Vector2(80, 15), $"{_loop:00}", Skin.Cyan, 1, Skin.Shadow);

		// Until dawn: 22:00 to 05:00, an hour a tick.
		const int x0 = 7, y = 29;
		var len = W - 14;
		var p = Math.Clamp(_seconds / (float)Night.DawnAt, 0, 1);
		var fill = (int)MathF.Round(len * p);
		Skin.Rect(ci, x0, y, len, 1, Skin.A(Skin.Faint, 0.6f));
		Skin.Rect(ci, x0, y, fill, 1, Skin.A(Skin.Cyan, 0.85f));
		for (var h = 0; h <= 7; h++)
		{
			var tx = x0 + (int)MathF.Round((len - 1) * h / 7f);
			Skin.Rect(ci, tx, y + 1, 1, 2, tx <= x0 + fill ? Skin.A(Skin.Cyan, 0.8f) : Skin.A(Skin.Faint, 0.7f));
		}
		Skin.Rect(ci, x0 + fill, y - 2, 1, 5, Colors.White);
		if (!_meters) return;

		// The pressure. Ticks mark where the floor locks down and where the mesh can burn you out.
		var lockdown = _alert >= 60;
		var purge = _purge >= 0;
		var blink = 0.55f + 0.45f * MathF.Sin(Now * 9f);
		Meter(ci, 36, "ALERT", _alert, lockdown ? Skin.Red : Skin.Amber, [30, 60]);
		var traceCol = purge ? Skin.A(Skin.Red, blink) : _alert >= 100 && _trace >= 40 ? Skin.Red : Skin.Cyan;
		Meter(ci, 45, "TRACE", _trace, traceCol, [40]);

		if (lockdown && !purge)
		{
			var a = 0.7f + 0.3f * MathF.Sin(Now * 4f);
			var tw = Skin.Width(PixelFont.Micro, "LOCKDOWN") + 6;
			Skin.Rect(ci, 0, Size.Y + 3, tw, 9, Skin.A(Skin.Red, 0.9f * a));
			Skin.Text(ci, PixelFont.Micro, new Vector2(3, Size.Y + 5), "LOCKDOWN", new Color(0.05f, 0.02f, 0.02f));
			Skin.Text(ci, PixelFont.Micro, new Vector2(tw + 4, Size.Y + 5), "SECURITY ON ALERT", Skin.A(Skin.Red, a));
		}
	}

	static void Meter(Rid ci, int y, string name, int value, Color on, int[] ticks)
	{
		const int x = 31, segs = 20;
		Skin.Text(ci, PixelFont.Micro, new Vector2(7, y), name, Skin.Dim);
		var filled = (int)MathF.Ceiling(Math.Clamp(value, 0, 100) / 5f);
		Skin.Segments(ci, x, y, segs, 3, 5, filled, on, Skin.A(Skin.Faint, 0.42f));
		// Thresholds: a notch over the gap where the floor (or the mesh) turns on you.
		foreach (var t in ticks)
			Skin.Rect(ci, x + t / 5 * 4 - 1, y - 2, 1, 2, Skin.A(on, 0.9f));
		Skin.Text(ci, PixelFont.Micro, new Vector2(x + segs * 4 + 2, y), $"{Math.Clamp(value, 0, 100),3}", value > 0 ? on : Skin.Faint);
	}
}

/** MESH PURGE: the sweep is coming. A red banner with hazard ends and a countdown. */
public partial class PurgeBanner : Painted
{
	int _seconds;

	public void Set(int purgeTicks)
	{
		Visible = purgeTicks >= 0;
		_seconds = purgeTicks / Night.TPS + 1;
		if (Visible) QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var w = Size.X;
		var h = Size.Y;
		var a = 0.6f + 0.4f * MathF.Sin(Now * 10f);
		Skin.Rect(ci, new Rect2(0, 0, w, h), new Color(0.12f, 0.01f, 0.01f, 0.85f));
		Skin.Outline(ci, new Rect2(0, 0, w, h), Skin.A(Skin.Red, a));
		// Hazard stripes at both ends, marching.
		var march = (int)(Now * 12) % 6;
		for (var yy = 1; yy < h - 1; yy++)
			for (var side = 0; side < 2; side++)
			{
				var x0 = side == 0 ? 1 : w - 15;
				for (var xx = 0; xx < 14; xx++)
					if (((xx + yy + march) / 3) % 2 == 0) Skin.Rect(ci, x0 + xx, yy, 1, 1, Skin.A(Skin.Red, 0.75f * a));
			}
		Skin.Text(ci, PixelFont.Display, new Vector2(22, 5), "MESH PURGE", Skin.Red, 1, Skin.Shadow);
		Skin.Text(ci, PixelFont.Micro, new Vector2(22, 18), "STOP HOPPING. GO QUIET.", Skin.A(Skin.Ink, 0.85f));
		var secs = $"{Math.Max(0, _seconds):00}";
		var sw = Skin.Width(PixelFont.Display, secs, 2);
		Skin.Text(ci, PixelFont.Display, new Vector2(w - 20 - sw, 5), secs, Skin.A(Colors.White, 0.5f + 0.5f * a), 2, Skin.Shadow);
	}
}

// ------------------------------------------------------------------ bottom left: whose eyes

/** Who you're wearing: name, title, role, will (as the hop colours read it), ARMED, the struggle. */
public partial class HostPanel : Painted
{
	string _name = "", _title = "", _info = "";
	int _will = -1;
	bool _armed, _camera, _you;
	float _struggle;
	int _struggleSec;

	// A head in profile, facing right; the green pixel is the lace's nape light.
	const string Head =
		".....#####...|...########..|..##########.|..##########.|..###########|..##########.|..#########..|...########..|....######...|....#####....|.....####....|...########..|.###########.|#############|#############";
	const string Camera =
		".............|.............|.............|.##########..|.##########.#|.##########.#|.##########.#|.##########..|.....##......|.....##......|..######.....|..######.....";

	public void Set(Night n)
	{
		string name, title, info;
		var will = -1;
		bool armed = false, camera = false, you = false;
		var struggle = 0f;
		var sec = 0;
		if (n.Ghost.Kind == HostKind.Camera)
		{
			camera = true;
			name = n.World.Cameras[n.Ghost.Index].Id.Replace('_', ' ').ToUpperInvariant();
			title = "Lantern Security camera";
			info = "MESH NODE";
		}
		else if (n.Host is { } h)
		{
			you = n.Ghost.InBody;
			name = h.Name.ToUpperInvariant();
			title = h.Title;
			info = h.Role.ToUpperInvariant();
			will = h.Def != null ? h.Will : -1;
			armed = h.Armed;
			if (n.Ghost.Struggle > 0)
			{
				struggle = n.Ghost.Struggle / (float)Night.StruggleTicks;
				sec = n.Ghost.Struggle / Night.TPS + 1;
			}
		}
		else
		{
			name = "";
			title = "";
			info = "";
		}
		var changed = name != _name || title != _title || info != _info || will != _will || armed != _armed || camera != _camera || you != _you || (struggle > 0) != (_struggle > 0);
		(_name, _title, _info, _will, _armed, _camera, _you, _struggle, _struggleSec) = (name, title, info, will, armed, camera, you, struggle, sec);
		if (changed) Resize();
		Visible = _name != "";
		QueueRedraw();
	}

	void Resize()
	{
		var nameW = Skin.Width(PixelFont.Display, _name) + (_you ? 22 : 0);
		var titleW = Skin.Width(PixelFont.Regular, _title);
		var infoW = Skin.Width(PixelFont.Micro, _info) + (_will >= 0 ? 76 : 0) + (_armed ? 34 : 0);
		var w = (int)Math.Clamp(Math.Max(nameW, Math.Max(titleW, infoW)) + 30, 150, 320);
		var h = _struggle > 0 ? 50 : 40;
		Size = new Vector2(w, h);
		OffsetTop = -h - OffsetBottomGap;
		OffsetBottom = -OffsetBottomGap;
		OffsetRight = OffsetLeft + w;
	}

	public int OffsetBottomGap = 20;

	public override void _Draw()
	{
		var ci = Ci;
		var r = new Rect2(Vector2.Zero, Size);
		var fighting = _struggle > 0;
		var blink = 0.6f + 0.4f * MathF.Sin(Now * 8f);
		var accent = fighting ? Skin.A(Skin.Amber, blink) : Skin.A(Skin.Cyan, 0.85f);
		Skin.Rect(ci, r, Skin.Panel);
		Skin.Rect(ci, r.Position.X, r.Position.Y, r.Size.X, 1, Skin.A(accent, 0.35f));
		Skin.Brackets(ci, r, accent, 5);
		// The frame's label sits in the top edge.
		var tag = _camera ? "CAMERA" : _you ? "YOUR BODY" : "WEARING";
		var tw = Skin.Width(PixelFont.Micro, tag);
		Skin.Rect(ci, 7, -3, tw + 4, 7, new Color(0.01f, 0.015f, 0.025f, 1));
		Skin.Text(ci, PixelFont.Micro, new Vector2(9, -2), tag, accent);

		// Portrait.
		var icon = _camera ? Camera : Head;
		Skin.Bitmap(ci, new Vector2(6, 7), icon, Skin.A(Skin.Cyan, 0.5f));
		if (!_camera)
		{
			// The lace's nape light at the base of the skull.
			var pulse = 0.5f + 0.5f * MathF.Sin(Now * 3f);
			Skin.Rect(ci, 9, 16, 2, 1, Skin.A(Skin.Phosphor, 0.65f + 0.35f * pulse));
			Skin.Rect(ci, 8, 15, 1, 3, Skin.A(Skin.Phosphor, 0.3f * pulse));
		}
		else
		{
			var rec = (int)(Now * 2) % 2 == 0;
			Skin.Rect(ci, 9, 12, 2, 2, rec ? Skin.Red : Skin.A(Skin.Red, 0.3f));
		}

		const int x = 25;
		Skin.Text(ci, PixelFont.Display, new Vector2(x, 6), _name, _you ? Skin.Ink : Skin.Cyan, 1, Skin.Shadow);
		if (_you)
		{
			var nw = Skin.Width(PixelFont.Display, _name);
			Skin.Rect(ci, x + nw + 4, 6, 17, 9, Skin.A(Skin.Cyan, 0.9f));
			Skin.Text(ci, PixelFont.Micro, new Vector2(x + nw + 6, 8), "YOU", Skin.Panel with { A = 1 });
		}
		Skin.Text(ci, PixelFont.Regular, new Vector2(x, 19), _title, Skin.A(Skin.Ink, 0.88f), 1, Skin.Shadow);

		var ix = x + Skin.Text(ci, PixelFont.Micro, new Vector2(x, 30), _info, Skin.Dim);
		if (_will >= 0)
		{
			ix += 6;
			ix += Skin.Text(ci, PixelFont.Micro, new Vector2(ix, 30), "WILL", Skin.Dim) + 3;
			// The same reading as the hop colours: cyan clean, amber they'll fight, red locked.
			var wc = _will >= 85 ? Skin.Red : _will >= 60 ? Skin.Amber : Skin.Cyan;
			Skin.Segments(ci, ix, 30, 10, 2, 5, (int)MathF.Ceiling(_will / 10f), wc, Skin.A(Skin.Faint, 0.3f));
			ix += 30 + 3;
			ix += Skin.Text(ci, PixelFont.Micro, new Vector2(ix, 30), _will.ToString(), wc);
		}
		if (_armed)
		{
			ix += 6;
			var aw = Skin.Width(PixelFont.Micro, "ARMED") + 4;
			Skin.Rect(ci, ix, 28, aw, 9, Skin.A(Skin.Red, 0.85f));
			Skin.Text(ci, PixelFont.Micro, new Vector2(ix + 2, 30), "ARMED", new Color(0.06f, 0.02f, 0.02f));
		}

		if (fighting)
		{
			const int y = 40;
			Skin.Rect(ci, 4, y - 2, Size.X - 8, 1, Skin.A(Skin.Amber, 0.3f));
			var lw = Skin.Text(ci, PixelFont.Micro, new Vector2(7, y + 1), "RESISTING YOU", Skin.A(Skin.Amber, blink));
			var bx = 7 + lw + 5;
			var secs = $"{_struggleSec}s";
			var sw = Skin.Width(PixelFont.Regular, secs);
			var bw = Size.X - bx - sw - 12;
			Skin.Rect(ci, bx, y + 1, bw, 5, Skin.A(Skin.Amber, 0.18f));
			Skin.Rect(ci, bx, y + 1, MathF.Round(bw * _struggle), 5, Skin.Amber);
			Skin.Text(ci, PixelFont.Regular, new Vector2(Size.X - 7 - sw, y), secs, Skin.Amber);
		}
	}
}

// ------------------------------------------------------------------ top right: the voice in the mesh

/**
 * One thing OREAD said. Quoted fragments are borrowed words, so they're drawn as scraps: each on
 * its own torn little chip, a shade apart, a pixel out of line, like a note made of cuttings.
 * Its own words (later loops) are plain. Types itself out, scrambling just ahead of the cursor,
 * and glitches when it arrives (and now and then after).
 */
public partial class AiLine : Painted
{
	readonly string _text;
	readonly List<(int Index, char Ch, float X, int Line, int Run)> _chars = [];
	readonly List<(int Line, int Run, float X0, float X1, int First, int Last)> _chips = [];
	readonly List<float> _lineW = [];
	public float Age;
	float _glitch = 0.45f;
	float _nextGlitch;
	float _width;
	const int Lh = 15;
	const float Cps = 40f;
	public const float Life = 14f;
	static readonly Color[] Tints = [Skin.Cyan, new(0.7f, 0.98f, 1f), new(0.5f, 0.88f, 0.98f), new(0.82f, 1f, 0.96f)];
	static readonly string Noise = "#%&*+=?@<>/0123456789ABCDEF";

	public AiLine(string text, float width)
	{
		_text = text;
		_nextGlitch = 5f + Hash(text.Length) % 6;
		Relayout(width);
	}

	public int Chars => _text.Length;

	public void Relayout(float width)
	{
		_width = width;
		_chars.Clear();
		_chips.Clear();
		_lineW.Clear();
		var f = PixelFont.Regular;
		// Which quote run every character belongs to (-1: its own words).
		var runOf = new int[_text.Length];
		int run = -1, runs = 0;
		var inQ = false;
		for (var i = 0; i < _text.Length; i++)
		{
			if (_text[i] == '"')
			{
				if (!inQ)
				{
					inQ = true;
					run = runs++;
				}
				else inQ = false;
				runOf[i] = run;
			}
			else runOf[i] = inQ ? run : -1;
		}
		// Words, wrapped greedily.
		float x = 0;
		var line = 0;
		var i0 = 0;
		var space = f.GetCharSize(' ', Skin.S).X;
		var pendingSpace = 0f;
		while (i0 < _text.Length)
		{
			if (_text[i0] == ' ')
			{
				pendingSpace += space;
				i0++;
				continue;
			}
			var i1 = i0;
			float ww = 0;
			while (i1 < _text.Length && _text[i1] != ' ') ww += f.GetCharSize(_text[i1++], Skin.S).X;
			if (x > 0 && x + pendingSpace + ww > width)
			{
				_lineW.Add(x);
				line++;
				x = 0;
			}
			else x += x > 0 ? pendingSpace : 0;
			pendingSpace = 0;
			for (var k = i0; k < i1; k++)
			{
				_chars.Add((k, _text[k], x, line, runOf[k]));
				x += f.GetCharSize(_text[k], Skin.S).X;
			}
			i0 = i1;
		}
		_lineW.Add(x);
		// Chips: one per run per line.
		for (var c = 0; c < _chars.Count; c++)
		{
			var ch = _chars[c];
			if (ch.Run < 0) continue;
			var adv = f.GetCharSize(ch.Ch, Skin.S).X;
			var last = _chips.Count - 1;
			if (last >= 0 && _chips[last].Run == ch.Run && _chips[last].Line == ch.Line)
				_chips[last] = _chips[last] with { X1 = ch.X + adv - 1, Last = ch.Index };
			else _chips.Add((ch.Line, ch.Run, ch.X, ch.X + adv - 1, ch.Index, ch.Index));
		}
		CustomMinimumSize = new Vector2(width, _lineW.Count * Lh + 1);
		Size = CustomMinimumSize;
	}

	public void Tick(float dt, bool paused)
	{
		if (!paused) Age += dt;
		_glitch = Math.Max(0, _glitch - dt);
		_nextGlitch -= dt;
		if (_nextGlitch <= 0)
		{
			_glitch = 0.12f;
			_nextGlitch = 5f + GD.Randf() * 7f;
		}
		Modulate = new Color(1, 1, 1, Math.Clamp((Life - Age) / 2f, 0, 1));
		QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var f = PixelFont.Regular;
		var shown = (int)(Age * Cps);
		var glitching = _glitch > 0;
		var jx = glitching && GD.Randf() < 0.6f ? (GD.Randf() < 0.5f ? -2 : 2) : 0;
		float Ox(int line) => _width - _lineW[line] + jx;

		foreach (var chip in _chips)
		{
			if (chip.First >= shown + 2) continue;
			var dy = Hash(chip.Run, 3) % 3 - 1;
			var top = chip.Line * Lh + dy;
			var x0 = Ox(chip.Line) + chip.X0 - 3;
			var x1 = Ox(chip.Line) + chip.X1 + 3;
			if (chip.Last >= shown)
				foreach (var ch in _chars)
					if (ch.Index == Math.Max(chip.First, shown - 1)) x1 = Ox(chip.Line) + ch.X + 8;
			for (var yy = 0; yy < Lh - 1; yy++)
			{
				var l = Hash(chip.Run * 31 + chip.Line, yy) % 4 == 0 ? 1 : 0;
				var rr = Hash(chip.Run * 17 + chip.Line, yy + 40) % 4 == 0 ? 1 : 0;
				Skin.Rect(ci, x0 + l, top + yy, x1 - x0 - l - rr, 1, new Color(0.008f, 0.03f, 0.045f, 0.88f));
			}
			Skin.Rect(ci, x0 + 1, top, x1 - x0 - 2, 1, Skin.A(Tints[chip.Run % Tints.Length], 0.22f));
		}

		if (glitching)
		{
			var a = Math.Min(1f, _glitch / 0.25f) * 0.55f;
			DrawChars(ci, f, shown, new Vector2(-1 + jx, 0), Skin.A(Skin.Red, a), true);
			DrawChars(ci, f, shown, new Vector2(1 + jx, 0), Skin.A(Skin.Cyan, a), true);
			for (var k = 0; k < 3; k++)
			{
				var ny = (int)(GD.Randf() * Size.Y);
				var nw = 4 + (int)(GD.Randf() * 30);
				var nx = (int)(GD.Randf() * Math.Max(1, _width - nw));
				Skin.Rect(ci, nx, ny, nw, 1, Skin.A(Skin.Cyan, 0.45f));
			}
		}
		DrawChars(ci, f, shown, new Vector2(jx, 0), null, false);
	}

	void DrawChars(Rid ci, Font f, int shown, Vector2 off, Color? flat, bool ghost)
	{
		var t = (int)(Now * 20);
		foreach (var ch in _chars)
		{
			if (ch.Index >= shown + 3) break;
			var dy = ch.Run >= 0 ? Hash(ch.Run, 3) % 3 - 1 : 0;
			var pos = new Vector2(_width - _lineW[ch.Line] + ch.X, ch.Line * Lh + 3 + 7 + dy) + off;
			var c = ch.Ch;
			Color col;
			if (ch.Index >= shown)
			{
				if (ghost) continue;
				c = Noise[Hash(ch.Index, t) % Noise.Length];
				col = Skin.A(Skin.Cyan, 0.55f);
			}
			else if (flat is { } fc) col = fc;
			else if (ch.Run < 0) col = new Color(0.86f, 0.96f, 1f);
			else col = ch.Ch == '"' ? Skin.A(Skin.Cyan, 0.42f) : Tints[ch.Run % Tints.Length];
			if (!ghost) f.DrawChar(ci, pos + Vector2.One, c, Skin.S, Skin.A(Colors.Black, 0.6f));
			f.DrawChar(ci, pos, c, Skin.S, col);
		}
	}
}

/** The column of OREAD's lines in the top right, with its name over them while it speaks. */
public partial class AiFeed : Painted
{
	readonly List<AiLine> _lines = [];
	float _width = 260;
	float _show;

	public void Add(string text)
	{
		var l = new AiLine(text, _width);
		AddChild(l);
		_lines.Add(l);
		while (_lines.Count > 3)
		{
			_lines[0].QueueFree();
			_lines.RemoveAt(0);
		}
		Arrange();
	}

	public void Clear()
	{
		foreach (var l in _lines) l.QueueFree();
		_lines.Clear();
	}

	public void Tick(float dt, bool paused, float rootWidth)
	{
		var w = MathF.Round(Math.Clamp(rootWidth * 0.36f, 200, 300));
		if (Math.Abs(w - _width) > 0.5f)
		{
			_width = w;
			foreach (var l in _lines) l.Relayout(w);
		}
		Size = new Vector2(_width, Size.Y);
		OffsetLeft = -_width - 8;
		OffsetRight = -8;
		for (var i = _lines.Count - 1; i >= 0; i--)
		{
			_lines[i].Tick(dt, paused);
			if (_lines[i].Age > AiLine.Life)
			{
				_lines[i].QueueFree();
				_lines.RemoveAt(i);
			}
		}
		_show = Mathf.MoveToward(_show, _lines.Count > 0 ? 1 : 0, dt * 4);
		Arrange();
		QueueRedraw();
	}

	void Arrange()
	{
		float y = 16;
		foreach (var l in _lines)
		{
			l.Position = new Vector2(0, y);
			y += l.Size.Y + 5;
		}
	}

	public override void _Draw()
	{
		if (_show <= 0) return;
		var ci = Ci;
		var a = _show;
		// OREAD's mark: a small mesh node, breathing.
		var pulse = 0.5f + 0.5f * MathF.Sin(Now * 2.4f);
		var x = _width;
		var name = "OREAD";
		var nw = Skin.Width(PixelFont.Micro, name);
		Skin.Text(ci, PixelFont.Micro, new Vector2(x - nw, 3), name, Skin.A(Skin.Cyan, a));
		var ix = x - nw - 10;
		Skin.Bitmap(ci, new Vector2(ix, 2), ".#.#.|#...#|..#..|#...#|.#.#.", Skin.A(Skin.Cyan, a * (0.4f + 0.6f * pulse)));
		Skin.Text(ci, PixelFont.Micro, new Vector2(ix - 4 - Skin.Width(PixelFont.Micro, "IN THE MESH"), 3), "IN THE MESH", Skin.A(Skin.Faint, a));
		// A rule fading in towards the name.
		var lw = MathF.Round(_width * 0.5f);
		for (var i = 0; i < 8; i++)
			Skin.Rect(ci, MathF.Round(_width - lw + lw * i / 8f), 11, MathF.Ceiling(lw / 8f), 1, Skin.A(Skin.Cyan, a * 0.45f * (i + 1) / 8f));
	}
}

// ------------------------------------------------------------------ bottom right: toasts

/** One notice. A tag in small caps when the text starts with one ("LOCKED OUT: ..."). */
public partial class ToastItem : Painted
{
	readonly string _tag;
	readonly List<string> _lines;
	readonly Color _col;
	float _age;
	const float Life = 5.3f;
	static readonly Regex Tagged = new(@"^([A-Za-z][A-Za-z ]{1,16}):\s+(.+)$", RegexOptions.Singleline);

	public ToastItem(string text, Color col, float maxW)
	{
		_col = col;
		string body;
		if (text.StartsWith("CASE BOARD + "))
		{
			_tag = "+ CASE BOARD";
			body = text["CASE BOARD + ".Length..];
		}
		else if (Tagged.Match(text) is { Success: true } m && m.Groups[1].Value.Split(' ').Length <= 3)
		{
			_tag = m.Groups[1].Value.ToUpperInvariant();
			body = m.Groups[2].Value;
		}
		else
		{
			_tag = "";
			body = text;
		}
		_lines = Skin.Wrap(PixelFont.Regular, body, maxW - 14);
		float w = 0;
		foreach (var l in _lines) w = Math.Max(w, Skin.Width(PixelFont.Regular, l));
		if (_tag != "") w = Math.Max(w, Skin.Width(PixelFont.Micro, _tag));
		var h = (_tag != "" ? 10 : 0) + _lines.Count * 12 + 7;
		CustomMinimumSize = new Vector2(MathF.Ceiling(w) + 14, h);
		SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
	}

	public override void _Process(double delta)
	{
		_age += (float)delta;
		if (_age > Life) QueueFree();
		QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var slide = MathF.Round(MathF.Pow(Math.Max(0, 1 - _age / 0.2f), 2) * 16);
		var a = Math.Clamp(_age / 0.12f, 0, 1) * Math.Clamp((Life - _age) / 0.8f, 0, 1);
		var r = new Rect2(slide, 0, Size.X, Size.Y);
		Skin.Rect(ci, r, new Color(0.01f, 0.016f, 0.026f, 0.92f * a));
		Skin.Rect(ci, r.Position.X, 0, 2, Size.Y, Skin.A(_col, a));
		Skin.Rect(ci, r.End.X - 4, 0, 4, 1, Skin.A(_col, 0.6f * a));
		Skin.Rect(ci, r.End.X - 1, 0, 1, 4, Skin.A(_col, 0.6f * a));
		Skin.Rect(ci, r.End.X - 4, Size.Y - 1, 4, 1, Skin.A(_col, 0.6f * a));
		Skin.Rect(ci, r.End.X - 1, Size.Y - 4, 1, 4, Skin.A(_col, 0.6f * a));
		var y = 4f;
		if (_tag != "")
		{
			Skin.Text(ci, PixelFont.Micro, new Vector2(slide + 7, y), _tag, Skin.A(_col, a));
			y += 10;
		}
		var body = Skin.A(Skin.Ink.Lerp(_col, 0.22f), a);
		foreach (var l in _lines)
		{
			Skin.Text(ci, PixelFont.Regular, new Vector2(slide + 7, y + 1), l, body, 1, Skin.A(Skin.Shadow, 0.75f * a));
			y += 12;
		}
		// A scan wipe as it arrives.
		if (_age < 0.3f) Skin.Rect(ci, slide, MathF.Round(Size.Y * _age / 0.3f), Size.X, 1, Skin.A(_col, 0.8f * (1 - _age / 0.3f)));
	}
}

// ------------------------------------------------------------------ bottom centre: what the keys do

public partial class HintBar : Painted
{
	string _text = "";

	public string Text
	{
		get => _text;
		set
		{
			if (_text == value) return;
			_text = value;
			QueueRedraw();
		}
	}

	public override void _Draw()
	{
		if (_text == "") return;
		var ci = Ci;
		var w = Skin.Hints(ci, _text, Size.X / 2, 2, Skin.A(Skin.Cyan, 0.8f), Skin.Dim, draw: false);
		var x = MathF.Round(Size.X / 2 - w / 2);
		Skin.Rect(ci, x - 6, 0, w + 12, 13, new Color(0.01f, 0.015f, 0.025f, 0.55f));
		Skin.Hints(ci, _text, Size.X / 2, 2, Skin.A(Skin.Cyan, 0.8f), Skin.Dim);
	}
}

// ------------------------------------------------------------------ top centre: the handler, in your ear

/** The briefing over the comms: "Name: line", typed out, with a voice meter. */
public partial class CommsPanel : Painted
{
	string _who = "", _text = "";
	List<string> _lines = [];
	float _t, _alpha;
	bool _on;

	public void Say(string s)
	{
		if (s == "")
		{
			_on = false;
			return;
		}
		var colon = s.IndexOf(": ", StringComparison.Ordinal);
		if (colon > 0 && colon < 28)
		{
			_who = s[..colon].ToUpperInvariant();
			_text = s[(colon + 2)..];
		}
		else
		{
			_who = "COMMS";
			_text = s;
		}
		_t = 0;
		_on = true;
		Relayout();
	}

	public void Clear()
	{
		_on = false;
		_alpha = 0;
		_text = "";
	}

	void Relayout()
	{
		_lines = Skin.Wrap(PixelFont.Regular, _text, Size.X - 16);
		var h = 18 + _lines.Count * 12 + 5;
		OffsetBottom = OffsetTop + h;
	}

	public void Tick(float dt, float rootWidth)
	{
		_t += dt;
		_alpha = Mathf.MoveToward(_alpha, _on ? 1 : 0, dt * (_on ? 6 : 3));
		var w = MathF.Round(Math.Clamp(rootWidth - 320, 220, 380));
		if (Math.Abs(OffsetRight - OffsetLeft - w) > 0.5f)
		{
			OffsetLeft = -MathF.Round(w / 2);
			OffsetRight = OffsetLeft + w;
			Size = new Vector2(w, Size.Y);
			Relayout();
		}
		Visible = _alpha > 0;
		QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var a = _alpha;
		var r = new Rect2(Vector2.Zero, Size);
		Skin.Rect(ci, r, Skin.A(Skin.Panel, 0.86f * a));
		Skin.Brackets(ci, r, Skin.A(Skin.Amber, 0.8f * a), 4);
		Skin.Rect(ci, 4, 14, Size.X - 8, 1, Skin.A(Skin.Amber, 0.2f * a));
		// Voice meter: five bars that move while the line is still arriving.
		var talking = _on && _t * 50 < _text.Length;
		for (var i = 0; i < 5; i++)
		{
			var h = talking ? 1 + (int)((MathF.Sin(Now * 17f + i * 1.9f) * 0.5f + 0.5f) * 5) : 1;
			Skin.Rect(ci, 6 + i * 2, 10 - h, 1, h, Skin.A(Skin.Amber, a));
		}
		Skin.Text(ci, PixelFont.Micro, new Vector2(19, 5), _who, Skin.A(Skin.Amber, a));
		var tag = "ESD ANNEX · SECURE";
		Skin.Text(ci, PixelFont.Micro, new Vector2(Size.X - 6 - Skin.Width(PixelFont.Micro, tag), 5), tag, Skin.A(Skin.Faint, a));
		var shown = (int)(_t * 50);
		var y = 19f;
		var n = 0;
		foreach (var l in _lines)
		{
			if (n >= shown) break;
			var vis = l[..Math.Min(l.Length, shown - n)];
			Skin.Text(ci, PixelFont.Regular, new Vector2(8, y + 1), vis, Skin.A(Skin.Ink, a), 1, Skin.A(Skin.Shadow, a));
			n += l.Length + 1;
			y += 12;
		}
	}
}

// ------------------------------------------------------------------ over heads: what people say

public partial class BubbleItem : Painted
{
	public readonly int Agent;
	public float Age;
	public float TailX;
	readonly List<string> _lines;
	readonly Color _col;
	readonly bool _host;
	public bool Host => _host;

	public BubbleItem(int agent, string text, Color col, bool host)
	{
		Agent = agent;
		_col = col;
		_host = host;
		_lines = Skin.Wrap(PixelFont.Regular, text, 118);
		float w = 0;
		foreach (var l in _lines) w = Math.Max(w, Skin.Width(PixelFont.Regular, l));
		Size = new Vector2(MathF.Ceiling(w) + 9, _lines.Count * 12 + 5);
		TailX = Size.X / 2;
	}

	public override void _Draw()
	{
		var ci = Ci;
		var w = Size.X;
		var h = Size.Y;
		var fill = new Color(0.012f, 0.02f, 0.03f, 0.9f);
		var edge = _host ? Skin.A(_col, 0.9f) : Skin.A(Skin.Dim, 0.55f);
		// Body with clipped corners.
		Skin.Rect(ci, 1, 1, w - 2, h - 2, fill);
		Skin.Rect(ci, 1, 0, w - 2, 1, edge);
		Skin.Rect(ci, 1, h - 1, w - 2, 1, edge);
		Skin.Rect(ci, 0, 1, 1, h - 2, edge);
		Skin.Rect(ci, w - 1, 1, 1, h - 2, edge);
		// The tail, pointing down at the speaker.
		var tx = MathF.Round(Math.Clamp(TailX, 5, w - 6));
		Skin.Rect(ci, tx - 2, h - 1, 5, 1, fill);
		Skin.Rect(ci, tx - 3, h - 1, 1, 1, edge);
		Skin.Rect(ci, tx + 3, h - 1, 1, 1, edge);
		Skin.Rect(ci, tx - 1, h, 3, 1, fill);
		Skin.Rect(ci, tx - 2, h, 1, 1, edge);
		Skin.Rect(ci, tx + 2, h, 1, 1, edge);
		Skin.Rect(ci, tx, h + 1, 1, 1, edge);
		Skin.Rect(ci, tx - 1, h + 1, 1, 1, edge);
		Skin.Rect(ci, tx + 1, h + 1, 1, 1, edge);
		Skin.Rect(ci, tx, h + 2, 1, 1, edge);
		var y = 3f;
		var tc = _host ? _col : Skin.Ink;
		foreach (var l in _lines)
		{
			var lw = Skin.Width(PixelFont.Regular, l);
			Skin.Text(ci, PixelFont.Regular, new Vector2(MathF.Round((w - lw) / 2), y), l, tc);
			y += 12;
		}
	}
}

// ------------------------------------------------------------------ CCTV playback

/** The security camera's view: viewfinder corners, camera and clock, REC, and the tag on the shooter. */
public partial class FootageOverlay : Painted
{
	public string Readout = "";
	public Vector2? Tag;
	public string TagText = "";
	public float Metre = 60;

	public override void _Process(double delta)
	{
		if (Visible) QueueRedraw();
	}

	public override void _Draw()
	{
		var ci = Ci;
		var w = Size.X;
		var h = Size.Y;
		var white = Skin.A(Colors.White, 0.8f);
		var inset = new Rect2(12, 12, w - 24, h - 24);
		Skin.Brackets(ci, inset, white, 18);
		// Crosshair in the middle.
		var c = (Size / 2).Round();
		Skin.Rect(ci, c.X - 6, c.Y, 4, 1, Skin.A(white, 0.5f));
		Skin.Rect(ci, c.X + 3, c.Y, 4, 1, Skin.A(white, 0.5f));
		Skin.Rect(ci, c.X, c.Y - 6, 1, 4, Skin.A(white, 0.5f));
		Skin.Rect(ci, c.X, c.Y + 3, 1, 4, Skin.A(white, 0.5f));

		// "CAM RING-E   ● REC   22:03:09" from the game; laid out as a viewfinder.
		var parts = Readout.Split("   ", StringSplitOptions.RemoveEmptyEntries);
		var cam = parts.Length > 0 ? parts[0] : Readout;
		var rec = Readout.Contains('●');
		var clock = parts.Length > 2 ? parts[^1] : "";
		Skin.Text(ci, PixelFont.Display, new Vector2(24, 22), cam, white, 1, Skin.Shadow);
		var sh = new Color(0, 0.04f, 0.01f, 0.85f);
		Skin.Text(ci, PixelFont.Micro, new Vector2(24, 35), "LANTERN SECURITY · CROWN SECTOR · ARCHIVE", Skin.A(white, 0.75f), 1, sh);
		Skin.Rect(ci, 25, 46, 6, 6, sh);
		Skin.Rect(ci, 24, 45, 6, 6, rec ? Skin.Red : Skin.A(Skin.Red, 0.25f));
		Skin.Text(ci, PixelFont.Micro, new Vector2(34, 46), "REC", rec ? Skin.Red : Skin.A(Skin.Red, 0.4f), 1, sh);
		if (clock != "")
		{
			var cw = Skin.Width(PixelFont.Display, clock, 2);
			Skin.Text(ci, PixelFont.Display, new Vector2(w - 24 - cw, 22), clock, white, 2, Skin.Shadow);
			var d = "TONIGHT · PLAYBACK 1:1";
			Skin.Text(ci, PixelFont.Micro, new Vector2(w - 24 - Skin.Width(PixelFont.Micro, d), 44), d, Skin.A(white, 0.75f), 1, sh);
		}
		var foot = "SORENSEN-VALE HABITAT GROUP · LIVE HIGHER.";
		Skin.Text(ci, PixelFont.Micro, new Vector2(24, h - 29), foot, Skin.A(white, 0.6f), 1, sh);

		if (Tag is { } p && TagText != "")
		{
			// A reticle on the figure (the tag point is at their feet), a leader, and the label.
			var tall = Math.Clamp(Metre * 1.9f, 24, 160);
			var bw = MathF.Round(tall * 0.42f);
			var box = new Rect2(MathF.Round(p.X - bw / 2), MathF.Round(p.Y - tall), bw, MathF.Round(tall));
			var blink = 0.65f + 0.35f * MathF.Sin(Now * 8f);
			Skin.Brackets(ci, box, Skin.A(Skin.Amber, blink), 5, 2);
			var lw = Skin.Width(PixelFont.Regular, TagText) + 10;
			var lx = MathF.Round(Math.Clamp(p.X - lw / 2, 4, Math.Max(4, w - lw - 4)));
			var ly = MathF.Round(p.Y + 8);
			Skin.Rect(ci, MathF.Round(p.X), p.Y + 3, 1, 5, Skin.Amber);
			Skin.Rect(ci, lx, ly, lw, 14, new Color(0.08f, 0.05f, 0.0f, 0.92f));
			Skin.Outline(ci, new Rect2(lx, ly, lw, 14), Skin.Amber);
			Skin.Text(ci, PixelFont.Regular, new Vector2(lx + 5, ly + 3), TagText, Skin.Amber);
		}
	}
}
