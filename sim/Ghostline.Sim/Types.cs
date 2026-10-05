using Ghostline.Core;

namespace Ghostline.Sim;

public enum AgentKind { Resident, Body, Shooter }

/** What the view draws for an agent. */
public enum Pose { Idle, Walk, Use, Dazed, Down }

/** What an agent is doing with its night. */
public enum Mode { Schedule, Possessed, Dazed, Investigate, Report, Flee, Down, Gone, Scripted }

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
	public bool Armed { get; init; }

	/** Position in 1/256ths of a cell; a cell's centre is c * 256 + 128. */
	public int X, Y;
	/** Facing in brads (0 east, 64 north). */
	public int Facing = 192;
	public Pose Pose;
	public Mode Mode;
	public bool Running;
	/** Your host is moving quietly (the view plays softer steps). */
	public bool Sneaking;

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
	public int Dazed;
	public int GapSeverity;
	public int Episode;
	public int BarkCooldown;
	public bool ReportedBody;

	public Cell Cell => new(X >> 8, Y >> 8);
	public bool Present => Mode is not Mode.Gone;
	public bool Possessable => Kind == AgentKind.Resident && Implant && Mode is not (Mode.Down or Mode.Gone);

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
	Shoot,
	WatchFootage,
}

public readonly record struct Command(CommandKind Kind, int A = 0, int B = 0, int C = 0);

public enum EventKind
{
	Bark, Shot, Possess, Unpossess, Struggle, Lockout, Ejected, Gap, Suspicious, Report, Radio,
	DoorOpen, CodeUsed, LeverageUsed, FactLearned, AiLine, AlertLevel, PurgeWarning, PurgeCancelled,
	LoopEnd, FootageWatched, Noise, Deflect, Leave, Arrive, Denied,
}

/** Why a loop ended. */
public enum LoopEnd { Dawn, Purged, Footage }

/** Something the view should show or play. A/B are agent/camera/terminal indices by kind. */
public readonly record struct SimEvent(EventKind Kind, int A = -1, int B = -1, string? Text = null);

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
}
