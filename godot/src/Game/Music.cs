using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ghostline.Game.Audio;
using Godot;

namespace Ghostline.Game;

/**
 * The adaptive score, a homage to Deus Ex's module switching (the piece itself is in
 * Audio/Score.cs). At start a background thread renders four looping stems and five stingers; one
 * AudioStreamSynchronized plays bed, pulse and tension sample-locked, and the state of the floor
 * sets each stem's volume. The mesh stem plays beside them (started on the same frame, the same
 * length) on its own bus, so it can shimmer over the low-pass that drowns the rest when time stops:
 *
 *   intensity 0 (calm)      bed
 *   intensity ~0.5 (uneasy) bed + pulse
 *   intensity 1 (alert)     bed + pulse + tension (the drums come in on a bar line)
 *   frozen (aiming a hop)   the mix drops behind a low-pass, the mesh shimmer rises over it
 *   ducked (cards, footage) everything down 12 dB
 *
 * The bed alone is the title music. Nothing here blocks: calls made before the render is done
 * are remembered and take effect when it is.
 */
public partial class Music : Node
{
	const int Bed = 0, Pulse = 1, Tension = 2, Mesh = 3;
	const double LoopSeconds = (double)Score.Loop / Score.Rate;

	Task<(Prepared[] Stems, Prepared[] Stingers)>? _render;
	AudioStreamPlayer? _player, _mesh;
	AudioStreamSynchronized? _sync;
	readonly Dictionary<string, AudioStreamWav> _stingers = [];
	readonly List<AudioStreamPlayer> _stingPlayers = [];
	bool _wantPlay, _frozen, _ducked;
	float _intensity;
	readonly double[] _level = new double[4];
	double _master, _duck = 1, _sting = 1, _stingHold, _clock, _cutoff = 20000;
	bool _tensionArmed;
	readonly bool _debug = Main.Args.ContainsKey("music-debug");
	double _debugAt;

	/** True once the stems are rendered and loaded. */
	public bool Loaded => _sync != null;

	public override void _Ready()
	{
		AudioBuses.Ensure();
		var started = Time.GetTicksMsec();
		_render = Task.Run(() =>
		{
			Clip[] stems = [], stingers = [];
			Parallel.Invoke(() => stems = AudioRender.Stems(), () => stingers = AudioRender.Stingers());
			return (stems.Select(Prepared.Of).ToArray(), stingers.Select(Prepared.Of).ToArray());
		});
		_render.ContinueWith(t => GD.Print($"[music] rendered in {Time.GetTicksMsec() - started} ms"), TaskContinuationOptions.OnlyOnRanToCompletion);
	}

	/** Start the score (fades in over a few seconds). Safe to call before the render is done. */
	public void Start() => _wantPlay = true;

	/** 0 calm .. 1 alert. */
	public void SetIntensity(float x) => _intensity = Math.Clamp(x, 0, 1);

	/** Aiming a hop: time is frozen, the world sinks behind a low-pass and the mesh shimmers. */
	public void SetFrozen(bool on) => _frozen = on;

	/** Cards and the CCTV footage: the score steps back. */
	public void SetDucked(bool on) => _ducked = on;

	/** One-shots over the score: "death", "purge", "dawn", "footage", "hop". */
	public void Stinger(string name)
	{
		if (!_stingers.TryGetValue(name, out var s)) return;
		var p = _stingPlayers.FirstOrDefault(x => !x.Playing) ?? _stingPlayers[0];
		p.Stream = s;
		p.Play();
		// The big ones push the score back while they speak.
		var (depth, hold) = name switch { "death" => (0.2, 4.5), "dawn" => (0.25, 6.0), "purge" => (0.5, 2.5), "footage" => (0.5, 2.0), _ => (1.0, 0.0) };
		if (hold > 0)
		{
			_sting = Math.Min(_sting, depth);
			_stingHold = Math.Max(_stingHold, hold);
		}
	}

	public override void _Process(double delta)
	{
		if (_sync == null && !TryLoad()) return;
		var player = _player!;
		if (_wantPlay && !player.Playing)
		{
			player.Play();
			_mesh!.Play();
			_clock = 0;
		}
		if (!player.Playing) return;
		var dt = Math.Min(delta, 0.1);
		_clock += dt;

		// Where the mix is in the loop (the volumes we set now apply from the next mix).
		double pos = player.GetPlaybackPosition();
		pos = pos > 0 ? pos + AudioServer.GetTimeSinceLastMix() : _clock % LoopSeconds;
		var toBar = Score.BarSeconds - pos % Score.BarSeconds;

		var x = _intensity;
		var pulse = Dsp.Smooth((x - 0.15) / 0.35);
		var tension = Dsp.Smooth((x - 0.55) / 0.3);
		if (_frozen)
		{
			pulse *= 0.6;
			tension *= 0.35;
		}
		Approach(Bed, 1, 1.5, 3);
		Approach(Pulse, pulse, 1.5, 2.5);
		Approach(Mesh, _frozen ? 1 : 0, 0.4, 0.8);
		// The drums enter on a downbeat: from silence they wait for the next bar line, then come in
		// fast; once in, they follow the intensity freely and fade out slowly.
		if (_level[Tension] <= 0) _tensionArmed = false;
		if (!_tensionArmed && tension > 0.02 && toBar <= 0.12) _tensionArmed = true;
		Approach(Tension, _tensionArmed ? tension : 0, 0.15, 2.5);

		for (var i = Bed; i <= Tension; i++) _sync!.SetSyncStreamVolume(i, (float)Db(_level[i]));

		// Fade in at start, duck for cards and stingers.
		_master = Math.Min(1, _master + dt / 3.0);
		_duck = Toward(_duck, _ducked ? 0.25 : 1, dt / (_ducked ? 0.6 : 1.5));
		_stingHold = Math.Max(0, _stingHold - dt);
		if (_stingHold <= 0) _sting = Toward(_sting, 1, dt / 3.0);
		var gain = _master * Math.Min(_duck, _sting);
		player.VolumeDb = (float)Db(gain);
		_mesh!.VolumeDb = (float)Db(gain * _level[Mesh]);

		// The frozen low-pass glides in log frequency; the ambience goes under it too.
		var target = _frozen ? 700.0 : 20000.0;
		var k = 1 - Math.Exp(-dt / (_frozen ? 0.12 : 0.2));
		_cutoff = Math.Exp(Math.Log(_cutoff) + (Math.Log(target) - Math.Log(_cutoff)) * k);
		AudioBuses.SetLowPass(AudioBuses.Score, (float)_cutoff);
		AudioBuses.SetLowPass(AudioBuses.Ambience, (float)Math.Max(_cutoff, 1200));

		if (_debug && (_debugAt -= dt) <= 0)
		{
			_debugAt = 1;
			GD.Print($"[music] pos {pos:0.00}s bar {(int)(pos / Score.BarSeconds) + 1} x {x:0.00} levels {string.Join(" ", _level.Select(l => l.ToString("0.00")))} vol {player.VolumeDb:0.0} dB lp {_cutoff:0} Hz");
		}

		void Approach(int i, double to, double upSec, double downSec) =>
			_level[i] = Toward(_level[i], to, dt / (to > _level[i] ? upSec : downSec));
	}

	static double Toward(double v, double to, double step) => v < to ? Math.Min(to, v + step) : Math.Max(to, v - step);

	static double Db(double linear) => linear <= 0.0001 ? -80 : 20 * Math.Log10(linear);

	bool TryLoad()
	{
		if (_render is not { IsCompleted: true } r) return false;
		if (r.IsFaulted)
		{
			GD.PushError($"[music] render failed: {r.Exception?.GetBaseException().Message}");
			_render = null;
			return false;
		}
		var (stems, stingers) = r.Result;
		_render = null;
		_sync = new AudioStreamSynchronized { StreamCount = Mesh };
		for (var i = Bed; i <= Tension; i++)
		{
			_sync.SetSyncStream(i, stems[i].ToStream());
			_sync.SetSyncStreamVolume(i, -80);
		}
		_player = new AudioStreamPlayer { Stream = _sync, Bus = AudioBuses.Score, VolumeDb = -80 };
		AddChild(_player);
		_mesh = new AudioStreamPlayer { Stream = stems[Mesh].ToStream(), Bus = AudioBuses.Music, VolumeDb = -80 };
		AddChild(_mesh);
		foreach (var s in stingers) _stingers[s.Name] = s.ToStream();
		for (var i = 0; i < 3; i++)
		{
			var p = new AudioStreamPlayer { Bus = AudioBuses.Music, VolumeDb = -2 };
			AddChild(p);
			_stingPlayers.Add(p);
		}
		return true;
	}

	/**
	 * Testing without ears: `--render-audio <dir>` writes every stem, mix, seam, stinger and sound
	 * effect as WAV files, prints the seam report, and quits (Sfx calls this when it sees the flag).
	 */
	public static void RenderAudio(string dir)
	{
		var t = Time.GetTicksMsec();
		AudioRender.WriteAll(dir, s => GD.Print(s));
		GD.Print($"[audio] wrote {dir} in {Time.GetTicksMsec() - t} ms");
	}
}

/**
 * `--music-test`: a scripted tour of the states for checking the live mix (record it with
 * `--write-movie x.avi`): calm, uneasy, alert, a frozen hop, a ducked death card, calm again.
 * Sfx starts it, since Session already makes one of those.
 */
public partial class MusicTest : Node
{
	public Sfx Sfx = null!;
	readonly Music _music = new();
	double _t = -1;
	int _next;

	static readonly (double At, string What)[] Script =
	[
		(0, "start"), (8, "uneasy"), (16, "alert"), (21, "ai"), (24, "freeze"), (27, "hop"),
		(30, "death"), (35, "undock"), (37, "calm"), (44, "quit"),
	];

	public override void _Ready() => AddChild(_music);

	public override void _Process(double delta)
	{
		if (!_music.Loaded) return;
		_t = _t < 0 ? 0 : _t + delta;
		if (_t is > 8 and < 13 && (int)(_t * 3.3) != (int)((_t - delta) * 3.3)) Sfx.Play("step", -8);
		while (_next < Script.Length && Script[_next].At <= _t)
		{
			var what = Script[_next++].What;
			GD.Print($"[music-test] {_t:0.0}s {what}");
			switch (what)
			{
				case "start": _music.Start(); break;
				case "uneasy": _music.SetIntensity(0.5f); break;
				case "alert": _music.SetIntensity(1); Sfx.Play("alert", -2); break;
				case "ai": Sfx.Play("ai", -4); break;
				case "freeze": _music.SetFrozen(true); break;
				case "hop": _music.SetFrozen(false); _music.Stinger("hop"); Sfx.Play("hop"); break;
				case "death": _music.SetDucked(true); _music.Stinger("death"); Sfx.Play("shot"); break;
				case "undock": _music.SetDucked(false); break;
				case "calm": _music.SetIntensity(0); break;
				case "quit": GetTree().Quit(); break;
			}
		}
	}
}

/** A rendered clip as 16-bit PCM, made on the worker thread; the Godot resource is made on the main one. */
sealed record Prepared(string Name, byte[] Pcm, int Rate, bool Stereo, int LoopFrames)
{
	public static Prepared Of(Clip c)
	{
		var stereo = !Wav.IsMono(c.Track);
		// Loops get a few frames of their own start after the end, for the resampler to read across the seam.
		return new Prepared(c.Name, Wav.Pcm16(c.Track, stereo, c.LoopFrames > 0 ? 64 : 0, (ulong)c.Name.Length), c.Rate, stereo, c.LoopFrames);
	}

	public AudioStreamWav ToStream()
	{
		var s = new AudioStreamWav { Data = Pcm, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = Stereo };
		if (LoopFrames > 0)
		{
			s.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
			s.LoopBegin = 0;
			s.LoopEnd = LoopFrames;
		}
		return s;
	}
}

/**
 * The mixer, made in code (the project has no bus layout). Score (bed, pulse, tension; the frozen
 * low-pass; ducked by loud Sfx) feeds Music (the mesh stem and stingers; a music volume would go
 * here), which feeds Master with Sfx and Ambience (which also takes the frozen low-pass). Master
 * gets a limiter as a safety net.
 */
static class AudioBuses
{
	public const string Music = "Music", Score = "Score", Sfx = "Sfx", Ambience = "Ambience";

	public static void Ensure()
	{
		foreach (var (name, send, lowPass) in new[] { (Music, "Master", false), (Score, Music, true), (Sfx, "Master", false), (Ambience, "Master", true) })
		{
			if (AudioServer.GetBusIndex(name) >= 0) continue;
			AudioServer.AddBus();
			var i = AudioServer.BusCount - 1;
			AudioServer.SetBusName(i, name);
			AudioServer.SetBusSend(i, send);
			if (!lowPass) continue;
			AudioServer.AddBusEffect(i, new AudioEffectLowPassFilter { CutoffHz = 20000, Resonance = 0.6f });
			AudioServer.SetBusEffectEnabled(i, 0, false);
			// The score steps aside for loud sounds (OREAD, gunfire, alarms; not footsteps): a
			// compressor listening to the Sfx bus dips the stems a few dB while they speak.
			if (name == Score)
				AudioServer.AddBusEffect(i, new AudioEffectCompressor { Threshold = -11, Ratio = 3, AttackUs = 8000, ReleaseMs = 350, Sidechain = Sfx });
		}
		// A safety net: nothing that sums past full scale reaches the speakers as a hard clip.
		var master = AudioServer.GetBusIndex("Master");
		if (AudioServer.GetBusEffectCount(master) == 0)
			AudioServer.AddBusEffect(master, new AudioEffectHardLimiter { CeilingDb = -0.5f });
	}

	public static void SetLowPass(string bus, float hz)
	{
		var i = AudioServer.GetBusIndex(bus);
		if (i < 0 || AudioServer.GetBusEffectCount(i) == 0 || AudioServer.GetBusEffect(i, 0) is not AudioEffectLowPassFilter f) return;
		var on = hz < 19000;
		if (on) f.CutoffHz = hz;
		if (AudioServer.IsBusEffectEnabled(i, 0) != on) AudioServer.SetBusEffectEnabled(i, 0, on);
	}
}
