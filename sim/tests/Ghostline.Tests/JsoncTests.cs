using Ghostline.Core;

namespace Ghostline.Tests;

public class JsoncTests
{
	[Fact]
	public void ReadsCommentsAndTrailingCommas()
	{
		using var d = Jsonc.Parse("{ // a comment\n \"a\": [1, 2,], }");
		Assert.Equal(2, d.RootElement.GetProperty("a").GetArrayLength());
	}
}
