using System;
using System.Linq;
using Ghostline.Core;
using Ghostline.Sim;
using Ghostline.View;
using Godot;

namespace Ghostline.Game;

public partial class Session
{
	/**
	 * Plays the demo like a person would, through the same input the player has (move, aim, attack,
	 * hop, use), so a recording shows the real game: `--autoplay clean` takes a guard and walks into
	 * Security; `--autoplay loud` shoots on the way and has to jump out of a dying host.
	 */
	sealed class AutoPilot(Session s, string plan)
	{
		public Vector2? Move { get; private set; }
		public Vector2? Aim { get; private set; }
		public bool? Attack { get; private set; }
		public int? HopTo { get; private set; }
		readonly bool _loud = plan == "loud";
		double _t, _modalFor, _hopWait;
		bool _begun, _used;
		string _stage = "";

		/** Log each new stage with the real and game clocks (for headless runs and recordings). */
		void Stage(string what)
		{
			if (what == _stage) return;
			_stage = what;
			GD.Print($"[autoplay] {_t:0.0}s {s._night.Clock()} {what}");
		}

		public void Tick(double dt, bool title, bool modal)
		{
			_t += dt;
			Move = Vector2.Zero;
			Aim = null;
			Attack = false;
			HopTo = null;
			if (title)
			{
				// A moment on the title, then Begin.
				if (!_begun && _t > 2.5)
				{
					_begun = true;
					Press(Key.Enter);
				}
				return;
			}
			if (modal)
			{
				// Read a card for a breath, then close it.
				_modalFor += dt;
				if (s._hud.Card.Visible && _modalFor > 3.2)
				{
					_modalFor = 0;
					Press(Key.Space);
				}
				return;
			}
			_modalFor = 0;
			var n = s._night;
			if (s._state == State.Aim)
			{
				HopTo = Pick();
				return;
			}
			if (n.Host is not { } h)
			{
				Stage(n.Ghost.Ejected > 0 ? "ejected" : "no host");
				return;
			}
			Stage(n.Ghost.InBody ? "opening" : n.Meta.FootageFound ? "footage found" : $"in {h.Name} ({h.Role})");
			if (n.Ghost.InBody)
			{
				// Out of the lift and to the edge of the atrium, looking at the bridge.
				Walk(h, new Cell(16, 18));
				Aim = WorldView.CellCentre(new Cell(26, 17));
				return;
			}
			if (n.Meta.FootageFound) return;
			var security = s._def.RoomIndex("security");
			if (h.Role != "security")
			{
				// Find a guard and jump in.
				var guard = Guards(n).FirstOrDefault();
				if (n.HopTargets().Any(t => t.Kind == HostKind.Agent && n.Agents[t.Index].Role == "security"))
				{
					if ((_hopWait += dt) > 0.6 && n.CanHop)
					{
						_hopWait = 0;
						s.BeginAim();
					}
					Aim = guard != null ? WorldView.FromQ8(guard.X, guard.Y) : null;
					return;
				}
				if (guard != null) Walk(h, guard.Cell);
				return;
			}
			// In a guard: straight to Security and the archive. Loud: shoot whoever's in the way.
			if (_loud && Enemy(n, h) is { } foe)
			{
				Aim = WorldView.FromQ8(foe.X, foe.Y);
				Attack = true;
				return;
			}
			var cctv = s._def.Terminals.First(t => t.Id == "term_security_cctv");
			if (n.Floor.RoomAt(h.Cell) == security && n.TerminalInReach(cctv.Index))
			{
				if (!_used)
				{
					_used = true;
					s.Interact();
				}
				return;
			}
			var goal = n.Floor.RoomAt(h.Cell) == security ? Beside(n, cctv.At) : s._def.Doors.First(d => d.Id == "door_security").At + new Cell(1, 0);
			Walk(h, goal);
		}

		/** Whom to hop into: a guard if one's in reach, else whoever's nearest. */
		int? Pick()
		{
			var n = s._night;
			var ts = n.HopTargets().Where(t => t.Kind == HostKind.Agent).ToList();
			if (ts.Count == 0) return null;
			var guard = ts.Where(t => n.Agents[t.Index].Role == "security").Select(t => (int?)t.Index).FirstOrDefault();
			return guard ?? ts[0].Index;
		}

		static Agent[] Guards(Night n) =>
		[
			.. n.Agents.Where(a => a.Possessable && a.Role == "security" && a.Mode != Mode.Possessed && n.Odds(a) == HopOdds.Clean)
				.OrderBy(a => a.Cell.DistSq(n.Eyes)),
		];

		static Agent? Enemy(Night n, Agent h) => n.Agents
			.Where(a => a != h && a.Present && a.Mode != Mode.Down && a.Kind == AgentKind.Resident && a.Armed
				&& a.Cell.ChebyshevTo(h.Cell) <= 8 && n.Floor.Sees(h.Cell, a.Cell, n.OpenDoorAt))
			.OrderBy(a => a.Cell.DistSq(h.Cell)).FirstOrDefault();

		static Cell Beside(Night n, Cell at)
		{
			foreach (var d in (int[])[2, 6, 0, 4])
			{
				var c = at + ((Dir8)d).Step();
				if (n.Floor.Open(c)) return c;
			}
			return at;
		}

		/** Steer along the floor's own path, the way a player would hold the stick. */
		void Walk(Agent h, Cell goal)
		{
			var n = s._night;
			var path = n.Floor.Path(h.Cell, goal, c => n.Floor.Open(c) && (n.Floor.DoorAt(c) is var d && (d < 0
				|| n.Meta.Knows(s._def.Doors[d].Code) || s._def.Doors[d].Roles.Contains(h.Role) || n.OpenDoorAt(c))));
			var next = path is { Count: > 0 } ? path[Math.Min(1, path.Count - 1)] : goal;
			if (path is { Count: > 0 } && path[0] != next && Math.Abs(h.X - (path[0].X * 256 + 128)) + Math.Abs(h.Y - (path[0].Y * 256 + 128)) > 90) next = path[0];
			var to = new Vector2(next.X * 256 + 128 - h.X, next.Y * 256 + 128 - h.Y);
			if (to.Length() < 24) return;
			// The floor direction back to screen space (x right, y down).
			var yaw = Mathf.DegToRad(WorldView.Yaw);
			var right = new Vector2(MathF.Cos(yaw), -MathF.Sin(yaw));
			var down = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
			var w = to.Normalized();
			Move = new Vector2(w.Dot(right), w.Dot(down));
			Aim ??= WorldView.FromQ8(h.X, h.Y) + w * WorldView.Px * 3;
		}

		static void Press(Key key)
		{
			Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
			Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
		}
	}
}
