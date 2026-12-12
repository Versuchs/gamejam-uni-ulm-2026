using Godot;
using System.Collections.Generic;

[Tool]
public partial class LightSource : Area2D
{
	private Texture2D _lampTexture;
	private Vector2 _lampOffset = new Vector2(0.0f, -16.0f);
	private Vector2 _lampScale = Vector2.One;
	private Texture2D _glowTexture;
	private Vector2 _glowOffset = new Vector2(0.0f, -24.0f);
	private Vector2 _glowScale = new Vector2(1.15f, 1.15f);
	private bool _showGlow = true;

	[ExportGroup("Visuals (Easy Asset Swap)")]
	[Export]
	public Texture2D LampTexture
	{
		get => _lampTexture;
		set
		{
			_lampTexture = value;
			ApplyVisuals();
		}
	}

	[Export]
	public Vector2 LampOffset
	{
		get => _lampOffset;
		set
		{
			_lampOffset = value;
			ApplyVisuals();
		}
	}

	[Export]
	public Vector2 LampScale
	{
		get => _lampScale;
		set
		{
			_lampScale = value;
			ApplyVisuals();
		}
	}

	[Export]
	public Texture2D GlowTexture
	{
		get => _glowTexture;
		set
		{
			_glowTexture = value;
			ApplyVisuals();
		}
	}

	[Export]
	public Vector2 GlowOffset
	{
		get => _glowOffset;
		set
		{
			_glowOffset = value;
			ApplyVisuals();
		}
	}

	[Export]
	public Vector2 GlowScale
	{
		get => _glowScale;
		set
		{
			_glowScale = value;
			ApplyVisuals();
		}
	}

	[Export]
	public bool ShowGlow
	{
		get => _showGlow;
		set
		{
			_showGlow = value;
			ApplyVisuals();
		}
	}

	[ExportGroup("Healing & Pulse")]
	[Export] public float HealDurationPerHeart { get; set; } = 2.0f;
	[Export] public float PulseSpeed { get; set; } = 2.6f;
	[Export] public float PulseAmplitude { get; set; } = 0.12f;

	private Sprite2D _lampSprite;
	private Sprite2D _glowSprite;
	private float _time;
	private readonly HashSet<PlayerHealth> _occupants = new();

	public override void _Ready()
	{
		_lampSprite = GetNodeOrNull<Sprite2D>("LampSprite");
		_glowSprite = GetNodeOrNull<Sprite2D>("GlowSprite");
		ApplyVisuals();

		if (Engine.IsEditorHint())
		{
			return;
		}

		BodyEntered += OnBodyEntered;
		BodyExited += OnBodyExited;
	}

	public override void _ExitTree()
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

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
		if (Engine.IsEditorHint() || _glowSprite == null || !_showGlow)
		{
			return;
		}

		bool hasOccupant = _occupants.Count > 0;
		_time += (float)delta * (hasOccupant ? PulseSpeed * 1.5f : PulseSpeed);
		float wave = 0.5f + 0.5f * Mathf.Sin(_time);

		float scaleMult = 1.0f + (wave - 0.5f) * 2.0f * PulseAmplitude + (hasOccupant ? 0.08f : 0.0f);
		_glowSprite.Scale = _glowScale * scaleMult;

		float targetAlpha = hasOccupant
			? Mathf.Lerp(0.75f, 1.0f, wave)
			: Mathf.Lerp(0.55f, 0.80f, wave);
		Color mod = _glowSprite.Modulate;
		mod.A = Mathf.MoveToward(mod.A, targetAlpha, (float)delta * 3.0f);
		_glowSprite.Modulate = mod;
	}

	private void ApplyVisuals()
	{
		if (!IsInsideTree())
		{
			return;
		}

		_lampSprite ??= GetNodeOrNull<Sprite2D>("LampSprite");
		_glowSprite ??= GetNodeOrNull<Sprite2D>("GlowSprite");

		if (_lampSprite != null)
		{
			if (_lampTexture != null)
			{
				_lampSprite.Texture = _lampTexture;
			}
			_lampSprite.Position = _lampOffset;
			_lampSprite.Scale = _lampScale;
		}

		if (_glowSprite != null)
		{
			_glowSprite.Visible = _showGlow;
			if (_glowTexture != null)
			{
				_glowSprite.Texture = _glowTexture;
			}
			_glowSprite.Position = _glowOffset;
			_glowSprite.Scale = _glowScale;
		}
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
