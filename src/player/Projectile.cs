using Godot;

public partial class Projectile : Area2D
{
	[Signal]
	public delegate void ProjectileHitEventHandler(Node target, Vector2 hitPosition, Vector2 hitDirection);

	[Export] public float Speed { get; set; } = 260.0f;
	[Export] public int Damage { get; set; } = 1;
	[Export] public float MaxRange { get; set; } = 160.0f;
	[Export] public float Lifetime { get; set; } = 2.0f;
	[Export] public PackedScene HitEffectScene { get; set; }

	private Vector2 _direction = Vector2.Right;
	private Node _shooter;
	private float _elapsed;
	private float _distanceTraveled;
	private bool _hasHit;

	public Vector2 Direction => _direction;

	public void Initialize(Vector2 direction, Node shooter, float speed, int damage, float maxRange = 160.0f)
	{
		_direction = direction != Vector2.Zero ? direction.Normalized() : Vector2.Right;
		_shooter = shooter;
		Speed = speed;
		Damage = damage;
		MaxRange = maxRange;
		Rotation = _direction.Angle();
	}

	public override void _Ready()
	{
		BodyEntered += OnBodyEntered;
		AreaEntered += OnAreaEntered;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_hasHit)
		{
			return;
		}

		float dt = (float)delta;
		float step = Speed * dt;

		if (MaxRange > 0.0f && _distanceTraveled + step >= MaxRange)
		{
			float remaining = Mathf.Max(0.0f, MaxRange - _distanceTraveled);
			GlobalPosition += _direction * remaining;
			_distanceTraveled = MaxRange;
			Dissipate();
			return;
		}

		GlobalPosition += _direction * step;
		_distanceTraveled += step;
		_elapsed += dt;

		// Subtle shrink & fade during the final 15% of range before puffing out
		if (MaxRange > 0.0f)
		{
			float progress = _distanceTraveled / MaxRange;
			if (progress > 0.85f)
			{
				float fadeT = Mathf.Clamp((progress - 0.85f) / 0.15f, 0.0f, 1.0f);
				Scale = Vector2.One * Mathf.Lerp(1.0f, 0.65f, fadeT);
				Color modulate = Modulate;
				modulate.A = Mathf.Lerp(1.0f, 0.45f, fadeT);
				Modulate = modulate;
			}
		}

		if (_elapsed >= Lifetime)
		{
			Dissipate();
		}
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_hasHit || IsShooterOrSelf(body))
		{
			return;
		}

		HandleImpact(body);
	}

	private void OnAreaEntered(Area2D area)
	{
		if (_hasHit || IsShooterOrSelf(area) || area is Projectile || area is MeleeAttack)
		{
			return;
		}

		if (DamageHelper.FindDamageableTarget(area) == null)
		{
			return;
		}

		HandleImpact(area);
	}

	private bool IsShooterOrSelf(Node node)
	{
		if (node == null || node == this)
		{
			return true;
		}

		if (_shooter == null)
		{
			return false;
		}

		return node == _shooter || _shooter.IsAncestorOf(node);
	}

	private void Dissipate()
	{
		if (_hasHit)
		{
			return;
		}

		_hasHit = true;
		SpawnHitEffect(0.8f);
		QueueFree();
	}

	private void HandleImpact(Node target)
	{
		_hasHit = true;
		DamageHelper.TryApplyDamageAt(target, Damage, _direction, GlobalPosition);
		SpawnHitEffect(1.0f);
		EmitSignal(SignalName.ProjectileHit, target, GlobalPosition, _direction);
		QueueFree();
	}

	private void SpawnHitEffect(float scaleMultiplier = 1.0f)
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

		var effect = HitEffectScene.Instantiate<HitEffect>();
		effect.Initialize(_direction, scaleMultiplier);
		parent.AddChild(effect);
		effect.GlobalPosition = GlobalPosition;
	}
}
