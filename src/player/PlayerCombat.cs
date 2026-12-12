using Godot;

public enum AttackMode
{
	Ranged = 0,
	Melee = 1
}

public partial class PlayerCombat : Node2D
{
	private const string DefaultProjectileScenePath = "res://scenes/player/Projectile.tscn";
	private const string DefaultMeleeScenePath = "res://scenes/player/MeleeAttack.tscn";

	[Signal]
	public delegate void AttackPerformedEventHandler(Vector2 direction, int attackMode);

	[Signal]
	public delegate void AttackModeChangedEventHandler(int newAttackMode);

	[Export] public AttackMode CurrentAttackMode { get; set; } = AttackMode.Ranged;
	[Export] public PackedScene ProjectileScene { get; set; }
	[Export] public PackedScene MeleeAttackScene { get; set; }

	[ExportGroup("Cooldowns & Fire Rate")]
	[Export] public float RangedCooldown { get; set; } = 0.30f;
	[Export] public float MeleeCooldown { get; set; } = 0.35f;

	[ExportGroup("Attack Tuning")]
	[Export] public float RangedSpawnOffset { get; set; } = 5.0f;
	[Export] public float MeleeSpawnOffset { get; set; } = 13.0f;
	[Export] public float ProjectileSpeed { get; set; } = 260.0f;
	[Export] public float ProjectileRangeUnits { get; set; } = 10.0f;
	[Export] public float PixelsPerUnit { get; set; } = 16.0f;
	[Export] public int RangedDamage { get; set; } = 1;
	[Export] public int MeleeDamage { get; set; } = 2;

	[ExportGroup("Visual Feedback")]
	[Export] public float MouthFlashDuration { get; set; } = 0.08f;
	[Export] public NodePath PlayerSpritePath { get; set; } = "../Animation";
	[Export] public bool EnableModeToggleKey { get; set; } = true;

	private CharacterBody2D _playerBody;
	private AnimatedSprite2D _playerSprite;
	private Sprite2D _mouthFlash;

	private float _cooldownRemaining;
	private float _mouthFlashRemaining;

	public float CooldownRemaining => _cooldownRemaining;
	public bool CanAttack => CombatEnabled && _cooldownRemaining <= 0.0f;
	public bool CombatEnabled { get; set; } = true;
	public Vector2 LastAimDirection { get; private set; } = Vector2.Right;

	public override void _Ready()
	{
		_playerBody = GetParentOrNull<CharacterBody2D>();
		_playerSprite = GetNodeOrNull<AnimatedSprite2D>(PlayerSpritePath);
		_mouthFlash = GetNodeOrNull<Sprite2D>("MouthFlash");

		if (_mouthFlash != null)
		{
			_mouthFlash.Visible = false;
		}

		ProjectileScene ??= GD.Load<PackedScene>(DefaultProjectileScenePath);
		MeleeAttackScene ??= GD.Load<PackedScene>(DefaultMeleeScenePath);
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!CombatEnabled || !EnableModeToggleKey)
		{
			return;
		}

		if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo && keyEvent.Keycode == Key.Q)
		{
			ToggleAttackMode();
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;

		if (_cooldownRemaining > 0.0f)
		{
			_cooldownRemaining = Mathf.Max(0.0f, _cooldownRemaining - dt);
		}

		UpdateVisualFeedback(dt);

		if (!CombatEnabled)
		{
			return;
		}

		Vector2 aimDirection = GetAimDirection();
		if (aimDirection != Vector2.Zero && CanAttack)
		{
			TryAttack(aimDirection);
		}
	}

	public Vector2 GetAimDirection()
	{
		int x = 0;
		int y = 0;

		if (Input.IsActionPressed("attack_right")) x += 1;
		if (Input.IsActionPressed("attack_left")) x -= 1;
		if (Input.IsActionPressed("attack_down")) y += 1;
		if (Input.IsActionPressed("attack_up")) y -= 1;

		if (x == 0 && y == 0)
		{
			return Vector2.Zero;
		}

		return new Vector2(x, y).Normalized();
	}

	public bool TryAttack(Vector2 aimDirection)
	{
		if (!CanAttack || aimDirection == Vector2.Zero)
		{
			return false;
		}

		Vector2 normalizedDir = aimDirection.Normalized();
		LastAimDirection = normalizedDir;

		bool executed = CurrentAttackMode == AttackMode.Ranged
			? FireProjectile(normalizedDir)
			: PerformMeleeStrike(normalizedDir);

		if (!executed)
		{
			return false;
		}

		_cooldownRemaining = CurrentAttackMode == AttackMode.Ranged
			? Mathf.Max(0.01f, RangedCooldown)
			: Mathf.Max(0.01f, MeleeCooldown);

		TriggerCharacterFeedback(normalizedDir);
		EmitSignal(SignalName.AttackPerformed, normalizedDir, (int)CurrentAttackMode);
		return true;
	}

	public void SetAttackMode(AttackMode mode)
	{
		if (CurrentAttackMode == mode)
		{
			return;
		}

		CurrentAttackMode = mode;
		EmitSignal(SignalName.AttackModeChanged, (int)CurrentAttackMode);
	}

	public void ToggleAttackMode()
	{
		AttackMode next = CurrentAttackMode == AttackMode.Ranged
			? AttackMode.Melee
			: AttackMode.Ranged;
		SetAttackMode(next);
	}

	private bool FireProjectile(Vector2 direction)
	{
		if (ProjectileScene == null)
		{
			GD.PushWarning("PlayerCombat: ProjectileScene is not assigned.");
			return false;
		}

		Node worldParent = _playerBody?.GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return false;
		}

		var projectile = ProjectileScene.Instantiate<Projectile>();
		Node shooter = _playerBody ?? (Node)this;
		float maxRange = ProjectileRangeUnits * PixelsPerUnit;
		projectile.Initialize(direction, shooter, ProjectileSpeed, RangedDamage, maxRange);
		worldParent.AddChild(projectile);
		projectile.GlobalPosition = GlobalPosition + direction * RangedSpawnOffset;

		TriggerMouthFlash(direction);
		return true;
	}

	private bool PerformMeleeStrike(Vector2 direction)
	{
		if (MeleeAttackScene == null)
		{
			GD.PushWarning("PlayerCombat: MeleeAttackScene is not assigned.");
			return false;
		}

		var melee = MeleeAttackScene.Instantiate<MeleeAttack>();
		Node attacker = _playerBody ?? (Node)this;
		melee.Initialize(direction, attacker, MeleeDamage, direction * MeleeSpawnOffset);
		AddChild(melee);
		return true;
	}

	private void TriggerMouthFlash(Vector2 direction)
	{
		if (_mouthFlash == null)
		{
			return;
		}

		_mouthFlash.Position = direction * (RangedSpawnOffset * 0.75f);
		_mouthFlash.Rotation = direction.Angle();
		_mouthFlash.Scale = Vector2.One;
		_mouthFlash.Modulate = Colors.White;
		_mouthFlash.Visible = true;
		_mouthFlashRemaining = MouthFlashDuration;
	}

	private void TriggerCharacterFeedback(Vector2 direction)
	{
		if (_playerSprite == null)
		{
			return;
		}

		if ((_playerBody == null || Mathf.IsZeroApprox(_playerBody.Velocity.X)) && !Mathf.IsZeroApprox(direction.X))
		{
			_playerSprite.FlipH = direction.X < 0.0f;
		}

		// Brief recoil squash-and-stretch aligned with attack axis for tactile feedback
		_playerSprite.Scale = Mathf.Abs(direction.X) >= Mathf.Abs(direction.Y)
			? new Vector2(1.12f, 0.90f)
			: new Vector2(0.90f, 1.12f);
	}

	private void UpdateVisualFeedback(float dt)
	{
		if (_mouthFlash != null && _mouthFlash.Visible)
		{
			_mouthFlashRemaining -= dt;
			if (_mouthFlashRemaining <= 0.0f)
			{
				_mouthFlash.Visible = false;
			}
			else if (MouthFlashDuration > 0.0f)
			{
				float ratio = Mathf.Clamp(_mouthFlashRemaining / MouthFlashDuration, 0.0f, 1.0f);
				Color modulate = _mouthFlash.Modulate;
				modulate.A = ratio;
				_mouthFlash.Modulate = modulate;
				_mouthFlash.Scale = Vector2.One * Mathf.Lerp(1.25f, 0.85f, ratio);
			}
		}

		if (_playerSprite != null && _playerSprite.Scale != Vector2.One)
		{
			_playerSprite.Scale = _playerSprite.Scale.MoveToward(Vector2.One, dt * 1.8f);
		}
	}
}
