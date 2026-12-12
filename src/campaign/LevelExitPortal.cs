using Godot;

/// <summary>
/// Exit portal at the end of each level. Stays locked until all required level tasks
/// are completed, then opens into a glowing purple-cyan system gateway.
/// </summary>
public partial class LevelExitPortal : Area2D
{
	[Signal]
	public delegate void PortalEnteredEventHandler();

	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	public bool IsUnlocked { get; private set; }

	private Label _statusLabel;
	private float _time;
	private bool _triggered;
	private bool _playerInside;

	public override void _Ready()
	{
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitorable = false;

		var shape = new CollisionShape2D
		{
			Position = new Vector2(0.0f, -18.0f),
			Shape = new RectangleShape2D { Size = new Vector2(24.0f, 36.0f) }
		};
		AddChild(shape);

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_statusLabel = new Label
		{
			Position = new Vector2(-72.0f, -48.0f),
			Size = new Vector2(144.0f, 16.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "GESPERRT (Tasks offen)"
		};
		if (font != null)
		{
			_statusLabel.AddThemeFontOverride("font", font);
		}
		_statusLabel.AddThemeFontSizeOverride("font_size", 6);
		_statusLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.45f, 0.45f, 1.0f));
		_statusLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.04f, 0.10f, 1.0f));
		_statusLabel.AddThemeConstantOverride("outline_size", 3);
		AddChild(_statusLabel);

		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public void SetUnlocked(bool unlocked)
	{
		IsUnlocked = unlocked;
		if (_statusLabel != null)
		{
			_statusLabel.Text = IsUnlocked ? "EXIT PORTAL OFFEN!" : "GESPERRT (Tasks offen)";
			_statusLabel.AddThemeColorOverride("font_color", IsUnlocked
				? new Color(0.48f, 1.0f, 0.85f, 1.0f)
				: new Color(1.0f, 0.45f, 0.45f, 1.0f));
		}

		if (IsUnlocked && _playerInside && !_triggered)
		{
			TriggerPortal();
		}
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (body == null || !body.IsInGroup("player"))
		{
			return;
		}

		_playerInside = true;
		if (IsUnlocked && !_triggered)
		{
			TriggerPortal();
		}
	}

	private void OnBodyExited(Node2D body)
	{
		if (body != null && body.IsInGroup("player"))
		{
			_playerInside = false;
		}
	}

	private void TriggerPortal()
	{
		_triggered = true;
		EmitSignal(SignalName.PortalEntered);
	}

	public override void _Draw()
	{
		Vector2 c = new Vector2(0.0f, -18.0f);

		// Metallic stone/circuit portal frame
		DrawRect(new Rect2(-14.0f, -36.0f, 4.0f, 36.0f), new Color(0.20f, 0.22f, 0.30f, 1.0f));
		DrawRect(new Rect2(10.0f, -36.0f, 4.0f, 36.0f), new Color(0.20f, 0.22f, 0.30f, 1.0f));
		DrawRect(new Rect2(-16.0f, -39.0f, 32.0f, 5.0f), new Color(0.26f, 0.28f, 0.38f, 1.0f));

		if (!IsUnlocked)
		{
			// Locked red laser bars
			float blink = 0.55f + 0.45f * Mathf.Sin(_time * 6.0f);
			DrawRect(new Rect2(-10.0f, -34.0f, 20.0f, 34.0f), new Color(0.35f, 0.08f, 0.14f, 0.45f));
			for (int i = -6; i <= 6; i += 4)
			{
				DrawLine(new Vector2(i, -34.0f), new Vector2(i, 0.0f), new Color(1.0f, 0.25f, 0.32f, 0.70f * blink), 1.2f);
			}
			return;
		}

		// Unlocked swirling neon portal vortex
		float pulse = 0.88f + 0.14f * Mathf.Sin(_time * 8.0f);
		DrawCircle(c, 22.0f * pulse, new Color(0.62f, 0.28f, 1.0f, 0.22f));
		DrawRect(new Rect2(-10.0f, -34.0f, 20.0f, 34.0f), new Color(0.38f, 0.14f, 0.72f, 0.78f));

		for (int ring = 0; ring < 3; ring++)
		{
			float r = 4.0f + ring * 4.5f;
			float startA = _time * (ring % 2 == 0 ? 4.2f : -3.4f) + ring * 1.2f;
			Color col = ring % 2 == 0
				? new Color(0.45f, 0.96f, 1.0f, 0.90f)
				: new Color(0.92f, 0.48f, 1.0f, 0.90f);
			DrawArc(c, r, startA, startA + Mathf.Pi * 1.35f, 18, col, 1.8f);
		}

		DrawCircle(c, 3.5f * pulse, Colors.White);
	}
}
