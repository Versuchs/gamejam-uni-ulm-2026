using Godot;

public partial class GameScreen : Control
{
	public override void _Ready()
	{
		var levels = GetNode<GridContainer>("Levels");
		var game = Global.Instance;
		foreach (var child in levels.GetChildren())
		{
			if (child is not Button button)
				continue;

			var name = button.Name.ToString();
			if (!name.StartsWith("Level") || !int.TryParse(name["Level".Length..], out int level))
				continue;

			button.Disabled = level > game.UnlockedLevel;
			game.LevelTimes.TryGetValue(level, out var seconds);
			levels.GetNode<Label>($"Time{level}").Text = seconds is double time
				? $"{time:F2} s"
				: "—";
		}
	}

	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
