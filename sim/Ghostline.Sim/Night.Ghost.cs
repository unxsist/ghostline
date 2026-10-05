using Ghostline.Core;

namespace Ghostline.Sim;

/** A body or machine you could jump into right now, and how it would go. */
public enum HopOdds { Clean, Struggle, LockedOut }

public readonly record struct HopTarget(HostKind Kind, int Index, HopOdds Odds);

public sealed partial class Night
{
	public const int HopRange = 10;       // cells, from a person's eyes
	public const int CameraRange = 11;
	public const int CameraHalfCone = 40; // brads (~56 degrees)
	public const int StruggleTicks = 20 * TPS;

	/** The agent you're in, or null (camera, or nothing yet). */
	public Agent? Host => Ghost.Kind == HostKind.Agent ? Agents[Ghost.Index] : null;

	/** Where your eyes are: the host's cell or the camera's. */
	public Cell Eyes => Ghost.Kind == HostKind.Camera ? World.Cameras[Ghost.Index].At : Host?.Cell ?? World.Opening.AgentSpawn;

	public bool CanHop => Phase == Phase.Night && !Ghost.InBody && Ghost.Kind != HostKind.None && Ghost.HopCooldown == 0;

	/** Everyone and everything you could hop into from where you are. */
	public List<HopTarget> HopTargets()
	{
		var list = new List<HopTarget>();
		if (!CanHop) return list;
		foreach (var a in Agents)
		{
			if (!a.Possessable || (Ghost.Kind == HostKind.Agent && a.Index == Ghost.Index)) continue;
			if (InSight(a.Cell)) list.Add(new HopTarget(HostKind.Agent, a.Index, Odds(a)));
		}
		if (Meta.Knows("camnet") && Ghost.Kind == HostKind.Agent)
			for (var c = 0; c < World.Cameras.Length; c++)
				if (World.Cameras[c].At.ChebyshevTo(Eyes) <= HopRange && Floor.Sees(Eyes, World.Cameras[c].At, OpenDoor))
					list.Add(new HopTarget(HostKind.Camera, c, HopOdds.Clean));
		return list;
	}

	/** Whether your current eyes see that cell (a person's range and sight, or a camera's cone). */
	public bool InSight(Cell c)
	{
		var eyes = Eyes;
		if (Ghost.Kind == HostKind.Camera)
		{
			if (c.ChebyshevTo(eyes) > CameraRange) return false;
			var angle = Dirs.Atan2Brads(c.Y - eyes.Y, c.X - eyes.X);
			if (Dirs.AngleDiff(angle, CameraFacing[Ghost.Index]) > CameraHalfCone) return false;
		}
		else if (c.ChebyshevTo(eyes) > HopRange) return false;
		return Floor.Sees(eyes, c, OpenDoor);
	}

	internal bool OpenDoor(Cell c) => Floor.DoorAt(c) is var d and >= 0 && DoorOpen[d] > 0;

	/** Whether a locked door at this cell stands open right now (sight passes through it). */
	public bool OpenDoorAt(Cell c) => OpenDoor(c);

	public bool HasLeverage(Agent a) => a.Def != null && Meta.Known.Any(f => World.Fact(f)?.Unlocks == $"leverage:{a.Def.Id}");

	public HopOdds Odds(Agent a) =>
		HasLeverage(a) ? HopOdds.Clean : a.Will >= 85 ? HopOdds.LockedOut : a.Will >= 60 ? HopOdds.Struggle : HopOdds.Clean;

	void Apply(Command c)
	{
		switch (c.Kind)
		{
			case CommandKind.Move: Steer(c.A, c.B, c.C != 0); break;
			case CommandKind.Face: Face(c.A); break;
			case CommandKind.Hop: Hop(c.A); break;
			case CommandKind.HopCamera: HopCamera(c.A, c.B != 0); break;
			case CommandKind.Pan:
				if (Ghost.Kind == HostKind.Camera) CameraFacing[Ghost.Index] = (CameraFacing[Ghost.Index] + Math.Sign(c.A) * 2) & 255;
				break;
			case CommandKind.ReadThought:
				if (Host?.Def is { } d && c.A >= 0 && c.A < d.Thoughts.Length && d.Thoughts[c.A].AfterSec <= GameSeconds) Learn(d.Thoughts[c.A].Fact);
				break;
			case CommandKind.ReadMessage:
				if (Host?.Def is { } m && c.A >= 0 && c.A < m.Messages.Length) Learn(m.Messages[c.A].Fact);
				break;
			case CommandKind.ReadMail:
				if (TerminalInReach(c.A) && c.B >= 0 && c.B < World.Terminals[c.A].Mails.Length) Learn(World.Terminals[c.A].Mails[c.B].Fact);
				break;
			case CommandKind.Deflect: Deflect(); break;
			case CommandKind.Shoot: Shoot(); break;
			case CommandKind.WatchFootage:
				var cctv = Array.FindIndex(World.Terminals, t => t.Id == "term_security_cctv");
				if (cctv >= 0 && TerminalInReach(cctv))
				{
					Meta.FootageFound = true;
					Emit(EventKind.FootageWatched, cctv);
					Emit(EventKind.AiLine, text: Meta.Say(World, "footage", repeat: true));
				}
				break;
		}
	}

	/** The terminal is within arm's reach of the person you're in. */
	public bool TerminalInReach(int t) => Host is { } h && t >= 0 && t < World.Terminals.Length && World.Terminals[t].At.ChebyshevTo(h.Cell) <= 1 && h.Mode != Mode.Down;

	void Learn(string? fact)
	{
		if (fact == null || !Meta.Learn(fact)) return;
		Emit(EventKind.FactLearned, World.Fact(fact)!.Index, text: fact);
		if (Meta.First("fact")) Emit(EventKind.AiLine, text: Meta.Say(World, "first_fact"));
	}

	/** Half the side of a body's square, in Q8, and how far off a door's line the corner nudge reaches. */
	public const int BodyHalf = 56, NudgeReach = 77;

	/** Whether this tick's commands moved or turned your host (the view sends Move every tick). */
	bool _moved, _faced;

	/** Turn your host to face a direction at once: aiming. Wins over the movement's facing this tick. */
	void Face(int brads)
	{
		if (Host is not { } h || h.Mode != Mode.Possessed) return;
		h.Facing = brads & 255;
		_faced = true;
	}

	/**
	 * Move the host you're in: any direction, speed scaled by the stick, instant start and stop.
	 * Walls slide you along them; door frames nudge you through. Locked doors open for its keycard,
	 * or for a code you know.
	 */
	void Steer(int brads, int magnitude, bool sneak)
	{
		if (Host is not { } h || h.Mode != Mode.Possessed) return;
		_moved = true;
		var speed = (sneak ? SneakSpeed : HostSpeed) * Math.Clamp(magnitude, 0, 256) / 256;
		if (speed == 0)
		{
			Stand(h);
			return;
		}
		h.Running = !sneak;
		h.Sneaking = sneak;
		if (!_faced) h.Facing = brads & 255;
		h.Pose = Pose.Walk;
		var (dx, dy) = Dirs.Step(brads, speed);
		if (!Slide(h, dx, true)) Nudge(h, dx, true, dy);
		if (!Slide(h, dy, false)) Nudge(h, dy, false, dx);
	}

	void Stand(Agent h)
	{
		h.Pose = Pose.Idle;
		h.Running = h.Sneaking = false;
	}

	/**
	 * Move a body along one axis. A step into something it may not enter stops it flush against it.
	 * Only the cells the leading edge newly reaches are checked. True if the whole step was taken.
	 */
	bool Slide(Agent h, int d, bool alongX)
	{
		if (d == 0) return true;
		var s = Math.Sign(d);
		var pos = alongX ? h.X : h.Y;
		var lead = (pos + s * BodyHalf) >> 8;
		var next = (pos + d + s * BodyHalf) >> 8;
		if (next != lead && !Reach(h, next, alongX))
		{
			pos = s > 0 ? next * 256 - 1 - BodyHalf : (next + 1) * 256 + BodyHalf;
			if (alongX) h.X = pos;
			else h.Y = pos;
			return false;
		}
		if (alongX) h.X += d;
		else h.Y += d;
		return true;
	}

	/** May the body's leading edge enter line `line` (a column moving along x, a row along y)? */
	bool Reach(Agent h, int line, bool alongX)
	{
		var side = alongX ? h.Y : h.X;
		var from = (side - BodyHalf) >> 8;
		var to = (side + BodyHalf) >> 8;
		for (var k = from; k <= to; k++)
		{
			var c = alongX ? new Cell(line, k) : new Cell(k, line);
			if (!CanEnter(h, c))
			{
				if (Floor.DoorAt(c) >= 0) Denied(h, c);
				return false;
			}
		}
		for (var k = from; k <= to; k++) EnterCell(h, alongX ? new Cell(line, k) : new Cell(k, line));
		return true;
	}

	/**
	 * The corner nudge: a step blocked by a door frame or a corridor corner, with the opening within
	 * NudgeReach of lining up, turns into a sideways slide toward the opening's centre line, at up
	 * to the blocked speed. It never pushes against the way you're steering sideways.
	 */
	void Nudge(Agent h, int d, bool alongX, int across)
	{
		if (d == 0) return;
		var s = Math.Sign(d);
		var line = ((alongX ? h.X : h.Y) + s * (BodyHalf + 1)) >> 8;
		var side = alongX ? h.Y : h.X;
		var best = int.MaxValue;
		for (var k = (side >> 8) - 1; k <= (side >> 8) + 1; k++)
		{
			var off = k * 256 + 128 - side;
			if (Math.Abs(off) > 128 - BodyHalf + NudgeReach || Math.Abs(off) >= Math.Abs(best)) continue;
			if (across != 0 && off != 0 && Math.Sign(across) != Math.Sign(off)) continue;
			if (!CanEnter(h, alongX ? new Cell(line, k) : new Cell(k, line))) continue;
			best = off;
		}
		if (best == int.MaxValue || best == 0) return;
		Slide(h, Math.Sign(best) * Math.Min(Math.Abs(best), Math.Abs(d)), !alongX);
	}

	/** Could your host step into this cell (no side effects)? Floor, then a lock it has the card or the code for. */
	bool CanEnter(Agent h, Cell c)
	{
		if (!Floor.Open(c)) return false;
		var d = Floor.DoorAt(c);
		if (d < 0 || DoorOpen[d] > 0) return true;
		var door = World.Doors[d];
		return door.Roles.Contains(h.Role) || (Meta.Knows(door.Code) && !Ghost.InBody && Alert < 60);
	}

	/** Your host steps into a cell it may enter: a locked door opens for its keycard, or for the code. */
	void EnterCell(Agent h, Cell c)
	{
		var d = Floor.DoorAt(c);
		if (d < 0 || DoorOpen[d] > 0) return;
		var door = World.Doors[d];
		DoorOpen[d] = 2 * TPS;
		if (door.Roles.Contains(h.Role))
		{
			Emit(EventKind.DoorOpen, d, h.Index);
			return;
		}
		var code = World.Fact(door.Code)?.Code ?? "????";
		Emit(EventKind.CodeUsed, d, h.Index, code);
		Meta.Ingenuity++;
		if (Meta.First("code")) Emit(EventKind.AiLine, text: Meta.Say(World, "code_used"));
		Ghost.Crime = true;
	}

	/** A locked door that won't open for your host says why (once a second). */
	void Denied(Agent h, Cell c)
	{
		if (Tick % TPS != 0) return;
		var d = Floor.DoorAt(c);
		var lockdown = Meta.Knows(World.Doors[d].Code) && !Ghost.InBody && Alert >= 60;
		Emit(EventKind.Denied, d, text: lockdown ? "LOCKDOWN: keypads disabled" : "LOCKED");
	}

	void Hop(int target)
	{
		if (!CanHop || target < 0 || target >= Agents.Count) return;
		var a = Agents[target];
		if (!a.Possessable || (Ghost.Kind == HostKind.Agent && Ghost.Index == target) || !InSight(a.Cell)) return;
		var odds = Odds(a);
		if (odds == HopOdds.LockedOut)
		{
			RaiseTrace(25);
			Ghost.HopCooldown = 2 * TPS;
			Meta.Use++;
			Emit(EventKind.Lockout, target);
			Bark(a, a.Def!.Barks.Suspicious, 4 * TPS);
			if (Meta.First("lockout")) Emit(EventKind.AiLine, text: Meta.Say(World, "lockout"));
			return;
		}
		if (HasLeverage(a) && a.Will >= 60)
		{
			Meta.Ingenuity++;
			Emit(EventKind.LeverageUsed, target);
		}
		RaiseTrace(odds == HopOdds.Struggle ? 20 : 8);
		var first = Meta.First("hop");
		TakeHost(a);
		if (odds == HopOdds.Struggle)
		{
			Ghost.Struggle = StruggleTicks;
			Meta.Use++;
			Emit(EventKind.Struggle, target);
			if (Meta.First("struggle")) Emit(EventKind.AiLine, text: Meta.Say(World, "struggle"));
		}
		else if (first) Emit(EventKind.AiLine, text: Meta.Say(World, "first_hop"));
	}

	void HopCamera(int cam, bool viaMesh)
	{
		if (!CanHop || !Meta.Knows("camnet") || cam < 0 || cam >= World.Cameras.Length) return;
		if (Ghost.Kind == HostKind.Camera && Ghost.Index == cam) return;
		if (!viaMesh && !HopTargets().Contains(new HopTarget(HostKind.Camera, cam, HopOdds.Clean))) return;
		RaiseTrace(viaMesh ? 12 : 6);
		Release();
		Ghost.Kind = HostKind.Camera;
		Ghost.Index = cam;
		Ghost.Since = Tick;
		Ghost.HopCooldown = TPS / 2;
		Emit(EventKind.Possess, cam, (int)HostKind.Camera);
		if (Meta.First("camera"))
		{
			Meta.Ingenuity++;
			Emit(EventKind.AiLine, text: Meta.Say(World, "camera"));
		}
	}

	/** Testing and captures only: put you in a resident directly, no rules. */
	public void DebugTakeHost(int index)
	{
		if (Phase == Phase.Night && index >= 0 && index < Agents.Count && Agents[index].Possessable) TakeHost(Agents[index], quiet: true);
	}

	/** Testing and captures only: move the host you're in to a cell. */
	public void DebugPlaceHost(Cell c)
	{
		if (Host is { } h && Floor.Open(c)) h.PlaceAt(c);
	}

	/** Step into a person. Whoever you leave wakes up with a gap. */
	void TakeHost(Agent a, bool quiet = false)
	{
		Release();
		Ghost.Kind = HostKind.Agent;
		Ghost.Index = a.Index;
		Ghost.Since = Tick;
		Ghost.SinceRoom = Floor.RoomAt(a.Cell);
		Ghost.Struggle = 0;
		Ghost.Crime = false;
		Ghost.HopCooldown = TPS / 2;
		a.Mode = Mode.Possessed;
		a.Path.Clear();
		a.PathAt = 0;
		a.Suspicion = 0;
		a.Pose = Pose.Idle;
		Emit(EventKind.Possess, a.Index, (int)HostKind.Agent);
		if (!quiet && Meta.First("host")) Emit(EventKind.AiLine, text: Meta.Say(World, "first_host"));
	}

	/** Leave whoever you're in: they come to, missing time. How much they missed decides what they do. */
	void Release()
	{
		if (Ghost.Kind != HostKind.Agent || Ghost.InBody) return;
		var h = Agents[Ghost.Index];
		Ghost.Kind = HostKind.None;
		if (h.Mode != Mode.Possessed) return;
		var held = Tick - Ghost.Since;
		var moved = Floor.RoomAt(h.Cell) != Ghost.SinceRoom;
		h.GapSeverity = (moved ? 2 : 0) + (held > 60 * TPS ? 1 : 0) + (Ghost.Crime ? 2 : 0) + (Ghost.Struggle > 0 ? 1 : 0);
		h.Mode = Mode.Dazed;
		h.Episode++;
		h.Dazed = 5 * TPS;
		h.Pose = Pose.Dazed;
		h.Running = h.Sneaking = false;
		if (h.GapSeverity == 0) Meta.Care++;
		else if (h.GapSeverity >= 3) Meta.Use++;
		Emit(EventKind.Unpossess, h.Index, h.GapSeverity);
		Emit(EventKind.Gap, h.Index);
		Bark(h, h.Def!.Barks.Gap, 6 * TPS);
	}

	/** A strong will pushes you out; you land in the nearest mind that will have you. */
	void StruggleTick()
	{
		if (Ghost.Kind != HostKind.Agent || Ghost.Struggle <= 0) return;
		if (--Ghost.Struggle > 0) return;
		var from = Agents[Ghost.Index];
		var landing = Agents.Where(a => a.Possessable && a.Index != from.Index && Odds(a) == HopOdds.Clean)
			.OrderBy(a => a.Cell.DistSq(from.Cell)).ThenBy(a => a.Index).FirstOrDefault();
		RaiseTrace(10);
		Emit(EventKind.Ejected, from.Index);
		if (landing != null) TakeHost(landing, quiet: true);
	}

	/** Your host brushes off whoever's getting curious. */
	void Deflect()
	{
		if (Host is not { } h || Ghost.InBody || Ghost.DeflectCooldown > 0 || h.Def == null) return;
		Ghost.DeflectCooldown = 8 * TPS;
		Bark(h, h.Def.Barks.Deflect, 2 * TPS);
		var calmed = false;
		foreach (var o in Agents)
		{
			if (o.Suspicion <= 0 || o.Cell.ChebyshevTo(h.Cell) > 7) continue;
			o.Suspicion = Math.Max(0, o.Suspicion - 600);
			calmed = true;
			if (o.Mode == Mode.Investigate && o.Suspicion < 400) o.Timer = 0;
		}
		Emit(EventKind.Deflect, h.Index);
		if (calmed) Meta.Ingenuity++;
	}

	/** Only an armed host can shoot. It is loud, and the AI is watching. */
	void Shoot()
	{
		if (Host is not { } h || !h.Armed || Ghost.InBody) return;
		Agent? target = null;
		long best = long.MaxValue;
		foreach (var a in Agents)
		{
			if (a == h || !a.Present || a.Mode == Mode.Down || a.Kind == AgentKind.Body) continue;
			var dist = a.Cell.DistSq(h.Cell);
			if (dist > 12 * 12) continue;
			var angle = Dirs.Atan2Brads(a.Y - h.Y, a.X - h.X);
			if (Dirs.AngleDiff(angle, h.Facing) > 24 || !Floor.Sees(h.Cell, a.Cell, OpenDoor)) continue;
			if (dist < best)
			{
				best = dist;
				target = a;
			}
		}
		Emit(EventKind.Shot, h.Index, target?.Index ?? -1);
		Emit(EventKind.Noise, h.Index, 16);
		RaiseAlert(40);
		Ghost.Crime = true;
		Meta.Violence += 3;
		if (target != null)
		{
			if (target.Mode == Mode.Possessed && Ghost.Index == target.Index) return;
			target.Mode = Mode.Down;
			target.Pose = Pose.Down;
			target.Path.Clear();
		}
		// Everyone who heard it runs for it.
		foreach (var a in Agents)
		{
			if (a.Kind != AgentKind.Resident || a.Mode is not (Mode.Schedule or Mode.Investigate) || a.Cell.ChebyshevTo(h.Cell) > 16) continue;
			if (a.Role == "security")
			{
				a.Mode = Mode.Investigate;
				a.Watching = h.Index;
				a.Timer = 15 * TPS;
				a.Suspicion = 1000;
				continue;
			}
			a.Mode = Mode.Flee;
			a.Running = true;
			WalkTo(a, World.Opening.AgentSpawn);
			Bark(a, a.Def!.Barks.Alarm, 4 * TPS);
		}
	}
}
