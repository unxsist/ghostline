using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Game;

/**
 * Every sound, synthesised at start (no recordings): oscillators, noise and envelopes rendered into
 * 16-bit WAV streams. A stopgap for the tracker-style score the plan calls for, but it means the
 * night has a hum, hops whoosh, and the gun is loud.
 */
public partial class Sfx : Node
{
	const int Rate = 22050;
	readonly Dictionary<string, AudioStreamWav> _sounds = [];
	readonly List<AudioStreamPlayer> _pool = [];
	AudioStreamPlayer _hum = null!;
	uint _noise = 0x1234567;

	public override void _Ready()
	{
		_sounds["hop"] = Render(0.45, (t, k) => Sweep(t, 180, 1400, 0.45) * Env(k, 0.02, 0.9) * 0.35 + Noise() * Env(k, 0.01, 0.4) * 0.12);
		_sounds["land"] = Render(0.25, (t, k) => Sin(t * 880 * (1 - k * 0.5)) * Env(k, 0.005, 1) * 0.25);
		_sounds["lockout"] = Render(0.5, (t, k) => Square(t * 70) * Env(k, 0.01, 1) * 0.25 + Square(t * 73) * 0.1 * Env(k, 0.01, 1));
		_sounds["struggle"] = Render(0.6, (t, k) => Sin(t * 110 + 6 * Sin(t * 9)) * Env(k, 0.02, 1) * 0.35);
		_sounds["shot"] = Render(0.9, (t, k) => (Noise() * Math.Exp(-k * 14) * 0.9 + Sin(t * 55) * Math.Exp(-k * 6) * 0.6) * 0.8);
		_sounds["step"] = Render(0.05, (t, k) => Noise() * Env(k, 0.002, 1) * 0.12);
		_sounds["door"] = Render(0.35, (t, k) => Noise() * Env(k, 0.05, 1) * 0.18 * (1 - k));
		_sounds["keypad"] = Render(0.32, (t, k) => Sin(t * (k < 0.25 ? 1200 : k < 0.5 ? 1500 : k < 0.75 ? 1350 : 1800)) * ((k * 4 % 1) < 0.7 ? 0.22 : 0));
		_sounds["denied"] = Render(0.3, (t, k) => Square(t * 220) * (k < 0.4 || k > 0.6 ? 0.12 : 0));
		_sounds["fact"] = Render(0.5, (t, k) => (Sin(t * 660) + Sin(t * 990) * 0.6) * Env(k, 0.01, 1) * 0.16);
		_sounds["ai"] = Render(0.7, (t, k) => Sin(t * (500 + 400 * Math.Round(Sin(t * 13) * 3) / 3)) * Env(k, 0.01, 1) * 0.12 * ((t * 30 % 1) < 0.6 ? 1 : 0.2));
		_sounds["alert"] = Render(0.8, (t, k) => Sin(t * (k < 0.5 ? 740 : 554)) * Env(k, 0.01, 1) * 0.2);
		_sounds["purge"] = Render(1.2, (t, k) => Square(t * (300 + 300 * Math.Abs(Sin(t * 3)))) * 0.14);
		_sounds["card"] = Render(1.6, (t, k) => (Sin(t * 110) + Sin(t * 164.8) * 0.7 + Sin(t * 220.5) * 0.4) * Env(k, 0.2, 1) * 0.22);
		_sounds["thunder"] = Render(3.5, (t, k) => (Noise() * 0.6 + Sin(t * 38) * 0.5) * Math.Exp(-k * 3.2) * (0.5 + 0.5 * Math.Abs(Sin(t * 2.3))) * 0.7);
		_sounds["ui"] = Render(0.06, (t, k) => Sin(t * 1800) * Env(k, 0.002, 1) * 0.12);

		foreach (var _ in new int[10])
		{
			var p = new AudioStreamPlayer();
			AddChild(p);
			_pool.Add(p);
		}
		// The arcology's hum: two detuned low tones and a slow wash of air, seamless when looped.
		var hum = Render(8.0, (t, k) => (Sin(t * 55) * 0.5 + Sin(t * 55.5) * 0.4 + Sin(t * 110.25) * 0.15) * (0.75 + 0.25 * Sin(t * 0.25)) * 0.16 + Noise() * 0.02);
		hum.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
		hum.LoopEnd = (int)(8.0 * Rate);
		_hum = new AudioStreamPlayer { Stream = hum, VolumeDb = -6 };
		AddChild(_hum);
		_hum.Play();
	}

	public void Play(string name, float db = 0, float pitch = 1)
	{
		if (!_sounds.TryGetValue(name, out var s)) return;
		foreach (var p in _pool)
		{
			if (p.Playing) continue;
			p.Stream = s;
			p.VolumeDb = db;
			p.PitchScale = pitch;
			p.Play();
			return;
		}
	}

	/** Duck the hum under cards and the footage. */
	public void Hum(bool on) => _hum.VolumeDb = on ? -6 : -20;

	AudioStreamWav Render(double seconds, Func<double, double, double> f)
	{
		var n = (int)(seconds * Rate);
		var data = new byte[n * 2];
		for (var i = 0; i < n; i++)
		{
			var t = (double)i / Rate;
			var v = Math.Clamp(f(t, (double)i / n), -1, 1);
			var s = (short)(v * 32000);
			data[2 * i] = (byte)s;
			data[2 * i + 1] = (byte)(s >> 8);
		}
		return new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false };
	}

	static double Sin(double cycles) => Math.Sin(cycles * Math.Tau);
	static double Square(double cycles) => cycles % 1 < 0.5 ? 1 : -1;
	static double Sweep(double t, double f0, double f1, double len) => Math.Sin(Math.Tau * (f0 * t + (f1 - f0) * t * t / (2 * len)));
	static double Env(double k, double attack, double sustainTo) => k < attack ? k / attack : Math.Pow(1 - (k - attack) / (1 - attack), 2) * sustainTo + (1 - sustainTo) * 0;

	double Noise()
	{
		_noise ^= _noise << 13;
		_noise ^= _noise >> 17;
		_noise ^= _noise << 5;
		return (_noise / (double)uint.MaxValue) * 2 - 1;
	}
}
