using Godot;

/// <summary>
/// Exit portal at the end of each level. Renders as an animated pixel-art energy sphere
/// that stays dormant/locked until all level objectives are complete, then awakens into
/// a swirling purple-cyan vortex sphere that spirals and pulls the player inside!
/// </summary>
public partial class LevelExitPortal : Area2D
{
	/// <summary>
	/// Emitted after the player finishes spiraling into the unlocked exit portal.
	/// </summary>
	[Signal]
	public delegate void PortalEnteredEventHandler();

	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const float PullDuration = 0.72f;
	private static readonly Vector2 SphereLocalCenter = new Vector2(0.0f, -20.0f);

	public bool IsUnlocked { get; private set; }

	private Label _statusLabel;
	private float _time;
	private bool _triggered;
	private bool _pullingPlayer;
	private float _pullTimer;
	private float _flashTimer;
	private Node2D _overlappingPlayer;
	private Node2D _pulledPlayer;
	private Vector2 _pullStartPos;
	private Vector2 _playerInitialScale = Vector2.One;
	private float _pullStartAngle;

	/// <summary>
	/// Sets up the portal detection area, status label, and overlap callbacks.
	/// </summary>
	public override void _Ready()
	{
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitorable = false;
		ZIndex = 6;

		var shape = new CollisionShape2D
		{
			Position = SphereLocalCenter,
			Shape = new CircleShape2D { Radius = 22.0f }
		};
		AddChild(shape);

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_statusLabel = new Label
		{
			Position = new Vector2(-72.0f, -52.0f),
			Size = new Vector2(144.0f, 16.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "LOCKED (Tasks remaining)"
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

	/// <summary>
	/// Unlocks or locks the exit portal and begins pulling in an already overlapping player.
	/// </summary>
	/// <param name="unlocked">Whether all required objectives are complete and the portal is open.</param>
	public void SetUnlocked(bool unlocked)
	{
		IsUnlocked = unlocked;
		if (_statusLabel != null)
		{
			_statusLabel.Text = IsUnlocked ? "EXIT PORTAL OPEN!" : "LOCKED (Tasks remaining)";
			_statusLabel.AddThemeColorOverride("font_color", IsUnlocked
				? new Color(0.55f, 0.96f, 1.0f, 1.0f)
				: new Color(1.0f, 0.45f, 0.45f, 1.0f));
		}

		if (IsUnlocked && _overlappingPlayer != null && GodotObject.IsInstanceValid(_overlappingPlayer) && !_triggered)
		{
			BeginPullIn(_overlappingPlayer);
		}
	}

	/// <summary>
	/// Advances portal animation timers, updates player pull-in motion, and queues redraws.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		if (_flashTimer > 0.0f)
		{
			_flashTimer = Mathf.Max(0.0f, _flashTimer - dt);
		}

		if (_pullingPlayer)
		{
			UpdatePlayerPullIn(dt);
		}

		QueueRedraw();
	}

	/// <summary>
	/// Tracks player overlap and triggers the pull-in sequence if the portal is unlocked.
	/// </summary>
	/// <param name="body">Physics body that entered the portal area.</param>
	private void OnBodyEntered(Node2D body)
	{
		if (body == null || !body.IsInGroup("player"))
		{
			return;
		}

		_overlappingPlayer = body;
		if (IsUnlocked && !_triggered)
		{
			BeginPullIn(body);
		}
	}

	/// <summary>
	/// Clears the tracked overlapping player reference when the player exits the area.
	/// </summary>
	/// <param name="body">Physics body that exited the portal area.</param>
	private void OnBodyExited(Node2D body)
	{
		if (body != null && body == _overlappingPlayer)
		{
			_overlappingPlayer = null;
		}
	}

	/// <summary>
	/// Locks player controls and initiates the spiral suction sequence into the portal core.
	/// </summary>
	/// <param name="player">Player node being pulled into the portal.</param>
	private void BeginPullIn(Node2D player)
	{
		if (_triggered || player == null || !GodotObject.IsInstanceValid(player))
		{
			return;
		}

		// Do not pull a dead player mid-respawn
		PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null && health.IsDead)
		{
			return;
		}

		_triggered = true;
		_pullingPlayer = true;
		// Let the sound trail off while the level-complete overlay pauses the game.
		Sfx.PortalSuck.Play(this).ProcessMode = ProcessModeEnum.Always;
		_pullTimer = 0.0f;
		_pulledPlayer = player;
		_pullStartPos = player.GlobalPosition;
		_playerInitialScale = player.Scale;

		Vector2 worldCenter = GlobalPosition + SphereLocalCenter;
		Vector2 offset = _pullStartPos - worldCenter;
		_pullStartAngle = offset.LengthSquared() > 1.0f ? offset.Angle() : 0.0f;

		if (_statusLabel != null)
		{
			_statusLabel.Text = "WARPING...";
			_statusLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.78f, 1.0f, 1.0f));
		}

		// Freeze player controls, combat, gravity, and physics collisions while spiraling into the sphere
		if (player is PlayerMovement pm)
		{
			pm.InputEnabled = false;
			pm.Velocity = Vector2.Zero;
			pm.SetPhysicsProcess(false);
		}
		else if (player is CharacterBody2D cb)
		{
			cb.Velocity = Vector2.Zero;
			cb.SetPhysicsProcess(false);
		}

		PlayerCombat combat = player.GetNodeOrNull<PlayerCombat>("PlayerCombat");
		if (combat != null)
		{
			combat.CombatEnabled = false;
		}

		if (player is CollisionObject2D colObj)
		{
			colObj.SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 0u);
			colObj.SetDeferred(CollisionObject2D.PropertyName.CollisionMask, 0u);
		}
	}

	/// <summary>
	/// Updates the player's spiral position, rotation, scale, and glow during portal absorption.
	/// </summary>
	/// <param name="dt">Elapsed frame delta time in seconds.</param>
	private void UpdatePlayerPullIn(float dt)
	{
		_pullTimer += dt;
		float t = Mathf.Clamp(_pullTimer / PullDuration, 0.0f, 1.0f);

		if (_pulledPlayer != null && GodotObject.IsInstanceValid(_pulledPlayer))
		{
			Vector2 worldCenter = GlobalPosition + GetAnimatedSphereCenter();
			float easeIn = t * t;
			float startDist = _pullStartPos.DistanceTo(worldCenter);
			float dist = Mathf.Lerp(Mathf.Max(startDist, 8.0f), 0.0f, easeIn);
			float spiralAngle = _pullStartAngle + t * Mathf.Tau * 1.65f;
			Vector2 spiralPos = worldCenter + Vector2.FromAngle(spiralAngle) * dist;

			// Blend smoothly from exact entry position into spiral suction trajectory
			_pulledPlayer.GlobalPosition = _pullStartPos.Lerp(spiralPos, Mathf.Min(1.0f, t * 2.2f));
			_pulledPlayer.Rotation = t * Mathf.Tau * 2.2f;

			float scaleFactor = Mathf.Max(0.02f, 1.0f - (t * t * 0.98f));
			_pulledPlayer.Scale = _playerInitialScale * scaleFactor;

			// Brighten into portal energy near full absorption
			float glow = 1.0f + t * 1.4f;
			_pulledPlayer.Modulate = new Color(glow, 0.72f + t * 0.75f, glow * 1.2f, 1.0f - t * 0.75f);
		}

		if (t >= 1.0f)
		{
			_pullingPlayer = false;
			_flashTimer = 0.25f;
			if (_pulledPlayer != null && GodotObject.IsInstanceValid(_pulledPlayer))
			{
				_pulledPlayer.Visible = false;
			}
			EmitSignal(SignalName.PortalEntered);
		}
	}

	/// <summary>
	/// Computes the local center of the portal sphere with vertical bobbing applied.
	/// </summary>
	/// <returns>The animated local center position of the sphere.</returns>
	private Vector2 GetAnimatedSphereCenter()
	{
		float bob = Mathf.Round(Mathf.Sin(_time * 3.0f) * 2.0f);
		return SphereLocalCenter + new Vector2(0.0f, bob);
	}

	/// <summary>
	/// Draws the dormant locked sphere or the swirling unlocked vortex portal.
	/// </summary>
	public override void _Draw()
	{
		Vector2 c = GetAnimatedSphereCenter();
		float pullT = _pullingPlayer ? Mathf.Clamp(_pullTimer / PullDuration, 0.0f, 1.0f) : 0.0f;

		// Ground shadow beneath floating sphere
		float shadowW = IsUnlocked ? (16.0f + 2.0f * Mathf.Sin(_time * 4.0f)) : 12.0f;
		DrawRect(new Rect2(-Mathf.Round(shadowW * 0.5f), -2.0f, Mathf.Round(shadowW), 3.0f),
			new Color(0.04f, 0.02f, 0.10f, 0.50f), true);

		if (!IsUnlocked)
		{
			// Dormant locked pixel-art sphere with pulsing crimson containment arcs
			float pulse = 0.65f + 0.35f * Mathf.Sin(_time * 5.0f);
			PixelArtDraw.PixelCircle(this, c, 13.0f, new Color(0.22f, 0.06f, 0.12f, 0.85f), 2.0f);
			PixelArtDraw.PixelCircle(this, c, 7.0f, new Color(0.45f, 0.10f, 0.18f, 0.85f * pulse), 2.0f);
			PixelArtDraw.PixelRing(this, c, 14.0f, new Color(0.95f, 0.26f, 0.34f, 0.85f * pulse), 2.0f);

			// Rotating crimson lock fragments
			float lockRot = _time * 1.1f;
			PixelArtDraw.PixelArc(this, c, 18.0f, lockRot, lockRot + 0.9f, new Color(1.0f, 0.30f, 0.38f, 0.72f * pulse), 2.0f);
			PixelArtDraw.PixelArc(this, c, 18.0f, lockRot + Mathf.Pi, lockRot + Mathf.Pi + 0.9f, new Color(1.0f, 0.30f, 0.38f, 0.72f * pulse), 2.0f);
			return;
		}

		// Unlocked animated swirling pixel-art vortex sphere!
		float spinSpeed = _pullingPlayer ? (4.5f + pullT * 6.5f) : 2.6f;
		float breathe = Mathf.Sin(_time * 5.5f) * 1.5f + (_pullingPlayer ? pullT * 3.5f : 0.0f);

		// Soft outer pixel aura
		PixelArtDraw.PixelCircle(this, c, 19.0f + breathe, new Color(0.55f, 0.18f, 0.95f, 0.22f + pullT * 0.22f), 2.0f);

		// Swirling energy body layers
		PixelArtDraw.PixelCircle(this, c, 15.0f + breathe * 0.6f, new Color(0.46f, 0.14f, 0.86f, 0.92f), 2.0f);
		PixelArtDraw.PixelCircle(this, c, 11.0f + breathe * 0.4f, new Color(0.68f, 0.28f, 1.0f, 0.95f), 2.0f);
		PixelArtDraw.PixelCircle(this, c, 6.0f + pullT * 3.0f, new Color(0.88f, 0.62f, 1.0f, 0.98f), 2.0f);
		PixelArtDraw.PixelCircle(this, c, 3.0f + pullT * 2.0f, new Color(0.95f, 0.98f, 1.0f, 0.98f), 2.0f);

		// Animated pixel vortex arcs swirling around the sphere
		float a1 = _time * spinSpeed;
		float a2 = -_time * (spinSpeed * 1.35f);
		PixelArtDraw.PixelArc(this, c, 15.0f + breathe * 0.4f, a1, a1 + 1.55f, new Color(0.42f, 0.96f, 1.0f, 0.95f), 2.0f);
		PixelArtDraw.PixelArc(this, c, 15.0f + breathe * 0.4f, a1 + Mathf.Pi, a1 + Mathf.Pi + 1.55f, new Color(0.92f, 0.48f, 1.0f, 0.95f), 2.0f);
		PixelArtDraw.PixelArc(this, c, 10.0f, a2, a2 + 1.8f, new Color(0.82f, 0.96f, 1.0f, 0.92f), 2.0f);
		PixelArtDraw.PixelArc(this, c, 10.0f, a2 + Mathf.Pi, a2 + Mathf.Pi + 1.8f, new Color(0.50f, 0.96f, 1.0f, 0.92f), 2.0f);

		// 10 animated pixels continuously spiraling INWARD into the sphere (vortex suction!)
		int particleCount = _pullingPlayer ? 14 : 10;
		for (int i = 0; i < particleCount; i++)
		{
			float speed = _pullingPlayer ? 1.85f : 0.95f;
			float phase = (_time * speed + i / (float)particleCount) % 1.0f;
			float radius = Mathf.Lerp(26.0f, 3.0f, phase);
			float angle = i * (Mathf.Tau / particleCount) + phase * 3.8f + _time * 1.6f;
			Vector2 pt = c + Vector2.FromAngle(angle) * radius;
			Color pCol = (i % 2 == 0)
				? new Color(0.45f, 0.96f, 1.0f, Mathf.Sin(phase * Mathf.Pi))
				: new Color(0.94f, 0.62f, 1.0f, Mathf.Sin(phase * Mathf.Pi));
			PixelArtDraw.Plot(this, pt.X, pt.Y, pCol, 2.0f);
		}

		// Bright absorption flash right when player enters the core
		if (_flashTimer > 0.0f)
		{
			float f = _flashTimer / 0.25f;
			PixelArtDraw.PixelRing(this, c, 24.0f * (1.2f - f * 0.5f), new Color(1.0f, 1.0f, 1.0f, f), 2.0f);
			PixelArtDraw.PixelCrossSpark(this, c, 4, new Color(0.55f, 0.98f, 1.0f, f), new Color(1.0f, 1.0f, 1.0f, f), 2.0f);
		}
	}
}
