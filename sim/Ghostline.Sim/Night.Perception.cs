using Ghostline.Core;

namespace Ghostline.Sim;

public sealed partial class Night
{
	/** Who has already seen whom come to after a gap (observer, dazed, episode). */
	readonly HashSet<(int, int, int)> _witnessed = [];

	public const int SightRange = 8, GuardSightRange = 10;
	public const int SightHalfCone = 36; // brads (~50 degrees each side)

	/** Vision cone parameters for an observer (the view draws the same cone). */
	public (int Range, int HalfCone) SightOf(Agent a) => (a.Role == "security" ? GuardSightRange : SightRange, SightHalfCone);

	/** Whether an observer can see a cell right now: in range, in the cone, and in line of sight. */
	public bool Sees(Agent o, Cell c)
	{
		var (range, half) = SightOf(o);
		if (c.ChebyshevTo(o.Cell) > range) return false;
		if (c != o.Cell)
		{
			var angle = Dirs.Atan2Brads((c.Y * 256 + 128) - o.Y, (c.X * 256 + 128) - o.X);
			if (Dirs.AngleDiff(angle, o.Facing) > half) return false;
		}
		return Floor.Sees(o.Cell, c, OpenDoor);
	}

	/** Whether the agent's role lets it stand in the room it's in. */
	bool Allowed(Agent h)
	{
		var room = Floor.RoomAt(h.Cell);
		return room < 0 || World.Rooms[room].Allowed.Length == 0 || World.Rooms[room].Allowed.Contains(h.Role);
	}

	/**
	 * What one resident notices (5 times a second, staggered): someone fair game in an armed guard's
	 * sights, the person you're in being where they shouldn't, someone dazed, a body. Each observer
	 * only ever changes its own state, from what it sees with its own eyes; consequences spread as
	 * reports, never by touching others. (The one mark it leaves on someone else is a guard's verdict
	 * that an armed trespasser it warned is now fair game.)
	 */
	void Perceive(Agent o)
	{
		if (o.Kind != AgentKind.Resident || o.Mode is Mode.Possessed or Mode.Dazed or Mode.Down or Mode.Gone or Mode.Report or Mode.Flee) return;
		if (Phase != Phase.Night) return;
		var noticed = false;

		if (o.Armed)
		{
			// An armed host where its card doesn't open: one warning, then it's fair game.
			if (Host is { } t && !Ghost.InBody && t.Armed && !t.Hostile(Tick) && !Allowed(t) && Sees(o, t.Cell))
			{
				if (o.WarnedAt < 0 || Tick - o.WarnedAt > 10 * TPS)
				{
					o.WarnedAt = Tick;
					Bark(o, o.Def!.Barks.Suspicious, 3 * TPS);
					Emit(EventKind.Suspicious, o.Index, t.Index);
				}
				else if (Tick - o.WarnedAt >= WarnTicks) t.HostileUntil = Tick + HostileTicks;
			}
			// Anyone fair game it can see: the one it already has, else the nearest.
			Agent? foe = null;
			var best = long.MaxValue;
			foreach (var a in Agents)
			{
				if (a == o || !a.Hostile(Tick) || !Hittable(a) || !Sees(o, a.Cell)) continue;
				var d = a.Index == o.Target ? -1 : a.Cell.DistSq(o.Cell);
				if (d >= best) continue;
				best = d;
				foe = a;
			}
			if (foe != null)
			{
				Draw(o, foe);
				return;
			}
		}

		if (o.Mode != Mode.Engage && Host is { } h && !Ghost.InBody && Sees(o, h.Cell))
		{
			var gain = 0;
			if (!Allowed(h)) gain += 18;
			if (Ghost.Struggle > 0) gain += 10; // a body fighting itself looks wrong
			if (o.Role == "security") gain *= 2;
			if (gain > 0)
			{
				noticed = true;
				var before = o.Suspicion;
				o.Suspicion = Math.Min(1000, o.Suspicion + gain);
				if (before < 500 && o.Suspicion >= 500)
				{
					o.Mode = Mode.Investigate;
					o.Watching = h.Index;
					o.Timer = 10 * TPS;
					o.Path.Clear();
					Emit(EventKind.Suspicious, o.Index, h.Index);
					Bark(o, o.Def!.Barks.Suspicious, 5 * TPS);
				}
				if (o.Suspicion >= 1000)
				{
					o.Suspicion = 0;
					o.Watching = -1;
					if (o.Role == "security")
					{
						// Guards radio it in on the spot.
						Emit(EventKind.Radio, o.Index, h.Index);
						Bark(o, o.Def!.Barks.Alarm, 5 * TPS);
						RaiseAlert(25);
						StartBlock(o);
					}
					else
					{
						o.Mode = Mode.Report;
						WalkTo(o, SecurityDesk());
					}
				}
			}
		}

		foreach (var a in Agents)
		{
			if (a == o || !a.Present) continue;
			if (a.Mode == Mode.Dazed && a.GapSeverity >= 2 && !_witnessed.Contains((o.Index, a.Index, a.Episode)) && Sees(o, a.Cell))
			{
				_witnessed.Add((o.Index, a.Index, a.Episode));
				Bark(o, o.Def!.Barks.Suspicious, 5 * TPS);
				RaiseAlert(o.Role == "security" ? 8 : 3);
				Emit(EventKind.Suspicious, o.Index, a.Index);
				if (Meta.First("gap_witnessed")) Emit(EventKind.AiLine, text: Meta.Say(World, "gap_witnessed"));
			}
			// A body (anyone down tonight, not the agent: security was told to expect that one).
			if (a.Mode != Mode.Down || a.Kind != AgentKind.Resident) continue;
			var hunt = o.Armed && a.Dead && o.Mode != Mode.Engage && !_bodies.Contains((o.Index, a.Index));
			if ((o.ReportedBody && !hunt) || !Sees(o, a.Cell)) continue;
			if (!o.ReportedBody)
			{
				o.ReportedBody = true;
				RaiseAlert(30);
				Bark(o, o.Def!.Barks.Alarm, 5 * TPS);
				if (o.Role == "security" || o.Armed) Emit(EventKind.Radio, o.Index, a.Index);
				else
				{
					o.Mode = Mode.Flee;
					o.Running = true;
					WalkTo(o, SecurityDesk());
				}
			}
			if (hunt)
			{
				// A guard goes to the dead, gun out.
				_bodies.Add((o.Index, a.Index));
				Hunt(o, a.Cell);
			}
		}

		if (!noticed && o.Suspicion > 0) o.Suspicion = Math.Max(0, o.Suspicion - 12);
	}

	/** An engaged guard keeping its eyes on its target, every tick: in sight right now? It remembers where. */
	bool Track(Agent o, Agent t)
	{
		if (!Sees(o, t.Cell)) return false;
		o.LastSeen = t.Cell;
		return true;
	}
}
