using Godot;

/// <summary>Controls the main start screen menu and its navigation actions.</summary>
public partial class StartScreen : Control
{
	/// <summary>Unpauses the game, shows the cursor, and updates the Continue button state.</summary>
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

	/// <summary>Starts a new game from the story intro when New Game is pressed.</summary>
	private void _on_new_game_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.StartNewGame();
		}
		else
		{
			GetTree().ChangeSceneToFile(StoryIntro.ScenePath);
		}
	}

	/// <summary>Resumes the saved playthrough when Continue is pressed.</summary>
	private void _on_continue_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.ContinueGame();
		}
		else
		{
			GetTree().ChangeSceneToFile("res://scenes/levels/level_1.tscn");
		}
	}

	/// <summary>Opens the level select screen in normal mode.</summary>
	private void _on_level_select_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = false;
		}
		GetTree().ChangeSceneToFile("res://scenes/menus/Game_Screen.tscn");
	}

	/// <summary>Opens the level select screen in hard mode.</summary>
	private void _on_hard_mode_pressed()
	{
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = true;
		}
		GetTree().ChangeSceneToFile("res://scenes/menus/Game_Screen.tscn");
	}

	/// <summary>Opens the settings screen.</summary>
	private void _on_settings_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/menus/SettingScreen.tscn");
	}

	/// <summary>Exits the application when Quit is pressed.</summary>
	private void _on_quit_pressed()
	{
		GetTree().Quit();
	}
}
