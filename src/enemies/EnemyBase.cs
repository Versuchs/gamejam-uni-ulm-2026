using Godot;

/// <summary>
/// Base class for all enemies, providing health, contact damage, knockback, glitch visuals, and death handling.
/// </summary>
[Tool]
public abstract partial class EnemyBase : CharacterBody2D, IDamageable
{
	private const string DefaultHitEffectPath = "res://scenes/player/HitEffect.tscn";

	/// <summary>
	/// Emitted when the enemy's health reaches zero and its death sequence begins.
	/// </summary>
	[Signal]
	public delegate void DefeatedEventHandler();

	private Texture2D _enemyTexture;
	private Vector2 _spriteOffset = new Vector2(0.0f, -12.0f);
	private Vector2 _spriteScale = Vector2.One;

	[ExportGroup("Visuals (Easy Asset Swap)")]
	[Export]
	public Texture2D EnemyTexture
	{
		get => _enemyTexture;
		set
		{
			_enemyTexture = value;
			ApplySpriteVisuals();
		}
	}

	[Export]
	public Vector2 SpriteOffset
	{
		get => _spriteOffset;
		set
		{
			_spriteOffset = value;
			ApplySpriteVisuals();
		}
	}

	[Export]
	public Vector2 SpriteScale
	{
		get => _spriteScale;
		set
		{
			_spriteScale = value;
			ApplySpriteVisuals();
		}
	}

	[ExportGroup("Combat & Health")]
	[Export] public int MaxHp { get; set; } = 4;
	[Export] public int ContactDamage { get; set; } = 1;
	[Export] public float DetectionRange { get; set; } = 190.0f;
	[Export] public bool ReceivesKnockback { get; set; } = true;
	[Export] public bool IsGlitched { get; set; } = false;
	[Export] public float FallDeathY { get; set; } = 420.0f;
	[Export] public float MaxFallBelowSpawn { get; set; } = 240.0f;
	[Export] public PackedScene HitEffectScene { get; set; }

	public abstract EnemyType EnemyKind { get; }
	public int CurrentHp { get; protected set; }
	public bool IsDying { get; private set; }

	private float _spawnY;
	private bool _hasSpawnY;
	private float _glitchAnimTime;
	private float _deathAnimTimer;
	private Label _glitchTagLabel;

	protected Sprite2D Sprite;
	protected AnimatedSprite2D AnimSprite;
	protected Area2D ContactHitbox;
	protected ColorRect HpBg;
	protected ColorRect HpFill;
	protected float Gravity;
	protected float HitFlashTimer;
	protected float KnockbackTimer;
	protected PlayerHealth OverlappingPlayer;

	/// <summary>
	/// Initializes enemy visuals, collision setup, health, and contact hitbox signals.
	/// </summary>
	public override void _Ready()
	{
		Sprite = GetNodeOrNull<Sprite2D>("Sprite2D");
		AnimSprite = GetNodeOrNull<AnimatedSprite2D>("AnimatedSprite2D");
		ContactHitbox = GetNodeOrNull<Area2D>("ContactHitbox");
		HpBg = GetNodeOrNull<ColorRect>("HpBarBg");
		HpFill = GetNodeOrNull<ColorRect>("HpBarBg/HpBarFill");
		if (HpBg != null)
		{
			HpBg.ZIndex = 10;
		}

		ApplySpriteVisuals();

		if (Engine.IsEditorHint())
		{
			return;
		}

		if (!LevelEnemyConfig.IsAllowedInScene(GetTree(), EnemyKind))
		{
			QueueFree();
			return;
		}

		AddToGroup("enemy");
		// Place all enemies on Layer 3 (bit 4) so they NEVER physically block or stand on top of the Player (Layer 1),
		// while Player Projectiles (mask 5 = Layer 1 + Layer 3) and Enemy ContactHitbox (Area2D mask 1) still work 100%!
		CollisionLayer = 4u;
		CallDeferred(nameof(RegisterPlayerCollisionExceptions));

		if (IsGlitched)
		{
			MaxHp += 2;
			BuildGlitchTag();
		}
		CurrentHp = Mathf.Max(1, MaxHp);
		if (!_hasSpawnY)
		{
			_spawnY = GlobalPosition.Y;
			_hasSpawnY = true;
		}
		Gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();
		HitEffectScene ??= GD.Load<PackedScene>(DefaultHitEffectPath);

		if (ContactHitbox != null)
		{
			ContactHitbox.BodyEntered += OnContactBodyEntered;
			ContactHitbox.BodyExited += OnContactBodyExited;
		}

		UpdateHpBar();
		OnEnemyReady();
	}

	/// <summary>
	/// Adds mutual physics collision exceptions between this enemy and all player bodies.
	/// </summary>
	private void RegisterPlayerCollisionExceptions()
	{
		if (!IsInsideTree() || IsQueuedForDeletion())
		{
			return;
		}
		foreach (Node node in GetTree().GetNodesInGroup("player"))
		{
			if (node is PhysicsBody2D playerBody)
			{
				AddCollisionExceptionWith(playerBody);
				playerBody.AddCollisionExceptionWith(this);
			}
		}
	}

	/// <summary>
	/// Configures world fall-death thresholds relative to the enemy's current spawn height.
	/// </summary>
	/// <param name="fallDeathY">Absolute Y coordinate below which the enemy dies.</param>
	/// <param name="maxFallBelowSpawn">Maximum vertical drop below the spawn position before dying.</param>
	public void ConfigureFallBounds(float fallDeathY, float maxFallBelowSpawn = 240.0f)
	{
		FallDeathY = fallDeathY;
		MaxFallBelowSpawn = maxFallBelowSpawn;
		_spawnY = GlobalPosition.Y;
		_hasSpawnY = true;
	}

	/// <summary>
	/// Invoked at the end of <see cref="_Ready"/> for subclass-specific initialization.
	/// </summary>
	protected virtual void OnEnemyReady() { }

	/// <summary>
	/// Updates knockback timers, subclass physics behavior, fall-death checks, and contact damage.
	/// </summary>
	/// <param name="delta">Elapsed physics step time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		if (Engine.IsEditorHint() || IsDying)
		{
			return;
		}

		float dt = (float)delta;
		if (KnockbackTimer > 0.0f)
		{
			KnockbackTimer = Mathf.Max(0.0f, KnockbackTimer - dt);
		}

		OnEnemyPhysicsProcess(dt);

		// Kill enemies that fall out of the world or plunge off floating islands so Defeated triggers properly!
		if (CurrentHp > 0 && IsOutOfWorldBounds())
		{
			CurrentHp = 0;
			Die(Vector2.Down);
			return;
		}

		if (ContactDamage > 0 && OverlappingPlayer != null && GodotObject.IsInstanceValid(OverlappingPlayer))
		{
			DealDamageToPlayer(OverlappingPlayer, ContactDamage, GetPushDirectionAwayFromSelf(OverlappingPlayer));
		}
	}

	/// <summary>
	/// Checks whether the enemy has fallen below configured world or spawn-relative bounds.
	/// </summary>
	/// <returns>True if the enemy is out of bounds; otherwise, false.</returns>
	private bool IsOutOfWorldBounds()
	{
		if (FallDeathY > 0.0f && GlobalPosition.Y > FallDeathY)
		{
			return true;
		}

		if (MaxFallBelowSpawn > 0.0f && _hasSpawnY && GlobalPosition.Y > _spawnY + MaxFallBelowSpawn)
		{
			return true;
		}

		return false;
	}

	/// <summary>
	/// Invoked each physics tick for subclass movement and AI behavior.
	/// </summary>
	/// <param name="dt">Elapsed physics step time in seconds.</param>
	protected virtual void OnEnemyPhysicsProcess(float dt) { }

	/// <summary>
	/// Updates death dissolve, glitch flicker, hit flash, and subclass frame logic.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

		float dt = (float)delta;
		if (IsDying)
		{
			UpdateDeathDissolve(dt);
			return;
		}

		if (IsGlitched)
		{
			_glitchAnimTime += dt;
			ApplyGlitchVisualTick();
		}

		if (HitFlashTimer > 0.0f)
		{
			HitFlashTimer = Mathf.Max(0.0f, HitFlashTimer - dt);
			Color flashCol = HitFlashTimer > 0.0f
				? new Color(2.1f, 1.45f, 2.1f, 1.0f)
				: GetDefaultModulate();
			if (Sprite != null)
			{
				Sprite.Modulate = flashCol;
			}
			if (AnimSprite != null)
			{
				AnimSprite.Modulate = flashCol;
			}
		}

		OnEnemyProcess(dt);
	}

	/// <summary>
	/// Returns the local Y offset used to position the floating glitch label.
	/// </summary>
	/// <returns>Local Y coordinate for the glitch tag label.</returns>
	protected virtual float GetGlitchTagY() => HpBg != null ? (HpBg.Position.Y - 10.0f) : -34.0f;

	/// <summary>
	/// Creates and attaches the floating glitch indicator label above glitched enemies.
	/// </summary>
	private void BuildGlitchTag()
	{
		FontFile font = GD.Load<FontFile>("res://assets/fonts/PeaberryDoublespace.ttf");
		_glitchTagLabel = new Label
		{
			Text = "GLITCH",
			Position = new Vector2(-40.0f, GetGlitchTagY()),
			Size = new Vector2(80.0f, 10.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			ZIndex = 11
		};
		if (font != null)
		{
			_glitchTagLabel.AddThemeFontOverride("font", font);
		}
		_glitchTagLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.35f, 1.0f, 0.95f));
		_glitchTagLabel.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.02f, 0.08f, 1.0f));
		_glitchTagLabel.AddThemeConstantOverride("outline_size", 2);
		_glitchTagLabel.AddThemeFontSizeOverride("font_size", 5);
		AddChild(_glitchTagLabel);
	}

	/// <summary>
	/// Applies periodic neon color flicker, horizontal jitter, and label glitches for glitched enemies.
	/// </summary>
	private void ApplyGlitchVisualTick()
	{
		if (HitFlashTimer > 0.0f)
		{
			return;
		}

		// Periodic neon glitch flicker + micro horizontal tear
		int step = (int)(_glitchAnimTime * 16.0f);
		bool glitchPulse = (step % 7 == 0) || (step % 11 == 0);
		Color mod = glitchPulse
			? ((step % 2 == 0) ? new Color(0.45f, 1.45f, 1.55f, 1.0f) : new Color(1.55f, 0.38f, 1.45f, 1.0f))
			: new Color(1.12f, 0.85f, 1.32f, 1.0f);
		Vector2 jitter = glitchPulse
			? new Vector2(((step % 3) - 1) * 1.8f, 0.0f)
			: Vector2.Zero;

		if (Sprite != null && Sprite.Visible)
		{
			Sprite.Modulate = mod;
			Sprite.Offset = jitter;
		}
		if (AnimSprite != null && AnimSprite.Visible)
		{
			AnimSprite.Modulate = mod;
		}

		if (_glitchTagLabel != null)
		{
			_glitchTagLabel.Text = glitchPulse ? "ERR_0x" : "GLITCH";
			_glitchTagLabel.AddThemeColorOverride("font_color", glitchPulse
				? new Color(0.45f, 1.0f, 0.92f, 1.0f)
				: new Color(0.95f, 0.38f, 1.0f, 0.95f));
		}
	}

	/// <summary>
	/// Invoked each frame for subclass visual or non-physics updates.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	protected virtual void OnEnemyProcess(float dt) { }
	/// <summary>
	/// Returns the default sprite modulation color for this enemy.
	/// </summary>
	/// <returns>Base modulation color reflecting whether the enemy is glitched.</returns>
	protected virtual Color GetDefaultModulate() => IsGlitched ? new Color(1.12f, 0.85f, 1.32f, 1.0f) : Colors.White;

	/// <summary>
	/// Applies damage, hit flash, optional knockback, and death handling when health reaches zero.
	/// </summary>
	/// <param name="amount">Damage amount to subtract from current health.</param>
	/// <param name="hitDirection">Direction of the incoming hit.</param>
	public virtual void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || IsDying || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		CurrentHp = Mathf.Max(0, CurrentHp - amount);
		HitFlashTimer = 0.14f;

		if (ReceivesKnockback)
		{
			KnockbackTimer = 0.16f;
			float pushX = !Mathf.IsZeroApprox(hitDirection.X) ? Mathf.Sign(hitDirection.X) : 1.0f;
			Velocity = new Vector2(pushX * 110.0f, -85.0f);
		}

		UpdateHpBar();

		if (CurrentHp <= 0)
		{
			Die(hitDirection);
		}
	}

	/// <summary>
	/// Returns the primary color used for this enemy's pixel death burst effect.
	/// </summary>
	/// <returns>Color matching the enemy type.</returns>
	protected virtual Color GetDeathBurstColor() => EnemyKind switch
	{
		EnemyType.Slime => new Color(0.42f, 0.94f, 0.36f, 1.0f),
		EnemyType.Knight => new Color(0.68f, 0.84f, 1.0f, 1.0f),
		EnemyType.Programmer => new Color(0.36f, 0.78f, 1.0f, 1.0f),
		EnemyType.Magnifier => new Color(0.45f, 0.96f, 1.0f, 1.0f),
		EnemyType.Firewall => new Color(1.0f, 0.48f, 0.16f, 1.0f),
		_ => new Color(0.92f, 0.42f, 1.0f, 1.0f)
	};

	/// <summary>
	/// Returns the scale multiplier for this enemy's pixel death burst effect.
	/// </summary>
	/// <returns>Scale factor applied to the death burst.</returns>
	protected virtual float GetDeathBurstScale() => EnemyKind == EnemyType.Firewall ? 1.8f : 1.0f;

	/// <summary>
	/// Disables enemy collisions, spawns the death burst effect, and emits the defeated signal.
	/// </summary>
	/// <param name="hitDirection">Direction of the fatal hit.</param>
	protected virtual void Die(Vector2 hitDirection)
	{
		if (IsDying)
		{
			return;
		}

		IsDying = true;
		_deathAnimTimer = 0.24f;
		OverlappingPlayer = null;
		SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 0u);
		SetDeferred(CollisionObject2D.PropertyName.CollisionMask, 0u);
		if (ContactHitbox != null)
		{
			ContactHitbox.SetDeferred(Area2D.PropertyName.Monitoring, false);
		}
		if (HpBg != null)
		{
			HpBg.Visible = false;
		}
		if (_glitchTagLabel != null)
		{
			_glitchTagLabel.Visible = false;
		}

		Node parent = GetParent() ?? GetTree().Root;
		if (parent != null)
		{
			var deathFx = new PixelDeathBurst();
			deathFx.Initialize(GetDeathBurstColor(), hitDirection, GetDeathBurstScale());
			parent.CallDeferred(Node.MethodName.AddChild, deathFx);
			deathFx.Position = GlobalPosition + SpriteOffset;
		}

		EmitSignal(SignalName.Defeated);
	}

	/// <summary>
	/// Animates the brief death flash and squash dissolve before freeing the enemy node.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	private void UpdateDeathDissolve(float dt)
	{
		_deathAnimTimer -= dt;
		float progress = 1.0f - Mathf.Clamp(_deathAnimTimer / 0.24f, 0.0f, 1.0f);
		bool flashFrame = ((int)(progress * 18.0f) % 2) == 0;
		Color col = flashFrame ? new Color(2.4f, 2.4f, 2.4f, 1.0f - progress * 0.8f) : new Color(GetDeathBurstColor().R, GetDeathBurstColor().G, GetDeathBurstColor().B, 1.0f - progress);
		Vector2 squash = new Vector2(1.0f + progress * 0.45f, Mathf.Max(0.15f, 1.0f - progress * 0.78f));

		if (Sprite != null && Sprite.Visible)
		{
			Sprite.Modulate = col;
			Sprite.Scale = SpriteScale * squash;
		}
		if (AnimSprite != null && AnimSprite.Visible)
		{
			AnimSprite.Modulate = col;
			AnimSprite.Scale = SpriteScale * squash;
		}

		if (_deathAnimTimer <= 0.0f)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Synchronizes static and animated sprite visibility, texture, offset, and scale.
	/// </summary>
	protected virtual void ApplySpriteVisuals()
	{
		if (!IsInsideTree())
		{
			return;
		}

		Sprite ??= GetNodeOrNull<Sprite2D>("Sprite2D");
		AnimSprite ??= GetNodeOrNull<AnimatedSprite2D>("AnimatedSprite2D");

		if (AnimSprite != null)
		{
			bool useCustomStatic = _enemyTexture != null;
			AnimSprite.Visible = !useCustomStatic;
			AnimSprite.Position = _spriteOffset;
			AnimSprite.Scale = _spriteScale;
		}

		if (Sprite == null)
		{
			return;
		}

		if (AnimSprite != null)
		{
			Sprite.Visible = _enemyTexture != null;
		}

		if (_enemyTexture != null)
		{
			Sprite.Texture = _enemyTexture;
		}

		Sprite.Position = _spriteOffset;
		Sprite.Scale = _spriteScale;
	}

	/// <summary>
	/// Updates the floating health bar fill width and visibility based on current health.
	/// </summary>
	protected void UpdateHpBar()
	{
		if (HpBg == null || HpFill == null)
		{
			return;
		}

		HpBg.Visible = CurrentHp < MaxHp && CurrentHp > 0;
		float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
		HpFill.Size = new Vector2(16.0f * ratio, 2.0f);
	}

	/// <summary>
	/// Finds the active living player node in the current scene tree.
	/// </summary>
	/// <returns>The player node if alive and present; otherwise, null.</returns>
	protected Node2D GetActivePlayer()
	{
		Node2D player = GetTree()?.GetFirstNodeInGroup("player") as Node2D;
		if (player == null)
		{
			return null;
		}

		PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null && health.IsDead)
		{
			return null;
		}

		return player;
	}

	/// <summary>
	/// Computes a normalized knockback direction pushing the player away from this enemy.
	/// </summary>
	/// <param name="playerHealth">Health component belonging to the player.</param>
	/// <returns>Normalized upward push direction away from this enemy.</returns>
	protected Vector2 GetPushDirectionAwayFromSelf(PlayerHealth playerHealth)
	{
		Node2D playerBody = playerHealth?.GetParentOrNull<Node2D>();
		float dx = playerBody != null ? (playerBody.GlobalPosition.X - GlobalPosition.X) : 1.0f;
		float sign = Mathf.IsZeroApprox(dx) ? 1.0f : Mathf.Sign(dx);
		return new Vector2(sign, -1.0f).Normalized();
	}

	/// <summary>
	/// Deals contact or attack damage to the specified player health component.
	/// </summary>
	/// <param name="health">Target player health component.</param>
	/// <param name="damage">Number of hearts of damage to apply.</param>
	/// <param name="knockbackDir">Knockback direction passed to the player.</param>
	protected static void DealDamageToPlayer(PlayerHealth health, int damage, Vector2 knockbackDir)
	{
		if (health == null || damage <= 0)
		{
			return;
		}

		health.TakeDamage(damage, knockbackDir);
	}

	/// <summary>
	/// Tracks player overlap and applies immediate contact damage when the player enters the hitbox.
	/// </summary>
	/// <param name="body">Physics body that entered the contact hitbox.</param>
	private void OnContactBodyEntered(Node2D body)
	{
		PlayerHealth health = body?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}

		OverlappingPlayer = health;
		if (ContactDamage > 0)
		{
			DealDamageToPlayer(health, ContactDamage, GetPushDirectionAwayFromSelf(health));
		}
	}

	/// <summary>
	/// Clears tracked player overlap when the player leaves the contact hitbox.
	/// </summary>
	/// <param name="body">Physics body that exited the contact hitbox.</param>
	private void OnContactBodyExited(Node2D body)
	{
		PlayerHealth health = body?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null && health == OverlappingPlayer)
		{
			OverlappingPlayer = null;
		}
	}
}
