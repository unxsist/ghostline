using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Look;
using Ghostline.Sim;
using Godot;

namespace Ghostline.View;

/**
 * What's drawn into the world but isn't in it: everyone's vision cone on the floor (always shown),
 * sound rings, and when you aim a hop, the mesh: every mind in reach lit as a node, the links you
 * could jump along, the one you've picked burning brightest. Flat fills and one-texel lines, unlit,
 * added after the post pass.
 */
public partial class Marks : MeshInstance3D
{
	readonly ImmediateMesh _im = new();
	Night? _night;
	public bool Aiming;
	/** Where people are drawn this frame (between ticks); cones and lines start there too. */
	public WorldView? View;
	public List<HopTarget> Targets = [];
	public int Selected = -1;
	readonly List<(Vector3 At, float Radius, float Age)> _rings = [];
	readonly List<(Vector3 From, Vector3 To, Color Col, float Dur, float Age)> _beams = [];

	/** A streak of light along a line: a tracer, or your mind jumping from one head to the next. */
	public void Beam(Vector3 from, Vector3 to, Color col, float duration) => _beams.Add((from, to, col, duration, 0));
	float _t;

	public Marks()
	{
		Mesh = _im;
		MaterialOverride = Shaders.Mark();
		CastShadow = ShadowCastingSetting.Off;
		ExtraCullMargin = 16384;
	}

	public void Bind(Night night)
	{
		_night = night;
		_rings.Clear();
	}

	/** A sound, as a ring on the floor: capped at six metres (a hint of how loud, not a map of who heard). */
	public void Ring(Vector3 at, float radius) => _rings.Add((at, Math.Min(radius, 6f), 0));

	/** The point a hop target is drawn at (world pixels on the sim plane). */
	public static Vector2 TargetPos(Night n, HopTarget t) => t.Kind == HostKind.Camera
		? WorldView.CellCentre(n.World.Cameras[t.Index].At)
		: WorldView.FromQ8(n.Agents[t.Index].X, n.Agents[t.Index].Y);

	Vector3 Pos(Agent a, float h) => View?.PosOf(a.Index, h) ?? WorldView.Q8To3(a.X, a.Y, h);

	public static Vector3 Target3(Night n, HopTarget t) => t.Kind == HostKind.Camera
		? new Vector3(n.World.Cameras[t.Index].At.X + 0.5f, 2.35f, n.World.Cameras[t.Index].At.Y + 0.5f)
		: WorldView.Q8To3(n.Agents[t.Index].X, n.Agents[t.Index].Y, 1.62f);

	public void Draw(double delta)
	{
		_t += (float)delta;
		_im.ClearSurfaces();
		if (_night is not { } n) return;
		var tris = new List<(Vector3, Color)>();
		var lines = new List<(Vector3, Color)>();

		if (n.Phase == Phase.Night && !Aiming)
			foreach (var a in n.Agents)
			{
				if (a.Kind != AgentKind.Resident || a.Mode is Mode.Possessed or Mode.Down or Mode.Gone or Mode.Dazed) continue;
				var (range, half) = n.SightOf(a);
				var guard = a.Role == "security";
				// Red means they're drawing on someone; a guard running down a noise stays amber.
				var sus = a.Mode == Mode.Engage && a.Target >= 0 ? 1f : a.Mode == Mode.Engage ? 0.3f : a.Suspicion / 1000f;
				var col = (guard ? new Color(0.95f, 0.45f, 0.08f) : new Color(0.35f, 0.4f, 0.55f)).Lerp(new Color(0.95f, 0.1f, 0.08f), Math.Min(1f, sus * 1.4f));
				Cone(n, tris, lines, Pos(a, 0), a.Facing, range, half, col, 0.5f + Math.Min(sus, 0.5f) * 0.6f);
			}

		// A guard about to fire: a red line from the gun to whoever it's on, blinking, then solid once the aim locks.
		foreach (var a in n.Agents)
		{
			if (a.Mode != Mode.Engage || a.Target < 0 || a.Target >= n.Agents.Count || a.AimTimer <= 0) continue;
			var locked = a.AimTimer <= Night.AimLockTicks;
			if (!locked && (int)(_t * 16) % 2 == 1) continue;
			var red = new Color(1f, 0.08f, 0.06f);
			var from = Pos(a, 1.35f);
			var to = Pos(n.Agents[a.Target], 1.3f);
			lines.Add((from, red));
			lines.Add((to, red));
			lines.Add((from + new Vector3(0, 0.035f, 0), red));
			lines.Add((to + new Vector3(0, 0.035f, 0), red));
			Circle(lines, new Vector3(to.X, 0.05f, to.Z), locked ? 0.4f : 0.6f, red, 16);
		}

		// Guns on the floor glint for whoever could pick one up.
		if (n.Host is { Armed: false } && !n.Ghost.InBody)
			foreach (var g in n.Guns)
				Circle(lines, WorldView.Q8To3(g.X, g.Y, 0.05f), 0.32f + 0.06f * MathF.Sin(_t * 6f), new Color(0.95f, 0.55f, 0.05f), 12);
		if (n.Ghost.Kind == HostKind.Camera)
		{
			var cam = n.World.Cameras[n.Ghost.Index];
			Cone(n, tris, lines, new Vector3(cam.At.X + 0.5f, 0, cam.At.Y + 0.5f), n.CameraFacing[n.Ghost.Index], Night.CameraRange, Night.CameraHalfCone, new Color(0.35f, 0.95f, 1f), 0.1f);
		}

		for (var i = _rings.Count - 1; i >= 0; i--)
		{
			var (at, radius, age) = _rings[i];
			age += (float)delta;
			if (age > 0.8f) { _rings.RemoveAt(i); continue; }
			_rings[i] = (at, radius, age);
			var k = age / 0.8f;
			Circle(lines, at + new Vector3(0, 0.05f, 0), radius * (0.2f + 0.8f * k), new Color(0.95f, 0.6f, 0.15f, MathF.Ceiling((1f - k) * 3f) / 3f * 0.8f), 40);
		}

		for (var i = _beams.Count - 1; i >= 0; i--)
		{
			var (from, to, col, dur, age) = _beams[i];
			age += (float)delta;
			if (age > dur * 1.6f) { _beams.RemoveAt(i); continue; }
			_beams[i] = (from, to, col, dur, age);
			var head = Math.Min(1f, age / dur);
			var tail = Math.Max(0f, (age - dur * 0.6f) / dur);
			const int segs = 24;
			for (var s = 0; s < segs; s++)
			{
				var k0 = (float)s / segs;
				var k1 = (float)(s + 1) / segs;
				if (k1 < tail || k0 > head) continue;
				var arc0 = MathF.Sin(MathF.PI * k0) * 0.5f;
				var arc1 = MathF.Sin(MathF.PI * k1) * 0.5f;
				var bright = 1f - Math.Clamp((head - k1) * 2f, 0f, 0.7f);
				lines.Add((from.Lerp(to, k0) + new Vector3(0, arc0, 0), new Color(col, bright)));
				lines.Add((from.Lerp(to, k1) + new Vector3(0, arc1, 0), new Color(col, bright)));
			}
			if (head < 1f) Node(tris, from.Lerp(to, head) + new Vector3(0, MathF.Sin(MathF.PI * head) * 0.5f, 0), 0.12f, col, 1f);
		}

		if (Aiming)
		{
			var eye = n.Ghost.Kind == HostKind.Camera
				? new Vector3(n.World.Cameras[n.Ghost.Index].At.X + 0.5f, 2.35f, n.World.Cameras[n.Ghost.Index].At.Y + 0.5f)
				: n.Host is { } h ? WorldView.Q8To3(h.X, h.Y, 1.62f) : Vector3.Zero;
			Node(tris, eye, 0.16f, new Color(0.4f, 1f, 1f), 1f);
			for (var i = 0; i < Targets.Count; i++)
			{
				var t = Targets[i];
				var p = Target3(n, t);
				var col = t.Odds switch
				{
					HopOdds.Clean => new Color(0.35f, 1f, 1f),
					HopOdds.Struggle => new Color(1f, 0.65f, 0.2f),
					_ => new Color(1f, 0.25f, 0.25f),
				};
				var sel = i == Selected;
				var pulse = 0.75f + 0.25f * MathF.Sin(_t * 8f + i);
				// The link: a dashed line through the mesh, solid for the one you've picked.
				var segs = 18;
				for (var s = 0; s < segs; s++)
				{
					if (!sel && (s + (int)(_t * 10)) % 3 == 0) continue;
					var a0 = eye.Lerp(p, (float)s / segs) + new Vector3(0, MathF.Sin(MathF.PI * s / segs) * 0.6f, 0);
					var a1 = eye.Lerp(p, (float)(s + 1) / segs) + new Vector3(0, MathF.Sin(MathF.PI * (s + 1) / segs) * 0.6f, 0);
					lines.Add((a0, new Color(col, sel ? 1f : 0.55f)));
					lines.Add((a1, new Color(col, sel ? 1f : 0.55f)));
				}
				Node(tris, p, sel ? 0.2f : 0.13f, col, sel ? 1f : pulse);
				if (sel) Circle(lines, new Vector3(p.X, 0.05f, p.Z), 0.6f + 0.1f * MathF.Sin(_t * 6f), col, 24);
				if (t.Odds == HopOdds.LockedOut)
				{
					lines.Add((p + new Vector3(-0.25f, 0.45f, 0), col)); lines.Add((p + new Vector3(0.25f, 0.95f, 0), col));
					lines.Add((p + new Vector3(-0.25f, 0.95f, 0), col)); lines.Add((p + new Vector3(0.25f, 0.45f, 0), col));
				}
			}
		}

		if (tris.Count > 0)
		{
			_im.SurfaceBegin(Mesh.PrimitiveType.Triangles);
			foreach (var (v, c) in tris) { _im.SurfaceSetColor(c); _im.SurfaceAddVertex(v); }
			_im.SurfaceEnd();
		}
		if (lines.Count > 0)
		{
			_im.SurfaceBegin(Mesh.PrimitiveType.Lines);
			foreach (var (v, c) in lines) { _im.SurfaceSetColor(c); _im.SurfaceAddVertex(v); }
			_im.SurfaceEnd();
		}
	}

	/** A vision cone on the floor, clipped where walls block sight. */
	static void Cone(Night n, List<(Vector3, Color)> tris, List<(Vector3, Color)> lines, Vector3 eye, int facing, int range, int half, Color col, float alpha)
	{
		const int rays = 16;
		var pts = new List<Vector3>();
		for (var r = 0; r <= rays; r++)
		{
			var brads = facing - half + 2 * half * r / rays;
			var ang = brads / 256f * Mathf.Tau;
			var dir = new Vector3(MathF.Cos(ang), 0, -MathF.Sin(ang));
			var end = eye;
			for (var s = 0.3f; s <= range; s += 0.2f)
			{
				var p = eye + dir * s;
				var c = new Cell((int)MathF.Floor(p.X), (int)MathF.Floor(p.Z));
				if (Ghostline.Sim.Floor.BlocksSight(n.Floor[c]) && !n.OpenDoorAt(c)) break;
				end = p;
			}
			pts.Add(end + new Vector3(0, 0.04f, 0));
		}
		// Two flat steps: a faint fill and a brighter edge one texel wide.
		var e = eye + new Vector3(0, 0.04f, 0);
		var fill = new Color(col, alpha * 0.16f);
		var rim = new Color(col, Math.Min(0.9f, alpha * 1.2f));
		for (var i = 0; i < pts.Count - 1; i++)
		{
			tris.Add((e, fill));
			tris.Add((pts[i], fill));
			tris.Add((pts[i + 1], fill));
			lines.Add((pts[i], rim));
			lines.Add((pts[i + 1], rim));
		}
		lines.Add((e, rim)); lines.Add((pts[0], rim));
		lines.Add((e, rim)); lines.Add((pts[^1], rim));
	}

	static void Circle(List<(Vector3, Color)> lines, Vector3 c, float r, Color col, int seg)
	{
		for (var i = 0; i < seg; i++)
		{
			var a0 = Mathf.Tau * i / seg;
			var a1 = Mathf.Tau * (i + 1) / seg;
			lines.Add((c + new Vector3(MathF.Cos(a0) * r, 0, MathF.Sin(a0) * r), col));
			lines.Add((c + new Vector3(MathF.Cos(a1) * r, 0, MathF.Sin(a1) * r), col));
		}
	}

	/** A mind in the mesh: a little glowing diamond. */
	static void Node(List<(Vector3, Color)> tris, Vector3 p, float s, Color col, float a)
	{
		var c = new Color(col, a);
		Vector3[] d = [new(0, s, 0), new(s, 0, 0), new(0, -s, 0), new(-s, 0, 0), new(0, 0, s), new(0, 0, -s)];
		void T(Vector3 x, Vector3 y, Vector3 z) { tris.Add((p + x, c)); tris.Add((p + y, c)); tris.Add((p + z, c)); }
		T(d[0], d[1], d[4]); T(d[0], d[4], d[3]); T(d[0], d[3], d[5]); T(d[0], d[5], d[1]);
		T(d[2], d[4], d[1]); T(d[2], d[3], d[4]); T(d[2], d[5], d[3]); T(d[2], d[1], d[5]);
	}
}
