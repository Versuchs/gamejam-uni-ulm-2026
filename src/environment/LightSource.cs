using Godot;
using System.Collections.Generic;

public partial class LightSource : Area2D
{
	[Export] public float HealDurationPerHeart { get; set; } = 2.0f;
	[Export] public float PulseSpeed { get; set; } = 2.6f;
	[Export] public float PulseAmplitude { get; set; } = 0.12f;

	private Sprite2D _glowSprite;
	private Vector2 _baseGlowScale = Vector2.One;
	private float _time;
	private readonly HashSet<PlayerHealth> _occupants = new();

	public override void _Ready()
	{
		_glowSprite = GetNodeOrNull<Sprite2D>("GlowSprite");
		if (_glowSprite != null)
		{
			_baseGlowScale = _glowSprite.Scale;
		}

		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _ExitTree()
	{
		foreach (PlayerHealth health in _occupants)
		{
			if (GodotObject.IsInstanceValid(health))
			{
				health.ExitLightSource(this);
			}
		}
		_occupants.Clear();
	}

	public override void _Process(double delta)
	{
		if (_glowSprite == null)
		{
			return;
		}

		bool hasOccupant = _occupants.Count > 0;
		_time += (float)delta * (hasOccupant ? PulseSpeed * 1.5f : PulseSpeed);
		float wave = 0.5f + 0.5f * Mathf.Sin(_time);

		float scaleMult = 1.0f + (wave - 0.5f) * 2.0f * PulseAmplitude + (hasOccupant ? 0.08f : 0.0f);
		_glowSprite.Scale = _baseGlowScale * scaleMult;

		float targetAlpha = hasOccupant
			? Mathf.Lerp(0.75f, 1.0f, wave)
			: Mathf.Lerp(0.55f, 0.80f, wave);
		Color mod = _glowSprite.Modulate;
		mod.A = Mathf.MoveToward(mod.A, targetAlpha, (float)delta * 3.0f);
		_glowSprite.Modulate = mod;
	}

	private void OnBodyEntered(Node2D body)
	{
		PlayerHealth health = FindPlayerHealth(body);
		if (health == null)
		{
			return;
		}

		_occupants.Add(health);
		health.EnterLightSource(this, HealDurationPerHeart);
	}

	private void OnBodyExited(Node2D body)
	{
		PlayerHealth health = FindPlayerHealth(body);
		if (health == null)
		{
			return;
		}

		_occupants.Remove(health);
		health.ExitLightSource(this);
	}

	private static PlayerHealth FindPlayerHealth(Node body)
	{
		if (body == null)
		{
			return null;
		}

		if (body is PlayerHealth direct)
		{
			return direct;
		}

		return body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
	}
}
