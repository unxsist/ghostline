using System.Collections.Generic;
using Godot;

namespace Ghostline.Look;

/**
 * The look, in shader code: modern light, pixel-art frame. The world is lit like a contemporary
 * 3D game (physically based light, hard shadows, reflections on polished stone) but rendered at a
 * low resolution, and the post pass makes it pixel art: light cut into a few clean steps, crisp
 * dark silhouette outlines, lit creases, one- and two-texel halos round bright things, the
 * atrium's depths hazed in hard bands. Nothing is soft: patterns are snapped to the texel grid,
 * and the dithers are anchored to the world (`texel_origin`) so they never crawl when the camera
 * moves. Glass is screen-door dithered so it stays in the opaque pass and gets outlined like
 * everything else.
 */
public static class Shaders
{
	/**
	 * 4x4 Bayer threshold (0..1) for a pixel, small hash/noise helpers, and `texel_origin`: the
	 * camera's place on the texel grid, so `world_px(FRAGCOORD.xy)` names a texel of the world,
	 * not of the screen.
	 */
	const string Common = """
		global uniform vec2 texel_origin;
		vec2 world_px(vec2 fc) { return floor(fc) + texel_origin; }
		float bayer4(vec2 p) {
			int x = int(mod(p.x, 4.0));
			int y = int(mod(p.y, 4.0));
			int m[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
			return (float(m[x + y * 4]) + 0.5) / 16.0;
		}
		float hash21(vec2 p) {
			p = fract(p * vec2(123.34, 456.21));
			p += dot(p, p + 45.32);
			return fract(p.x * p.y);
		}
		float vnoise(vec2 p) {
			vec2 i = floor(p);
			vec2 f = fract(p);
			f = f * f * (3.0 - 2.0 * f);
			float a = hash21(i), b = hash21(i + vec2(1.0, 0.0)), c = hash21(i + vec2(0.0, 1.0)), d = hash21(i + vec2(1.0, 1.0));
			return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
		}
		""";

	/**
	 * Light in hard steps, for every lit surface: each light's brightness here is cut into equal
	 * steps of `light_stops` (so a dim pool has as many rings as a bright one), the colour kept, a
	 * 2x2 checker only right at each step's edge, and the faintest tail cut off so every pool has a
	 * hard rim. The surface's own colour and pattern multiply in untouched. (0 stops: plain Lambert.)
	 */
	const string LightSteps = """
		global uniform float light_stops;
		void light() {
			vec3 e = LIGHT_COLOR * ATTENUATION * clamp(dot(NORMAL, LIGHT), 0.0, 1.0) / PI;
			float y = dot(e, vec3(0.2126, 0.7152, 0.0722));
			if (light_stops > 0.0 && y > 0.0) {
				float chk = mod(floor(FRAGCOORD.x) + floor(FRAGCOORD.y) + texel_origin.x + texel_origin.y, 2.0);
				float v = log2(y) / light_stops;
				float k = floor(v);
				float f = v - k;
				if (f < 0.1) k -= chk;
				else if (f > 0.9) k += chk;
				e = y < 0.012 * (1.0 + 0.35 * chk) ? vec3(0.0) : e * (exp2((k + 0.5) * light_stops) / y);
			}
			DIFFUSE_LIGHT += e;
		}
		""";

	/** Vertex-coloured surfaces (props, people, trim), lit in steps; optional rim and glow. */
	static readonly string SolidCode = $$"""
		shader_type spatial;
		{{Common}}
		{{LightSteps}}
		uniform float rough = 0.8;
		uniform float metal = 0.0;
		uniform float spec = 0.5;
		uniform float emit = 0.0;
		uniform float rim = 0.0;
		uniform vec3 rim_color : source_color = vec3(0.5, 0.65, 1.0);
		void fragment() {
			ALBEDO = COLOR.rgb;
			ROUGHNESS = rough;
			METALLIC = metal;
			SPECULAR = spec;
			float fr = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
			EMISSION = COLOR.rgb * emit + rim_color * fr * rim;
		}
		""";

	/**
	 * Walls: panelled, with a walnut wainscot. The walls in front of a room are built low (Stage),
	 * so you look over them into it like a cut-away model; every cap gets a lip one pixel wide where
	 * it drops to something lower, read from `cells` (per map cell: 0 open, 0.5 low wall, 1 full).
	 */
	static readonly string WallCode = $$"""
		shader_type spatial;
		{{Common}}
		{{LightSteps}}
		uniform vec3 panel : source_color = vec3(0.5, 0.53, 0.58);
		uniform vec3 wood : source_color = vec3(0.3, 0.17, 0.1);
		uniform vec3 cap : source_color = vec3(0.2, 0.21, 0.26);
		uniform vec3 lip : source_color = vec3(0.62, 0.67, 0.76);
		uniform sampler2D cells : filter_nearest;
		varying vec3 wpos;
		varying vec3 wnrm;
		void vertex() {
			wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
			wnrm = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
		}
		float tall(vec2 c) {
			vec2 s = vec2(textureSize(cells, 0));
			if (c.x < 0.0 || c.y < 0.0 || c.x >= s.x || c.y >= s.y) return 0.0;
			return texelFetch(cells, ivec2(c), 0).r;
		}
		void fragment() {
			vec3 c;
			float rough = 0.7;
			if (wnrm.y > 0.5) {
				vec2 cell = floor(wpos.xz);
				vec2 e = wpos.xz - cell;
				vec2 w = fwidth(wpos.xz);
				float me = tall(cell) - 0.1;
				float drop = max(
					max(step(e.x, w.x) * step(tall(cell - vec2(1.0, 0.0)), me), step(1.0 - w.x, e.x) * step(tall(cell + vec2(1.0, 0.0)), me)),
					max(step(e.y, w.y) * step(tall(cell - vec2(0.0, 1.0)), me), step(1.0 - w.y, e.y) * step(tall(cell + vec2(0.0, 1.0)), me)));
				c = mix(cap, lip, drop);
				EMISSION = lip * drop * 0.1;
			} else {
				float along = abs(wnrm.x) > 0.5 ? wpos.z : wpos.x;
				float q = along / 1.2;
				float seam = step(1.0 - fwidth(q), fract(q));
				float slat = mod(floor(floor(along * 32.0) / 3.0), 2.0);
				if (wpos.y < 0.1) { c = vec3(0.05, 0.05, 0.06); }
				else if (wpos.y < 0.88) {                 // walnut wainscot, slats three texels wide
					c = wood * (0.85 + 0.25 * slat);
					rough = 0.35;
				} else if (wpos.y < 0.95) {               // the rail
					c = wood * 0.55;
				} else {
					c = panel * (1.0 - seam * 0.4);
				}
			}
			ALBEDO = c * COLOR.rgb;
			ROUGHNESS = rough;
		}
		""";

	/**
	 * Floors: procedural stone, carpet, tile, concrete and grating, sampled once per screen texel
	 * (`px_per_m`: 32 across, 32 x sin(pitch) deep, so floor texels and screen texels are the same
	 * squares). Lines are one texel wide and nothing varies per pixel at random, so the light steps
	 * stay clean. Polished stone reflects.
	 */
	static readonly string FloorCode = $$"""
		shader_type spatial;
		{{Common}}
		{{LightSteps}}
		uniform int kind = 0;
		uniform vec3 base : source_color = vec3(0.04, 0.045, 0.06);
		uniform vec3 accent : source_color = vec3(0.6, 0.45, 0.2);
		uniform vec2 px_per_m = vec2(32.0, 26.2128);
		varying vec3 wpos;
		void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
		/** 1 on the one texel row or column of each `period` (metres) that holds a grid line. */
		float grid(vec2 p, vec2 period, vec2 w) {
			vec2 f = fract(p / period);
			return max(step(f.x, w.x / period.x), step(f.y, w.y / period.y));
		}
		void fragment() {
			vec2 p = (floor(wpos.xz * px_per_m) + 0.5) / px_per_m;
			vec2 w = 1.0 / px_per_m;
			vec3 c = base;
			float r = 0.85;
			float spec = 0.5;
			vec2 t = floor(wpos.xz * px_per_m);
			if (kind == 0) {            // polished smoked stone in big slabs, faint veining, crisp seams
				vec2 slab = floor(p / 2.0);
				float vein = step(abs(vnoise(p * 0.9 + slab * 3.1) - 0.5), 0.018);
				c = base * (0.95 + hash21(slab) * 0.1) * (1.0 + vein * 0.18);
				c = mix(c, c * 0.45, grid(p, vec2(2.0), w));
				r = 0.22;
				spec = 0.5;
			} else if (kind == 1) {     // tile: small pale squares
				c = mix(base * (0.96 + step(0.5, hash21(floor(p * 3.0))) * 0.05), accent, grid(p, vec2(1.0 / 3.0), w) * 0.6);
				r = 0.3;
			} else if (kind == 2) {     // concrete: faint pours, joints every three metres, the odd fleck
				c = base * (0.94 + step(0.55, vnoise(p * 0.5)) * 0.08);
				c = mix(c, accent, grid(p, vec2(3.0), w) * 0.5);
				c *= 1.0 - step(0.985, hash21(t)) * 0.3;
				r = 0.75;
			} else if (kind == 3) {     // carpet: deep teal, a fine two-texel weave, a woven border grid
				c = base * (0.95 + mod(floor(t.x / 2.0) + floor(t.y / 2.0), 2.0) * 0.08);
				c = mix(c, accent * 1.3, grid(p, vec2(3.0), w) * 0.6);
				r = 0.95;
				spec = 0.2;
			} else {                    // grate: dark metal perforated in small slots, a glow far beneath
				float slot = step(mod(t.x, 4.0), 1.0) * step(1.0, mod(t.y, 5.0));
				c = base * (1.0 - slot * 0.5);
				EMISSION = vec3(0.006, 0.02, 0.035) * slot;
				r = 0.4;
			}
			ALBEDO = c;
			ROUGHNESS = r;
			SPECULAR = spec;
		}
		""";

	/** Glass: screen-door dithered (the dither held to the world), bright at grazing angles. */
	static readonly string GlassCode = $$"""
		shader_type spatial;
		{{Common}}
		{{LightSteps}}
		uniform vec3 tint : source_color = vec3(0.55, 0.8, 0.95);
		uniform float opacity = 0.2;
		void fragment() {
			float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
			float a = clamp(opacity + fres * 0.35, 0.0, 1.0);
			if (bayer4(world_px(FRAGCOORD.xy)) > a) discard;
			ALBEDO = tint * 0.25;
			EMISSION = tint * (0.04 + fres * 0.3);
			ROUGHNESS = 0.05;
			SPECULAR = 0.9;
		}
		""";

	/** A CRT: green phosphor lines of "text" that scroll and flicker. */
	static readonly string ScreenCode = $$"""
		shader_type spatial;
		render_mode specular_disabled, fog_disabled;
		{{Common}}
		uniform vec3 phosphor : source_color = vec3(0.35, 1.0, 0.5);
		uniform float seed = 0.0;
		void fragment() {
			vec2 uv = UV;
			float row = floor(uv.y * 6.0);
			float scroll = floor(TIME * 1.5 + seed * 13.0);
			float len = hash21(vec2(row + scroll, seed)) * 0.8 + 0.1;
			float col = floor(uv.x * 10.0) / 10.0;
			float glyph = step(col, len) * step(0.3, hash21(vec2(floor(uv.x * 10.0), row + scroll + seed)));
			float line = step(0.25, fract(uv.y * 6.0)) * step(fract(uv.y * 6.0), 0.75);
			float v = glyph * line * 0.85 + 0.18;
			v *= 0.92 + 0.08 * step(0.5, fract(TIME * 7.0 + seed));
			ALBEDO = vec3(0.0);
			EMISSION = phosphor * v * 3.0;
		}
		""";

	/** Plain glow (neon, LEDs, light fixtures); `pulse` > 0 blinks it. */
	const string EmitCode = """
		shader_type spatial;
		render_mode specular_disabled, fog_disabled;
		uniform float strength = 3.0;
		uniform float pulse = 0.0;
		uniform float seed = 0.0;
		void fragment() {
			float p = pulse > 0.0 ? step(0.5, fract(TIME * pulse + seed)) * 0.85 + 0.15 : 1.0;
			ALBEDO = vec3(0.0);
			EMISSION = COLOR.rgb * strength * p;
		}
		""";

	/** Port Ossian through the windows: towers with lit windows and neon, rain on the glass, lightning. */
	static readonly string SkylineCode = $$"""
		shader_type spatial;
		render_mode specular_disabled, fog_disabled;
		{{Common}}
		uniform float lightning = 0.0;
		varying vec3 wpos;
		void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
		void fragment() {
			vec2 p = floor(wpos.xy * 12.0) / 12.0;
			float h = wpos.y;
			vec3 sky = mix(vec3(0.09, 0.04, 0.12), vec3(0.01, 0.015, 0.05), step(-4.0, h));
			sky += vec3(0.5, 0.6, 0.9) * lightning * step(-10.0, h);
			vec3 c = sky;
			for (int layer = 0; layer < 3; layer++) {
				float fl = float(layer);
				float w = 2.0 + fl * 1.5;
				float bx = floor(p.x / w + fl * 17.0);
				float top = -6.0 + hash21(vec2(bx, fl)) * (12.0 + fl * 10.0);
				if (h < top) {
					vec3 body = vec3(0.02, 0.025, 0.05) * (1.0 + fl * 0.6) + vec3(0.1, 0.12, 0.2) * lightning * 0.4;
					vec2 win = floor(vec2(p.x * 3.0, h * 2.5));
					float lit = step(0.72 - fl * 0.04, hash21(win + bx));
					vec3 wc = mix(vec3(1.0, 0.7, 0.35), vec3(0.6, 0.85, 1.0), hash21(win * 1.3));
					float neon = step(0.93, hash21(vec2(bx, fl + 9.0))) * step(top - 1.2, h);
					vec3 nc = mix(vec3(1.0, 0.2, 0.7), vec3(0.2, 1.0, 0.9), hash21(vec2(bx, 3.0)));
					c = body + wc * lit * (0.5 + fl * 0.3) + nc * neon * 2.0;
				}
			}
			vec2 rp = vec2(floor(wpos.x * 32.0), floor(wpos.y * 32.0 + TIME * 70.0));
			float col = hash21(vec2(rp.x, 1.0));
			float streak = step(0.985, fract(rp.y / 40.0 + col)) * step(0.55, col);
			c += vec3(0.5, 0.6, 0.75) * streak * 0.7;
			ALBEDO = vec3(0.0);
			EMISSION = c;
		}
		""";

	/**
	 * Port Ossian from the 99th floor: straight down past the walls, the city at night, scaled as
	 * if very far: dark blocks, sodium-lit streets, cars crawling along them, neon, the harbour.
	 */
	static readonly string CityCode = $$"""
		shader_type spatial;
		render_mode specular_disabled, fog_disabled;
		{{Common}}
		uniform float lightning = 0.0;
		varying vec3 wpos;
		void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
		void fragment() {
			vec2 p = floor(wpos.xz * 32.0) / 32.0 * 5.0;
			vec2 block = floor(p / 3.0);
			vec2 f = fract(p / 3.0);
			float street = max(step(f.x, 0.08), step(f.y, 0.08));
			float avenue = max(step(fract(p.x / 12.0), 0.025), step(fract(p.y / 12.0), 0.025));
			float water = step(0.62, vnoise(block * 0.07 + 3.0)) * step(vnoise(block * 0.11), 0.7);
			vec3 c = vec3(0.012, 0.014, 0.025);
			// rooftops: dark, with lit windows and the odd neon sign
			float lit = step(0.9, hash21(floor(p * 2.0) + block)) * (1.0 - street);
			c += mix(vec3(1.0, 0.65, 0.3), vec3(0.6, 0.85, 1.0), hash21(block)) * lit * 0.35;
			c += mix(vec3(1.0, 0.2, 0.7), vec3(0.2, 1.0, 0.9), hash21(block + 7.0)) * step(0.97, hash21(block * 3.1)) * (1.0 - street) * step(0.6, f.x) * 0.9;
			// streets glow sodium; avenues brighter; cars crawl
			c = mix(c, vec3(0.75, 0.42, 0.14) * 0.22, street);
			c = mix(c, vec3(1.0, 0.6, 0.25) * 0.55, avenue);
			float car = step(0.92, hash21(vec2(floor(p.x * 4.0 + TIME * 3.0), floor(p.y)))) * step(fract(p.y / 12.0), 0.025);
			car += step(0.92, hash21(vec2(floor(p.y * 4.0 - TIME * 2.5), floor(p.x)))) * step(fract(p.x / 12.0), 0.025);
			c += vec3(1.0, 0.95, 0.85) * car;
			// the harbour: black water with light smeared across it
			c = mix(c, vec3(0.01, 0.02, 0.04) + vec3(0.6, 0.4, 0.2) * step(0.9, hash21(floor(p * vec2(1.0, 6.0)) + floor(TIME))) * 0.2, water);
			c += vec3(0.3, 0.35, 0.5) * lightning * 0.25;
			// ninety-nine floors of rain and haze between us and it
			c = mix(c, vec3(0.015, 0.02, 0.04), 0.6);
			ALBEDO = vec3(0.0);
			EMISSION = c * 0.7;
		}
		""";

	/** Far down the atrium: the Warrens' light, warm and alive, coming up through the haze. */
	static readonly string DepthsCode = $$"""
		shader_type spatial;
		render_mode specular_disabled, fog_disabled;
		{{Common}}
		varying vec3 wpos;
		void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
		void fragment() {
			vec2 p = floor(wpos.xz * 6.0) / 6.0;
			float n = vnoise(p * 0.7 + floor(TIME * 2.0) * 0.1) * 0.6 + vnoise(p * 3.0 - floor(TIME * 2.0) * 0.2) * 0.4;
			float spark = step(0.97, hash21(floor(p * 2.0) + floor(TIME * 2.0)));
			vec3 c = mix(vec3(0.9, 0.3, 0.1), vec3(1.0, 0.7, 0.3), n) * (0.7 + n);
			c += vec3(0.3, 0.9, 1.0) * spark;
			ALBEDO = vec3(0.0);
			EMISSION = c * 2.5;
		}
		""";

	/** The shell that marks whose eyes you're behind: an inverted hull in cyan (amber when they fight you). */
	const string RimCode = """
		shader_type spatial;
		render_mode specular_disabled, cull_front, fog_disabled;
		uniform vec4 color : source_color = vec4(0.45, 0.95, 1.0, 1.0);
		uniform float grow = 0.035;
		void vertex() { VERTEX += NORMAL * grow; }
		void fragment() {
			ALBEDO = vec3(0.0);
			EMISSION = color.rgb * (2.2 + 0.8 * step(0.0, sin(TIME * 5.0)));
		}
		""";

	/**
	 * The post pass: a full-screen quad reading the frame, depth and normals. Bright things throw a
	 * halo one or two texels wide; silhouettes get a dark outline on the nearer side (emitters keep
	 * theirs, so the rim on your host stays lit); creases between faces get a lit edge; the colour
	 * is graded (cool shadows, warm lights); the atrium's depths sink into haze in hard bands. Then
	 * the light is cut into steps: luminance in equal steps of `stops` (so the darks keep as many
	 * steps as the lights), the colour kept, a 2x2 checker only right at each step's edge. In mesh
	 * mode the world becomes cold dithered dark with its edges drawn in cyan.
	 */
	static readonly string PostCode = $$"""
		shader_type spatial;
		render_mode unshaded, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;
		{{Common}}
		uniform sampler2D screen_tex : hint_screen_texture, filter_nearest;
		uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
		uniform sampler2D normal_tex : hint_normal_roughness_texture, filter_nearest;
		uniform float mesh_mode = 0.0;
		uniform float glitch = 0.0;
		uniform float footage = 0.0;
		uniform float hurt = 0.0;
		uniform float stops = 1.25;
		uniform float seam = 0.12;
		uniform float bloom_from = 1.8;
		uniform vec4 atrium = vec4(0.0);
		void vertex() { POSITION = vec4(VERTEX.xy, 1.0, 1.0); }
		float luma(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }
		vec3 view_at(vec2 uv, mat4 inv) {
			vec4 v = inv * vec4(uv * 2.0 - 1.0, texture(depth_tex, uv).r, 1.0);
			return v.xyz / v.w;
		}
		vec3 nrm(vec2 uv) { return texture(normal_tex, uv).xyz * 2.0 - 1.0; }
		vec3 glow(vec3 s) {
			float y = luma(s);
			return y > bloom_from ? s * ((y - bloom_from) / y) : vec3(0.0);
		}
		vec3 band(vec3 c, vec2 cell) {
			float y = luma(c);
			if (stops <= 0.0 || y < 1e-4) return c;
			float v = log2(y) / stops;
			float k = floor(v);
			float f = v - k;
			float chk = mod(cell.x + cell.y, 2.0);
			if (f < seam) k -= chk;
			else if (f > 1.0 - seam) k += chk;
			return c * (exp2((k + 0.5) * stops) / y);
		}
		void fragment() {
			vec2 px = 1.0 / VIEWPORT_SIZE;
			vec2 uv = SCREEN_UV;
			vec2 cell = world_px(FRAGCOORD.xy);
			if (glitch > 0.0) {
				float row = floor(uv.y * 40.0);
				uv.x += (hash21(vec2(row, floor(TIME * 20.0))) - 0.5) * glitch * 0.05 * step(0.65, hash21(vec2(row, 3.0)));
			}
			vec3 col = texture(screen_tex, uv).rgb;
			if (glitch > 0.0) {
				col.r = texture(screen_tex, uv + vec2(px.x * 2.0 * glitch, 0.0)).r;
				col.b = texture(screen_tex, uv - vec2(px.x * 2.0 * glitch, 0.0)).b;
			}
			vec3 vp = view_at(uv, INV_PROJECTION_MATRIX);
			float d = -vp.z;
			vec3 n = nrm(uv);
			float edge = 0.0;
			float crease = 0.0;
			vec3 halo = vec3(0.0);
			vec2 offs[4] = vec2[](vec2(1.0, 0.0), vec2(-1.0, 0.0), vec2(0.0, 1.0), vec2(0.0, -1.0));
			for (int i = 0; i < 4; i++) {
				vec2 o = uv + offs[i] * px;
				float dn = -view_at(o, INV_PROJECTION_MATRIX).z;
				edge += clamp((dn - d) * 4.0 - 0.4, 0.0, 1.0);
				vec3 nn = nrm(o);
				crease += (1.0 - clamp(dot(n, nn), 0.0, 1.0)) * step(abs(dn - d), 0.2) * step(0.0, dn - d + 0.02);
				halo += glow(texture(screen_tex, o).rgb) * 0.4;
			}
			vec2 ring[8] = vec2[](vec2(1.0, 1.0), vec2(1.0, -1.0), vec2(-1.0, 1.0), vec2(-1.0, -1.0), vec2(2.0, 0.0), vec2(-2.0, 0.0), vec2(0.0, 2.0), vec2(0.0, -2.0));
			for (int i = 0; i < 8; i++) halo += glow(texture(screen_tex, uv + ring[i] * px).rgb) * (i < 4 ? 0.2 : 0.12);
			float sil = step(0.5, edge);
			float outline = sil * step(luma(col), 1.2);
			float lit = step(0.4, crease) * (1.0 - sil);
			vec3 c = col;
			c = mix(c, c * 1.35 + vec3(0.02, 0.025, 0.035), lit * 0.8);
			c = mix(c, c * 0.3, outline);
			c += halo;

			// Grade: cool the shadows, warm the lights.
			float l = luma(c);
			c = mix(c * vec3(0.85, 0.95, 1.15), c * vec3(1.08, 1.0, 0.9), smoothstep(0.05, 0.6, l));
			// Below our floor (down the atrium, down the tower's face): haze in four hard bands, each
			// deeper floor further into it, night blue, and the Warrens' warmth at the shaft's bottom.
			vec3 wp = (INV_VIEW_MATRIX * vec4(vp, 1.0)).xyz;
			float deep = -wp.y;
			if (deep > 0.7 && deep < 110.0) {
				bool shaft = wp.x > atrium.x && wp.x < atrium.z && wp.z > atrium.y && wp.z < atrium.w;
				vec4 hz = deep < 4.6 ? vec4(0.016, 0.022, 0.055, 0.25)
					: deep < 8.8 ? vec4(0.013, 0.018, 0.048, 0.45)
					: deep < 13.0 ? vec4(0.011, 0.015, 0.04, 0.62)
					: shaft ? vec4(0.02, 0.013, 0.03, 0.75) : vec4(0.009, 0.012, 0.034, 0.75);
				c = mix(c, hz.rgb, hz.a);
			}
			// Red bleeding in from the edges when you're hit.
			vec2 q = SCREEN_UV - 0.5;
			if (hurt > 0.0) {
				// In three hard steps, dithered only where they meet, like everything else.
				float rim = floor(smoothstep(0.12, 0.45, dot(q, q)) * 3.0 + bayer4(cell) * 0.99) / 3.0;
				c = mix(c, vec3(0.75, 0.04, 0.07) * (0.35 + 0.65 * dot(c, vec3(0.33))), clamp(hurt * rim * 1.2, 0.0, 0.6));
				c += vec3(1.0, 0.9, 0.8) * max(hurt - 0.85, 0.0) * 3.0;
			}
			c = band(c, cell);

			if (mesh_mode > 0.0) {
				float ml = dot(col, vec3(0.3, 0.55, 0.15));
				vec3 dark = vec3(0.004, 0.015, 0.03);
				vec3 mid = vec3(0.02, 0.08, 0.13);
				vec3 m = ml * 3.0 > bayer4(cell) ? mid : dark;
				m = mix(m, vec3(0.2, 0.85, 1.0) * 1.5, max(sil, lit * 0.6));
				c = mix(c, m, mesh_mode);
			}
			if (footage > 0.0) {
				float fl = dot(c, vec3(0.3, 0.55, 0.15));
				float scan = 0.8 + 0.2 * step(0.5, fract(FRAGCOORD.y * 0.5));
				float nz = hash21(FRAGCOORD.xy + floor(TIME * 15.0)) - 0.5;
				c = mix(c, vec3(0.3, 1.0, 0.5) * (fl * 2.0 + 0.05 + nz * 0.06) * scan, footage);
			}
			ALBEDO = c;
		}
		""";

	/** Unlit overlay marks (cones, hop lines, rings) over the painted world: flat fills, one-texel lines, alpha-blended so they read on pale floors. */
	static readonly string MarkCode = $$"""
		shader_type spatial;
		render_mode unshaded, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled, blend_mix;
		{{Common}}
		void fragment() {
			ALBEDO = pow(clamp(COLOR.rgb, 0.0, 1.0), vec3(2.2));
			ALPHA = COLOR.a;
		}
		""";

	/**
	 * Rain and dust: each particle is an exact rectangle of `size_px` texels (odd sizes) on the
	 * texel its centre falls in, added after the post pass, so it never shimmers.
	 */
	const string SpeckCode = """
		shader_type spatial;
		render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;
		uniform vec2 size_px = vec2(1.0);
		uniform float strength = 0.5;
		void vertex() {
			vec4 c = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0));
			vec2 cell = floor((c.xy / c.w * 0.5 + 0.5) * VIEWPORT_SIZE) + 0.5;
			POSITION = vec4(cell / VIEWPORT_SIZE * 2.0 - 1.0 + VERTEX.xy * size_px * 2.0 / VIEWPORT_SIZE, c.z / c.w, 1.0);
		}
		void fragment() {
			ALBEDO = COLOR.rgb * strength;
			ALPHA = 1.0;
		}
		""";

	/**
	 * Light rising up the atrium: a sheet of flat light, screen-door dithered to `cover` (held to
	 * the world, so it never crawls) and added on top; nested sheets give the beam hard steps.
	 */
	static readonly string ShaftCode = $$"""
		shader_type spatial;
		render_mode unshaded, blend_add, depth_draw_never, cull_back, fog_disabled, shadows_disabled;
		{{Common}}
		uniform vec3 color : source_color = vec3(1.0, 0.55, 0.25);
		uniform float strength = 0.05;
		uniform float cover = 1.0;
		void fragment() {
			if (bayer4(world_px(FRAGCOORD.xy)) > cover) discard;
			ALBEDO = color * strength;
			ALPHA = 1.0;
		}
		""";

	static readonly Dictionary<string, Shader> Cache = [];

	static Shader Get(string key, string code)
	{
		if (!Cache.TryGetValue(key, out var s)) Cache[key] = s = new Shader { Code = code };
		return s;
	}

	public static ShaderMaterial Solid(float rough = 0.8f, float spec = 0.5f, float emit = 0f, float metal = 0f, float rim = 0f)
	{
		var m = new ShaderMaterial { Shader = Get("solid", SolidCode) };
		m.SetShaderParameter("rough", rough);
		m.SetShaderParameter("spec", spec);
		m.SetShaderParameter("emit", emit);
		m.SetShaderParameter("metal", metal);
		m.SetShaderParameter("rim", rim);
		return m;
	}

	/** Walls; `cells` holds each map cell's wall height (0 open, 0.5 low, 1 full) for the lips. */
	public static ShaderMaterial Wall(Texture2D cells)
	{
		var m = new ShaderMaterial { Shader = Get("wall", WallCode) };
		m.SetShaderParameter("cells", cells);
		return m;
	}

	public static ShaderMaterial Floor(int kind, Color @base, Color accent)
	{
		var m = new ShaderMaterial { Shader = Get("floor", FloorCode) };
		m.SetShaderParameter("kind", kind);
		m.SetShaderParameter("base", @base);
		m.SetShaderParameter("accent", accent);
		m.SetShaderParameter("px_per_m", new Vector2(32f, 32f * Mathf.Sin(Mathf.DegToRad(55f))));
		return m;
	}

	public static ShaderMaterial Glass(Color tint, float opacity = 0.2f)
	{
		var m = new ShaderMaterial { Shader = Get("glass", GlassCode) };
		m.SetShaderParameter("tint", tint);
		m.SetShaderParameter("opacity", opacity);
		return m;
	}

	public static ShaderMaterial Screen(float seed, Color? phosphor = null)
	{
		var m = new ShaderMaterial { Shader = Get("screen", ScreenCode) };
		m.SetShaderParameter("seed", seed);
		if (phosphor is { } p) m.SetShaderParameter("phosphor", p);
		return m;
	}

	public static ShaderMaterial Emit(float strength = 3f, float pulse = 0f, float seed = 0f)
	{
		var m = new ShaderMaterial { Shader = Get("emit", EmitCode) };
		m.SetShaderParameter("strength", strength);
		m.SetShaderParameter("pulse", pulse);
		m.SetShaderParameter("seed", seed);
		return m;
	}

	public static ShaderMaterial Skyline() => new() { Shader = Get("skyline", SkylineCode) };
	public static ShaderMaterial City() => new() { Shader = Get("city", CityCode) };
	public static ShaderMaterial Depths() => new() { Shader = Get("depths", DepthsCode) };
	public static ShaderMaterial Rim() => new() { Shader = Get("rim", RimCode) };
	public static ShaderMaterial Post() => new() { Shader = Get("post", PostCode), RenderPriority = -100 };
	public static ShaderMaterial Mark() => new() { Shader = Get("mark", MarkCode), RenderPriority = 10 };

	/** Rain and dust motes: `sizePx` texels (odd), `strength` times the particle colour, added. */
	public static ShaderMaterial Speck(Vector2 sizePx, float strength)
	{
		var m = new ShaderMaterial { Shader = Get("speck", SpeckCode), RenderPriority = 5 };
		m.SetShaderParameter("size_px", sizePx);
		m.SetShaderParameter("strength", strength);
		return m;
	}

	/** One sheet of a light shaft: flat, added, dithered to `cover` (0..1) of its pixels. */
	public static ShaderMaterial Shaft(Color color, float strength, float cover = 1f)
	{
		var m = new ShaderMaterial { Shader = Get("shaft", ShaftCode), RenderPriority = 1 };
		m.SetShaderParameter("color", color);
		m.SetShaderParameter("strength", strength);
		m.SetShaderParameter("cover", cover);
		return m;
	}
}
