using Godot;

/// <summary>
/// Advancing flame barrier projectile that travels along the ground or overhead and damages the player.
/// </summary>
public partial class FlameWallWave : CharacterBody2D
{
	[Export] public float Speed { get; set; } = 128.0f;
	[Export] public int Damage { get; set; } = 1;
	[Export] public float MaxDistance { get; set; } = 260.0f;
	[Export] public float Lifetime { get; set; } = 3.0f;

	public bool IsHighBarrier { get; private set; }

	private float _direction = -1.0f;
	private float _gravity;
	private float _distanceTraveled;
	private float _elapsed;
	private Sprite2D _sprite;
	private Area2D _hitbox;

	/// <summary>
	/// Configures the wave's travel direction, speed, damage, maximum distance, and barrier height mode.
	/// </summary>
	/// <param name="directionX">Horizontal sign determining travel direction.</param>
	/// <param name="speed">Horizontal movement speed in pixels per second.</param>
	/// <param name="damage">Damage dealt on contact with the player.</param>
	/// <param name="maxDistance">Maximum horizontal distance in pixels before despawning.</param>
	/// <param name="isHighBarrier">True to glide overhead without gravity as a walk-under barrier.</param>
	public void Initialize(float directionX, float speed, int damage, float maxDistance, bool isHighBarrier = false)
	{
		_direction = directionX >= 0.0f ? 1.0f : -1.0f;
		Speed = speed;
		Damage = damage;
		MaxDistance = maxDistance;
		IsHighBarrier = isHighBarrier;
	}

	/// <summary>
	/// Registers collision exceptions, configures sprite appearance, and connects hitbox signals.
	/// </summary>
	public override void _Ready()
	{
		_gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();
		_sprite = GetNodeOrNull<Sprite2D>("Sprite2D");
		_hitbox = GetNodeOrNull<Area2D>("Hitbox");

		// Ignore physics blocking against player and enemies so the wave slides smoothly
		// through them and never mistakes them for a solid wall!
		foreach (Node node in GetTree().GetNodesInGroup("player"))
		{
			if (node is PhysicsBody2D body)
			{
				AddCollisionExceptionWith(body);
			}
		}
		foreach (Node node in GetTree().GetNodesInGroup("enemy"))
		{
			if (node is PhysicsBody2D body)
			{
				AddCollisionExceptionWith(body);
			}
		}

		if (_sprite != null)
		{
			_sprite.FlipH = _direction > 0.0f;
			if (IsHighBarrier)
			{
				// Distinct glowing plasma-violet/blue tint so players instantly recognize walk-under High Barriers!
				_sprite.Modulate = new Color(0.75f, 0.52f, 1.45f, 1.0f);
			}
		}

		if (_hitbox != null)
		{
			_hitbox.BodyEntered += OnHitboxBodyEntered;
		}
	}

	/// <summary>
	/// Moves the flame wave, checks overlapping player contact, and despawns on terrain impact or expiry.
	/// </summary>
	/// <param name="delta">Elapsed physics step time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_elapsed += dt;

		Vector2 vel = Velocity;
		if (IsHighBarrier)
		{
			// High floating barrier glides smoothly above head height (walk/run underneath!)
			vel.Y = 0.0f;
		}
		else if (!IsOnFloor())
		{
			vel.Y += _gravity * dt;
		}
		vel.X = _direction * Speed;

		Vector2 prevPos = GlobalPosition;
		Velocity = vel;
		MoveAndSlide();

		_distanceTraveled += Mathf.Abs(GlobalPosition.X - prevPos.X);

		// Reliably check overlapping bodies every physics tick (handles jumping onto the wave too)
		if (_hitbox != null)
		{
			foreach (Node2D body in _hitbox.GetOverlappingBodies())
			{
				TryDamagePlayer(body);
			}
		}

		// Only despawn on hitting actual terrain walls — never on player/enemy contact
		bool hitTerrainWall = false;
		if (IsOnWall())
		{
			for (int i = 0; i < GetSlideCollisionCount(); i++)
			{
				KinematicCollision2D col = GetSlideCollision(i);
				if (Mathf.Abs(col.GetNormal().X) > 0.7f && col.GetCollider() is Node collider)
				{
					if (!collider.IsInGroup("player") && !collider.IsInGroup("enemy"))
					{
						hitTerrainWall = true;
						break;
					}
				}
			}
		}

		if (hitTerrainWall || _distanceTraveled >= MaxDistance || _elapsed >= Lifetime)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Updates flame flicker modulation and end-of-range fade-out each frame.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		if (_sprite != null)
		{
			bool blink = ((int)(_elapsed * 20.0f) % 2) == 0;
			float flicker = blink ? 1.08f : 0.90f;
			_sprite.Scale = new Vector2(1.0f, flicker);

			Color baseCol = IsHighBarrier
				? (blink ? new Color(0.95f, 0.68f, 1.65f, 1.0f) : new Color(0.65f, 0.45f, 1.35f, 1.0f))
				: (blink ? new Color(1.38f, 1.15f, 0.85f, 1.0f) : new Color(1.0f, 0.72f, 0.55f, 1.0f));

			if (_distanceTraveled > MaxDistance * 0.82f)
			{
				baseCol.A = 1.0f - Mathf.Clamp((_distanceTraveled - MaxDistance * 0.82f) / (MaxDistance * 0.18f), 0.0f, 1.0f);
			}
			_sprite.Modulate = baseCol;
		}
		QueueRedraw();
	}

	/// <summary>
	/// Draws the blinking pixel-art ember trail beneath the wave.
	/// </summary>
	public override void _Draw()
	{
		// Blinking pixel-art ground ember trail beneath sliding flame wave!
		bool blink = ((int)(_elapsed * 20.0f) % 2) == 0;
		Color emberCol = IsHighBarrier
			? (blink ? new Color(0.82f, 0.55f, 1.0f, 0.90f) : new Color(0.45f, 0.85f, 1.0f, 0.55f))
			: (blink ? new Color(1.0f, 0.88f, 0.32f, 0.95f) : new Color(1.0f, 0.30f, 0.12f, 0.65f));
		DrawRect(new Rect2(-8.0f, -2.0f, 16.0f, 2.0f), emberCol, true);
		DrawRect(new Rect2(-_direction * 10.0f, -4.0f, 2.0f, 2.0f), emberCol, true);
	}

	/// <summary>
	/// Handles physics bodies entering the flame wave hitbox.
	/// </summary>
	/// <param name="body">Physics body that entered the hitbox.</param>
	private void OnHitboxBodyEntered(Node2D body)
	{
		TryDamagePlayer(body);
	}

	/// <summary>
	/// Applies flame wave damage if the contacted body contains a player health component.
	/// </summary>
	/// <param name="body">Body to inspect for player health.</param>
	private void TryDamagePlayer(Node2D body)
	{
		PlayerHealth health = body?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}

		health.TakeDamage(Damage, new Vector2(_direction, -1.0f).Normalized());
	}
}
