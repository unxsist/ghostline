using Godot;

namespace Ghostline;

/** The entry point. For now: proves the build runs on every platform. */
public partial class Main : Node
{
	public override void _Ready()
	{
		var label = new Label { Text = "GHOSTLINE\nYou have no body. You have until dawn." };
		label.SetAnchorsPreset(Control.LayoutPreset.Center);
		AddChild(label);
	}
}
