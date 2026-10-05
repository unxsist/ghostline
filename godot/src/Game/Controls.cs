using Godot;

namespace Ghostline.Game;

/** The input map, defined in code: keyboard + mouse and gamepad, side by side from day one. */
public static class Controls
{
	public const string Left = "move_left", Right = "move_right", Up = "move_up", Down = "move_down";
	public const string AimLeft = "aim_left", AimRight = "aim_right", AimUp = "aim_up", AimDown = "aim_down";
	public const string Sneak = "sneak", Attack = "attack", Hop = "hop", Interact = "interact", Restart = "restart";
	public const string Mind = "mind", Deflect = "deflect", Board = "board", Mesh = "mesh", Wait = "wait", Pause = "pause", Cancel = "menu_close";
	/** Older names for the same actions. */
	public const string Run = Sneak, Shoot = Attack;

	public static void Register()
	{
		Add(Left, Key.A, Key.Left, axis: (JoyAxis.LeftX, -1), button: JoyButton.DpadLeft);
		Add(Right, Key.D, Key.Right, axis: (JoyAxis.LeftX, 1), button: JoyButton.DpadRight);
		Add(Up, Key.W, Key.Up, axis: (JoyAxis.LeftY, -1), button: JoyButton.DpadUp);
		Add(Down, Key.S, Key.Down, axis: (JoyAxis.LeftY, 1), button: JoyButton.DpadDown);
		Add(AimLeft, axis: (JoyAxis.RightX, -1));
		Add(AimRight, axis: (JoyAxis.RightX, 1));
		Add(AimUp, axis: (JoyAxis.RightY, -1));
		Add(AimDown, axis: (JoyAxis.RightY, 1));
		Add(Sneak, Key.Shift, axis: (JoyAxis.TriggerLeft, 1));
		Add(Attack, Key.F, axis: (JoyAxis.TriggerRight, 1), mouse: MouseButton.Left);
		Add(Hop, Key.Space, button: JoyButton.X, mouse: MouseButton.Right);
		Add(Interact, Key.E, button: JoyButton.A);
		Add(Restart, Key.R, button: JoyButton.Back);
		Add(Mind, Key.Tab, button: JoyButton.Y);
		Add(Deflect, Key.Q, button: JoyButton.B);
		Add(Board, Key.C, button: JoyButton.RightStick);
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
		InputMap.AddAction(action, 0.2f);
		foreach (var k in new[] { key, key2, key3 })
			if (k != Key.None) InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k });
		if (axis is { } a) InputMap.ActionAddEvent(action, new InputEventJoypadMotion { Axis = a.Axis, AxisValue = a.Sign });
		if (button != JoyButton.Invalid) InputMap.ActionAddEvent(action, new InputEventJoypadButton { ButtonIndex = button });
		if (mouse != MouseButton.None) InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = mouse });
	}

	public static string Help => """
		[b]Moving and fighting[/b]
		WASD / left stick: move your host · Shift / LT: sneak (quiet)
		Mouse / right stick: aim · Click / F / RT: attack
		  An armed host shoots: one shot, one body. Anyone else throws a punch that puts people down.
		  Guns drop when their owner falls: walk over one to take it.

		[b]Being a ghost[/b]
		Space / right mouse / X: hop. Time almost stops while you choose.
		  Pick with the mouse, WASD or the stick; Space / click / A to jump; Esc / B to cancel.
		  [color=#73f2ff]cyan[/color] clean · [color=#ffb840]amber[/color] they'll fight you · [color=#ff5050]red X[/color] too strong-willed (find leverage)
		  If your host dies, you get a breath of slow time to jump out. Miss it and the night starts over.
		E / A: use the terminal you're standing at
		R / Back: start the night over from 22:03 (you keep what you know)

		[b]Going quiet[/b]
		Tab / Y: read your host's mind (thoughts, messages)
		M / RB: the camera mesh (once you know how to get in)
		Q / B: have your host brush off whoever's getting curious
		T / LB: wait in the mesh (skip ahead until something happens)
		C / R3: case board: everything you've learned, across every loop

		[b]The night[/b]
		Vision cones are always shown. A red line means someone is about to fire.
		ALERT rises when people report what they saw. TRACE rises every time you hop.
		Both full and the mesh purges you: the night starts over. At 05:00 it starts over anyway.
		""";
}
