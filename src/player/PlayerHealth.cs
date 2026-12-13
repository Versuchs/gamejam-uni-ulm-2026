using Godot;
using System.Collections.Generic;

public partial class PlayerHealth : Node2D, IDamageable
{
	[Signal]
	public delegate void HealthChangedEventHandler(int currentHearts, int maxHearts);

	[Signal]
	public delegate void DamagedEventHandler(int amount, int currentHearts, int maxHearts, Vector2 knockbackDirection);

	[Signal]
	public delegate void HealedEventHandler(int amount, int currentHearts, int maxHearts);

	[Signal]
	public delegate void HealProgressChangedEventHandler(float progress);

	[Signal]
	public delegate void LightStateChangedEventHandler(bool inLight);

	[Signal]
	public delegate void PlayerDiedEventHandler();

	[Signal]
	public delegate void PlayerRespawnedEventHandler(Vector2 spawnPosition);

	[ExportGroup("Health")]
	[Export] public int MaxHearts { get; set; } = 5;
	[Export] public float InvincibilityDuration { get; set; } = 1.2f;
	[Export] public float SpawnGraceDuration { get; set; } = 0.6f;

	[ExportGroup("Knockback")]
	[Export] public float KnockbackHorizontal { get; set; } = 175.0f;
	[Export] public float KnockbackVertical { get; set; } = -170.0f;
	[Export] public float KnockbackControlLock { get; set; } = 0.18f;

	[ExportGroup("Light Healing")]
	[Export] public float HealDurationPerHeart { get; set; } = 2.0f;

	[ExportGroup("Death & Respawn")]
	[Export] public float DeathAnimationDuration { get; set; } = 0.9f;
	[Export] public float FallDeathY { get; set; } = 360.0f;

	[ExportGroup("References")]
	[Export] public NodePath PlayerSpritePath { get; set; } = "../Animation";
	[Export] public NodePath PlayerCombatPath { get; set; } = "../PlayerCombat";

	public int CurrentHearts { get; private set; }
	public bool IsInvincible => _invincibilityRemaining > 0.0f;
	public bool IsDead { get; private set; }
	public bool IsInLight => _activeLightSources.Count > 0;
	public float HealProgress { get; private set; }
	public Vector2 SpawnPosition => _spawnPosition;

	private PlayerMovement _playerMovement;
	private CharacterBody2D _playerBody;
	private AnimatedSprite2D _playerSprite;
	private PlayerCombat _playerCombat;
	private Sprite2D _healingAura;
	private CpuParticles2D _healingParticles;
	private CpuParticles2D _deathParticles;

	private readonly Dictionary<Node, float> _activeLightSources = new();
	private readonly List<TileMapLayer> _waterLayers = new();
	private Vector2 _spawnPosition;
	private Vector2 _spriteBasePosition;

	private float _invincibilityRemaining;
	private float _glitchRemaining;
	private float _invincibilityElapsed;
	private float _healTimer;
	private float _healPulseTime;
	private float _healFlashRemaining;
	private float _deathElapsed;
	private bool _deathBurstTriggered;
	private float _deathSpinDirection = 1.0f;

	public override void _Ready()
	{
		AddToGroup("player_health");

		_playerBody = GetParentOrNull<CharacterBody2D>();
		_playerMovement = _playerBody as PlayerMovement;
		if (_playerBody != null && !_playerBody.IsInGroup("player"))
		{
			_playerBody.AddToGroup("player");
		}

		_playerSprite = GetNodeOrNull<AnimatedSprite2D>(PlayerSpritePath);
		_playerCombat = GetNodeOrNull<PlayerCombat>(PlayerCombatPath);
		_healingAura = GetNodeOrNull<Sprite2D>("HealingAura");
		_healingParticles = GetNodeOrNull<CpuParticles2D>("HealingParticles");
		_deathParticles = GetNodeOrNull<CpuParticles2D>("DeathParticles");

		if (_playerSprite != null)
		{
			_spriteBasePosition = _playerSprite.Position;
		}

		if (_healingAura != null)
		{
			_healingAura.Visible = false;
		}

		if (_healingParticles != null)
		{
			_healingParticles.Emitting = false;
		}

		MaxHearts = Mathf.Max(1, MaxHearts);
		CurrentHearts = MaxHearts;
		_spawnPosition = ResolveInitialSpawnPosition();
		CallDeferred(nameof(CacheWaterLayers));

		EmitSignal(SignalName.HealthChanged, CurrentHearts, MaxHearts);
		EmitSignal(SignalName.HealProgressChanged, 0.0f);
	}

	private void CacheWaterLayers()
	{
		_waterLayers.Clear();
		Node root = GetTree()?.CurrentScene ?? _playerBody?.GetParent();
		if (root == null)
		{
			return;
		}

		CollectWaterLayersRecursive(root);
	}

	private void CollectWaterLayersRecursive(Node node)
	{
		if (node is TileMapLayer layer && layer.Name.ToString().Contains("water", System.StringComparison.OrdinalIgnoreCase))
		{
			_waterLayers.Add(layer);
		}

		foreach (Node child in node.GetChildren())
		{
			CollectWaterLayersRecursive(child);
		}
	}

	private bool IsTouchingWater()
	{
		if (_playerBody == null || _waterLayers.Count == 0)
		{
			return false;
		}

		// Probe feet & torso points inside the player's collision box (size 8x28 centered at y=+2)
		Vector2[] probes =
		{
			_playerBody.GlobalPosition + new Vector2(0.0f, 12.0f),
			_playerBody.GlobalPosition + new Vector2(0.0f, 4.0f)
		};

		foreach (TileMapLayer water in _waterLayers)
		{
			if (!GodotObject.IsInstanceValid(water) || !water.Visible)
			{
				continue;
			}

			foreach (Vector2 worldPt in probes)
			{
				Vector2I cell = water.LocalToMap(water.ToLocal(worldPt));
				if (water.GetCellSourceId(cell) != -1)
				{
					return true;
				}
			}
		}

		return false;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (IsDead)
		{
			return;
		}

		// Lethal water hazard check across any WaterLayer TileMapLayer in the level!
		if (IsTouchingWater())
		{
			Kill();
			return;
		}

		// Optional pitfall / out-of-bounds death check
		if (FallDeathY > 0.0f && _playerBody != null && _playerBody.GlobalPosition.Y > FallDeathY)
		{
			Kill();
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (IsDead)
		{
			UpdateDeathAnimation(dt);
			return;
		}

		UpdateInvincibilityVisuals(dt);
		UpdateLightHealing(dt);
	}

	public void SetSpawnPoint(Vector2 position)
	{
		_spawnPosition = position;
	}

	public void TakeDamage(int amount)
	{
		TakeDamage(amount, Vector2.Zero, false);
	}

	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		TakeDamage(amount, hitDirection, false);
	}

	public void TakeDamage(int amount, Vector2 hitDirection, bool bypassInvincibility)
	{
		if (IsDead || amount <= 0)
		{
			return;
		}

		if (IsInvincible && !bypassInvincibility)
		{
			return;
		}

		CurrentHearts = Mathf.Max(0, CurrentHearts - amount);
		ResetHealProgress();

		Vector2 knockbackDir = ResolveKnockbackDirection(hitDirection);
		EmitSignal(SignalName.HealthChanged, CurrentHearts, MaxHearts);
		EmitSignal(SignalName.Damaged, amount, CurrentHearts, MaxHearts, knockbackDir);

		if (CurrentHearts <= 0)
		{
			ClearAllStatusEffects();
			StartDeathSequence(knockbackDir);
			return;
		}

		Sfx.PlayerHit.Play(this);
		ApplyKnockback(knockbackDir);
		StartInvincibility(InvincibilityDuration, triggerGlitch: true);
	}

	public void Heal(int amount)
	{
		if (IsDead || amount <= 0 || CurrentHearts >= MaxHearts)
		{
			return;
		}

		int previous = CurrentHearts;
		CurrentHearts = Mathf.Min(MaxHearts, CurrentHearts + amount);
		int restored = CurrentHearts - previous;

		if (restored > 0)
		{
			Sfx.Heal.Play(this);
			_healFlashRemaining = 0.28f;
			EmitSignal(SignalName.HealthChanged, CurrentHearts, MaxHearts);
			EmitSignal(SignalName.Healed, restored, CurrentHearts, MaxHearts);
		}
	}

	public void Kill()
	{
		if (IsDead)
		{
			return;
		}

		ClearAllStatusEffects();
		CurrentHearts = 0;
		ResetHealProgress();
		EmitSignal(SignalName.HealthChanged, CurrentHearts, MaxHearts);
		StartDeathSequence(Vector2.Up);
	}

	public void EnterLightSource(Node source, float healDurationOverride = -1.0f)
	{
		if (source == null)
		{
			return;
		}

		bool wasInLight = IsInLight;
		float duration = healDurationOverride > 0.0f ? healDurationOverride : HealDurationPerHeart;
		_activeLightSources[source] = duration;

		if (!wasInLight)
		{
			EmitSignal(SignalName.LightStateChanged, true);
		}
	}

	public void ExitLightSource(Node source)
	{
		if (source == null)
		{
			return;
		}

		bool wasInLight = IsInLight;
		_activeLightSources.Remove(source);

		if (wasInLight && !IsInLight)
		{
			ResetHealProgress();
			EmitSignal(SignalName.LightStateChanged, false);
		}
	}

	public void ClearAllStatusEffects()
	{
		if (_playerBody != null)
		{
			foreach (Node child in _playerBody.GetChildren())
			{
				if (child is LevitationDebuff || child is InvertControlsDebuff || child is CodeSlowDebuff || child is LoopDamageDebuff)
				{
					_playerBody.RemoveChild(child);
					child.QueueFree();
				}
			}
		}

		if (_playerMovement != null)
		{
			_playerMovement.GravityScale = 1.0f;
			_playerMovement.InvertControls = false;
		}
	}

	public void Respawn()
	{
		ClearAllStatusEffects();
		IsDead = false;
		_deathElapsed = 0.0f;
		_deathBurstTriggered = false;
		_activeLightSources.Clear();
		ResetHealProgress();

		CurrentHearts = MaxHearts;

		if (_playerBody != null)
		{
			_playerBody.GlobalPosition = _spawnPosition;
			_playerBody.Velocity = Vector2.Zero;
		}

		ResetSpriteVisuals();

		if (_playerMovement != null)
		{
			_playerMovement.InputEnabled = true;
		}

		if (_playerCombat != null)
		{
			_playerCombat.CombatEnabled = true;
		}

		StartInvincibility(SpawnGraceDuration, triggerGlitch: false);

		EmitSignal(SignalName.HealthChanged, CurrentHearts, MaxHearts);
		EmitSignal(SignalName.LightStateChanged, false);
		EmitSignal(SignalName.PlayerRespawned, _spawnPosition);
	}

	private Vector2 ResolveInitialSpawnPosition()
	{
		SceneTree tree = GetTree();
		if (tree != null)
		{
			Node spawnMarker = tree.GetFirstNodeInGroup("spawn_point");
			if (spawnMarker is Node2D marker2D)
			{
				return marker2D.GlobalPosition;
			}

			Node currentScene = tree.CurrentScene;
			Node namedMarker = currentScene?.FindChild("SpawnPoint", true, false);
			if (namedMarker is Node2D named2D)
			{
				return named2D.GlobalPosition;
			}
		}

		return _playerBody != null ? _playerBody.GlobalPosition : GlobalPosition;
	}

	private Vector2 ResolveKnockbackDirection(Vector2 hitDirection)
	{
		float horizontalDir;
		if (!Mathf.IsZeroApprox(hitDirection.X))
		{
			horizontalDir = Mathf.Sign(hitDirection.X);
		}
		else if (_playerSprite != null)
		{
			// Push backward opposite facing direction when no horizontal hit direction was provided
			horizontalDir = _playerSprite.FlipH ? 1.0f : -1.0f;
		}
		else
		{
			horizontalDir = -1.0f;
		}

		return new Vector2(horizontalDir, -1.0f).Normalized();
	}

	private void ApplyKnockback(Vector2 knockbackDir)
	{
		Vector2 impulse = new Vector2(
			Mathf.Sign(knockbackDir.X) * KnockbackHorizontal,
			KnockbackVertical
		);

		if (_playerMovement != null)
		{
			_playerMovement.ApplyKnockback(impulse, KnockbackControlLock);
		}
		else if (_playerBody != null)
		{
			_playerBody.Velocity = impulse;
		}
	}

	private void StartInvincibility(float duration, bool triggerGlitch)
	{
		_invincibilityRemaining = Mathf.Max(0.0f, duration);
		_invincibilityElapsed = 0.0f;
		_glitchRemaining = triggerGlitch ? Mathf.Min(0.35f, duration) : 0.0f;
	}

	private void UpdateInvincibilityVisuals(float dt)
	{
		if (_playerSprite == null)
		{
			return;
		}

		if (_invincibilityRemaining <= 0.0f)
		{
			if (_healFlashRemaining > 0.0f)
			{
				_healFlashRemaining = Mathf.Max(0.0f, _healFlashRemaining - dt);
				float flashT = _healFlashRemaining / 0.28f;
				_playerSprite.Modulate = Colors.White.Lerp(new Color(1.0f, 0.94f, 0.58f, 1.0f), flashT * 0.7f);
			}
			else if (_playerSprite.Modulate != Colors.White)
			{
				_playerSprite.Modulate = Colors.White;
			}

			if (_playerSprite.Offset != Vector2.Zero)
			{
				_playerSprite.Offset = Vector2.Zero;
			}
			return;
		}

		_invincibilityRemaining = Mathf.Max(0.0f, _invincibilityRemaining - dt);
		_invincibilityElapsed += dt;

		if (_invincibilityRemaining <= 0.0f)
		{
			_playerSprite.Modulate = Colors.White;
			_playerSprite.Offset = Vector2.Zero;
			return;
		}

		// Blinking alpha oscillation
		float blinkWave = Mathf.Sin(_invincibilityElapsed * 42.0f);
		float alpha = blinkWave >= 0.0f ? 1.0f : 0.28f;

		if (_glitchRemaining > 0.0f)
		{
			_glitchRemaining = Mathf.Max(0.0f, _glitchRemaining - dt);
			int phase = (int)(_invincibilityElapsed * 32.0f) % 3;
			Color glitchColor = phase switch
			{
				0 => new Color(1.0f, 0.35f, 0.45f, alpha), // crimson flash
				1 => new Color(0.55f, 0.95f, 1.0f, alpha), // cyan bug-glitch flash
				_ => new Color(1.0f, 0.55f, 1.0f, alpha)   // magenta glitch flash
			};
			_playerSprite.Modulate = glitchColor;
			float jitterX = ((int)(_invincibilityElapsed * 60.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.5f;
			_playerSprite.Offset = new Vector2(jitterX, 0.0f);
		}
		else
		{
			_playerSprite.Modulate = new Color(1.0f, 1.0f, 1.0f, alpha);
			_playerSprite.Offset = Vector2.Zero;
		}
	}

	private void UpdateLightHealing(float dt)
	{
		PruneInvalidLightSources();

		bool inLight = IsInLight;
		bool activelyHealing = inLight && CurrentHearts < MaxHearts;

		if (activelyHealing)
		{
			float duration = GetActiveHealDuration();
			_healTimer += dt;
			float newProgress = Mathf.Clamp(_healTimer / duration, 0.0f, 1.0f);

			if (!Mathf.IsEqualApprox(newProgress, HealProgress))
			{
				HealProgress = newProgress;
				EmitSignal(SignalName.HealProgressChanged, HealProgress);
			}

			if (_healTimer >= duration)
			{
				_healTimer -= duration;
				Heal(1);

				if (CurrentHearts >= MaxHearts)
				{
					ResetHealProgress();
				}
				else
				{
					HealProgress = Mathf.Clamp(_healTimer / duration, 0.0f, 1.0f);
					EmitSignal(SignalName.HealProgressChanged, HealProgress);
				}
			}
		}
		else if (_healTimer > 0.0f || HealProgress > 0.0f)
		{
			ResetHealProgress();
		}

		UpdateLightVisualFeedback(dt, inLight, activelyHealing);
	}

	private void UpdateLightVisualFeedback(float dt, bool inLight, bool activelyHealing)
	{
		if (_healingParticles != null)
		{
			_healingParticles.Emitting = activelyHealing;
		}

		if (_healingAura == null)
		{
			return;
		}

		if (inLight)
		{
			_healPulseTime += dt * (activelyHealing ? 5.2f : 2.6f);
			float pulse = 0.5f + 0.5f * Mathf.Sin(_healPulseTime);
			float targetAlpha = activelyHealing
				? Mathf.Lerp(0.45f, 0.88f, pulse)
				: Mathf.Lerp(0.18f, 0.36f, pulse);

			if (_healFlashRemaining > 0.0f)
			{
				targetAlpha = 1.0f;
			}

			_healingAura.Visible = true;
			Color mod = _healingAura.Modulate;
			mod.A = Mathf.MoveToward(mod.A, targetAlpha, dt * 3.5f);
			_healingAura.Modulate = mod;
			_healingAura.Scale = Vector2.One * Mathf.Lerp(0.95f, 1.14f, pulse);
		}
		else if (_healingAura.Visible)
		{
			Color mod = _healingAura.Modulate;
			mod.A = Mathf.MoveToward(mod.A, 0.0f, dt * 4.0f);
			_healingAura.Modulate = mod;
			if (mod.A <= 0.01f)
			{
				_healingAura.Visible = false;
			}
		}
	}

	private float GetActiveHealDuration()
	{
		float best = HealDurationPerHeart;
		bool first = true;

		foreach (float duration in _activeLightSources.Values)
		{
			if (first || duration < best)
			{
				best = duration;
				first = false;
			}
		}

		return Mathf.Max(0.1f, best);
	}

	private void PruneInvalidLightSources()
	{
		if (_activeLightSources.Count == 0)
		{
			return;
		}

		List<Node> invalid = null;
		foreach (Node key in _activeLightSources.Keys)
		{
			if (!GodotObject.IsInstanceValid(key))
			{
				invalid ??= new List<Node>();
				invalid.Add(key);
			}
		}

		if (invalid == null)
		{
			return;
		}

		foreach (Node node in invalid)
		{
			_activeLightSources.Remove(node);
		}

		if (_activeLightSources.Count == 0)
		{
			ResetHealProgress();
			EmitSignal(SignalName.LightStateChanged, false);
		}
	}

	private void ResetHealProgress()
	{
		_healTimer = 0.0f;
		if (HealProgress != 0.0f)
		{
			HealProgress = 0.0f;
			EmitSignal(SignalName.HealProgressChanged, 0.0f);
		}
	}

	private void StartDeathSequence(Vector2 knockbackDir)
	{
		IsDead = true;
		Sfx.Death.Play(this);
		_deathElapsed = 0.0f;
		_deathBurstTriggered = false;
		_invincibilityRemaining = 0.0f;
		_glitchRemaining = 0.0f;
		_deathSpinDirection = knockbackDir.X >= 0.0f ? 1.0f : -1.0f;

		if (_playerMovement != null)
		{
			_playerMovement.InputEnabled = false;
		}

		if (_playerCombat != null)
		{
			_playerCombat.CombatEnabled = false;
		}

		if (_playerBody != null)
		{
			_playerBody.Velocity = Vector2.Zero;
		}

		if (_healingAura != null)
		{
			_healingAura.Visible = false;
		}

		if (_healingParticles != null)
		{
			_healingParticles.Emitting = false;
		}

		if (_playerSprite != null)
		{
			if (_playerSprite.SpriteFrames != null && _playerSprite.SpriteFrames.HasAnimation("death"))
			{
				_playerSprite.Play("death");
			}
			else
			{
				_playerSprite.Stop();
			}
		}

		EmitSignal(SignalName.PlayerDied);
	}

	private void UpdateDeathAnimation(float dt)
	{
		_deathElapsed += dt;
		float duration = Mathf.Max(0.2f, DeathAnimationDuration);
		float t = Mathf.Clamp(_deathElapsed / duration, 0.0f, 1.0f);

		if (_playerSprite != null)
		{
			if (t < 0.28f)
			{
				// Stage 1: bug-glitch freeze & rapid shake before burst
				float jitterX = ((int)(_deathElapsed * 70.0f) % 2 == 0 ? 1.0f : -1.0f) * 2.5f;
				float jitterY = ((int)(_deathElapsed * 55.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.5f;
				_playerSprite.Offset = new Vector2(jitterX, jitterY);
				_playerSprite.Modulate = ((int)(_deathElapsed * 30.0f) % 2 == 0)
					? new Color(1.0f, 0.28f, 0.42f, 1.0f)
					: new Color(0.75f, 0.35f, 1.0f, 1.0f);
			}
			else
			{
				// Stage 2: particle burst + spin, lift, shrink & fade out
				if (!_deathBurstTriggered)
				{
					_deathBurstTriggered = true;
					_deathParticles?.Restart();
				}

				float p = (t - 0.28f) / 0.72f;
				_playerSprite.Offset = Vector2.Zero;
				float arcY = -Mathf.Sin(p * Mathf.Pi) * 14.0f + p * 8.0f;
				_playerSprite.Position = _spriteBasePosition + new Vector2(0.0f, arcY);
				_playerSprite.Rotation = _deathSpinDirection * p * Mathf.Pi * 2.0f;
				_playerSprite.Scale = Vector2.One * Mathf.Lerp(1.0f, 0.15f, p);
				_playerSprite.Modulate = new Color(0.95f, 0.35f, 0.65f, 1.0f - p);
			}
		}

		if (_deathElapsed >= duration)
		{
			Respawn();
		}
	}

	private void ResetSpriteVisuals()
	{
		if (_playerSprite == null)
		{
			return;
		}

		_playerSprite.Position = _spriteBasePosition;
		_playerSprite.Offset = Vector2.Zero;
		_playerSprite.Rotation = 0.0f;
		_playerSprite.Scale = Vector2.One;
		_playerSprite.Modulate = Colors.White;
		_playerSprite.Visible = true;
		_playerSprite.Play("idle");
	}
}
