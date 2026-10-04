using System.Collections.Generic;
using Godot;

namespace Ghostline;

/**
 * The entry point. Command-line options after `--`:
 *   --skip-title          straight into the night
 *   --loop <n>            start at loop n (2+ opens at 22:03 as a ghost)
 *   --know a,b,c          start knowing these facts (for testing routes)
 *   --shot <png>          capture: wait --frames frames (120), save the window, quit
 *   --keys <script>       for captures: "f:action,f:action" presses an input action at frame f
 */
public partial class Main : Node
{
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
		AddChild(new Game.Session { Name = "Session" });
		if (Args.ContainsKey("shot")) AddChild(new Capture());
	}
}

/** Saves the window after a number of frames and quits; can press actions on the way (for captures). */
public partial class Capture : Node
{
	int _frame;
	int _frames;
	readonly List<(int Frame, string Action)> _keys = [];

	public override void _Ready()
	{
		_frames = int.Parse(Main.Args.GetValueOrDefault("frames", "120"));
		if (Main.Args.TryGetValue("keys", out var keys))
			foreach (var k in keys.Split(','))
			{
				var p = k.Split(':');
				if (p.Length == 2) _keys.Add((int.Parse(p[0]), p[1]));
			}
	}

	public override void _Process(double delta)
	{
		_frame++;
		foreach (var (f, action) in _keys)
		{
			if (f == _frame) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
			if (f + 2 == _frame) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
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
