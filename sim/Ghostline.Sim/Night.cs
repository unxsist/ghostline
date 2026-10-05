using Ghostline.Core;

namespace Ghostline.Sim;

public enum Phase { Opening, Night, Ended }

/**
 * One night in the arcology, 22:00 to 05:00, stepped at a fixed 30 ticks a second. The baseline
 * is pure content plus the seed: the same commands always give the same night. The view reads the
 * public state and submits commands; it never writes the sim.
 */
public sealed partial class Night
{
	public const int TPS = 30;
	public const int ShotAt = 180;            // 22:03:00, in game seconds after 22:00
	public const int ShooterAppears = 100;    // 22:01:40: up the ring at a run, on the bridge a breath before the shot
	public const int BodyHeard = 30;          // cells: how far the 22:03 body is heard falling
	public const int FootageFrom = 95, FootageTo = 205;
	public const int DawnAt = 7 * 3600;       // 05:00
	/** Speeds in 1/256 cell per tick: residents walk and run; your hosts move at HostSpeed, or sneak. */
	public const int WalkSpeed = 12, RunSpeed = 29, HostSpeed = 29, SneakSpeed = 12;

	public WorldDef World { get; }
	public Meta Meta { get; }
	public Floor Floor => World.Floor;
	public long Tick { get; private set; }
	/** Game time since 22:00, in 1/256 s. */
	public long TimeQ { get; private set; }
	public int GameSeconds => (int)(TimeQ >> 8);
	public Phase Phase { get; private set; } = Phase.Opening;
	public LoopEnd? Ended { get; private set; }

	public List<Agent> Agents { get; } = [];
	public Ghost Ghost { get; } = new();
	public int[] CameraFacing { get; }
	public int[] DoorOpen { get; }
	public int BodyIndex { get; private set; } = -1;
	public int ShooterIndex { get; private set; } = -1;

	/** World alert and your mesh trace, 0..100 (kept in hundredths). */
	int _alert, _trace;
	public int Alert => _alert / 100;
	public int Trace => _trace / 100;
	public int PurgeTicks { get; private set; } = -1;
	int _alertQuiet;
	int _lastAlertLevel;
	int _idleTalk;

	public List<FootageAgent[]> Footage { get; } = [];
	/** The game second each footage frame was recorded at. */
	public List<int> FootageClock { get; } = [];
	public int FootageShotFrame { get; private set; } = -1;

	readonly List<SimEvent> _events = [];
	bool _carry;
	readonly int _openingRate, _nightRate;
	readonly ulong _seed;

	Night(WorldDef world, Meta meta)
	{
		World = world;
		Meta = meta;
		_seed = world.Night.Seed;
		_openingRate = Math.Max(1, ShotAt * 256 / (world.Night.OpeningRealSeconds * TPS));
		_nightRate = Math.Max(1, (DawnAt - ShotAt) * 256 / (world.Night.NightRealSeconds * TPS));
		CameraFacing = world.Cameras.Select(c => c.Facing.Brads()).ToArray();
		DoorOpen = new int[world.Doors.Length];
	}

	/**
	 * A fresh night. Loop 1 opens with you alive at the elevator (22:00); later loops run the
	 * opening on their own and hand you the night at 22:03, already a ghost.
	 */
	public static Night Start(WorldDef world, Meta meta)
	{
		var n = new Night(world, meta);
		n.Populate();
		if (meta.Loop > 1)
		{
			while (n.Phase == Phase.Opening) n.Step([]);
			n._events.Clear();
			n.Emit(EventKind.AiLine, text: meta.Say(world, "loop_start", repeat: true));
			n._carry = true;
		}
		return n;
	}

	void Populate()
	{
		foreach (var r in World.Residents)
		{
			var a = new Agent
			{
				Index = Agents.Count, Kind = AgentKind.Resident, Def = r, Name = r.Name, Role = r.Role, Title = r.Title,
				Implant = r.Implant, Will = r.Will, Armed = r.Armed,
			};
			var cells = Floor.RoomCells(r.StartRoom);
			a.PlaceAt(cells[Rng.Range(_seed, a.Index, 1, 0, cells.Count)]);
			Agents.Add(a);
		}
		var body = new Agent
		{
			Index = Agents.Count, Kind = AgentKind.Body, Name = World.Briefing.AgentName, Role = "agent", Title = World.Briefing.AgentCodename,
			Mode = Mode.Scripted,
		};
		body.PlaceAt(World.Opening.AgentSpawn);
		body.Facing = 0;
		BodyIndex = body.Index;
		Agents.Add(body);
		var shooter = new Agent { Index = Agents.Count, Kind = AgentKind.Shooter, Name = "Unknown guest", Role = "shooter", Mode = Mode.Gone };
		ShooterIndex = shooter.Index;
		Agents.Add(shooter);

		if (Meta.Loop == 1)
		{
			Ghost.Kind = HostKind.Agent;
			Ghost.Index = BodyIndex;
			Ghost.InBody = true;
			body.Mode = Mode.Possessed;
		}
		else WalkTo(body, World.Opening.AgentMark);
		// Everyone takes up their first block right away.
		foreach (var a in Agents) if (a.Kind == AgentKind.Resident) UpdateSchedule(a);
	}

	/** Advance one tick. Returns the events of this tick (valid until the next Step). */
	public IReadOnlyList<SimEvent> Step(IReadOnlyList<Command> commands)
	{
		if (_carry) _carry = false;
		else _events.Clear();
		if (Phase == Phase.Ended) return _events;
		Tick++;
		TimeQ += Phase == Phase.Opening ? _openingRate : _nightRate;
		if (Phase == Phase.Opening) Opening();
		_moved = _faced = false;
		foreach (var c in commands) Apply(c);
		if (!_moved && Host is { Pose: Pose.Walk } still) Stand(still);
		if (Ghost.Ejected > 0 && --Ghost.Ejected == 0)
		{
			End(LoopEnd.Killed);
			return _events;
		}
		StruggleTick();
		for (var i = 0; i < Agents.Count; i++) Think(Agents[i]);
		for (var i = 0; i < Agents.Count; i++) Move(Agents[i]);
		PickUp();
		for (var i = 0; i < Agents.Count; i++)
			if ((Tick + i) % 6 == 0) Perceive(Agents[i]);
		for (var d = 0; d < DoorOpen.Length; d++) if (DoorOpen[d] > 0) DoorOpen[d]--;
		Pressure();
		RecordFootage();
		if (Phase == Phase.Night && GameSeconds >= DawnAt) End(LoopEnd.Dawn);
		return _events;
	}

	void Opening()
	{
		var shooter = Agents[ShooterIndex];
		var body = Agents[BodyIndex];
		if (GameSeconds >= ShooterAppears && shooter.Mode == Mode.Gone && body.Mode != Mode.Down)
		{
			shooter.Mode = Mode.Scripted;
			shooter.PlaceAt(World.Opening.ShooterSpawn);
			WalkTo(shooter, World.Opening.ShooterMark);
			shooter.Running = true; // a minute of game time is a few real seconds: they hurry up to the bridge
		}
		if (shooter.Mode == Mode.Scripted && shooter.PathAt >= shooter.Path.Count)
			shooter.Facing = Dirs.Atan2Brads(body.Y - shooter.Y, body.X - shooter.X);
		if (GameSeconds < ShotAt) return;

		// 22:03. Every loop.
		shooter.Facing = Dirs.Atan2Brads(body.Y - shooter.Y, body.X - shooter.X);
		shooter.Running = false;
		Emit(EventKind.Shot, shooter.Index, body.Index, x: body.X, y: body.Y);
		Emit(EventKind.Noise, shooter.Index, 14);
		body.Mode = Mode.Down;
		body.Pose = Pose.Down;
		body.Dead = true;
		body.Path.Clear();
		FootageShotFrame = Footage.Count;
		WalkTo(shooter, World.Opening.ExitUp);
		Phase = Phase.Night;
		// The guards on the ring hear the body hit the marble and come running, guns out.
		foreach (var a in Agents)
			if (a.Kind == AgentKind.Resident && a.Armed && a.Mode == Mode.Schedule && a.Cell.ChebyshevTo(body.Cell) <= BodyHeard)
				Hunt(a, body.Cell);

		// The AI catches you. You wake in the nearest mind with an implant.
		Ghost.InBody = false;
		var nearest = Agents.Where(a => a.Possessable).OrderBy(a => a.Cell.DistSq(body.Cell)).ThenBy(a => a.Index).First();
		TakeHost(nearest, quiet: true);
		if (Meta.Loop == 1) Emit(EventKind.AiLine, text: Meta.Say(World, "intro"));
	}

	void End(LoopEnd why)
	{
		if (Phase == Phase.Ended) return;
		Phase = Phase.Ended;
		Ended = why;
		Emit(EventKind.LoopEnd, (int)why);
		var trigger = why switch { LoopEnd.Dawn => "dawn", LoopEnd.Purged => "purged", LoopEnd.Killed => "killed", _ => "footage" };
		Emit(EventKind.AiLine, text: Meta.Say(World, trigger, repeat: why != LoopEnd.Footage));
	}

	/** Alert and trace: rise on what's seen and done, fall when you go quiet; both full is a purge. */
	void Pressure()
	{
		if (Phase != Phase.Night) return;
		_alertQuiet++;
		if (_alertQuiet > 15 * TPS && Tick % (3 * TPS) == 0) _alert = Math.Max(0, _alert - 100);
		var inCamera = Ghost.Kind == HostKind.Camera;
		// Trace fades as you keep still; faster inside a camera, and faster still while they sweep for you.
		var fade = PurgeTicks >= 0 ? 10 : inCamera ? 20 : 40;
		if (Tick % fade == 0) _trace = Math.Max(0, _trace - 100);
		if (Ghost.HopCooldown > 0) Ghost.HopCooldown--;
		if (Ghost.DeflectCooldown > 0) Ghost.DeflectCooldown--;

		var level = Alert >= 100 ? 3 : Alert >= 60 ? 2 : Alert >= 30 ? 1 : 0;
		if (level != _lastAlertLevel)
		{
			Emit(EventKind.AlertLevel, level);
			if (level >= 2 && level > _lastAlertLevel && Meta.First($"alert{Meta.Loop}")) Emit(EventKind.AiLine, text: Meta.Say(World, "alert_rising", repeat: true));
			_lastAlertLevel = level;
		}

		if (PurgeTicks < 0 && Alert >= 100 && Trace >= 40)
		{
			PurgeTicks = 15 * TPS;
			Emit(EventKind.PurgeWarning);
			Emit(EventKind.AiLine, text: Meta.Say(World, "purge_warning", repeat: true));
		}
		else if (PurgeTicks >= 0)
		{
			if (Trace < 40)
			{
				PurgeTicks = -1;
				Emit(EventKind.PurgeCancelled);
			}
			else if (--PurgeTicks <= 0) End(LoopEnd.Purged);
		}

		// The AI muses when nothing else is happening.
		if (++_idleTalk > 75 * TPS)
		{
			_idleTalk = 0;
			Emit(EventKind.AiLine, text: Meta.Say(World, "idle", repeat: true));
		}
	}

	internal void RaiseAlert(int points)
	{
		_alert = Math.Min(10000, _alert + points * 100);
		_alertQuiet = 0;
	}

	internal void RaiseTrace(int points) => _trace = Math.Min(10000, _trace + points * 100);

	void RecordFootage()
	{
		if (GameSeconds < FootageFrom || GameSeconds > FootageTo || Tick % 2 != 0) return;
		var frame = new List<FootageAgent>();
		foreach (var a in Agents)
			if (a.Present) frame.Add(new FootageAgent(a.Index, a.X, a.Y, a.Facing, a.Pose));
		Footage.Add([.. frame]);
		FootageClock.Add(GameSeconds);
	}

	void Emit(EventKind kind, int a = -1, int b = -1, string? text = null, int x = 0, int y = 0)
	{
		if (kind == EventKind.AiLine && text == null) return;
		_events.Add(new SimEvent(kind, a, b, text, x, y));
	}

	/** The night's fingerprint: positions, modes, pressure and time. Same commands, same hash. */
	public ulong Hash()
	{
		var h = Hash64.Start();
		h.Add(Tick);
		h.Add(TimeQ);
		h.Add(_alert);
		h.Add(_trace);
		foreach (var a in Agents)
		{
			h.Add(a.X);
			h.Add(a.Y);
			h.Add(a.Facing);
			h.Add((int)a.Mode);
			h.Add(a.Suspicion);
			h.Add(a.Armed ? 1 : 0);
			h.Add(a.Dead ? 1 : 0);
			h.Add(a.Target);
			h.Add(a.AimTimer);
		}
		foreach (var g in Guns)
		{
			h.Add(g.X);
			h.Add(g.Y);
		}
		h.Add((int)Ghost.Kind);
		h.Add(Ghost.Index);
		h.Add(Ghost.Ejected);
		return h.Value;
	}

	/** "HH:MM" for the HUD. */
	public string Clock()
	{
		var m = (22 * 60 + GameSeconds / 60) % (24 * 60);
		return $"{m / 60:00}:{m % 60:00}";
	}
}
