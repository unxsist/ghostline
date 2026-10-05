using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Sim;
using Ghostline.Ui;
using Ghostline.View;
using Godot;

namespace Ghostline.Game;

/**
 * What the night asks of you right now, worked out fresh every frame from where you are and what
 * you know, and where the HUD points: one goal, one marker, the key that does the next thing.
 */
public partial class Session
{
	static readonly Color GoalCol = new(1f, 0.72f, 0.25f);
	static readonly Color GuardCol = new(1f, 0.42f, 0.3f);
	readonly List<HudMarker> _marks = [];

	void Goals()
	{
		_marks.Clear();
		var show = _state is State.Play or State.Aim && !_hud.Card.Visible && !_hud.Menu.Visible;
		if (!show || _night.Phase == Phase.Ended)
		{
			_hud.Markers(_marks);
			_hud.Prompt(null);
			return;
		}
		var host = _night.Host;
		var from = host != null ? WorldView.At3(host, 0) : _eyes3 with { Y = 0 };
		var serverDoor = Door("door_server");
		var secDoor = Door("door_security");
		var security = _def.RoomIndex("security");
		var cctv = Array.FindIndex(_def.Terminals, t => t.Id == "term_security_cctv");

		if (_night.Phase == Phase.Opening)
		{
			Objective("Server room, east side. Spike the core rack.");
			if (serverDoor != null) Mark(CellAt(serverDoor.At, 1.2f), "SERVER ROOM", GoalCol, from);
		}
		else if (_meta.FootageFound)
		{
			Objective("The shooter went up to the gala. End of the demo: R plays the night again.");
			Mark(CellAt(_def.Opening.ExitUp, 1.2f), "THE GALA", GoalCol, from);
		}
		else if (host != null && _def.Floor.RoomAt(host.Cell) == security && cctv >= 0)
		{
			Objective("Pull tonight's camera footage from the archive.");
			Mark(CellAt(_def.Terminals[cctv].At, 1.4f), "CCTV ARCHIVE", GoalCol, from);
		}
		else if (secDoor != null && host != null && (secDoor.Roles.Contains(host.Role) || _meta.Knows(secDoor.Code)))
		{
			Objective(host.Role == "security" ? "You wear the badge. Walk into Security." : "You know the code. Walk into Security.");
			Mark(CellAt(secDoor.At, 1.2f), "SECURITY", GoalCol, from);
		}
		else if (secDoor != null)
		{
			Objective("Find who shot you. Security keeps the camera archive, and only guards get in: hop into one (SPACE).");
			Mark(CellAt(secDoor.At, 1.2f), "SECURITY", GoalCol, from);
			// Every guard you could take, nearest first.
			var guards = new List<Agent>();
			foreach (var a in _night.Agents)
				if (a.Possessable && a.Role == "security" && a.Mode != Mode.Possessed) guards.Add(a);
			guards.Sort((x, y) => WorldView.At3(x, 0).DistanceSquaredTo(from).CompareTo(WorldView.At3(y, 0).DistanceSquaredTo(from)));
			for (var i = 0; i < Math.Min(2, guards.Count); i++) Mark(WorldView.At3(guards[i], 2.3f), "GUARD", GuardCol, from);
		}
		_hud.Markers(_marks);

		// The key that does something right here.
		var term = host != null ? Array.FindIndex(_def.Terminals, t => _night.TerminalInReach(t.Index)) : -1;
		if (term >= 0 && !_night.Ghost.InBody && _state == State.Play)
		{
			var t = _def.Terminals[term];
			_hud.Prompt(_view.ScreenOf(CellAt(t.At, 1.6f)), "E", t.Id == "term_security_cctv" ? "CCTV ARCHIVE" : t.Title);
		}
		else _hud.Prompt(null);
	}

	DoorDef? Door(string id) => Array.Find(_def.Doors, d => d.Id == id);

	static Vector3 CellAt(Cell c, float h) => WorldView.Q8To3(c.X * 256 + 128, c.Y * 256 + 128, h);

	void Mark(Vector3 at, string label, Color col, Vector3 from) =>
		_marks.Add(new HudMarker(_view.ScreenOf(at), label, col, new Vector2(at.X - from.X, at.Z - from.Z).Length()));
}
