using System.Text.Json;

namespace Ghostline.Core;

/** Content files are JSON with comments and trailing commas (`.jsonc`), read with System.Text.Json. */
public static class Jsonc
{
	public static readonly JsonDocumentOptions Options = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	/** Parse a content file's text; throws a JsonException with the line on bad syntax. */
	public static JsonDocument Parse(string text) => JsonDocument.Parse(text, Options);
}
