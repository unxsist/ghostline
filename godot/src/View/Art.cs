using System.Collections.Generic;
using Ghostline.PixelGen;
using Bitmap = Ghostline.PixelGen.Bitmap;
using Floor = Ghostline.PixelGen.Floor;
using Godot;

namespace Ghostline.View;

/**
 * The bridge from the procedural pixel art (sim/Ghostline.PixelGen, plain .NET) to Godot:
 * bitmaps become textures, albedo + normal become a CanvasTexture so 2D lights shade them.
 * Everything is generated once at start and cached.
 */
public static class Art
{
	public sealed record Lit(CanvasTexture Texture, Texture2D? Glow, int W, int H, int AnchorX, int AnchorY);

	static readonly Dictionary<string, Lit> Cache = [];

	public static ImageTexture Tex(Bitmap b) =>
		ImageTexture.CreateFromImage(Image.CreateFromData(b.W, b.H, false, Image.Format.Rgba8, b.Rgba));

	public static Lit Of(Sprite s) => new(Canvas(s.Albedo, s.Normal), s.Emissive is { } e ? Tex(e) : null, s.Albedo.W, s.Albedo.H, s.AnchorX, s.AnchorY);

	public static CanvasTexture Canvas(Bitmap albedo, Bitmap normal) => new()
	{
		DiffuseTexture = Tex(albedo),
		NormalTexture = Tex(normal),
		TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
	};

	public static Lit Get(string key, System.Func<Sprite> make)
	{
		if (!Cache.TryGetValue(key, out var lit)) Cache[key] = lit = Of(make());
		return lit;
	}

	public static Lit Prop(string id) => Get($"prop:{id}", () => Props.Build(id));
	public static Lit FloorTile(Floor f, int v) => Get($"floor:{f}:{v}", () => Tiles.FloorTile(f, v));

	/** A character's sheet, as a lit texture plus its frame table. */
	public sealed record Sheet(CanvasTexture Texture, Texture2D? Glow, CharacterSheet Frames);

	static readonly Dictionary<CharacterLook, Sheet> Sheets = [];

	public static Sheet Character(CharacterLook look)
	{
		if (Sheets.TryGetValue(look, out var s)) return s;
		var c = Characters.Build(look);
		s = new Sheet(Canvas(c.Albedo, c.Normal), c.Emissive is { } e ? Tex(e) : null, c);
		Sheets[look] = s;
		return s;
	}

	/** A soft radial light texture, generated (no imported assets). */
	public static GradientTexture2D LightTexture(int size = 256)
	{
		var g = new Gradient();
		g.SetColor(0, new Color(1, 1, 1, 1));
		g.SetColor(1, new Color(1, 1, 1, 0));
		g.AddPoint(0.35f, new Color(1, 1, 1, 0.75f));
		g.AddPoint(0.7f, new Color(1, 1, 1, 0.22f));
		return new GradientTexture2D
		{
			Gradient = g, Width = size, Height = size, Fill = GradientTexture2D.FillEnum.Radial,
			FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
		};
	}
}
