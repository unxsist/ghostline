using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Look.People;

/** Which bones a vertex follows: all of A, blended toward B by T. */
public readonly record struct Bind(int A, int B, float T)
{
	public static Bind Rigid(int bone) => new(bone, bone, 0);
}

/**
 * One horizontal ring of a loft: a centre, two radii (an ellipse) and a colour. `Front` and `Back`
 * raise (or drop) the front and back of the ring, for hairlines, collars and hems; `Fall` shapes how
 * quickly that lift falls off around the sides.
 */
public readonly record struct Ring(Vector3 C, float Rx, float Rz, Color Col, float Front = 0, float Back = 0, float Fall = 2);

/**
 * Builds a skinned low-poly person: lofted rings (rounded limbs, torso, head, hair), blocks and flat
 * decals, one surface per material key. Every vertex asks `Binder` which bones it follows, so a part
 * can be rigid (a hand) or bend across a joint (a knee, a skirt, a coat tail). Smooth lofts keep
 * their normals continuous, so the post pass draws creases only where a real edge is.
 */
public sealed class BodyMesh
{
	sealed class Surface
	{
		public readonly List<Vector3> P = [];
		public readonly List<Vector3> N = [];
		public readonly List<Color> C = [];
		public readonly List<int> B = [];
		public readonly List<float> W = [];
		public readonly List<int> I = [];
	}

	readonly Dictionary<string, Surface> _surfaces = [];
	readonly List<string> _order = [];
	public Func<Vector3, Bind> Binder = _ => Bind.Rigid(0);
	public int Triangles { get; private set; }

	Surface S(string mat)
	{
		if (_surfaces.TryGetValue(mat, out var s)) return s;
		_surfaces[mat] = s = new Surface();
		_order.Add(mat);
		return s;
	}

	int Vert(Surface s, Vector3 p, Vector3 n, Color c)
	{
		var b = Binder(p);
		s.P.Add(p);
		s.N.Add(n);
		s.C.Add(c);
		if (b.T <= 0.001f || b.A == b.B)
		{
			s.B.Add(b.A); s.B.Add(0); s.B.Add(0); s.B.Add(0);
			s.W.Add(1); s.W.Add(0); s.W.Add(0); s.W.Add(0);
		}
		else
		{
			var t = Math.Clamp(b.T, 0f, 1f);
			s.B.Add(b.A); s.B.Add(b.B); s.B.Add(0); s.B.Add(0);
			s.W.Add(1 - t); s.W.Add(t); s.W.Add(0); s.W.Add(0);
		}
		return s.P.Count - 1;
	}

	/** a, b, c counter-clockwise seen from the front (Godot's front faces wind the other way). */
	void Tri(Surface s, int a, int b, int c)
	{
		s.I.Add(a); s.I.Add(c); s.I.Add(b);
		Triangles++;
	}

	/**
	 * A flat polygon (a fan), turned to face `outward`. Decals (eyes, lapels, badges) are polygons
	 * laid a few millimetres off a surface.
	 */
	public void Poly(string mat, Color col, Vector3 outward, params Vector3[] p)
	{
		var n = (p[1] - p[0]).Cross(p[2] - p[0]);
		if (n.LengthSquared() < 1e-12f) return;
		n = n.Normalized();
		if (n.Dot(outward) < 0)
		{
			Array.Reverse(p);
			n = -n;
		}
		var s = S(mat);
		var i0 = Vert(s, p[0], n, col);
		var prev = Vert(s, p[1], n, col);
		for (var k = 2; k < p.Length; k++)
		{
			var cur = Vert(s, p[k], n, col);
			Tri(s, i0, prev, cur);
			prev = cur;
		}
	}

	/**
	 * A six-faced block from eight corners: the bottom four, then the top four, each going around
	 * the same way. Faces turn away from the block's centre, so the order's handedness doesn't matter.
	 */
	public void Hexa(string mat, Color col, Vector3[] c, Color? top = null, bool bottom = false)
	{
		var centre = Vector3.Zero;
		foreach (var v in c) centre += v;
		centre /= 8;
		void Face(int a, int b, int cc, int d, Color k)
		{
			var mid = (c[a] + c[b] + c[cc] + c[d]) / 4;
			Poly(mat, k, mid - centre, c[a], c[b], c[cc], c[d]);
		}
		// Flat colour: the person shader's three tones do the shading.
		Face(4, 5, 6, 7, top ?? col);
		if (bottom) Face(0, 3, 2, 1, col);
		Face(0, 1, 5, 4, col);
		Face(1, 2, 6, 5, col);
		Face(2, 3, 7, 6, col);
		Face(3, 0, 4, 7, col);
	}

	/** An axis-aligned block. */
	public void Box(string mat, Vector3 min, Vector3 max, Color col, Color? top = null, bool bottom = false) =>
		Hexa(mat, col,
		[
			new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(min.X, min.Y, max.Z),
			new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z),
		], top, bottom);

	/** A block given by centre and size. */
	public void BoxC(string mat, Vector3 centre, Vector3 size, Color col, Color? top = null) =>
		Box(mat, centre - size / 2, centre + size / 2, col, top);

	/** Where a ring puts the vertex at angle `a` (0 is the front, +Z; a quarter turn is +X). */
	public static Vector3 At(in Ring r, float a)
	{
		var sa = MathF.Sin(a);
		var ca = MathF.Cos(a);
		var k = r.Fall == 2 ? ca * ca : MathF.Pow(MathF.Abs(ca), r.Fall);
		var lift = ca >= 0 ? r.Front * k : r.Back * k;
		return new Vector3(r.C.X + sa * r.Rx, r.C.Y + lift, r.C.Z + ca * r.Rz);
	}

	/** A point on a loft's polygon surface (not the ideal ellipse): for laying decals flush. */
	public static Vector3 OnLoft(in Ring lo, in Ring hi, float t, float a, int seg, float phase)
	{
		var step = Mathf.Tau / seg;
		var k = MathF.Floor((a - phase) / step);
		var a0 = phase + k * step;
		var u = (a - a0) / step;
		var p0 = At(lo, a0).Lerp(At(lo, a0 + step), u);
		var p1 = At(hi, a0).Lerp(At(hi, a0 + step), u);
		return p0.Lerp(p1, t);
	}

	/**
	 * A loft through rings (listed bottom to top): `seg` sides, all the way round or over an arc
	 * from `arc0` to `arc1` (radians, 0 at the front). Smooth lofts share normals; flat ones show
	 * their facets. `lining` adds the inside faces in that colour (open coats and hoods).
	 */
	public void Loft(string mat, IReadOnlyList<Ring> rings, int seg, bool smooth = true, float phase = 0,
		float arc0 = 0, float arc1 = 0, bool capTop = false, bool capBottom = false, Color? lining = null, float jitter = 0)
	{
		var closed = arc1 <= arc0;
		var cols = closed ? seg : seg + 1;
		var nr = rings.Count;
		var g = new Vector3[nr, cols];
		for (var i = 0; i < nr; i++)
			for (var j = 0; j < cols; j++)
			{
				var a = closed ? phase + Mathf.Tau * j / seg : arc0 + (arc1 - arc0) * j / seg;
				var p = At(rings[i], a);
				if (jitter > 0 && i > 0 && i < nr - 1)
				{
					var h = MathF.Sin(i * 12.9898f + j * 78.233f) * 43758.5453f;
					var k = 1f + (h - MathF.Floor(h) - 0.5f) * 2f * jitter;
					p = new Vector3(rings[i].C.X + (p.X - rings[i].C.X) * k, p.Y, rings[i].C.Z + (p.Z - rings[i].C.Z) * k);
				}
				g[i, j] = p;
			}

		// Face normals, turned to point away from the axis.
		var quads = seg;
		var fn = new Vector3[Math.Max(0, nr - 1), quads];
		for (var i = 0; i < nr - 1; i++)
			for (var j = 0; j < quads; j++)
			{
				var j1 = (j + 1) % cols;
				var a = g[i, j]; var b = g[i, j1]; var c = g[i + 1, j1]; var d = g[i + 1, j];
				var n = (b - a).Cross(c - a) + (c - a).Cross(d - a);
				var mid = (a + b + c + d) / 4;
				var axis = rings[i].C.Lerp(rings[i + 1].C, 0.5f);
				var outward = new Vector3(mid.X - axis.X, 0, mid.Z - axis.Z);
				if (outward.LengthSquared() < 1e-8f) outward = new Vector3(0, 1, 0);
				if (n.Dot(outward) < 0) n = -n;
				fn[i, j] = n.LengthSquared() > 1e-12f ? n.Normalized() : outward.Normalized();
			}

		Emit(false);
		if (lining is { } lc) Emit(true);

		void Emit(bool inside)
		{
			var s = S(mat);
			var flip = inside ? -1f : 1f;
			Vector3 Off(Vector3 p, Vector3 n) => inside ? p - n * 0.006f : p;
			Color Col(int i) => inside ? lining!.Value : rings[i].Col;
			if (smooth)
			{
				var idx = new int[nr, cols];
				for (var i = 0; i < nr; i++)
					for (var j = 0; j < cols; j++)
					{
						var n = Vector3.Zero;
						for (var di = -1; di <= 0; di++)
							for (var dj = -1; dj <= 0; dj++)
							{
								var qi = i + di;
								var qj = j + dj;
								if (closed) qj = (qj + quads) % quads;
								if (qi < 0 || qi >= nr - 1 || qj < 0 || qj >= quads) continue;
								n += fn[qi, qj];
							}
						n = n.LengthSquared() > 1e-12f ? n.Normalized() : Vector3.Up;
						idx[i, j] = Vert(s, Off(g[i, j], n), n * flip, Col(i));
					}
				for (var i = 0; i < nr - 1; i++)
					for (var j = 0; j < quads; j++)
					{
						var j1 = (j + 1) % cols;
						Quad(s, idx[i, j], idx[i, j1], idx[i + 1, j1], idx[i + 1, j], g[i, j], g[i, j1], g[i + 1, j1], g[i + 1, j], fn[i, j] * flip);
					}
			}
			else
			{
				for (var i = 0; i < nr - 1; i++)
					for (var j = 0; j < quads; j++)
					{
						var j1 = (j + 1) % cols;
						var n = fn[i, j];
						var a = Vert(s, Off(g[i, j], n), n * flip, Col(i));
						var b = Vert(s, Off(g[i, j1], n), n * flip, Col(i));
						var c = Vert(s, Off(g[i + 1, j1], n), n * flip, Col(i + 1));
						var d = Vert(s, Off(g[i + 1, j], n), n * flip, Col(i + 1));
						Quad(s, a, b, c, d, g[i, j], g[i, j1], g[i + 1, j1], g[i + 1, j], n * flip);
					}
			}
		}

		if (capTop) Cap(nr - 1, Vector3.Up);
		if (capBottom) Cap(0, Vector3.Down);

		void Cap(int i, Vector3 dir)
		{
			var pts = new Vector3[cols];
			for (var j = 0; j < cols; j++) pts[j] = g[i, j];
			var centre = Vector3.Zero;
			foreach (var p in pts) centre += p;
			centre /= cols;
			var col = rings[i].Col;
			for (var j = 0; j < (closed ? cols : cols - 1); j++)
			{
				var a = pts[j];
				var b = pts[(j + 1) % cols];
				if ((a - b).LengthSquared() < 1e-10f) continue;
				Poly(mat, col, dir, centre, a, b);
			}
		}
	}

	/** A quad from four indices (CCW from outside), dropping the degenerate half at a pole. */
	void Quad(Surface s, int a, int b, int c, int d, Vector3 pa, Vector3 pb, Vector3 pc, Vector3 pd, Vector3 n)
	{
		Half(a, b, c, pa, pb, pc);
		Half(a, c, d, pa, pc, pd);
		void Half(int i, int j, int k, Vector3 pi, Vector3 pj, Vector3 pk)
		{
			var tn = (pj - pi).Cross(pk - pi);
			if (tn.LengthSquared() < 1e-14f) return;
			if (tn.Dot(n) >= 0) Tri(s, i, j, k);
			else Tri(s, i, k, j);
		}
	}

	/**
	 * Commit into an ArrayMesh with bones and weights; `material` maps each key to its material, and
	 * keys that map to the same material share one surface (one draw).
	 */
	public ArrayMesh Commit(Func<string, Material> material)
	{
		var mesh = new ArrayMesh();
		var groups = new List<(Material M, Surface S)>();
		foreach (var key in _order)
		{
			var k = _surfaces[key];
			if (k.I.Count == 0) continue;
			var m = material(key);
			var at = groups.FindIndex(g => g.M == m);
			if (at < 0)
			{
				groups.Add((m, k));
				continue;
			}
			var into = groups[at].S;
			var o = into.P.Count;
			into.P.AddRange(k.P); into.N.AddRange(k.N); into.C.AddRange(k.C); into.B.AddRange(k.B); into.W.AddRange(k.W);
			foreach (var i in k.I) into.I.Add(i + o);
		}
		foreach (var (m, s) in groups)
		{
			var arrays = new Godot.Collections.Array();
			arrays.Resize((int)Mesh.ArrayType.Max);
			arrays[(int)Mesh.ArrayType.Vertex] = s.P.ToArray();
			arrays[(int)Mesh.ArrayType.Normal] = s.N.ToArray();
			arrays[(int)Mesh.ArrayType.Color] = s.C.ToArray();
			arrays[(int)Mesh.ArrayType.Bones] = s.B.ToArray();
			arrays[(int)Mesh.ArrayType.Weights] = s.W.ToArray();
			arrays[(int)Mesh.ArrayType.Index] = s.I.ToArray();
			mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
			mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, m);
		}
		return mesh;
	}
}
