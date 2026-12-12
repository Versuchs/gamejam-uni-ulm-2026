using Godot;

/// <summary>
/// Interactive objective node used across the 5-level campaign.
/// Supports three tactile interaction modes:
/// - InteractTerminal: Stand close and press/hold [E] to hack/override.
/// - ShootTarget: Shoot with arrow keys (implements IDamageable) to shatter/overheat.
/// - CollectOrb: Walk/jump into the floating Bug-Shard to collect it.
/// </summary>
public partial class InteractiveTaskNode : StaticBody2D, IDamageable
{
	public enum TaskMode
	{
		InteractTerminal = 0,
		ShootTarget = 1,
		CollectOrb = 2
	}

	[Signal]
	public delegate void TaskCompletedEventHandler(InteractiveTaskNode node, string taskKey);

	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const string DefaultHitEffectPath = "res://scenes/player/HitEffect.tscn";

	[Export] public TaskMode Mode { get; set; } = TaskMode.InteractTerminal;
	[Export] public string TaskKey { get; set; } = "task";
	[Export] public string PromptText { get; set; } = "[E] Hacken";
	[Export] public string CompletedText { get; set; } = "GEHACKT!";
	[Export] public int TargetHp { get; set; } = 3;
	[Export] public float HackDuration { get; set; } = 0.85f;
	[Export] public float InteractRadius { get; set; } = 30.0f;

	public bool IsCompleted { get; private set; }
	public int CurrentHp { get; private set; }
	public System.Func<bool> CanActivateCheck { get; set; }
	public string LockedHintText { get; set; } = "GESPERRT!";

	private Label _promptLabel;
	private PackedScene _hitEffectScene;
	private float _time;
	private float _hackProgress;
	private bool _isAutoHacking;
	private float _hitFlashTimer;
	private float _lockedShakeTimer;
	private Vector2 _basePosition;
	private bool _playerNearby;
	private bool _keepAliveAfterComplete;

	public void Configure(
		TaskMode mode,
		string taskKey,
		string promptText,
		string completedText,
		int hp = 3,
		float hackDuration = 0.85f,
		bool keepAliveAfterComplete = false)
	{
		Mode = mode;
		TaskKey = taskKey;
		PromptText = promptText;
		CompletedText = completedText;
		TargetHp = hp;
		HackDuration = hackDuration;
		_keepAliveAfterComplete = keepAliveAfterComplete;
	}

	/// <summary>
	/// Resets this node back to incomplete (used by Timed Relay Chains when time runs out!).
	/// </summary>
	public void ResetTask()
	{
		IsCompleted = false;
		CurrentHp = Mathf.Max(1, TargetHp);
		_hackProgress = 0.0f;
		_isAutoHacking = false;
		Modulate = Colors.White;
		Visible = true;
		if (Mode == TaskMode.ShootTarget)
		{
			SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 4u);
		}
		if (_promptLabel != null)
		{
			_promptLabel.Text = PromptText;
			_promptLabel.Visible = true;
			_promptLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.94f, 0.62f, 1.0f));
		}
		QueueRedraw();
	}

	public override void _Ready()
	{
		AddToGroup("interactive_task");
		// Layer 3 (bit 4): Player does NOT physically collide with tasks,
		// while Player Projectiles (collision_mask = 5 -> Layer 1 + Layer 3) DO hit ShootTargets!
		CollisionLayer = Mode == TaskMode.ShootTarget ? 4u : 0u;
		CollisionMask = 0u;

		CurrentHp = Mathf.Max(1, TargetHp);
		_basePosition = GlobalPosition;
		_hitEffectScene = GD.Load<PackedScene>(DefaultHitEffectPath);

		if (Mode == TaskMode.ShootTarget)
		{
			var shape = new CollisionShape2D
			{
				Position = new Vector2(0.0f, -10.0f),
				Shape = new CircleShape2D { Radius = 11.0f }
			};
			AddChild(shape);
		}

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_promptLabel = new Label
		{
			Position = new Vector2(-56.0f, Mode == TaskMode.CollectOrb ? -26.0f : -34.0f),
			Size = new Vector2(112.0f, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = PromptText
		};
		if (font != null)
		{
			_promptLabel.AddThemeFontOverride("font", font);
		}
		_promptLabel.AddThemeFontSizeOverride("font_size", 6);
		_promptLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.94f, 0.62f, 1.0f));
		_promptLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.04f, 0.10f, 1.0f));
		_promptLabel.AddThemeConstantOverride("outline_size", 3);
		AddChild(_promptLabel);
	}

	public void TakeDamage(int amount)
	{
		TakeDamage(amount, Vector2.Up);
	}

	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (IsCompleted || Mode != TaskMode.ShootTarget || amount <= 0)
		{
			return;
		}

		if (CanActivateCheck != null && !CanActivateCheck())
		{
			_lockedShakeTimer = 0.45f;
			return;
		}

		CurrentHp = Mathf.Max(0, CurrentHp - amount);
		_hitFlashTimer = 0.16f;
		SpawnBurst(new Color(0.75f, 0.42f, 1.0f, 1.0f), 0.95f);

		if (CurrentHp <= 0)
		{
			CompleteTask();
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		if (_hitFlashTimer > 0.0f)
		{
			_hitFlashTimer = Mathf.Max(0.0f, _hitFlashTimer - dt);
		}
		if (_lockedShakeTimer > 0.0f)
		{
			_lockedShakeTimer = Mathf.Max(0.0f, _lockedShakeTimer - dt);
		}

		if (IsCompleted)
		{
			QueueRedraw();
			return;
		}

		Node2D player = GetActivePlayer();
		if (player == null)
		{
			_playerNearby = false;
			QueueRedraw();
			return;
		}

		float dist = GlobalPosition.DistanceTo(player.GlobalPosition);
		_playerNearby = dist <= InteractRadius;

		switch (Mode)
		{
			case TaskMode.InteractTerminal:
				UpdateTerminal(dt);
				break;

			case TaskMode.ShootTarget:
				if (_promptLabel != null)
				{
					_promptLabel.Visible = dist <= 135.0f;
					_promptLabel.Text = $"{PromptText} ({CurrentHp}/{TargetHp})";
				}
				break;

			case TaskMode.CollectOrb:
				UpdateCollectOrb(dt, player, dist);
				break;
		}

		QueueRedraw();
	}

	private void UpdateTerminal(float dt)
	{
		bool isAllowed = CanActivateCheck == null || CanActivateCheck();
		bool keyPressed = Input.IsPhysicalKeyPressed(Key.E) || Input.IsPhysicalKeyPressed(Key.F);
		if (_playerNearby && keyPressed)
		{
			if (isAllowed)
			{
				_isAutoHacking = true;
			}
			else
			{
				_lockedShakeTimer = 0.65f;
			}
		}

		if (_isAutoHacking)
		{
			if (!_playerNearby || !isAllowed)
			{
				_isAutoHacking = false;
			}
			else
			{
				_hackProgress += dt / Mathf.Max(0.15f, HackDuration);
				if (_hackProgress >= 1.0f)
				{
					_hackProgress = 1.0f;
					CompleteTask();
					return;
				}
			}
		}

		if (_promptLabel != null)
		{
			_promptLabel.Visible = true;
			if (_lockedShakeTimer > 0.0f)
			{
				_promptLabel.Text = LockedHintText;
				_promptLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.36f, 0.42f, 1.0f));
			}
			else if (_isAutoHacking)
			{
				int pct = Mathf.RoundToInt(_hackProgress * 100.0f);
				_promptLabel.Text = $"HACKE... {pct}%";
				_promptLabel.AddThemeColorOverride("font_color", new Color(0.45f, 1.0f, 0.72f, 1.0f));
			}
			else if (!isAllowed)
			{
				_promptLabel.Text = LockedHintText;
				_promptLabel.AddThemeColorOverride("font_color", new Color(0.86f, 0.48f, 0.52f, 0.85f));
			}
			else if (_playerNearby)
			{
				_promptLabel.Text = PromptText;
				_promptLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.96f, 0.45f, 1.0f));
			}
			else
			{
				_promptLabel.Text = PromptText;
				_promptLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.86f, 0.96f, 0.85f));
			}
		}
	}

	private void UpdateCollectOrb(float dt, Node2D player, float dist)
	{
		if (dist < 44.0f)
		{
			GlobalPosition = GlobalPosition.MoveToward(player.GlobalPosition + new Vector2(0.0f, -4.0f), 150.0f * dt);
		}
		else
		{
			GlobalPosition = _basePosition + new Vector2(0.0f, Mathf.Sin(_time * 3.8f) * 3.5f);
		}

		if (dist <= 18.0f)
		{
			CompleteTask();
			return;
		}

		if (_promptLabel != null)
		{
			_promptLabel.Visible = dist <= 95.0f;
		}
	}

	private void CompleteTask()
	{
		if (IsCompleted)
		{
			return;
		}

		IsCompleted = true;
		SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 0u);
		SpawnBurst(new Color(0.45f, 1.0f, 0.72f, 1.0f), 1.45f);

		if (_promptLabel != null)
		{
			_promptLabel.Text = CompletedText;
			_promptLabel.Visible = Mode == TaskMode.InteractTerminal || _keepAliveAfterComplete;
			_promptLabel.AddThemeColorOverride("font_color", new Color(0.45f, 1.0f, 0.68f, 1.0f));
		}

		EmitSignal(SignalName.TaskCompleted, this, TaskKey);

		if (!_keepAliveAfterComplete && (Mode == TaskMode.CollectOrb || Mode == TaskMode.ShootTarget))
		{
			// Brief celebration vanish for crystals & shards
			var tween = CreateTween();
			tween.TweenProperty(this, "modulate:a", 0.0f, 0.25f);
			tween.TweenCallback(Callable.From(QueueFree));
		}
	}

	private void SpawnBurst(Color tint, float scale)
	{
		if (_hitEffectScene == null)
		{
			return;
		}

		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		var fx = _hitEffectScene.Instantiate<HitEffect>();
		fx.Initialize(Vector2.Up, scale);
		fx.Modulate = tint;
		parent.AddChild(fx);
		fx.GlobalPosition = GlobalPosition + new Vector2(0.0f, -10.0f);
	}

	private Node2D GetActivePlayer()
	{
		Node2D player = GetTree()?.GetFirstNodeInGroup("player") as Node2D;
		if (player == null)
		{
			return null;
		}
		PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		return (health != null && health.IsDead) ? null : player;
	}

	public override void _Draw()
	{
		switch (Mode)
		{
			case TaskMode.InteractTerminal:
				DrawTerminal();
				break;
			case TaskMode.ShootTarget:
				DrawCrystal();
				break;
			case TaskMode.CollectOrb:
				DrawShardOrb();
				break;
		}
	}

	private void DrawTerminal()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 6.0f);
		Color screenCol = IsCompleted
			? new Color(0.28f, 0.96f, 0.62f, 1.0f)
			: (_isAutoHacking ? new Color(0.76f, 0.42f, 1.0f, 1.0f) : new Color(1.0f, 0.52f, 0.16f, 1.0f));

		// Ambient beacon glow
		DrawCircle(new Vector2(0.0f, -12.0f), 15.0f + pulse * 3.0f, new Color(screenCol.R, screenCol.G, screenCol.B, 0.16f));

		// Console stand + frame
		DrawRect(new Rect2(-4.0f, -6.0f, 8.0f, 6.0f), new Color(0.18f, 0.20f, 0.28f, 1.0f));
		DrawRect(new Rect2(-9.0f, -20.0f, 18.0f, 15.0f), new Color(0.12f, 0.14f, 0.22f, 1.0f));
		DrawRect(new Rect2(-9.0f, -20.0f, 18.0f, 15.0f), new Color(0.45f, 0.52f, 0.68f, 1.0f), false, 1.2f);

		// Glowing screen
		DrawRect(new Rect2(-7.0f, -18.0f, 14.0f, 9.0f), new Color(screenCol.R * 0.28f, screenCol.G * 0.28f, screenCol.B * 0.35f, 1.0f));
		DrawLine(new Vector2(-5.0f, -15.0f), new Vector2(4.0f, -15.0f), screenCol, 1.4f);
		DrawLine(new Vector2(-5.0f, -12.0f), new Vector2(IsCompleted ? 5.0f : (1.0f + pulse * 3.0f), -12.0f), screenCol, 1.2f);

		// Status LED
		DrawCircle(new Vector2(5.5f, -7.2f), 1.4f, screenCol);

		// Upload progress bar while hacking
		if (!IsCompleted && _hackProgress > 0.01f)
		{
			DrawRect(new Rect2(-10.0f, -25.0f, 20.0f, 3.0f), new Color(0.08f, 0.08f, 0.14f, 0.95f));
			DrawRect(new Rect2(-10.0f, -25.0f, 20.0f * _hackProgress, 3.0f), new Color(0.45f, 1.0f, 0.72f, 1.0f));
		}
	}

	private void DrawCrystal()
	{
		float bob = Mathf.Sin(_time * 4.5f) * 2.0f;
		Vector2 c = new Vector2(0.0f, -11.0f + bob);
		bool flash = _hitFlashTimer > 0.0f;

		Color outer = flash ? Colors.White : new Color(1.0f, 0.34f, 0.52f, 0.95f);
		Color inner = flash ? Colors.White : new Color(1.0f, 0.78f, 0.42f, 1.0f);

		// Pulsing aura + target ring
		DrawCircle(c, 13.0f + Mathf.Sin(_time * 7.0f) * 2.0f, new Color(1.0f, 0.32f, 0.55f, 0.22f));
		DrawArc(c, 12.0f, 0.0f, Mathf.Tau, 18, new Color(1.0f, 0.58f, 0.72f, 0.55f), 1.0f);

		// Diamond crystal polygon
		Vector2[] pts =
		{
			c + new Vector2(0.0f, -10.0f),
			c + new Vector2(7.0f, 0.0f),
			c + new Vector2(0.0f, 10.0f),
			c + new Vector2(-7.0f, 0.0f)
		};
		DrawColoredPolygon(pts, outer);

		Vector2[] core =
		{
			c + new Vector2(0.0f, -5.5f),
			c + new Vector2(3.5f, 0.0f),
			c + new Vector2(0.0f, 5.5f),
			c + new Vector2(-3.5f, 0.0f)
		};
		DrawColoredPolygon(core, inner);
	}

	private void DrawShardOrb()
	{
		float pulse = 0.85f + 0.20f * Mathf.Sin(_time * 7.5f);
		Vector2 c = new Vector2(0.0f, -6.0f);

		DrawCircle(c, 11.0f * pulse, new Color(0.72f, 0.36f, 1.0f, 0.26f));
		DrawArc(c, 8.5f * pulse, _time * 2.0f, _time * 2.0f + Mathf.Pi * 1.4f, 16, new Color(0.48f, 0.95f, 1.0f, 0.85f), 1.4f);

		Vector2[] star =
		{
			c + new Vector2(0.0f, -6.5f),
			c + new Vector2(5.0f, 0.0f),
			c + new Vector2(0.0f, 6.5f),
			c + new Vector2(-5.0f, 0.0f)
		};
		DrawColoredPolygon(star, new Color(0.85f, 0.48f, 1.0f, 1.0f));
		DrawCircle(c, 2.4f, Colors.White);
	}
}
