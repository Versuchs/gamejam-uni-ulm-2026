using Godot;

[Tool]
public partial class KnightEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.Knight;

	private enum KnightState
	{
		Patrol,
		Chase,
		ShieldRush,
		Windup,
		Slash,
		Recover
	}

	[ExportGroup("Knight Behavior & Shield")]
	[Export] public float PatrolSpeed { get; set; } = 36.0f;
	[Export] public float ChaseSpeed { get; set; } = 74.0f;
	[Export] public float AttackRange { get; set; } = 30.0f;
	[Export] public int SwordDamage { get; set; } = 1;
	[Export] public float WindupDuration { get; set; } = 0.28f;
	[Export] public float SlashDuration { get; set; } = 0.16f;
	[Export] public float RecoverDuration { get; set; } = 0.78f;
	[Export] public bool ShieldBlocksFrontalShots { get; set; } = true;

	public bool IsShieldRaised => ShieldBlocksFrontalShots
		&& _state != KnightState.Slash
		&& _state != KnightState.Recover;

	private KnightState _state = KnightState.Patrol;
	private float _facing = 1.0f;
	private float _stateTimer;
	private float _turnCooldown;
	private float _walkBob;
	private float _shieldBlockFlashTimer;
	private float _rushCooldown;
	private bool _isHeavySlash;
	private bool _hitPlayerThisSlash;

	private RayCast2D _floorRay;
	private Area2D _swordHitbox;
	private Label _blockLabel;

	protected override void OnEnemyReady()
	{
		_floorRay = GetNodeOrNull<RayCast2D>("FloorRay");
		_swordHitbox = GetNodeOrNull<Area2D>("SwordHitbox");

		if (_swordHitbox != null)
		{
			_swordHitbox.Monitoring = false;
			_swordHitbox.BodyEntered += OnSwordBodyEntered;
		}

		// Compact floating "BLOCK!" indicator on shield deflects
		_blockLabel = new Label
		{
			Text = "BLOCK!",
			Visible = false,
			Position = new Vector2(-20.0f, -38.0f),
			Size = new Vector2(40.0f, 10.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_blockLabel.AddThemeColorOverride("font_color", new Color(0.58f, 0.88f, 1.0f, 1.0f));
		_blockLabel.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.08f, 0.16f, 1.0f));
		_blockLabel.AddThemeConstantOverride("outline_size", 2);
		_blockLabel.AddThemeFontSizeOverride("font_size", 5);
		AddChild(_blockLabel);

		UpdateFacing();
	}

	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		// Front-facing shield deflects horizontal/diagonal shots from the front!
		// Bypass by shooting from behind, steeply from above, or during Slash/Recover!
		if (IsShieldRaised && IsFrontalAttack(hitDirection))
		{
			_shieldBlockFlashTimer = 0.26f;
			KnockbackTimer = 0.08f;
			Velocity = new Vector2(-_facing * 45.0f, Velocity.Y);

			if (_blockLabel != null)
			{
				_blockLabel.Visible = true;
				_blockLabel.Position = new Vector2(-20.0f, -36.0f);
			}

			QueueRedraw();
			return;
		}

		base.TakeDamage(amount, hitDirection);
	}

	private bool IsFrontalAttack(Vector2 hitDirection)
	{
		if (hitDirection == Vector2.Zero)
		{
			return false;
		}

		Vector2 dir = hitDirection.Normalized();
		// Steep top-down shots bypass the front shield
		if (Mathf.Abs(dir.Y) > 0.78f)
		{
			return false;
		}

		// Incoming projectile moving opposite to the knight's facing hits the front shield
		return Mathf.Sign(dir.X) == -Mathf.Sign(_facing);
	}

	protected override void OnEnemyPhysicsProcess(float dt)
	{
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel.Y += Gravity * dt;
		}

		if (_turnCooldown > 0.0f)
		{
			_turnCooldown = Mathf.Max(0.0f, _turnCooldown - dt);
		}
		if (_rushCooldown > 0.0f)
		{
			_rushCooldown = Mathf.Max(0.0f, _rushCooldown - dt);
		}

		if (KnockbackTimer > 0.0f)
		{
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 380.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			return;
		}

		Node2D player = GetActivePlayer();
		float distToPlayer = player != null ? GlobalPosition.DistanceTo(player.GlobalPosition) : float.MaxValue;
		bool seesPlayer = player != null && distToPlayer <= DetectionRange && Mathf.Abs(player.GlobalPosition.Y - GlobalPosition.Y) <= 64.0f;

		switch (_state)
		{
			case KnightState.Patrol:
				vel.X = _facing * PatrolSpeed;
				if (IsOnFloor() && _turnCooldown <= 0.0f && (IsOnWall() || (_floorRay != null && !_floorRay.IsColliding())))
				{
					_facing = -_facing;
					_turnCooldown = 0.25f;
					UpdateFacing();
				}
				if (seesPlayer)
				{
					_state = KnightState.Chase;
				}
				break;

			case KnightState.Chase:
				if (!seesPlayer)
				{
					_state = KnightState.Patrol;
					break;
				}

				float dx = player.GlobalPosition.X - GlobalPosition.X;
				if (Mathf.Abs(dx) > 4.0f)
				{
					_facing = Mathf.Sign(dx);
					UpdateFacing();
				}

				if (Mathf.Abs(dx) <= AttackRange && Mathf.Abs(player.GlobalPosition.Y - GlobalPosition.Y) <= 26.0f)
				{
					// Close range: randomly choose quick slash vs heavy delayed lunge cleave
					_isHeavySlash = GD.Randf() < 0.42f;
					_state = KnightState.Windup;
					_stateTimer = _isHeavySlash ? WindupDuration * 1.45f : WindupDuration * (float)GD.RandRange(0.82, 1.05);
					vel.X = 0.0f;
				}
				else if (_rushCooldown <= 0.0f && Mathf.Abs(dx) >= 44.0f && Mathf.Abs(dx) <= 98.0f && IsOnFloor() && (_floorRay == null || _floorRay.IsColliding()) && GD.Randf() < 0.03f)
				{
					// Mid range: aggressive Shield Rush to close distance!
					_state = KnightState.ShieldRush;
					_stateTimer = 0.40f;
					_rushCooldown = (float)GD.RandRange(2.4, 3.8);
				}
				else if (_floorRay != null && !_floorRay.IsColliding() && IsOnFloor())
				{
					vel.X = 0.0f;
				}
				else
				{
					vel.X = _facing * ChaseSpeed;
				}
				break;

			case KnightState.ShieldRush:
				_stateTimer -= dt;
				if (_floorRay != null && !_floorRay.IsColliding() && IsOnFloor())
				{
					vel.X = 0.0f;
					_state = KnightState.Chase;
					break;
				}
				vel.X = _facing * (ChaseSpeed * 1.85f);
				if (player != null && Mathf.Abs(player.GlobalPosition.X - GlobalPosition.X) <= AttackRange + 4.0f)
				{
					_isHeavySlash = false;
					_state = KnightState.Windup;
					_stateTimer = WindupDuration * 0.72f;
				}
				else if (_stateTimer <= 0.0f || IsOnWall())
				{
					_state = KnightState.Chase;
				}
				break;

			case KnightState.Windup:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 420.0f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = KnightState.Slash;
					_stateTimer = _isHeavySlash ? SlashDuration * 1.25f : SlashDuration;
					_hitPlayerThisSlash = false;
					vel.X = _facing * (_isHeavySlash ? 145.0f : 95.0f);
					if (_swordHitbox != null)
					{
						_swordHitbox.Monitoring = true;
					}
					QueueRedraw();
				}
				break;

			case KnightState.Slash:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 360.0f * dt);
				_stateTimer -= dt;
				QueueRedraw();
				if (_stateTimer <= 0.0f)
				{
					if (_swordHitbox != null)
					{
						_swordHitbox.Monitoring = false;
					}
					_state = KnightState.Recover;
					_stateTimer = RecoverDuration * (_isHeavySlash ? 1.15f : (float)GD.RandRange(0.80, 1.12));
					QueueRedraw();
				}
				break;

			case KnightState.Recover:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 400.0f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = seesPlayer ? KnightState.Chase : KnightState.Patrol;
				}
				break;
		}

		Velocity = vel;
		MoveAndSlide();
	}

	protected override void OnEnemyProcess(float dt)
	{
		if (_shieldBlockFlashTimer > 0.0f)
		{
			_shieldBlockFlashTimer = Mathf.Max(0.0f, _shieldBlockFlashTimer - dt);
			if (_blockLabel != null)
			{
				_blockLabel.Position += new Vector2(0.0f, -18.0f * dt);
				Color m = _blockLabel.Modulate;
				m.A = Mathf.Clamp(_shieldBlockFlashTimer / 0.26f, 0.0f, 1.0f);
				_blockLabel.Modulate = m;
				if (_shieldBlockFlashTimer <= 0.0f)
				{
					_blockLabel.Visible = false;
				}
			}
			QueueRedraw();
		}

		if (Sprite == null)
		{
			return;
		}

		if (Mathf.Abs(Velocity.X) > 6.0f && IsOnFloor())
		{
			_walkBob += dt * 9.0f;
			Sprite.Position = SpriteOffset + new Vector2(0.0f, Mathf.Sin(_walkBob) * 0.9f);
		}
		else
		{
			Sprite.Position = SpriteOffset;
		}

		if (HitFlashTimer <= 0.0f)
		{
			if (_shieldBlockFlashTimer > 0.0f)
			{
				Sprite.Modulate = new Color(0.85f, 1.25f, 1.55f, 1.0f);
			}
			else if (_state == KnightState.Windup)
			{
				Sprite.Modulate = new Color(1.45f, 1.35f, 0.9f, 1.0f);
			}
			else
			{
				Sprite.Modulate = GetDefaultModulate();
			}
		}
	}

	public override void _Draw()
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

		// Metallic shield deflection spark when blocking a shot!
		if (_shieldBlockFlashTimer > 0.0f)
		{
			float ratio = Mathf.Clamp(_shieldBlockFlashTimer / 0.26f, 0.0f, 1.0f);
			Vector2 shieldPos = new Vector2(_facing * 10.0f, -12.0f);
			float startA = _facing > 0.0f ? -0.95f : Mathf.Pi - 0.95f;
			float endA = _facing > 0.0f ? 0.95f : Mathf.Pi + 0.95f;
			DrawArc(shieldPos, 11.0f, startA, endA, 12, new Color(0.45f, 0.85f, 1.0f, ratio), 2.5f);
			DrawCircle(shieldPos, 4.0f * ratio, new Color(0.95f, 0.98f, 1.0f, ratio));
		}

		if (_state != KnightState.Slash)
		{
			return;
		}

		float progress = 1.0f - Mathf.Clamp(_stateTimer / Mathf.Max(0.01f, SlashDuration), 0.0f, 1.0f);
		float alpha = 1.0f - progress * 0.7f;
		Vector2 center = new Vector2(_facing * 12.0f, -13.0f);
		float startAngle = _facing > 0.0f ? -1.15f : Mathf.Pi - 1.15f;
		float endAngle = _facing > 0.0f ? 1.05f : Mathf.Pi + 1.05f;

		DrawArc(center, 15.0f, startAngle, endAngle, 14, new Color(0.85f, 0.94f, 1.0f, alpha * 0.9f), 3.5f);
		DrawArc(center, 13.0f, startAngle, endAngle, 14, new Color(1.0f, 1.0f, 1.0f, alpha), 1.8f);
	}

	private void UpdateFacing()
	{
		if (Sprite != null)
		{
			Sprite.FlipH = _facing < 0.0f;
		}

		if (_floorRay != null)
		{
			_floorRay.Position = new Vector2(_facing * 11.0f, -4.0f);
		}

		if (_swordHitbox != null)
		{
			_swordHitbox.Position = new Vector2(_facing * 16.0f, -13.0f);
		}
	}

	private void OnSwordBodyEntered(Node2D body)
	{
		if (_hitPlayerThisSlash || body == null)
		{
			return;
		}

		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}

		_hitPlayerThisSlash = true;
		DealDamageToPlayer(health, SwordDamage, new Vector2(_facing, -0.8f).Normalized());
	}
}
