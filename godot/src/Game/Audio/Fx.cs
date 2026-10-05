using System;
using System.Runtime.CompilerServices;

namespace Ghostline.Game.Audio;

/**
 * A stereo float buffer: notes are mixed into it, effects run over it, PCM comes out of it. A ring
 * track is a loop: writes past the end wrap round to the start, so tails that ring over the loop
 * point land where they will be heard.
 */
public sealed class Track(int length, bool ring = false)
{
	public readonly float[] L = new float[length];
	public readonly float[] R = new float[length];
	public readonly bool Ring = ring;
	public int Length => L.Length;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(int i, double l, double r)
	{
		if ((uint)i >= (uint)L.Length)
		{
			if (!Ring) return;
			i %= L.Length;
			if (i < 0) i += L.Length;
		}
		L[i] += (float)l;
		R[i] += (float)r;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(int i, double v) => Add(i, v, v);

	public void Mix(Track src, double gain, int offset = 0)
	{
		for (var i = 0; i < src.Length; i++)
		{
			var j = i + offset;
			if ((uint)j >= (uint)L.Length) break;
			L[j] += (float)(src.L[i] * gain);
			R[j] += (float)(src.R[i] * gain);
		}
	}

	public void Scale(double g)
	{
		for (var i = 0; i < Length; i++)
		{
			L[i] *= (float)g;
			R[i] *= (float)g;
		}
	}

	public double Peak()
	{
		var p = 0.0;
		for (var i = 0; i < Length; i++) p = Math.Max(p, Math.Max(Math.Abs(L[i]), Math.Abs(R[i])));
		return p;
	}

	/** Scale so the peak sits at `db` dBFS. */
	public Track Normalize(double db)
	{
		var p = Peak();
		if (p > 1e-9) Scale(Dsp.Db(db) / p);
		return this;
	}

	public Track Reversed()
	{
		var t = new Track(Length);
		for (var i = 0; i < Length; i++)
		{
			t.L[i] = L[Length - 1 - i];
			t.R[i] = R[Length - 1 - i];
		}
		return t;
	}

	/** A memoryless soft ceiling: untouched below `knee`, rounded towards `ceiling` above it. Seam-safe. */
	public void Ceiling(double knee = 0.7, double ceiling = 0.89)
	{
		for (var i = 0; i < Length; i++)
		{
			L[i] = (float)Soft(L[i], knee, ceiling);
			R[i] = (float)Soft(R[i], knee, ceiling);
		}
	}

	static double Soft(double x, double knee, double ceiling)
	{
		var a = Math.Abs(x);
		if (a <= knee) return x;
		var room = ceiling - knee;
		return Math.Sign(x) * (knee + room * Math.Tanh((a - knee) / room));
	}

	/** Short fades at both ends, so a one-shot never starts or stops on a step. */
	public Track Fade(double rate, double inSec = 0.002, double outSec = 0.02)
	{
		var a = Math.Max(1, (int)(inSec * rate));
		var b = Math.Max(1, (int)(outSec * rate));
		for (var i = 0; i < Math.Min(a, Length); i++)
		{
			var g = (float)i / a;
			L[i] *= g;
			R[i] *= g;
		}
		for (var i = 0; i < Math.Min(b, Length); i++)
		{
			var g = (float)i / b;
			L[Length - 1 - i] *= g;
			R[Length - 1 - i] *= g;
		}
		return this;
	}

	/** Cut trailing near-silence (below -80 dBFS), keeping a short fade. */
	public Track Trim(double rate)
	{
		var end = Length;
		while (end > 1 && Math.Abs(L[end - 1]) < 1e-4 && Math.Abs(R[end - 1]) < 1e-4) end--;
		end = Math.Min(Length, end + (int)(0.01 * rate));
		if (end == Length) return Fade(rate);
		var t = new Track(end);
		Array.Copy(L, t.L, end);
		Array.Copy(R, t.R, end);
		return t.Fade(rate);
	}
}

/** A stereo effect that runs sample by sample; `i` is the position in the loop (for time-varying ones). */
public interface IFx
{
	void Run(int i, ref double l, ref double r);
}

public static class FxRun
{
	/**
	 * Run an effect over a looping buffer and return its output. It first runs over the last
	 * `preroll` samples of the loop (output discarded) so its state at sample 0 is what it will be
	 * when the loop comes round: the result loops without a seam.
	 */
	public static Track Looped(Track input, IFx fx, int preroll)
	{
		var n = input.Length;
		var o = new Track(n);
		for (var i = -preroll; i < n; i++)
		{
			var j = i % n;
			if (j < 0) j += n;
			double l = input.L[j], r = input.R[j];
			fx.Run(j, ref l, ref r);
			if (i < 0) continue;
			o.L[i] = (float)l;
			o.R[i] = (float)r;
		}
		return o;
	}

	/** Run an effect over a one-shot (the buffer must already be long enough for the tail). */
	public static Track Once(Track input, IFx fx)
	{
		var o = new Track(input.Length);
		for (var i = 0; i < input.Length; i++)
		{
			double l = input.L[i], r = input.R[i];
			fx.Run(i, ref l, ref r);
			o.L[i] = (float)l;
			o.R[i] = (float)r;
		}
		return o;
	}

	/** Dry plus a reverb of it, for one-shots. */
	public static Track WithReverb(Track dry, Freeverb verb, double wet, double tailSec, double rate)
	{
		var t = new Track(dry.Length + (int)(tailSec * rate));
		t.Mix(dry, 1);
		var w = Once(t, verb);
		t.Mix(w, wet);
		return t;
	}
}

/**
 * Freeverb (Jezar's Schroeder/Moorer design): eight damped combs into four allpasses per side,
 * the right side spread a few samples. Wet output only. A pre-delay and input band-pass keep the
 * low end and the fizz out of the tail.
 */
public sealed class Freeverb : IFx
{
	static readonly int[] CombTuning = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
	static readonly int[] AllpassTuning = [556, 441, 341, 225];
	const int Spread = 23;

	sealed class Comb(int n)
	{
		readonly float[] _buf = new float[n];
		int _i;
		float _store;
		public float Feedback, Damp;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public float Run(float x)
		{
			var y = _buf[_i];
			_store = y * (1 - Damp) + _store * Damp;
			_buf[_i] = x + _store * Feedback;
			if (++_i >= _buf.Length) _i = 0;
			return y;
		}
	}

	sealed class Allpass(int n)
	{
		readonly float[] _buf = new float[n];
		int _i;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public float Run(float x)
		{
			var b = _buf[_i];
			_buf[_i] = x + b * 0.5f;
			if (++_i >= _buf.Length) _i = 0;
			return b - x;
		}
	}

	readonly Comb[] _cl, _cr;
	readonly Allpass[] _al, _ar;
	readonly float[] _pre;
	int _pi;
	readonly float _wet1, _wet2;
	readonly OnePole _hp, _lp;

	/** room 0..1 (tail length), damp 0..1 (darker), width 0..1, predelay in seconds. */
	public Freeverb(double rate, double room = 0.8, double damp = 0.5, double width = 1, double predelay = 0.02, double lowCut = 150, double highCut = 7000)
	{
		var scale = rate / 44100.0;
		_cl = new Comb[8];
		_cr = new Comb[8];
		for (var k = 0; k < 8; k++)
		{
			_cl[k] = new Comb(Math.Max(1, (int)(CombTuning[k] * scale))) { Feedback = (float)(room * 0.28 + 0.7), Damp = (float)(damp * 0.4) };
			_cr[k] = new Comb(Math.Max(1, (int)((CombTuning[k] + Spread) * scale))) { Feedback = (float)(room * 0.28 + 0.7), Damp = (float)(damp * 0.4) };
		}
		_al = new Allpass[4];
		_ar = new Allpass[4];
		for (var k = 0; k < 4; k++)
		{
			_al[k] = new Allpass(Math.Max(1, (int)(AllpassTuning[k] * scale)));
			_ar[k] = new Allpass(Math.Max(1, (int)((AllpassTuning[k] + Spread) * scale)));
		}
		_pre = new float[Math.Max(1, (int)(predelay * rate))];
		_wet1 = (float)(3 * (width / 2 + 0.5));
		_wet2 = (float)(3 * ((1 - width) / 2));
		_hp = new OnePole(rate, lowCut);
		_lp = new OnePole(rate, highCut);
	}

	public void Run(int i, ref double l, ref double r)
	{
		var x = (float)(_lp.Lp(_hp.Hp((l + r) * 0.5)) * 0.03);
		var d = _pre[_pi];
		_pre[_pi] = x + 1e-20f;
		if (++_pi >= _pre.Length) _pi = 0;
		float ol = 0, or = 0;
		for (var k = 0; k < 8; k++)
		{
			ol += _cl[k].Run(d);
			or += _cr[k].Run(d);
		}
		for (var k = 0; k < 4; k++)
		{
			ol = _al[k].Run(ol);
			or = _ar[k].Run(or);
		}
		l = ol * _wet1 + or * _wet2;
		r = or * _wet1 + ol * _wet2;
	}
}

/**
 * A ping-pong delay: the input goes into the left line, each line feeds the other, so the repeats
 * bounce across the stereo field. The feedback path is band-limited so repeats get darker.
 */
public sealed class PingPong : IFx
{
	readonly float[] _l, _r;
	int _i;
	readonly double _fb;
	readonly OnePole _lp1, _lp2, _hp1, _hp2;

	public PingPong(double rate, double seconds, double feedback = 0.45, double lowCut = 250, double highCut = 3500)
	{
		var n = Math.Max(1, (int)Math.Round(seconds * rate));
		_l = new float[n];
		_r = new float[n];
		_fb = feedback;
		_lp1 = new OnePole(rate, highCut);
		_lp2 = new OnePole(rate, highCut);
		_hp1 = new OnePole(rate, lowCut);
		_hp2 = new OnePole(rate, lowCut);
	}

	public void Run(int i, ref double l, ref double r)
	{
		double yl = _l[_i], yr = _r[_i];
		_l[_i] = (float)((l + r) * 0.5 + _hp1.Hp(_lp1.Lp(yr)) * _fb) + 1e-20f;
		_r[_i] = (float)(_hp2.Hp(_lp2.Lp(yl)) * _fb);
		if (++_i >= _l.Length) _i = 0;
		l = yl;
		r = yr;
	}
}

/** A stereo 12 dB/octave high-pass: keeps sub-audio rumble from eating the headroom. */
public sealed class HighPass(double rate, double hz) : IFx
{
	readonly Svf _l = new(rate, hz, 0.707), _r = new(rate, hz, 0.707);

	public void Run(int i, ref double l, ref double r)
	{
		l = _l.Hp(l);
		r = _r.Hp(r);
	}
}

/** Effects in series. */
public sealed class Chain(params IFx[] fx) : IFx
{
	public void Run(int i, ref double l, ref double r)
	{
		foreach (var f in fx) f.Run(i, ref l, ref r);
	}
}
