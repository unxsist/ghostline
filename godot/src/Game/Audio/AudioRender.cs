using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Ghostline.Game.Audio;

/**
 * Renders the whole audio set: what the game does at start (stems and stingers in parallel), and,
 * for checks without ears, everything written to WAV files with mixes of each music state and the
 * loop seams, plus a seam report (`--render-audio <dir>`).
 */
public static class AudioRender
{
	public static Clip[] Stems() => Score.Stems.AsParallel().AsOrdered().Select(Score.RenderStem).ToArray();

	public static Clip[] Stingers() => Score.Stingers.AsParallel().AsOrdered().Select(Score.RenderStinger).ToArray();

	public static void WriteAll(string dir, Action<string> log)
	{
		foreach (var sub in new[] { "stems", "mix", "seam", "stingers", "sfx", "ambience" })
			Directory.CreateDirectory(Path.Combine(dir, sub));
		var sw = Stopwatch.StartNew();
		Clip[] stems = [], stingers = [];
		Parallel.Invoke(() => stems = Stems(), () => stingers = Stingers());
		log($"[audio] score: {Score.Stems.Length} stems + {Score.Stingers.Length} stingers in {sw.ElapsedMilliseconds} ms");
		sw.Restart();
		var sfx = SfxBank.All().Append(SfxBank.Dtmf("0451")).ToArray();
		var amb = SfxBank.Ambience();
		var city = SfxBank.City.Select(SfxBank.Distant).ToArray();
		log($"[audio] sfx: {sfx.Length} sounds + ambience + {city.Length} city in {sw.ElapsedMilliseconds} ms");

		foreach (var c in stems) Wav.Write(Path.Combine(dir, "stems", c.Name + ".wav"), c.Track, c.Rate);
		foreach (var c in stingers) Wav.Write(Path.Combine(dir, "stingers", c.Name + ".wav"), c.Track, c.Rate);
		foreach (var c in sfx) Wav.Write(Path.Combine(dir, "sfx", c.Name + ".wav"), c.Track, c.Rate);
		Wav.Write(Path.Combine(dir, "ambience", "ambience.wav"), amb.Track, amb.Rate);
		foreach (var c in city) Wav.Write(Path.Combine(dir, "ambience", c.Name + ".wav"), c.Track, c.Rate);

		// The states, at the gains Music uses (0 dB per audible stem).
		Track Mix(params string[] names)
		{
			var m = new Track(Score.Loop);
			foreach (var c in stems.Where(c => names.Contains(c.Name))) m.Mix(c.Track, 1);
			return m;
		}
		Wav.Write(Path.Combine(dir, "mix", "calm.wav"), Mix("bed"), Score.Rate);
		Wav.Write(Path.Combine(dir, "mix", "uneasy.wav"), Mix("bed", "pulse"), Score.Rate);
		Wav.Write(Path.Combine(dir, "mix", "alert.wav"), Mix("bed", "pulse", "tension"), Score.Rate);
		Wav.Write(Path.Combine(dir, "mix", "frozen.wav"), Mix("bed", "mesh"), Score.Rate);

		// Seams: the last 2 s then the first 2 s, as the player hears it come round.
		foreach (var c in stems.Append(amb))
		{
			var w = 2 * c.Rate;
			var s = new Track(2 * w);
			for (var i = 0; i < w; i++)
			{
				s.L[i] = c.Track.L[c.Track.Length - w + i];
				s.R[i] = c.Track.R[c.Track.Length - w + i];
				s.L[w + i] = c.Track.L[i];
				s.R[w + i] = c.Track.R[i];
			}
			Wav.Write(Path.Combine(dir, "seam", c.Name + ".wav"), s, c.Rate);
			log($"[seam] {c.Name,-8} {SeamReport(c.Track)}");
		}
	}

	/**
	 * How the step across the loop point compares with the steps everywhere else: the jump between
	 * the last and first sample against the 99.9th percentile of sample-to-sample steps (a click
	 * would stand far above it).
	 */
	public static string SeamReport(Track t)
	{
		var n = t.Length;
		var steps = new float[n - 1];
		for (var i = 1; i < n; i++) steps[i - 1] = Math.Max(Math.Abs(t.L[i] - t.L[i - 1]), Math.Abs(t.R[i] - t.R[i - 1]));
		var jump = Math.Max(Math.Abs(t.L[0] - t.L[n - 1]), Math.Abs(t.R[0] - t.R[n - 1]));
		Array.Sort(steps);
		var p999 = steps[(int)(steps.Length * 0.999)];
		var median = steps[steps.Length / 2];
		return $"jump {jump:0.00000}  median step {median:0.00000}  p99.9 step {p999:0.00000}  {(jump <= p999 ? "clean" : "CLICK?")}";
	}
}
