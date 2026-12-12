using Godot;

public partial class GameScreen : Control
{
	public override void _Ready()
	{
		GetTree().Paused = false;
		var levels = GetNode<GridContainer>("Levels");
		var game = Global.Instance;
		int unlocked = game?.UnlockedLevel ?? 1;

		foreach (var child in levels.GetChildren())
		{
			if (child is not Button button)
				continue;

			var name = button.Name.ToString();
			if (!name.StartsWith("Level") || !int.TryParse(name["Level".Length..], out int level))
				continue;

			bool isLocked = level > unlocked;
			button.Disabled = isLocked;
			string enemyTag = Global.GetLevelEnemyTag(level);
			button.Text = isLocked
				? $"Level {level} [Gesperrt]"
				: $"Level {level}: {enemyTag}";

			int capturedLevel = level;
			button.Pressed += () => OnLevelButtonPressed(capturedLevel);

			double? seconds = null;
			game?.LevelTimes.TryGetValue(level, out seconds);
			levels.GetNode<Label>($"Time{level}").Text = seconds is double time
				? $"{time:F2} s"
				: "—";
		}
	}

	private void OnLevelButtonPressed(int level)
	{
		if (Global.Instance != null)
		{
			Global.Instance.LoadLevel(level);
		}
		else
		{
			GetTree().ChangeSceneToFile(Global.GetLevelScenePath(level));
		}
	}

	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
