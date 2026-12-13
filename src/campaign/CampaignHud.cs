using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Unified campaign HUD &amp; overlay manager for all 5 levels:
/// - Top-right objective checklist, timer, and target direction arrow
/// - Bottom story dialogue &amp; live non-blocking radio messages
/// - Top-center event toasts (Checkpoints, Tasks, Portal Unlocked)
/// - Pause menu (ESC), Level Complete overlay, and Final PatchNotes V2.0.0 Victory screen
/// </summary>
public partial class CampaignHud : CanvasLayer
{
	private const string FontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	/// <summary>
	/// Represents a single line of story or radio dialogue.
	/// </summary>
	/// <param name="Speaker">Name of the character speaking the line.</param>
	/// <param name="Text">Dialogue text content to display.</param>
	public record DialogueLine(string Speaker, string Text);

	/// <summary>
	/// Emitted when a blocking dialogue sequence finishes.
	/// </summary>
	[Signal]
	public delegate void DialogueFinishedEventHandler();

	/// <summary>
	/// Emitted when the player requests advancing to the next level.
	/// </summary>
	[Signal]
	public delegate void NextLevelRequestedEventHandler();

	/// <summary>
	/// Emitted when the player requests restarting the current level.
	/// </summary>
	[Signal]
	public delegate void RestartLevelRequestedEventHandler();

	private FontFile _font;

	// Objective Tracker (bottom-left)
	private PanelContainer _trackerPanel;
	private Label _levelHeaderLabel;
	private Label _timerLabel;
	private Label _deathCounterLabel;
	private Label _tasksLabel;
	private Label _compassLabel;

	// Toast notification (top-center)
	private PanelContainer _toastPanel;
	private Label _toastLabel;
	private float _toastTimer;

	// Story Dialogue / Radio box (bottom-center)
	private PanelContainer _dialoguePanel;
	private Label _speakerLabel;
	private Label _dialogueBodyLabel;
	private Label _continueHintLabel;

	private readonly Queue<DialogueLine> _dialogueQueue = new();
	private DialogueLine _currentLine;
	private float _typewriterChars;
	private bool _dialogueBlocking;
	private float _radioAutoHideTimer;
	private bool _dialogueActive;

	// Pause & Completion overlays
	private ColorRect _pauseOverlay;
	private SettingScreen _settingsOverlay;
	private ColorRect _completeOverlay;
	private Label _completeTitleLabel;
	private Label _completeBodyLabel;
	private Button _completeNextBtn;

	public bool IsBlockingDialogue => _dialogueActive && _dialogueBlocking;
	public bool IsMenuOpen => (_pauseOverlay?.Visible ?? false) || (_completeOverlay?.Visible ?? false);

	/// <summary>
	/// Initializes the HUD canvas layer, hides the cursor, and builds all UI panels.
	/// </summary>
	public override void _Ready()
	{
		Layer = 22;
		ProcessMode = ProcessModeEnum.Always;
		_font = GD.Load<FontFile>(FontPath);
		Input.MouseMode = Input.MouseModeEnum.Hidden;

		BuildObjectiveTracker();
		BuildToastBanner();
		BuildDialogueBox();
		BuildPauseOverlay();
		BuildCompleteOverlay();
	}

	/// <summary>
	/// Restores mouse cursor visibility when the HUD leaves the scene tree.
	/// </summary>
	public override void _ExitTree()
	{
		Input.MouseMode = Input.MouseModeEnum.Visible;
	}

	/// <summary>
	/// Updates toast timers, dialogue typewriter progression, and radio auto-hide timers.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (_toastTimer > 0.0f)
		{
			_toastTimer -= dt;
			if (_toastTimer <= 0.0f && _toastPanel != null)
			{
				_toastPanel.Visible = false;
			}
		}

		if (_dialogueActive && _currentLine != null)
		{
			if (_typewriterChars < _currentLine.Text.Length)
			{
				_typewriterChars = Mathf.Min(_currentLine.Text.Length, _typewriterChars + dt * 52.0f);
				_dialogueBodyLabel.Text = _currentLine.Text[..(int)_typewriterChars];
			}
			else if (!_dialogueBlocking)
			{
				_radioAutoHideTimer -= dt;
				if (_radioAutoHideTimer <= 0.0f)
				{
					AdvanceDialogue();
				}
			}
		}
	}

	/// <summary>
	/// Handles pause toggling, settings dismissal, and blocking dialogue advancement input.
	/// </summary>
	/// <param name="event">Unhandled input event to process.</param>
	public override void _UnhandledInput(InputEvent @event)
	{
		if (@event is InputEventKey key && key.Pressed && !key.Echo)
		{
			if (TerminalHackMinigame.IsActive)
			{
				return;
			}

			if (key.Keycode == Key.Escape && !(_completeOverlay?.Visible ?? false))
			{
				if (_settingsOverlay != null && GodotObject.IsInstanceValid(_settingsOverlay))
				{
					_settingsOverlay.CloseOverlay();
					GetViewport().SetInputAsHandled();
					return;
				}
				TogglePause();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (IsBlockingDialogue && (key.Keycode == Key.Space || key.Keycode == Key.Enter || key.Keycode == Key.E))
			{
				HandleDialogueAdvanceInput();
				GetViewport().SetInputAsHandled();
				return;
			}
		}
		else if (IsBlockingDialogue && @event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
		{
			HandleDialogueAdvanceInput();
			GetViewport().SetInputAsHandled();
		}
	}

	/// <summary>
	/// Updates the objective tracker panel with level title, timer, death count, tasks, and compass text.
	/// </summary>
	/// <param name="levelTitle">Displayed title for the current level.</param>
	/// <param name="elapsedSeconds">Elapsed level time in seconds.</param>
	/// <param name="tasksSummary">Formatted summary of current level objectives.</param>
	/// <param name="compassText">Directional hint text toward the active target.</param>
	/// <param name="deaths">Current player death count for the level.</param>
	public void UpdateTracker(string levelTitle, double elapsedSeconds, string tasksSummary, string compassText, int deaths = 0)
	{
		if (_levelHeaderLabel != null)
		{
			_levelHeaderLabel.Text = levelTitle;
		}
		if (_timerLabel != null)
		{
			int mins = (int)(elapsedSeconds / 60.0);
			double secs = elapsedSeconds % 60.0;
			_timerLabel.Text = $"{mins:00}:{secs:00.0}";
		}
		if (_deathCounterLabel != null)
		{
			_deathCounterLabel.Text = $"Deaths:{deaths}";
		}
		if (_tasksLabel != null)
		{
			_tasksLabel.Text = tasksSummary;
		}
		if (_compassLabel != null)
		{
			_compassLabel.Visible = !string.IsNullOrEmpty(compassText);
			_compassLabel.Text = compassText;
		}
	}

	/// <summary>
	/// Displays a temporary top-center toast notification banner.
	/// </summary>
	/// <param name="message">Notification text to display.</param>
	/// <param name="accentColor">Optional text color override for the toast.</param>
	/// <param name="duration">Display duration in seconds before auto-hiding.</param>
	public void ShowToast(string message, Color? accentColor = null, float duration = 3.0f)
	{
		if (_toastPanel == null || _toastLabel == null)
		{
			return;
		}

		_toastLabel.Text = message;
		_toastLabel.AddThemeColorOverride("font_color", accentColor ?? new Color(0.55f, 1.0f, 0.82f, 1.0f));
		_toastPanel.Visible = true;
		_toastTimer = duration;
	}

	/// <summary>
	/// Queues and starts displaying a sequence of story or radio dialogue lines.
	/// </summary>
	/// <param name="lines">Dialogue lines to enqueue and display.</param>
	/// <param name="blocking">Whether the dialogue blocks gameplay until dismissed.</param>
	public void StartDialogueSequence(IEnumerable<DialogueLine> lines, bool blocking)
	{
		if (blocking)
		{
			_dialogueQueue.Clear();
			_currentLine = null;
			_dialogueActive = false;
		}

		foreach (DialogueLine line in lines)
		{
			_dialogueQueue.Enqueue(line);
		}

		if (!_dialogueActive)
		{
			_dialogueBlocking = blocking;
			AdvanceDialogue();
		}
		else if (blocking)
		{
			_dialogueBlocking = true;
			AdvanceDialogue();
		}
	}

	/// <summary>
	/// Displays a single non-blocking radio message if no blocking dialogue is active.
	/// </summary>
	/// <param name="speaker">Name of the speaker.</param>
	/// <param name="text">Radio message text to display.</param>
	public void ShowRadioMessage(string speaker, string text)
	{
		if (IsBlockingDialogue)
		{
			return;
		}

		_dialogueQueue.Clear();
		_dialogueQueue.Enqueue(new DialogueLine(speaker, text));
		_dialogueBlocking = false;
		AdvanceDialogue();
	}

	/// <summary>
	/// Pauses gameplay and displays the level completion or final victory summary overlay.
	/// </summary>
	/// <param name="levelNumber">Identifier of the completed level.</param>
	/// <param name="clearTime">Clear time in seconds for this run.</param>
	/// <param name="bestTime">Recorded best clear time in seconds, if any.</param>
	/// <param name="isNewBest">Whether this run set a new record time.</param>
	/// <param name="epilogueLine">Short narrative epilogue text for the level.</param>
	/// <param name="isFinalVictory">Whether this clear completes the full campaign.</param>
	/// <param name="deaths">Number of player deaths during this run.</param>
	public void ShowLevelComplete(int levelNumber, double clearTime, double? bestTime, bool isNewBest, string epilogueLine, bool isFinalVictory, int deaths = 0)
	{
		if (_completeOverlay == null)
		{
			return;
		}

		GetTree().Paused = true;
		Input.MouseMode = Input.MouseModeEnum.Visible;

		bool isHardMode = levelNumber >= 6;
		int displayIdx = isHardMode ? (levelNumber - 5) : levelNumber;

		if (isFinalVictory)
		{
			_completeTitleLabel.Text = isHardMode ? "PATCH NOTES — HARD MODE RELEASE" : "PATCH NOTES — OFFICIAL RELEASE";
			_completeTitleLabel.AddThemeColorOverride("font_color", isHardMode
				? new Color(1.0f, 0.78f, 0.35f, 1.0f)
				: new Color(0.50f, 1.0f, 0.78f, 1.0f));

			double total = 0.0;
			int totalDeaths = 0;
			var timeLines = new List<string>();
			var global = Global.Instance;
			int startId = isHardMode ? 6 : 1;
			string prefix = isHardMode ? "X" : "L";
			for (int i = 0; i < 5; i++)
			{
				int id = startId + i;
				double? t = global != null && global.LevelTimes.TryGetValue(id, out double? val) ? val : null;
				int? d = global != null && global.LevelDeaths.TryGetValue(id, out int? dVal) ? dVal : null;
				if (d.HasValue)
				{
					totalDeaths += d.Value;
				}
				if (t.HasValue)
				{
					total += t.Value;
					timeLines.Add($"{prefix}{i + 1}: {t.Value:F1}s");
				}
				else
				{
					timeLines.Add($"{prefix}{i + 1}: —");
				}
			}

			_completeBodyLabel.Text = isHardMode
				? "Features:\n" +
				  " - Added a new Moth like character to the game\n" +
				  "Bugfixes:\n" +
				  " - None\n\n" +
				  "\"It's not a bug, it's a feature.\"\n" +
				  $"{string.Join(" | ", timeLines)}\n" +
				  $"Total Time: {total:F1} s  |  Deaths: {totalDeaths}"
				: "Features:\n" +
				  " - Added a new Moth like character to the game\n" +
				  "Bugfixes:\n" +
				  " - None\n\n" +
				  "\"It's not a bug, it's a feature.\"\n" +
				  $"{string.Join(" | ", timeLines)}\n" +
				  $"Total Time: {total:F1} s  |  Deaths: {totalDeaths}";

			_completeNextBtn.Text = isHardMode ? "Replay from X1" : "Replay from Level 1";
		}
		else
		{
			_completeTitleLabel.Text = isHardMode ? $"HARD LEVEL X{displayIdx} CLEARED!" : $"LEVEL {displayIdx} CLEARED!";
			_completeTitleLabel.AddThemeColorOverride("font_color", isHardMode
				? new Color(1.0f, 0.68f, 0.35f, 1.0f)
				: new Color(0.85f, 0.65f, 1.0f, 1.0f));

			string bestStr = bestTime.HasValue ? $"{bestTime.Value:F2} s" : $"{clearTime:F2} s";
			string badge = isNewBest ? " (NEW RECORD!)" : "";
			_completeBodyLabel.Text =
				$"{epilogueLine}\n\n" +
				$"Time: {clearTime:F2} s{badge}  |  Deaths: {deaths}\n" +
				$"Best Time: {bestStr}";

			_completeNextBtn.Text = isHardMode ? $"Next -> X{displayIdx + 1}" : $"Next -> Level {displayIdx + 1}";
		}

		if (levelNumber == 5 && isFinalVictory)
		{
			var ending = GD.Load<PackedScene>("res://scenes/story/StoryEnding.tscn").Instantiate<StoryEnding>();
			// The comic covers the paused arena. Its final panel stays behind the results.
			SetProcessUnhandledInput(false);
			ending.Finished += () =>
			{
				MoveChild(_completeOverlay, -1);
				_completeOverlay.Show();
				Input.MouseMode = Input.MouseModeEnum.Visible;
				SetProcessUnhandledInput(true);
			};
			AddChild(ending);
		}
		else
		{
			_completeOverlay.Show();
		}
	}

	/// <summary>
	/// Completes the current typewriter line immediately or advances to the next queued line.
	/// </summary>
	private void HandleDialogueAdvanceInput()
	{
		if (_currentLine == null)
		{
			return;
		}

		if (_typewriterChars < _currentLine.Text.Length)
		{
			_typewriterChars = _currentLine.Text.Length;
			_dialogueBodyLabel.Text = _currentLine.Text;
		}
		else
		{
			AdvanceDialogue();
		}
	}

	/// <summary>
	/// Dequeues and displays the next dialogue line, or closes the dialogue box when empty.
	/// </summary>
	private void AdvanceDialogue()
	{
		if (_dialogueQueue.Count == 0)
		{
			bool wasBlocking = _dialogueBlocking;
			_dialogueActive = false;
			_dialogueBlocking = false;
			_currentLine = null;
			if (_dialoguePanel != null)
			{
				_dialoguePanel.Visible = false;
			}
			if (wasBlocking)
			{
				EmitSignal(SignalName.DialogueFinished);
			}
			return;
		}

		_currentLine = _dialogueQueue.Dequeue();
		_dialogueActive = true;
		_typewriterChars = 0.0f;
		_radioAutoHideTimer = 4.2f;

		_speakerLabel.Text = $"[{_currentLine.Speaker}]";
		_speakerLabel.AddThemeColorOverride("font_color", GetSpeakerColor(_currentLine.Speaker));
		_dialogueBodyLabel.Text = "";
		_continueHintLabel.Visible = _dialogueBlocking;
		_dialoguePanel.Visible = true;
	}

	/// <summary>
	/// Resolves the UI display color associated with a given speaker name.
	/// </summary>
	/// <param name="speaker">Speaker identifier string.</param>
	/// <returns>The accent color used for the speaker label.</returns>
	private static Color GetSpeakerColor(string speaker) => speaker.ToUpperInvariant() switch
	{
		"MOTH" or "GLITCH" => new Color(0.82f, 0.52f, 1.0f, 1.0f),
		"NARRATOR" => new Color(0.96f, 0.90f, 0.68f, 1.0f),
		"FIREWALL" => new Color(1.0f, 0.52f, 0.22f, 1.0f),
		"CHATGBD" or "CHATGBD PRO" => new Color(0.28f, 0.96f, 0.76f, 1.0f),
		"DEVELOPER" or "DEVELOPERS" => new Color(1.0f, 0.78f, 0.42f, 1.0f),
		"ADMIN CURSOR" => new Color(1.0f, 0.32f, 0.48f, 1.0f),
		"PROGRAMMER" => new Color(0.45f, 0.96f, 0.62f, 1.0f),
		_ => new Color(0.48f, 0.90f, 1.0f, 1.0f)
	};

	/// <summary>
	/// Toggles the pause menu overlay, scene tree pause state, and cursor visibility.
	/// </summary>
	private void TogglePause()
	{
		if (_pauseOverlay == null)
		{
			return;
		}

		bool open = !_pauseOverlay.Visible;
		_pauseOverlay.Visible = open;
		GetTree().Paused = open;
		Input.MouseMode = open ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Hidden;
	}

	/// <summary>
	/// Builds the bottom-left objective tracker panel.
	/// </summary>
	private void BuildObjectiveTracker()
	{
		// Bottom-left panel occupying 2/5 (40%) of screen width
		_trackerPanel = CreateDarkPanel(new Color(0.08f, 0.09f, 0.15f, 0.84f), new Color(0.48f, 0.34f, 0.78f, 0.88f));
		_trackerPanel.AnchorLeft = 0.0f;
		_trackerPanel.AnchorRight = 0.40f;
		_trackerPanel.AnchorTop = 1.0f;
		_trackerPanel.AnchorBottom = 1.0f;
		_trackerPanel.GrowVertical = Control.GrowDirection.Begin;
		_trackerPanel.OffsetLeft = 6.0f;
		_trackerPanel.OffsetRight = -3.0f;
		_trackerPanel.OffsetTop = -84.0f;
		_trackerPanel.OffsetBottom = -6.0f;
		_trackerPanel.MouseFilter = Control.MouseFilterEnum.Ignore;

		var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		vbox.AddThemeConstantOverride("separation", 2);

		var headerRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		headerRow.AddThemeConstantOverride("separation", 5);
		_levelHeaderLabel = CreatePixelLabel("LVL 1", 6, new Color(0.86f, 0.72f, 1.0f, 1.0f));
		_levelHeaderLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_timerLabel = CreatePixelLabel("00:00.0", 6, new Color(0.65f, 0.95f, 1.0f, 1.0f));
		_timerLabel.HorizontalAlignment = HorizontalAlignment.Right;
		_deathCounterLabel = CreatePixelLabel("Deaths:0", 6, new Color(1.0f, 0.48f, 0.56f, 1.0f));
		_deathCounterLabel.HorizontalAlignment = HorizontalAlignment.Right;
		headerRow.AddChild(_levelHeaderLabel);
		headerRow.AddChild(_timerLabel);
		headerRow.AddChild(_deathCounterLabel);
		vbox.AddChild(headerRow);

		_tasksLabel = CreatePixelLabel("", 6, new Color(0.92f, 0.94f, 0.98f, 1.0f));
		_tasksLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		vbox.AddChild(_tasksLabel);

		_compassLabel = CreatePixelLabel("", 6, new Color(1.0f, 0.88f, 0.45f, 1.0f));
		vbox.AddChild(_compassLabel);

		_trackerPanel.AddChild(vbox);
		AddChild(_trackerPanel);
	}

	/// <summary>
	/// Builds the top-center toast notification panel.
	/// </summary>
	private void BuildToastBanner()
	{
		_toastPanel = CreateDarkPanel(new Color(0.10f, 0.08f, 0.18f, 0.88f), new Color(0.55f, 1.0f, 0.82f, 0.90f));
		_toastPanel.SetAnchorsPreset(Control.LayoutPreset.TopWide);
		_toastPanel.OffsetLeft = 140.0f;
		_toastPanel.OffsetRight = -140.0f;
		_toastPanel.OffsetTop = 36.0f;
		_toastPanel.OffsetBottom = 58.0f;
		_toastPanel.Visible = false;
		_toastPanel.MouseFilter = Control.MouseFilterEnum.Ignore;

		_toastLabel = CreatePixelLabel("", 7, new Color(0.55f, 1.0f, 0.82f, 1.0f));
		_toastLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_toastLabel.VerticalAlignment = VerticalAlignment.Center;
		_toastPanel.AddChild(_toastLabel);
		AddChild(_toastPanel);
	}

	/// <summary>
	/// Builds the bottom-right story dialogue and radio message panel.
	/// </summary>
	private void BuildDialogueBox()
	{
		// Bottom-right panel occupying the remaining 3/5 (60%) of screen width when visible
		_dialoguePanel = CreateDarkPanel(new Color(0.06f, 0.07f, 0.13f, 0.92f), new Color(0.76f, 0.46f, 1.0f, 0.95f));
		_dialoguePanel.AnchorLeft = 0.40f;
		_dialoguePanel.AnchorRight = 1.0f;
		_dialoguePanel.AnchorTop = 1.0f;
		_dialoguePanel.AnchorBottom = 1.0f;
		_dialoguePanel.GrowVertical = Control.GrowDirection.Begin;
		_dialoguePanel.OffsetLeft = 3.0f;
		_dialoguePanel.OffsetRight = -6.0f;
		_dialoguePanel.OffsetTop = -84.0f;
		_dialoguePanel.OffsetBottom = -6.0f;
		_dialoguePanel.Visible = false;
		_dialoguePanel.MouseFilter = Control.MouseFilterEnum.Ignore;

		var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		vbox.AddThemeConstantOverride("separation", 3);

		var topRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		_speakerLabel = CreatePixelLabel("[GLITCH]", 8, new Color(0.82f, 0.52f, 1.0f, 1.0f));
		_speakerLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

		_continueHintLabel = CreatePixelLabel("[SPACE / E -> Next]", 6, new Color(0.75f, 0.80f, 0.92f, 0.90f));
		_continueHintLabel.HorizontalAlignment = HorizontalAlignment.Right;

		topRow.AddChild(_speakerLabel);
		topRow.AddChild(_continueHintLabel);
		vbox.AddChild(topRow);

		_dialogueBodyLabel = CreatePixelLabel("", 7, new Color(0.96f, 0.96f, 1.0f, 1.0f));
		_dialogueBodyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_dialogueBodyLabel.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		vbox.AddChild(_dialogueBodyLabel);

		_dialoguePanel.AddChild(vbox);
		AddChild(_dialoguePanel);
	}

	/// <summary>
	/// Builds the full-screen pause menu overlay and action buttons.
	/// </summary>
	private void BuildPauseOverlay()
	{
		_pauseOverlay = new ColorRect
		{
			Color = new Color(0.02f, 0.02f, 0.06f, 0.68f),
			Visible = false
		};
		_pauseOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		var panel = CreateDarkPanel(new Color(0.08f, 0.10f, 0.17f, 0.96f), new Color(0.28f, 0.92f, 0.96f, 1.0f));
		panel.SetAnchorsPreset(Control.LayoutPreset.Center);
		panel.OffsetLeft = -115.0f;
		panel.OffsetRight = 115.0f;
		panel.OffsetTop = -94.0f;
		panel.OffsetBottom = 94.0f;

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 6);

		var title = CreatePixelLabel("PAUSED", 12, new Color(0.45f, 0.96f, 1.0f, 1.0f));
		title.HorizontalAlignment = HorizontalAlignment.Center;
		vbox.AddChild(title);

		var resumeBtn = CreateMenuButton("Resume");
		resumeBtn.Pressed += TogglePause;
		vbox.AddChild(resumeBtn);

		var settingsBtn = CreateMenuButton("Settings");
		settingsBtn.Pressed += OpenSettingsOverlay;
		vbox.AddChild(settingsBtn);

		var restartBtn = CreateMenuButton("Restart Level");
		restartBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Hidden;
			EmitSignal(SignalName.RestartLevelRequested);
		};
		vbox.AddChild(restartBtn);

		var selectBtn = CreateMenuButton("Level Select");
		selectBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			GetTree().ChangeSceneToFile("res://scenes/menus/Game_Screen.tscn");
		};
		vbox.AddChild(selectBtn);

		var menuBtn = CreateMenuButton("Main Menu");
		menuBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			GetTree().ChangeSceneToFile("res://scenes/menus/StartScreen.tscn");
		};
		vbox.AddChild(menuBtn);

		panel.AddChild(vbox);
		_pauseOverlay.AddChild(panel);
		AddChild(_pauseOverlay);
	}

	/// <summary>
	/// Instantiates and displays the settings overlay on top of the pause menu.
	/// </summary>
	private void OpenSettingsOverlay()
	{
		if (_settingsOverlay != null && GodotObject.IsInstanceValid(_settingsOverlay))
		{
			return;
		}

		PackedScene scene = GD.Load<PackedScene>("res://scenes/menus/SettingScreen.tscn");
		if (scene == null)
		{
			return;
		}

		_settingsOverlay = scene.Instantiate<SettingScreen>();
		_settingsOverlay.IsOverlayMode = true;
		_settingsOverlay.ProcessMode = ProcessModeEnum.Always;
		_settingsOverlay.Closed += () =>
		{
			_settingsOverlay = null;
			if (_pauseOverlay != null)
			{
				_pauseOverlay.Visible = true;
			}
		};

		if (_pauseOverlay != null)
		{
			_pauseOverlay.Visible = false;
		}
		AddChild(_settingsOverlay);
	}

	/// <summary>
	/// Builds the full-screen level completion and victory overlay.
	/// </summary>
	private void BuildCompleteOverlay()
	{
		_completeOverlay = new ColorRect
		{
			Color = new Color(0.02f, 0.02f, 0.06f, 0.78f),
			Visible = false
		};
		_completeOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		var panel = CreateDarkPanel(new Color(0.08f, 0.09f, 0.15f, 0.97f), new Color(0.68f, 0.42f, 1.0f, 1.0f));
		panel.SetAnchorsPreset(Control.LayoutPreset.Center);
		panel.OffsetLeft = -205.0f;
		panel.OffsetRight = 205.0f;
		panel.OffsetTop = -108.0f;
		panel.OffsetBottom = 108.0f;

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 8);

		_completeTitleLabel = CreatePixelLabel("SECTOR CLEARED!", 11, new Color(0.85f, 0.65f, 1.0f, 1.0f));
		_completeTitleLabel.HorizontalAlignment = HorizontalAlignment.Center;
		vbox.AddChild(_completeTitleLabel);

		_completeBodyLabel = CreatePixelLabel("", 7, new Color(0.94f, 0.95f, 1.0f, 1.0f));
		_completeBodyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_completeBodyLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_completeBodyLabel.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		vbox.AddChild(_completeBodyLabel);

		var btnRow = new HBoxContainer();
		btnRow.Alignment = BoxContainer.AlignmentMode.Center;
		btnRow.AddThemeConstantOverride("separation", 10);

		_completeNextBtn = CreateMenuButton("Next");
		_completeNextBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Hidden;
			EmitSignal(SignalName.NextLevelRequested);
		};
		btnRow.AddChild(_completeNextBtn);

		var selectBtn = CreateMenuButton("Level Select");
		selectBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			GetTree().ChangeSceneToFile("res://scenes/menus/Game_Screen.tscn");
		};
		btnRow.AddChild(selectBtn);

		var homeBtn = CreateMenuButton("Menu");
		homeBtn.Pressed += () =>
		{
			GetTree().Paused = false;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			GetTree().ChangeSceneToFile("res://scenes/menus/StartScreen.tscn");
		};
		btnRow.AddChild(homeBtn);

		vbox.AddChild(btnRow);
		panel.AddChild(vbox);
		_completeOverlay.AddChild(panel);
		AddChild(_completeOverlay);
	}

	/// <summary>
	/// Creates a styled dark panel container with a colored pixel border.
	/// </summary>
	/// <param name="bg">Background fill color of the panel.</param>
	/// <param name="border">Border color of the panel.</param>
	/// <returns>The configured panel container.</returns>
	private PanelContainer CreateDarkPanel(Color bg, Color border)
	{
		var panel = new PanelContainer();
		var style = new StyleBoxFlat
		{
			BgColor = bg,
			BorderColor = border,
			BorderWidthLeft = 2,
			BorderWidthRight = 2,
			BorderWidthTop = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomLeft = 4,
			CornerRadiusBottomRight = 4,
			ContentMarginLeft = 8,
			ContentMarginRight = 8,
			ContentMarginTop = 5,
			ContentMarginBottom = 5
		};
		panel.AddThemeStyleboxOverride("panel", style);
		return panel;
	}

	/// <summary>
	/// Creates a pixel-font label with standard dark outline styling.
	/// </summary>
	/// <param name="text">Initial text displayed by the label.</param>
	/// <param name="fontSize">Font size in pixels.</param>
	/// <param name="color">Text foreground color.</param>
	/// <returns>The configured label control.</returns>
	private Label CreatePixelLabel(string text, int fontSize, Color color)
	{
		var label = new Label
		{
			Text = text,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		if (_font != null)
		{
			label.AddThemeFontOverride("font", _font);
		}
		label.AddThemeFontSizeOverride("font_size", fontSize);
		label.AddThemeColorOverride("font_color", color);
		label.AddThemeColorOverride("font_outline_color", new Color(0.03f, 0.03f, 0.08f, 1.0f));
		label.AddThemeConstantOverride("outline_size", 2);
		return label;
	}

	/// <summary>
	/// Creates a styled pixel-font button for pause and completion menus.
	/// </summary>
	/// <param name="text">Text displayed on the button.</param>
	/// <returns>The configured button control.</returns>
	private Button CreateMenuButton(string text)
	{
		var btn = new Button
		{
			Text = text,
			CustomMinimumSize = new Vector2(96.0f, 22.0f)
		};
		if (_font != null)
		{
			btn.AddThemeFontOverride("font", _font);
		}
		btn.AddThemeFontSizeOverride("font_size", 8);

		var normal = new StyleBoxFlat
		{
			BgColor = new Color(0.16f, 0.18f, 0.24f, 1.0f),
			BorderColor = new Color(0.45f, 0.48f, 0.62f, 1.0f),
			BorderWidthLeft = 2,
			BorderWidthRight = 2,
			BorderWidthTop = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 3,
			CornerRadiusTopRight = 3,
			CornerRadiusBottomLeft = 3,
			CornerRadiusBottomRight = 3
		};
		var hover = new StyleBoxFlat
		{
			BgColor = new Color(0.18f, 0.28f, 0.38f, 1.0f),
			BorderColor = new Color(0.32f, 0.94f, 0.98f, 1.0f),
			BorderWidthLeft = 2,
			BorderWidthRight = 2,
			BorderWidthTop = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 3,
			CornerRadiusTopRight = 3,
			CornerRadiusBottomLeft = 3,
			CornerRadiusBottomRight = 3
		};
		btn.AddThemeStyleboxOverride("normal", normal);
		btn.AddThemeStyleboxOverride("hover", hover);
		btn.AddThemeStyleboxOverride("pressed", hover);
		return btn;
	}
}
