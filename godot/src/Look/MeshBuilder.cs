using System;
using System.Collections.Generic;
using Godot;

namespace Ghostline.Look;

/**
 * Builds low-poly meshes from coloured boxes, cylinders and quads, one surface per material key.
 * Flat normals and vertex colours: at this resolution, with banded light and outlines, simple
 * blocks read as hand-pixelled objects.
 */
public sealed class MeshBuilder
{
	readonly Dictionary<string, SurfaceTool> _surfaces = [];
	readonly List<string> _order = [];
	public Transform3D Xf = Transform3D.Identity;

	SurfaceTool S(string mat)
	{
		if (_surfaces.TryGetValue(mat, out var s)) return s;
		s = new SurfaceTool();
		s.Begin(Mesh.PrimitiveType.Triangles);
		_surfaces[mat] = s;
		_order.Add(mat);
		return s;
	}

	public bool Empty => _surfaces.Count == 0;

	/** One flat quad: a, b, c, d counter-clockwise seen from the front. */
	public void Quad(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector2? uv0 = null, Vector2? uv1 = null)
	{
		a = Xf * a; b = Xf * b; c = Xf * c; d = Xf * d;
		var n = (b - a).Cross(c - a).Normalized();
		var s = S(mat);
		var u0 = uv0 ?? Vector2.Zero;
		var u1 = uv1 ?? Vector2.One;
		void V(Vector3 p, Vector2 uv)
		{
			s.SetNormal(n);
			s.SetColor(col);
			s.SetUV(uv);
			s.AddVertex(p);
		}
		V(a, new Vector2(u0.X, u1.Y)); V(c, new Vector2(u1.X, u0.Y)); V(b, new Vector2(u1.X, u1.Y));
		V(a, new Vector2(u0.X, u1.Y)); V(d, new Vector2(u0.X, u0.Y)); V(c, new Vector2(u1.X, u0.Y));
	}

	/** An axis-aligned box from min to max (in the builder's current transform). */
	public void Box(string mat, Vector3 min, Vector3 max, Color col, bool bottom = false, Color? top = null)
	{
		var (x0, y0, z0) = (min.X, min.Y, min.Z);
		var (x1, y1, z1) = (max.X, max.Y, max.Z);
		var t = top ?? col.Lightened(0.08f);
		Quad(mat, new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0), t);            // top
		Quad(mat, new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), col);          // south (+z)
		Quad(mat, new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), col.Darkened(0.12f)); // north
		Quad(mat, new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), col.Darkened(0.05f)); // east
		Quad(mat, new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), col.Darkened(0.05f)); // west
		if (bottom) Quad(mat, new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), col.Darkened(0.3f));
	}

	/** A box given by centre and size. */
	public void BoxC(string mat, Vector3 centre, Vector3 size, Color col, Color? top = null) =>
		Box(mat, centre - size / 2, centre + size / 2, col, top: top);

	/** An upright cylinder (or cone, with a different top radius), flat-shaded. */
	public void Cylinder(string mat, Vector3 baseCentre, float r0, float r1, float h, int seg, Color col, bool cap = true)
	{
		for (var i = 0; i < seg; i++)
		{
			var a0 = Mathf.Tau * i / seg;
			var a1 = Mathf.Tau * (i + 1) / seg;
			var p0 = baseCentre + new Vector3(MathF.Cos(a0) * r0, 0, MathF.Sin(a0) * r0);
			var p1 = baseCentre + new Vector3(MathF.Cos(a1) * r0, 0, MathF.Sin(a1) * r0);
			var q0 = baseCentre + new Vector3(MathF.Cos(a0) * r1, h, MathF.Sin(a0) * r1);
			var q1 = baseCentre + new Vector3(MathF.Cos(a1) * r1, h, MathF.Sin(a1) * r1);
			Quad(mat, p1, p0, q0, q1, col);
			if (cap && r1 > 0.001f)
			{
				var top = baseCentre + new Vector3(0, h, 0);
				Quad(mat, top, q1, q0, top, col.Lightened(0.1f));
			}
		}
	}

	/** Commit into an ArrayMesh; `material` maps each key to its material. */
	public ArrayMesh Commit(Func<string, Material> material)
	{
		var mesh = new ArrayMesh();
		foreach (var key in _order)
		{
			var s = _surfaces[key];
			s.Index();
			s.Commit(mesh);
			mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material(key));
		}
		return mesh;
	}
}
