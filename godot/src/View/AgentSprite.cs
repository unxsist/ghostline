using Ghostline.PixelGen;
using Ghostline.Sim;
using Godot;

namespace Ghostline.View;

/**
 * One person on screen: their lit sheet (albedo + normals), the unlit glow of their implant, and
 * a rim that shows whose eyes you're behind. Frames come from the sim tick, so captures repeat.
 */
public partial class AgentSprite : Node2D
{
	readonly Art.Sheet _sheet;
	readonly Sprite2D _body;
	readonly Sprite2D? _glow;
	readonly Sprite2D _rim;
	readonly ShaderMaterial _rimMat;

	public AgentSprite(Art.Sheet sheet)
	{
		_sheet = sheet;
		var f = sheet.Frames;
		_body = new Sprite2D { Texture = sheet.Texture, Centered = false, RegionEnabled = true, Offset = new Vector2(-f.AnchorX, -f.AnchorY) };
		AddChild(_body);
		if (sheet.Glow != null)
		{
			_glow = new Sprite2D
			{
				Texture = sheet.Glow, Centered = false, RegionEnabled = true, Offset = _body.Offset,
				Material = new CanvasItemMaterial { LightMode = CanvasItemMaterial.LightModeEnum.Unshaded, BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
			};
			AddChild(_glow);
		}
		_rimMat = new ShaderMaterial { Shader = RimShader };
		_rim = new Sprite2D { Texture = sheet.Texture.DiffuseTexture, Centered = false, RegionEnabled = true, Offset = _body.Offset, Material = _rimMat, Visible = false };
		AddChild(_rim);
	}

	public void Show(Vector2 at, Pose pose, int facing, long tick)
	{
		Position = at.Round();
		var anim = pose switch { Pose.Walk => Anim.Walk, Pose.Use => Anim.Use, Pose.Dazed => Anim.Dazed, Pose.Down => Anim.Down, _ => Anim.Idle };
		var dir = DirOf(facing);
		var frames = _sheet.Frames.Frames(anim);
		var rate = anim switch { Anim.Walk => 6, Anim.Use => 10, Anim.Dazed => 14, _ => 32 };
		var i = frames <= 1 ? 0 : (int)(tick / rate % frames);
		var (x, y, w, h) = _sheet.Frames.Frame(anim, dir, i);
		var rect = new Rect2(x, y, w, h);
		_body.RegionRect = rect;
		if (_glow != null) _glow.RegionRect = rect;
		_rim.RegionRect = rect;
		ZIndex = pose == Pose.Down ? -1 : 0;
	}

	/** 0 off, 1 the host you're in; `struggle` makes it flicker hot. */
	public void SetRim(float strength, bool struggle)
	{
		_rim.Visible = strength > 0;
		if (!_rim.Visible) return;
		_rimMat.SetShaderParameter("color", struggle ? new Color(1.0f, 0.45f, 0.2f) : new Color(0.45f, 0.95f, 1.0f));
		_rimMat.SetShaderParameter("strength", strength);
	}

	public static Dir4 DirOf(int brads)
	{
		var b = brads & 255;
		return b < 32 || b >= 224 ? Dir4.E : b < 96 ? Dir4.N : b < 160 ? Dir4.W : Dir4.S;
	}

	static readonly Shader RimShader = new()
	{
		Code = """
			shader_type canvas_item;
			render_mode unshaded, blend_add;
			uniform vec4 color : source_color = vec4(0.45, 0.95, 1.0, 1.0);
			uniform float strength = 1.0;
			void fragment() {
				float a = texture(TEXTURE, UV).a;
				vec2 p = TEXTURE_PIXEL_SIZE;
				float n = texture(TEXTURE, UV + vec2(p.x, 0.0)).a + texture(TEXTURE, UV - vec2(p.x, 0.0)).a
					+ texture(TEXTURE, UV + vec2(0.0, p.y)).a + texture(TEXTURE, UV - vec2(0.0, p.y)).a;
				float edge = (1.0 - step(0.5, a)) * step(0.5, n);
				float pulse = 0.65 + 0.35 * sin(TIME * 5.0);
				COLOR = vec4(color.rgb * edge * pulse * strength, edge);
			}
			""",
	};
}
