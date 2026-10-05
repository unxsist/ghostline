using System.Collections.Generic;
using Godot;

namespace Ghostline;

/**
 * The entry point. Command-line options after `--`:
 *   --skip-title          straight into the night
 *   --loop <n>            start at loop n (2+ opens at 22:03 as a ghost)
 *   --know a,b,c          start knowing these facts (for testing routes)
 *   --opening <s>, --night <s>   shorter opening / night (real seconds), for testing
 *   --shot <png>          capture: wait --frames frames (120), save the window, quit
 *   --at HH:MM            (loop 2+) fast-forward the night to this time first
 *   --host <id>           step into this resident (testing)
 *   --keys <script>       for captures: "f:action[:hold],..." presses an input action at frame f
 *   --tour <dir>          for look-dev: visit the key spots and save one shot of each into dir
 *   --lineup <dir>        for look-dev: one of each role on a plain floor, every state, saved 1:1 into dir
 *   --shots f1,f2,...     with --shot x.png: save x_f1.png, x_f2.png... at those frames, then quit
 *   --render-audio <dir>  write every sound and stem as WAV and quit; --music-debug prints the score's state
 *   --autoplay clean|loud play the demo by itself through the player's input (for checks and recordings)
 */
public partial class Main : Node
{
	public override void _UnhandledInput(InputEvent e)
	{
		// F11 or Alt+Enter: fullscreen and back.
		if (e is InputEventKey { Pressed: true, Echo: false } k && (k.PhysicalKeycode == Key.F11 || (k.PhysicalKeycode == Key.Enter && k.AltPressed)))
			DisplayServer.WindowSetMode(DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Fullscreen ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);
	}

	public static Dictionary<string, string> Args { get; } = ParseArgs();

	static Dictionary<string, string> ParseArgs()
	{
		var d = new Dictionary<string, string>();
		var a = OS.GetCmdlineUserArgs();
		for (var i = 0; i < a.Length; i++)
		{
			if (!a[i].StartsWith("--")) continue;
			var k = a[i][2..];
			d[k] = i + 1 < a.Length && !a[i + 1].StartsWith("--") ? a[++i] : "1";
		}
		return d;
	}

	public override void _Ready()
	{
		// A window that suits the screen it opens on (Retina screens count real pixels).
		var capturing = Args.ContainsKey("shot") || Args.ContainsKey("tour") || Args.ContainsKey("lineup") || Engine.GetWriteMoviePath() != "";
		if (!capturing && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Windowed)
		{
			var usable = DisplayServer.ScreenGetUsableRect();
			var h = (int)(usable.Size.Y * 0.85f);
			var w = System.Math.Min((int)(h * 16f / 9f), (int)(usable.Size.X * 0.92f));
			DisplayServer.WindowSetSize(new Vector2I(w, h));
			DisplayServer.WindowSetPosition(usable.Position + (usable.Size - new Vector2I(w, h)) / 2);
		}
		if (Args.TryGetValue("lineup", out var lineup))
		{
			AddChild(new Look.Lineup(lineup));
			return;
		}
		AddChild(new Game.Session { Name = "Session" });
		if (Args.ContainsKey("shot") || Args.ContainsKey("tour")) AddChild(new Capture());
	}
}

/** Saves the window after a number of frames and quits; can press actions on the way (for captures). */
public partial class Capture : Node
{
	int _frame;
	int _frames;
	readonly List<(int Frame, string Action, int Hold)> _keys = [];

	public override void _Ready()
	{
		_frames = int.Parse(Main.Args.GetValueOrDefault("frames", "120"));
		if (Main.Args.TryGetValue("keys", out var keys))
			foreach (var k in keys.Split(','))
			{
				var p = k.Split(':');
				if (p.Length >= 2) _keys.Add((int.Parse(p[0]), p[1], p.Length > 2 ? int.Parse(p[2]) : 2));
			}
	}

	static readonly (string Name, string Host, int X, int Y)[] Tour =
	[
		("lobby", "agnes_pillai", 8, 18), ("office", "bettina_arroyo", 26, 32), ("bridge", "milo_fairweather", 30, 17),
		("server", "pim_hartono", 55, 13), ("security", "ingrid_vasko", 54, 24), ("exec", "corwin_bellamy", 22, 4),
	];

	public override void _Process(double delta)
	{
		_frame++;
		if (Main.Args.TryGetValue("tour", out var dir))
		{
			const int every = 40;
			var i = (_frame - 10) / every;
			var phase = (_frame - 10) % every;
			if (_frame < 10) return;
			if (i >= Tour.Length) { GetTree().Quit(); return; }
			var t = Tour[i];
			if (phase == 0) GetNode<Game.Session>("../Session").DebugFocus(t.Host, new Ghostline.Core.Cell(t.X, t.Y));
			if (phase == every - 1)
			{
				var shot = GetViewport().GetTexture().GetImage();
				shot.SavePng($"{dir}/{t.Name}.png");
				GD.Print($"[tour] {t.Name}");
			}
			return;
		}
		foreach (var (f, action, hold) in _keys)
		{
			if (f == _frame) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true, Strength = 1 });
			if (f + hold == _frame) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
		}
		if (Main.Args.TryGetValue("shots", out var list))
		{
			var frames = System.Array.ConvertAll(list.Split(','), int.Parse);
			if (System.Array.IndexOf(frames, _frame) >= 0)
			{
				var p = Main.Args["shot"].Replace(".png", $"_{_frame}.png");
				GetViewport().GetTexture().GetImage().SavePng(p);
				GD.Print($"[capture] {p}");
			}
			if (_frame < frames[^1]) return;
			GetTree().Quit();
			return;
		}
		if (_frame < _frames) return;
		var path = Main.Args["shot"];
		var img = GetViewport().GetTexture().GetImage();
		img.SavePng(path);
		GD.Print($"[capture] {path} {img.GetWidth()}x{img.GetHeight()}");
		GetTree().Quit();
		new System.Threading.Thread(() =>
		{
			System.Threading.Thread.Sleep(4000);
			System.Environment.Exit(0);
		}) { IsBackground = true }.Start();
	}
}
