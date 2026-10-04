namespace Ghostline.Core;

/**
 * Counter-based randomness: every draw is a hash of (seed, stream, purpose, counter), so there is
 * no state to snapshot and one resident's choices never shift another's. The baseline night repeats
 * exactly; what you change stays local to what it touches.
 */
public static class Rng
{
	public static ulong Mix(ulong z)
	{
		z += 0x9E3779B97F4A7C15UL;
		z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
		z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
		return z ^ (z >> 31);
	}

	public static uint U32(ulong seed, int stream, int purpose, long counter) =>
		(uint)Mix(Mix(Mix(seed ^ (ulong)(uint)stream) ^ ((ulong)(uint)purpose << 32)) ^ (ulong)counter);

	/** A value in [0, n). */
	public static int Range(ulong seed, int stream, int purpose, long counter, int n) =>
		n <= 1 ? 0 : (int)(U32(seed, stream, purpose, counter) % (uint)n);
}

/** FNV-1a over 64 bits: the night's fingerprint. */
public struct Hash64
{
	ulong _h;

	public static Hash64 Start() => new() { _h = 0xCBF29CE484222325UL };

	public void Add(long v)
	{
		for (var i = 0; i < 8; i++)
		{
			_h ^= (byte)(v >> (8 * i));
			_h *= 0x100000001B3UL;
		}
	}

	public readonly ulong Value => _h;
}
