using Godot;

/// <summary>
/// King-of-the-Hill "Hold the Zone" Data Upload Challenge!
/// The player must stay inside the holographic zone for UploadDuration seconds
/// (often while fending off ambushes). Stepping outside slowly decays progress.
/// </summary>
public partial class UploadHoldZone : Area2D
{
	[Signal]
	public delegate void UploadStartedEventHandler(UploadHoldZone zone);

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
	private string _zoneTitle = "UPLOAD-ZONE HALTEN";

	public void Configure(string taskKey, string title, float durationSeconds, float halfWidth = 46.0f)
	{
		TaskKey = taskKey;
		_zoneTitle = title;
		UploadDuration = Mathf.Max(2.0f, durationSeconds);
		ZoneHalfWidth = Mathf.Max(26.0f, halfWidth);
	}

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
					_label.Text = "UPLOAD 100% — FERTIG!";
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

	private void OnBodyEntered(Node2D body)
	{
		if (body != null && body.IsInGroup("player"))
		{
			_playerInside = true;
		}
	}

	private void OnBodyExited(Node2D body)
	{
		if (body != null && body.IsInGroup("player"))
		{
			_playerInside = false;
		}
	}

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
