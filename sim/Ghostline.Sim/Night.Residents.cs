using Ghostline.Core;

namespace Ghostline.Sim;

public sealed partial class Night
{
	const int PurposeSpot = 2, PurposeBark = 3, PurposeWait = 4, PurposeLine = 5;

	/** Where a resident should be: the latest block whose time has come. */
	void UpdateSchedule(Agent a)
	{
		var s = a.Def!.Schedule;
		var b = -1;
		for (var i = 0; i < s.Length; i++) if (s[i].AtSec <= GameSeconds) b = i;
		if (b < 0) b = 0;
		if (b != a.Block)
		{
			a.Block = b;
			StartBlock(a);
		}
	}

	/** Begin (or resume) the current block from wherever the resident is standing. */
	void StartBlock(Agent a)
	{
		var blk = a.Def!.Schedule[a.Block];
		a.Act = blk.Do;
		a.ActRoom = blk.Room;
		a.RouteAt = 0;
		a.Timer = 0;
		a.FaceGoal = -1;
		if (a.Mode == Mode.Gone && blk.Do != Activity.Leave)
		{
			// Back from wherever they went: out of the elevator.
			a.PlaceAt(World.Opening.AgentSpawn);
			Emit(EventKind.Arrive, a.Index);
		}
		a.Mode = Mode.Schedule;
		var goal = blk.Do switch
		{
			Activity.Leave => World.Opening.AgentSpawn,
			Activity.Talk when blk.With >= 0 => TalkSpot(a, blk),
			Activity.Patrol when blk.Route.Length > 0 => StopCell(a, blk.Route[0]),
			Activity.Wander or Activity.Clean or Activity.Smoke => RandomCell(a, blk.Room),
			_ => UseSpot(a, blk.Do, blk.Room),
		};
		WalkTo(a, goal);
	}

	/** Where a patrol stop sends a resident: its fixed cell, or anywhere in its room. */
	Cell StopCell(Agent a, RouteStop s) => s.At ?? RandomCell(a, s.Room);

	Cell RandomCell(Agent a, int room)
	{
		var cells = Floor.RoomCells(room);
		return cells.Count == 0 ? a.Cell : cells[Rng.Range(_seed, a.Index, PurposeSpot, a.Draws++, cells.Count)];
	}

	/** A cell next to a prop that serves the activity (a desk to work at, a machine to get coffee from). */
	Cell UseSpot(Agent a, Activity act, int room)
	{
		var use = act switch
		{
			Activity.Work => "work", Activity.Coffee => "coffee", Activity.Meeting => "meeting",
			Activity.Sleep => "sleep", Activity.Guard => "guard", _ => "",
		};
		var spots = new List<(Cell Spot, Cell Prop)>();
		void Around(Cell at, int w, int h)
		{
			for (var y = at.Y - 1; y <= at.Y + h; y++)
				for (var x = at.X - 1; x <= at.X + w; x++)
				{
					var c = new Cell(x, y);
					var edge = x == at.X - 1 || x == at.X + w || y == at.Y - 1 || y == at.Y + h;
					var corner = (x == at.X - 1 || x == at.X + w) && (y == at.Y - 1 || y == at.Y + h);
					if (edge && !corner && Floor.Open(c) && Floor.RoomAt(c) == room) spots.Add((c, new Cell(Math.Clamp(x, at.X, at.X + w - 1), Math.Clamp(y, at.Y, at.Y + h - 1))));
				}
		}
		foreach (var p in World.Props)
			if (p.Kind.Use == use && Floor.RoomAt(p.At) == room) Around(p.At, p.Kind.W, p.Kind.H);
		if (use == "work")
			foreach (var t in World.Terminals)
				if (t.Room == room) Around(t.At, 1, 1);
		if (spots.Count == 0) return RandomCell(a, room);
		var pick = spots[Rng.Range(_seed, a.Index, PurposeSpot, a.Draws++, spots.Count)];
		a.FaceGoal = Dirs.Atan2Brads(pick.Prop.Y - pick.Spot.Y, pick.Prop.X - pick.Spot.X);
		return pick.Spot;
	}

	/** Two people talking meet at the same spot: the one with the lower index picks it. */
	Cell TalkSpot(Agent a, BlockDef blk)
	{
		var lo = Math.Min(a.Index, blk.With);
		var cells = Floor.RoomCells(blk.Room);
		if (cells.Count == 0) return a.Cell;
		var spot = cells[Rng.Range(_seed, lo, PurposeSpot + 100, blk.AtSec, cells.Count)];
		if (a.Index == lo) return spot;
		foreach (var d in (int[])[0, 4, 6, 2, 1, 3, 5, 7])
		{
			var c = spot + ((Dir8)d).Step();
			if (Floor.Open(c) && Floor.RoomAt(c) == blk.Room) return c;
		}
		return spot;
	}

	/** Path an agent to a cell. `quiet`: a chase, not the authored night, so a dead end isn't a content problem. */
	internal void WalkTo(Agent a, Cell goal, bool quiet = false)
	{
		a.Goal = goal;
		var path = Floor.Path(a.Cell, goal, c => Passable(a, c));
		if (path == null && a.Cell != goal && !quiet) Problems.Add($"{Clock()} {a.Def?.Id ?? a.Name}: no way from {a.Cell} to {goal}");
		a.Path = path ?? [];
		a.PathAt = 0;
	}

	/** Things that went wrong with the authored night (unreachable spots); `ghl sim run` lists them. */
	public List<string> Problems { get; } = [];

	/**
	 * Whether this agent may enter the cell: open floor, and for locked doors a keycard, or (for a
	 * resident going about their night) a door into or out of the room their schedule takes them
	 * to: the janitor knows the code to the rooms he cleans. Your hosts get no such favour.
	 */
	internal bool Passable(Agent a, Cell c)
	{
		if (!Floor.Open(c)) return false;
		var d = Floor.DoorAt(c);
		if (d < 0 || World.Doors[d].Roles.Contains(a.Role) || DoorOpen[d] > 0) return true;
		if (a.Kind != AgentKind.Resident || a.Mode == Mode.Possessed) return false;
		var rooms = DoorRooms(d);
		return rooms.Contains(a.ActRoom) || rooms.Contains(Floor.RoomAt(a.Cell));
	}

	readonly Dictionary<int, int[]> _doorRooms = [];

	/** The rooms on either side of a locked door. */
	int[] DoorRooms(int d)
	{
		if (_doorRooms.TryGetValue(d, out var r)) return r;
		var at = World.Doors[d].At;
		r = [.. new[] { 0, 2, 4, 6 }.Select(k => Floor.RoomAt(at + ((Dir8)k).Step())).Where(x => x >= 0).Distinct()];
		_doorRooms[d] = r;
		return r;
	}

	/** One agent's decision for this tick. */
	void Think(Agent a)
	{
		if (a.BarkCooldown > 0) a.BarkCooldown--;
		if (a.Cooldown > 0) a.Cooldown--;
		switch (a.Mode)
		{
			case Mode.Down:
				if (!a.Dead && a.Kind == AgentKind.Resident && --a.Dazed <= 0) ComeTo(a);
				return;
			case Mode.Possessed or Mode.Scripted:
				return;
			case Mode.Engage:
				Engage(a);
				return;
			case Mode.Gone:
				if (a.Kind == AgentKind.Resident) UpdateSchedule(a);
				return;
			case Mode.Dazed:
				a.Pose = Pose.Dazed;
				if (--a.Dazed > 0) return;
				if (a.GapSeverity >= 3)
				{
					// Lost time, woke somewhere wrong: they go and tell security.
					a.Mode = Mode.Report;
					WalkTo(a, SecurityDesk());
				}
				else StartBlock(a);
				return;
			case Mode.Report:
				if (a.PathAt < a.Path.Count) return;
				Emit(EventKind.Report, a.Index);
				Bark(a, a.Def!.Barks.Alarm.Length > 0 ? a.Def.Barks.Alarm : a.Def.Barks.Suspicious);
				RaiseAlert(20);
				a.Suspicion = 0;
				a.GapSeverity = 0;
				StartBlock(a);
				return;
			case Mode.Investigate:
				if (--a.Timer <= 0 || a.Watching < 0 || Ghost.Kind != HostKind.Agent || Ghost.Index != a.Watching)
				{
					a.Watching = -1;
					StartBlock(a);
					return;
				}
				var target = Agents[a.Watching];
				a.Facing = Dirs.Atan2Brads(target.Y - a.Y, target.X - a.X);
				if (a.Cell.ChebyshevTo(target.Cell) > 2 && a.PathAt >= a.Path.Count && Tick % 15 == 0) WalkTo(a, target.Cell);
				if (a.Cell.ChebyshevTo(target.Cell) <= 2) a.Path.Clear();
				return;
			case Mode.Flee:
				if (a.PathAt >= a.Path.Count) StartBlock(a);
				return;
		}

		// Following the schedule.
		UpdateSchedule(a);
		if (a.PathAt < a.Path.Count) return;
		var blk = a.Def!.Schedule[a.Block];
		switch (a.Act)
		{
			case Activity.Leave:
				a.Mode = Mode.Gone;
				Emit(EventKind.Leave, a.Index);
				return;
			case Activity.Patrol when blk.Route.Length > 0:
				a.Pose = Pose.Idle;
				if (a.Timer == 0) a.Timer = 3 * TPS + Rng.Range(_seed, a.Index, PurposeWait, a.Draws++, 4 * TPS);
				if (--a.Timer > 0) break;
				a.RouteAt = (a.RouteAt + 1) % blk.Route.Length;
				WalkTo(a, StopCell(a, blk.Route[a.RouteAt]));
				break;
			case Activity.Wander or Activity.Clean or Activity.Smoke:
				a.Pose = a.Act == Activity.Clean ? Pose.Use : Pose.Idle;
				if (a.Timer == 0) a.Timer = 4 * TPS + Rng.Range(_seed, a.Index, PurposeWait, a.Draws++, 8 * TPS);
				if (--a.Timer > 0) break;
				WalkTo(a, RandomCell(a, a.ActRoom));
				break;
			case Activity.Talk when blk.With >= 0:
				var partner = Agents[blk.With];
				a.Pose = Pose.Idle;
				if (partner.Present) a.Facing = Dirs.Atan2Brads(partner.Y - a.Y, partner.X - a.X);
				if (a.BarkCooldown == 0 && partner.Cell.ChebyshevTo(a.Cell) <= 2 && partner.Mode == Mode.Schedule)
					Bark(a, a.Def.Barks.Idle, 6 * TPS);
				break;
			default:
				a.Pose = a.Act is Activity.Work or Activity.Meeting ? Pose.Use : Pose.Idle;
				if (a.FaceGoal >= 0) a.Facing = a.FaceGoal;
				break;
		}
		if (a.BarkCooldown == 0 && Rng.Range(_seed, a.Index, PurposeBark, Tick, 900) == 0) Bark(a, a.Def.Barks.Idle);
	}

	/** Where reports are made: the corridor outside the security office. */
	Cell SecurityDesk()
	{
		var door = Array.Find(World.Doors, d => d.Roles.Contains("security") && d.Roles.Length == 1) ?? World.Doors[^1];
		return door.At + new Cell(-1, 0);
	}

	internal void Bark(Agent a, string[] lines, int cooldown = 12 * TPS)
	{
		if (lines.Length == 0) return;
		var line = lines[Rng.Range(_seed, a.Index, PurposeLine, Tick, lines.Length)];
		Emit(EventKind.Bark, a.Index, text: line);
		a.BarkCooldown = cooldown + Rng.Range(_seed, a.Index, PurposeWait, Tick, 10 * TPS);
	}

	/** Walk along the path, a cell centre at a time. */
	void Move(Agent a)
	{
		if (a.Mode is Mode.Possessed or Mode.Down or Mode.Gone or Mode.Dazed) return;
		if (a.PathAt >= a.Path.Count)
		{
			if (a.Pose == Pose.Walk) a.Pose = Pose.Idle;
			a.Running = false;
			if (a.Mode == Mode.Scripted && a.Kind == AgentKind.Shooter && Phase == Phase.Night)
			{
				a.Mode = Mode.Gone;
				Emit(EventKind.Leave, a.Index);
			}
			return;
		}
		var next = a.Path[a.PathAt];
		var d = Floor.DoorAt(next);
		if (d >= 0 && DoorOpen[d] == 0)
		{
			if (!Passable(a, next))
			{
				WalkTo(a, a.Goal, quiet: a.Mode is Mode.Engage or Mode.Flee);
				if (a.Path.Count == 0) a.PathAt = 0;
				return;
			}
			DoorOpen[d] = 2 * TPS;
			Emit(EventKind.DoorOpen, d, a.Index);
		}
		var tx = next.X * 256 + 128;
		var ty = next.Y * 256 + 128;
		var dx = tx - a.X;
		var dy = ty - a.Y;
		var speed = a.Mode is Mode.Flee or Mode.Report || a.Running ? RunSpeed : WalkSpeed;
		var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
		if (dist <= speed)
		{
			a.X = tx;
			a.Y = ty;
			a.PathAt++;
		}
		else
		{
			a.X += dx * speed / dist;
			a.Y += dy * speed / dist;
		}
		a.Facing = Dirs.Atan2Brads(dy, dx);
		a.Pose = Pose.Walk;
	}
}
