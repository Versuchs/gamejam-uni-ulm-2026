using Godot;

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

	public void Initialize(float directionX, float speed, int damage, float maxDistance, bool isHighBarrier = false)
	{
		_direction = directionX >= 0.0f ? 1.0f : -1.0f;
		Speed = speed;
		Damage = damage;
		MaxDistance = maxDistance;
		IsHighBarrier = isHighBarrier;
	}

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

	public override void _Process(double delta)
	{
		if (_sprite == null)
		{
			return;
		}

		float flicker = 0.90f + 0.16f * Mathf.Sin(_elapsed * 32.0f);
		_sprite.Scale = new Vector2(1.0f, flicker);

		if (_distanceTraveled > MaxDistance * 0.82f)
		{
			float fade = 1.0f - Mathf.Clamp((_distanceTraveled - MaxDistance * 0.82f) / (MaxDistance * 0.18f), 0.0f, 1.0f);
			Color mod = _sprite.Modulate;
			mod.A = fade;
			_sprite.Modulate = mod;
		}
	}

	private void OnHitboxBodyEntered(Node2D body)
	{
		TryDamagePlayer(body);
	}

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
