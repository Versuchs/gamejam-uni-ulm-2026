using Godot;

public partial class StartScreen : Control
{
	public override void _Ready()
	{
		GetTree().Paused = false;
		Input.MouseMode = Input.MouseModeEnum.Visible;

		Button continueBtn = GetNodeOrNull<Button>("VBoxContainer/Continue");
		if (continueBtn != null)
		{
			var game = Global.Instance;
			bool canContinue = game != null && (game.HasSaveFile || game.UnlockedLevel > 1);
			continueBtn.Disabled = !canContinue;
			if (canContinue)
			{
				int lvl = Mathf.Clamp(game.CurrentLevel, 1, 10);
				continueBtn.Text = lvl >= 6 ? $"Continue (Hard X{lvl - 5})" : $"Continue (Lvl {lvl})";
			}
		}
	}

	private void _on_new_game_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.StartNewGame();
		}
		else
		{
			GetTree().ChangeSceneToFile("res://scenes/level_1.tscn");
		}
	}

	private void _on_continue_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.ContinueGame();
		}
		else
		{
			GetTree().ChangeSceneToFile("res://scenes/level_1.tscn");
		}
	}

	private void _on_level_select_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = false;
		}
		GetTree().ChangeSceneToFile("res://scenes/Game_Screen.tscn");
	}

	private void _on_hard_mode_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = true;
		}
		GetTree().ChangeSceneToFile("res://scenes/Game_Screen.tscn");
	}

	private void _on_settings_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/SettingScreen.tscn");
	}

	private void _on_quit_pressed()
	{
		GetTree().Quit();
	}
}
