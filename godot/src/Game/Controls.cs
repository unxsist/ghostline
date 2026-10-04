using Godot;

namespace Ghostline.Game;

/** The input map, defined in code: keyboard + mouse and gamepad, side by side from day one. */
public static class Controls
{
	public const string Left = "move_left", Right = "move_right", Up = "move_up", Down = "move_down";
	public const string Run = "run", Hop = "hop", Interact = "interact", Mind = "mind", Deflect = "deflect";
	public const string Shoot = "shoot", Board = "board", Mesh = "mesh", Wait = "wait", Pause = "pause", Cancel = "menu_close";

	public static void Register()
	{
		Add(Left, Key.A, Key.Left, axis: (JoyAxis.LeftX, -1), button: JoyButton.DpadLeft);
		Add(Right, Key.D, Key.Right, axis: (JoyAxis.LeftX, 1), button: JoyButton.DpadRight);
		Add(Up, Key.W, Key.Up, axis: (JoyAxis.LeftY, -1), button: JoyButton.DpadUp);
		Add(Down, Key.S, Key.Down, axis: (JoyAxis.LeftY, 1), button: JoyButton.DpadDown);
		Add(Run, Key.Shift, axis: (JoyAxis.TriggerLeft, 1));
		Add(Hop, Key.Space, button: JoyButton.X, mouse: MouseButton.Right);
		Add(Interact, Key.E, button: JoyButton.A);
		Add(Mind, Key.Tab, button: JoyButton.Y);
		Add(Deflect, Key.Q, button: JoyButton.B);
		Add(Shoot, Key.F, axis: (JoyAxis.TriggerRight, 1));
		Add(Board, Key.C, button: JoyButton.Back);
		Add(Mesh, Key.M, button: JoyButton.RightShoulder);
		Add(Wait, Key.T, button: JoyButton.LeftShoulder);
		Add(Pause, Key.Escape, button: JoyButton.Start);
		Add(Cancel, Key.Tab, Key.C, Key.M, button: JoyButton.B);
		// Menus: WASD and the stick move between entries too.
		InputMap.ActionAddEvent("ui_up", new InputEventKey { PhysicalKeycode = Key.W });
		InputMap.ActionAddEvent("ui_down", new InputEventKey { PhysicalKeycode = Key.S });
		InputMap.ActionAddEvent("ui_up", new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -1 });
		InputMap.ActionAddEvent("ui_down", new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = 1 });
	}

	static void Add(string action, Key key = Key.None, Key key2 = Key.None, Key key3 = Key.None,
		(JoyAxis Axis, int Sign)? axis = null, JoyButton button = JoyButton.Invalid, MouseButton mouse = MouseButton.None)
	{
		if (InputMap.HasAction(action)) InputMap.EraseAction(action);
		InputMap.AddAction(action, 0.35f);
		foreach (var k in new[] { key, key2, key3 })
			if (k != Key.None) InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k });
		if (axis is { } a) InputMap.ActionAddEvent(action, new InputEventJoypadMotion { Axis = a.Axis, AxisValue = a.Sign });
		if (button != JoyButton.Invalid) InputMap.ActionAddEvent(action, new InputEventJoypadButton { ButtonIndex = button });
		if (mouse != MouseButton.None) InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = mouse });
	}

	public static string Help => """
		[b]Moving[/b]
		WASD / left stick: walk your host · Shift / LT: run (people notice)

		[b]Being a ghost[/b]
		Space / right mouse / X: aim a hop. The night freezes while you choose.
		  Pick with the mouse, WASD or the stick; Space / click / A to jump; Esc / B to cancel.
		  [color=#73f2ff]cyan[/color] clean · [color=#ffb840]amber[/color] they'll fight you · [color=#ff5050]red X[/color] too strong-willed (find leverage)
		Tab / Y: read your host's mind (thoughts, messages)
		E / A: use the terminal you're standing at
		M / RB: the camera mesh (once you know how to get in)
		Q / B: have your host brush off whoever's getting curious
		F / RT: shoot (armed hosts only; loud, and the AI is watching)
		T / LB: wait in the mesh (skip ahead until something happens)
		C / Back: case board: everything you've learned, across every loop

		[b]The night[/b]
		Vision cones are always shown: white staff, amber security, red when suspicious.
		ALERT rises when people report what they saw. TRACE rises every time you hop.
		Both full and the mesh purges you: the night starts over. At 05:00 it starts over anyway.
		Whatever you learned stays with you.
		""";
}
