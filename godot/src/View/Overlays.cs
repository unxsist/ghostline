using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Sim;
using Godot;

namespace Ghostline.View;

/** Everyone's vision cones on the floor, always visible: white for staff, amber for security, red as suspicion grows. */
public partial class ConeDraw : Node2D
{
	Night? _night;

	public void Bind(Night night) => _night = night;

	public override void _Draw()
	{
		if (_night is not { } n || n.Phase != Phase.Night) return;
		foreach (var a in n.Agents)
		{
			if (a.Kind != AgentKind.Resident || a.Mode is Mode.Possessed or Mode.Down or Mode.Gone or Mode.Dazed) continue;
			var (range, half) = n.SightOf(a);
			var guard = a.Role == "security";
			var sus = a.Suspicion / 1000f;
			var baseCol = guard ? new Color(1.0f, 0.72f, 0.25f) : new Color(0.75f, 0.85f, 1.0f);
			var col = baseCol.Lerp(new Color(1.0f, 0.2f, 0.15f), Math.Min(1f, sus * 1.4f));
			DrawCone(n, WorldView.FromQ8(a.X, a.Y), a.Facing, range, half, col, 0.07f + sus * 0.18f);
		}
		if (n.Ghost.Kind == HostKind.Camera)
		{
			var cam = n.World.Cameras[n.Ghost.Index];
			DrawCone(n, WorldView.CellCentre(cam.At), n.CameraFacing[n.Ghost.Index], Night.CameraRange, Night.CameraHalfCone, new Color(0.45f, 0.95f, 1.0f), 0.10f);
		}
	}

	/** A cone clipped by walls: rays marched across the grid until something blocks sight. */
	void DrawCone(Night n, Vector2 eye, int facing, int range, int half, Color col, float alpha)
	{
		const int rays = 14;
		var pts = new List<Vector2> { eye };
		var f = n.Floor;
		for (var r = 0; r <= rays; r++)
		{
			var brads = facing - half + 2 * half * r / rays;
			var ang = brads / 256f * MathF.Tau;
			var dir = new Vector2(MathF.Cos(ang), -MathF.Sin(ang));
			var end = eye;
			for (var s = 4f; s <= range * WorldView.Px; s += 3f)
			{
				var p = eye + dir * s;
				var c = new Cell((int)MathF.Floor(p.X / WorldView.Px), (int)MathF.Floor(p.Y / WorldView.Px));
				var t = f[c];
				if (SimFloorSight(t) && !n.OpenDoorAt(c)) break;
				end = p;
			}
			pts.Add(end);
		}
		DrawColoredPolygon([.. pts], new Color(col, alpha));
		DrawPolyline([.. pts.GetRange(1, pts.Count - 1)], new Color(col, alpha * 2.2f), 1f);
	}

	static bool SimFloorSight(Tile t) => Ghostline.Sim.Floor.BlocksSight(t);
}

/** Hop aiming, sound rings, and other marks drawn over the world. */
public partial class OverlayDraw : Node2D
{
	Night? _night;
	public bool Aiming;
	public List<HopTarget> Targets = [];
	public int Selected = -1;
	readonly List<(Vector2 At, float Radius, float Age)> _rings = [];

	public void Bind(Night night)
	{
		_night = night;
		_rings.Clear();
	}

	public void Ring(Vector2 at, float radius) => _rings.Add((at, radius, 0));

	public override void _Process(double delta)
	{
		for (var i = _rings.Count - 1; i >= 0; i--)
		{
			var r = _rings[i];
			r.Age += (float)delta;
			if (r.Age > 1.2f) _rings.RemoveAt(i);
			else _rings[i] = r;
		}
		if (_rings.Count > 0) QueueRedraw();
	}

	public static Vector2 TargetPos(Night n, HopTarget t) => t.Kind == HostKind.Camera
		? WorldView.CellCentre(n.World.Cameras[t.Index].At) + new Vector2(0, -6)
		: WorldView.FromQ8(n.Agents[t.Index].X, n.Agents[t.Index].Y) + new Vector2(0, -12);

	public override void _Draw()
	{
		foreach (var (at, radius, age) in _rings)
		{
			var k = age / 1.2f;
			DrawArc(at, radius * (0.25f + 0.75f * k), 0, MathF.Tau, 48, new Color(1f, 0.9f, 0.6f, 0.6f * (1 - k)), 1f);
		}
		if (_night is not { } n || !Aiming) return;
		var eye = n.Ghost.Kind == HostKind.Camera ? WorldView.CellCentre(n.World.Cameras[n.Ghost.Index].At)
			: n.Host is { } h ? WorldView.FromQ8(h.X, h.Y) + new Vector2(0, -14) : Vector2.Zero;
		DrawCircle(eye, 3, new Color(0.45f, 0.95f, 1f, 0.9f));
		for (var i = 0; i < Targets.Count; i++)
		{
			var t = Targets[i];
			var p = TargetPos(n, t);
			var col = t.Odds switch
			{
				HopOdds.Clean => new Color(0.45f, 0.95f, 1f),
				HopOdds.Struggle => new Color(1f, 0.7f, 0.25f),
				_ => new Color(1f, 0.3f, 0.3f),
			};
			var sel = i == Selected;
			DrawDashedLine(eye, p, new Color(col, sel ? 0.9f : 0.35f), 1f, sel ? 2f : 4f);
			if (t.Odds == HopOdds.LockedOut)
			{
				DrawLine(p + new Vector2(-4, -4), p + new Vector2(4, 4), col, 1f);
				DrawLine(p + new Vector2(-4, 4), p + new Vector2(4, -4), col, 1f);
			}
			else if (t.Odds == HopOdds.Struggle) DrawPolyline([p + new Vector2(-5, 0), p + new Vector2(-2, -3), p + new Vector2(1, 2), p + new Vector2(5, -2)], col, 1f);
			if (t.Kind == HostKind.Camera) DrawRect(new Rect2(p - new Vector2(5, 4), new Vector2(10, 8)), col, false, 1f);
			else DrawArc(p, sel ? 8 : 6, 0, MathF.Tau, 20, col, 1f);
			if (sel) DrawArc(p, 11, 0, MathF.Tau, 24, new Color(col, 0.5f), 1f);
		}
	}
}
