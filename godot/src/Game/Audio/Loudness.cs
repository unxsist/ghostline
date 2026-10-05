using System;
using System.Collections.Generic;
using System.Linq;

namespace Ghostline.Game.Audio;

/**
 * ITU-R BS.1770 loudness (the K-weighting coefficients for any rate, as libebur128 derives them):
 * integrated (gated) for the stems, momentary maximum for one-shots. Everything is normalised to a
 * loudness target, so a change to a sound never silently changes the mix.
 */
public static class Loudness
{
	sealed class Biquad(double b0, double b1, double b2, double a1, double a2)
	{
		double _z1, _z2;

		public double Run(double x)
		{
			var y = b0 * x + _z1;
			_z1 = b1 * x - a1 * y + _z2;
			_z2 = b2 * x - a2 * y;
			return y;
		}
	}

	static (Biquad Shelf, Biquad Hp) KWeighting(double fs)
	{
		var f0 = 1681.974450955533;
		var g = 3.999843853973347;
		var q = 0.7071752369554196;
		var k = Math.Tan(Math.PI * f0 / fs);
		var vh = Math.Pow(10, g / 20);
		var vb = Math.Pow(vh, 0.4996667741545416);
		var a0 = 1 + k / q + k * k;
		var shelf = new Biquad((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
		f0 = 38.13547087602444;
		q = 0.5003270373238773;
		k = Math.Tan(Math.PI * f0 / fs);
		a0 = 1 + k / q + k * k;
		var hp = new Biquad(1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
		return (shelf, hp);
	}

	/** K-weighted mean square of each 100 ms block, both channels summed. */
	static double[] Blocks(Track t, int rate)
	{
		var (sl, hl) = KWeighting(rate);
		var (sr, hr) = KWeighting(rate);
		var block = rate / 10;
		var blocks = new double[t.Length / block];
		for (var b = 0; b < blocks.Length; b++)
		{
			var sum = 0.0;
			for (var i = b * block; i < (b + 1) * block; i++)
			{
				var l = hl.Run(sl.Run(t.L[i]));
				var r = hr.Run(sr.Run(t.R[i]));
				sum += l * l + r * r;
			}
			blocks[b] = sum / block;
		}
		return blocks;
	}

	static double Lufs(double ms) => ms <= 0 ? -120 : -0.691 + 10 * Math.Log10(ms);

	/** 400 ms windows every 100 ms (mean squares). Short sounds count as padded with silence. */
	static IEnumerable<double> Windows(double[] blocks)
	{
		if (blocks.Length < 4)
		{
			yield return blocks.Sum() / 4;
			yield break;
		}
		for (var b = 0; b + 4 <= blocks.Length; b++) yield return (blocks[b] + blocks[b + 1] + blocks[b + 2] + blocks[b + 3]) / 4;
	}

	public static double MomentaryMax(Track t, int rate) => Lufs(Windows(Blocks(t, rate)).DefaultIfEmpty(0).Max());

	/** Integrated loudness, gated at -70 LUFS and then 10 LU under the ungated mean. */
	public static double Integrated(Track t, int rate)
	{
		var w = Windows(Blocks(t, rate)).Where(m => Lufs(m) > -70).ToArray();
		if (w.Length == 0) return -120;
		var gate = Lufs(w.Average()) - 10;
		var kept = w.Where(m => Lufs(m) > gate).ToArray();
		return Lufs(kept.Length > 0 ? kept.Average() : w.Average());
	}

	/** Scale a loop so its integrated loudness is `lufs`. */
	public static Track ToIntegrated(this Track t, int rate, double lufs)
	{
		t.Scale(Dsp.Db(lufs - Integrated(t, rate)));
		return t;
	}

	/** Scale a one-shot so its loudest 400 ms is `lufs`. */
	public static Track ToMomentary(this Track t, int rate, double lufs)
	{
		t.Scale(Dsp.Db(lufs - MomentaryMax(t, rate)));
		return t;
	}
}
