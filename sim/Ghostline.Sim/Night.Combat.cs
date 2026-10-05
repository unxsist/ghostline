using Ghostline.Core;

namespace Ghostline.Sim;

/**
 * Violence, kept short. Guns are hitscan and kill in one hit; bare hands knock people out. A gun
 * drops where its owner falls, and the host you're in picks it up by walking over it. Armed guards
 * answer with a telegraphed shot (Engage). Bullets fly where sight goes: walls, exterior windows,
 * shut locked doors and the elevator stop them; glass, the atrium void, desks and plants don't.
 */
public sealed partial class Night
{
	public const int GunRange = 14;            // cells
	public const int BodyRadius = 90;          // Q8 (~0.35 m): how close a bullet must pass to hit
	public const int FireTicks = 8;            // your host's time between shots (~0.25 s)
	public const int StrikeReach = 282;        // Q8 (1.1 m)
	public const int StrikeArc = 40;           // brads each side of the facing
	public const int StrikeTicks = 12;         // ~0.4 s between strikes
	public const int KnockoutTicks = 20 * TPS; // out cold, then dazed, then off to report it
	public const int HostileTicks = 10 * TPS;  // how long an attacker stays fair game
	public const int WarnTicks = 2 * TPS;      // a guard's warning before an armed trespasser is fair game
	public const int AimTicks = 12;            // the telegraph before a guard's first shot (0.4 s)
	public const int ReAimTicks = 8;           // and before each shot after it
	public const int AimLockTicks = 4;         // the last ticks of a telegraph the aim stops following
	public const int GuardFireGap = 21;        // ticks from one guard shot to the next (0.7 s)
	public const int CalmTicks = 15 * TPS;     // a guard stands down after this long without the target
	public const int PickupReach = 128;        // Q8 (0.5 m)
	public const int EjectTicks = 15;          // your window to hop out of a host that went down
	public const int ShotNoise = 16, StrikeNoise = 4;

	/** Guns on the floor, in the order they fell. */
	public List<DroppedGun> Guns { get; } = [];

	/** Who has seen which dead body (observer, body), so a guard hunts each one once. */
	readonly HashSet<(int, int)> _bodies = [];

	/** Whether this agent is the one you're in. */
	bool IsYou(Agent a) => Ghost.Kind == HostKind.Agent && Ghost.Index == a.Index && !Ghost.InBody;

	/** Can be shot or struck: a resident on their feet (the 22:03 shooter is never where your sights are). */
	static bool Hittable(Agent a) => a.Kind == AgentKind.Resident && a.Present && a.Mode != Mode.Down;

	/** Your host's attack: fire along its facing if it's armed, else a strike at whoever's in front. */
	void Attack()
	{
		if (Host is not { } h || h.Mode != Mode.Possessed || Ghost.InBody || h.Cooldown > 0) return;
		h.HostileUntil = Tick + HostileTicks;
		if (h.Armed) Fire(h);
		else Strike(h);
	}

	/** A shot along the shooter's facing: the first body it crosses before a wall dies. Loud. */
	void Fire(Agent s)
	{
		var (victim, x, y) = Ray(s, s.Facing);
		var you = IsYou(s);
		s.Cooldown = you ? FireTicks : GuardFireGap - ReAimTicks;
		Emit(EventKind.Shot, s.Index, victim?.Index ?? -1, x: x, y: y);
		Emit(EventKind.Noise, s.Index, ShotNoise);
		if (you)
		{
			RaiseAlert(40);
			Ghost.Crime = true;
		}
		if (victim != null) Kill(victim, s);
		Hear(s, ShotNoise);
	}

	/**
	 * Hitscan from an agent's centre along a facing, up to GunRange: the nearest body whose centre
	 * passes within BodyRadius of the line before the first cell that stops sight, and where the
	 * bullet ends (that body, or the wall).
	 */
	(Agent? Hit, int X, int Y) Ray(Agent s, int facing)
	{
		var cx = Dirs.Cos(facing);
		var cy = -Dirs.Sin(facing);
		var reach = GunRange * 256;
		for (var t = 16; t < reach; t += 16)
		{
			var c = new Cell((s.X + cx * t / 256) >> 8, (s.Y + cy * t / 256) >> 8);
			var tile = Floor[c];
			if (Floor.BlocksSight(tile) && !(tile == Tile.LockedDoor && OpenDoor(c)))
			{
				reach = t;
				break;
			}
		}
		Agent? hit = null;
		var best = reach + 1;
		foreach (var a in Agents)
		{
			if (a == s || !Hittable(a)) continue;
			long rx = a.X - s.X, ry = a.Y - s.Y;
			var along = (int)((rx * cx + ry * cy) / 256);
			if (along <= 0 || along >= best || Math.Abs(rx * cy - ry * cx) / 256 > BodyRadius) continue;
			hit = a;
			best = along;
		}
		var end = Math.Min(best, reach);
		return (hit, s.X + cx * end / 256, s.Y + cy * end / 256);
	}

	/** A blow at the nearest person in reach and in front, with nothing solid between: out cold. */
	void Strike(Agent s)
	{
		s.Cooldown = StrikeTicks;
		Agent? hit = null;
		var best = (long)StrikeReach * StrikeReach + 1;
		foreach (var a in Agents)
		{
			if (a == s || !Hittable(a)) continue;
			long dx = a.X - s.X, dy = a.Y - s.Y;
			var d2 = dx * dx + dy * dy;
			if (d2 >= best) continue;
			if (d2 > 0 && Dirs.AngleDiff(Dirs.Atan2Brads((int)dy, (int)dx), s.Facing) > StrikeArc) continue;
			if (!Floor.Line(s.Cell, a.Cell, c => Floor.Walkable(Floor[c]) && (Floor[c] != Tile.LockedDoor || OpenDoor(c)))) continue;
			hit = a;
			best = d2;
		}
		Emit(EventKind.Strike, s.Index, hit?.Index ?? -1);
		if (hit == null) return;
		Emit(EventKind.Noise, s.Index, StrikeNoise);
		KnockOut(hit, s);
		Hear(s, StrikeNoise);
	}

	/** Shot: down for good. */
	void Kill(Agent v, Agent by)
	{
		Fall(v, dead: true);
		Emit(EventKind.Killed, v.Index, by.Index);
		if (IsYou(by))
		{
			Meta.Violence += 3;
			if (Meta.First("kill")) Emit(EventKind.AiLine, text: Meta.Say(World, "first_kill"));
		}
		HostDown(v);
	}

	/** Struck: down for a while, then dazed, then off to tell security. */
	void KnockOut(Agent v, Agent by)
	{
		Fall(v, dead: false);
		v.Dazed = KnockoutTicks;
		Emit(EventKind.KnockedOut, v.Index, by.Index);
		if (IsYou(by))
		{
			Meta.Violence++;
			if (Meta.First("ko")) Emit(EventKind.AiLine, text: Meta.Say(World, "first_ko"));
		}
		HostDown(v);
	}

	void Fall(Agent v, bool dead)
	{
		v.Mode = Mode.Down;
		v.Pose = Pose.Down;
		v.Dead = dead;
		v.Running = v.Sneaking = false;
		v.Path.Clear();
		v.PathAt = 0;
		v.Target = -1;
		v.AimTimer = 0;
		v.HasSight = false;
		v.Watching = -1;
		v.Suspicion = 0;
		if (!v.Armed) return;
		v.Armed = false;
		Guns.Add(new DroppedGun(v.X, v.Y));
	}

	/** Someone knocked out comes to: dazed, missing time, and then they go and report it. */
	void ComeTo(Agent a)
	{
		a.Mode = Mode.Dazed;
		a.Dazed = 5 * TPS;
		a.Pose = Pose.Dazed;
		a.GapSeverity = 3;
		a.Episode++;
		Bark(a, a.Def!.Barks.Gap, 6 * TPS);
	}

	/**
	 * The host you were in went down with you inside. You're thrown out with a moment to land in
	 * someone you can see from the body; if you don't, the loop ends.
	 */
	void HostDown(Agent v)
	{
		if (!IsYou(v)) return;
		Ghost.Kind = HostKind.None;
		Ghost.Ejected = EjectTicks;
		Ghost.Struggle = 0;
		Ghost.HopCooldown = 0;
		Emit(EventKind.HostKilled, v.Index);
	}

	/** The host you're in walks over a gun: it's theirs now. */
	void PickUp()
	{
		if (Host is not { } h || Ghost.InBody || h.Armed || h.Mode != Mode.Possessed) return;
		for (var i = 0; i < Guns.Count; i++)
		{
			var g = Guns[i];
			long dx = g.X - h.X, dy = g.Y - h.Y;
			if (dx * dx + dy * dy > (long)PickupReach * PickupReach) continue;
			Guns.RemoveAt(i);
			h.Armed = true;
			Emit(EventKind.GunPickup, h.Index, x: g.X, y: g.Y);
			if (Meta.First("gun")) Emit(EventKind.AiLine, text: Meta.Say(World, "gun_pickup"));
			return;
		}
	}

	/**
	 * A noise in earshot (the one direct line from an act into other minds): armed guards come
	 * running to hunt it, everyone else runs for the lifts.
	 */
	void Hear(Agent src, int radius)
	{
		foreach (var a in Agents)
		{
			if (a == src || a.Kind != AgentKind.Resident || a.Cell.ChebyshevTo(src.Cell) > radius) continue;
			if (a.Armed && a.Mode is Mode.Schedule or Mode.Investigate or Mode.Engage)
			{
				if (a.Mode != Mode.Engage || a.Target < 0) Hunt(a, src.Cell);
				continue;
			}
			if (a.Mode is not (Mode.Schedule or Mode.Investigate)) continue;
			a.Mode = Mode.Flee;
			a.Running = true;
			WalkTo(a, World.Opening.AgentSpawn, quiet: true);
			Bark(a, a.Def!.Barks.Alarm, 4 * TPS);
		}
	}

	/** A guard goes to find whatever made a noise or lies dead: running, gun out, nobody in its sights yet. */
	void Hunt(Agent a, Cell at)
	{
		var fresh = a.Mode != Mode.Engage;
		a.Mode = Mode.Engage;
		a.Target = -1;
		a.AimTimer = 0;
		a.HasSight = false;
		a.Watching = -1;
		a.LastSeen = at;
		a.Calm = 0;
		a.Running = true;
		WalkTo(a, at, quiet: true);
		if (fresh) Emit(EventKind.Engage, a.Index, -1);
	}

	/** A guard has someone hostile in its sights (Perceive decides that, from its own eyes). */
	void Draw(Agent a, Agent target)
	{
		if (a.Mode == Mode.Engage && a.Target == target.Index) return;
		a.Mode = Mode.Engage;
		a.Target = target.Index;
		a.AimTimer = 0;
		a.HasSight = false;
		a.Watching = -1;
		a.Suspicion = 0;
		a.LastSeen = target.Cell;
		a.Calm = 0;
		Emit(EventKind.Engage, a.Index, target.Index);
		Emit(EventKind.Radio, a.Index, target.Index);
		RaiseAlert(15);
		Bark(a, a.Def!.Barks.Alarm, 4 * TPS);
	}

	/**
	 * An engaged guard, every tick. Target in sight: stand, turn to it, telegraph (AimTimer), fire
	 * if it's still there (the aim stops following for the last AimLockTicks, so a sprint sideways
	 * can dodge). Lost it: run to where it was last seen, look around, stand down after CalmTicks.
	 */
	void Engage(Agent a)
	{
		if (!a.Armed)
		{
			a.Target = -1;
			StartBlock(a);
			return;
		}
		var t = a.Target >= 0 ? Agents[a.Target] : null;
		if (t != null && (!Hittable(t) || !t.Hostile(Tick)))
		{
			a.Target = -1;
			a.AimTimer = 0;
			t = null;
		}
		if (t != null && Track(a, t))
		{
			a.Path.Clear();
			a.PathAt = 0;
			a.Running = false;
			a.Pose = Pose.Idle;
			a.Calm = 0;
			if (!a.HasSight)
			{
				a.HasSight = true;
				a.AimTimer = AimTicks;
			}
			if (a.AimTimer == 0)
			{
				a.Facing = Dirs.Atan2Brads(t.Y - a.Y, t.X - a.X);
				if (a.Cooldown > 0) return;
				a.AimTimer = ReAimTicks;
			}
			if (a.AimTimer > AimLockTicks) a.Facing = Dirs.Atan2Brads(t.Y - a.Y, t.X - a.X);
			if (--a.AimTimer > 0) return;
			// Never through someone who isn't fair game: hold, and aim again.
			var (hit, _, _) = Ray(a, a.Facing);
			if (hit != null && hit != t && !hit.Hostile(Tick))
			{
				a.AimTimer = ReAimTicks;
				return;
			}
			Fire(a);
			return;
		}

		a.AimTimer = 0;
		if (a.HasSight)
		{
			a.HasSight = false;
			a.Running = true;
			WalkTo(a, a.LastSeen, quiet: true);
		}
		if (++a.Calm >= CalmTicks)
		{
			a.Target = -1;
			a.Running = false;
			StartBlock(a);
			return;
		}
		if (a.PathAt < a.Path.Count) return;
		a.Running = false;
		a.Pose = Pose.Idle;
		if (a.Calm % 20 == 0) a.Facing = (a.Facing + 64) & 255; // look around
	}
}
