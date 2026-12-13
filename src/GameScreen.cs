using Godot;

public partial class GameScreen : Control
{
	private bool _showingHardMode;
	private Label _titleLabel;
	private Button _normalTabBtn;
	private Button _hardTabBtn;
	private GridContainer _levelsGrid;

	public override void _Ready()
	{
		GetTree().Paused = false;
		Input.MouseMode = Input.MouseModeEnum.Visible;
		_levelsGrid = GetNode<GridContainer>("Levels");
		_titleLabel = GetNodeOrNull<Label>("Title");
		_normalTabBtn = GetNodeOrNull<Button>("ModeTabs/NormalTab");
		_hardTabBtn = GetNodeOrNull<Button>("ModeTabs/HardTab");

		_showingHardMode = Global.Instance?.OpenLevelSelectInHardMode ?? false;

		if (_normalTabBtn != null)
		{
			_normalTabBtn.Pressed += () => SetMode(false);
		}
		if (_hardTabBtn != null)
		{
			_hardTabBtn.Pressed += () => SetMode(true);
		}

		// Wire each of the 5 slot buttons once (resolving actual level ID dynamically from _showingHardMode)
		for (int slot = 1; slot <= 5; slot++)
		{
			Button btn = _levelsGrid.GetNodeOrNull<Button>($"Level{slot}");
			if (btn != null)
			{
				int capturedSlot = slot;
				btn.Pressed += () => OnSlotPressed(capturedSlot);
			}
		}

		RefreshLevelButtons();
	}

	private void SetMode(bool hardMode)
	{
		_showingHardMode = hardMode;
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = hardMode;
		}
		RefreshLevelButtons();
	}

	private void RefreshLevelButtons()
	{
		var game = Global.Instance;
		int unlocked = _showingHardMode
			? (game?.UnlockedHardLevel ?? 1)
			: (game?.UnlockedLevel ?? 1);

		if (_titleLabel != null)
		{
			_titleLabel.Text = _showingHardMode
				? "HARD MODE — CHALLENGE SECTORS (X1–X5)"
				: "LEVEL SELECT (NORMAL 1–5)";
			_titleLabel.AddThemeColorOverride("font_color", _showingHardMode
				? new Color(1.0f, 0.70f, 0.36f, 1.0f)
				: new Color(0.86f, 0.62f, 1.0f, 1.0f));
		}

		if (_normalTabBtn != null)
		{
			_normalTabBtn.Disabled = !_showingHardMode;
		}
		if (_hardTabBtn != null)
		{
			_hardTabBtn.Disabled = _showingHardMode;
		}

		for (int slot = 1; slot <= 5; slot++)
		{
			Button button = _levelsGrid.GetNodeOrNull<Button>($"Level{slot}");
			Label timeLabel = _levelsGrid.GetNodeOrNull<Label>($"Time{slot}");
			if (button == null || timeLabel == null)
			{
				continue;
			}

			int globalLevelId = _showingHardMode ? (5 + slot) : slot;
			bool isLocked = slot > unlocked;
			button.Disabled = isLocked;

			string prefix = _showingHardMode ? $"X{slot}" : $"Lvl {slot}";
			string tag = Global.GetLevelEnemyTag(globalLevelId);
			button.Text = isLocked
				? $"{prefix} [Locked]"
				: $"{prefix}: {tag}";

			double? seconds = null;
			game?.LevelTimes.TryGetValue(globalLevelId, out seconds);
			timeLabel.Text = seconds is double time
				? $"{time:F2} s"
				: "—";
		}
	}

	private void OnSlotPressed(int slot)
	{
		int globalLevelId = _showingHardMode ? (5 + slot) : slot;
		if (Global.Instance != null)
		{
			Global.Instance.LoadLevel(globalLevelId);
		}
		else
		{
			GetTree().ChangeSceneToFile(Global.GetLevelScenePath(globalLevelId));
		}
	}

	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
