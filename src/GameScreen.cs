using Godot;

public partial class GameScreen : Control
{
	public override void _Ready()
	{
		var container = GetNode<VBoxContainer>("VBoxContainer");
		foreach (var child in container.GetChildren())
		{
			if (child is not Button button)
				continue;

			var name = button.Name.ToString();
			if (name.StartsWith("Level") && int.TryParse(name["Level".Length..], out int level))
				button.Disabled = level > Global.Instance.UnlockedLevel;
		}
	}
}
