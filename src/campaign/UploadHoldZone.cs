using Godot;

/// <summary>
/// King-of-the-Hill "Hold the Zone" Data Upload Challenge!
/// The player must stay inside the holographic zone for UploadDuration seconds
/// (often while fending off ambushes). Stepping outside slowly decays progress.
/// </summary>
public partial class UploadHoldZone : Area2D
{
	/// <summary>
	/// Emitted the first time the living player starts uploading inside this zone.
	/// </summary>
	/// <param name="zone">The upload hold zone that started.</param>
	[Signal]
	public delegate void UploadStartedEventHandler(UploadHoldZone zone);

	/// <summary>
	/// Emitted when upload progress reaches 100 percent.
	/// </summary>
	/// <param name="zone">The upload hold zone that completed.</param>
	/// <param name="taskKey">Objective key associated with this upload zone.</param>
	[Signal]
	public delegate void UploadCompletedEventHandler(UploadHoldZone zone, string taskKey);

	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	public string TaskKey { get; private set; } = "upload";
	public float UploadDuration { get; private set; } = 10.0f;
	public float ZoneHalfWidth { get; private set; } = 46.0f;
	public float ZoneHeight { get; private set; } = 54.0f;
	public bool IsCompleted { get; private set; }
	public float Progress { get; private set; }

	private bool _playerInside;
	private bool _startedNotified;
	private float _time;
	private Label _label;
	private string _zoneTitle = "HOLD UPLOAD ZONE";

	/// <summary>
	/// Configures the objective key, display title, hold duration, and zone half-width.
	/// </summary>
	/// <param name="taskKey">Objective key associated with this upload zone.</param>
	/// <param name="title">Display title shown above the zone.</param>
	/// <param name="durationSeconds">Total seconds required inside the zone to finish uploading.</param>
	/// <param name="halfWidth">Half-width of the upload zone in pixels.</param>
	public void Configure(string taskKey, string title, float durationSeconds, float halfWidth = 46.0f)
	{
		TaskKey = taskKey;
		_zoneTitle = title;
		UploadDuration = Mathf.Max(2.0f, durationSeconds);
		ZoneHalfWidth = Mathf.Max(26.0f, halfWidth);
	}

	/// <summary>
	/// Initializes the upload zone collision shape, progress label, and overlap callbacks.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 2;
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitorable = false;

		var shape = new CollisionShape2D
		{
			Position = new Vector2(0.0f, -ZoneHeight * 0.5f),
			Shape = new RectangleShape2D { Size = new Vector2(ZoneHalfWidth * 2.0f, ZoneHeight) }
		};
		AddChild(shape);

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_label = new Label
		{
			Position = new Vector2(-72.0f, -ZoneHeight - 16.0f),
			Size = new Vector2(144.0f, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = $"{_zoneTitle} (0%)"
		};
		if (font != null)
		{
			_label.AddThemeFontOverride("font", font);
		}
		_label.AddThemeFontSizeOverride("font_size", 6);
		_label.AddThemeColorOverride("font_color", new Color(0.52f, 0.94f, 1.0f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.12f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		AddChild(_label);

		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	/// <summary>
	/// Advances or decays upload progress based on whether a living player occupies the zone.
	/// </summary>
	/// <param name="delta">Elapsed physics frame time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		if (IsCompleted)
		{
			QueueRedraw();
			return;
		}

		// Verify player is alive while inside
		bool activeInside = _playerInside;
		if (activeInside)
		{
			Node2D player = GetTree()?.GetFirstNodeInGroup("player") as Node2D;
			PlayerHealth hp = player?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			if (hp != null && hp.IsDead)
			{
				activeInside = false;
			}
		}

		if (activeInside)
		{
			if (!_startedNotified)
			{
				_startedNotified = true;
				EmitSignal(SignalName.UploadStarted, this);
			}

			Progress = Mathf.Min(1.0f, Progress + dt / UploadDuration);
			if (Progress >= 1.0f)
			{
				IsCompleted = true;
				if (_label != null)
				{
					_label.Text = "UPLOAD 100% — DONE!";
					_label.AddThemeColorOverride("font_color", new Color(0.42f, 1.0f, 0.68f, 1.0f));
				}
				EmitSignal(SignalName.UploadCompleted, this, TaskKey);
			}
		}
		else if (Progress > 0.0f)
		{
			// Gentle decay when stepping outside so holding the zone genuinely matters!
			Progress = Mathf.Max(0.0f, Progress - dt * 0.045f);
		}

		if (!IsCompleted && _label != null)
		{
			int pct = Mathf.RoundToInt(Progress * 100.0f);
			_label.Text = activeInside
				? $"UPLOADING... {pct}%"
				: $"{_zoneTitle} ({pct}%)";
			_label.AddThemeColorOverride("font_color", activeInside
				? new Color(0.45f, 1.0f, 0.80f, 1.0f)
				: new Color(0.65f, 0.88f, 1.0f, 0.92f));
		}

		QueueRedraw();
	}

	/// <summary>
	/// Marks the player as inside the upload zone upon entering.
	/// </summary>
	/// <param name="body">Physics body that entered the zone.</param>
	private void OnBodyEntered(Node2D body)
	{
		if (body != null && body.IsInGroup("player"))
		{
			_playerInside = true;
		}
	}

	/// <summary>
	/// Marks the player as outside the upload zone upon leaving.
	/// </summary>
	/// <param name="body">Physics body that exited the zone.</param>
	private void OnBodyExited(Node2D body)
	{
		if (body != null && body.IsInGroup("player"))
		{
			_playerInside = false;
		}
	}

	/// <summary>
	/// Draws the floor beacon, holographic upload column, posts, and progress bar.
	/// </summary>
	public override void _Draw()
	{
		Color accent = IsCompleted
			? new Color(0.32f, 1.0f, 0.62f, 1.0f)
			: (_playerInside ? new Color(0.55f, 1.0f, 0.85f, 1.0f) : new Color(0.42f, 0.78f, 1.0f, 1.0f));

		float pulse = 0.75f + 0.25f * Mathf.Sin(_time * (_playerInside ? 12.0f : 5.0f));

		// Floor beacon strip
		DrawRect(new Rect2(-ZoneHalfWidth, -3.0f, ZoneHalfWidth * 2.0f, 4.0f), new Color(accent.R, accent.G, accent.B, 0.85f));

		// Translucent holographic upload column
		float fillH = ZoneHeight * Mathf.Max(0.18f, Progress);
		DrawRect(new Rect2(-ZoneHalfWidth, -ZoneHeight, ZoneHalfWidth * 2.0f, ZoneHeight), new Color(accent.R, accent.G, accent.B, 0.08f * pulse));
		DrawRect(new Rect2(-ZoneHalfWidth, -fillH, ZoneHalfWidth * 2.0f, fillH), new Color(accent.R, accent.G, accent.B, 0.18f * pulse));

		// Left & right hologram posts
		DrawLine(new Vector2(-ZoneHalfWidth, 0.0f), new Vector2(-ZoneHalfWidth, -ZoneHeight), new Color(accent.R, accent.G, accent.B, 0.75f), 1.6f);
		DrawLine(new Vector2(ZoneHalfWidth, 0.0f), new Vector2(ZoneHalfWidth, -ZoneHeight), new Color(accent.R, accent.G, accent.B, 0.75f), 1.6f);

		// Progress bar above zone
		if (!IsCompleted)
		{
			float barW = ZoneHalfWidth * 1.5f;
			DrawRect(new Rect2(-barW * 0.5f, -ZoneHeight - 5.0f, barW, 4.0f), new Color(0.08f, 0.09f, 0.16f, 0.92f));
			DrawRect(new Rect2(-barW * 0.5f, -ZoneHeight - 5.0f, barW * Progress, 4.0f), accent);
		}
	}
}
