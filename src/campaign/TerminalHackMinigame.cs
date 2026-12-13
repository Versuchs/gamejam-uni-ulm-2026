using Godot;
using System;

/// <summary>
/// Retro pixel-art paused-background directional hacking minigame for Terminals / Caches.
/// Features a sharp CRT pixel-art console bezel, scanlines, beveled pixel keycaps,
/// and true 7x7 bitmap-stepped pixel arrows (Up / Down / Left / Right via Arrow Keys or WASD).
/// </summary>
public partial class TerminalHackMinigame : CanvasLayer
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	public static bool IsActive { get; private set; }

	/// <summary>
	/// Emitted when the player successfully inputs the full arrow sequence.
	/// </summary>
	[Signal]
	public delegate void HackSucceededEventHandler();

	/// <summary>
	/// Emitted when the player cancels the hacking minigame.
	/// </summary>
	[Signal]
	public delegate void HackCancelledEventHandler();

	/// <summary>
	/// Directional inputs used in a terminal hacking sequence.
	/// </summary>
	public enum HackDir { Up = 0, Down = 1, Left = 2, Right = 3 }

	private string _terminalTitle = "CACHE TERMINAL";
	private int _sequenceLength = 5;
	private HackDir[] _sequence;
	private int _currentIndex;
	private bool _finished;
	private float _finishDelay;
	private float _errorFlashTimer;
	private float _animTime;
	private bool _wasPausedBefore;

	private PixelConsoleFrame _card;
	private Label _statusLabel;
	private ArrowSequenceDisplay _arrowDisplay;

	/// <summary>
	/// Configures the terminal header title and directional sequence length.
	/// </summary>
	/// <param name="title">Display title for the hacked terminal.</param>
	/// <param name="sequenceLength">Number of directional inputs required to succeed.</param>
	public void Configure(string title, int sequenceLength = 5)
	{
		_terminalTitle = string.IsNullOrWhiteSpace(title)
			? "CACHE TERMINAL"
			: title.Replace("[E]", "").Trim().ToUpperInvariant();
		_sequenceLength = Mathf.Clamp(sequenceLength, 4, 7);
	}

	/// <summary>
	/// Pauses the scene tree, generates the hacking sequence, and constructs the console UI.
	/// </summary>
	public override void _Ready()
	{
		Layer = 35;
		ProcessMode = ProcessModeEnum.Always;
		IsActive = true;

		_wasPausedBefore = GetTree().Paused;
		GetTree().Paused = true;

		GenerateSequence();
		BuildUi();
	}

	/// <summary>
	/// Clears the global active flag when the minigame leaves the scene tree.
	/// </summary>
	public override void _ExitTree()
	{
		IsActive = false;
	}

	/// <summary>
	/// Generates a random sequence of directional inputs for the current hack attempt.
	/// </summary>
	private void GenerateSequence()
	{
		_sequence = new HackDir[_sequenceLength];
		for (int i = 0; i < _sequenceLength; i++)
		{
			_sequence[i] = (HackDir)(int)(GD.Randi() % 4);
		}
		_currentIndex = 0;
	}

	/// <summary>
	/// Builds the dimmed backdrop, pixel console frame, labels, and arrow sequence display.
	/// </summary>
	private void BuildUi()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);

		var backdrop = new ColorRect
		{
			Color = new Color(0.02f, 0.03f, 0.06f, 0.76f),
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(backdrop);

		_card = new PixelConsoleFrame
		{
			Size = new Vector2(368.0f, 162.0f),
			TextureFilter = CanvasItem.TextureFilterEnum.Nearest
		};
		_card.SetAnchorsPreset(Control.LayoutPreset.Center);
		_card.OffsetLeft = -184.0f;
		_card.OffsetRight = 184.0f;
		_card.OffsetTop = -81.0f;
		_card.OffsetBottom = 81.0f;
		AddChild(_card);

		var header = new Label
		{
			Position = new Vector2(18.0f, 7.0f),
			Size = new Vector2(316.0f, 16.0f),
			HorizontalAlignment = HorizontalAlignment.Left,
			Text = $">_ HACK // {_terminalTitle}"
		};
		ApplyFont(header, font, 8, new Color(0.32f, 1.0f, 0.86f, 1.0f));
		_card.AddChild(header);

		var sub = new Label
		{
			Position = new Vector2(12.0f, 30.0f),
			Size = new Vector2(344.0f, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "INPUT PIXEL SEQUENCE (ARROW KEYS OR WASD)"
		};
		ApplyFont(sub, font, 6, new Color(0.76f, 0.88f, 0.98f, 1.0f));
		_card.AddChild(sub);

		_arrowDisplay = new ArrowSequenceDisplay
		{
			Position = new Vector2(16.0f, 48.0f),
			Size = new Vector2(336.0f, 64.0f),
			TextureFilter = CanvasItem.TextureFilterEnum.Nearest
		};
		_arrowDisplay.SetState(_sequence, _currentIndex, false);
		_card.AddChild(_arrowDisplay);

		_statusLabel = new Label
		{
			Position = new Vector2(12.0f, 118.0f),
			Size = new Vector2(344.0f, 16.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "MATCH EACH ARROW  |  [ESC] ABORT"
		};
		ApplyFont(_statusLabel, font, 6, new Color(1.0f, 0.92f, 0.48f, 1.0f));
		_card.AddChild(_statusLabel);

		var pauseNote = new Label
		{
			Position = new Vector2(12.0f, 136.0f),
			Size = new Vector2(344.0f, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "[ SYSTEM PAUSED DURING OVERRIDE ]"
		};
		ApplyFont(pauseNote, font, 5, new Color(0.45f, 0.72f, 0.82f, 0.92f));
		_card.AddChild(pauseNote);
	}

	/// <summary>
	/// Applies the pixel font, size, foreground color, and dark outline to a label.
	/// </summary>
	/// <param name="lbl">Target label to style.</param>
	/// <param name="font">Font resource to apply when available.</param>
	/// <param name="size">Font size in pixels.</param>
	/// <param name="color">Foreground text color.</param>
	private static void ApplyFont(Label lbl, FontFile font, int size, Color color)
	{
		if (font != null)
		{
			lbl.AddThemeFontOverride("font", font);
		}
		lbl.AddThemeFontSizeOverride("font_size", size);
		lbl.AddThemeColorOverride("font_color", color);
		lbl.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.03f, 0.06f, 1.0f));
		lbl.AddThemeConstantOverride("outline_size", 2);
	}

	/// <summary>
	/// Animates console error shake, LED states, arrow bounce, and completion delay.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_animTime += dt;

		if (_errorFlashTimer > 0.0f)
		{
			_errorFlashTimer = Mathf.Max(0.0f, _errorFlashTimer - dt);
			float shake = Mathf.Floor((((int)(_animTime * 55.0f) % 2 == 0 ? 1.0f : -1.0f) * (_errorFlashTimer * 16.0f)) / 2.0f) * 2.0f;
			if (_card != null)
			{
				_card.OffsetLeft = -184.0f + shake;
				_card.OffsetRight = 184.0f + shake;
			}
		}
		else if (_card != null)
		{
			_card.OffsetLeft = -184.0f;
			_card.OffsetRight = 184.0f;
		}

		_card?.SetAnimState(_animTime, _errorFlashTimer > 0.0f, _finished);
		_arrowDisplay?.SetAnimTime(_animTime, _errorFlashTimer > 0.0f);

		if (_finished)
		{
			_finishDelay -= dt;
			if (_finishDelay <= 0.0f)
			{
				CloseAndEmit(succeeded: true);
			}
		}
	}

	/// <summary>
	/// Processes directional key presses and escape cancellation for the hacking sequence.
	/// </summary>
	/// <param name="event">Incoming input event to evaluate.</param>
	public override void _Input(InputEvent @event)
	{
		if (_finished || @event is not InputEventKey keyEvent || !keyEvent.Pressed || keyEvent.Echo)
		{
			return;
		}

		if (keyEvent.Keycode == Key.Escape)
		{
			GetViewport().SetInputAsHandled();
			CloseAndEmit(succeeded: false);
			return;
		}

		HackDir? inputDir = keyEvent.Keycode switch
		{
			Key.Up or Key.W => HackDir.Up,
			Key.Down or Key.S => HackDir.Down,
			Key.Left or Key.A => HackDir.Left,
			Key.Right or Key.D => HackDir.Right,
			_ => null
		};

		if (inputDir == null)
		{
			return;
		}

		GetViewport().SetInputAsHandled();

		if (inputDir.Value == _sequence[_currentIndex])
		{
			_currentIndex++;
			_arrowDisplay?.SetState(_sequence, _currentIndex, false);

			if (_currentIndex >= _sequence.Length)
			{
				_finished = true;
				_finishDelay = 0.28f;
				if (_statusLabel != null)
				{
					_statusLabel.Text = "ACCESS GRANTED! TERMINAL HACKED!";
					_statusLabel.AddThemeColorOverride("font_color", new Color(0.36f, 1.0f, 0.64f, 1.0f));
				}
			}
			else if (_statusLabel != null)
			{
				_statusLabel.Text = $"BYTE {_currentIndex}/{_sequence.Length} ACCEPTED!";
				_statusLabel.AddThemeColorOverride("font_color", new Color(0.42f, 1.0f, 0.78f, 1.0f));
			}
		}
		else
		{
			_currentIndex = 0;
			_errorFlashTimer = 0.32f;
			_arrowDisplay?.SetState(_sequence, _currentIndex, true);
			if (_statusLabel != null)
			{
				_statusLabel.Text = "SYNTAX ERROR! SEQUENCE RESET!";
				_statusLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.34f, 0.42f, 1.0f));
			}
		}
	}

	/// <summary>
	/// Restores prior pause state, emits the outcome signal, and frees the minigame overlay.
	/// </summary>
	/// <param name="succeeded">True if the hack succeeded; false if cancelled.</param>
	private void CloseAndEmit(bool succeeded)
	{
		IsActive = false;
		GetTree().Paused = _wasPausedBefore;
		if (succeeded)
		{
			EmitSignal(SignalName.HackSucceeded);
		}
		else
		{
			EmitSignal(SignalName.HackCancelled);
		}
		QueueFree();
	}

	/// <summary>
	/// Sharp pixel-art retro terminal chassis with double pixel border, header bar, LEDs, and CRT scanlines.
	/// </summary>
	private partial class PixelConsoleFrame : Control
	{
		private float _time;
		private bool _error;
		private bool _done;

		/// <summary>
		/// Updates animation time and status flags for the console frame and triggers a redraw.
		/// </summary>
		/// <param name="time">Elapsed animation time in seconds.</param>
		/// <param name="error">Whether an input error flash is active.</param>
		/// <param name="done">Whether the hacking sequence is complete.</param>
		public void SetAnimState(float time, bool error, bool done)
		{
			_time = time;
			_error = error;
			_done = done;
			QueueRedraw();
		}

		/// <summary>
		/// Renders the double-bezel pixel terminal chassis, blinking LEDs, and CRT scanlines.
		/// </summary>
		public override void _Draw()
		{
			float w = Size.X;
			float h = Size.Y;
			float px = 2.0f;

			Color outerBorder = _error
				? new Color(1.0f, 0.28f, 0.38f, 1.0f)
				: (_done ? new Color(0.32f, 1.0f, 0.62f, 1.0f) : new Color(0.24f, 0.92f, 0.90f, 1.0f));
			Color innerBorder = new Color(0.14f, 0.24f, 0.34f, 1.0f);
			Color screenBg = new Color(0.04f, 0.07f, 0.11f, 0.98f);
			Color titleBg = new Color(0.08f, 0.15f, 0.22f, 1.0f);

			// Drop shadow in stepped pixels
			DrawRect(new Rect2(6.0f, 6.0f, w, h), new Color(0.0f, 0.0f, 0.0f, 0.55f), true);

			// Sharp double-bezel pixel frame (0px radius!)
			PixelArtDraw.PixelBox(this, new Rect2(0.0f, 0.0f, w, h), screenBg, outerBorder, px);
			PixelArtDraw.PixelBox(this, new Rect2(4.0f, 4.0f, w - 8.0f, h - 8.0f), screenBg, innerBorder, px);

			// Retro terminal header strip + pixel status LEDs
			DrawRect(new Rect2(6.0f, 6.0f, w - 12.0f, 18.0f), titleBg, true);
			DrawRect(new Rect2(6.0f, 24.0f, w - 12.0f, 2.0f), outerBorder, true);

			bool ledBlink = ((int)(_time * 6.0f) % 2) == 0;
			DrawRect(new Rect2(w - 28.0f, 12.0f, 4.0f, 4.0f), _error ? new Color(1.0f, 0.25f, 0.32f, 1.0f) : new Color(0.32f, 1.0f, 0.62f, ledBlink ? 1.0f : 0.45f), true);
			DrawRect(new Rect2(w - 20.0f, 12.0f, 4.0f, 4.0f), new Color(1.0f, 0.84f, 0.28f, ledBlink ? 0.5f : 1.0f), true);
			DrawRect(new Rect2(w - 12.0f, 12.0f, 4.0f, 4.0f), outerBorder, true);

			// Subtle retro pixel CRT scanlines across the terminal screen
			for (float sy = 28.0f; sy < h - 8.0f; sy += 4.0f)
			{
				DrawRect(new Rect2(6.0f, sy, w - 12.0f, 2.0f), new Color(0.0f, 0.02f, 0.04f, 0.24f), true);
			}

			// Corner pixel bolt accents
			DrawRect(new Rect2(8.0f, h - 12.0f, 4.0f, 4.0f), innerBorder, true);
			DrawRect(new Rect2(w - 12.0f, h - 12.0f, 4.0f, 4.0f), innerBorder, true);
		}
	}

	/// <summary>
	/// Draws retro beveled pixel keycaps with true 7x7 bitmap pixel-art arrows!
	/// </summary>
	private partial class ArrowSequenceDisplay : Control
	{
		// Crisp 7x7 pixel-art arrow bitmaps
		private static readonly string[] ArrowUpBitmap =
		{
			"...#...",
			"..###..",
			".#####.",
			"#######",
			"..###..",
			"..###..",
			"..###.."
		};

		private static readonly string[] ArrowDownBitmap =
		{
			"..###..",
			"..###..",
			"..###..",
			"#######",
			".#####.",
			"..###..",
			"...#..."
		};

		private static readonly string[] ArrowLeftBitmap =
		{
			"...#...",
			"..##...",
			".######",
			"#######",
			".######",
			"..##...",
			"...#..."
		};

		private static readonly string[] ArrowRightBitmap =
		{
			"...#...",
			"...##..",
			"######.",
			"#######",
			"######.",
			"...##..",
			"...#..."
		};

		private HackDir[] _dirs = Array.Empty<HackDir>();
		private int _doneCount;
		private bool _errorFlash;
		private float _time;

		/// <summary>
		/// Updates the displayed arrow sequence, completion progress, and error state.
		/// </summary>
		/// <param name="dirs">Ordered array of required directional inputs.</param>
		/// <param name="doneCount">Number of inputs matched so far.</param>
		/// <param name="errorFlash">Whether error flash styling is active.</param>
		public void SetState(HackDir[] dirs, int doneCount, bool errorFlash)
		{
			_dirs = dirs ?? Array.Empty<HackDir>();
			_doneCount = doneCount;
			_errorFlash = errorFlash;
			QueueRedraw();
		}

		/// <summary>
		/// Updates the animation timestamp and error flash flag and queues a redraw.
		/// </summary>
		/// <param name="time">Elapsed animation time in seconds.</param>
		/// <param name="errorFlash">Whether error flash styling is active.</param>
		public void SetAnimTime(float time, bool errorFlash)
		{
			_time = time;
			_errorFlash = errorFlash;
			QueueRedraw();
		}

		/// <summary>
		/// Draws the row of beveled pixel keycaps and their bitmap directional arrows.
		/// </summary>
		public override void _Draw()
		{
			if (_dirs.Length == 0)
			{
				return;
			}

			float boxSize = 44.0f;
			float spacing = 10.0f;
			float totalW = _dirs.Length * boxSize + (_dirs.Length - 1) * spacing;
			float startX = Mathf.Floor((Size.X - totalW) * 0.5f / 2.0f) * 2.0f;
			float topY = Mathf.Floor((Size.Y - boxSize) * 0.5f / 2.0f) * 2.0f;

			for (int i = 0; i < _dirs.Length; i++)
			{
				float x = startX + i * (boxSize + spacing);
				bool isDone = i < _doneCount;
				bool isCurrent = i == _doneCount;

				float bounceY = isCurrent ? Mathf.Floor(Mathf.Sin(_time * 9.0f) * 2.0f) * 2.0f : 0.0f;
				float y = topY + bounceY;

				Color bg;
				Color border;
				Color highlight;
				Color shadow;
				Color arrowCol;

				if (_errorFlash)
				{
					bg = new Color(0.28f, 0.05f, 0.09f, 1.0f);
					border = new Color(1.0f, 0.26f, 0.36f, 1.0f);
					highlight = new Color(1.0f, 0.55f, 0.62f, 0.65f);
					shadow = new Color(0.14f, 0.02f, 0.04f, 1.0f);
					arrowCol = new Color(1.0f, 0.55f, 0.60f, 1.0f);
				}
				else if (isDone)
				{
					bg = new Color(0.07f, 0.24f, 0.16f, 1.0f);
					border = new Color(0.32f, 1.0f, 0.62f, 1.0f);
					highlight = new Color(0.52f, 1.0f, 0.78f, 0.55f);
					shadow = new Color(0.03f, 0.12f, 0.08f, 1.0f);
					arrowCol = new Color(0.45f, 1.0f, 0.72f, 1.0f);
				}
				else if (isCurrent)
				{
					bg = new Color(0.12f, 0.22f, 0.34f, 1.0f);
					border = new Color(1.0f, 0.88f, 0.30f, 1.0f);
					highlight = new Color(1.0f, 0.96f, 0.62f, 0.75f);
					shadow = new Color(0.05f, 0.10f, 0.18f, 1.0f);
					arrowCol = new Color(1.0f, 0.95f, 0.52f, 1.0f);
				}
				else
				{
					bg = new Color(0.08f, 0.10f, 0.16f, 1.0f);
					border = new Color(0.32f, 0.44f, 0.62f, 1.0f);
					highlight = new Color(0.48f, 0.60f, 0.78f, 0.40f);
					shadow = new Color(0.04f, 0.05f, 0.09f, 1.0f);
					arrowCol = new Color(0.72f, 0.82f, 0.96f, 0.90f);
				}

				// Pixel keycap shadow + outer border + 3D pixel bevel!
				DrawRect(new Rect2(x + 2.0f, y + 4.0f, boxSize, boxSize), new Color(0.0f, 0.0f, 0.0f, 0.5f), true);
				PixelArtDraw.PixelBox(this, new Rect2(x, y, boxSize, boxSize), bg, border, 2.0f);
				DrawRect(new Rect2(x + 2.0f, y + 2.0f, boxSize - 4.0f, 2.0f), highlight, true);
				DrawRect(new Rect2(x + 2.0f, y + boxSize - 4.0f, boxSize - 4.0f, 2.0f), shadow, true);

				// Crisp 7x7 pixel-art bitmap arrow centered inside the keycap (cell = 3px -> 21x21)
				DrawPixelArrow(x + (boxSize - 21.0f) * 0.5f, y + (boxSize - 21.0f) * 0.5f, _dirs[i], arrowCol, shadow);
			}
		}

		/// <summary>
		/// Renders a single 7x7 bitmap directional arrow with a drop shadow.
		/// </summary>
		/// <param name="ox">Top-left X coordinate of the arrow bitmap.</param>
		/// <param name="oy">Top-left Y coordinate of the arrow bitmap.</param>
		/// <param name="dir">Direction the arrow points.</param>
		/// <param name="col">Primary fill color of the arrow pixels.</param>
		/// <param name="shadowCol">Shadow color drawn beneath each arrow pixel.</param>
		private void DrawPixelArrow(float ox, float oy, HackDir dir, Color col, Color shadowCol)
		{
			string[] bmp = dir switch
			{
				HackDir.Up => ArrowUpBitmap,
				HackDir.Down => ArrowDownBitmap,
				HackDir.Left => ArrowLeftBitmap,
				_ => ArrowRightBitmap
			};

			float cell = 3.0f;
			for (int row = 0; row < bmp.Length; row++)
			{
				string line = bmp[row];
				for (int colIdx = 0; colIdx < line.Length; colIdx++)
				{
					if (line[colIdx] == '#')
					{
						float px = Mathf.Floor(ox + colIdx * cell);
						float py = Mathf.Floor(oy + row * cell);
						DrawRect(new Rect2(px + 1.0f, py + 2.0f, cell, cell), shadowCol, true);
						DrawRect(new Rect2(px, py, cell, cell), col, true);
					}
				}
			}
		}
	}
}
