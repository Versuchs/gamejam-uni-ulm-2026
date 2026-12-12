using Godot;
using System.Collections.Generic;

public partial class HazardZone : Area2D
{
	[Export] public int Damage { get; set; } = 1;
	[Export] public bool ContinuousDamage { get; set; } = true;
	[Export] public bool InstantKill { get; set; } = false;

	private readonly HashSet<Node2D> _overlappingBodies = new();

	public override void _Ready()
	{
		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (!ContinuousDamage || _overlappingBodies.Count == 0)
		{
			return;
		}

		List<Node2D> invalid = null;
		foreach (Node2D body in _overlappingBodies)
		{
			if (!GodotObject.IsInstanceValid(body))
			{
				invalid ??= new List<Node2D>();
				invalid.Add(body);
				continue;
			}

			ApplyHazardToBody(body);
		}

		if (invalid != null)
		{
			foreach (Node2D node in invalid)
			{
				_overlappingBodies.Remove(node);
			}
		}
	}

	private void OnBodyEntered(Node2D body)
	{
		if (body == null)
		{
			return;
		}

		_overlappingBodies.Add(body);
		ApplyHazardToBody(body);
	}

	private void OnBodyExited(Node2D body)
	{
		if (body != null)
		{
			_overlappingBodies.Remove(body);
		}
	}

	private void ApplyHazardToBody(Node2D body)
	{
		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth") ?? body as PlayerHealth;
		Vector2 knockbackDir = ComputeKnockbackDirection(body);

		if (health != null)
		{
			if (InstantKill)
			{
				health.Kill();
			}
			else
			{
				health.TakeDamage(Damage, knockbackDir);
			}
			return;
		}

		DamageHelper.TryApplyDamage(body, Damage, knockbackDir);
	}

	private Vector2 ComputeKnockbackDirection(Node2D body)
	{
		Vector2 delta = body.GlobalPosition - GlobalPosition;
		float dirX = Mathf.IsZeroApprox(delta.X) ? -1.0f : Mathf.Sign(delta.X);
		return new Vector2(dirX, -1.0f).Normalized();
	}
}
