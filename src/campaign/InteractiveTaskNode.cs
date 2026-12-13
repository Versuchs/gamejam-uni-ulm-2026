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
	/// <summary>
	/// Defines how the player interacts with an objective task node.
	/// </summary>
	public enum TaskMode
	{
		InteractTerminal = 0,
		ShootTarget = 1,
		CollectOrb = 2
	}

	/// <summary>
	/// Emitted when this task node is completed by the player.
	/// </summary>
	/// <param name="node">The task node instance that completed.</param>
	/// <param name="taskKey">The unique objective key assigned to this node.</param>
	[Signal]
	public delegate void TaskCompletedEventHandler(InteractiveTaskNode node, string taskKey);

	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const string DefaultHitEffectPath = "res://scenes/player/HitEffect.tscn";

	[Export] public TaskMode Mode { get; set; } = TaskMode.InteractTerminal;
	[Export] public string TaskKey { get; set; } = "task";
	[Export] public string PromptText { get; set; } = "[E] Hack";
	[Export] public string CompletedText { get; set; } = "HACKED!";
	[Export] public int TargetHp { get; set; } = 3;
	[Export] public float HackDuration { get; set; } = 0.85f;
	[Export] public float InteractRadius { get; set; } = 30.0f;

	public bool IsCompleted { get; private set; }
	public int CurrentHp { get; private set; }
	public System.Func<bool> CanActivateCheck { get; set; }
	public string LockedHintText { get; set; } = "LOCKED!";

	private Label _promptLabel;
	private PackedScene _hitEffectScene;
	private float _time;
	private float _hackProgress;
	private bool _isAutoHacking;
	private bool _minigameOpen;
	private float _reopenCooldown;
	private float _hitFlashTimer;
	private float _lockedShakeTimer;
	private Vector2 _basePosition;
	private bool _playerNearby;
	private bool _keepAliveAfterComplete;

	/// <summary>
	/// Configures the task interaction mode, labels, durability, and completion lifecycle.
	/// </summary>
	/// <param name="mode">Interaction mode for this task node.</param>
	/// <param name="taskKey">Unique key identifying this objective.</param>
	/// <param name="promptText">Prompt label shown before completion.</param>
	/// <param name="completedText">Label shown after completion.</param>
	/// <param name="hp">Hit points required to destroy a shoot target.</param>
	/// <param name="hackDuration">Duration threshold influencing terminal sequence length.</param>
	/// <param name="keepAliveAfterComplete">Whether to keep the node visible instead of freeing it on completion.</param>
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

	/// <summary>
	/// Sets up collision layers, hit shape, and the floating prompt label.
	/// </summary>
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

	/// <summary>
	/// Applies projectile damage to a shoot-target task node using a default hit direction.
	/// </summary>
	/// <param name="amount">Damage amount to apply.</param>
	public void TakeDamage(int amount)
	{
		TakeDamage(amount, Vector2.Up);
	}

	/// <summary>
	/// Applies directional damage to a shoot-target task node and completes it when HP reaches zero.
	/// </summary>
	/// <param name="amount">Damage amount to apply.</param>
	/// <param name="hitDirection">Direction vector of the incoming hit.</param>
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

	/// <summary>
	/// Updates timers, player proximity checks, mode-specific interactions, and redraws.
	/// </summary>
	/// <param name="delta">Elapsed physics frame time in seconds.</param>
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

	/// <summary>
	/// Handles terminal prompt state and launches the hacking minigame when activated.
	/// </summary>
	/// <param name="dt">Elapsed physics delta time in seconds.</param>
	private void UpdateTerminal(float dt)
	{
		if (_reopenCooldown > 0.0f)
		{
			_reopenCooldown = Mathf.Max(0.0f, _reopenCooldown - dt);
		}

		bool isAllowed = CanActivateCheck == null || CanActivateCheck();
		bool keyPressed = Input.IsPhysicalKeyPressed(Key.E) || Input.IsPhysicalKeyPressed(Key.F);
		if (_playerNearby && keyPressed && !_minigameOpen && !TerminalHackMinigame.IsActive && _reopenCooldown <= 0.0f)
		{
			if (isAllowed)
			{
				LaunchHackMinigame();
				return;
			}
			else
			{
				_lockedShakeTimer = 0.65f;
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

	/// <summary>
	/// Spawns and wires the terminal hacking minigame overlay for this node.
	/// </summary>
	private void LaunchHackMinigame()
	{
		_minigameOpen = true;
		var minigame = new TerminalHackMinigame();
		int seqLen = HackDuration >= 1.05f ? 6 : 5;
		minigame.Configure(PromptText, seqLen);
		minigame.HackSucceeded += () =>
		{
			_minigameOpen = false;
			_hackProgress = 1.0f;
			CompleteTask();
		};
		minigame.HackCancelled += () =>
		{
			_minigameOpen = false;
			_reopenCooldown = 0.35f;
		};
		GetTree().Root.AddChild(minigame);
	}

	/// <summary>
	/// Animates floating orb bobbing, magnetizes it toward a nearby player, and collects it on contact.
	/// </summary>
	/// <param name="dt">Elapsed physics delta time in seconds.</param>
	/// <param name="player">Active player node reference.</param>
	/// <param name="dist">Current distance from the orb to the player.</param>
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

	/// <summary>
	/// Marks the task complete, spawns a burst effect, emits the completion signal, and optionally frees the node.
	/// </summary>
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

	/// <summary>
	/// Spawns a tinted hit-effect burst above the task node.
	/// </summary>
	/// <param name="tint">Color modulation applied to the effect.</param>
	/// <param name="scale">Scale factor passed to the burst effect.</param>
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

	/// <summary>
	/// Finds the active living player node in the scene tree.
	/// </summary>
	/// <returns>The active player node, or null if missing or dead.</returns>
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

	/// <summary>
	/// Renders the pixel-art visual representation matching the current task mode.
	/// </summary>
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

	/// <summary>
	/// Draws the pixel-art interactive terminal monitor and animated screen bars.
	/// </summary>
	private void DrawTerminal()
	{
		float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 6.0f);
		Color screenCol = IsCompleted
			? new Color(0.28f, 0.96f, 0.62f, 1.0f)
			: (_minigameOpen ? new Color(0.45f, 0.96f, 1.0f, 1.0f) : new Color(1.0f, 0.52f, 0.16f, 1.0f));

		PixelArtDraw.PixelCircle(this, new Vector2(0.0f, -12.0f), 14.0f + pulse * 2.0f, new Color(screenCol.R, screenCol.G, screenCol.B, 0.16f), 2.0f);

		DrawRect(new Rect2(-4.0f, -6.0f, 8.0f, 6.0f), new Color(0.18f, 0.20f, 0.28f, 1.0f));
		PixelArtDraw.PixelBox(this, new Rect2(-10.0f, -20.0f, 20.0f, 16.0f), new Color(0.12f, 0.14f, 0.22f, 1.0f), new Color(0.45f, 0.52f, 0.68f, 1.0f), 2.0f);

		DrawRect(new Rect2(-6.0f, -18.0f, 12.0f, 8.0f), new Color(screenCol.R * 0.28f, screenCol.G * 0.28f, screenCol.B * 0.35f, 1.0f));
		DrawRect(new Rect2(-4.0f, -16.0f, 8.0f, 2.0f), screenCol, true);
		DrawRect(new Rect2(-4.0f, -12.0f, IsCompleted ? 8.0f : (4.0f + Mathf.Floor(pulse * 2.0f) * 2.0f), 2.0f), screenCol, true);
		DrawRect(new Rect2(4.0f, -8.0f, 2.0f, 2.0f), screenCol, true);
	}

	/// <summary>
	/// Draws the bobbing pixel-art shoot-target diamond crystal.
	/// </summary>
	private void DrawCrystal()
	{
		float bob = Mathf.Floor(Mathf.Sin(_time * 4.5f) * 2.0f);
		Vector2 c = PixelArtDraw.Snap(new Vector2(0.0f, -12.0f + bob), 2.0f);
		bool flash = _hitFlashTimer > 0.0f;

		Color outer = flash ? Colors.White : new Color(1.0f, 0.34f, 0.52f, 0.95f);
		Color inner = flash ? Colors.White : new Color(1.0f, 0.78f, 0.42f, 1.0f);

		PixelArtDraw.PixelCircle(this, c, 12.0f, new Color(1.0f, 0.32f, 0.55f, 0.22f), 2.0f);
		PixelArtDraw.PixelRing(this, c, 12.0f, new Color(1.0f, 0.58f, 0.72f, 0.58f), 2.0f);

		// Crisp stepped pixel-art diamond crystal!
		DrawRect(new Rect2(c.X - 2.0f, c.Y - 8.0f, 4.0f, 16.0f), outer, true);
		DrawRect(new Rect2(c.X - 4.0f, c.Y - 6.0f, 8.0f, 12.0f), outer, true);
		DrawRect(new Rect2(c.X - 6.0f, c.Y - 2.0f, 12.0f, 4.0f), outer, true);
		DrawRect(new Rect2(c.X - 2.0f, c.Y - 4.0f, 4.0f, 8.0f), inner, true);
		DrawRect(new Rect2(c.X - 4.0f, c.Y - 2.0f, 8.0f, 4.0f), inner, true);
		DrawRect(new Rect2(c.X - 2.0f, c.Y - 2.0f, 2.0f, 2.0f), Colors.White, true);
	}

	/// <summary>
	/// Draws the pulsing pixel-art collectible bug-shard orb.
	/// </summary>
	private void DrawShardOrb()
	{
		float pulse = 0.85f + 0.18f * Mathf.Sin(_time * 7.5f);
		Vector2 c = new Vector2(0.0f, -6.0f);

		PixelArtDraw.PixelCircle(this, c, 10.0f * pulse, new Color(0.72f, 0.36f, 1.0f, 0.26f), 2.0f);
		PixelArtDraw.PixelArc(this, c, 8.0f * pulse, _time * 2.0f, _time * 2.0f + Mathf.Pi * 1.4f, new Color(0.48f, 0.95f, 1.0f, 0.88f), 2.0f);
		PixelArtDraw.PixelCrossSpark(this, c, 3, new Color(0.85f, 0.48f, 1.0f, 1.0f), Colors.White, 2.0f);
	}
}
