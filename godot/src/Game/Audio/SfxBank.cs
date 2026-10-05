using System;
using System.Collections.Generic;
using System.Linq;

namespace Ghostline.Game.Audio;

/**
 * Every sound effect, synthesised: no recordings. Most have a few variants so repeats don't
 * machine-gun. Short sounds are 44.1 kHz; the ambience loop and the distant city are 32 kHz.
 * Peaks are normalised per sound so the call sites' dB offsets (Session) balance against the score.
 */
public static class SfxBank
{
	public const int Rate = 44100;
	public const int AmbRate = 32000;
	public const double AmbSeconds = 30;

	/** Every name Session plays, with how many variants each gets. */
	public static readonly (string Name, int Variants)[] Sounds =
	[
		("hop", 3), ("land", 2), ("lockout", 1), ("struggle", 2), ("shot", 2), ("step", 8), ("door", 2),
		("keypad", 1), ("denied", 1), ("fact", 2), ("ai", 6), ("alert", 1), ("purge", 1), ("card", 1),
		("ui", 1), ("thunder", 3), ("gunfire", 3), ("punch", 3), ("fall", 2), ("pickup", 1), ("kill", 2),
	];

	public static readonly string[] City = ["siren", "horn", "chime"];

	static double T(int k) => (double)k / Rate;

	public static Clip Render(string name, int variant)
	{
		var seed = Fnv(name) + (ulong)variant * 7919;
		var t = name switch
		{
			"hop" => Hop(seed, variant),
			"land" => Land(seed, variant),
			"lockout" => Lockout(seed),
			"struggle" => Struggle(seed, variant),
			"shot" => Shot(seed, variant),
			"step" => Step(seed, variant),
			"door" => Door(seed, variant),
			"keypad" => Keypad(seed, "7316"),
			"denied" => Denied(),
			"fact" => Fact(variant),
			"ai" => AiVoice(seed, variant),
			"alert" => Alert(),
			"purge" => Purge(),
			"card" => Card(),
			"ui" => Ui(),
			"thunder" => Thunder(seed, variant),
			"gunfire" => Gunfire(seed, variant),
			"punch" => Punch(seed, variant),
			"fall" => Fall(seed, variant),
			"pickup" => Pickup(seed),
			"kill" => Kill(seed, variant),
			_ => throw new ArgumentException($"no sound {name}"),
		};
		return new Clip(variant == 0 ? name : $"{name}_{variant}", t, Rate);
	}

	/** Keypad tones for a code: real DTMF pairs, then the lock answers. */
	public static Clip Dtmf(string digits) => new($"keypad_{digits}", Keypad(Fnv(digits), digits), Rate);

	static ulong Fnv(string s)
	{
		var h = 1469598103934665603UL;
		foreach (var ch in s) h = (h ^ ch) * 1099511628211UL;
		return h;
	}

	// ------------------------------------------------------------------ the mesh

	/** A rising digital whoosh, a reversed reverb that sucks into the arrival, then a glass tick. */
	static Track Hop(ulong seed, int variant)
	{
		var rise = 0.38 + variant * 0.03;
		var n = (int)(rise * Rate);
		var t0 = new Track((int)((rise + 0.1) * Rate));
		var bpL = new Svf(Rate);
		var bpR = new Svf(Rate);
		double ph = 0, held = 0;
		var hold = 0;
		for (var k = 0; k < n; k++)
		{
			var x = (double)k / n;
			if ((k & 15) == 0)
			{
				var fc = 280 * Math.Pow(22, x);
				bpL.Set(fc, 2.4);
				bpR.Set(fc * 1.1, 2.4);
			}
			var env = x * x * (0.3 + 0.7 * x);
			ph += 160 * Math.Pow(9 + variant, x) / Rate;
			// The chirp is decimated and bit-reduced less and less as it arrives: it resolves into focus.
			if (hold-- <= 0)
			{
				var levels = 3 + 12 * x;
				held = Math.Round(Dsp.Sin1(ph) * levels) / levels;
				hold = (int)(1 + 14 * (1 - x));
			}
			env *= Math.Min(1, (n - k) / (0.003 * Rate));
			var c = held * 0.28 * env;
			t0.Add(k, bpL.Bp(Dsp.Hash(k, seed)) * env * 0.9 + c, bpR.Bp(Dsp.Hash(k, seed + 1)) * env * 0.9 + c);
		}
		// The reversed tail: a glass ping through a reverb, flipped, ending exactly on the arrival.
		var ping = new Track((int)(0.06 * Rate));
		GlassPing(ping, 0, 1175 * (1 + variant * 0.0595), 0.6);
		var swell = FxRun.WithReverb(ping, new Freeverb(Rate, 0.75, 0.3, predelay: 0, lowCut: 300, highCut: 9000), 1.4, 0.55, Rate).Reversed();
		t0.Mix(swell, 0.55, n - swell.Length);
		// The arrival.
		var arrive = new Track((int)(0.8 * Rate));
		GlassPing(arrive, 0, 2349, 0.35);
		double sp = 0;
		for (var k = 0; k < (int)(0.55 * Rate); k++)
		{
			var t = T(k);
			sp += (60 + 70 * Math.Exp(-t / 0.03)) / Rate;
			arrive.Add(k, Dsp.Sin1(sp) * Math.Exp(-t / 0.07) * Math.Min(1, t / 0.002) * 0.55 + Dsp.Hash(k, seed + 5) * Math.Exp(-t / 0.0015) * 0.3);
		}
		var wet = FxRun.WithReverb(arrive, new Freeverb(Rate, 0.7, 0.4, predelay: 0.01, lowCut: 250, highCut: 8000), 0.35, 0.6, Rate);
		var o = new Track(n + wet.Length);
		o.Mix(t0, 1);
		o.Mix(wet, 1, n);
		return o.Trim(Rate).Level(-15);
	}

	static void GlassPing(Track dst, int at, double hz, double vel)
	{
		var n = (int)(0.6 * Rate);
		Osc c = new(), m = new();
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			var mod = m.Sine(hz * 2.0 / Rate) * (1.6 * Math.Exp(-t / 0.03) + 0.2);
			dst.Add(at + k, c.SinePm(hz / Rate, mod / Dsp.Tau) * Dsp.Perc(t, 0.001, 0.09) * vel);
		}
	}

	/** Into a camera: a servo turns, the lens clicks twice, a soft lock tone. */
	static Track Land(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.5 * Rate));
		var bp = new Svf(Rate, 1300, 2);
		double ph = 0;
		var whirr = (int)(0.14 * Rate);
		for (var k = 0; k < whirr; k++)
		{
			var x = (double)k / whirr;
			ph += (240 + 220 * x + variant * 30) / Rate;
			var saw = 2 * (ph % 1) - 1;
			t0.Add(k, bp.Bp(saw) * Math.Sin(Math.PI * x) * 0.5);
		}
		foreach (var at in new[] { 0.15, 0.19 })
		{
			var res = new Svf(Rate, 3200 + variant * 200, 14);
			var s = (int)(at * Rate);
			for (var k = 0; k < (int)(0.04 * Rate); k++)
			{
				var t = T(k);
				var click = Dsp.Hash(k, seed + (ulong)s) * Math.Exp(-t / 0.0012);
				t0.Add(s + k, click * 0.5 + res.Bp(click) * 0.6);
			}
		}
		var b = (int)(0.24 * Rate);
		for (var k = 0; k < (int)(0.07 * Rate); k++)
		{
			var t = T(k);
			var env = Math.Min(1, Math.Min(t / 0.004, (0.07 - t) / 0.01));
			t0.Add(b + k, Dsp.Sin1(1760 * t) * env * 0.22);
		}
		return Small(t0, 0.4, 0.12).Trim(Rate).Level(-18);
	}

	/** Locked out: a crunch, then three beating low buzzes, the last one sagging. */
	static Track Lockout(ulong seed)
	{
		var t0 = new Track((int)(0.8 * Rate));
		var lpL = new Svf(Rate, 1400, 1);
		var lpR = new Svf(Rate, 1500, 1);
		double pa = 0, pb = 0, held = 0;
		(double A, double B)[] gates = [(0, 0.11), (0.15, 0.26), (0.30, 0.72)];
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var g = 0.0;
			foreach (var (a, b) in gates)
				if (t >= a && t < b) g = Math.Min(1, Math.Min((t - a) / 0.003, (b - t) / 0.012));
			var sag = t > 0.3 ? 1 - 0.35 * Dsp.Smooth((t - 0.3) / 0.42) : 1;
			pa += 92 * sag / Rate;
			pb += 97.5 * sag / Rate;
			var sa = pa % 1 < 0.5 ? 1.0 : -1.0;
			var sb = pb % 1 < 0.5 ? 1.0 : -1.0;
			var l = Dsp.Tanh(lpL.Lp(sa * 0.7 + sb * 0.4) * 2.2) * g;
			var r = Dsp.Tanh(lpR.Lp(sb * 0.7 + sa * 0.4) * 2.2) * g;
			if (k % 6 == 0) held = Math.Round(Dsp.Hash(k, seed) * 3) / 3;
			var crunch = held * Math.Exp(-t / 0.03) * 0.5;
			t0.Add(k, l * 0.5 + crunch, r * 0.5 + crunch);
		}
		return Small(t0, 0.5, 0.15).Trim(Rate).Level(-14);
	}

	/** They fight you: a straining FM growl, a heartbeat, static crackle. */
	static Track Struggle(ulong seed, int variant)
	{
		var dur = 0.9 + variant * 0.1;
		var t0 = new Track((int)((dur + 0.1) * Rate));
		var rng = new Rng(seed);
		var lp = new Svf(Rate, 2400, 0.8);
		var hp = new Svf(Rate, 2000, 0.7);
		var crackLp = new Svf(Rate, 6000, 0.7);
		var strain = new Svf(Rate, 800, 4);
		Osc car = new(), mod = new(), buzz = new();
		double vib = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var x = t / dur;
			vib += (6 + 5 * x) / Rate;
			var cents = 30 * x * Dsp.Sin1(vib);
			var hz = (110 - variant * 8) * Dsp.Cents(cents);
			var index = 1.5 + 2.5 * Math.Sin(Math.PI * x);
			var m = mod.Sine(hz * 0.505 / Rate) * index;
			var tone = car.SinePm(hz / Rate, m / Dsp.Tau);
			var trem = 0.6 + 0.4 * Dsp.Sin1(7.3 * t) * Math.Sin(Dsp.Tau * 3.1 * t + 1);
			var env = Math.Max(0, Math.Min(1, Math.Min(t / 0.05, (dur - t) / 0.15)));
			if ((k & 15) == 0) strain.Set(700 + 500 * Math.Sin(Math.PI * x) + 150 * Dsp.Sin1(4.3 * t), 5);
			var strained = strain.Bp(buzz.Saw(hz * 2.02 / Rate)) * (0.4 + 0.6 * x);
			var y = (lp.Lp(tone) * 0.5 + strained * 0.8) * trem * env;
			var crack = rng.Chance(0.0007) ? rng.Bi() : 0;
			y += crackLp.Lp(hp.Hp(crack)) * 0.8 * env;
			foreach (var beat in new[] { 0.0, 0.42 })
				if (t >= beat && t < beat + 0.45) y += Dsp.Sin1(52 * (t - beat)) * Math.Exp(-(t - beat) / 0.06) * 0.6;
			t0.Add(k, y);
		}
		return Small(t0, 0.5, 0.1).Trim(Rate).Level(-15);
	}

	// ------------------------------------------------------------------ bodies and rooms

	/** A suppressed pistol: a sharp thwip, a low thump, the slide clacking twice, then the marble lobby. */
	static Track Shot(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.3 * Rate));
		var bp = new Svf(Rate, 2600 - variant * 300, 0.9);
		var hp = new Svf(Rate, 800, 0.7);
		var lp = new Svf(Rate, 1200, 0.7);
		double ph = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var w = Dsp.Hash(k, seed);
			var crack = hp.Hp(bp.Bp(w)) * Math.Exp(-t / 0.004) * 2.2;
			var puff = lp.Lp(w) * Math.Exp(-t / 0.03) * 0.9;
			ph += (52 + 95 * Math.Exp(-t / 0.014)) / Rate;
			var thump = Dsp.Sin1(ph) * Math.Exp(-t / 0.06) * 0.9;
			t0.Add(k, Dsp.Tanh((crack + puff + thump) * 1.4) * Math.Min(1, t / 0.0003));
		}
		// The slide: metal resonators struck twice.
		foreach (var (at, v) in new[] { (0.028, 0.45), (0.072 + variant * 0.006, 0.3) })
		{
			var s = (int)(at * Rate);
			var res = new[] { new Svf(Rate, 3100, 18), new Svf(Rate, 4700, 20), new Svf(Rate, 6300, 22), new Svf(Rate, 1900, 12) };
			for (var k = 0; k < (int)(0.08 * Rate); k++)
			{
				var t = T(k);
				var hit = Dsp.Hash(k, seed + (ulong)s) * Math.Exp(-t / 0.0008);
				var y = hit * 0.4;
				foreach (var r in res) y += r.Bp(hit) * 1.1;
				t0.Add(s + k, y * v);
			}
		}
		// A slap off the atrium glass, darker and later.
		var slap = new Track(t0.Length + (int)(0.15 * Rate));
		var slapLp = new Svf(Rate, 1500, 0.7);
		for (var k = 0; k < t0.Length; k++) slap.Add(k + (int)(0.11 * Rate), slapLp.Lp(t0.L[k]) * 0.18, slapLp.Low * 0.12);
		slap.Mix(t0, 1);
		var verb = new Freeverb(Rate, 0.82, 0.5, predelay: 0.014, lowCut: 180, highCut: 6000);
		// The crack's inter-sample peaks run about 1 dB over its samples: a lower ceiling.
		return FxRun.WithReverb(slap, verb, 0.5, 1.6, Rate).Trim(Rate).Level(-13, 0.7);
	}

	/** A guard's sidearm, unsuppressed: a hard crack, a chest punch of low end, the floor ringing with it. */
	static Track Gunfire(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.35 * Rate));
		var bp = new Svf(Rate, 1900 + variant * 250, 0.7);
		var hp = new Svf(Rate, 500, 0.7);
		var lp = new Svf(Rate, 900, 0.7);
		double ph = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var w = Dsp.Hash(k, seed);
			var crack = hp.Hp(bp.Bp(w)) * Math.Exp(-t / 0.007) * 3.2;
			var blast = lp.Lp(w) * Math.Exp(-t / 0.05) * 1.4;
			ph += (44 + 120 * Math.Exp(-t / 0.02)) / Rate;
			var boom = Dsp.Sin1(ph) * Math.Exp(-t / 0.11) * 1.3;
			t0.Add(k, Dsp.Tanh((crack + blast + boom) * 2.2) * Math.Min(1, t / 0.0002));
		}
		// A brass casing bouncing on stone, twice.
		foreach (var (at, v) in new[] { (0.16 + variant * 0.01, 0.12), (0.24 + variant * 0.013, 0.07) })
		{
			var s = (int)(at * Rate);
			var res = new[] { new Svf(Rate, 5200, 30), new Svf(Rate, 7900, 34) };
			for (var k = 0; k < (int)(0.05 * Rate); k++)
			{
				var hit = Dsp.Hash(k, seed + (ulong)s) * Math.Exp(-T(k) / 0.0006);
				var y = 0.0;
				foreach (var r in res) y += r.Bp(hit);
				t0.Add(s + k, y * v);
			}
		}
		var verb = new Freeverb(Rate, 0.86, 0.45, predelay: 0.018, lowCut: 120, highCut: 7000);
		return FxRun.WithReverb(t0, verb, 0.6, 1.9, Rate).Trim(Rate).Level(-11, 0.7);
	}

	/** A fist: the cloth swish of the swing, then a short meaty thud with a crack on top. */
	static Track Punch(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.3 * Rate));
		var swish = new Svf(Rate, 900, 1.2);
		var meat = new Svf(Rate, 260 + variant * 40, 1.6);
		var crackBp = new Svf(Rate, 3400 - variant * 300, 1.4);
		const double hitAt = 0.07;
		double ph = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var w = Dsp.Hash(k, seed);
			if ((k & 15) == 0) swish.Set(600 + 2400 * Math.Min(1, t / hitAt), 1.2);
			var sw = t < hitAt ? swish.Bp(w) * Math.Pow(t / hitAt, 2) * 0.35 : 0;
			var u = t - hitAt;
			var y = sw;
			if (u >= 0)
			{
				ph += (70 + 90 * Math.Exp(-u / 0.012)) / Rate;
				y += Dsp.Sin1(ph) * Math.Exp(-u / 0.045) * 1.1;
				y += meat.Bp(w) * Math.Exp(-u / 0.02) * 1.6;
				y += crackBp.Bp(Dsp.Hash(k, seed + 3)) * Math.Exp(-u / 0.004) * 1.2;
			}
			t0.Add(k, Dsp.Tanh(y * 1.6));
		}
		return Small(t0, 0.35, 0.12).Trim(Rate).Level(-14);
	}

	/** A body meeting the floor: a heavy soft thump, a second smaller one, cloth settling. */
	static Track Fall(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.7 * Rate));
		var lp = new Svf(Rate, 420, 0.8);
		var cloth = new Svf(Rate, 1800, 0.7);
		foreach (var (at, v, hz) in new[] { (0.0, 1.0, 58.0), (0.13 + variant * 0.03, 0.55, 74.0) })
		{
			var s = (int)(at * Rate);
			double ph = 0;
			for (var k = 0; k < (int)(0.35 * Rate); k++)
			{
				var t = T(k);
				ph += (hz + 40 * Math.Exp(-t / 0.02)) / Rate;
				var y = Dsp.Sin1(ph) * Math.Exp(-t / 0.08) + lp.Lp(Dsp.Hash(k, seed + (ulong)s)) * Math.Exp(-t / 0.03) * 1.8;
				t0.Add(s + k, y * v * Math.Min(1, t / 0.002));
			}
		}
		for (var k = 0; k < (int)(0.5 * Rate); k++)
		{
			var t = T(k);
			t0.Add(k + (int)(0.08 * Rate), cloth.Bp(Dsp.Hash(k, seed + 7)) * Math.Exp(-t / 0.12) * 0.12);
		}
		return Small(t0, 0.4, 0.15).Trim(Rate).Level(-16);
	}

	/** Picking up a gun: a magazine checked (a rattle and seat), the slide racked back and slammed home. */
	static Track Pickup(ulong seed)
	{
		var t0 = new Track((int)(0.6 * Rate));
		foreach (var (at, v, f) in new[] { (0.0, 0.5, 2600.0), (0.05, 0.4, 3300.0), (0.22, 0.8, 2100.0), (0.33, 1.0, 1700.0) })
		{
			var s = (int)(at * Rate);
			var res = new[] { new Svf(Rate, f, 16), new Svf(Rate, f * 1.53, 18), new Svf(Rate, f * 2.31, 20) };
			for (var k = 0; k < (int)(0.09 * Rate); k++)
			{
				var t = T(k);
				var hit = Dsp.Hash(k, seed + (ulong)s) * Math.Exp(-t / 0.0012);
				var y = hit * 0.3 + Dsp.Sin1(90 * t) * Math.Exp(-t / 0.02) * 0.3;
				foreach (var r in res) y += r.Bp(hit) * 0.9;
				t0.Add(s + k, y * v);
			}
		}
		return Small(t0, 0.3, 0.1).Trim(Rate).Level(-17);
	}

	/** Someone goes down for good: a sub drop and a glassy mesh sting, the AI noticing. */
	static Track Kill(ulong seed, int variant)
	{
		var t0 = new Track((int)(0.9 * Rate));
		double ph = 0, pg = 0;
		var bp = new Svf(Rate, 2400 + variant * 300, 6);
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			ph += (38 + 80 * Math.Exp(-t / 0.06)) / Rate;
			var sub = Dsp.Sin1(ph) * Math.Exp(-t / 0.25) * 0.9;
			pg += (1480 - 500 * Math.Min(1, t / 0.4)) * (1 + variant * 0.06) / Rate;
			var sting = (Dsp.Sin1(pg) * 0.5 + bp.Bp(Dsp.Hash(k, seed)) * 0.6) * Math.Exp(-t / 0.18) * Math.Min(1, t / 0.004);
			t0.Add(k, sub + sting * 0.6, sub + sting * 0.45);
		}
		return Small(t0, 0.6, 0.25).Trim(Rate).Level(-15);
	}

	/** Shoes on stone: a heel strike (click and thud), a toe scuff, a little marble room. */
	static Track Step(ulong seed, int variant)
	{
		var rng = new Rng(seed);
		var t0 = new Track((int)(0.15 * Rate));
		var heel = new Svf(Rate, rng.Range(1500, 2600), rng.Range(0.9, 1.6));
		var toe = new Svf(Rate, rng.Range(3000, 4500), 0.8);
		var thudHz = rng.Range(95, 150);
		var toeAt = rng.Range(0.035, 0.07);
		var toeVel = rng.Range(0.2, 0.45);
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var w = Dsp.Hash(k, seed);
			var click = heel.Bp(w) * Math.Exp(-t / 0.005) * 1.4;
			var thud = Dsp.Sin1(thudHz * t) * Math.Exp(-t / 0.022) * 0.6;
			var u = t - toeAt;
			var scuff = u > 0 ? toe.Hp(Dsp.Hash(k, seed + 9)) * Math.Exp(-u / 0.012) * Math.Min(1, u / 0.002) * toeVel : 0;
			t0.Add(k, (click + thud) * Math.Min(1, t / 0.0004) + scuff);
		}
		var verb = new Freeverb(Rate, 0.5, 0.65, predelay: 0.008 + variant * 0.001, lowCut: 200, highCut: 7000);
		return FxRun.WithReverb(t0, verb, 0.25, 0.35, Rate).Trim(Rate).Level(-22);
	}

	/** A heavy security door: a clunk, a geared servo spinning up, a pneumatic hiss, the stop. */
	static Track Door(ulong seed, int variant)
	{
		const double dur = 1.15;
		var t0 = new Track((int)((dur + 0.35) * Rate));
		var bpMotor = new Svf(Rate, 600, 1.2);
		var hissHp = new Svf(Rate, 2500, 0.7);
		var hissLp = new Svf(Rate, 8000, 0.7);
		double pm = 0, pw = 0;
		var pitch = 1 + variant * 0.07;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var run = Dsp.Smooth((t - 0.04) / 0.15) * Dsp.Smooth((0.92 - t) / 0.08);
			if (t > dur) run = 0;
			var hz = (85 + 30 * Dsp.Smooth((t - 0.04) / 0.2)) * pitch * (1 + 0.01 * Dsp.Sin1(9 * t));
			pm += hz / Rate;
			pw += hz * 21 / Rate;
			var saw = 2 * (pm % 1) - 1;
			var motor = (bpMotor.Bp(saw) * 0.8 + saw * 0.12) * run;
			var whine = Dsp.Sin1(pw) * 0.05 * run;
			var hiss = hissLp.Lp(hissHp.Hp(Dsp.Hash(k, seed))) * Dsp.Smooth((t - 0.1) / 0.2) * Math.Exp(-Math.Max(0, t - 0.3) / 0.3) * 0.2;
			t0.Add(k, motor * 0.65 + whine + hiss);
		}
		Clunk(t0, 0, 0.8, seed + 1, pitch);
		Clunk(t0, (int)(0.93 * Rate), 1.0, seed + 2, pitch * 0.85);
		return Small(t0, 0.6, 0.2).Trim(Rate).Level(-17);
	}

	static void Clunk(Track dst, int at, double vel, ulong seed, double pitch)
	{
		var res = new[] { new Svf(Rate, 420 * pitch, 20), new Svf(Rate, 1130 * pitch, 24), new Svf(Rate, 2170 * pitch, 26) };
		for (var k = 0; k < (int)(0.3 * Rate); k++)
		{
			var t = T(k);
			var hit = Dsp.Hash(k, seed) * Math.Exp(-t / 0.002);
			var y = Dsp.Sin1(62 * pitch * t) * Math.Exp(-t / 0.05) * 0.9 + hit * 0.3;
			foreach (var r in res) y += r.Bp(hit) * 0.9;
			dst.Add(at + k, y * vel);
		}
	}

	// ------------------------------------------------------------------ machines

	static readonly Dictionary<char, (double Lo, double Hi)> Pairs = new()
	{
		['1'] = (697, 1209), ['2'] = (697, 1336), ['3'] = (697, 1477),
		['4'] = (770, 1209), ['5'] = (770, 1336), ['6'] = (770, 1477),
		['7'] = (852, 1209), ['8'] = (852, 1336), ['9'] = (852, 1477),
		['*'] = (941, 1209), ['0'] = (941, 1336), ['#'] = (941, 1477),
	};

	static Track Keypad(ulong seed, string digits)
	{
		var keys = digits.Where(Pairs.ContainsKey).Take(8).ToArray();
		if (keys.Length == 0) keys = ['0'];
		const double tone = 0.075, gap = 0.085;
		var end = keys.Length * (tone + gap);
		var t0 = new Track((int)((end + 0.7) * Rate));
		for (var d = 0; d < keys.Length; d++)
		{
			var (lo, hi) = Pairs[keys[d]];
			var s = (int)(d * (tone + gap) * Rate);
			for (var k = 0; k < (int)(tone * Rate); k++)
			{
				var t = T(k);
				var env = Math.Min(1, Math.Min(t / 0.003, (tone - t) / 0.006));
				var click = Dsp.Hash(k, seed + (ulong)d) * Math.Exp(-t / 0.0015) * 0.25;
				t0.Add(s + k, (Dsp.Sin1(lo * t) + Dsp.Sin1(hi * t)) * 0.3 * env + click);
			}
		}
		// Accepted: a rising two-tone chirp, then the bolt.
		var a = (int)((end + 0.05) * Rate);
		for (var k = 0; k < (int)(0.13 * Rate); k++)
		{
			var t = T(k);
			var hz = t < 0.06 ? 1400.0 : 2100.0;
			var u = t < 0.06 ? t : t - 0.065;
			var env = u < 0 ? 0 : Math.Min(1, Math.Min(u / 0.003, (0.06 - u) / 0.006));
			t0.Add(a + k, Dsp.Sin1(hz * t) * 0.35 * Math.Max(0, env));
		}
		Clunk(t0, a + (int)(0.17 * Rate), 0.35, seed + 50, 1.6);
		return Small(t0, 0.35, 0.08).Trim(Rate).Level(-18);
	}

	/** Wrong code / no access: two flat low buzzes. */
	static Track Denied()
	{
		var t0 = new Track((int)(0.4 * Rate));
		var lp = new Svf(Rate, 1500, 0.9);
		double p1 = 0, p2 = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var g = 0.0;
			foreach (var a in new[] { 0.0, 0.17 })
				if (t >= a && t < a + 0.11) g = Math.Min(1, Math.Min((t - a) / 0.003, (a + 0.11 - t) / 0.01));
			p1 += 160.0 / Rate;
			p2 += 163.0 / Rate;
			var x = (p1 % 1 < 0.5 ? 1 : -1) * 0.5 + (2 * (p2 % 1) - 1) * 0.4;
			t0.Add(k, Dsp.Tanh(lp.Lp(x) * 1.8) * g * 0.6);
		}
		return Small(t0, 0.35, 0.08).Trim(Rate).Level(-17);
	}

	/** A fact lands on the case board: two glass notes (D and A, in key with the score), a data flutter. */
	static Track Fact(int variant)
	{
		var t0 = new Track((int)(2.2 * Rate));
		var (a, b) = variant == 0 ? (1174.7, 1760.0) : (1396.9, 2093.0);
		Chime(t0, 0, a, 0.5);
		Chime(t0, (int)(0.085 * Rate), b, 0.42);
		var rng = new Rng(77 + (ulong)variant);
		for (var g = 0; g < 9; g++)
		{
			var s = (int)((0.01 + g * 0.014) * Rate);
			var hz = rng.Range(2400, 4200);
			for (var k = 0; k < (int)(0.008 * Rate); k++)
			{
				var t = T(k);
				t0.Add(s + k, Dsp.Sin1(hz * t) * Math.Sin(Math.PI * t / 0.008) * 0.06);
			}
		}
		return Small(t0, 0.8, 0.25, 0.4).Trim(Rate).Level(-16);
	}

	static void Chime(Track dst, int at, double hz, double vel)
	{
		var n = (int)(2.0 * Rate);
		Osc c = new(), m = new(), p = new();
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			var mod = m.Sine(hz * 2 / Rate) * (0.9 * Math.Exp(-t / 0.05) + 0.1);
			var y = c.SinePm(hz / Rate, mod / Dsp.Tau) + p.Sine(hz * 2.76 / Rate) * 0.1 * Math.Exp(-t / 0.1);
			dst.Add(at + k, y * Dsp.Perc(t, 0.002, 0.28) * vel);
		}
	}

	/**
	 * OREAD speaking: a murmur of synthetic syllables (a glottal buzz through moving formants), cut
	 * into grains that stutter, reverse, jump an octave and drop out, then put into the mesh: band
	 * limited, ring-modulated a little, an echo.
	 */
	static Track AiVoice(ulong seed, int variant)
	{
		var rng = new Rng(seed);
		var dur = rng.Range(0.9, 1.35);
		var n = (int)(dur * Rate);
		var src = new double[n];
		// Vowel formants (F1, F2, F3) for a, e, i, o, u, and a neutral schwa.
		double[][] vowels = [[730, 1090, 2440], [530, 1840, 2480], [300, 2200, 2950], [570, 840, 2410], [320, 920, 2200], [500, 1500, 2500]];
		var f1 = new Svf(Rate);
		var f2 = new Svf(Rate);
		var f3 = new Svf(Rate);
		var tilt = new OnePole(Rate, 1800);
		var fric = new Svf(Rate, 4500, 0.8);
		var glot = new Osc();
		var f0 = rng.Range(125, 175);
		double c1 = 500, c2 = 1500, c3 = 2500;
		var syll = 0;
		var syllEnd = 0.0;
		var syllStart = 0.0;
		var voiced = true;
		var consonant = false;
		double[] target = vowels[5];
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			if (t >= syllEnd)
			{
				syll++;
				syllStart = t;
				syllEnd = t + rng.Range(0.08, 0.17);
				target = vowels[rng.Int(vowels.Length)];
				voiced = !rng.Chance(0.12);
				consonant = rng.Chance(0.45);
			}
			var u = t - syllStart;
			var len = syllEnd - syllStart;
			// Formants glide (~20 ms) towards this syllable's vowel.
			var s = 1 - Math.Exp(-1.0 / (0.02 * Rate));
			c1 += (target[0] - c1) * s;
			c2 += (target[1] - c2) * s;
			c3 += (target[2] - c3) * s;
			if ((k & 15) == 0)
			{
				f1.Set(c1, 6);
				f2.Set(c2, 9);
				f3.Set(c3, 11);
			}
			var x = t / dur;
			var pitch = f0 * (1 + 0.12 * Dsp.Sin1((1.3 * t + syll * 0.37))) * (1 - 0.18 * x);
			var buzz = tilt.Lp(glot.Saw(pitch / Rate));
			var senv = voiced ? Math.Sin(Math.PI * Math.Min(1, u / len)) : 0;
			var v = (f1.Bp(buzz) * 1.0 + f2.Bp(buzz) * 0.7 + f3.Bp(buzz) * 0.35) * senv;
			if (consonant && u < 0.035) v += fric.Hp(Dsp.Hash(k, seed)) * Math.Exp(-u / 0.012) * 0.5;
			src[k] = v;
		}

		// Grains: the murmur, broken. The source is read once; repeats make the output longer.
		var o = new Track(n * 2 + (int)(0.8 * Rate));
		var src0 = 0;
		var outPos = 0;
		var side = 1.0;
		var ring = new Osc();
		while (src0 < n)
		{
			var g = Math.Min(n - src0, (int)(rng.Range(0.035, 0.08) * Rate));
			var op = rng.Next();
			var reps = op < 0.14 ? 2 + rng.Int(3) : 1;
			var reverse = op is >= 0.14 and < 0.24;
			var speed = op is >= 0.24 and < 0.32 ? 2.0 : op is >= 0.32 and < 0.38 ? 0.5 : 1.0;
			var crush = op is >= 0.38 and < 0.45;
			var drop = op is >= 0.45 and < 0.5;
			var outLen = (int)(g / speed);
			var fade = Math.Max(1, Math.Min(outLen / 2, (int)(0.0015 * Rate)));
			for (var r = 0; r < reps; r++)
			{
				for (var k = 0; k < outLen; k++)
				{
					var at = k * speed;
					var i0 = Math.Clamp(src0 + (int)(reverse ? g - 1 - at : at), 0, n - 1);
					var y = drop ? 0 : src[i0];
					if (crush) y = Math.Round(y * 6) / 6;
					var w = Math.Min(1, Math.Min((double)k / fade, (double)(outLen - k) / fade));
					var ringed = y * (0.7 + 0.3 * ring.Sine(93.0 / Rate));
					o.Add(outPos + k, ringed * w * (0.75 + 0.25 * side), ringed * w * (0.75 - 0.25 * side));
				}
				outPos += outLen;
				side = -side;
			}
			src0 += g;
		}
		var hp = new Svf(Rate, 280, 0.7);
		var lp = new Svf(Rate, 4800, 0.7);
		var hp2 = new Svf(Rate, 280, 0.7);
		var lp2 = new Svf(Rate, 4800, 0.7);
		for (var k = 0; k < o.Length; k++)
		{
			o.L[k] = (float)lp.Lp(hp.Hp(o.L[k]));
			o.R[k] = (float)lp2.Lp(hp2.Hp(o.R[k]));
		}
		var echo = new PingPong(Rate, 0.11 + variant * 0.01, 0.35, 400, 3500);
		var wet = FxRun.Once(o, echo);
		o.Mix(wet, 0.35);
		return Small(o, 0.7, 0.18, 0.3).Trim(Rate).Level(-14);
	}

	/** The floor goes on alert: a low hit, then a two-tone klaxon, twice. */
	static Track Alert()
	{
		var t0 = new Track((int)(1.6 * Rate));
		var bp = new Svf(Rate, 1300, 1.1);
		var lp = new Svf(Rate, 4000, 0.7);
		double ph = 0, sp = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var seg = (int)(t / 0.19);
			var inSeg = t - seg * 0.19;
			var on = seg < 4;
			var hz = seg % 2 == 0 ? 740.0 : 554.0;
			ph += hz / Rate;
			var env = on ? Math.Min(1, Math.Min(inSeg / 0.006, (0.19 - inSeg) / 0.01)) : 0;
			var x = (2 * (ph % 1) - 1) * 0.5 + (ph % 1 < 0.5 ? 0.4 : -0.4);
			var tone = lp.Lp(bp.Bp(x) * 1.5 + x * 0.15) * env * 0.5;
			sp += (45 + 40 * Math.Exp(-t / 0.05)) / Rate;
			var hit = Dsp.Sin1(sp) * Math.Exp(-t / 0.25) * 0.6;
			t0.Add(k, Dsp.Tanh(tone * 1.5) + hit);
		}
		return Small(t0, 0.85, 0.4, 0.25).Trim(Rate).Level(-14);
	}

	/** Mesh purge: a digital sweep falls into a sub drop, stuttering left and right. */
	static Track Purge()
	{
		const double dur = 2.0;
		var t0 = new Track((int)(dur * Rate));
		var lp = new Svf(Rate);
		double ph = 0, sp = 0, held = 0;
		var hold = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var x = t / dur;
			var hz = 1200 * Math.Pow(80.0 / 1200, Math.Min(1, x / 0.8));
			ph += hz / Rate;
			if (hold-- <= 0)
			{
				held = ph % 1 < 0.5 ? 1 : -1;
				hold = (int)(1 + 20 * x);
			}
			if ((k & 15) == 0) lp.Set(5000 * (1 - 0.8 * x), 1.5);
			// A 16 Hz stutter and an 8 Hz left-right swap, with ~1 ms edges so they chop without clicking.
			var depth = Dsp.Smooth((x - 0.25) / 0.05) * Dsp.Smooth((0.7 - x) / 0.05);
			var gate = 1 - depth * 0.4 * (1 - Math.Clamp(Dsp.Sin1(16 * t) * 12, -1, 1));
			var env = Math.Min(1, t / 0.01) * Math.Min(1, (dur - t) / 0.3);
			var sweep = lp.Lp(held) * gate * env * 0.4;
			sp += (30 + 90 * Math.Max(0, 1 - x * 1.5)) / Rate;
			var sub = Dsp.Tanh(Dsp.Sin1(sp) * 2) * Dsp.Smooth(x / 0.3) * env * 0.5;
			var side = 0.775 + 0.225 * Math.Clamp(Dsp.Sin1(8 * t) * 12, -1, 1);
			t0.Add(k, sweep * side + sub, sweep * (1.55 - side) + sub);
		}
		return Small(t0, 0.8, 0.45, 0.3).Trim(Rate).Level(-12);
	}

	/** Cards: a low hit on D with its dark b6, a reverse breath into it. */
	static Track Card()
	{
		var t0 = new Track((int)(6.5 * Rate));
		double sp = 0;
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			sp += (36.7 + 25 * Math.Exp(-t / 0.15)) / Rate;
			t0.Add(k, Dsp.Tanh(Dsp.Sin1(sp) * 1.6) * Math.Exp(-t / 0.9) * Math.Min(1, t / 0.004) * 0.55);
		}
		var seed = 300UL;
		foreach (var (note, pan) in new[] { (50, 0.0), (57, -0.4), (62, 0.4), (65, -0.2), (70, 0.2) })
		{
			var rng = new Rng(seed++);
			Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() };
			var lp = new Svf(Rate);
			var hz = Dsp.Hz(note);
			var (gl, gr) = Dsp.Pan(pan);
			for (var k = 0; k < t0.Length; k++)
			{
				var t = T(k);
				if ((k & 15) == 0) lp.Set(250 + 1400 * Math.Exp(-t / 0.4), 1.1);
				var y = lp.Lp(a.Saw(hz * Dsp.Cents(-7) / Rate) + b.Saw(hz * Dsp.Cents(7) / Rate)) * Dsp.Perc(t, 0.02, 0.9) * 0.12;
				t0.Add(k, y * gl, y * gr);
			}
		}
		return Small(t0, 0.88, 0.4, 0.4).Trim(Rate).Level(-13);
	}

	static Track Ui()
	{
		var t0 = new Track((int)(0.08 * Rate));
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			t0.Add(k, Dsp.Sin1(1600 * t) * Math.Exp(-t / 0.012) * 0.6 + Dsp.Hash(k, 5) * Math.Exp(-t / 0.0006) * 0.3);
		}
		return t0.Fade(Rate, 0.0002, 0.005).Normalize(-10);
	}

	/** Thunder far off over the harbour: arrives a beat after the flash, rolls, never cracks. */
	static Track Thunder(ulong seed, int variant)
	{
		var rng = new Rng(seed);
		var delay = 0.6 + variant * 0.5;
		var dur = 5.0 + variant;
		var n = (int)((delay + dur) * Rate);
		var t0 = new Track(n);
		var brownL = 0.0;
		var brownR = 0.0;
		var lpL = new Svf(Rate, 420, 0.7);
		var lpR = new Svf(Rate, 450, 0.7);
		var hpL = new Svf(Rate, 32, 0.7);
		var hpR = new Svf(Rate, 32, 0.7);
		var crackLp = new Svf(Rate, 1400, 0.7);
		var rolls = Enumerable.Range(0, 5 + variant).Select(_ => (At: rng.Range(0, 2.2), Rise: rng.Range(0.05, 0.35), Decay: rng.Range(0.5, 1.6), Amp: rng.Range(0.4, 1.0))).ToArray();
		var start = (int)(delay * Rate);
		var env = 0.0;
		for (var k = 0; k < n - start; k++)
		{
			var t = T(k);
			brownL = brownL * 0.995 + Dsp.Hash(k, seed) * 0.1;
			brownR = brownR * 0.995 + Dsp.Hash(k, seed + 1) * 0.1;
			if ((k & 31) == 0)
			{
				env = 0;
				foreach (var r in rolls)
				{
					var u = t - r.At;
					if (u > 0) env += r.Amp * Math.Min(1, u / r.Rise) * Math.Exp(-u / r.Decay);
				}
			}
			var swirl = 0.7 + 0.3 * Math.Sin(Dsp.Tau * 0.7 * t + variant);
			var crack = crackLp.Lp(Dsp.Hash(k, seed + 2)) * Math.Exp(-t / 0.15) * Math.Min(1, t / 0.02) * 0.15;
			var fade = Math.Min(1, (dur - t) / 1.0);
			t0.Add(start + k, (hpL.Hp(lpL.Lp(brownL)) * env * swirl + crack) * fade, (hpR.Hp(lpR.Lp(brownR)) * env * (1.4 - swirl) + crack) * fade);
		}
		var verb = new Freeverb(Rate, 0.9, 0.7, predelay: 0.05, lowCut: 40, highCut: 2000);
		return FxRun.WithReverb(t0, verb, 0.35, 2.5, Rate).Trim(Rate).Level(-16);
	}

	/** Loudest 400 ms at `lufs`, peaks held under -2 dBFS (so even inter-sample peaks stay under -1). */
	static Track Level(this Track t, double lufs, double ceiling = 0.8)
	{
		t.ToMomentary(Rate, lufs);
		t.Ceiling(ceiling * 0.78, ceiling);
		return t;
	}

	static Track Small(Track dry, double room, double wet, double damp = 0.55) =>
		FxRun.WithReverb(dry, new Freeverb(Rate, room, damp, predelay: 0.012, lowCut: 200, highCut: 7000), wet, 0.4 + room * 1.2, Rate);

	// ------------------------------------------------------------------ the night outside

	/**
	 * The room tone under everything, as one seamless 30 s loop: the building's air handling (a
	 * low drone tuned to D, fan rush), rain on the atrium glass (a hiss, thousands of droplets, the
	 * odd heavier drop), and the city far below (a low traffic rumble).
	 */
	public static Clip Ambience()
	{
		const int r = AmbRate;
		var loop = (int)(AmbSeconds * r);
		var drops = new Track(loop, ring: true);
		var rng = new Rng(2203);
		// Droplets on glass: tiny high ticks, quieter through the pane.
		for (var d = 0; d < (int)(AmbSeconds * 140); d++)
		{
			var at = (int)(rng.Next() * loop);
			var hz = rng.Range(2500, 7000);
			var amp = Math.Exp(rng.Range(-4.2, -1.6)) * 0.5;
			var dec = rng.Range(0.0015, 0.005);
			var (gl, gr) = Dsp.Pan(rng.Bi());
			for (var k = 0; k < (int)(dec * 8 * r); k++)
			{
				var t = (double)k / r;
				var y = Dsp.Sin1(hz * t) * Math.Exp(-t / dec) * amp;
				drops.Add(at + k, y * gl, y * gr);
			}
		}
		// Heavier drops running down the pane: a small rising bubble.
		for (var d = 0; d < (int)(AmbSeconds * 1.6); d++)
		{
			var at = (int)(rng.Next() * loop);
			var hz = rng.Range(700, 1600);
			var amp = rng.Range(0.01, 0.035);
			var (gl, gr) = Dsp.Pan(rng.Bi() * 0.8);
			double ph = 0;
			for (var k = 0; k < (int)(0.09 * r); k++)
			{
				var t = (double)k / r;
				ph += hz * (1 + 4 * t) / r;
				var y = Dsp.Sin1(ph) * Math.Exp(-t / 0.012) * Math.Min(1, t / 0.001) * amp;
				drops.Add(at + k, y * gl, y * gr);
			}
		}
		var dropsF = drops;

		var o = new Track(loop);
		var glassL = new Svf(r, 3800, 0.6);
		var glassR = new Svf(r, 3800, 0.6);
		var rainL = new Svf(r, 2600, 0.45);
		var rainR = new Svf(r, 2900, 0.45);
		var rumbleL = new Svf(r, 38, 0.7);
		var rumbleR = new Svf(r, 38, 0.7);
		var fanL = new Svf(r, 500, 0.8);
		var fanR = new Svf(r, 520, 0.8);
		var cityL = new Svf(r, 110, 0.7);
		var cityR = new Svf(r, 120, 0.7);
		var preroll = r * 4;
		double bl = 0, br = 0;
		for (var i = -preroll; i < loop; i++)
		{
			var j = i < 0 ? i + loop : i;
			var t = (double)j / r;
			// Gusts: two slow cycles that both divide the loop.
			var gust = 0.75 + 0.15 * Dsp.Sin1(t / 10.0) + 0.1 * Dsp.Sin1((t / 6.0 + 0.2));
			var rl = rainL.Bp(Dsp.Hash(j, 501)) * 0.22 * gust;
			var rr = rainR.Bp(Dsp.Hash(j, 502)) * 0.22 * gust;
			var dl = glassL.Lp(dropsF.L[j] * gust) * 2.5;
			var dr = glassR.Lp(dropsF.R[j] * gust) * 2.5;
			var hum = (Dsp.Sin1(73.42 * t) * 0.5 + Dsp.Sin1(146.83 * t) * 0.18 + Dsp.Sin1(220.0 * t) * 0.06) * (0.85 + 0.15 * Dsp.Sin1(t / 15.0));
			var fl = fanL.Bp(Dsp.Hash(j, 503)) * 0.05;
			var fr = fanR.Bp(Dsp.Hash(j, 504)) * 0.05;
			bl = bl * 0.997 + Dsp.Hash(j, 505) * 0.04;
			br = br * 0.997 + Dsp.Hash(j, 506) * 0.04;
			var cl = rumbleL.Hp(cityL.Lp(bl)) * 0.12;
			var cr = rumbleR.Hp(cityR.Lp(br)) * 0.12;
			if (i < 0) continue;
			o.L[i] = (float)(rl + dl + hum * 0.024 + fl + cl);
			o.R[i] = (float)(rr + dr + hum * 0.024 + fr + cr);
		}
		o.ToIntegrated(r, AmbLufs);
		o.Ceiling(0.5, 0.6);
		return new Clip("ambience", o, r, loop);
	}

	const double AmbLufs = -28;

	/** The city far below, now and then: a siren crossing, a ship's horn in the harbour, the building's own chime. */
	public static Clip Distant(string name)
	{
		const int r = AmbRate;
		var t0 = new Track((int)(7 * r));
		var lp = new Svf(r, 1100, 0.7);
		switch (name)
		{
			case "siren":
				double ph = 0;
				for (var k = 0; k < (int)(6 * r); k++)
				{
					var t = (double)k / r;
					ph += (680 + 180 * Dsp.Sin1(0.55 * t)) * (1 - 0.03 * t / 6) / r;
					var env = Math.Sin(Math.PI * t / 6);
					t0.Add(k, lp.Lp(Dsp.Sin1(ph) + 0.3 * Dsp.Sin1(ph * 2)) * env * env * 0.3);
				}
				break;
			case "horn":
				for (var k = 0; k < (int)(2.2 * r); k++)
				{
					var t = (double)k / r;
					var env = Math.Min(1, Math.Min(t / 0.15, (2.2 - t) / 0.6));
					var x = 2 * (110 * t % 1) - 1 + 2 * (138.6 * t % 1) - 1;
					t0.Add(k, lp.Lp(x) * env * 0.25);
				}
				break;
			case "chime":
				foreach (var (hz, at) in new[] { (880.0, 0.0), (698.5, 0.35), (587.3, 0.7) })
				{
					var s = (int)(at * r);
					for (var k = 0; k < (int)(2.6 * r); k++)
					{
						var t = (double)k / r;
						t0.Add(s + k, Dsp.Sin1(hz * t) * Dsp.Perc(t, 0.004, 0.35) * 0.25);
					}
				}
				break;
		}
		var verb = new Freeverb(r, 0.92, 0.7, predelay: 0.08, lowCut: 150, highCut: 2500);
		return new Clip(name, FxRun.WithReverb(t0, verb, 0.9, 3, r).Trim(r).ToMomentary(r, -34), r);
	}

	public static IEnumerable<Clip> All() =>
		Sounds.SelectMany(s => Enumerable.Range(0, s.Variants).Select(v => Render(s.Name, v)));
}
