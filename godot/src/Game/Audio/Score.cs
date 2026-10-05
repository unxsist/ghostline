using System;
using System.Collections.Generic;
using System.Linq;

namespace Ghostline.Game.Audio;

/**
 * "Floor 99", the night's score: D minor (Aeolian, with a Phrygian bII for when something is
 * wrong), 96 BPM, 32 bars of 4/4 (80 s), rendered at start into four looping stems that play in
 * sync and are mixed by the state of the floor:
 *
 *   bed      pads (detuned saws and a pulse, through a slowly moving resonant low-pass), a sub,
 *            air, and the theme (bars 9-16 and 25-32) on a hollow lead. Calm, and the title music.
 *   pulse    a 16th-note pluck arpeggio and a muted bassline. Uneasy.
 *   tension  a breakbeat (kick, snare, clap, hats, crash, risers, tom fill) and a dark reese bass. Alert.
 *   mesh     a high glass shimmer: bells, a sine choir, sparkle. While you aim a hop.
 *
 *   A   1-8    Dm9      Bbmaj9   Gm9        A7sus4 A7b9
 *   A'  9-16   Dm9      Bbmaj9   Ebmaj7#11  A7sus4 A7b9     (theme)
 *   B   17-24  Gm9      Bbmaj9   Cadd9      Ebmaj7#11 A7b9  (the filter opens)
 *   A'' 25-32  Dm9      Bbmaj9   Gm9        Ebmaj7#11 A7sus4 (theme, then round to bar 1)
 *
 * Seamless loops: notes are written into ring buffers, so whatever rings past the loop point lands
 * on the start; every continuous source (noise, LFOs) is a function of the position in the loop;
 * and every effect warms up on the end of the loop before it renders the start.
 */
public static class Score
{
	public const int Rate = 32000;
	public const double Bpm = 96;
	public const int Step = 5000;           // a 16th note: 32000 * 60 / 96 / 4, exactly
	public const int Bar = Step * 16;       // 2.5 s
	public const int Bars = 32;
	public const int Loop = Bar * Bars;     // 80 s
	public const double BarSeconds = (double)Bar / Rate;
	const int Preroll = Rate * 10;          // effect warm-up, so the seam is clean

	public static readonly string[] Stems = ["bed", "pulse", "tension", "mesh"];
	public static readonly string[] Stingers = ["death", "purge", "dawn", "footage", "hop"];

	/** A chord: sub root, a low pad note, four upper pad notes, five arpeggio notes (MIDI). */
	sealed record Chord(int Sub, int Low, int[] Pad, int[] Arp);

	static readonly Chord Dm9 = new(38, 50, [57, 60, 64, 65], [62, 65, 69, 72, 76]);
	static readonly Chord Bb9 = new(34, 46, [57, 60, 62, 65], [58, 62, 65, 69, 72]);
	static readonly Chord Gm9 = new(31, 43, [57, 58, 62, 65], [62, 65, 67, 70, 74]);
	static readonly Chord A7s = new(33, 45, [55, 57, 62, 64], [62, 64, 67, 69, 74]);
	static readonly Chord A7b9 = new(33, 45, [55, 58, 61, 64], [61, 64, 67, 70, 73]);
	static readonly Chord Eb = new(39, 51, [55, 58, 62, 69], [62, 67, 69, 70, 74]);
	static readonly Chord C9 = new(36, 48, [55, 60, 62, 64], [60, 62, 64, 67, 72]);

	static readonly Chord[] Form =
	[
		Dm9, Dm9, Bb9, Bb9, Gm9, Gm9, A7s, A7b9,
		Dm9, Dm9, Bb9, Bb9, Eb, Eb, A7s, A7b9,
		Gm9, Gm9, Bb9, Bb9, C9, C9, Eb, A7b9,
		Dm9, Dm9, Bb9, Bb9, Gm9, Gm9, Eb, A7s,
	];

	/** The theme: (bar, beat, beats, MIDI). Bars count from 0. */
	static readonly (int Bar, double Beat, double Len, int Note)[] Theme =
	[
		(8, 0, 2, 74), (8, 2, 1, 69), (8, 3, 1, 70), (9, 0, 4, 69),
		(10, 0, 2, 77), (10, 2, 1, 76), (10, 3, 1, 74), (11, 0, 4, 72),
		(12, 0, 2, 74), (12, 2, 1, 70), (12, 3, 1, 67), (13, 0, 4, 69),
		(14, 0, 2, 67), (14, 2, 2, 69), (15, 0, 2, 70), (15, 2, 1.5, 73),
		(24, 0, 2, 74), (24, 2, 1, 69), (24, 3, 1, 70), (25, 0, 4, 69),
		(26, 0, 2, 77), (26, 2, 1, 79), (26, 3, 1, 77), (27, 0, 4, 76),
		(28, 0, 2, 74), (28, 2, 1, 72), (28, 3, 1, 70), (29, 0, 4, 69),
		(30, 0, 2, 70), (30, 2, 2, 69), (31, 0, 2, 67), (31, 2, 2, 69),
	];

	static Chord ChordAt(int bar) => Form[(bar % Bars + Bars) % Bars];
	static int Section(int bar) => (bar % Bars + Bars) % Bars / 8;
	static int At(int bar, double step) => bar * Bar + (int)Math.Round(step * Step);
	static double T(int i) => (double)i / Rate;

	// ------------------------------------------------------------------ rendering

	public static Clip RenderStem(string name) => name switch
	{
		"bed" => new Clip("bed", Bed(), Rate, Loop),
		"pulse" => new Clip("pulse", Pulse(), Rate, Loop),
		"tension" => new Clip("tension", Tension(), Rate, Loop),
		"mesh" => new Clip("mesh", Mesh(), Rate, Loop),
		_ => throw new ArgumentException($"no stem {name}"),
	};

	public static Clip RenderStinger(string name) => new(name, name switch
	{
		"death" => StingDeath(),
		"purge" => StingPurge(),
		"dawn" => StingDawn(),
		"footage" => StingFootage(),
		"hop" => StingHop(),
		_ => throw new ArgumentException($"no stinger {name}"),
	}, Rate);

	/** Runs of consecutive bars where `has` holds, wrapping round the loop: (first bar, bars). */
	static List<(int Start, int Len)> Runs(Func<int, bool> has)
	{
		var runs = new List<(int, int)>();
		var gap = Enumerable.Range(0, Bars).FirstOrDefault(b => !has(b), -1);
		if (gap < 0)
		{
			runs.Add((0, Bars));
			return runs;
		}
		for (var k = 1; k <= Bars; k++)
		{
			var b = (gap + k) % Bars;
			if (!has(b) || has(b - 1 < 0 ? Bars - 1 : b - 1)) continue;
			var len = 0;
			while (len < Bars && has((b + len) % Bars)) len++;
			runs.Add((b, len));
		}
		return runs;
	}

	// ------------------------------------------------------------------ bed

	/** The pad filter: a slow 8-bar breath, and an arc that opens towards section B. */
	static double PadCutoff(double t)
	{
		var breath = Dsp.Sin1(t / 20.0);
		var arc = 0.5 - 0.5 * Math.Cos(Dsp.Tau * (t - 10) / 80.0);
		return 760 * Math.Pow(2, 0.5 * breath + 1.25 * arc);
	}

	static Track Bed()
	{
		var pads = new Track(Loop, ring: true);
		var seed = 100UL;
		var notes = Form.SelectMany(c => c.Pad.Append(c.Low)).Distinct().ToArray();
		foreach (var note in notes)
			foreach (var (start, len) in Runs(b => ChordAt(b).Pad.Contains(note) || ChordAt(b).Low == note))
			{
				var low = note < 52;
				var pan = low ? 0 : ((note * 7) % 11 / 10.0 - 0.5) * 0.7;
				PadNote(pads, start * Bar, len * Bar, note, low ? 0.55 : 0.42, pan, seed++, low);
			}
		var padF = pads;

		var lead = new Track(Loop, ring: true);
		foreach (var (bar, beat, beats, note) in Theme)
			LeadNote(lead, At(bar, beat * 4), (int)(beats * 4 * Step), note, 0.9, seed++);
		var leadF = lead;

		var sub = new Track(Loop, ring: true);
		foreach (var root in Form.Select(c => c.Sub).Distinct())
			foreach (var (start, len) in Runs(b => ChordAt(b).Sub == root))
				SubNote(sub, start * Bar, len * Bar, root, 0.36);
		var subF = sub;

		// Sheen: the top two pad notes an octave up, soft and mostly heard through the reverb.
		var sheen = new Track(Loop, ring: true);
		static int[] Top(Chord c) => c.Pad.OrderBy(x => x).Skip(2).ToArray();
		foreach (var note in Form.SelectMany(Top).Distinct())
			foreach (var (start, len) in Runs(b => Top(ChordAt(b)).Contains(note)))
				SheenNote(sheen, start * Bar, len * Bar, note + 12, 0.11, seed++);
		var sheenF = sheen;

		var verb = new Freeverb(Rate, room: 0.9, damp: 0.45, predelay: 0.035, lowCut: 200, highCut: 5500);
		var echo = new PingPong(Rate, 3.0 * Step / Rate, 0.42, 300, 3000);
		var lpL = new Svf(Rate);
		var lpR = new Svf(Rate);
		var hpL = new Svf(Rate, 110, 0.6);
		var hpR = new Svf(Rate, 110, 0.6);
		var windL = new Svf(Rate, 600, 1.2);
		var windR = new Svf(Rate, 600, 1.2);
		var airL = new Svf(Rate, 5200, 0.5);
		var airR = new Svf(Rate, 5200, 0.5);
		var shL = new Svf(Rate, 3200, 0.7);
		var shR = new Svf(Rate, 3200, 0.7);
		var o = new Track(Loop);
		for (var i = -Preroll; i < Loop; i++)
		{
			var j = i < 0 ? i + Loop : i;
			var t = T(j);
			if ((j & 31) == 0)
			{
				var fc = PadCutoff(t);
				lpL.Set(fc, 2.2);
				lpR.Set(fc, 2.2);
				var wf = 550 * Math.Pow(2, 0.9 * Dsp.Sin1(t / 40.0));
				windL.Set(wf, 1.4);
				windR.Set(wf * 1.13, 1.4);
			}
			var pl = hpL.Hp(lpL.Lp(padF.L[j]));
			var pr = hpR.Hp(lpR.Lp(padF.R[j]));
			// Wind and air: periodic noise, so it loops; a slow swell every 20 s.
			var gust = 0.6 + 0.4 * Dsp.Sin1((t / 20.0 + 0.3));
			var wl = windL.Bp(Dsp.Hash(j, 11)) * 0.022 * gust;
			var wr = windR.Bp(Dsp.Hash(j, 12)) * 0.022 * gust;
			var al = airL.Bp(Dsp.Hash(j, 13)) * 0.014 * (1.4 - gust);
			var ar = airR.Bp(Dsp.Hash(j, 14)) * 0.014 * (1.4 - gust);
			double ll = leadF.L[j], lr = leadF.R[j];
			var sl = shL.Lp(sheenF.L[j]);
			var sr = shR.Lp(sheenF.R[j]);

			double el = ll * 0.45 + pl * 0.06 + sl * 0.2, er = lr * 0.45 + pr * 0.06 + sr * 0.2;
			echo.Run(j, ref el, ref er);
			double vl = pl * 0.5 + ll * 0.55 + el * 0.5 + wl * 0.6 + sl * 0.9, vr = pr * 0.5 + lr * 0.55 + er * 0.5 + wr * 0.6 + sr * 0.9;
			verb.Run(j, ref vl, ref vr);
			if (i < 0) continue;
			o.L[i] = (float)(pl + ll * 0.75 + el * 0.55 + vl * 0.8 + subF.L[j] + wl + al + sl * 0.5);
			o.R[i] = (float)(pr + lr * 0.75 + er * 0.55 + vr * 0.8 + subF.R[j] + wr + ar + sr * 0.5);
		}
		return Finish(o, BedLufs);
	}

	static void PadNote(Track dst, int start, int len, double midi, double vel, double pan, ulong seed, bool low)
	{
		var rng = new Rng(seed);
		var hz = Dsp.Hz(midi);
		const double att = 1.5, rel = 0.85;
		var n = len + (int)(Dsp.Tail(rel) * Rate);
		var lenS = T(len);
		Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() }, c = new() { Phase = rng.Next() };
		var da = hz * Dsp.Cents(-8) / Rate;
		var db = hz * Dsp.Cents(8) / Rate;
		var dc = hz * Dsp.Cents(rng.Range(-3, 3)) / Rate;
		var pwRate = rng.Range(0.09, 0.2);
		var pwPh = rng.Next();
		var trRate = rng.Range(0.05, 0.11);
		var trPh = rng.Next();
		var (gl, gr) = Dsp.Pan(pan);
		double g = 0, pw = 0.5;
		for (var k = 0; k < n; k++)
		{
			if ((k & 31) == 0)
			{
				var t = T(k);
				g = Dsp.Adsr(t, lenS, att, 1, 1, rel) * vel * (1 + 0.14 * Dsp.Sin1((trRate * t + trPh)));
				pw = 0.5 + 0.36 * Dsp.Sin1((pwRate * t + pwPh));
			}
			var sa = a.Saw(da);
			var sb = b.Saw(db);
			var sc = low ? 0 : c.Pulse(dc, pw) * 0.55;
			dst.Add(start + k, (sa * 0.8 + sc) * g * gl, (sb * 0.8 + sc) * g * gr);
		}
	}

	static void SheenNote(Track dst, int start, int len, double midi, double vel, ulong seed)
	{
		var rng = new Rng(seed);
		var hz = Dsp.Hz(midi);
		const double rel = 1.0;
		var n = len + (int)(Dsp.Tail(rel) * Rate);
		var lenS = T(len);
		Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() }, c = new() { Phase = rng.Next() };
		var trRate = rng.Range(0.07, 0.15);
		var trPh = rng.Next();
		double g = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 31) == 0)
			{
				var t = T(k);
				g = Dsp.Adsr(t, lenS, 2.2, 1, 1, rel) * vel * (0.75 + 0.25 * Dsp.Sin1((trRate * t + trPh)));
			}
			var s = c.Saw(hz / Rate) * 0.2;
			dst.Add(start + k, (a.Tri(hz * Dsp.Cents(-5) / Rate) + s) * g, (b.Tri(hz * Dsp.Cents(5) / Rate) + s) * g);
		}
	}

	static void SubNote(Track dst, int start, int len, double midi, double vel)
	{
		var hz = Dsp.Hz(midi);
		const double rel = 0.3;
		var n = len + (int)(Dsp.Tail(rel) * Rate);
		var lenS = T(len);
		var o = new Osc();
		var dt = hz / Rate;
		double env = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 15) == 0) env = Dsp.Adsr(T(k), lenS, 0.25, 1, 1, rel) * vel;
			var s = o.Sine(dt);
			// A touch of second harmonic so small speakers hear where the bass is.
			var y = Dsp.Sat(s * 1.4, 1.2) * env + Dsp.Sin1(o.Phase * 2) * 0.08 * env;
			dst.Add(start + k, y);
		}
	}

	static void LeadNote(Track dst, int start, int len, double midi, double vel, ulong seed)
	{
		var rng = new Rng(seed);
		var hz = Dsp.Hz(midi);
		const double rel = 0.22;
		var n = len + (int)(Dsp.Tail(rel) * Rate);
		var lenS = T(len);
		Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() }, c = new();
		var lp = new Svf(Rate, 1600, 0.8);
		var (gl, gr) = Dsp.Pan(-0.15);
		double env = 0, vib = 1;
		for (var k = 0; k < n; k++)
		{
			if ((k & 15) == 0)
			{
				var t = T(k);
				env = Dsp.Adsr(t, lenS, 0.07, 0.5, 0.72, rel) * vel;
				var depth = Dsp.Smooth((t - 0.3) / 0.6) * 16;
				vib = Dsp.Cents(depth * Dsp.Sin1(5.1 * t));
				lp.Set(1300 + 1700 * env / vel, 1.0);
			}
			var dt = hz * vib / Rate;
			var x = a.Pulse(dt, 0.5) * 0.6 + b.Saw(dt * Dsp.Cents(6)) * 0.25 + c.Sine(dt * 0.5) * 0.35;
			var y = lp.Lp(x) * env;
			dst.Add(start + k, y * gl, y * gr);
		}
	}

	// ------------------------------------------------------------------ pulse

	static readonly int[] ArpOrder = [0, 2, 4, 3, 1, 2];
	static readonly int[] Accents = [0, 3, 6, 8, 11, 14];

	static Track Pulse()
	{
		var arp = new Track(Loop, ring: true);
		var bass = new Track(Loop, ring: true);
		var rng = new Rng(7);
		for (var bar = 0; bar < Bars; bar++)
		{
			var c = ChordAt(bar);
			var sec = Section(bar);
			for (var s = 0; s < 16; s++)
			{
				var k = bar * 16 + s;
				var accent = Accents.Contains(s);
				var play = sec is 1 or 2 || s % 2 == 0 || accent;
				if (!play) continue;
				var t = T(At(bar, s));
				var bright = 0.4 + 0.3 * (0.5 - 0.5 * Math.Cos(Dsp.Tau * (t - 5) / 40.0)) + (accent ? 0.15 : 0);
				var note = c.Arp[ArpOrder[k % ArpOrder.Length]];
				var vel = (accent ? 0.95 : 0.6) * rng.Range(0.9, 1.0);
				Pluck(arp, At(bar, s), note, vel, bright, s % 2 == 0 ? -0.35 : 0.35);
				if (sec == 2 && accent) Pluck(arp, At(bar, s), note + 12, vel * 0.4, bright * 0.8, s % 4 == 0 ? 0.5 : -0.5);
			}
			// The muted bass: a 3-3-2 figure, with a semitone-above approach into each new root.
			var next = ChordAt(bar + 1);
			var root = c.Sub + 12;
			(int Step, int Off)[] figure = [(0, 0), (3, 0), (6, 12), (8, 0), (11, 0), (14, 12)];
			foreach (var (s, off) in figure)
			{
				var note = root + off;
				if (s == 14 && next.Sub != c.Sub) note = next.Sub + 12 + 1;
				MutedBass(bass, At(bar, s), s == 0 ? 2 : 1, note, s is 0 or 8 ? 1 : 0.75);
			}
		}
		var arpF = arp;
		var bassF = bass;

		var echo = new PingPong(Rate, 3.0 * Step / Rate, 0.48, 350, 3200);
		var verb = new Freeverb(Rate, room: 0.82, damp: 0.5, predelay: 0.02, lowCut: 250, highCut: 6000);
		var o = new Track(Loop);
		for (var i = -Preroll; i < Loop; i++)
		{
			var j = i < 0 ? i + Loop : i;
			double al = arpF.L[j], ar = arpF.R[j];
			double el = al * 0.5, er = ar * 0.5;
			echo.Run(j, ref el, ref er);
			double vl = al * 0.25 + el * 0.4, vr = ar * 0.25 + er * 0.4;
			verb.Run(j, ref vl, ref vr);
			if (i < 0) continue;
			o.L[i] = (float)(al + el * 0.7 + vl * 0.6 + bassF.L[j]);
			o.R[i] = (float)(ar + er * 0.7 + vr * 0.6 + bassF.R[j]);
		}
		return Finish(o, PulseLufs);
	}

	static void Pluck(Track dst, int start, double midi, double vel, double bright, double pan)
	{
		var hz = Dsp.Hz(midi);
		var n = (int)(1.2 * Rate);
		Osc a = new(), b = new() { Phase = 0.3 };
		var lp = new Svf(Rate);
		var (gl, gr) = Dsp.Pan(pan);
		var dt = hz / Rate;
		double env = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 7) == 0)
			{
				var t = T(k);
				env = Dsp.Perc(t, 0.002, 0.17) * vel;
				lp.Set(320 + bright * 4200 * Math.Exp(-t / 0.07), 2.4);
			}
			var x = a.Saw(dt) * 0.6 + b.Pulse(dt * 1.002, 0.3) * 0.4;
			var y = lp.Lp(x) * env;
			dst.Add(start + k, y * gl, y * gr);
		}
	}

	static void MutedBass(Track dst, int start, int steps, double midi, double vel)
	{
		var hz = Dsp.Hz(midi);
		var lenS = steps * T(Step) * 0.8;
		var n = (int)((lenS + 0.4) * Rate);
		Osc a = new(), b = new();
		var lp = new Svf(Rate);
		var dt = hz / Rate;
		double env = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 7) == 0)
			{
				var t = T(k);
				env = Dsp.Adsr(t, lenS, 0.003, 0.09, 0.35, 0.04) * vel;
				lp.Set(160 + 700 * Math.Exp(-t / 0.05) * vel, 1.3);
			}
			var x = a.Saw(dt) * 0.6 + b.Pulse(dt * 0.5, 0.5) * 0.5;
			var y = Dsp.Sat(lp.Lp(x) * 1.5, 1.5) * env;
			dst.Add(start + k, y);
		}
	}

	// ------------------------------------------------------------------ tension

	static Track Tension()
	{
		var kit = new Track(Loop, ring: true);
		var room = new Track(Loop, ring: true);
		var bass = new Track(Loop, ring: true);
		var rng = new Rng(31);
		for (var bar = 0; bar < Bars; bar++)
		{
			var sec = Section(bar);
			var odd = bar % 2 == 1;
			var fill = bar % 8 == 7;
			double H(double v) => v * rng.Range(0.85, 1.0);
			int[] kicks = sec == 0 ? [0, 10] : odd ? [0, 2, 10] : [0, 2, 10, 11];
			foreach (var s in kicks) Kick(kit, At(bar, s), s == 0 ? 1 : s == 10 ? 0.9 : 0.7);
			if (fill)
			{
				Snare(kit, room, At(bar, 4), 1, false);
				var last = bar == Bars - 1;
				if (last)
				{
					Tom(kit, room, At(bar, 8), 0.9, 110);
					Tom(kit, room, At(bar, 10), 0.9, 92);
					Tom(kit, room, At(bar, 12), 0.95, 76);
					Tom(kit, room, At(bar, 13), 0.8, 76);
					Snare(kit, room, At(bar, 14), 0.9, false);
					Snare(kit, room, At(bar, 15), 1.0, false);
				}
				else
					foreach (var (s, v) in new[] { (12, 0.55), (13, 0.65), (14, 0.8), (15, 0.95) })
						Snare(kit, room, At(bar, s), v, false);
			}
			else
			{
				Snare(kit, room, At(bar, 4), 1, sec == 2);
				Snare(kit, room, At(bar, 12), 1, sec == 2);
				if (sec > 0)
				{
					Snare(kit, room, At(bar, 7), H(0.22), false);
					Snare(kit, room, At(bar, 9), H(0.28), false);
					Snare(kit, room, At(bar, odd ? 14 : 15), H(0.3), false);
				}
			}
			for (var s = 0; s < 16; s += 2)
			{
				if (odd && s == 6)
				{
					Hat(kit, At(bar, s), 0.55, 0.16, 0.25, (ulong)(bar * 16 + s));
					continue;
				}
				Hat(kit, At(bar, s), H(s % 4 == 0 ? 0.75 : 0.5), 0.022, 0.25, (ulong)(bar * 16 + s));
			}
			int[] ghosts = sec == 2 ? [1, 3, 5, 9, 11, 13, 15] : [3, 11, 15];
			foreach (var s in ghosts) Hat(kit, At(bar, s), H(0.25), 0.015, -0.2, (ulong)(bar * 16 + s + 999));
			if (bar is 0 or 16) Crash(kit, room, At(bar, 0), 0.8);
			if (bar is 15 or 31) Riser(kit, At(bar, 0), Bar, 0.5);

			// The dark bass, locked to the kick, with a b2 pull at the end of the bar.
			var c = ChordAt(bar);
			(int Step, int Len, int Off)[] line = [(0, 2, 0), (2, 3, 0), (6, 1, 12), (10, 1, 0), (11, 2, 0), (14, 2, 1)];
			foreach (var (s, len, off) in line)
				Reese(bass, At(bar, s), len, c.Sub + off, s is 0 or 10 ? 1 : 0.8, sec == 2 ? 1 : 0.6);
		}
		var kitF = kit;
		var roomF = room;
		var bassF = bass;

		var verb = new Freeverb(Rate, room: 0.6, damp: 0.55, predelay: 0.012, lowCut: 300, highCut: 7000);
		var o = new Track(Loop);
		for (var i = -Preroll; i < Loop; i++)
		{
			var j = i < 0 ? i + Loop : i;
			double vl = roomF.L[j], vr = roomF.R[j];
			verb.Run(j, ref vl, ref vr);
			if (i < 0) continue;
			// Glue: the kit and bass lean into a soft saturator together.
			o.L[i] = (float)(Dsp.Sat(kitF.L[j] + bassF.L[j], 1.3) + vl * 0.5);
			o.R[i] = (float)(Dsp.Sat(kitF.R[j] + bassF.R[j], 1.3) + vr * 0.5);
		}
		return Finish(o, TensionLufs);
	}

	static void Kick(Track dst, int at, double vel)
	{
		var n = (int)(1.2 * Rate);
		var click = new Svf(Rate, 2800, 0.7);
		Decay e1 = new(0.028, Rate), e2 = new(0.13, Rate), e3 = new(0.17, Rate), e4 = new(0.004, Rate);
		double ph = 0;
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			ph += (51 + 120 * e1.Next() + 24 * e2.Next()) / Rate;
			var body = Dsp.Sin1(ph) * e3.Next() * Math.Min(1, t / 0.0015);
			var cl = click.Bp(Dsp.Hash(k, 77)) * e4.Next() * 0.5;
			dst.Add(at + k, Dsp.Tanh((body + cl) * 1.7) * vel * 0.85);
		}
	}

	static void Snare(Track dst, Track send, int at, double vel, bool clap)
	{
		var n = (int)(0.9 * Rate);
		var bp = new Svf(Rate, 2300, 0.6);
		var hp = new Svf(Rate, 800, 0.7);
		var cbp = new Svf(Rate, 1300, 1.4);
		double p1 = 0, p2 = 0;
		var seed = (ulong)at;
		Decay eb = new(0.01, Rate), et = new(0.045, Rate), en = new(0.06 + 0.06 * vel, Rate);
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			p1 += (180 + 30 * eb.Next()) / Rate;
			p2 += 330.0 / Rate;
			var tone = (Dsp.Sin1(p1) * 0.6 + Dsp.Sin1(p2) * 0.3) * et.Next();
			var w = Dsp.Hash(k, seed);
			var noise = hp.Hp(bp.Bp(w) * 1.6) * en.Next() * Math.Min(1, t / 0.0008);
			var y = (tone * 0.7 + noise) * vel;
			if (clap)
			{
				var e = 0.0;
				foreach (var o in new[] { 0.0, 0.009, 0.019 }) e += t >= o ? Math.Exp(-(t - o) / 0.005) : 0;
				e += t >= 0.026 ? Math.Exp(-(t - 0.026) / 0.09) * 0.7 : 0;
				y += cbp.Bp(Dsp.Hash(k, seed + 5)) * e * 0.9 * vel;
			}
			dst.Add(at + k, y * 0.75);
			send.Add(at + k, y * 0.6);
		}
	}

	static readonly double[] Metal = [205.3, 304.4, 369.6, 522.7, 540.0, 800.0];

	static void Hat(Track dst, int at, double vel, double decay, double pan, ulong seed)
	{
		var n = (int)((decay * 7 + 0.005) * Rate);
		var bp = new Svf(Rate, 9500, 1.1);
		var hp = new Svf(Rate, 6500, 0.7);
		var (gl, gr) = Dsp.Pan(pan);
		var ph = new double[Metal.Length];
		var env = new Decay(decay, Rate);
		for (var k = 0; k < n; k++)
		{
			var m = 0.0;
			for (var f = 0; f < Metal.Length; f++)
			{
				ph[f] += Metal[f] * 1.7 / Rate;
				if (ph[f] >= 1) ph[f] -= 1;
				m += ph[f] < 0.5 ? 1 : -1;
			}
			var x = m * 0.08 + Dsp.Hash(k, seed + 3) * 0.6;
			var y = hp.Hp(bp.Bp(x)) * env.Next() * Math.Min(1, T(k) / 0.0005) * vel * 2.4;
			dst.Add(at + k, y * gl, y * gr);
		}
	}

	static void Crash(Track dst, Track send, int at, double vel)
	{
		var n = (int)(5.2 * Rate);
		var bpL = new Svf(Rate, 6000, 0.8);
		var bpR = new Svf(Rate, 6300, 0.8);
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			var m = 0.0;
			foreach (var f in Metal) m += (f * 1.1 * t % 1) < 0.5 ? 1 : -1;
			var env = Math.Exp(-t / 0.75) * Math.Min(1, t / 0.002) * vel;
			var l = bpL.Bp(m * 0.07 + Dsp.Hash(k, 41) * 0.8) * env;
			var r = bpR.Bp(m * 0.07 + Dsp.Hash(k, 42) * 0.8) * env;
			dst.Add(at + k, l, r);
			send.Add(at + k, l * 0.4, r * 0.4);
		}
	}

	/** A reversed-cymbal swell that lands on the next downbeat. */
	static void Riser(Track dst, int at, int len, double vel)
	{
		var hpL = new Svf(Rate);
		var hpR = new Svf(Rate);
		for (var k = 0; k < len; k++)
		{
			var x = (double)k / len;
			if ((k & 31) == 0)
			{
				hpL.Set(400 * Math.Pow(20, x), 0.9);
				hpR.Set(420 * Math.Pow(20, x), 0.9);
			}
			var env = x * x * x * vel * Math.Min(1, (len - k) / (0.004 * Rate));
			dst.Add(at + k, hpL.Hp(Dsp.Hash(k, 51)) * env, hpR.Hp(Dsp.Hash(k, 52)) * env);
		}
	}

	static void Tom(Track dst, Track send, int at, double vel, double hz)
	{
		var n = (int)(1.6 * Rate);
		double ph = 0;
		var bp = new Svf(Rate, hz * 4, 1);
		for (var k = 0; k < n; k++)
		{
			var t = T(k);
			ph += hz * (1 + 0.5 * Math.Exp(-t / 0.04)) / Rate;
			var y = (Dsp.Sin1(ph) * Math.Exp(-t / 0.22) + bp.Bp(Dsp.Hash(k, (ulong)at)) * Math.Exp(-t / 0.03) * 0.4) * vel;
			dst.Add(at + k, y * 0.8);
			send.Add(at + k, y * 0.5);
		}
	}

	static void Reese(Track dst, int start, int steps, double midi, double vel, double open)
	{
		var hz = Dsp.Hz(midi);
		var lenS = steps * T(Step) * 0.9;
		var n = (int)((lenS + 0.3) * Rate);
		Osc a = new(), b = new() { Phase = 0.5 }, s = new();
		var lpL = new Svf(Rate);
		var lpR = new Svf(Rate);
		var da = hz * Dsp.Cents(-14) / Rate;
		var db = hz * Dsp.Cents(14) / Rate;
		double env = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 7) == 0)
			{
				var t = T(k);
				env = Dsp.Adsr(t, lenS, 0.004, 0.15, 0.7, 0.05) * vel;
				var fc = 150 + (350 + 700 * open) * Math.Exp(-t / 0.1);
				lpL.Set(fc, 1.6);
				lpR.Set(fc * 1.05, 1.6);
			}
			var sub = s.Sine(hz / Rate) * 0.5;
			var l = Dsp.Sat(lpL.Lp(a.Saw(da)) * 1.6 + sub, 1.8) * env;
			var r = Dsp.Sat(lpR.Lp(b.Saw(db)) * 1.6 + sub, 1.8) * env;
			dst.Add(start + k, l * 0.6, r * 0.6);
		}
	}

	// ------------------------------------------------------------------ mesh

	static Track Mesh()
	{
		var glass = new Track(Loop, ring: true);
		var rng = new Rng(4242);
		for (var bar = 0; bar < Bars; bar++)
		{
			var c = ChordAt(bar);
			for (var e = 0; e < 8; e++)
			{
				if (!rng.Chance(e % 2 == 0 ? 0.55 : 0.3)) continue;
				var note = c.Arp[rng.Int(c.Arp.Length)] + (rng.Chance(0.7) ? 24 : 12);
				Bell(glass, At(bar, e * 2), note, rng.Range(0.25, 0.55), rng.Range(-0.8, 0.8), 1.4);
			}
		}
		var seed = 900UL;
		foreach (var note in Form.SelectMany(c => c.Pad).Distinct())
			foreach (var (start, len) in Runs(b => ChordAt(b).Pad.Contains(note)))
				Choir(glass, start * Bar, len * Bar, note + 24, 0.07, seed++);
		// Sparkle: tiny high grains, like the mesh's own static.
		for (var g = 0; g < 80 * 6; g++)
		{
			var at = (int)(rng.Next() * Loop);
			var len = (int)(rng.Range(0.002, 0.009) * Rate);
			var (gl, gr) = Dsp.Pan(rng.Bi());
			var amp = rng.Range(0.02, 0.07);
			var hp = new Svf(Rate, 7000, 0.7);
			for (var k = 0; k < len; k++)
			{
				var w = Math.Sin(Math.PI * k / len);
				var y = hp.Hp(Dsp.Hash(k, (ulong)at)) * w * w * amp;
				glass.Add(at + k, y * gl, y * gr);
			}
		}
		var glassF = glass;
		var verb = new Freeverb(Rate, room: 0.94, damp: 0.25, predelay: 0.05, lowCut: 500, highCut: 9000);
		var echo = new PingPong(Rate, 3.0 * Step / Rate, 0.5, 600, 6000);
		var hpL = new Svf(Rate, 350, 0.7);
		var hpR = new Svf(Rate, 350, 0.7);
		var o = new Track(Loop);
		for (var i = -Preroll; i < Loop; i++)
		{
			var j = i < 0 ? i + Loop : i;
			double l = glassF.L[j], r = glassF.R[j];
			double el = l * 0.5, er = r * 0.5;
			echo.Run(j, ref el, ref er);
			double vl = l + el, vr = r + er;
			verb.Run(j, ref vl, ref vr);
			if (i < 0) continue;
			o.L[i] = (float)hpL.Hp(l * 0.6 + el * 0.5 + vl * 1.1);
			o.R[i] = (float)hpR.Hp(r * 0.6 + er * 0.5 + vr * 1.1);
		}
		return Finish(o, MeshLufs);
	}

	/** An FM glass bell: a 1:3 ratio with a fast-falling index, plus a faint inharmonic partial. */
	static void Bell(Track dst, int start, double midi, double vel, double pan, double decay)
	{
		var hz = Dsp.Hz(midi);
		var n = (int)(Dsp.Tail(decay / 3) * Rate);
		Osc c = new(), m = new(), p = new();
		var (gl, gr) = Dsp.Pan(pan);
		Decay ei = new(0.12, Rate), ep = new(0.3, Rate), ea = new(decay / 3, Rate);
		for (var k = 0; k < n; k++)
		{
			var index = 1.3 * ei.Next() + 0.15;
			var mod = m.Sine(hz * 3 / Rate) * index;
			var y = (c.SinePm(hz / Rate, mod / Dsp.Tau) + p.Sine(hz * 4.17 / Rate) * 0.12 * ep.Next()) * ea.Next() * Math.Min(1, T(k) / 0.003) * vel;
			dst.Add(start + k, y * gl, y * gr);
		}
	}

	/** A slow sine pair, beating a few hertz apart. */
	static void Choir(Track dst, int start, int len, double midi, double vel, ulong seed)
	{
		var rng = new Rng(seed);
		var hz = Dsp.Hz(midi);
		var n = len + (int)(Dsp.Tail(0.7) * Rate);
		var lenS = T(len);
		Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() };
		var beat = rng.Range(1.5, 3.5);
		double g = 0;
		for (var k = 0; k < n; k++)
		{
			if ((k & 31) == 0) g = Dsp.Adsr(T(k), lenS, 2.2, 1, 1, 0.7) * vel;
			dst.Add(start + k, a.Sine((hz - beat / 2) / Rate) * g, b.Sine((hz + beat / 2) / Rate) * g);
		}
	}

	// ------------------------------------------------------------------ levels

	// Loudness of each stem on its own (integrated LUFS). The bed alone sits at -20; bed and pulse
	// come to about -18.5; the full alert mix to about -16.5; the mesh shimmer stays under the bed.
	const double BedLufs = -20;
	const double PulseLufs = -23.5;
	const double TensionLufs = -20.5;
	const double MeshLufs = -26;

	static Track Finish(Track t, double lufs)
	{
		var o = FxRun.Looped(t, new HighPass(Rate, 32), Rate);
		o.ToIntegrated(Rate, lufs);
		o.Ceiling(0.5, 0.63);
		return o;
	}

	static Track Sting(Track t, double lufs)
	{
		t.ToMomentary(Rate, lufs);
		t.Ceiling(0.62, 0.8);
		return t;
	}

	// ------------------------------------------------------------------ stingers

	static Track Room(Track dry, double room, double damp, double wet, double tail) =>
		FxRun.WithReverb(dry, new Freeverb(Rate, room, damp, predelay: 0.03, lowCut: 160, highCut: 6000), wet, tail, Rate);

	/** 22:03: a low hit, a saw cluster on D with its b6 that closes like a door, and the mesh catching her. */
	static Track StingDeath()
	{
		var t0 = new Track((int)(10 * Rate));
		double ph = 0;
		for (var k = 0; k < (int)(6.5 * Rate); k++)
		{
			var t = T(k);
			ph += (28 + 40 * Math.Exp(-t / 0.25)) / Rate;
			t0.Add(k, Dsp.Tanh(Dsp.Sin1(ph) * 1.8) * Math.Exp(-t / 0.9) * Math.Min(1, t / 0.002) * 0.7);
		}
		var seed = 1UL;
		foreach (var (note, pan) in new[] { (38, 0.0), (45, -0.3), (50, 0.3), (53, -0.5), (58, 0.5) })
		{
			var rng = new Rng(seed++);
			Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() };
			var lp = new Svf(Rate);
			var hz = Dsp.Hz(note);
			var (gl, gr) = Dsp.Pan(pan);
			for (var k = 0; k < (int)(9.5 * Rate); k++)
			{
				var t = T(k);
				if ((k & 15) == 0) lp.Set(180 + 2200 * Math.Exp(-t / 0.5), 1.4);
				var env = Dsp.Perc(t, 0.04, 1.4) * 0.22;
				var x = a.Saw(hz * Dsp.Cents(-10) / Rate) + b.Saw(hz * Dsp.Cents(10) / Rate);
				var y = lp.Lp(x) * env;
				t0.Add(k, y * gl, y * gr);
			}
		}
		foreach (var (note, at) in new[] { (86, 2.2), (81, 2.6), (89, 3.1), (74, 3.7) })
			Bell(t0, (int)(at * Rate), note, 0.18, (note % 3 - 1) * 0.6, 2.5);
		// It answers the gunshot rather than landing on it: 150 ms late.
		var late = new Track(t0.Length + (int)(0.15 * Rate));
		late.Mix(t0, 1, (int)(0.15 * Rate));
		return Sting(Room(late, 0.88, 0.4, 0.45, 3).Trim(Rate), -13);
	}

	/** The sweep: a dissonant cluster with accelerating tremolo, a riser, then a hit. */
	static Track StingPurge()
	{
		var t0 = new Track((int)(5.5 * Rate));
		const double hitAt = 2.4;
		var seed = 20UL;
		foreach (var note in new[] { 50, 51, 57, 58, 63 })
		{
			var rng = new Rng(seed++);
			Osc a = new() { Phase = rng.Next() };
			var lp = new Svf(Rate);
			var hz = Dsp.Hz(note);
			double trem = rng.Next();
			for (var k = 0; k < (int)(hitAt * Rate); k++)
			{
				var t = T(k);
				var x = t / hitAt;
				trem += (3 + 15 * x * x) / Rate;
				if ((k & 15) == 0) lp.Set(300 + 3000 * x * x, 1.5);
				var y = lp.Lp(a.Saw(hz / Rate)) * x * x * (0.6 + 0.4 * Dsp.Sin1(trem)) * 0.2 * Math.Min(1, (hitAt - t) / 0.01);
				t0.Add(k, y * (note % 2 == 0 ? 1 : 0.6), y * (note % 2 == 0 ? 0.6 : 1));
			}
		}
		Riser(t0, 0, (int)(hitAt * Rate), 0.35);
		var hit = (int)(hitAt * Rate);
		double ph = 0;
		var bp = new Svf(Rate, 1200, 0.8);
		for (var k = 0; k < (int)(3 * Rate); k++)
		{
			var t = T(k);
			ph += (40 + 90 * Math.Exp(-t / 0.05)) / Rate;
			var y = Dsp.Tanh(Dsp.Sin1(ph) * 2) * Math.Exp(-t / 0.35) * 0.7 + bp.Bp(Dsp.Hash(k, 9)) * Math.Exp(-t / 0.08) * 0.6;
			t0.Add(hit + k, y);
		}
		return Sting(Room(t0, 0.85, 0.45, 0.4, 2.5).Trim(Rate), -14);
	}

	/** 05:00, first light: Bbmaj7#11 opening into D major, bells climbing. */
	static Track StingDawn()
	{
		var t0 = new Track((int)(9 * Rate));
		var seed = 40UL;
		void Swell(int[] notes, double at, double len, double vel)
		{
			foreach (var note in notes)
			{
				var rng = new Rng(seed++);
				Osc a = new() { Phase = rng.Next() }, b = new() { Phase = rng.Next() };
				var lp = new Svf(Rate, 1400, 0.9);
				var hz = Dsp.Hz(note);
				var (gl, gr) = Dsp.Pan(rng.Range(-0.6, 0.6));
				var start = (int)(at * Rate);
				for (var k = 0; k < (int)((len + 3) * Rate); k++)
				{
					var env = Dsp.Adsr(T(k), len, len * 0.5, 1, 1, 0.6) * vel;
					var x = a.Saw(hz * Dsp.Cents(-6) / Rate) * 0.5 + b.Tri(hz * Dsp.Cents(6) / Rate);
					var y = lp.Lp(x) * env;
					t0.Add(start + k, y * gl, y * gr);
				}
			}
		}
		Swell([46, 57, 62, 64, 65], 0, 2.6, 0.12);
		Swell([38, 50, 57, 62, 66, 69, 76], 2.3, 3.5, 0.11);
		foreach (var (note, at) in new[] { (74, 2.5), (78, 2.85), (81, 3.2), (88, 3.55), (86, 4.4), (90, 5.2) })
			Bell(t0, (int)(at * Rate), note, 0.22, (note % 5 - 2) * 0.3, 3);
		return Sting(Room(t0, 0.92, 0.3, 0.5, 4).Trim(Rate), -15);
	}

	/** The CCTV archive: a tape transport clunks in and spins up to speed under the hiss. */
	static Track StingFootage()
	{
		var t0 = new Track((int)(3 * Rate));
		double ph = 0;
		var hiss = new Svf(Rate, 5000, 0.6);
		for (var k = 0; k < t0.Length; k++)
		{
			var t = T(k);
			var speed = 0.15 + 0.85 * Dsp.Smooth(t / 0.7);
			var wow = 1 + 0.01 * Dsp.Sin1(0.9 * t);
			ph += 55 * speed * wow / Rate;
			var hum = (Dsp.Sin1(ph) + 0.5 * Dsp.Sin1(ph * 2) + 0.25 * Dsp.Sin1(ph * 3)) * 0.18;
			var fade = Math.Min(1, (3 - t) / 0.8);
			var y = hum * Dsp.Smooth(t / 0.15) * fade + hiss.Bp(Dsp.Hash(k, 61)) * 0.05 * fade;
			var clunk = t < 0.3 ? Dsp.Sin1(70 * t) * Math.Exp(-t / 0.03) * 0.6 + Dsp.Hash(k, 62) * Math.Exp(-t / 0.004) * 0.4 : 0;
			t0.Add(k, y + clunk);
		}
		return Sting(Room(t0, 0.5, 0.6, 0.15, 0.8).Trim(Rate), -20);
	}

	/** A hop: a soft glass dyad on D with a falling sub, in key with whatever is playing. */
	static Track StingHop()
	{
		var t0 = new Track((int)(2 * Rate));
		Bell(t0, 0, 86, 0.3, -0.4, 1.6);
		Bell(t0, (int)(0.07 * Rate), 81, 0.25, 0.4, 1.6);
		double ph = 0;
		for (var k = 0; k < (int)(0.9 * Rate); k++)
		{
			var t = T(k);
			ph += (73.4 * (1 + Math.Exp(-t / 0.05))) / Rate;
			t0.Add(k, Dsp.Sin1(ph) * Math.Exp(-t / 0.12) * Math.Min(1, t / 0.003) * 0.35);
		}
		return Sting(Room(t0, 0.9, 0.3, 0.45, 2).Trim(Rate), -19);
	}
}
