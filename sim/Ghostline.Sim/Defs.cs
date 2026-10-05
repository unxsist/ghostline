using Ghostline.Core;

namespace Ghostline.Sim;

/** What a floor cell is. */
public enum Tile : byte { Wall, Window, Floor, Threshold, Door, LockedDoor, Glass, Void, Bridge, Elevator, Stairs }

public enum Activity { Work, Coffee, Smoke, Wander, Clean, Meeting, Talk, Patrol, Guard, Sleep, Leave }

public sealed record RoomDef(int Index, string Id, string Name, string Floor, Cell Seed, string[] Allowed);
public sealed record DoorDef(int Index, string Id, Cell At, string[] Roles, string Code);
public sealed record CameraDef(int Index, string Id, Cell At, Dir8 Facing);
public sealed record PropKind(string Id, int W, int H, bool Blocks, string? Use, bool Wall);
public sealed record PropDef(int Index, PropKind Kind, Cell At);
public sealed record LightDef(Cell At, string Color, int Radius, bool Shadows, bool Flicker);
public sealed record OpeningDef(Cell AgentSpawn, Cell AgentMark, Cell ShooterSpawn, Cell ShooterMark, Cell ExitUp);

/** A patrol stop: anywhere in a room, or a fixed cell (`At`, with `Room` the room it's in). */
public readonly record struct RouteStop(int Room, Cell? At);

/** One block of a resident's night: from `AtSec` (game seconds after 22:00) do `Do` in `Room`. */
public sealed record BlockDef(int AtSec, int Room, Activity Do, int With, RouteStop[] Route);
public sealed record LookDef(int Skin, int Hair, int HairColor, int Outfit, int Accent, int Build);
public sealed record ThoughtDef(string Text, string? Fact, int AfterSec);
public sealed record MessageDef(string From, string Subject, string Body, string? Fact);
public sealed record BarkSet(string[] Idle, string[] Gap, string[] Suspicious, string[] Deflect, string[] Alarm);

public sealed record ResidentDef(
	int Index, string Id, string Name, string Role, string Title, bool Implant, int Will, bool Armed,
	LookDef Look, int StartRoom, BlockDef[] Schedule, BarkSet Barks, ThoughtDef[] Thoughts,
	MessageDef[] Messages, string Secret);

public sealed record MailDef(string From, string To, string Subject, string Body, string? Fact);
public sealed record TerminalDef(int Index, string Id, int Room, Cell At, string Title, string Login, MailDef[] Mails);
public sealed record FactDef(int Index, string Id, string Text, string? Unlocks, string? Code);
public sealed record AiLineDef(string Id, string Trigger, int LoopMin, int LoopMax, string Text, string? Band);

public sealed record BriefingDef(
	string AgentName, string AgentCodename, string HandlerName, string[] Briefing, string LastWords,
	string[] DeathCard, string DemoEndTitle, string[] DemoEndLines, string[] LoopCard);

public sealed record NightDef(int OpeningRealSeconds, int NightRealSeconds, ulong Seed);

/** The whole authored world, compiled from content/. */
public sealed class WorldDef
{
	public required Floor Floor { get; init; }
	public required RoomDef[] Rooms { get; init; }
	public required DoorDef[] Doors { get; init; }
	public required CameraDef[] Cameras { get; init; }
	public required PropDef[] Props { get; init; }
	public required LightDef[] Lights { get; init; }
	public required OpeningDef Opening { get; init; }
	public required ResidentDef[] Residents { get; init; }
	public required TerminalDef[] Terminals { get; init; }
	public required FactDef[] Facts { get; init; }
	public required AiLineDef[] AiLines { get; init; }
	public required BriefingDef Briefing { get; init; }
	public required NightDef Night { get; set; }

	public int RoomIndex(string id) => Array.FindIndex(Rooms, r => r.Id == id);
	public FactDef? Fact(string id) => Array.Find(Facts, f => f.Id == id);
}
