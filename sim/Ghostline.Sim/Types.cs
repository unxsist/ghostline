using Ghostline.Core;

namespace Ghostline.Sim;

public enum AgentKind { Resident, Body, Shooter }

/** What the view draws for an agent. */
public enum Pose { Idle, Walk, Use, Dazed, Down }

/** What an agent is doing with its night. */
public enum Mode { Schedule, Possessed, Dazed, Investigate, Report, Flee, Down, Gone, Scripted, Engage }

public sealed class Agent
{
	public required int Index { get; init; }
	public required AgentKind Kind { get; init; }
	public ResidentDef? Def { get; init; }
	public required string Name { get; init; }
	public required string Role { get; init; }
	public string Title { get; init; } = "";
	public bool Implant { get; init; }
	public int Will { get; init; }
	/** Carrying a gun. Guns drop when their owner goes down, and your hosts pick them up. */
	public bool Armed { get; set; }

	/** Position in 1/256ths of a cell; a cell's centre is c * 256 + 128. */
	public int X, Y;
	/** Facing in brads (0 east, 64 north). */
	public int Facing = 192;
	public Pose Pose;
	public Mode Mode;
	public bool Running;
	/** Your host is moving quietly (the view plays softer steps). */
	public bool Sneaking;
	/** Down for good (shot). Down and not dead is knocked out: they come to after a while. */
	public bool Dead;

	public int Block = -1;
	public Activity Act;
	public int ActRoom = -1;
	public int RouteAt;
	public List<Cell> Path = [];
	public int PathAt;
	public Cell Goal;
	public int FaceGoal = -1;
	public int Timer;
	public int Draws;

	public int Suspicion;
	public int Watching = -1;
	/** Ticks left dazed; while knocked out (Down, not Dead), ticks until they come to. */
	public int Dazed;
	public int GapSeverity;
	public int Episode;
	public int BarkCooldown;
	public bool ReportedBody;

	/** Whoever this agent has a gun on (Mode.Engage), or -1. */
	public int Target = -1;
	/** Ticks left of the telegraph before an engaged guard fires; > 0 means draw the aim line. */
	public int AimTimer;
	/** An engaged guard had its target in sight last tick. */
	public bool HasSight;
	/** Ticks until this agent can strike or fire again. */
	public int Cooldown;
	/** Hostile (attacked someone, or armed where they mustn't be) until this tick. */
	public long HostileUntil;
	/** Where an engaged guard last saw its target (or heard the shot), and how long it has been calm. */
	public Cell LastSeen;
	public int Calm;
	/** When this guard warned an armed trespasser (-1: hasn't). */
	public long WarnedAt = -1;

	public Cell Cell => new(X >> 8, Y >> 8);
	public bool Present => Mode is not Mode.Gone;
	public bool Possessable => Kind == AgentKind.Resident && Implant && Mode is not (Mode.Down or Mode.Gone);
	public bool Hostile(long tick) => HostileUntil > tick;

	public void PlaceAt(Cell c)
	{
		X = c.X * 256 + 128;
		Y = c.Y * 256 + 128;
	}
}

public enum CommandKind
{
	/**
	 * A = direction in brads (0..255), B = magnitude 0..256 (0 stands still; speed scales linearly),
	 * C = 1 to sneak. Sent every tick. Facing follows the movement unless a Face arrives that tick.
	 */
	Move,
	/** A = brads: your host turns to face it at once (aim). */
	Face,
	/** A = agent index. */
	Hop,
	/** A = camera index, from your current host (sight) or through the mesh (B = 1). */
	HopCamera,
	/** A = -1 or +1: turn the camera you're in. */
	Pan,
	/** A = thought index in your host's head. */
	ReadThought,
	/** A = message index in your host's inbox. */
	ReadMessage,
	/** A = terminal index, B = mail index. */
	ReadMail,
	Deflect,
	/** Fire along your host's facing if it's armed, otherwise strike whoever is in front of it. */
	Attack,
	/** The old name for Attack. */
	Shoot = Attack,
	WatchFootage,
}

public readonly record struct Command(CommandKind Kind, int A = 0, int B = 0, int C = 0);

public enum EventKind
{
	Bark, Shot, Possess, Unpossess, Struggle, Lockout, Ejected, Gap, Suspicious, Report, Radio,
	DoorOpen, CodeUsed, LeverageUsed, FactLearned, AiLine, AlertLevel, PurgeWarning, PurgeCancelled,
	LoopEnd, FootageWatched, Noise, Deflect, Leave, Arrive, Denied,
	/** A melee strike: A attacker, B victim or -1. */
	Strike,
	/** A = victim, B = attacker. */
	Killed,
	KnockedOut,
	/** A = agent that picked up a gun, at X/Y. */
	GunPickup,
	/** The host you were in went down with you inside: A = the body. The ejection window starts. */
	HostKilled,
	/** A guard draws on someone: A = guard, B = target or -1 (hunting a noise or a body). */
	Engage,
}

/** Why a loop ended. */
public enum LoopEnd { Dawn, Purged, Footage, Killed }

/**
 * Something the view should show or play. A/B are agent/camera/terminal indices by kind. X/Y is a
 * point in Q8 (for Shot, where the bullet stopped: the tracer's end).
 */
public readonly record struct SimEvent(EventKind Kind, int A = -1, int B = -1, string? Text = null, int X = 0, int Y = 0);

/** A gun on the floor, in Q8. */
public readonly record struct DroppedGun(int X, int Y);

/** A recorded agent on a CCTV frame. */
public readonly record struct FootageAgent(int Index, int X, int Y, int Facing, Pose Pose);

public enum HostKind { None, Agent, Camera }

/** You: whose eyes you're behind right now. */
public sealed class Ghost
{
	public HostKind Kind;
	public int Index = -1;
	/** In loop 1's opening you're still alive, in your own body: no hopping yet. */
	public bool InBody;
	public long Since;
	public int SinceRoom;
	public int Struggle;
	public int HopCooldown;
	public int DeflectCooldown;
	public bool Crime;
	/**
	 * Ticks left to get out after your host went down with you in it (Kind is None, Index is the
	 * body). You can still hop from the body's eyes; at 0 the loop ends.
	 */
	public int Ejected;
}
