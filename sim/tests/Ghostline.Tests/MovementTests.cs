using Ghostline.Core;
using Ghostline.Sim;

namespace Ghostline.Tests;

/** Your host on the stick: analog speed, instant start and stop, aim apart from feet, walls that slide, doors that nudge. */
public class MovementTests
{
	static readonly Lazy<WorldDef> World = new(() => ContentLoader.Load(new DirectorySource(Repo.Content)));

	static Night NightAt(string hhmm)
	{
		var n = Night.Start(World.Value, new Meta { Loop = 2 });
		var t = ContentLoader.Clock("test", hhmm);
		while (n.GameSeconds < t && n.Phase == Phase.Night) n.Step([]);
		return n;
	}

	static Command Move(int brads, int magnitude = 256, bool sneak = false) => new(CommandKind.Move, brads, magnitude, sneak ? 1 : 0);

	[Fact]
	public void HostsMoveAtHostSpeedOrSneak()
	{
		var n = NightAt("22:10");
		var h = n.Host!;
		foreach (var (sneak, mag, speed) in new[] { (false, 256, Night.HostSpeed), (true, 256, Night.SneakSpeed), (false, 128, Night.HostSpeed / 2) })
		{
			n.DebugPlaceHost(new Cell(20, 17)); // the bridge: open for metres east
			var x = h.X;
			for (var t = 0; t < Night.TPS; t++) n.Step([Move(0, mag, sneak)]);
			Assert.InRange(h.X - x, speed * Night.TPS - 4, speed * Night.TPS + 4);
			Assert.Equal(17 * 256 + 128, h.Y);
			Assert.Equal(sneak, h.Sneaking);
		}
		Assert.Equal(Pose.Walk, h.Pose);
		n.Step([Move(0, 0)]);
		Assert.Equal(Pose.Idle, h.Pose);
		n.Step([Move(0)]);
		n.Step([]);
		Assert.Equal(Pose.Idle, h.Pose); // no Move: standing
	}

	[Fact]
	public void FacingFollowsTheAimNotTheFeet()
	{
		var n = NightAt("22:10");
		var h = n.Host!;
		n.DebugPlaceHost(new Cell(20, 17));
		n.Step([Move(0), new Command(CommandKind.Face, 100)]);
		Assert.Equal(100, h.Facing);
		n.Step([new Command(CommandKind.Face, 120), Move(0)]);
		Assert.Equal(120, h.Facing);
		n.Step([Move(0)]);
		Assert.Equal(0, h.Facing);
	}

	[Theory]
	[InlineData(77)]
	[InlineData(-77)]
	public void TheCornerNudgeSlidesYouThroughADoor(int off)
	{
		// The door from the north ring up into exec_a is the single cell (20, 7). Walk at it 0.3 m off.
		var n = NightAt("22:10");
		var h = n.Host!;
		n.DebugPlaceHost(new Cell(20, 9));
		h.X += off;
		var through = false;
		for (var t = 0; t < 45 && !through; t++)
		{
			n.Step([Move(64)]);
			through = h.Cell.Y <= 6;
		}
		Assert.True(through, $"stuck at {h.X},{h.Y}");
		Assert.InRange(h.X, 20 * 256 + 128 - (128 - Night.BodyHalf), 20 * 256 + 128 + (128 - Night.BodyHalf));
	}

	[Fact]
	public void WallsStopYouFlushAndSlideYouAlong()
	{
		var n = NightAt("22:10");
		var h = n.Host!;
		n.DebugPlaceHost(new Cell(16, 13)); // west ring, wall at x = 13
		for (var t = 0; t < 30; t++) n.Step([Move(128)]);
		Assert.Equal(14 * 256 + Night.BodyHalf, h.X); // flush against the wall's face
		var y = h.Y;
		for (var t = 0; t < 10; t++) n.Step([Move(128 + 32)]); // south-west into the wall: slides south
		Assert.Equal(14 * 256 + Night.BodyHalf, h.X);
		Assert.True(h.Y > y + 100, "slides along the wall");
	}
}
