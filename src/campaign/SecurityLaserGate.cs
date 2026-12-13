using Godot;

/// <summary>
/// Solid laser security barrier that blocks passage until its required quest condition
/// (e.g., keycards collected, relay chain cleared, or lockdown wave defeated) is met.
/// </summary>
public partial class SecurityLaserGate : StaticBody2D
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	public bool IsOpen { get; private set; }

	private float _gateHeight = 96.0f;
	private string _lockLabelText = "LOCKED";
	private CollisionShape2D _shape;
	private Label _label;
	private float _time;

	/// <summary>
	/// Configures the laser gate height, lock text, and initial open state.
	/// </summary>
	/// <param name="height">Height of the laser barrier in pixels.</param>
	/// <param name="lockText">Text displayed above the locked gate.</param>
	/// <param name="startOpen">Whether the gate starts open and non-blocking.</param>
	public void Configure(float height, string lockText, bool startOpen = false)
	{
		_gateHeight = Mathf.Max(32.0f, height);
		_lockLabelText = lockText;
		IsOpen = startOpen;
	}

	/// <summary>
	/// Creates the barrier collision shape and status label based on the configured state.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 4;
		CollisionLayer = IsOpen ? 0u : 1u;
		CollisionMask = 0u;

		_shape = new CollisionShape2D
		{
			Position = new Vector2(0.0f, -_gateHeight * 0.5f),
			Shape = new RectangleShape2D { Size = new Vector2(12.0f, _gateHeight) },
			Disabled = IsOpen
		};
		AddChild(_shape);

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_label = new Label
		{
			Position = new Vector2(-58.0f, -_gateHeight - 16.0f),
			Size = new Vector2(116.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = _lockLabelText,
			Visible = !IsOpen
		};
		if (font != null)
		{
			_label.AddThemeFontOverride("font", font);
		}
		_label.AddThemeFontSizeOverride("font_size", 5);
		_label.AddThemeColorOverride("font_color", new Color(1.0f, 0.38f, 0.44f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.10f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		AddChild(_label);
	}

	/// <summary>
	/// Opens or closes the laser gate, updating collision and label visibility.
	/// </summary>
	/// <param name="open">True to disable the barrier; false to enable blocking.</param>
	public void SetOpen(bool open)
	{
		if (IsOpen == open)
		{
			return;
		}

		IsOpen = open;
		SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, open ? 0u : 1u);
		if (_shape != null)
		{
			_shape.SetDeferred(CollisionShape2D.PropertyName.Disabled, open);
		}
		if (_label != null)
		{
			_label.Visible = !open;
		}
		QueueRedraw();
	}

	/// <summary>
	/// Advances the laser pulse animation timer while the gate is closed.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		_time += (float)delta;
		if (!IsOpen)
		{
			QueueRedraw();
		}
	}

	/// <summary>
	/// Draws the laser emitter caps and either an open indicator or pulsing barrier beams.
	/// </summary>
	public override void _Draw()
	{
		// Top & bottom emitters always remain visible
		DrawRect(new Rect2(-7.0f, -4.0f, 14.0f, 5.0f), new Color(0.22f, 0.24f, 0.34f, 1.0f));
		DrawRect(new Rect2(-7.0f, -_gateHeight - 2.0f, 14.0f, 5.0f), new Color(0.22f, 0.24f, 0.34f, 1.0f));

		if (IsOpen)
		{
			DrawCircle(new Vector2(0.0f, -2.0f), 2.0f, new Color(0.35f, 1.0f, 0.65f, 0.9f));
			return;
		}

		float pulse = 0.65f + 0.35f * Mathf.Sin(_time * 14.0f);
		DrawRect(new Rect2(-5.0f, -_gateHeight, 10.0f, _gateHeight), new Color(1.0f, 0.15f, 0.26f, 0.28f * pulse));
		DrawLine(new Vector2(-3.0f, 0.0f), new Vector2(-3.0f, -_gateHeight), new Color(1.0f, 0.28f, 0.38f, 0.90f * pulse), 1.6f);
		DrawLine(new Vector2(3.0f, 0.0f), new Vector2(3.0f, -_gateHeight), new Color(1.0f, 0.28f, 0.38f, 0.90f * pulse), 1.6f);
		DrawLine(new Vector2(0.0f, 0.0f), new Vector2(0.0f, -_gateHeight), new Color(1.0f, 0.85f, 0.88f, 0.95f), 1.0f);
	}
}
