using Godot;

/// <summary>Controls the level selection menu for normal and hard modes, including record deletion.</summary>
public partial class GameScreen : Control
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	private bool _showingHardMode;
	private Label _titleLabel;
	private Button _normalTabBtn;
	private Button _hardTabBtn;
	private GridContainer _levelsGrid;

	// Delete confirmation popup UI
	private ColorRect _confirmOverlay;
	private Label _confirmBodyLabel;
	private int _pendingDeleteLevelId = -1;

	/// <summary>Initializes UI references, binds mode and level buttons, and refreshes displayed records.</summary>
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

		// Wire each of the 5 slot & delete buttons once (resolving actual level ID dynamically from _showingHardMode)
		for (int slot = 1; slot <= 5; slot++)
		{
			int capturedSlot = slot;
			Button btn = _levelsGrid.GetNodeOrNull<Button>($"Level{slot}");
			if (btn != null)
			{
				btn.Pressed += () => OnSlotPressed(capturedSlot);
			}

			Button delBtn = _levelsGrid.GetNodeOrNull<Button>($"Delete{slot}");
			if (delBtn != null)
			{
				delBtn.Pressed += () => OnDeleteSlotPressed(capturedSlot);
			}
		}

		BuildConfirmPopup();
		RefreshLevelButtons();
	}

	/// <summary>Closes the delete confirmation popup when the Escape key is pressed.</summary>
	/// <param name="event">The unhandled input event.</param>
	public override void _UnhandledInput(InputEvent @event)
	{
		if (_confirmOverlay != null && _confirmOverlay.Visible
			&& @event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
		{
			HideConfirmPopup();
			GetViewport().SetInputAsHandled();
		}
	}

	/// <summary>Switches between normal and hard mode views and updates the level list.</summary>
	/// <param name="hardMode">True to display hard-mode sectors; false for normal levels.</param>
	private void SetMode(bool hardMode)
	{
		_showingHardMode = hardMode;
		if (Global.Instance != null)
		{
			Global.Instance.OpenLevelSelectInHardMode = hardMode;
		}
		RefreshLevelButtons();
	}

	/// <summary>Updates level button labels, lock states, and saved time and death displays.</summary>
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
			Label deathsLabel = _levelsGrid.GetNodeOrNull<Label>($"Deaths{slot}");
			Button delButton = _levelsGrid.GetNodeOrNull<Button>($"Delete{slot}");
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

			int? deaths = null;
			game?.LevelDeaths.TryGetValue(globalLevelId, out deaths);
			if (deathsLabel != null)
			{
				deathsLabel.Text = deaths is int d
					? $"Deaths: {d}"
					: "—";
			}

			if (delButton != null)
			{
				bool hasData = seconds.HasValue || deaths.HasValue;
				delButton.Disabled = !hasData;
				delButton.Modulate = hasData ? Colors.White : new Color(0.60f, 0.60f, 0.65f, 0.45f);
			}
		}
	}

	/// <summary>Loads the level corresponding to the selected menu slot.</summary>
	/// <param name="slot">The one-based level slot index in the current mode.</param>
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

	/// <summary>Opens the confirmation popup to delete saved records for the selected slot.</summary>
	/// <param name="slot">The one-based level slot index in the current mode.</param>
	private void OnDeleteSlotPressed(int slot)
	{
		int globalLevelId = _showingHardMode ? (5 + slot) : slot;
		_pendingDeleteLevelId = globalLevelId;

		if (_confirmBodyLabel != null)
		{
			string name = Global.GetLevelDisplayName(globalLevelId);
			_confirmBodyLabel.Text = $"Delete saved Time & Deaths for:\n{name}?";
		}

		if (_confirmOverlay != null)
		{
			_confirmOverlay.Visible = true;
		}
	}

	/// <summary>Deletes the pending level's saved records and refreshes the screen.</summary>
	private void ConfirmDeletePendingLevel()
	{
		if (_pendingDeleteLevelId >= 1 && _pendingDeleteLevelId <= 10)
		{
			Global.Instance?.ResetLevelRecord(_pendingDeleteLevelId);
		}
		HideConfirmPopup();
		RefreshLevelButtons();
	}

	/// <summary>Hides the delete confirmation popup and clears the pending target level.</summary>
	private void HideConfirmPopup()
	{
		_pendingDeleteLevelId = -1;
		if (_confirmOverlay != null)
		{
			_confirmOverlay.Visible = false;
		}
	}

	/// <summary>Constructs the modal confirmation dialog used when deleting a level record.</summary>
	private void BuildConfirmPopup()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);

		_confirmOverlay = new ColorRect
		{
			Color = new Color(0.02f, 0.02f, 0.06f, 0.78f),
			Visible = false,
			MouseFilter = MouseFilterEnum.Stop
		};
		_confirmOverlay.SetAnchorsPreset(LayoutPreset.FullRect);

		var panel = new PanelContainer();
		var panelStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.08f, 0.07f, 0.14f, 0.98f),
			BorderColor = new Color(1.0f, 0.36f, 0.44f, 1.0f),
			BorderWidthLeft = 2,
			BorderWidthRight = 2,
			BorderWidthTop = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomLeft = 4,
			CornerRadiusBottomRight = 4,
			ContentMarginLeft = 14,
			ContentMarginRight = 14,
			ContentMarginTop = 12,
			ContentMarginBottom = 12
		};
		panel.AddThemeStyleboxOverride("panel", panelStyle);
		panel.SetAnchorsPreset(LayoutPreset.Center);
		panel.OffsetLeft = -165.0f;
		panel.OffsetRight = 165.0f;
		panel.OffsetTop = -62.0f;
		panel.OffsetBottom = 62.0f;

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 10);

		var titleLabel = new Label
		{
			Text = "DELETE LEVEL RECORD?",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		if (font != null) titleLabel.AddThemeFontOverride("font", font);
		titleLabel.AddThemeFontSizeOverride("font_size", 10);
		titleLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.44f, 0.50f, 1.0f));
		titleLabel.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.02f, 0.08f, 1.0f));
		titleLabel.AddThemeConstantOverride("outline_size", 2);
		vbox.AddChild(titleLabel);

		_confirmBodyLabel = new Label
		{
			Text = "Delete saved Time & Deaths for this level?",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsVertical = SizeFlags.ExpandFill
		};
		if (font != null) _confirmBodyLabel.AddThemeFontOverride("font", font);
		_confirmBodyLabel.AddThemeFontSizeOverride("font_size", 7);
		_confirmBodyLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.94f, 1.0f, 1.0f));
		vbox.AddChild(_confirmBodyLabel);

		var btnRow = new HBoxContainer
		{
			Alignment = BoxContainer.AlignmentMode.Center
		};
		btnRow.AddThemeConstantOverride("separation", 12);

		var confirmBtn = new Button
		{
			Text = "Delete",
			CustomMinimumSize = new Vector2(96.0f, 24.0f)
		};
		if (font != null) confirmBtn.AddThemeFontOverride("font", font);
		confirmBtn.AddThemeFontSizeOverride("font_size", 8);
		confirmBtn.AddThemeColorOverride("font_color", new Color(1.0f, 0.50f, 0.54f, 1.0f));
		confirmBtn.Pressed += ConfirmDeletePendingLevel;
		btnRow.AddChild(confirmBtn);

		var cancelBtn = new Button
		{
			Text = "Cancel",
			CustomMinimumSize = new Vector2(96.0f, 24.0f)
		};
		if (font != null) cancelBtn.AddThemeFontOverride("font", font);
		cancelBtn.AddThemeFontSizeOverride("font_size", 8);
		cancelBtn.Pressed += HideConfirmPopup;
		btnRow.AddChild(cancelBtn);

		vbox.AddChild(btnRow);
		panel.AddChild(vbox);
		_confirmOverlay.AddChild(panel);
		AddChild(_confirmOverlay);
	}

	/// <summary>Returns to the start screen when the back button is pressed.</summary>
	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/menus/StartScreen.tscn");
	}
}
