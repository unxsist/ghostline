using System;
using System.Runtime.CompilerServices;

namespace Ghostline.Game.Audio;

/**
 * The building blocks every sound and the score are made of: band-limited oscillators, a
 * state-variable filter, envelopes, hash noise and a seeded RNG. Plain C# with no Godot in it, so
 * the whole audio set can be rendered and measured offline. Deterministic: the same code renders
 * the same bytes every run.
 */
public static class Dsp
{
	public const double Tau = Math.PI * 2;

	public static double Hz(double midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);
	public static double Db(double db) => Math.Pow(10, db / 20);
	public static double Cents(double c) => Math.Pow(2, c / 1200);

	/** PolyBLEP residual that rounds off a step at phase 0 (t: phase 0..1, dt: phase increment). */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Blep(double t, double dt)
	{
		if (t < dt)
		{
			t /= dt;
			return t + t - t * t - 1;
		}
		if (t > 1 - dt)
		{
			t = (t - 1) / dt;
			return t * t + t + t + 1;
		}
		return 0;
	}

	/** Stateless noise in -1..1: an index always gives the same value, so loops can repeat exactly. */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Hash(long i, ulong seed)
	{
		var z = (ulong)i * 0x9E3779B97F4A7C15UL ^ seed * 0xD1B54A32D192ED03UL;
		z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
		z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
		z ^= z >> 31;
		return (z >> 11) * (2.0 / (1UL << 53)) - 1;
	}

	/** Attack, exponential decay to a sustain level, exponential release after the note's length (all seconds). */
	public static double Adsr(double t, double len, double a, double d, double s, double r)
	{
		if (t < 0) return 0;
		var u = Math.Min(t, len);
		var v = u < a ? u / a : s + (1 - s) * Math.Exp(-(u - a) / d);
		return t <= len ? v : v * Math.Exp(-(t - len) / r);
	}

	/** A fast attack then an exponential decay (time constant d), for plucks and hits. */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Perc(double t, double a, double d) => t < 0 ? 0 : t < a ? t / a : Math.Exp(-(t - a) / d);

	/** How long an exponential with time constant r takes to fall 60 dB. */
	public static double Tail(double r) => r * 6.91;

	/** Smooth 0..1 ramp. */
	public static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

	const int SinSize = 4096;
	static readonly double[] SinTable = MakeSinTable();

	static double[] MakeSinTable()
	{
		var t = new double[SinSize + 1];
		for (var i = 0; i <= SinSize; i++) t[i] = Math.Sin(Tau * i / SinSize);
		return t;
	}

	/** sin(2 pi x) from an interpolated table (error under -120 dB, several times faster than Math.Sin). */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Sin1(double cycles)
	{
		var f = (cycles - Math.Floor(cycles)) * SinSize;
		var i = (int)f;
		var a = SinTable[i];
		return a + (SinTable[i + 1] - a) * (f - i);
	}

	/** A rational tanh: exact at 0, smooth, and flat at +-1 past |x| = 3. For saturation, not maths. */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Tanh(double x)
	{
		if (x >= 3) return 1;
		if (x <= -3) return -1;
		var x2 = x * x;
		return x * (27 + x2) / (27 + 9 * x2);
	}

	/** Soft saturation that leaves small signals alone. */
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static double Sat(double x, double drive = 1) => Tanh(x * drive) / Tanh(drive);

	/** Equal-power pan: -1 left .. 1 right. */
	public static (double L, double R) Pan(double p)
	{
		var a = (Math.Clamp(p, -1, 1) + 1) * Math.PI / 4;
		return (Math.Cos(a), Math.Sin(a));
	}
}

/** exp(-t / tau), stepped one sample at a time (a multiply instead of an Exp per sample). */
public struct Decay(double tau, double rate)
{
	readonly double _k = Math.Exp(-1 / (tau * rate));
	double _v = 1;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public double Next()
	{
		var v = _v;
		_v *= _k;
		return v;
	}
}

/** SplitMix64: a small seeded RNG (never System.Random, so renders repeat exactly). */
public struct Rng(ulong seed)
{
	ulong _s = seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;

	public ulong NextU()
	{
		_s += 0x9E3779B97F4A7C15UL;
		var z = _s;
		z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
		z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
		return z ^ (z >> 31);
	}

	/** 0..1 */
	public double Next() => (NextU() >> 11) * (1.0 / (1UL << 53));
	/** -1..1 */
	public double Bi() => Next() * 2 - 1;
	public double Range(double a, double b) => a + (b - a) * Next();
	public int Int(int n) => (int)(Next() * n) % n;
	public bool Chance(double p) => Next() < p;
}

/** A phase accumulator with band-limited (PolyBLEP) waveforms. dt = hz / rate. */
public struct Osc
{
	public double Phase;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	void Advance(double dt)
	{
		Phase += dt;
		if (Phase >= 1) Phase -= Math.Floor(Phase);
	}

	public double Saw(double dt)
	{
		var t = Phase;
		Advance(dt);
		return 2 * t - 1 - Dsp.Blep(t, dt);
	}

	public double Pulse(double dt, double width)
	{
		var t = Phase;
		Advance(dt);
		var v = t < width ? 1.0 : -1.0;
		v += Dsp.Blep(t, dt);
		var t2 = t - width;
		if (t2 < 0) t2 += 1;
		return v - Dsp.Blep(t2, dt);
	}

	public double Sine(double dt)
	{
		var t = Phase;
		Advance(dt);
		return Dsp.Sin1(t);
	}

	/** Phase-modulated sine (FM): pm in cycles. */
	public double SinePm(double dt, double pm)
	{
		var t = Phase;
		Advance(dt);
		return Dsp.Sin1(t + pm);
	}

	public double Tri(double dt)
	{
		var t = Phase;
		Advance(dt);
		return t < 0.5 ? 4 * t - 1 : 3 - 4 * t;
	}
}

/**
 * The Cytomic (Simper) trapezoidal state-variable filter: stable under fast modulation, with low,
 * band and high outputs from one pass. Q 0.707 is flat; higher rings.
 */
public sealed class Svf
{
	double _ic1, _ic2, _a1, _a2, _a3, _k;
	public double Low, Band, High;
	readonly double _rate;

	public Svf(double rate, double hz = 1000, double q = 0.707)
	{
		_rate = rate;
		Set(hz, q);
	}

	public void Set(double hz, double q)
	{
		var g = Math.Tan(Math.PI * Math.Clamp(hz, 10, _rate * 0.45) / _rate);
		_k = 1 / q;
		_a1 = 1 / (1 + g * (g + _k));
		_a2 = g * _a1;
		_a3 = g * _a2;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public double Run(double x)
	{
		var v3 = x - _ic2;
		var v1 = _a1 * _ic1 + _a2 * v3;
		var v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
		_ic1 = 2 * v1 - _ic1;
		_ic2 = 2 * v2 - _ic2;
		Low = v2;
		Band = v1;
		High = x - _k * v1 - v2;
		return v2;
	}

	public double Lp(double x) => Run(x);
	public double Bp(double x)
	{
		Run(x);
		return Band;
	}
	public double Hp(double x)
	{
		Run(x);
		return High;
	}
}

/** A one-pole low-pass (and its complement, a high-pass): gentle tilts and smoothing. */
public sealed class OnePole(double rate, double hz)
{
	double _z;
	double _a = Math.Exp(-Dsp.Tau * hz / rate);
	readonly double _rate = rate;

	public void Set(double hz) => _a = Math.Exp(-Dsp.Tau * hz / _rate);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public double Lp(double x) => _z = x + (_z - x) * _a;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public double Hp(double x) => x - Lp(x);
}
