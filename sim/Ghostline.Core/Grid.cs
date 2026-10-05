namespace Ghostline.Core;

/** A cell on a floor grid. */
public readonly record struct Cell(int X, int Y)
{
	public static Cell operator +(Cell a, Cell b) => new(a.X + b.X, a.Y + b.Y);
	public int ChebyshevTo(Cell o) => Math.Max(Math.Abs(X - o.X), Math.Abs(Y - o.Y));
	public long DistSq(Cell o) => (long)(X - o.X) * (X - o.X) + (long)(Y - o.Y) * (Y - o.Y);
	public override string ToString() => $"({X},{Y})";
}

/**
 * Eight facings. Angles are in "brads" (256 per turn, 0 = east, counter-clockwise on screen means
 * north is 64), so cones and turns stay integer.
 */
public enum Dir8 { E, NE, N, NW, W, SW, S, SE }

public static class Dirs
{
	static readonly Cell[] Steps = [new(1, 0), new(1, -1), new(0, -1), new(-1, -1), new(-1, 0), new(-1, 1), new(0, 1), new(1, 1)];

	public static Cell Step(this Dir8 d) => Steps[(int)d];
	public static int Brads(this Dir8 d) => (int)d * 32;

	public static Dir8 Parse(string s) => s switch
	{
		"E" => Dir8.E, "NE" => Dir8.NE, "N" => Dir8.N, "NW" => Dir8.NW,
		"W" => Dir8.W, "SW" => Dir8.SW, "S" => Dir8.S, "SE" => Dir8.SE,
		_ => throw new FormatException($"not a direction: {s}"),
	};

	/** The facing closest to a vector (screen axes: +y is south). */
	public static Dir8 Of(int dx, int dy) => FromBrads(Atan2Brads(dy, dx));

	public static Dir8 FromBrads(int b) => (Dir8)(((b + 16) & 255) / 32);

	/**
	 * Integer atan2 in brads (0 = east, 64 = north, i.e. -y on screen). Octant reduction plus a
	 * small table: exact enough for cones, and the same on every machine.
	 */
	public static int Atan2Brads(int dy, int dx)
	{
		if (dx == 0 && dy == 0) return 0;
		var y = -(long)dy; // screen south is +y; angles count toward north
		var x = (long)dx;
		var ax = Math.Abs(x);
		var ay = Math.Abs(y);
		// angle in [0, 32] for the first octant from the ratio min/max (0..1024)
		var swap = ay > ax;
		var r = swap ? ax * 1024 / ay : ay * 1024 / ax;
		var a = AtanTable[(int)(r >> 4)]; // 0..64 entries over the ratio 0..1
		if (swap) a = 64 - a;
		if (x < 0) a = 128 - a;
		if (y < 0) a = 256 - a;
		return a & 255;
	}

	/** atan(i/64) in brads for i = 0..64 (rounded); generated once, committed as constants. */
	static readonly int[] AtanTable =
	[
		0, 1, 1, 2, 3, 3, 4, 4, 5, 6, 6, 7, 8, 8, 9, 9, 10, 11, 11, 12, 12, 13, 13, 14, 15, 15, 16, 16,
		17, 17, 18, 18, 19, 19, 20, 20, 21, 21, 22, 22, 23, 23, 24, 24, 25, 25, 25, 26, 26, 27, 27, 27, 28, 28, 29, 29,
		29, 30, 30, 30, 31, 31, 31, 32, 32,
	];

	/** Cosine of an angle in brads, in Q8 (-256..256). */
	public static int Cos(int brads) => Sin(brads + 64);

	/**
	 * Sine of an angle in brads, in Q8 (-256..256): the mathematical one, positive toward north.
	 * North is -y on screen, so a step at `b` moves (Cos(b), -Sin(b)); see `Step`.
	 */
	public static int Sin(int brads)
	{
		var b = brads & 255;
		var q = b & 63;
		return (b >> 6) switch
		{
			0 => SinTable[q],
			1 => SinTable[64 - q],
			2 => -SinTable[q],
			_ => -SinTable[64 - q],
		};
	}

	/** A move of `speed` (Q8) toward `brads`, in screen axes (+y is south), rounded half away from zero. */
	public static (int Dx, int Dy) Step(int brads, int speed) => (Q8(Cos(brads) * speed), -Q8(Sin(brads) * speed));

	static int Q8(int v) => v >= 0 ? (v + 128) >> 8 : -((-v + 128) >> 8);

	/** sin(i * 90 / 64 degrees) * 256 for i = 0..64 (rounded); generated once, committed as constants. */
	static readonly int[] SinTable =
	[
		0, 6, 13, 19, 25, 31, 38, 44, 50, 56, 62, 68, 74, 80, 86, 92, 98, 104, 109, 115, 121, 126, 132, 137, 142, 147,
		152, 157, 162, 167, 172, 177, 181, 185, 190, 194, 198, 202, 206, 209, 213, 216, 220, 223, 226, 229, 231, 234,
		237, 239, 241, 243, 245, 247, 248, 250, 251, 252, 253, 254, 255, 255, 256, 256, 256,
	];

	/** The absolute difference between two angles in brads (0..128). */
	public static int AngleDiff(int a, int b)
	{
		var d = (a - b) & 255;
		return d > 128 ? 256 - d : d;
	}
}
