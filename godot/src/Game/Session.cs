using System;
using System.Collections.Generic;
using System.Linq;
using Ghostline.Core;
using Ghostline.Sim;
using Ghostline.Ui;
using Ghostline.View;
using Godot;

namespace Ghostline.Game;

/**
 * The game: owns the loop (Meta, which survives) and the current Night (which doesn't), steps the
 * sim at a fixed 30 Hz, turns input into commands, and turns the sim's events into what you see:
 * shots and falls, bubbles, the AI's voice, toasts, cards, the CCTV footage.
 *
 * Time: the sim always ticks at 30 Hz of *game* time; Engine.TimeScale bends game time against the
 * wall clock. It is decided fresh every frame (never left set): a crawl while you aim a hop, slow
 * motion while your host goes down and at 22:03, a blink of hit-stop on a kill.
 */
public partial class Session : Node
{
	enum State { Title, Play, Aim, Skip, Footage }

	WorldDef _def = null!;
	Meta _meta = new();
	Night _night = null!;
	WorldView _view = null!;
	Hud _hud = null!;
	Sfx _sfx = null!;
	Music _music = null!;
	State _state = State.Title;
	double _acc;
	readonly List<Command> _queue = [];
	List<HopTarget> _targets = [];
	int _selected = -1;
	double _aimOpened;
	int _skipUntil;
	double _commsAt;
	int _commsLine;
	double _footT;
	bool _shotSeen;
	Vector3 _eyes3;
	readonly HashSet<string> _tips = [];
	string _objective = "";
	double _slowUntil, _hitStopUntil;
	bool _padAim;
	Vector2 _padDir = Vector2.Right;
	int _stepQ8, _lastX, _lastY;
	long _catchTick = -1;
	AutoPilot? _auto;

	const int Briefed = 3;

	/** Real time as the game sees it: frame time with any slow motion taken back out (so recordings at a fixed frame rate keep their beats). */
	double Now { get; set; }

	public override void _Ready()
	{
		Controls.Register();
		_def = GameContent.Load();
		// The world sits on its own canvas layer, so it fills the window like the HUD does.
		var worldLayer = new CanvasLayer { Layer = 0 };
		AddChild(worldLayer);
		_view = new WorldView();
		worldLayer.AddChild(_view);
		_view.Build(_def);
		_hud = new Hud();
		AddChild(_hud);
		_sfx = new Sfx();
		AddChild(_sfx);
		_music = new Music();
		AddChild(_music);
		_music.Start();
		_view.Lightning += () => _sfx.Play("thunder", -3, 0.8f + GD.Randf() * 0.4f);

		if (Main.Args.ContainsKey("loop")) _meta.Loop = int.Parse(Main.Args["loop"]);
		// Testing: a shorter opening or night (seconds of real time).
		if (Main.Args.TryGetValue("opening", out var op)) _def.Night = _def.Night with { OpeningRealSeconds = int.Parse(op) };
		if (Main.Args.TryGetValue("night", out var nt)) _def.Night = _def.Night with { NightRealSeconds = int.Parse(nt) };
		if (Main.Args.TryGetValue("know", out var know)) foreach (var f in know.Split(',')) _meta.Learn(f);
		if (Main.Args.TryGetValue("autoplay", out var plan)) _auto = new AutoPilot(this, plan);
		StartLoop();
		// Testing and captures: fast-forward to a time, then step into someone.
		if (Main.Args.TryGetValue("at", out var at) && _meta.Loop > 1)
		{
			var target = ContentLoader.Clock("--at", at);
			while (_night.GameSeconds < target && _night.Phase == Phase.Night) _night.Step([]);
		}
		if (Main.Args.TryGetValue("host", out var host))
			_night.DebugTakeHost(Array.FindIndex(_def.Residents, r => r.Id == host));
		if (Main.Args.TryGetValue("place", out var place) && place.Split(',') is [var px, var py])
			_night.DebugPlaceHost(new Cell(int.Parse(px), int.Parse(py)));
		if (Main.Args.ContainsKey("skip-title")) BeginNight();
		else ShowTitle();
	}

	/** The title, over the floor drifting by in the rain. */
	void ShowTitle()
	{
		_state = State.Title;
		_view.Attract(true);
		_hud.SetWorldUiVisible(false);
		_hud.Title.Open(BeginNight);
	}

	void BeginNight()
	{
		_hud.Title.Close();
		_view.Attract(false);
		_hud.SetWorldUiVisible(true);
		_state = State.Play;
		_commsAt = 0.4;
		_sfx.Play("card", -6);
	}

	/** Captures: put you in a resident at a cell, right now (no rules). */
	public void DebugFocus(string resident, Cell at)
	{
		_night.DebugTakeHost(Array.FindIndex(_def.Residents, r => r.Id == resident));
		_night.DebugPlaceHost(at);
	}

	void StartLoop()
	{
		_night = Night.Start(_def, _meta);
		_view.Bind(_night);
		_hud.ClearTransient();
		_acc = 0;
		_commsLine = 0;
		_commsAt = 0.4;
		_shotSeen = _meta.Loop > 1;
		_view.FocusOverride = null;
		_view.SetReplay(false);
		_hud.Footage(null);
		if (_state != State.Title) _state = State.Play;
		GD.Print($"[loop] {_meta.Loop} starts; knows {_meta.Known.Count} facts");
		// Loop 2+: the night opens at 22:03, the AI already talking, and it catches you again.
		Dispatch(_night.Step([]));
		if (_meta.Loop > 1) Caught();
	}

	/** Start over from 22:03, right now: a new loop, everything you know kept. */
	void Restart(string why = "")
	{
		_meta.Loop++;
		_hud.Menu.Close();
		_view.Glitch(1.4f);
		_sfx.Play("hop", -4, 0.6f);
		_state = State.Play;
		StartLoop();
		_hud.Toast(why != "" ? why : $"NIGHT {_meta.Loop}: 22:03 again. You keep what you know.", Hud.Cyan);
	}

	/** The AI catches your mind as you die: the world drops into the mesh, and you're carried into the nearest head. */
	void Caught()
	{
		_hud.SetWorldUiVisible(true);
		_view.FocusOverride = null;
		_view.Zoom(1f);
		Tip("host", "You're in someone else now. SPACE: hop into anyone you can see.");
		var body = _night.Agents[_night.BodyIndex];
		_view.MeshPulse(1.2f);
		_view.Glitch(1.2f);
		if (_night.Host is { } h) _view.Overlay.Beam(WorldView.At3(body, 0.4f), WorldView.At3(h, 1.6f), new Color(0.35f, 1f, 1f), 1.1f);
		_sfx.Play("hop", -2, 0.7f);
	}

	Vector3 EyesNow() => _night.Ghost.Kind == HostKind.Camera
		? new Vector3(_def.Cameras[_night.Ghost.Index].At.X + 0.5f, 2.35f, _def.Cameras[_night.Ghost.Index].At.Y + 0.5f)
		: _night.Host is { } h ? WorldView.At3(h, 1.6f)
		: _night.Ghost.Index >= 0 && _night.Ghost.Index < _night.Agents.Count ? WorldView.At3(_night.Agents[_night.Ghost.Index], 0.6f) : Vector3.Zero;

	public override void _Process(double delta)
	{
		Now += delta / Math.Max(Engine.TimeScale, 0.001);
		var modal = _hud.Card.Visible || _hud.Menu.Visible;
		Engine.TimeScale = modal ? 1 : TimeScale();
		Input.MouseMode = !modal && _state is State.Play or State.Aim ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible;
		var dt = Math.Min(delta, 0.1);
		_auto?.Tick(dt, _state == State.Title, modal);
		switch (_state)
		{
			case State.Play when !modal:
				Comms(dt);
				Run(dt);
				FrameTheShot();
				break;
			case State.Skip when !modal:
				for (var i = 0; i < 90 && _state == State.Skip; i++) StepOnce();
				if (_state == State.Skip && (_night.GameSeconds >= _skipUntil || _night.Phase != Phase.Night)) EndSkip("");
				break;
			case State.Aim when !modal:
				Run(dt);
				Aim();
				break;
			case State.Footage:
				Footage();
				break;
		}
		_view.Alpha = _state is State.Play or State.Aim ? (float)(_acc * Night.TPS) : 1f;
		_view.Lead = _state == State.Play && !modal && _night.Host is { Mode: Mode.Possessed } && !_night.Ghost.InBody ? AimPoint() : null;
		_view.Sync(dt, _state == State.Aim);
		_hud.Sync(_night, _view, dt);
		_hud.Ejected(_night.Ghost.Ejected > 0 ? _night.Ghost.Ejected / (float)Night.EjectTicks : -1);
		// The score follows the pressure: calm, uneasy, then the drums; it sinks when time freezes.
		_music.SetIntensity(_night.PurgeTicks >= 0 ? 1f : _night.Phase != Phase.Night ? 0f : Math.Max(_night.Alert / 100f, _night.Trace / 160f));
		_music.SetFrozen(_state == State.Aim);
		_music.SetDucked(_hud.Card.Visible || _state == State.Footage);
		Hints();
		Goals();
		Reticle();
		_eyes3 = EyesNow();
	}

	double TimeScale()
	{
		var now = Now;
		if (now < _hitStopUntil) return 0.03;
		if (_state == State.Aim) return _night.Ghost.Ejected > 0 ? 0.2 : 0.05;
		if (now < _slowUntil) return 0.3;
		return 1;
	}

	/** The fixed-step loop: input becomes commands, commands go into the next tick. */
	void Run(double dt)
	{
		_acc += dt;
		var steps = 0;
		while (_acc >= 1.0 / Night.TPS && steps++ < 6 && _state is State.Play or State.Aim)
		{
			_acc -= 1.0 / Night.TPS;
			if (_state == State.Play) Steer();
			StepOnce();
		}
	}

	/** This tick's input: where to go, where to look, whether to swing or fire. */
	void Steer()
	{
		var move = _auto?.Move ?? Input.GetVector(Controls.Left, Controls.Right, Controls.Up, Controls.Down);
		if (_night.Ghost.Kind == HostKind.Camera)
		{
			if (Math.Abs(move.X) > 0.3f) _queue.Add(new Command(CommandKind.Pan, move.X < 0 ? 1 : -1));
			return;
		}
		if (_night.Host is not { } h) return;
		var w = ScreenToGround(move);
		var mag = Math.Min(1f, move.Length());
		_queue.Add(mag < 0.05f
			? new Command(CommandKind.Move)
			: new Command(CommandKind.Move, Brads(w), (int)(mag * 256), Input.IsActionPressed(Controls.Sneak) ? 1 : 0));
		if (AimPoint() is { } aim)
		{
			var d = aim - WorldView.FromQ8(h.X, h.Y);
			if (d.LengthSquared() > 1) _queue.Add(new Command(CommandKind.Face, Dirs.Atan2Brads((int)(d.Y * 64), (int)(d.X * 64))));
		}
		if (_auto?.Attack ?? Input.IsActionPressed(Controls.Attack)) _queue.Add(new Command(CommandKind.Attack));
	}

	/** A screen direction (x right, y down) as a direction on the floor, in the sim's plane. */
	Vector2 ScreenToGround(Vector2 s)
	{
		var yaw = Mathf.DegToRad(WorldView.Yaw);
		var right = new Vector2(MathF.Cos(yaw), -MathF.Sin(yaw));
		var down = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
		return right * s.X + down * s.Y;
	}

	static int Brads(Vector2 w) => Dirs.Atan2Brads((int)MathF.Round(w.Y * 1024), (int)MathF.Round(w.X * 1024));

	/** Where you're aiming on the floor (world pixels): the mouse, or the right stick from your host. */
	Vector2? AimPoint()
	{
		if (_auto != null) return _auto.Aim;
		if (_night.Host is not { } h) return null;
		var stick = Input.GetVector(Controls.AimLeft, Controls.AimRight, Controls.AimUp, Controls.AimDown);
		if (stick.LengthSquared() > 0.09f)
		{
			_padAim = true;
			_padDir = stick.Normalized();
		}
		if (_padAim) return WorldView.FromQ8(h.X, h.Y) + ScreenToGround(_padDir) * WorldView.Px * 3;
		return _view.ScreenToWorld(_view.GetViewport().GetMousePosition());
	}

	void Reticle()
	{
		var show = _state == State.Play && !_hud.Card.Visible && !_hud.Menu.Visible && _night.Host is { Mode: Mode.Possessed };
		if (!show || AimPoint() is not { } aim)
		{
			_hud.Reticle(null, false, 1);
			return;
		}
		var h = _night.Host!;
		var max = h.Armed ? Night.FireTicks : Night.StrikeTicks;
		_hud.Reticle(_view.WorldToScreen(aim), h.Armed && !_night.Ghost.InBody, 1f - Math.Clamp(h.Cooldown / (float)max, 0, 1));
	}

	void StepOnce()
	{
		_view.BeforeStep();
		var events = _night.Step(_queue);
		_queue.Clear();
		Dispatch(events);
		Footsteps();
		// Your host just went down: the world slows, everyone you can still reach lights up.
		if (_night.Ghost.Ejected > 0 && _state == State.Play) BeginAim(ejected: true);
		if (_state == State.Aim && _night.Ghost.Ejected <= 0 && _night.Ghost.Kind == HostKind.None) _state = State.Play;
	}

	/** Steps by distance walked, so they keep time with the legs (softer when sneaking). */
	void Footsteps()
	{
		if (_night.Host is not { } h)
		{
			_stepQ8 = 0;
			return;
		}
		var moved = Math.Abs(h.X - _lastX) + Math.Abs(h.Y - _lastY);
		_lastX = h.X;
		_lastY = h.Y;
		if (moved > 64) return; // a hop, not a step
		_stepQ8 += moved;
		if (_stepQ8 < 190) return;
		_stepQ8 = 0;
		_sfx.Play("step", h.Sneaking ? -16 : -8, 0.9f + (_night.Tick % 3) * 0.08f);
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (_hud.Card.Visible || _hud.Menu.Visible) return;
		if (e is InputEventMouseMotion) _padAim = false;
		if (_state == State.Footage)
		{
			if (e.IsPressed() && !e.IsEcho() && e is not (InputEventMouseMotion or InputEventJoypadMotion)) EndFootage();
			GetViewport().SetInputAsHandled();
			return;
		}
		if (_state == State.Aim)
		{
			var ejected = _night.Ghost.Ejected > 0;
			if (!ejected && (e.IsActionPressed(Controls.Pause) || e.IsActionPressed(Controls.Cancel)))
				_state = State.Play;
			else if (e.IsActionPressed(Controls.Hop) || e.IsActionPressed(Controls.Interact) || e.IsActionPressed(Controls.Attack))
				ConfirmHop();
			else if (e.IsActionReleased(Controls.Hop) && Now - _aimOpened > 0.25)
				ConfirmHop(); // held to aim, let go to jump
			else if (e.IsActionPressed(Controls.Left) || e.IsActionPressed(Controls.Right) || e.IsActionPressed(Controls.Up) || e.IsActionPressed(Controls.Down))
				Cycle(Input.GetVector(Controls.Left, Controls.Right, Controls.Up, Controls.Down));
			GetViewport().SetInputAsHandled();
			return;
		}
		if (_state == State.Skip)
		{
			if (e.IsPressed() && !e.IsEcho()) EndSkip("");
			return;
		}
		if (_state != State.Play) return;
		if (e.IsActionPressed(Controls.Pause)) OpenHelp();
		else if (e.IsActionPressed(Controls.Restart)) Restart();
		else if (e.IsActionPressed(Controls.Hop)) BeginAim();
		else if (e.IsActionPressed(Controls.Interact)) Interact();
		else if (e.IsActionPressed(Controls.Mind)) OpenMind();
		else if (e.IsActionPressed(Controls.Board)) OpenBoard();
		else if (e.IsActionPressed(Controls.Mesh)) OpenMesh();
		else if (e.IsActionPressed(Controls.Deflect)) _queue.Add(new Command(CommandKind.Deflect));
		else if (e.IsActionPressed(Controls.Wait)) BeginSkip();
	}

	// ------------------------------------------------------------------ hopping

	void BeginAim(bool ejected = false)
	{
		if (_night.Ghost.InBody)
		{
			_hud.Toast("You're still alive. For now.", Hud.Dim);
			return;
		}
		if (!_night.CanHop) return;
		_targets = _night.HopTargets();
		if (_targets.Count == 0 && !ejected)
		{
			_hud.Toast("No one with an implant in sight.", Hud.Dim);
			return;
		}
		_state = State.Aim;
		_aimOpened = Now;
		_selected = _padAim || _auto != null ? NearestToHost() : Nearest(_view.GetViewport().GetMousePosition(), 1e9f);
		_sfx.Play("ui", -6, 0.6f);
	}

	Vector2 TargetScreen(int i) => _view.ScreenOf(Marks.Target3(_night, _targets[i]));

	void Aim()
	{
		// The world still crawls: keep the list fresh, and keep whoever was picked picked.
		var picked = _selected >= 0 && _selected < _targets.Count ? _targets[_selected] : (HopTarget?)null;
		_targets = _night.HopTargets();
		_selected = picked is { } p ? _targets.FindIndex(t => t.Kind == p.Kind && t.Index == p.Index) : -1;
		if (_selected < 0 && _targets.Count > 0) _selected = NearestToHost();
		// The mouse picks whoever it's nearest to on screen.
		if (_auto == null && Input.GetLastMouseVelocity().LengthSquared() > 4)
		{
			var n = Nearest(_view.GetViewport().GetMousePosition(), 80);
			if (n >= 0) _selected = n;
		}
		if (_auto?.HopTo is { } want && _targets.FindIndex(t => t.Kind == HostKind.Agent && t.Index == want) is var w and >= 0)
		{
			_selected = w;
			ConfirmHop();
			return;
		}
		_view.Overlay.Targets = _targets;
		_view.Overlay.Selected = _selected;
	}

	int Nearest(Vector2 screen, float maxDist)
	{
		var best = -1;
		var bestD = maxDist * maxDist;
		for (var i = 0; i < _targets.Count; i++)
		{
			var d = TargetScreen(i).DistanceSquaredTo(screen);
			if (d < bestD)
			{
				bestD = d;
				best = i;
			}
		}
		return best;
	}

	int NearestToHost() => _targets.Count == 0 ? -1 : Nearest(_view.ScreenOf(_eyes3), 1e9f);

	/** Stick or keys: jump to the next target in that direction on screen from the current one. */
	void Cycle(Vector2 dir)
	{
		if (_targets.Count == 0 || dir.LengthSquared() < 0.1f) return;
		var from = _selected >= 0 ? TargetScreen(_selected) : _view.GetViewportRect().Size / 2;
		var best = -1;
		var bestScore = float.MaxValue;
		for (var i = 0; i < _targets.Count; i++)
		{
			if (i == _selected) continue;
			var d = TargetScreen(i) - from;
			var along = d.Dot(dir.Normalized());
			if (along <= 1) continue;
			var score = d.Length() + Math.Abs(d.Cross(dir.Normalized())) * 2;
			if (score < bestScore)
			{
				bestScore = score;
				best = i;
			}
		}
		if (best >= 0)
		{
			_selected = best;
			_sfx.Play("ui", -8, 1.2f);
		}
	}

	void ConfirmHop()
	{
		if (_selected < 0 || _selected >= _targets.Count)
		{
			if (_night.Ghost.Ejected <= 0) _state = State.Play;
			return;
		}
		var t = _targets[_selected];
		_queue.Add(t.Kind == HostKind.Camera ? new Command(CommandKind.HopCamera, t.Index) : new Command(CommandKind.Hop, t.Index));
		_state = State.Play;
		_view.Overlay.Targets = [];
		StepOnce();
	}

	// ------------------------------------------------------------------ waiting in the mesh

	void BeginSkip()
	{
		if (_night.Phase != Phase.Night) return;
		_skipUntil = (_night.GameSeconds / 3600 + 1) * 3600;
		_state = State.Skip;
		_hud.Toast("Waiting in the mesh… (any key to stop)", Hud.Cyan);
	}

	void EndSkip(string why)
	{
		if (_state != State.Skip) return;
		_state = State.Play;
		if (why != "") _hud.Toast(why, Hud.Amber);
	}

	// ------------------------------------------------------------------ menus

	void OpenHelp() => _hud.Menu.Open("PAUSED", [
		new Menu.Entry("Resume", () => Controls.Help, Activate: _hud.Menu.Close),
		new Menu.Entry("Controls", () => Controls.Help),
		new Menu.Entry("Briefing", () => string.Join("\n\n", _def.Briefing.Briefing.Select(l => $"[color=#ffb840]{Esc(_def.Briefing.HandlerName)}:[/color] {Esc(l)}"))),
		new Menu.Entry("Restart the night (R)", () => "Start over from 22:03. Everything you know, you keep.", Hud.Amber, () => Restart()),
		new Menu.Entry("Quit", () => "Your body stays where it fell.", Hud.Red, () => GetTree().Quit()),
	], foot: "Esc / B to resume");

	/** The standing goal, under the clock. */
	void Objective(string text)
	{
		if (text == _objective) return;
		_objective = text;
		_hud.Objective(text);
	}

	/** A one-time nudge, the first time something matters. */
	void Tip(string key, string text, double delay = 0.6)
	{
		if (!_tips.Add(key)) return;
		GetTree().CreateTimer(delay, true, false, true).Timeout += () => _hud.Toast(text, Hud.Dim);
	}

	void OpenMind()
	{
		Tip("mind", "What you read stays with you, loop after loop: codes, secrets, the way in. C opens your case board.", 1.2);
		if (_night.Host is not { Def: { } d } h || _night.Ghost.InBody)
		{
			_hud.Toast(_night.Ghost.InBody ? "Your own mind. You know what's in it." : "Cameras don't think. Hop into a person.", Hud.Dim);
			return;
		}
		var entries = new List<Menu.Entry>();
		for (var i = 0; i < d.Thoughts.Length; i++)
		{
			var k = i;
			var th = d.Thoughts[i];
			if (th.AfterSec > _night.GameSeconds) continue;
			entries.Add(new Menu.Entry($"thought {entries.Count + 1}", () =>
			{
				_queue.Add(new Command(CommandKind.ReadThought, k));
				return $"[i]{Esc(th.Text)}[/i]" + FactNote(th.Fact);
			}, new Color(0.75f, 0.85f, 1f)));
		}
		for (var i = 0; i < d.Messages.Length; i++)
		{
			var k = i;
			var m = d.Messages[i];
			entries.Add(new Menu.Entry($"✉ {m.Subject}", () =>
			{
				_queue.Add(new Command(CommandKind.ReadMessage, k));
				return $"[color=#9fb0c8]From: {Esc(m.From)}\nSubject: {Esc(m.Subject)}[/color]\n\n{Esc(m.Body)}" + FactNote(m.Fact);
			}));
		}
		_hud.Menu.Open($"INSIDE {h.Name.ToUpperInvariant()}: {h.Title}", entries, "Nothing on their mind. Lucky them.", onClose: Flush);
	}

	void Interact()
	{
		var t = Array.FindIndex(_def.Terminals, x => _night.TerminalInReach(x.Index));
		if (t < 0)
		{
			_hud.Toast(_night.Ghost.InBody ? "Not now. Get your bearings." : "Nothing to use here. Stand next to a terminal.", Hud.Dim);
			return;
		}
		if (_night.Ghost.InBody) return;
		var term = _def.Terminals[t];
		// The archive is why you came: it plays straight away.
		if (term.Id == "term_security_cctv" && !_meta.FootageFound)
		{
			_queue.Add(new Command(CommandKind.WatchFootage));
			StepOnce();
			return;
		}
		var entries = new List<Menu.Entry>();
		if (term.Id == "term_security_cctv")
			entries.Add(new Menu.Entry("▶ CCTV ARCHIVE: 22:00-22:05", () => "Lobby and atrium cameras, tonight. Press to play.", Hud.Amber, () =>
			{
				_hud.Menu.Close();
				_queue.Add(new Command(CommandKind.WatchFootage));
				StepOnce();
			}));
		for (var i = 0; i < term.Mails.Length; i++)
		{
			var k = i;
			var m = term.Mails[i];
			entries.Add(new Menu.Entry($"✉ {m.Subject}", () =>
			{
				_queue.Add(new Command(CommandKind.ReadMail, t, k));
				return $"[color=#9fb0c8]From: {Esc(m.From)}\nTo: {Esc(m.To)}\nSubject: {Esc(m.Subject)}[/color]\n\n{Esc(m.Body)}" + FactNote(m.Fact);
			}));
		}
		_hud.Menu.Open($"{term.Title}   [{term.Login}]", entries, "No mail.", onClose: Flush);
	}

	void OpenBoard()
	{
		var groups = new (string Name, Func<FactDef, bool> Is)[]
		{
			("CODES", f => f.Unlocks?.StartsWith("code:") == true),
			("LEVERAGE", f => f.Unlocks?.StartsWith("leverage:") == true),
			("NETWORK", f => f.Unlocks == "camnet"),
			("THE NIGHT", f => f.Unlocks == null),
		};
		var entries = new List<Menu.Entry>();
		var known = _meta.Known.Select(_def.Fact).OfType<FactDef>().ToList();
		foreach (var (name, isGroup) in groups)
		{
			var fs = known.Where(isGroup).ToList();
			if (fs.Count == 0) continue;
			entries.Add(new Menu.Entry($"{name} ({fs.Count})", () => string.Join("\n\n", fs.Select(f => "• " + Esc(f.Text) + (f.Code != null ? $"  [color=#ffb840]{f.Code}[/color]" : ""))), Hud.Cyan));
		}
		entries.Add(new Menu.Entry("THE AI", () =>
			$"It is watching how you use people.\n\ncare {_meta.Care}  ·  use {_meta.Use}\ningenuity {_meta.Ingenuity}  ·  violence {_meta.Violence}\n\n" +
			$"Leaning: {(_meta.CareBand ?? "undecided")}, {(_meta.ForceBand ?? "undecided")}", Hud.Dim));
		var total = _def.Facts.Length;
		_hud.Menu.Open($"CASE BOARD: {known.Count} of {total} facts · loop {_meta.Loop}", entries, "You know nothing yet. Read minds, read mail.");
	}

	void OpenMesh()
	{
		if (_night.Ghost.InBody) return;
		if (!_meta.Knows("camnet"))
		{
			_hud.Toast("The camera network is closed to you. Someone on this floor knows the way in.", Hud.Dim);
			return;
		}
		var entries = new List<Menu.Entry>();
		for (var c = 0; c < _def.Cameras.Length; c++)
		{
			var k = c;
			var cam = _def.Cameras[c];
			var room = _def.Floor.RoomAt(cam.At);
			entries.Add(new Menu.Entry($"◉ {cam.Id}", () => $"Watching {(room >= 0 ? _def.Rooms[room].Name : "the corridor")}.\n\nJumping through the mesh leaves a trace (+12).", Hud.Cyan, () =>
			{
				_hud.Menu.Close();
				_queue.Add(new Command(CommandKind.HopCamera, k, 1));
				StepOnce();
			}));
		}
		_hud.Menu.Open("THE MESH: cameras", entries);
	}

	/** Reading a mind or mail queues commands; send them now so the facts land while you read. */
	void Flush()
	{
		if (_queue.Count > 0) StepOnce();
	}

	string FactNote(string? fact)
	{
		if (fact == null) return "";
		var f = _def.Fact(fact);
		return f == null ? "" : $"\n\n[color=#73f2ff]» {(_meta.Knows(fact) ? "on your case board" : "noted")}: {Esc(f.Text)}[/color]";
	}

	static string Esc(string s) => s.Replace("[", "[lb]");

	// ------------------------------------------------------------------ the opening

	/** Loop 1: the masked guest steps onto the bridge; the camera opens up to show you both. */
	void FrameTheShot()
	{
		if (_night.Phase != Phase.Opening || _meta.Loop > 1)
		{
			if (_view.FocusOverride != null && _night.Phase == Phase.Night && !_hud.Card.Visible && Now >= _slowUntil)
				_view.FocusOverride = null;
			return;
		}
		var shooter = _night.Agents[_night.ShooterIndex];
		if (shooter.Mode == Mode.Gone) return;
		var body = _night.Agents[_night.BodyIndex];
		_view.FocusOverride = WorldView.At3(body, 0).Lerp(WorldView.At3(shooter, 0), 0.5f);
	}

	/** The handler in your ear: three lines while you walk out onto ninety-nine. */
	void Comms(double dt)
	{
		if (_meta.Loop > 1 || _night.Phase != Phase.Opening) return;
		_commsAt -= dt;
		if (_commsAt > 0) return;
		var lines = _def.Briefing.Briefing;
		if (_commsLine < Math.Min(Briefed, lines.Length))
		{
			_hud.Comms($"{_def.Briefing.HandlerName}: {lines[_commsLine++]}");
			_commsAt = 4.0;
		}
		else _hud.Comms("");
	}

	// ------------------------------------------------------------------ events

	void Dispatch(IReadOnlyList<SimEvent> events)
	{
		foreach (var e in events)
		{
			switch (e.Kind)
			{
				case EventKind.Bark when e.Text != null:
					if (Visible(e.A)) _hud.Bubble(e.A, e.Text, IsHost(e.A) ? Hud.Cyan : Colors.White);
					break;
				case EventKind.AiLine when e.Text != null:
					_hud.Ai(e.Text);
					_sfx.Play("ai", -4);
					break;
				case EventKind.Possess:
					if (_night.Phase == Phase.Night && _shotSeen && _night.Tick != _catchTick)
					{
						_sfx.Play(e.B == (int)HostKind.Camera ? "land" : "hop");
						_music.Stinger("hop");
						_view.Glitch(0.8f);
						_view.Overlay.Beam(_eyes3, EyesNow(), new Color(0.35f, 1f, 1f), 0.35f);
						if (_night.Host is { Role: "security" }) Tip("guard", "A guard: armed, and Security opens for them. Click to shoot. Shooting makes you fair game.", 0.8);
						else Tip("hop", "Hops leave a TRACE. With the floor on ALERT and your trace high, the mesh purges you.", 1.5);
					}
					_lastX = _night.Host?.X ?? 0;
					_lastY = _night.Host?.Y ?? 0;
					break;
				case EventKind.DoorOpen when e.B >= 0 && Visible(e.B):
					_sfx.Play("door", -6);
					break;
				case EventKind.AlertLevel when e.A >= 1:
					_sfx.Play("alert", -2);
					if (e.A >= 2) Interrupt("The floor is on alert.");
					break;
				case EventKind.Shot:
					Shot(e);
					break;
				case EventKind.Strike:
					_view.Act(e.A, "punch");
					_sfx.Play("punch", -2, 0.9f + GD.Randf() * 0.2f);
					if (IsHost(e.A) || (e.B >= 0 && IsHost(e.B))) _view.Shake(0.35f);
					break;
				case EventKind.Killed:
					_sfx.Play("fall", -4);
					_view.Blood(WorldView.At3(_night.Agents[e.A], 0));
					if (e.B >= 0 && IsHost(e.B))
					{
						_sfx.Play("kill", -6);
						_hitStopUntil = Now + 0.07;
						_view.Shake(0.6f);
					}
					break;
				case EventKind.KnockedOut:
					_sfx.Play("fall", -6);
					if (e.B >= 0 && IsHost(e.B)) _hitStopUntil = Now + 0.05;
					break;
				case EventKind.GunPickup:
					_sfx.Play("pickup", -2);
					if (IsHost(e.A)) _hud.Toast("ARMED: one shot, one body. Click to fire.", Hud.Red);
					break;
				case EventKind.Engage when e.B >= 0 && IsHost(e.B):
					_sfx.Play("alert", -8, 1.4f);
					Tip("engage", "A red line: they're about to fire. Get out of it, or out of that body.", 0);
					break;
				case EventKind.HostKilled:
					_view.Hurt(1f);
					_view.Glitch(1.2f);
					_view.MeshPulse(0.6f);
					_sfx.Play("lockout", -4, 0.8f);
					_music.Stinger("hop");
					break;
				case EventKind.FactLearned when e.Text != null:
					var f = _def.Fact(e.Text);
					if (f != null) _hud.Toast($"CASE BOARD + {f.Text}", Hud.Cyan);
					_sfx.Play("fact");
					var unlock = f?.Unlocks ?? "";
					if (unlock.StartsWith("code:")) Tip("code", "You know a door code now. Any host can use it: walk them to that door.", 1.5);
					else if (unlock == "camnet") Tip("camnet", "You're in the camera network. M jumps into any camera; from a camera you can hop to anyone it sees.", 1.5);
					else if (unlock.StartsWith("leverage:")) Tip("leverage", "A secret is leverage: strong wills stop fighting you when you know what they're hiding.", 1.5);
					break;
				case EventKind.Lockout:
					_hud.Toast($"LOCKED OUT: {_night.Agents[e.A].Name} is too strong-willed. Find leverage.", Hud.Red);
					_sfx.Play("lockout");
					break;
				case EventKind.Struggle:
					_hud.Toast($"{_night.Agents[e.A].Name} is fighting you. You won't hold them long.", Hud.Amber);
					_sfx.Play("struggle");
					break;
				case EventKind.Ejected:
					_hud.Toast("Pushed out. You land in whoever's nearest.", Hud.Amber);
					break;
				case EventKind.LeverageUsed:
					_hud.Toast($"You know what {_night.Agents[e.A].Name} is hiding. They let you in.", Hud.Cyan);
					break;
				case EventKind.CodeUsed:
					_hud.Toast($"Keypad: {e.Text}", Hud.Cyan);
					_sfx.Play("keypad:" + e.Text);
					break;
				case EventKind.Denied when e.Text != null:
					_hud.Toast(e.Text, Hud.Dim);
					_sfx.Play("denied", -4);
					break;
				case EventKind.Suspicious when e.B >= 0 && IsHost(e.B):
					Interrupt("Someone's noticed you.");
					break;
				case EventKind.Radio:
					Interrupt("Security radioed something in.");
					break;
				case EventKind.Report:
					_hud.Toast($"{_night.Agents[e.A].Name} reported something to security.", Hud.Amber);
					Interrupt("Someone reported something.");
					break;
				case EventKind.PurgeWarning:
					_hud.Toast("MESH PURGE: they're sweeping for your signal. Stop hopping, go quiet.", Hud.Red);
					_sfx.Play("purge");
					_music.Stinger("purge");
					_view.Glitch(1.5f);
					Interrupt("");
					break;
				case EventKind.PurgeCancelled:
					_hud.Toast("The sweep lost you.", Hud.Cyan);
					break;
				case EventKind.Noise:
					var src = _night.Agents[e.A];
					_view.Noise(WorldView.FromQ8(src.X, src.Y), e.B);
					break;
				case EventKind.FootageWatched:
					BeginFootage();
					break;
				case EventKind.LoopEnd:
					Interrupt();
					CallDeferred(MethodName.LoopEnded, e.A);
					break;
			}
		}
	}

	/** A gun goes off: flash, tracer, the room jumps; at 22:03 the world slows and goes red. */
	void Shot(SimEvent e)
	{
		var shooter = _night.Agents[e.A];
		var killer = e.A == _night.ShooterIndex;
		_view.Act(e.A, "shoot");
		_sfx.Play(killer ? "shot" : "gunfire", killer ? 0 : -1, 0.95f + GD.Randf() * 0.1f);
		_view.Noise(WorldView.FromQ8(shooter.X, shooter.Y), 14);
		_view.MuzzleFlash(WorldView.At3(shooter, 0));
		var end = e.B >= 0 ? WorldView.At3(_night.Agents[e.B], 1.3f) : WorldView.Q8To3(e.X, e.Y, 1.3f);
		_view.Overlay.Beam(WorldView.At3(shooter, 1.4f), end, new Color(1f, 0.85f, 0.6f), 0.1f);
		if (IsHost(e.A)) _view.Shake(0.4f);
		if (e.B == _night.BodyIndex && !_shotSeen)
		{
			// 22:03. It slows, it lands, then black.
			_shotSeen = true;
			_catchTick = _night.Tick;
			_hud.Comms("");
			Interrupt();
			_view.Hurt(1f);
			_view.Shake(1f);
			_hud.SetWorldUiVisible(false);
			_slowUntil = Now + 0.9;
			GetTree().CreateTimer(0.9, true, false, true).Timeout += DeathCard;
		}
	}

	void Interrupt(string why = "")
	{
		if (_state == State.Skip) EndSkip(why);
		if (_state == State.Aim && _night.Ghost.Ejected <= 0) _state = State.Play;
	}

	bool IsHost(int agent) => _night.Ghost.Kind == HostKind.Agent && _night.Ghost.Index == agent;

	bool Visible(int agent)
	{
		var a = _night.Agents[agent];
		var p = _view.ScreenOfAgent(a, 1f);
		var r = GetViewport().GetVisibleRect();
		return IsHost(agent) || r.Grow(-20).HasPoint(p);
	}

	void DeathCard()
	{
		_music.Stinger("death");
		_hud.Card.Show("22:03", [$"[i]{_def.Briefing.LastWords}[/i]"], Caught, "", auto: 1.8);
	}

	/** Killed or purged: straight back to 22:03. Only dawn gets a card. */
	void LoopEnded(int why)
	{
		var end = (LoopEnd)why;
		if (end == LoopEnd.Footage) return;
		if (end == LoopEnd.Killed)
		{
			Restart("The mesh lost you in a dead body. 22:03 again.");
			return;
		}
		if (end == LoopEnd.Purged)
		{
			_sfx.Play("card");
			Restart("PURGED: the mesh burned you out. 22:03 again.");
			return;
		}
		_music.Stinger("dawn");
		var lines = new List<string> { "The AI wakes. The arcology holds its breath. Then it is 22:00 again." };
		lines.AddRange(_def.Briefing.LoopCard.Select(l => l.Replace("{loop}", (_meta.Loop + 1).ToString())));
		lines.Add($"[color=#73f2ff]You keep what you learned: {_meta.Known.Count} facts.[/color]");
		_hud.Card.Show("05:00", lines, () => Restart());
	}

	// ------------------------------------------------------------------ the 22:03 footage

	void BeginFootage()
	{
		_state = State.Footage;
		_footT = 0;
		_view.SetReplay(true);
		_hud.SetWorldUiVisible(false);
		_sfx.Hum(false);
		_music.Stinger("footage");
	}

	/** The recording plays at its own speed (15 frames a second, as recorded), then holds on the shooter. */
	void Footage()
	{
		var frames = _night.Footage;
		if (frames.Count == 0)
		{
			EndFootage();
			return;
		}
		var before = (int)(_footT * 15);
		_footT += GetProcessDeltaTime();
		var at = (int)(_footT * 15);
		var i = Math.Min(at, frames.Count - 1);
		var hold = at - (frames.Count - 1);
		Vector2? body = null, gunman = null;
		foreach (var a in frames[i])
		{
			if (a.Index == _night.BodyIndex) body = WorldView.FromQ8(a.X, a.Y);
			if (a.Index == _night.ShooterIndex) gunman = WorldView.FromQ8(a.X, a.Y);
		}
		var mark = hold > 0 && gunman is { } g ? g
			: body is { } b2 && gunman is { } g2 ? b2.Lerp(g2, 0.5f)
			: body ?? WorldView.CellCentre(_def.Opening.AgentMark);
		_view.Zoom(hold > 0 ? 2f : 1f);
		_view.ShowFootage(frames[i], mark, i * 2);
		var sec = _night.FootageClock[i];
		var blink = (int)(_footT * 1.5) % 2 == 0 ? "●" : " ";
		Vector2? tag = null;
		if (hold > 0)
			foreach (var a in frames[i])
				if (a.Index == _night.ShooterIndex) tag = _view.ScreenOf(WorldView.Q8To3(a.X, a.Y, -0.2f));
		_hud.Footage($"CAM RING-E   {blink} REC   {(22 * 60 + sec / 60) / 60 % 24:00}:{sec / 60 % 60:00}:{sec % 60:00}", tag, "▲ NO MESH SIGNATURE");
		if (before <= _night.FootageShotFrame && at > _night.FootageShotFrame)
		{
			_sfx.Play("shot", -6);
			_hud.Flash(0.7f);
			_view.Shake(0.6f);
		}
		if (hold > 30) EndFootage();
	}

	void EndFootage()
	{
		if (_state != State.Footage) return;
		_hud.Footage(null);
		_sfx.Hum(true);
		_sfx.Play("card");
		_view.SetReplay(false);
		_view.Zoom(1f);
		_state = State.Play;
		var b = _def.Briefing;
		_hud.Card.Show(b.DemoEndTitle, [.. b.DemoEndLines, "[color=#ffb840]THE SHOOTER HAS NO MESH SIGNATURE.[/color]"],
			() => _hud.SetWorldUiVisible(true), "press any key (R starts the night over)");
	}

	// ------------------------------------------------------------------ hints

	void Hints()
	{
		if (_hud.Card.Visible || _hud.Menu.Visible) return;
		var h = _state switch
		{
			State.Aim when _night.Ghost.Ejected > 0 => "Click someone · Space / A: hop out now",
			State.Aim => "Click / Space / A: hop · WASD / stick: choose · Esc / B: cancel",
			State.Skip => $"Waiting in the mesh until {(_skipUntil / 3600 + 22) % 24:00}:00… any key to stop",
			State.Footage => "Any key: skip",
			_ when _night.Ghost.InBody => "WASD move · Mouse aim · Esc menu",
			_ when _night.Ghost.Kind == HostKind.Camera => "A/D pan · Space hop · M mesh · R restart · Esc menu",
			_ => "WASD move · Mouse aim · Click attack · Space hop · E use · R restart · Esc menu",
		};
		_hud.Hint(h);
	}
}
