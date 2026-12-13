using Godot;

/// <summary>
/// Level 5 Final Boss: ADMIN CURSOR // SYSTEM KERNEL.
/// Extends MouseCursorEnemy with a dedicated Boss HP HUD, 3 escalating phases,
/// and interactive Shield Phases (Read-Only &amp; Final Override) where the player must
/// destroy security pylons or hack the override terminal to shatter its shield.
/// </summary>
public partial class AdminCursorBoss : MouseCursorEnemy
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const string DefaultCursorTexturePath = "res://assets/enemies/cursor/mouse_cursor.png";

	/// <summary>
	/// Emitted when the boss enters a shielded phase requiring task completion.
	/// </summary>
	/// <param name="phaseNumber">The boss phase number that activated the shield.</param>
	[Signal]
	public delegate void ShieldPhaseTriggeredEventHandler(int phaseNumber);

	[Export] public int BossMaxHpOverride { get; set; } = 36;

	public int BossPhase { get; private set; } = 1;
	public bool IsShielded { get; private set; }

	private bool _phase2Triggered;
	private bool _phase3Triggered;
	private float _shieldAnimTime;
	private float _stunTimer;

	private CanvasLayer _bossHud;
	private Label _bossTitleLabel;
	private ColorRect _bossHpFill;
	private float _bossHpFullWidth = 286.0f;

	/// <summary>
	/// Initializes boss stats, collision layers, visuals, and the boss HUD.
	/// </summary>
	protected override void OnEnemyReady()
	{
		// Configure boss-tier stats and larger visual presence
		MaxHp = Mathf.Max(12, BossMaxHpOverride);
		CurrentHp = MaxHp;
		DetectionRange = 540.0f;
		ChaseSpeed = 235.0f;
		RageChaseSpeed = 290.0f;
		ShapeRadius = 28.0f;
		RageChainLength = 4;

		// Ensure non-blocking layer so player never gets shoved by the boss cursor
		CollisionLayer = 4u;
		CollisionMask = 0u;

		if (EnemyTexture == null)
		{
			EnemyTexture = GD.Load<Texture2D>(DefaultCursorTexturePath);
		}
		SpriteScale = new Vector2(1.38f, 1.38f);

		base.OnEnemyReady();
		BuildBossHud();
		UpdateBossHud();
	}

	/// <summary>
	/// Applies incoming damage, deflecting hits while shielded and triggering phase shields at HP thresholds.
	/// </summary>
	/// <param name="amount">Damage amount to apply.</param>
	/// <param name="hitDirection">Direction vector of the incoming hit.</param>
	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (IsShielded)
		{
			HitFlashTimer = 0.08f;
			SpawnShieldDeflectSpark();
			return;
		}

		base.TakeDamage(amount, hitDirection);
		if (CurrentHp <= 0)
		{
			return;
		}

		float hpRatio = (float)CurrentHp / Mathf.Max(1, MaxHp);
		if (!_phase2Triggered && hpRatio <= 0.67f)
		{
			_phase2Triggered = true;
			BossPhase = 2;
			ActivateShield(2);
		}
		else if (!_phase3Triggered && hpRatio <= 0.34f)
		{
			_phase3Triggered = true;
			BossPhase = 3;
			ActivateShield(3);
		}

		UpdateBossHud();
	}

	/// <summary>
	/// Shatters the active boss shield, briefly stuns the boss, and applies bonus shatter damage.
	/// </summary>
	public void BreakShield()
	{
		if (!IsShielded)
		{
			return;
		}

		IsShielded = false;
		_stunTimer = 1.15f;

		// Reward breaking the shield with bonus shatter damage (never killing silently past phase 2)
		int shatterDamage = 2;
		CurrentHp = Mathf.Max(1, CurrentHp - shatterDamage);
		HitFlashTimer = 0.24f;
		UpdateHpBar();
		UpdateBossHud();

		if (HitEffectScene != null)
		{
			Node parent = GetParent() ?? GetTree().Root;
			if (parent != null)
			{
				var fx = HitEffectScene.Instantiate<HitEffect>();
				fx.Initialize(Vector2.Up, 2.0f);
				fx.Modulate = new Color(0.45f, 0.96f, 1.0f, 1.0f);
				parent.AddChild(fx);
				fx.GlobalPosition = GlobalPosition;
			}
		}
	}

	/// <summary>
	/// Advances shield animation, stun countdown, boss movement, and HUD updates each physics tick.
	/// </summary>
	/// <param name="dt">Elapsed physics delta time in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_shieldAnimTime += dt;

		if (_stunTimer > 0.0f)
		{
			_stunTimer -= dt;
			QueueRedraw();
			return;
		}

		base.OnEnemyPhysicsProcess(dt);
		UpdateBossHud();
	}

	/// <summary>
	/// Hides the boss HUD and executes standard enemy death behavior.
	/// </summary>
	/// <param name="hitDirection">Direction vector of the fatal hit.</param>
	protected override void Die(Vector2 hitDirection)
	{
		if (_bossHud != null)
		{
			_bossHud.Visible = false;
		}
		base.Die(hitDirection);
	}

	/// <summary>
	/// Enables the boss shield and schedules the deferred shield phase signal.
	/// </summary>
	/// <param name="phase">The boss phase number triggering the shield.</param>
	private void ActivateShield(int phase)
	{
		IsShielded = true;
		UpdateBossHud();
		// Defer signal so LevelCampaignController spawns StaticBody2D pylons outside physics query flush!
		CallDeferred(nameof(EmitShieldPhaseDeferred), phase);
	}

	/// <summary>
	/// Emits the shield phase signal outside the physics query flush.
	/// </summary>
	/// <param name="phase">The boss phase number to report.</param>
	private void EmitShieldPhaseDeferred(int phase)
	{
		EmitSignal(SignalName.ShieldPhaseTriggered, phase);
	}

	/// <summary>
	/// Spawns a cyan deflect spark effect when an attack hits the active shield.
	/// </summary>
	private void SpawnShieldDeflectSpark()
	{
		if (HitEffectScene == null)
		{
			return;
		}

		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		var fx = HitEffectScene.Instantiate<HitEffect>();
		fx.Initialize(Vector2.Up, 0.85f);
		fx.Modulate = new Color(0.45f, 0.92f, 1.0f, 1.0f);
		parent.AddChild(fx);
		fx.GlobalPosition = GlobalPosition;
	}

	/// <summary>
	/// Constructs the top-center boss title and health bar HUD overlay.
	/// </summary>
	private void BuildBossHud()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);

		_bossHud = new CanvasLayer { Layer = 12 };
		var hudRoot = new Control
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			AnchorLeft = 0.0f,
			AnchorTop = 0.0f,
			AnchorRight = 1.0f,
			AnchorBottom = 1.0f,
			OffsetLeft = 0.0f,
			OffsetTop = 0.0f,
			OffsetRight = 0.0f,
			OffsetBottom = 0.0f
		};

		var topCenter = new CenterContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			AnchorLeft = 0.0f,
			AnchorTop = 0.0f,
			AnchorRight = 1.0f,
			AnchorBottom = 0.0f,
			OffsetLeft = 0.0f,
			OffsetTop = 6.0f,
			OffsetRight = 0.0f,
			OffsetBottom = 36.0f
		};

		var barStack = new VBoxContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Alignment = BoxContainer.AlignmentMode.Center
		};
		barStack.AddThemeConstantOverride("separation", 2);

		_bossTitleLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center,
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
			Text = "ADMIN CURSOR // SYSTEM KERNEL [PHASE 1/3]"
		};
		if (font != null)
		{
			_bossTitleLabel.AddThemeFontOverride("font", font);
		}
		_bossTitleLabel.AddThemeFontSizeOverride("font_size", 7);
		_bossTitleLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.84f, 0.92f, 1.0f));
		_bossTitleLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.10f, 1.0f));
		_bossTitleLabel.AddThemeConstantOverride("outline_size", 2);
		barStack.AddChild(_bossTitleLabel);

		_bossHpFullWidth = 256.0f;
		var hpBg = new ColorRect
		{
			CustomMinimumSize = new Vector2(260.0f, 10.0f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
			Color = new Color(0.12f, 0.07f, 0.16f, 0.94f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bossHpFill = new ColorRect
		{
			Position = new Vector2(2.0f, 2.0f),
			Size = new Vector2(_bossHpFullWidth, 6.0f),
			Color = new Color(0.95f, 0.25f, 0.48f, 1.0f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		hpBg.AddChild(_bossHpFill);
		barStack.AddChild(hpBg);

		topCenter.AddChild(barStack);
		hudRoot.AddChild(topCenter);
		_bossHud.AddChild(hudRoot);
		AddChild(_bossHud);
	}

	/// <summary>
	/// Refreshes the boss HUD title text, health bar width, and phase color.
	/// </summary>
	private void UpdateBossHud()
	{
		if (_bossTitleLabel != null)
		{
			string status = IsShielded
				? " [SHIELD ACTIVE — COMPLETE TASKS!]"
				: (_stunTimer > 0.0f ? " [SHIELD BROKEN!]" : "");
			_bossTitleLabel.Text = $"ADMIN CURSOR // PHASE {BossPhase}/3{status}";
		}

		if (_bossHpFill != null)
		{
			float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
			_bossHpFill.Size = new Vector2(_bossHpFullWidth * ratio, _bossHpFill.Size.Y);
			_bossHpFill.Color = IsShielded
				? new Color(0.38f, 0.88f, 1.0f, 1.0f)
				: (BossPhase >= 3 ? new Color(1.0f, 0.20f, 0.36f, 1.0f) : new Color(0.86f, 0.34f, 0.98f, 1.0f));
		}
	}

	/// <summary>
	/// Draws the boss aura and the hexagonal barrier while shielded.
	/// </summary>
	public override void _Draw()
	{
		base._Draw();

		if (Engine.IsEditorHint())
		{
			return;
		}

		// Boss menacing aura
		float pulse = 0.85f + 0.15f * Mathf.Sin(_shieldAnimTime * 8.0f);
		DrawArc(Vector2.Zero, 15.0f * pulse, 0.0f, Mathf.Tau, 20, new Color(1.0f, 0.25f, 0.55f, 0.45f), 1.4f);

		if (IsShielded)
		{
			// Bright invulnerable Read-Only hexagonal shield barrier
			float r = 22.0f + Mathf.Sin(_shieldAnimTime * 12.0f) * 2.0f;
			Vector2[] hex = new Vector2[7];
			for (int i = 0; i <= 6; i++)
			{
				float a = _shieldAnimTime * 1.4f + Mathf.Tau * i / 6.0f;
				hex[i] = Vector2.FromAngle(a) * r;
			}
			DrawColoredPolygon(hex[..6], new Color(0.30f, 0.85f, 1.0f, 0.22f));
			DrawPolyline(hex, new Color(0.55f, 0.96f, 1.0f, 0.95f), 2.0f);
		}
	}
}
