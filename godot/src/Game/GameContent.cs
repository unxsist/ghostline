using System.Collections.Generic;
using Ghostline.Sim;
using Godot;

namespace Ghostline.Game;

/**
 * Where the game reads content/: straight from the repo in dev (edit a file, restart the night),
 * or from the copy packed into the export (res://data/content, see scripts/sync-content.sh).
 */
public static class GameContent
{
	public static WorldDef Load()
	{
		var dev = ProjectSettings.GlobalizePath("res://").TrimEnd('/') + "/../content";
		if (!OS.HasFeature("template") && System.IO.Directory.Exists(dev))
		{
			GD.Print($"[content] reading {System.IO.Path.GetFullPath(dev)}");
			return ContentLoader.Load(new DirectorySource(dev));
		}
		GD.Print("[content] reading res://data/content");
		return ContentLoader.Load(new PackedSource("res://data/content"));
	}

	sealed class PackedSource(string root) : IContentSource
	{
		public string Read(string path) => FileAccess.GetFileAsString($"{root}/{path}");

		public IEnumerable<string> List(string dir)
		{
			var files = new List<string>();
			foreach (var f in DirAccess.GetFilesAt($"{root}/{dir}"))
				if (f.EndsWith(".jsonc")) files.Add(f);
			files.Sort(System.StringComparer.Ordinal);
			return files;
		}
	}
}
