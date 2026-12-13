using Godot;

/// <summary>
/// Jumping slime enemy that pursues the player with telegraphed leaps and double-hop combos.
/// </summary>
[Tool]
public partial class SlimeEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.Slime;

	[ExportGroup("Slime Behavior (Jump Only)")]
	[Export] public float GroundBrake { get; set; } = 680.0f;
	[Export] public float JumpHorizontalSpeed { get; set; } = 148.0f;
	[Export] public float JumpVerticalSpeed { get; set; } = -245.0f;
	[Export] public float JumpCooldown { get; set; } = 0.36f;
	[Export] public float JumpWindup { get; set; } = 0.18f;

	private float _jumpCooldownTimer;
	private float _windupTimer;
	private bool _isWindingUp;
	private bool _wasOnFloor = true;
	private float _chaseDir = -1.0f;
	private float _landingSquashTimer;
	private int _doubleHopRemaining;

	/// <summary>
	/// Applies glitched stat modifiers and initializes the slime's jump cooldown and idle animation.
	/// </summary>
	protected override void OnEnemyReady()
	{
		if (IsGlitched)
		{
			JumpHorizontalSpeed *= 1.18f;
			JumpVerticalSpeed *= 1.08f;
			JumpCooldown *= 0.78f;
			JumpWindup *= 0.82f;
		}

		_jumpCooldownTimer = 0.20f;
		if (AnimSprite != null && AnimSprite.Visible)
		{
			AnimSprite.Play("idle");
		}
	}

	/// <summary>
	/// Updates slime gravity, ground braking, windup timers, and player-tracking jump attacks.
	/// </summary>
	/// <param name="dt">Elapsed physics step time in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		Vector2 vel = Velocity;
		bool onFloor = IsOnFloor();

		if (!onFloor)
		{
			vel.Y += Gravity * dt;
		}
		else if (!_wasOnFloor)
		{
			// Landing squash & stop sliding immediately on touchdown
			_landingSquashTimer = 0.14f;
			vel.X = 0.0f;
		}

		if (KnockbackTimer > 0.0f)
		{
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 320.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			_wasOnFloor = onFloor;
			return;
		}

		Node2D player = GetActivePlayer();
		bool playerInRange = player != null && GlobalPosition.DistanceTo(player.GlobalPosition) <= DetectionRange;

		if (playerInRange)
		{
			float dx = player.GlobalPosition.X - GlobalPosition.X;
			if (Mathf.Abs(dx) > 4.0f)
			{
				_chaseDir = Mathf.Sign(dx);
			}

			if (Sprite != null)
			{
				Sprite.FlipH = _chaseDir > 0.0f;
			}
			if (AnimSprite != null)
			{
				AnimSprite.FlipH = _chaseDir > 0.0f;
			}

			if (onFloor)
			{
				// Never slide on the ground — stay planted until the next leap!
				vel.X = Mathf.MoveToward(vel.X, 0.0f, GroundBrake * dt);

				if (_isWindingUp)
				{
					_windupTimer -= dt;
					if (_windupTimer <= 0.0f)
					{
						_isWindingUp = false;
						float absDx = Mathf.Abs(dx);
						float horizSpeed = JumpHorizontalSpeed;
						float vertSpeed = JumpVerticalSpeed;

						if (_doubleHopRemaining > 0)
						{
							// Rapid follow-up hop in a double-hop combo
							_doubleHopRemaining--;
							horizSpeed *= 0.92f;
							vertSpeed *= 0.78f;
							_jumpCooldownTimer = JumpCooldown * (float)GD.RandRange(0.85, 1.2);
						}
						else if (absDx > 95.0f)
						{
							// Far range: long high pounce to close distance quickly
							horizSpeed *= (float)GD.RandRange(1.15, 1.32);
							vertSpeed *= (float)GD.RandRange(1.04, 1.12);
							_jumpCooldownTimer = JumpCooldown * (float)GD.RandRange(0.85, 1.15);
						}
						else if (absDx < 48.0f)
						{
							// Close range: randomly mix high ambush slam vs quick low lunge-hop
							if (GD.Randf() < 0.5f)
							{
								horizSpeed *= 0.65f;
								vertSpeed *= 1.15f;
							}
							else
							{
								horizSpeed *= 1.10f;
								vertSpeed *= 0.74f;
							}
							_jumpCooldownTimer = JumpCooldown * (float)GD.RandRange(0.70, 1.05);
						}
						else
						{
							// Mid range: 40% chance of rapid double-hop combo!
							if (GD.Randf() < 0.40f)
							{
								_doubleHopRemaining = 1;
								horizSpeed *= 0.95f;
								vertSpeed *= 0.76f;
								_jumpCooldownTimer = 0.14f;
							}
							else
							{
								float distFactor = Mathf.Clamp(absDx / 80.0f, 0.70f, 1.25f);
								horizSpeed *= distFactor;
								_jumpCooldownTimer = JumpCooldown * (float)GD.RandRange(0.80, 1.20);
							}
						}

						vel.X = _chaseDir * horizSpeed;
						vel.Y = vertSpeed;
						Sfx.SlimeJump.Play(this);
					}
				}
				else
				{
					_jumpCooldownTimer -= dt;
					if (_jumpCooldownTimer <= 0.0f)
					{
						_isWindingUp = true;
						_windupTimer = JumpWindup;
					}
				}
			}
			else
			{
				vel.X = Mathf.MoveToward(vel.X, _chaseDir * JumpHorizontalSpeed, 140.0f * dt);
			}
		}
		else
		{
			_isWindingUp = false;
			if (onFloor)
			{
				vel.X = Mathf.MoveToward(vel.X, 0.0f, GroundBrake * dt);
			}
		}

		Velocity = vel;
		MoveAndSlide();
		_wasOnFloor = onFloor;
	}

	/// <summary>
	/// Drives slime jump frames and fallback squash-and-stretch sprite scaling.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	protected override void OnEnemyProcess(float dt)
	{
		if (_landingSquashTimer > 0.0f)
		{
			_landingSquashTimer = Mathf.Max(0.0f, _landingSquashTimer - dt);
		}

		// Drive the hand-drawn 2-frame idle & 8-frame jump sprite sheets cleanly!
		if (AnimSprite != null && AnimSprite.Visible)
		{
			if (_isWindingUp)
			{
				// Frame 1 of slime_jump is the coiled squash windup!
				AnimSprite.Animation = "jump";
				AnimSprite.Frame = 1;
				AnimSprite.Pause();
			}
			else if (!IsOnFloor())
			{
				AnimSprite.Animation = "jump";
				AnimSprite.Pause();
				// Map vertical velocity cleanly across launch -> stretch -> apex -> descent frames!
				if (Velocity.Y < -140.0f)
				{
					AnimSprite.Frame = 4; // peak stretch launch
				}
				else if (Velocity.Y < -40.0f)
				{
					AnimSprite.Frame = 3; // rising stretch
				}
				else if (Velocity.Y < 50.0f)
				{
					AnimSprite.Frame = 2; // apex hover
				}
				else if (Velocity.Y < 150.0f)
				{
					AnimSprite.Frame = 5; // falling stretch
				}
				else
				{
					AnimSprite.Frame = 6; // brace for landing
				}
			}
			else if (_landingSquashTimer > 0.0f)
			{
				// Frame 7 of slime_jump is the landing squash!
				AnimSprite.Animation = "jump";
				AnimSprite.Frame = 7;
				AnimSprite.Pause();
			}
			else
			{
				if (AnimSprite.Animation != "idle" || !AnimSprite.IsPlaying())
				{
					AnimSprite.Play("idle");
				}
			}
			return;
		}

		// Fallback squash/stretch only when a custom static EnemyTexture is assigned
		if (Sprite != null && Sprite.Visible)
		{
			Vector2 targetScale = SpriteScale;
			if (_isWindingUp)
			{
				targetScale = new Vector2(SpriteScale.X * 1.32f, SpriteScale.Y * 0.68f);
			}
			else if (!IsOnFloor())
			{
				targetScale = new Vector2(SpriteScale.X * 0.80f, SpriteScale.Y * 1.26f);
			}
			else if (_landingSquashTimer > 0.0f)
			{
				targetScale = new Vector2(SpriteScale.X * 1.28f, SpriteScale.Y * 0.74f);
			}

			Sprite.Scale = Sprite.Scale.Lerp(targetScale, Mathf.Clamp(dt * 15.0f, 0.0f, 1.0f));
		}
	}
}
