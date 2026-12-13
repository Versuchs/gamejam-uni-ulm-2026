using Godot;

/// <summary>
/// Controls player platforming movement, jumping, knockback, and animation state.
/// </summary>
public partial class PlayerMovement : CharacterBody2D, IDamageable
{
	public bool InputEnabled { get; set; } = true;
	public float GravityScale { get; set; } = 1.0f;
	public bool InvertControls { get; set; } = false;
	[ExportGroup("Horizontal Movement")]
	[Export] public float TargetSpeed { get; set; } = 165.0f;
	[Export] public float GroundAcceleration { get; set; } = 950.0f;
	[Export] public float GroundDeceleration { get; set; } = 1100.0f;
	[Export] public float TurnAcceleration { get; set; } = 1650.0f;
	[Export] public float AirAcceleration { get; set; } = 650.0f;
	[Export] public float AirDeceleration { get; set; } = 320.0f;
	[Export] public float AirTurnAcceleration { get; set; } = 950.0f;

	[ExportGroup("Jumping & Gravity")]
	[Export] public float JumpSpeed { get; set; } = -310.0f;
	[Export] public float JumpCutMultiplier { get; set; } = 0.5f;
	[Export] public float CoyoteTime { get; set; } = 0.10f;
	[Export] public float JumpBufferTime { get; set; } = 0.12f;
	[Export] public float FallGravityMultiplier { get; set; } = 1.35f;
	[Export] public float ApexGravityMultiplier { get; set; } = 0.65f;
	[Export] public float ApexVelocityThreshold { get; set; } = 45.0f;
	[Export] public float MaxFallSpeed { get; set; } = 460.0f;

	private float _gravity;
	private float _coyoteTimer;
	private float _jumpBufferTimer;
	private float _knockbackLockTimer;
	private bool _wasOnFloor;

	private AnimatedSprite2D _sprite;
	private PlayerHealth _health;

	/// <summary>
	/// Caches gravity settings, animation sprite, and health component references.
	/// </summary>
	public override void _Ready()
	{
		_gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();
		_sprite = GetNode<AnimatedSprite2D>("Animation");
		_sprite.FrameChanged += OnAnimationFrameChanged;
		_health = GetNodeOrNull<PlayerHealth>("PlayerHealth");
	}

	/// <summary>
	/// Plays footstep audio on designated frames of the walk animation.
	/// </summary>
	private void OnAnimationFrameChanged()
	{
		if (InputEnabled && IsOnFloor() && _knockbackLockTimer <= 0.0f && Mathf.Abs(Velocity.X) > 5.0f
			&& _sprite.Animation == "walk" && _sprite.Frame is 1 or 4)
		{
			Sfx.Walk.Play(this);
		}
	}

	/// <summary>
	/// Forwards damage to the player's health component.
	/// </summary>
	/// <param name="amount">Number of hearts to deduct.</param>
	public void TakeDamage(int amount)
	{
		_health?.TakeDamage(amount);
	}

	/// <summary>
	/// Forwards directional damage to the player's health component.
	/// </summary>
	/// <param name="amount">Number of hearts to deduct.</param>
	/// <param name="hitDirection">Direction of the incoming hit.</param>
	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		_health?.TakeDamage(amount, hitDirection);
	}

	/// <summary>
	/// Applies a knockback velocity impulse and temporarily locks horizontal control.
	/// </summary>
	/// <param name="impulse">Velocity impulse applied to the player.</param>
	/// <param name="controlLockDuration">Duration in seconds during which input is locked.</param>
	public void ApplyKnockback(Vector2 impulse, float controlLockDuration = 0.18f)
	{
		Velocity = impulse;
		_knockbackLockTimer = Mathf.Max(_knockbackLockTimer, controlLockDuration);
		_jumpBufferTimer = 0.0f;
		_coyoteTimer = 0.0f;
	}

	/// <summary>
	/// Processes player movement, gravity, coyote time, jump buffering, and collisions.
	/// </summary>
	/// <param name="delta">Elapsed physics step time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		if (!InputEnabled)
		{
			return;
		}

		float dt = (float)delta;
		Vector2 velocity = Velocity;
		bool onFloor = IsOnFloor();

		if (_knockbackLockTimer > 0.0f)
		{
			_knockbackLockTimer = Mathf.Max(0.0f, _knockbackLockTimer - dt);
		}
		bool inKnockback = _knockbackLockTimer > 0.0f;

		// Coyote time & jump buffer
		if (onFloor)
		{
			_coyoteTimer = CoyoteTime;
			if (!_wasOnFloor && _sprite != null)
			{
				// Subtle landing squash
				_sprite.Scale = new Vector2(1.14f, 0.88f);
			}
		}
		else
		{
			_coyoteTimer = Mathf.Max(0.0f, _coyoteTimer - dt);
		}

		if (!inKnockback && Input.IsActionJustPressed("jump"))
		{
			_jumpBufferTimer = JumpBufferTime;
		}
		else
		{
			_jumpBufferTimer = Mathf.Max(0.0f, _jumpBufferTimer - dt);
		}

		// Apply gravity with apex hang-time, snappier fall, and optional levitation override
		if (GravityScale < 0.0f)
		{
			// Levitating upward smoothly with capped float speed
			velocity.Y = Mathf.Max(velocity.Y + _gravity * GravityScale * dt, -95.0f);
		}
		else if (!onFloor)
		{
			float gravityMult = 1.0f;
			if (Mathf.Abs(velocity.Y) < ApexVelocityThreshold)
			{
				gravityMult = ApexGravityMultiplier;
			}
			else if (velocity.Y > 0.0f)
			{
				gravityMult = FallGravityMultiplier;
			}

			velocity.Y = Mathf.Min(velocity.Y + _gravity * GravityScale * gravityMult * dt, MaxFallSpeed);
		}

		// Execute buffered jump with coyote time support
		if (_jumpBufferTimer > 0.0f && _coyoteTimer > 0.0f)
		{
			velocity.Y = JumpSpeed;
			_coyoteTimer = 0.0f;
			_jumpBufferTimer = 0.0f;
			Sfx.Jump.Play(this);

			if (_sprite != null)
			{
				// Subtle jump stretch
				_sprite.Scale = new Vector2(0.88f, 1.14f);
			}
		}

		// Variable jump height when releasing jump early
		if (Input.IsActionJustReleased("jump") && velocity.Y < 0.0f)
		{
			velocity.Y *= JumpCutMultiplier;
		}

		// Smooth horizontal movement (distinct ground & air feel)
		float rawInput = inKnockback ? 0.0f : Input.GetAxis("left", "right");
		float inputDir = InvertControls ? -rawInput : rawInput;
		if (inputDir != 0.0f)
		{
			bool isTurning = !Mathf.IsZeroApprox(velocity.X) && Mathf.Sign(velocity.X) != Mathf.Sign(inputDir);
			float rate;
			if (onFloor)
			{
				rate = isTurning ? TurnAcceleration : GroundAcceleration;
			}
			else
			{
				rate = isTurning ? AirTurnAcceleration : AirAcceleration;
			}

			velocity.X = Mathf.MoveToward(velocity.X, inputDir * TargetSpeed, rate * dt);
		}
		else
		{
			float decel = inKnockback
				? AirDeceleration * 0.6f
				: (onFloor ? GroundDeceleration : AirDeceleration);
			velocity.X = Mathf.MoveToward(velocity.X, 0.0f, decel * dt);
		}

		Velocity = velocity;
		MoveAndSlide();

		UpdateSpriteRenderer(Velocity.X, inputDir, dt);
		_wasOnFloor = onFloor;
	}

	/// <summary>
	/// Updates sprite facing, animation state, playback speed, and squash-and-stretch recovery.
	/// </summary>
	/// <param name="velocityX">Current horizontal velocity.</param>
	/// <param name="inputDir">Current horizontal movement input direction.</param>
	/// <param name="dt">Elapsed step time in seconds.</param>
	public void UpdateSpriteRenderer(float velocityX, float inputDir, float dt)
	{
		if (_sprite == null)
		{
			return;
		}

		if (inputDir != 0.0f)
		{
			_sprite.FlipH = inputDir < 0.0f;
		}
		else if (!Mathf.IsZeroApprox(velocityX))
		{
			_sprite.FlipH = velocityX < 0.0f;
		}

		bool isMovingHorizontally = Mathf.Abs(velocityX) > 5.0f;

		if (isMovingHorizontally)
		{
			_sprite.Play("walk");
			_sprite.SpeedScale = Mathf.Clamp(Mathf.Abs(velocityX) / TargetSpeed, 0.6f, 1.15f);
		}
		else if (!IsOnFloor())
		{
			_sprite.Play("jump");
			_sprite.SpeedScale = 1.0f;
		}
		else
		{
			_sprite.Play("idle");
			_sprite.SpeedScale = 1.0f;
		}

		// Smoothly recover squash & stretch back to normal scale
		if (_sprite.Scale != Vector2.One)
		{
			_sprite.Scale = _sprite.Scale.MoveToward(Vector2.One, dt * 2.2f);
		}
	}
}
