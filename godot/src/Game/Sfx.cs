using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ghostline.Game.Audio;
using Godot;

namespace Ghostline.Game;

/**
 * Every sound effect and the room tone, synthesised at start on a background thread (recipes in
 * Audio/SfxBank.cs; nothing recorded). Most sounds have variants, picked so the same one never
 * plays twice running. `Play("keypad:7316")` plays that code's real DTMF tones.
 *
 * The room tone is one seamless loop: the building's air handling, rain on the atrium glass, the
 * city far below. Now and then the city surfaces (a siren, a ship's horn, the building's chime).
 * Sounds play on the Sfx bus, the room tone on Ambience (which Music muffles while time is frozen).
 */
public partial class Sfx : Node
{
	Task<(Dictionary<string, Prepared[]> Sounds, Prepared Ambience, Prepared[] City)>? _render;
	readonly Dictionary<string, AudioStreamWav[]> _sounds = [];
	readonly Dictionary<string, int> _last = [];
	readonly List<AudioStreamPlayer> _pool = [];
	AudioStreamWav[] _city = [];
	AudioStreamPlayer _amb = null!, _far = null!;
	bool _humOn = true;
	double _ambGain, _farIn = 40;

	public override void _Ready()
	{
		if (Main.Args.TryGetValue("render-audio", out var dir))
		{
			Music.RenderAudio(dir == "1" ? "/tmp/ghostline_audio" : dir);
			SetProcess(false);
			GetTree().Quit();
			return;
		}
		AudioBuses.Ensure();
		for (var i = 0; i < 16; i++)
		{
			var p = new AudioStreamPlayer { Bus = AudioBuses.Sfx };
			AddChild(p);
			_pool.Add(p);
		}
		_amb = new AudioStreamPlayer { Bus = AudioBuses.Ambience, VolumeDb = -80 };
		AddChild(_amb);
		_far = new AudioStreamPlayer { Bus = AudioBuses.Ambience };
		AddChild(_far);
		var started = Time.GetTicksMsec();
		_render = Task.Run(() =>
		{
			var sounds = SfxBank.Sounds.AsParallel()
				.Select(s => (s.Name, Clips: Enumerable.Range(0, s.Variants).Select(v => Prepared.Of(SfxBank.Render(s.Name, v))).ToArray()))
				.ToDictionary(x => x.Name, x => x.Clips);
			var city = SfxBank.City.Select(n => Prepared.Of(SfxBank.Distant(n))).ToArray();
			return (sounds, Prepared.Of(SfxBank.Ambience()), city);
		});
		_render.ContinueWith(t => GD.Print($"[sfx] rendered in {Time.GetTicksMsec() - started} ms"), TaskContinuationOptions.OnlyOnRanToCompletion);
		if (Main.Args.ContainsKey("music-test")) AddChild(new MusicTest { Sfx = this });
	}

	public void Play(string name, float db = 0, float pitch = 1)
	{
		var streams = Lookup(name);
		if (streams == null || streams.Length == 0) return;
		var i = 0;
		if (streams.Length > 1)
		{
			var last = _last.GetValueOrDefault(name, -1);
			i = (int)(GD.Randi() % (uint)(streams.Length - 1));
			if (i >= last && last >= 0) i++;
			_last[name] = i;
		}
		// A free voice, or else the one furthest through its sound.
		var p = _pool.FirstOrDefault(x => !x.Playing) ?? _pool.MaxBy(x => x.GetPlaybackPosition())!;
		p.Stream = streams[i];
		p.VolumeDb = db;
		p.PitchScale = pitch;
		p.Play();
	}

	/** The room tone: up in the world, ducked under cards and the footage. */
	public void Hum(bool on) => _humOn = on;

	AudioStreamWav[]? Lookup(string name)
	{
		if (_sounds.TryGetValue(name, out var s)) return s;
		if (_sounds.Count == 0) return null;
		// "keypad:<digits>": the code's own tones, made the first time it's punched in.
		if (name.StartsWith("keypad:", StringComparison.Ordinal))
			return _sounds[name] = [Prepared.Of(SfxBank.Dtmf(name[7..])).ToStream()];
		return null;
	}

	public override void _Process(double delta)
	{
		if (_render is { IsCompleted: true } r) Load(r);
		if (_amb.Stream == null) return;
		var dt = Math.Min(delta, 0.1);
		var target = _humOn ? 1.0 : 0.2;
		_ambGain = _ambGain < target ? Math.Min(target, _ambGain + dt / 2.5) : Math.Max(target, _ambGain - dt / 0.8);
		_amb.VolumeDb = _ambGain <= 0.0001 ? -80 : (float)(20 * Math.Log10(_ambGain));

		// The city far below surfaces every minute or two while the room tone is up.
		if (_humOn && _city.Length > 0 && (_farIn -= dt) <= 0)
		{
			_far.Stream = _city[GD.Randi() % (uint)_city.Length];
			_far.VolumeDb = -GD.Randf() * 6;
			_far.PitchScale = 0.92f + GD.Randf() * 0.16f;
			_far.Play();
			_farIn = 50 + GD.Randf() * 70;
		}
	}

	void Load(Task<(Dictionary<string, Prepared[]> Sounds, Prepared Ambience, Prepared[] City)> r)
	{
		_render = null;
		if (r.IsFaulted)
		{
			GD.PushError($"[sfx] render failed: {r.Exception?.GetBaseException().Message}");
			return;
		}
		var (sounds, amb, city) = r.Result;
		foreach (var (name, clips) in sounds) _sounds[name] = clips.Select(c => c.ToStream()).ToArray();
		_city = city.Select(c => c.ToStream()).ToArray();
		_amb.Stream = amb.ToStream();
		_amb.Play();
	}
}
