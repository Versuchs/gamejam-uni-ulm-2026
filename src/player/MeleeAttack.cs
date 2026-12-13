using Godot;
using System.Collections.Generic;

/// <summary>
/// Short-lived melee attack hitbox that lunges forward and damages overlapping targets.
/// </summary>
public partial class MeleeAttack : Area2D
{
	/// <summary>
	/// Emitted when the melee strike hits a damageable target.
	/// </summary>
	/// <param name="target">The target node that was hit.</param>
	/// <param name="hitPosition">World position of the impact.</param>
	/// <param name="hitDirection">Normalized direction of the attack.</param>
	[Signal]
	public delegate void TargetHitEventHandler(Node target, Vector2 hitPosition, Vector2 hitDirection);

	[Export] public float Duration { get; set; } = 0.16f;
	[Export] public int Damage { get; set; } = 2;
	[Export] public float LungeDistance { get; set; } = 4.0f;
	[Export] public PackedScene HitEffectScene { get; set; }

	private Vector2 _direction = Vector2.Right;
	private Vector2 _baseLocalPosition;
	private Node _attacker;
	private float _elapsed;
	private Sprite2D _sprite;
	private readonly HashSet<Node> _hitTargets = new();

	public Vector2 Direction => _direction;

	/// <summary>
	/// Configures the melee strike direction, attacker, damage, and starting position.
	/// </summary>
	/// <param name="direction">Direction of the melee strike.</param>
	/// <param name="attacker">Node that initiated the attack.</param>
	/// <param name="damage">Damage amount dealt on hit.</param>
	/// <param name="baseLocalPosition">Initial local position relative to the parent.</param>
	public void Initialize(Vector2 direction, Node attacker, int damage, Vector2 baseLocalPosition)
	{
		_direction = direction != Vector2.Zero ? direction.Normalized() : Vector2.Right;
		_attacker = attacker;
		Damage = damage;
		_baseLocalPosition = baseLocalPosition;
		Position = baseLocalPosition;
		Rotation = _direction.Angle();
	}

	/// <summary>
	/// Caches the attack sprite and connects collision signals.
	/// </summary>
	public override void _Ready()
	{
		_sprite = GetNodeOrNull<Sprite2D>("Sprite2D");
		BodyEntered += OnBodyEntered;
		AreaEntered += OnAreaEntered;
	}

	/// <summary>
	/// Animates the lunge motion and fade-out until the attack duration finishes.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		_elapsed += (float)delta;
		float t = Duration > 0.0f ? Mathf.Clamp(_elapsed / Duration, 0.0f, 1.0f) : 1.0f;

		Position = _baseLocalPosition + _direction * (LungeDistance * Mathf.Sin(t * Mathf.Pi));

		if (_sprite != null)
		{
			float scaleX = Mathf.Lerp(0.75f, 1.15f, Mathf.Sin(t * Mathf.Pi));
			float scaleY = Mathf.Lerp(0.85f, 1.10f, Mathf.Sin(t * Mathf.Pi));
			_sprite.Scale = new Vector2(scaleX, scaleY);

			Color modulate = _sprite.Modulate;
			modulate.A = t < 0.6f ? 1.0f : Mathf.Lerp(1.0f, 0.0f, (t - 0.6f) / 0.4f);
			_sprite.Modulate = modulate;
		}

		if (_elapsed >= Duration)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Handles physics bodies entering the melee hitbox.
	/// </summary>
	/// <param name="body">The body that entered the hitbox.</param>
	private void OnBodyEntered(Node2D body)
	{
		TryHitNode(body, body.GlobalPosition);
	}

	/// <summary>
	/// Handles areas entering the melee hitbox, ignoring projectiles and melee swings.
	/// </summary>
	/// <param name="area">The area that entered the hitbox.</param>
	private void OnAreaEntered(Area2D area)
	{
		if (area is Projectile || area is MeleeAttack)
		{
			return;
		}

		TryHitNode(area, area.GlobalPosition);
	}

	/// <summary>
	/// Attempts to damage a newly contacted node and spawn a hit effect.
	/// </summary>
	/// <param name="candidate">Node contacted by the melee hitbox.</param>
	/// <param name="contactPosition">World position of the contacted node.</param>
	private void TryHitNode(Node candidate, Vector2 contactPosition)
	{
		if (IsAttackerOrSelf(candidate))
		{
			return;
		}

		Node target = DamageHelper.FindDamageableTarget(candidate);
		if (target == null || !_hitTargets.Add(target))
		{
			return;
		}

		DamageHelper.TryApplyDamage(target, Damage, _direction);
		Vector2 hitPos = GlobalPosition.Lerp(contactPosition, 0.5f);
		SpawnHitEffect(hitPos);
		EmitSignal(SignalName.TargetHit, target, hitPos, _direction);
	}

	/// <summary>
	/// Checks whether a node is null, this hitbox, or part of the attacker hierarchy.
	/// </summary>
	/// <param name="node">Node to test against the attacker and self.</param>
	/// <returns>True if the node should be ignored; otherwise, false.</returns>
	private bool IsAttackerOrSelf(Node node)
	{
		if (node == null || node == this)
		{
			return true;
		}

		if (_attacker == null)
		{
			return false;
		}

		return node == _attacker || _attacker.IsAncestorOf(node);
	}

	/// <summary>
	/// Instantiates a visual hit effect at the impact position.
	/// </summary>
	/// <param name="position">World position where the hit effect is spawned.</param>
	private void SpawnHitEffect(Vector2 position)
	{
		if (HitEffectScene == null)
		{
			return;
		}

		Node worldParent = _attacker?.GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var effect = HitEffectScene.Instantiate<HitEffect>();
		effect.Initialize(_direction);
		worldParent.AddChild(effect);
		effect.GlobalPosition = position;
	}
}
