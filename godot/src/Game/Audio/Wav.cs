using System;
using System.IO;

namespace Ghostline.Game.Audio;

/** A rendered sound: a stereo track at a sample rate, plus where it loops (frames; 0 = one-shot). */
public sealed record Clip(string Name, Track Track, int Rate, int LoopFrames = 0)
{
	public double Seconds => (double)Track.Length / Rate;
}

/** Float to 16-bit PCM (TPDF-dithered), and plain RIFF WAV files for offline checks. */
public static class Wav
{
	/**
	 * Interleaved 16-bit little-endian PCM. For loops, `pad` frames from the start are repeated
	 * after the end, so an interpolating resampler reading past the loop point sees the
	 * continuation instead of silence.
	 */
	public static byte[] Pcm16(Track t, bool stereo, int pad = 0, ulong seed = 1)
	{
		var n = t.Length;
		var ch = stereo ? 2 : 1;
		var data = new byte[(n + pad) * ch * 2];
		var rng = new Rng(seed);
		var w = 0;
		for (var k = 0; k < n + pad; k++)
		{
			var i = k % n;
			if (stereo)
			{
				Put(data, ref w, t.L[i], ref rng);
				Put(data, ref w, t.R[i], ref rng);
			}
			else Put(data, ref w, (t.L[i] + t.R[i]) * 0.5f, ref rng);
		}
		return data;
	}

	static void Put(byte[] data, ref int w, float v, ref Rng rng)
	{
		var d = (rng.Next() - rng.Next()) / 32768.0;
		var s = (int)Math.Round(Math.Clamp(v + d, -1, 1) * 32767);
		var x = (short)Math.Clamp(s, short.MinValue, short.MaxValue);
		data[w++] = (byte)x;
		data[w++] = (byte)(x >> 8);
	}

	/** True when both channels are the same (store it mono). */
	public static bool IsMono(Track t)
	{
		for (var i = 0; i < t.Length; i++)
			if (t.L[i] != t.R[i]) return false;
		return true;
	}

	public static void Write(string path, Track t, int rate)
	{
		var pcm = Pcm16(t, true);
		using var f = new BinaryWriter(File.Create(path));
		f.Write("RIFF"u8);
		f.Write(36 + pcm.Length);
		f.Write("WAVEfmt "u8);
		f.Write(16);
		f.Write((short)1);
		f.Write((short)2);
		f.Write(rate);
		f.Write(rate * 4);
		f.Write((short)4);
		f.Write((short)16);
		f.Write("data"u8);
		f.Write(pcm.Length);
		f.Write(pcm);
	}
}
