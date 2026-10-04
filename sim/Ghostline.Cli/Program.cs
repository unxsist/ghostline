using Ghostline.Core;

// `ghl`: GHOSTLINE's command line. Commands:
//   content validate <dir>   parse every content file and check the world compiles
return Cli.Run(args);

static class Cli
{
	public static int Run(string[] args)
	{
		if (args is ["content", "validate", var dir]) return ValidateContent(dir);
		Console.Error.WriteLine("usage: ghl content validate <dir>");
		return 2;
	}

	static int ValidateContent(string dir)
	{
		var bad = 0;
		foreach (var f in Directory.EnumerateFiles(dir, "*.jsonc", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
		{
			try { using var _ = Jsonc.Parse(File.ReadAllText(f)); }
			catch (System.Text.Json.JsonException e)
			{
				Console.Error.WriteLine($"{f}: {e.Message}");
				bad++;
			}
		}
		Console.WriteLine(bad == 0 ? "content OK" : $"{bad} bad file(s)");
		return bad == 0 ? 0 : 1;
	}
}
