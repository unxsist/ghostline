using System;
using System.Collections.Generic;
using Ghostline.Core;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Look;

/**
 * The painted look: isometric pixel art in the hand-made tradition, built from 3D. Every surface is
 * flat colour in three face tones (tops lightest, faces to the camera's left a step down, faces to
 * its right another), light is painted on (a map baked once from the floor plan: pools under each
 * lamp in two or three clean rings, darker bands where floors meet back walls and under furniture),
 * nothing moves the light, and the post pass outlines every silhouette in near-black. Each area has
 * its own colour; each role wears its own.
 */
public static class Paint
{
	/** The colour treatments from the bake-off; Mixed (clean walls, floors in the area's colour) won. */
	public enum Style { Mixed, Clean, Bold, Steel }

	public static Style Current = Main.Args.GetValueOrDefault("style", "m") switch
	{
		"a" => Style.Clean,
		"b" => Style.Bold,
		"c" => Style.Steel,
		_ => Style.Mixed,
	};

	/** An area's colours: its key hue, floor, wall face, wall trim (wainscot, door frames), and the colour of its light. */
	public readonly record struct Zone(Color Key, Color Floor, Color Wall, Color Trim, Color Light);

	static readonly Dictionary<string, Color> Keys = new()
	{
		["lobby"] = new(0.95f, 0.66f, 0.2f),       // amber
		["ring"] = new(0.3f, 0.82f, 0.92f),        // cyan over white stone
		["open_office"] = new(0.4f, 0.85f, 0.66f), // mint (blue is the staff's)
		["exec_a"] = new(0.86f, 0.72f, 0.42f),     // walnut and gold
		["exec_b"] = new(0.86f, 0.72f, 0.42f),
		["director"] = new(0.9f, 0.78f, 0.36f),
		["meeting"] = new(0.98f, 0.84f, 0.3f),     // yellow
		["server"] = new(0.25f, 0.85f, 0.45f),     // green
		["security"] = new(0.92f, 0.25f, 0.22f),   // red
		["washroom"] = new(0.35f, 0.85f, 0.8f),    // aqua
		["janitor"] = new(0.98f, 0.55f, 0.15f),    // orange
		["break_room"] = new(0.98f, 0.45f, 0.35f), // coral
		["stairwell"] = new(0.62f, 0.64f, 0.7f),   // concrete grey
		["archive"] = new(0.62f, 0.42f, 0.9f),     // violet
	};

	static Color Mix(Color a, Color b, float t) => a.Lerp(b, t);

	public static Zone ZoneOf(string room)
	{
		var key = Keys.GetValueOrDefault(room, new Color(0.7f, 0.72f, 0.78f));
		var white = new Color(0.93f, 0.92f, 0.9f);
		var steel = new Color(0.42f, 0.46f, 0.54f);
		return Current switch
		{
			// Clean light walls; floors carry the area's colour, pale enough that people in their uniforms stand out.
			Style.Mixed => new Zone(key, Mix(key, white, room == "ring" ? 0.72f : 0.6f), Mix(white, key, 0.07f), Mix(key, Colors.Black, 0.12f), Mix(Colors.White, key, 0.3f)),
			// Light stone and white walls; the area's colour in its trim and its light.
			Style.Clean => new Zone(key, Mix(white, key, 0.12f), Mix(white, key, 0.06f), Mix(key, Colors.Black, 0.1f), Mix(Colors.White, key, 0.25f)),
			// The area's colour everywhere: floors saturated, walls a lighter tint, dark trim.
			Style.Bold => new Zone(key, Mix(key, new Color(0.35f, 0.33f, 0.4f), 0.2f), Mix(key, Colors.White, 0.5f), Mix(key, Colors.Black, 0.5f), Mix(Colors.White, key, 0.3f)),
			// Blue-grey steel floors and walls; the colour in strips and light.
			_ => new Zone(key, Mix(steel, key, 0.08f), Mix(steel.Lightened(0.25f), key, 0.06f), key, Mix(Colors.White, key, 0.35f)),
		};
	}

	/** Each role's uniform colour: who someone is reads before anything else about them. */
	public static Color RoleColour(string role) => role switch
	{
		"security" => new Color(0.88f, 0.16f, 0.14f),
		"exec" => new Color(0.95f, 0.93f, 0.88f),
		"netops" => new Color(0.18f, 0.78f, 0.4f),
		"caterer" => new Color(0.9f, 0.7f, 0.18f),
		"janitor" => new Color(1f, 0.55f, 0.12f),
		"agent" => new Color(0.58f, 0.36f, 0.86f),
		"shooter" => new Color(0.1f, 0.1f, 0.12f),
		_ => new Color(0.22f, 0.48f, 0.95f),
	};

	public static readonly Color Background = new(0.05f, 0.05f, 0.09f);
	public static readonly Color OutlineInk = new(0.06f, 0.05f, 0.09f);

	// ------------------------------------------------------------------ the painted light

	/** Texels per metre in the light map: rings land on two-pixel steps on screen. */
	public const int LightRes = 16;

	/**
	 * Light painted onto the floor plan, once: every room at its own level and tint, a pool under
	 * each lamp in three hard rings (only within the lamp's room), a dark band where the floor meets
	 * a back wall, and a shadow under furniture. Values are stored halved (1.0 = 0.5) so pools can
	 * brighten past the room's base.
	 */
	public static ImageTexture LightMap(WorldDef def)
	{
		var f = def.Floor;
		int w = f.W * LightRes, h = f.H * LightRes;
		var light = new Color[w * h];
		var roomOf = new int[f.W * f.H];
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
				roomOf[y * f.W + x] = RoomNear(f, new Cell(x, y));

		// The base: each room in its own light.
		for (var py = 0; py < h; py++)
			for (var px = 0; px < w; px++)
			{
				var r = roomOf[(py / LightRes) * f.W + px / LightRes];
				var z = ZoneOf(r >= 0 ? def.Rooms[r].Id : "ring");
				light[py * w + px] = Mix(Colors.White, z.Light, 0.35f) * (Current == Style.Steel ? 0.85f : 0.88f);
			}

		// Pools under the lamps, in rings, kept to the lamp's room.
		foreach (var l in def.Lights)
		{
			if (l.Color == "neon") continue;
			var room = roomOf[l.At.Y * f.W + l.At.X];
			var tint = l.Color switch
			{
				"warm" => new Color(1f, 0.85f, 0.6f),
				"server" or "green" => new Color(0.7f, 1f, 0.8f),
				"dim" => new Color(0.8f, 0.85f, 1f),
				_ => new Color(0.95f, 0.97f, 1f),
			};
			var cx = (l.At.X + 0.5f) * LightRes;
			var cy = (l.At.Y + 0.5f) * LightRes;
			var rad = Math.Max(2, l.Radius) * 0.62f * LightRes;
			for (var py = (int)(cy - rad); py <= (int)(cy + rad); py++)
				for (var px = (int)(cx - rad); px <= (int)(cx + rad); px++)
				{
					if (px < 0 || py < 0 || px >= w || py >= h) continue;
					if (roomOf[(py / LightRes) * f.W + px / LightRes] != room) continue;
					var d = MathF.Sqrt((px + 0.5f - cx) * (px + 0.5f - cx) + (py + 0.5f - cy) * (py + 0.5f - cy)) / rad;
					var add = d < 0.4f ? 0.3f : d < 0.7f ? 0.17f : d < 1f ? 0.07f : 0f;
					if (add <= 0) continue;
					light[py * w + px] += tint * add;
				}
		}

		// Things that glow throw their colour on the floor round them: screens green, vending machines
		// cold white, the neon pink, server racks blue. Two rings, kept to the room.
		foreach (var p in def.Props)
		{
			var (glow, r, at) = p.Kind.Id switch
			{
				"terminal" or "desk" => (new Color(0.4f, 1f, 0.55f), 1.3f, 0.5f),
				"reception_desk" => (new Color(0.35f, 0.9f, 1f), 2.2f, 0.5f),
				"vending_machine" => (new Color(0.7f, 0.9f, 1f), 1.8f, 1f),
				"coffee_machine" => (new Color(1f, 0.7f, 0.4f), 1.2f, 1f),
				"neon_sign" => (new Color(1f, 0.35f, 0.8f), 3.2f, 1.6f),
				"cctv_wall" => (new Color(0.45f, 1f, 0.6f), 2.6f, 1.2f),
				"server_rack" => (new Color(0.4f, 0.65f, 1f), 1.1f, 1f),
				_ => (Colors.Black, 0f, 0f),
			};
			if (r <= 0) continue;
			Pool(p.At.X + p.Kind.W / 2f, p.At.Y + p.Kind.H / 2f + at - 0.5f, r, glow, [0.16f, 0.07f]);
		}
		foreach (var t in def.Terminals) Pool(t.At.X + 0.5f, t.At.Y + 1f, 1.3f, new Color(0.4f, 1f, 0.55f), [0.16f, 0.07f]);

		// Where the floor meets a back wall (north or west of it), and under furniture: painted shade.
		for (var y = 0; y < f.H; y++)
			for (var x = 0; x < f.W; x++)
			{
				var c = new Cell(x, y);
				if (Blocks(f[c])) continue;
				var n = Blocks(f[new Cell(x, y - 1)]);
				var west = Blocks(f[new Cell(x - 1, y)]);
				for (var sy = 0; sy < LightRes; sy++)
					for (var sx = 0; sx < LightRes; sx++)
					{
						var shade = (n && sy < LightRes / 4) || (west && sx < LightRes / 4) ? 0.84f : 1f;
						if (shade < 1f) light[(y * LightRes + sy) * w + x * LightRes + sx] *= shade;
					}
			}
		foreach (var p in def.Props)
		{
			if (p.Kind.Wall) continue;
			// The furniture's footprint, and a step of shadow off its south-east (the side away from the light).
			for (var py = p.At.Y * LightRes - 2; py < (p.At.Y + p.Kind.H) * LightRes + 4; py++)
				for (var px = p.At.X * LightRes - 2; px < (p.At.X + p.Kind.W) * LightRes + 4; px++)
					if (px >= 0 && py >= 0 && px < w && py < h) light[py * w + px] *= 0.82f;
		}

		void Pool(float x, float y, float radius, Color col, float[] rings)
		{
			var cx = x * LightRes;
			var cy = y * LightRes;
			var rad = radius * LightRes;
			var room = roomOf[Math.Clamp((int)y, 0, f.H - 1) * f.W + Math.Clamp((int)x, 0, f.W - 1)];
			for (var py = (int)(cy - rad); py <= (int)(cy + rad); py++)
				for (var px = (int)(cx - rad); px <= (int)(cx + rad); px++)
				{
					if (px < 0 || py < 0 || px >= w || py >= h || roomOf[(py / LightRes) * f.W + px / LightRes] != room) continue;
					var d = MathF.Sqrt((px + 0.5f - cx) * (px + 0.5f - cx) + (py + 0.5f - cy) * (py + 0.5f - cy)) / rad;
					if (d >= 1f) continue;
					light[py * w + px] += col * rings[d < 0.5f ? 0 : 1];
				}
		}

		var img = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
		for (var py = 0; py < h; py++)
			for (var px = 0; px < w; px++)
			{
				var c = light[py * w + px];
				img.SetPixel(px, py, new Color(Math.Min(1f, c.R * 0.5f), Math.Min(1f, c.G * 0.5f), Math.Min(1f, c.B * 0.5f)));
			}
		return ImageTexture.CreateFromImage(img);
	}

	static bool Blocks(Tile t) => t is Tile.Wall or Tile.Window or Tile.Elevator;

	/** The room a cell belongs to, or the room next to it (walls and doors take their neighbour's). */
	static int RoomNear(Ghostline.Sim.Floor f, Cell c)
	{
		var r = f.RoomAt(c);
		if (r >= 0) return r;
		foreach (var d in (int[])[2, 4, 6, 0, 1, 3, 5, 7])
		{
			r = f.RoomAt(c + ((Dir8)d).Step());
			if (r >= 0) return r;
		}
		return -1;
	}

	// ------------------------------------------------------------------ shaders

	/**
	 * Shared: sRGB-authored colour to linear, the three face tones, and the painted light (sampled
	 * at the floor under the point, a little into the room for walls).
	 */
	const string Common = """
		global uniform vec2 texel_origin;
		uniform sampler2D light_map : filter_nearest, repeat_disable;
		uniform vec2 map_metres = vec2(64.0, 36.0);
		vec3 lin(vec3 c) { return pow(c, vec3(2.2)); }
		float face(vec3 n) {
			if (n.y > 0.6) return 1.0;
			if (n.y < -0.6) return 0.55;
			// The camera looks north-west: south faces to its left, east faces to its right.
			return n.z > abs(n.x) ? 0.84 : 0.7;
		}
		vec3 painted(vec3 wpos, vec3 n) {
			vec2 at = wpos.xz + n.xz * 0.3;
			vec2 uv = at / map_metres;
			if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) return vec3(0.9);
			return texture(light_map, uv).rgb * 2.0;
		}
		""";

	/**
	 * Everything built from the map: vertex colour times the material's tint, in its face tone, under
	 * the painted light. `kind` 1-5 adds the floor's pattern in one-pixel iso lines; walls get a
	 * wainscot band in the trim colour; `emit` glows; `depth` darkens what's below our floor in steps.
	 */
	static readonly string WorldCode = $$"""
		shader_type spatial;
		render_mode unshaded, cull_back, fog_disabled, shadows_disabled;
		{{Common}}
		uniform vec3 tint : source_color = vec3(1.0);
		uniform vec3 trim : source_color = vec3(0.3);
		uniform int kind = 0;
		uniform float emit = 0.0;
		uniform float wall = 0.0;
		varying vec3 wpos;
		varying vec3 wnrm;
		void vertex() {
			wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
			wnrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
		}
		/** 1 on a pattern line: about one pixel wide in the iso view (two across, one down). */
		float lines(vec2 p, float period) {
			vec2 f = fract(p / period) * period;
			vec2 w = vec2(1.0 / 32.0);
			return max(step(f.x, w.x), step(f.y, w.y));
		}
		void fragment() {
			// Nothing painted near-black: furniture authored dark still reads as a shape.
			vec3 base = 0.14 + COLOR.rgb * tint * 0.86;
			if (emit > 0.0) {
				ALBEDO = lin(COLOR.rgb * tint) * emit;
			} else {
				vec3 c = base;
				if (kind > 0 && wnrm.y > 0.6) {
					vec2 p = wpos.xz;
					// Quiet patterns: a seam every couple of metres, nothing busier.
					if (kind == 1) c *= 1.0 - lines(p, 2.0) * 0.07;          // stone slabs
					else if (kind == 2) c *= 1.0 - lines(p, 1.0) * 0.06;     // tile
					else if (kind == 3) c *= 1.0 - lines(p, 3.0) * 0.05;     // concrete joints
					else if (kind == 5) c *= 1.0 - step(fract(p.x * 2.0), 0.25) * 0.1;  // grate
				}
				if (wall > 0.0 && wnrm.y < 0.6 && wnrm.y > -0.6) {
					// A wainscot in the area's colour, a rail, and the skirting.
					if (wpos.y < 0.08) c = trim * 0.45;
					else if (wpos.y < 0.85) c = trim;
					else if (wpos.y < 0.92) c = trim * 0.7;
				}
				vec3 lit = lin(c) * face(wnrm) * painted(wpos, wnrm);
				// Below our floor: three steps darker into the shaft.
				float down = -wpos.y;
				if (down > 0.5) lit *= down < 6.0 ? 0.55 : down < 14.0 ? 0.35 : 0.2;
				ALBEDO = lit;
			}
		}
		""";

	/**
	 * People: flat colour in three tones from a fixed key light up and to the camera's left; clothes
	 * re-dyed in the role's colour, skin and hair as they are; the room's painted light where they
	 * stand. A garment's own value picks its shade of the role: near-black is the role's deep shade
	 * (trousers, belts), mid grey the colour itself (the uniform), near-white a light tint (shirts,
	 * collars), so a figure keeps its light top and dark legs after the dye.
	 */
	static readonly string PersonCode = $$"""
		shader_type spatial;
		render_mode unshaded, cull_back, fog_disabled, shadows_disabled;
		{{Common}}
		uniform vec3 role : source_color = vec3(0.3, 0.5, 0.9);
		uniform float dye = 0.0;
		uniform float emit = 0.0;
		uniform bool has_map = false;
		varying vec3 wnrm;
		varying vec3 feet;
		void vertex() {
			wnrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
			feet = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
		}
		void fragment() {
			vec3 c = COLOR.rgb;
			if (dye > 0.0) {
				float l = dot(c, vec3(0.3, 0.55, 0.15));
				vec3 deep = mix(role * 0.3, vec3(0.05, 0.04, 0.1), 0.3);
				vec3 tint = mix(role, vec3(1.0), 0.55);
				vec3 d = l < 0.5 ? mix(deep, role, clamp((l - 0.08) / 0.42, 0.0, 1.0)) : mix(role, tint, clamp((l - 0.5) / 0.4, 0.0, 1.0));
				c = mix(c, d, dye);
			}
			if (emit > 0.0) { ALBEDO = lin(c) * emit; }
			else {
				vec3 key = normalize(vec3(-0.35, 0.8, 0.5));
				float k = dot(wnrm, key);
				float tone = k > 0.35 ? 1.0 : k > -0.15 ? 0.8 : 0.62;
				ALBEDO = lin(c) * tone * (has_map ? painted(feet, vec3(0.0)) : vec3(1.0));
			}
		}
		""";

	/** Glass: a pale tint, see-through, its top edge catching the light. */
	static readonly string GlassCode = $$"""
		shader_type spatial;
		render_mode unshaded, blend_mix, depth_draw_opaque, cull_back, fog_disabled, shadows_disabled;
		{{Common}}
		uniform vec3 tint : source_color = vec3(0.7, 0.92, 1.0);
		varying vec3 wnrm;
		void vertex() { wnrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz); }
		void fragment() {
			ALBEDO = lin(tint) * face(wnrm);
			ALPHA = wnrm.y > 0.6 ? 0.85 : 0.32;
		}
		""";

	/**
	 * The frame: every silhouette outlined in near-black on the nearer side, the mesh view while
	 * aiming, the hurt edge, the CCTV look. No grading, no haze, no halos: the colours on screen are the colours painted.
	 */
	static readonly string PostCode = $$"""
		shader_type spatial;
		render_mode unshaded, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;
		global uniform vec2 texel_origin;
		uniform sampler2D screen_tex : hint_screen_texture, filter_nearest;
		uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
		uniform vec3 ink : source_color = vec3(0.06, 0.05, 0.09);
		uniform float mesh_mode = 0.0;
		uniform float glitch = 0.0;
		uniform float footage = 0.0;
		uniform float hurt = 0.0;
		void vertex() { POSITION = vec4(VERTEX.xy, 1.0, 1.0); }
		float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
		float depth_at(vec2 uv, mat4 inv) {
			vec4 v = inv * vec4(uv * 2.0 - 1.0, texture(depth_tex, uv).r, 1.0);
			return -v.z / v.w;
		}
		void fragment() {
			vec2 px = 1.0 / VIEWPORT_SIZE;
			vec2 uv = SCREEN_UV;
			if (glitch > 0.0) {
				float row = floor(uv.y * 40.0);
				uv.x += (hash21(vec2(row, floor(TIME * 20.0))) - 0.5) * glitch * 0.05 * step(0.65, hash21(vec2(row, 3.0)));
			}
			vec3 col = texture(screen_tex, uv).rgb;
			float d = depth_at(uv, INV_PROJECTION_MATRIX);
			float edge = 0.0;
			vec2 offs[4] = vec2[](vec2(1.0, 0.0), vec2(-1.0, 0.0), vec2(0.0, 1.0), vec2(0.0, -1.0));
			for (int i = 0; i < 4; i++) {
				float dn = depth_at(uv + offs[i] * px, INV_PROJECTION_MATRIX);
				edge = max(edge, step(0.35, dn - d));
			}
			vec3 c = mix(col, ink, edge);
			vec2 q = SCREEN_UV - 0.5;
			if (hurt > 0.0) {
				float rim = floor(smoothstep(0.12, 0.45, dot(q, q)) * 3.0) / 3.0;
				c = mix(c, vec3(0.6, 0.02, 0.04), clamp(hurt * rim, 0.0, 0.6));
			}
			if (mesh_mode > 0.0) {
				float ml = dot(col, vec3(0.3, 0.55, 0.15));
				vec3 m = vec3(0.004, 0.02, 0.04) + vec3(0.02, 0.09, 0.14) * step(0.12, ml);
				m = mix(m, vec3(0.25, 0.9, 1.0), edge);
				c = mix(c, m, mesh_mode * 0.85);
			}
			if (footage > 0.0) {
				float fl = dot(c, vec3(0.3, 0.55, 0.15));
				float scan = 0.8 + 0.2 * step(0.5, fract(FRAGCOORD.y * 0.5));
				c = mix(c, vec3(0.25, 0.95, 0.45) * (fl * 1.6 + 0.04) * scan, footage);
			}
			ALBEDO = c;
		}
		""";

	static readonly Dictionary<string, Shader> Cache = [];
	static Shader Get(string key, string code) => Cache.TryGetValue(key, out var s) ? s : Cache[key] = new Shader { Code = code };

	static ImageTexture? _map;
	static Vector2 _metres = new(64, 36);

	/** Bake the light once per world; every painted material samples it. */
	public static void Bake(WorldDef def)
	{
		_map = LightMap(def);
		_metres = new Vector2(def.Floor.W, def.Floor.H);
	}

	static ShaderMaterial With(ShaderMaterial m)
	{
		if (_map != null) m.SetShaderParameter("light_map", _map);
		m.SetShaderParameter("map_metres", _metres);
		return m;
	}

	public static ShaderMaterial World(Color? tint = null, int kind = 0, float emit = 0f, Color? trim = null, bool wall = false)
	{
		var m = With(new ShaderMaterial { Shader = Get("world", WorldCode) });
		m.SetShaderParameter("tint", tint ?? Colors.White);
		m.SetShaderParameter("kind", kind);
		m.SetShaderParameter("emit", emit);
		m.SetShaderParameter("trim", trim ?? new Color(0.3f, 0.3f, 0.3f));
		m.SetShaderParameter("wall", wall ? 1f : 0f);
		return m;
	}

	public static ShaderMaterial Person(Color role, float dye, float emit = 0f)
	{
		var m = With(new ShaderMaterial { Shader = Get("person", PersonCode) });
		m.SetShaderParameter("role", role);
		m.SetShaderParameter("dye", dye);
		m.SetShaderParameter("emit", emit);
		// Without a baked map (the look-dev lineup), people stand in plain light.
		m.SetShaderParameter("has_map", _map != null);
		return m;
	}

	public static ShaderMaterial Glass() => With(new ShaderMaterial { Shader = Get("glass", GlassCode), RenderPriority = 2 });
	public static ShaderMaterial Post() => new() { Shader = Get("post", PostCode), RenderPriority = -100 };
}
