using Godot;

public enum CodeEffectKind
{
	NoDamage = 0,
	DirectDamage = 1,
	LoopDamage = 2,
	SlowEffect = 3,
	Levitation = 4,
	AccidentalHeal = 5,
	InvertControls = 6
}

public partial class CodeProjectile : Area2D
{
	[Export] public float Speed { get; set; } = 122.0f;
	[Export] public float MaxRange { get; set; } = 250.0f;
	[Export] public float Lifetime { get; set; } = 3.4f;
	[Export] public PackedScene HitEffectScene { get; set; }

	private Vector2 _direction = Vector2.Left;
	private Node _shooter;
	private string _codeText = "doesDamage=true";
	private int _damage = 1;
	private CodeEffectKind _effectKind = CodeEffectKind.DirectDamage;
	private int _loopTicks = 2;
	private float _distanceTraveled;
	private float _elapsed;
	private bool _hasHit;

	private Label _codeLabel;
	private CollisionShape2D _collision;
	private Vector2 _hitboxSize = new Vector2(52.0f, 8.0f);
	private Color _accentColor = new Color(0.45f, 1.0f, 0.62f, 1.0f);

	public void Initialize(string codeText, Vector2 direction, Node shooter, float baseSpeed)
	{
		_codeText = string.IsNullOrWhiteSpace(codeText) ? "doesDamage=true" : codeText.Trim();
		_direction = direction != Vector2.Zero ? direction.Normalized() : Vector2.Left;
		_shooter = shooter;

		EvaluateCodeProperties(_codeText, out _damage, out _effectKind, out _loopTicks);

		float lengthPenalty = Mathf.Clamp((_codeText.Length - 14) * 0.85f, 0.0f, 34.0f);
		Speed = Mathf.Max(78.0f, baseSpeed - lengthPenalty);
	}

	public override void _Ready()
	{
		_codeLabel = GetNode<Label>("CodeLabel");
		_collision = GetNode<CollisionShape2D>("CollisionShape2D");

		ApplyCodeVisuals();
		BodyEntered += OnBodyEntered;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_hasHit)
		{
			return;
		}

		float dt = (float)delta;
		float step = Speed * dt;
		GlobalPosition += _direction * step;
		_distanceTraveled += step;
		_elapsed += dt;

		if (_distanceTraveled >= MaxRange || _elapsed >= Lifetime)
		{
			Destroy(spawnHit: false);
		}
	}

	private static void EvaluateCodeProperties(string code, out int damage, out CodeEffectKind kind, out int loopTicks)
	{
		string lower = code.ToLowerInvariant().Replace(" ", "");
		loopTicks = 0;

		if (lower.Contains("heal(") || lower.Contains("hp+=1") || lower.Contains("oops"))
		{
			damage = 0;
			kind = CodeEffectKind.AccidentalHeal;
			return;
		}

		if (lower.Contains("doesdamage=false") || lower.Contains("dmg=false") || lower.Contains("damage=0") || lower.Contains("harmless") || lower.StartsWith("//"))
		{
			damage = 0;
			kind = CodeEffectKind.NoDamage;
			return;
		}

		if (lower.Contains("invert") || lower.Contains("*=-1"))
		{
			damage = 0; // Pure control-inversion debuff
			kind = CodeEffectKind.InvertControls;
			return;
		}

		if (lower.Contains("levitat") || lower.Contains("gravity=-") || lower.Contains("float()"))
		{
			damage = 0; // Pure levitation debuff (lifts player helplessly into the air!)
			kind = CodeEffectKind.Levitation;
			return;
		}

		if (lower.Contains("for(") || lower.Contains("while(") || lower.Contains("loop"))
		{
			damage = 1;
			kind = CodeEffectKind.LoopDamage;
			loopTicks = code.Length >= 20 ? 2 : 1;
			return;
		}

		if (lower.Contains("slow") || lower.Contains("speed*="))
		{
			damage = 1;
			kind = CodeEffectKind.SlowEffect;
			return;
		}

		// Longer / crash code => higher damage (keeps compact heavy snippets threatening without giant hitboxes!)
		kind = CodeEffectKind.DirectDamage;
		if (code.Length >= 30)
		{
			damage = 3;
		}
		else if (code.Length >= 14 || lower.Contains("crash"))
		{
			damage = 2;
		}
		else
		{
			damage = 1;
		}
	}

	private void ApplyCodeVisuals()
	{
		_codeLabel.Text = _codeText;

		Color textColor = _effectKind switch
		{
			CodeEffectKind.AccidentalHeal => new Color(1.0f, 0.92f, 0.36f, 1.0f),  // glowing golden heal bug!
			CodeEffectKind.NoDamage => new Color(0.76f, 0.84f, 0.90f, 0.92f),      // soft harmless white-gray
			CodeEffectKind.InvertControls => new Color(1.0f, 0.38f, 0.88f, 1.0f),  // neon pink invert debuff!
			CodeEffectKind.Levitation => new Color(0.84f, 0.56f, 1.0f, 1.0f),      // dreamy violet levitation!
			CodeEffectKind.LoopDamage => new Color(1.0f, 0.76f, 0.28f, 1.0f),      // warning amber-orange
			CodeEffectKind.SlowEffect => new Color(0.45f, 0.95f, 1.0f, 1.0f),      // icy cyan
			_ => _damage >= 2
				? new Color(1.0f, 0.34f, 0.48f, 1.0f)                              // heavy crimson
				: new Color(0.45f, 1.0f, 0.62f, 1.0f)                              // crisp code green
		};

		_accentColor = textColor;
		_codeLabel.AddThemeFontSizeOverride("font_size", 4);
		_codeLabel.AddThemeColorOverride("font_color", textColor);
		_codeLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.04f, 0.10f, 0.98f));
		_codeLabel.AddThemeConstantOverride("outline_size", 1);

		// Compact, fair, pixel-snapped dimensions so the player can genuinely weave & jump between code shots!
		float width = Mathf.Floor(Mathf.Clamp(_codeText.Length * 3.1f + 4.0f, 18.0f, 52.0f) / 2.0f) * 2.0f;
		float height = 6.0f;

		_codeLabel.Position = new Vector2(-width * 0.5f, -height * 0.5f - 1.5f);
		_codeLabel.Size = new Vector2(width, height + 3.0f);

		_hitboxSize = new Vector2(Mathf.Max(14.0f, width - 4.0f), height - 1.0f);
		if (_collision.Shape is RectangleShape2D rect)
		{
			var uniqueRect = (RectangleShape2D)rect.Duplicate();
			uniqueRect.Size = _hitboxSize;
			_collision.Shape = uniqueRect;
		}

		QueueRedraw();
	}

	public override void _Draw()
	{
		Rect2 box = new Rect2(-_hitboxSize * 0.5f, _hitboxSize);
		Color fill = new Color(0.05f, 0.06f, 0.11f, 0.58f);
		Color border = new Color(_accentColor.R, _accentColor.G, _accentColor.B, 0.72f);
		PixelArtDraw.PixelBox(this, box, fill, border, 1.0f);
	}

	private void OnBodyEntered(Node2D body)
	{
		if (_hasHit || body == null || body == _shooter || (_shooter != null && _shooter.IsAncestorOf(body)))
		{
			return;
		}

		if (body.IsInGroup("enemy"))
		{
			return;
		}

		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null)
		{
			ApplyCodeEffectToPlayer(body, health);
			Destroy(spawnHit: _effectKind != CodeEffectKind.NoDamage);
			return;
		}

		Destroy(spawnHit: _effectKind != CodeEffectKind.NoDamage);
	}

	private void ApplyCodeEffectToPlayer(Node2D playerBody, PlayerHealth health)
	{
		if (_effectKind == CodeEffectKind.NoDamage)
		{
			return;
		}

		if (_effectKind == CodeEffectKind.AccidentalHeal)
		{
			// Programmer accidentally wrote a healing bug!
			health.Heal(1);
			SpawnFloatingTag(playerBody, "+1 HP (OOPS!)", new Color(1.0f, 0.92f, 0.36f, 1.0f));
			return;
		}

		if (_effectKind == CodeEffectKind.InvertControls && playerBody is PlayerMovement moveInv)
		{
			InvertControlsDebuff existing = playerBody.GetNodeOrNull<InvertControlsDebuff>("InvertControlsDebuff");
			if (existing != null)
			{
				existing.Refresh(2.6f);
			}
			else
			{
				var inv = new InvertControlsDebuff { Name = "InvertControlsDebuff" };
				inv.Initialize(moveInv, 2.6f);
				playerBody.AddChild(inv);
			}
			return;
		}

		if (_effectKind == CodeEffectKind.Levitation && playerBody is PlayerMovement moveLev)
		{
			LevitationDebuff existing = playerBody.GetNodeOrNull<LevitationDebuff>("LevitationDebuff");
			if (existing != null)
			{
				existing.Refresh(2.1f);
			}
			else
			{
				var lev = new LevitationDebuff { Name = "LevitationDebuff" };
				lev.Initialize(moveLev, 2.1f);
				playerBody.AddChild(lev);
			}
			return;
		}

		if (_damage > 0)
		{
			health.TakeDamage(_damage, _direction);
		}

		if (_effectKind == CodeEffectKind.LoopDamage && _loopTicks > 0 && !health.IsDead)
		{
			LoopDamageDebuff existing = playerBody.GetNodeOrNull<LoopDamageDebuff>("LoopDamageDebuff");
			if (existing != null)
			{
				existing.Refresh(_loopTicks);
			}
			else
			{
				var debuff = new LoopDamageDebuff { Name = "LoopDamageDebuff" };
				debuff.Initialize(health, _loopTicks);
				playerBody.AddChild(debuff);
			}
		}
		else if (_effectKind == CodeEffectKind.SlowEffect && playerBody is PlayerMovement movement)
		{
			CodeSlowDebuff existing = playerBody.GetNodeOrNull<CodeSlowDebuff>("CodeSlowDebuff");
			if (existing != null)
			{
				existing.Refresh(1.8f);
			}
			else
			{
				var slow = new CodeSlowDebuff { Name = "CodeSlowDebuff" };
				slow.Initialize(movement, 0.5f, 1.8f);
				playerBody.AddChild(slow);
			}
		}
	}

	private static void SpawnFloatingTag(Node2D parent, string text, Color color)
	{
		var tag = new FloatingStatusTag();
		tag.Initialize(text, color, 1.0f);
		parent.AddChild(tag);
	}

	private void Destroy(bool spawnHit)
	{
		if (_hasHit)
		{
			return;
		}

		_hasHit = true;

		if (spawnHit && HitEffectScene != null)
		{
			Node parent = GetParent() ?? GetTree().Root;
			if (parent != null)
			{
				var fx = HitEffectScene.Instantiate<HitEffect>();
				fx.Initialize(_direction, 0.72f);
				parent.AddChild(fx);
				fx.GlobalPosition = GlobalPosition;
			}
		}

		QueueFree();
	}
}

public partial class FloatingStatusTag : Node2D
{
	private Label _label;
	private float _remaining = 1.0f;
	private float _duration = 1.0f;

	public void Initialize(string text, Color color, float duration)
	{
		_duration = Mathf.Max(0.2f, duration);
		_remaining = _duration;
		_label = new Label
		{
			Text = text,
			Position = new Vector2(-34.0f, -32.0f),
			Size = new Vector2(68.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_label.AddThemeColorOverride("font_color", color);
		_label.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.04f, 0.12f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		_label.AddThemeFontSizeOverride("font_size", 6);
		AddChild(_label);
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_remaining -= dt;
		if (_label != null)
		{
			_label.Position += new Vector2(0.0f, -16.0f * dt);
			Color mod = _label.Modulate;
			mod.A = Mathf.Clamp(_remaining / _duration, 0.0f, 1.0f);
			_label.Modulate = mod;
		}

		if (_remaining <= 0.0f)
		{
			QueueFree();
		}
	}
}

public partial class InvertControlsDebuff : Node2D
{
	private PlayerMovement _movement;
	private float _remaining;
	private Label _label;

	public void Initialize(PlayerMovement movement, float duration)
	{
		_movement = movement;
		_remaining = duration;
		_movement.InvertControls = true;
	}

	public void Refresh(float duration)
	{
		_remaining = Mathf.Max(_remaining, duration);
	}

	public override void _Ready()
	{
		_label = new Label
		{
			Text = "INVERTED!",
			Position = new Vector2(-30.0f, -34.0f),
			Size = new Vector2(60.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_label.AddThemeColorOverride("font_color", new Color(1.0f, 0.38f, 0.88f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.14f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		_label.AddThemeFontSizeOverride("font_size", 6);
		AddChild(_label);
	}

	public override void _ExitTree()
	{
		RestoreControls();
	}

	public override void _Process(double delta)
	{
		_remaining -= (float)delta;
		if (_label != null)
		{
			float wave = 0.55f + 0.45f * Mathf.Sin(_remaining * 18.0f);
			_label.Modulate = new Color(1.0f, 1.0f, 1.0f, wave);
		}

		if (_remaining <= 0.0f || _movement == null || !GodotObject.IsInstanceValid(_movement))
		{
			RestoreControls();
			QueueFree();
		}
	}

	private void RestoreControls()
	{
		if (_movement != null && GodotObject.IsInstanceValid(_movement))
		{
			_movement.InvertControls = false;
		}
	}
}

public partial class LevitationDebuff : Node2D
{
	private PlayerMovement _movement;
	private float _remaining;
	private Label _label;

	public void Initialize(PlayerMovement movement, float duration)
	{
		_movement = movement;
		_remaining = duration;
		_movement.GravityScale = -0.18f;
		// Gentle initial upward lift off the ground
		if (_movement.Velocity.Y > -45.0f)
		{
			_movement.Velocity = new Vector2(_movement.Velocity.X, -55.0f);
		}
	}

	public void Refresh(float duration)
	{
		_remaining = Mathf.Max(_remaining, duration);
	}

	public override void _Ready()
	{
		_label = new Label
		{
			Text = "LEVITATE!",
			Position = new Vector2(-28.0f, -32.0f),
			Size = new Vector2(56.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_label.AddThemeColorOverride("font_color", new Color(0.84f, 0.56f, 1.0f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.14f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		_label.AddThemeFontSizeOverride("font_size", 6);
		AddChild(_label);
	}

	public override void _ExitTree()
	{
		RestoreGravity();
	}

	public override void _Process(double delta)
	{
		_remaining -= (float)delta;
		if (_label != null)
		{
			float wave = 0.65f + 0.35f * Mathf.Sin(_remaining * 14.0f);
			_label.Modulate = new Color(1.0f, 1.0f, 1.0f, wave);
		}

		if (_remaining <= 0.0f || _movement == null || !GodotObject.IsInstanceValid(_movement))
		{
			RestoreGravity();
			QueueFree();
		}
	}

	private void RestoreGravity()
	{
		if (_movement != null && GodotObject.IsInstanceValid(_movement))
		{
			_movement.GravityScale = 1.0f;
		}
	}
}

public partial class LoopDamageDebuff : Node2D
{
	private PlayerHealth _health;
	private int _remainingTicks;
	private float _tickTimer;
	private Label _label;

	public void Initialize(PlayerHealth health, int ticks)
	{
		_health = health;
		_remainingTicks = ticks;
		_tickTimer = 1.45f;
	}

	public void Refresh(int ticks)
	{
		_remainingTicks = Mathf.Max(_remainingTicks, ticks);
	}

	public override void _Ready()
	{
		_label = new Label
		{
			Text = "LOOP!",
			Position = new Vector2(-18.0f, -30.0f),
			Size = new Vector2(36.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_label.AddThemeColorOverride("font_color", new Color(1.0f, 0.72f, 0.25f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.12f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		_label.AddThemeFontSizeOverride("font_size", 7);
		AddChild(_label);
	}

	public override void _Process(double delta)
	{
		if (_health == null || !GodotObject.IsInstanceValid(_health) || _health.IsDead || _remainingTicks <= 0)
		{
			QueueFree();
			return;
		}

		_tickTimer -= (float)delta;
		if (_label != null)
		{
			float pulse = 0.55f + 0.45f * Mathf.Sin(_tickTimer * 18.0f);
			_label.Modulate = new Color(1.0f, 1.0f, 1.0f, pulse);
		}

		if (_tickTimer <= 0.0f)
		{
			if (_health.IsInvincible)
			{
				_tickTimer = 0.15f;
				return;
			}

			_remainingTicks--;
			_health.TakeDamage(1, Vector2.Up);
			_tickTimer = 1.45f;
		}
	}
}

public partial class CodeSlowDebuff : Node2D
{
	private PlayerMovement _movement;
	private float _originalSpeed;
	private float _remaining;
	private Label _label;

	public void Initialize(PlayerMovement movement, float multiplier, float duration)
	{
		_movement = movement;
		_originalSpeed = movement.TargetSpeed;
		movement.TargetSpeed = _originalSpeed * multiplier;
		_remaining = duration;
	}

	public void Refresh(float duration)
	{
		_remaining = Mathf.Max(_remaining, duration);
	}

	public override void _Ready()
	{
		_label = new Label
		{
			Text = "SLOW!",
			Position = new Vector2(-18.0f, -30.0f),
			Size = new Vector2(36.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_label.AddThemeColorOverride("font_color", new Color(0.45f, 0.95f, 1.0f, 1.0f));
		_label.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.08f, 0.14f, 1.0f));
		_label.AddThemeConstantOverride("outline_size", 2);
		_label.AddThemeFontSizeOverride("font_size", 6);
		AddChild(_label);
	}

	public override void _ExitTree()
	{
		RestoreSpeed();
	}

	public override void _Process(double delta)
	{
		_remaining -= (float)delta;
		if (_remaining <= 0.0f)
		{
			RestoreSpeed();
			QueueFree();
		}
	}

	private void RestoreSpeed()
	{
		if (_movement != null && GodotObject.IsInstanceValid(_movement) && _originalSpeed > 0.0f)
		{
			_movement.TargetSpeed = _originalSpeed;
			_originalSpeed = 0.0f;
		}
	}
}
