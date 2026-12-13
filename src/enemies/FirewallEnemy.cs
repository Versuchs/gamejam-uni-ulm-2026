using Godot;
using System.Collections.Generic;

/// <summary>
/// Multi-segment Firewall boss that unleashes flame waves, fire rain, and deployable mini-turrets.
/// </summary>
[Tool]
public partial class FirewallEnemy : EnemyBase, IPositionalDamageable
{
	public override EnemyType EnemyKind => EnemyType.Firewall;

	/// <summary>
	/// Identifies the attack routines available to the Firewall boss.
	/// </summary>
	private enum FirewallAttackType
	{
		FlameWaves = 0,
		FireRain = 1,
		DeployMiniFirewalls = 2
	}

	private int _segmentCount = 4;
	private float _segmentHeight = 20.0f;

	[ExportGroup("Firewall Boss Segments")]
	[Export] public Texture2D BaseSegmentTexture { get; set; }
	[Export] public Texture2D HeadSegmentTexture { get; set; }
	[Export]
	public int SegmentCount
	{
		get => _segmentCount;
		set
		{
			_segmentCount = Mathf.Clamp(value, 1, 8);
			RebuildSegmentVisuals(_segmentCount);
		}
	}

	[Export] public int HpPerSegment { get; set; } = 12;

	[Export]
	public float SegmentHeight
	{
		get => _segmentHeight;
		set
		{
			_segmentHeight = Mathf.Max(10.0f, value);
			RebuildSegmentVisuals(ActiveSegments > 0 ? ActiveSegments : _segmentCount);
		}
	}

	[ExportGroup("Flame Wall Waves")]
	[Export] public float AttackCooldown { get; set; } = 2.05f;
	[Export] public float WaveChargeDuration { get; set; } = 0.62f;
	[Export] public float WaveSpacingSeconds { get; set; } = 0.44f;
	[Export] public int WallsPerWave { get; set; } = 3;
	[Export] public float WaveSpeed { get; set; } = 132.0f;
	[Export] public float WaveRange { get; set; } = 290.0f;
	[Export] public int WaveDamage { get; set; } = 1;
	[Export] public PackedScene FlameWallScene { get; set; }

	[ExportGroup("Fire Rain Attack")]
	[Export] public float RainChargeDuration { get; set; } = 0.65f;
	[Export] public int MeteorsPerRain { get; set; } = 7;
	[Export] public float MeteorSpawnInterval { get; set; } = 0.22f;
	[Export] public float MeteorWarningDuration { get; set; } = 0.68f;
	[Export] public float RainSpreadHalfWidth { get; set; } = 135.0f;
	[Export] public int MeteorDamage { get; set; } = 1;

	[ExportGroup("Mini-Firewall Turrets")]
	[Export] public float MiniDeployChargeDuration { get; set; } = 0.55f;
	[Export] public int MinisPerNormalStage { get; set; } = 1;
	[Export] public int MinisInFinalStage { get; set; } = 2;
	[Export] public float MiniSpawnMinDist { get; set; } = 48.0f;
	[Export] public float MiniSpawnMaxDist { get; set; } = 138.0f;

	public int ActiveSegments { get; private set; }
	public bool IsOverheated => ActiveSegments > 0 && ActiveSegments <= Mathf.Max(1, _segmentCount / 2);
	public bool IsFinalStage => ActiveSegments <= 1;
	private int StageMiniLimit => IsFinalStage ? Mathf.Max(1, MinisInFinalStage) : Mathf.Max(1, MinisPerNormalStage);

	private Node2D _segmentStack;
	private CollisionShape2D _bodyShape;
	private CollisionShape2D _contactShape;
	private CanvasLayer _bossHud;
	private Label _bossNameLabel;
	private ColorRect _bossHpFill;
	private float _bossHpFullWidth;

	private readonly List<Sprite2D> _segmentSprites = new();
	private readonly List<MiniFirewallTurret> _activeMiniFirewalls = new();
	private readonly Queue<(float delay, float dirX, float speed, bool isHigh)> _pendingWalls = new();
	private readonly Queue<(float delay, float targetX)> _pendingMeteors = new();

	private bool _bossActivated;
	private float _attackTimer;
	private float _chargeTimer;
	private bool _isCharging;
	private FirewallAttackType _chargingAttack = FirewallAttackType.FlameWaves;
	private int _sameAttackStreak;
	private float _pendingDir = -1.0f;
	private float _rumbleTimer;
	private float _animTime;
	private int _salvoIndex;
	private int _minisDeployedThisStage;
	private int _openPortSegment;
	private float _portRotateTimer = 5.5f;
	private Label _statusPopupLabel;
	private float _statusPopupTimer;
	private Font _uiFont;

	/// <summary>
	/// Initializes total boss health from segment settings and refreshes editor visuals.
	/// </summary>
	public override void _Ready()
	{
		MaxHp = Mathf.Max(1, _segmentCount * Mathf.Max(1, HpPerSegment));
		ActiveSegments = _segmentCount;
		base._Ready();

		if (Engine.IsEditorHint())
		{
			RebuildSegmentVisuals(_segmentCount);
		}
	}

	/// <summary>
	/// Sets up segment nodes, boss HUD references, textures, status popup, and initial timers.
	/// </summary>
	protected override void OnEnemyReady()
	{
		ReceivesKnockback = false;
		MaxHp = Mathf.Max(1, _segmentCount * Mathf.Max(1, HpPerSegment));
		CurrentHp = MaxHp;
		ActiveSegments = _segmentCount;
		_minisDeployedThisStage = 0;

		_segmentStack = GetNodeOrNull<Node2D>("SegmentStack");
		_bodyShape = GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
		_contactShape = GetNodeOrNull<CollisionShape2D>("ContactHitbox/CollisionShape2D");
		_bossHud = GetNodeOrNull<CanvasLayer>("BossHud");
		_bossNameLabel = GetNodeOrNull<Label>("BossHud/HudRoot/TopCenter/BarRoot/NameLabel");
		_bossHpFill = GetNodeOrNull<ColorRect>("BossHud/HudRoot/TopCenter/BarRoot/HpBg/HpFill");

		if (_bossHpFill != null)
		{
			_bossHpFullWidth = _bossHpFill.Size.X > 1.0f ? _bossHpFill.Size.X : 256.0f;
		}
		if (_bossHud != null)
		{
			_bossHud.Visible = false;
		}

		if (Sprite != null)
		{
			Sprite.Visible = false;
		}

		FlameWallScene ??= GD.Load<PackedScene>("res://scenes/enemies/FlameWallWave.tscn");
		BaseSegmentTexture ??= GD.Load<Texture2D>("res://assets/enemies/firewall/firewall_wall.png");
		HeadSegmentTexture ??= GD.Load<Texture2D>("res://assets/enemies/firewall/firewall.png");
		_uiFont = GD.Load<Font>("res://assets/fonts/PeaberryDoublespace.ttf") ?? ThemeDB.FallbackFont;
		_openPortSegment = Mathf.Clamp(ActiveSegments - 1, 0, Mathf.Max(0, ActiveSegments - 1));
		_portRotateTimer = 5.5f;

		// Floating popup label for "PORT 80 CRIT! x2" & "BACKFIRE! -4"
		_statusPopupLabel = new Label
		{
			Visible = false,
			Position = new Vector2(-46.0f, -96.0f),
			Size = new Vector2(92.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		if (_uiFont != null)
		{
			_statusPopupLabel.AddThemeFontOverride("font", _uiFont);
		}
		_statusPopupLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.10f, 1.0f));
		_statusPopupLabel.AddThemeConstantOverride("outline_size", 2);
		_statusPopupLabel.AddThemeFontSizeOverride("font_size", 5);
		AddChild(_statusPopupLabel);

		RebuildSegmentVisuals(ActiveSegments);
		UpdateCollisionHeight();
		UpdateBossHud();

		_attackTimer = 0.85f;
	}

	/// <summary>
	/// Applies positional damage, doubling damage when the hit lands on the open Port 80 weakspot.
	/// </summary>
	/// <param name="amount">The base incoming damage amount.</param>
	/// <param name="hitDirection">The incoming attack direction vector.</param>
	/// <param name="hitWorldPos">World position where the hit occurred.</param>
	public void TakeDamageAt(int amount, Vector2 hitDirection, Vector2 hitWorldPos)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		int finalAmount = amount;
		if (IsHitOnOpenPort(hitWorldPos))
		{
			finalAmount = amount * 2;
			ShowStatusPopup("PORT 80 CRIT! x2", new Color(0.45f, 0.96f, 1.0f, 1.0f), 0.72f);
		}

		TakeDamage(finalAmount, hitDirection);
	}

	/// <summary>
	/// Inflicts bonus backfire damage triggered when a mini-firewall turret is destroyed by the player.
	/// </summary>
	/// <param name="bonusDamage">The bonus damage amount to apply.</param>
	public void ReceiveBackfireDamage(int bonusDamage)
	{
		if (Engine.IsEditorHint() || bonusDamage <= 0 || CurrentHp <= 0)
		{
			return;
		}

		_rumbleTimer = 0.36f;
		ShowStatusPopup($"BACKFIRE! -{bonusDamage}", new Color(1.0f, 0.86f, 0.30f, 1.0f), 0.95f);
		SpawnSegmentBreakBurst(GlobalPosition + new Vector2(0.0f, -ActiveSegments * _segmentHeight * 0.5f));
		TakeDamage(bonusDamage, Vector2.Up);
	}

	/// <summary>
	/// Checks whether the specified world position falls within the currently open Port 80 segment.
	/// </summary>
	/// <param name="hitWorldPos">The world position of the hit to test.</param>
	/// <returns>True if the hit intersects the open port segment; otherwise, false.</returns>
	private bool IsHitOnOpenPort(Vector2 hitWorldPos)
	{
		if (ActiveSegments <= 0)
		{
			return false;
		}

		int seg = Mathf.Clamp(_openPortSegment, 0, ActiveSegments - 1);
		float segBottomY = GlobalPosition.Y - seg * _segmentHeight;
		float segTopY = segBottomY - _segmentHeight;
		return hitWorldPos.Y >= segTopY - 5.0f && hitWorldPos.Y <= segBottomY + 5.0f;
	}

	/// <summary>
	/// Displays a temporary floating status popup above the boss tower.
	/// </summary>
	/// <param name="text">The popup message text.</param>
	/// <param name="color">The text color.</param>
	/// <param name="duration">How long the popup stays visible in seconds.</param>
	private void ShowStatusPopup(string text, Color color, float duration)
	{
		if (_statusPopupLabel == null)
		{
			return;
		}

		float topY = -(ActiveSegments * _segmentHeight) - 18.0f;
		_statusPopupLabel.Text = text;
		_statusPopupLabel.AddThemeColorOverride("font_color", color);
		_statusPopupLabel.Position = new Vector2(-46.0f, topY);
		_statusPopupLabel.Modulate = Colors.White;
		_statusPopupLabel.Visible = true;
		_statusPopupTimer = duration;
	}

	/// <summary>
	/// Applies damage to the boss, breaks segments as health crosses thresholds, and updates the HUD.
	/// </summary>
	/// <param name="amount">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The incoming hit direction vector.</param>
	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		int prevSegments = ActiveSegments;
		_bossActivated = true;
		if (_bossHud != null)
		{
			_bossHud.Visible = true;
		}

		base.TakeDamage(amount, hitDirection);

		if (CurrentHp > 0)
		{
			int newSegments = Mathf.Clamp(Mathf.CeilToInt((float)CurrentHp / Mathf.Max(1, HpPerSegment)), 1, _segmentCount);
			if (newSegments < prevSegments)
			{
				for (int s = newSegments; s < prevSegments; s++)
				{
					Vector2 burstPos = GlobalPosition + new Vector2(0.0f, -(s * _segmentHeight + _segmentHeight * 0.5f));
					SpawnSegmentBreakBurst(burstPos);
				}

				ActiveSegments = newSegments;
				_minisDeployedThisStage = 0;
				_openPortSegment = Mathf.Clamp(_openPortSegment, 0, Mathf.Max(0, ActiveSegments - 1));
				_portRotateTimer = 4.2f;
				_rumbleTimer = 0.32f;
				RebuildSegmentVisuals(ActiveSegments);
				// Defer physics shape resize & mini-turret spawn so they never run during Area2D query flush!
				CallDeferred(nameof(UpdateCollisionHeight));
				CallDeferred(nameof(DeployStageMinisDeferred));
			}

			UpdateBossHud();
		}
	}

	/// <summary>
	/// Destroys active mini-turrets, spawns death bursts, hides the boss HUD, and completes boss defeat.
	/// </summary>
	/// <param name="hitDirection">The direction of the fatal hit.</param>
	protected override void Die(Vector2 hitDirection)
	{
		// Destroy any remaining mini-firewalls placed by this boss
		foreach (MiniFirewallTurret turret in _activeMiniFirewalls)
		{
			if (GodotObject.IsInstanceValid(turret))
			{
				turret.ForceDestroy();
			}
		}
		_activeMiniFirewalls.Clear();

		for (int i = 0; i < 3; i++)
		{
			Vector2 offset = new Vector2((float)GD.RandRange(-10.0, 10.0), -10.0f - i * 10.0f);
			SpawnSegmentBreakBurst(GlobalPosition + offset);
		}

		if (_bossHud != null)
		{
			_bossHud.Visible = false;
		}

		base.Die(hitDirection);
	}

	/// <summary>
	/// Updates weakspot rotation, gravity, queued projectiles, player detection, and attack state machine.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_animTime += dt;

		// Periodically rotate the glowing PORT 80 weakspot segment among active segments!
		if (ActiveSegments > 1)
		{
			_portRotateTimer -= dt;
			if (_portRotateTimer <= 0.0f)
			{
				_portRotateTimer = 5.5f;
				int next = (int)(GD.Randi() % ActiveSegments);
				if (next == _openPortSegment)
				{
					next = (_openPortSegment + 1) % ActiveSegments;
				}
				_openPortSegment = next;
			}
		}
		else
		{
			_openPortSegment = 0;
		}

		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel.Y += Gravity * dt;
		}
		vel.X = 0.0f;
		Velocity = vel;
		MoveAndSlide();

		DrainPendingWalls(dt);
		DrainPendingMeteors(dt);

		Node2D player = GetActivePlayer();
		if (player == null)
		{
			return;
		}

		float dist = GlobalPosition.DistanceTo(player.GlobalPosition);
		if (dist <= DetectionRange)
		{
			_bossActivated = true;
			if (_bossHud != null)
			{
				_bossHud.Visible = true;
			}
		}

		if (!_bossActivated || dist > DetectionRange * 1.45f)
		{
			if (_bossHud != null && dist > DetectionRange * 1.65f)
			{
				_bossHud.Visible = false;
			}
			return;
		}

		if (_isCharging)
		{
			_chargeTimer -= dt;
			if (_chargeTimer <= 0.0f)
			{
				_isCharging = false;
				if (_chargingAttack == FirewallAttackType.FlameWaves)
				{
					QueueFlameWallSalvo(_pendingDir);
				}
				else if (_chargingAttack == FirewallAttackType.FireRain)
				{
					QueueFireRain(player);
				}
				else
				{
					DeployMiniFirewalls(player, StageMiniLimit);
				}

				float baseCooldown = IsOverheated ? AttackCooldown * 0.78f : AttackCooldown;
				_attackTimer = baseCooldown * (float)GD.RandRange(0.82, 1.15);
			}
		}
		else if (_pendingWalls.Count == 0 && _pendingMeteors.Count == 0)
		{
			_attackTimer -= dt;
			if (_attackTimer <= 0.0f)
			{
				_isCharging = true;
				FirewallAttackType chosen = ChooseNextAttack(dist);
				if (chosen == _chargingAttack)
				{
					_sameAttackStreak++;
				}
				else
				{
					_sameAttackStreak = 1;
				}
				_chargingAttack = chosen;
				_pendingDir = player.GlobalPosition.X >= GlobalPosition.X ? 1.0f : -1.0f;
				float baseDur = _chargingAttack switch
				{
					FirewallAttackType.FireRain => RainChargeDuration,
					FirewallAttackType.DeployMiniFirewalls => MiniDeployChargeDuration,
					_ => WaveChargeDuration
				};
				_chargeTimer = IsOverheated ? baseDur * 0.82f : baseDur;
			}
		}
	}

	/// <summary>
	/// Updates rumble shake, status popup fade, segment tinting, flame flicker, and redraws.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	protected override void OnEnemyProcess(float dt)
	{
		if (_rumbleTimer > 0.0f)
		{
			_rumbleTimer = Mathf.Max(0.0f, _rumbleTimer - dt);
		}
		if (_statusPopupTimer > 0.0f)
		{
			_statusPopupTimer = Mathf.Max(0.0f, _statusPopupTimer - dt);
			if (_statusPopupLabel != null)
			{
				_statusPopupLabel.Position += new Vector2(0.0f, -12.0f * dt);
				Color m = _statusPopupLabel.Modulate;
				m.A = Mathf.Clamp(_statusPopupTimer / 0.35f, 0.0f, 1.0f);
				_statusPopupLabel.Modulate = m;
				if (_statusPopupTimer <= 0.0f)
				{
					_statusPopupLabel.Visible = false;
				}
			}
		}

		if (_segmentStack != null)
		{
			float shakeX = (_rumbleTimer > 0.0f || (_isCharging && _chargingAttack == FirewallAttackType.FireRain))
				? (((int)(_animTime * 60.0f) % 2 == 0 ? 1.0f : -1.0f) * (_rumbleTimer > 0.0f ? 2.4f : 1.0f))
				: 0.0f;
			_segmentStack.Position = new Vector2(shakeX, 0.0f);
		}

		Color segMod = Colors.White;
		if (HitFlashTimer > 0.0f)
		{
			segMod = new Color(2.2f, 1.45f, 1.8f, 1.0f);
		}
		else if (_isCharging)
		{
			float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 28.0f);
			segMod = _chargingAttack == FirewallAttackType.FireRain
				? new Color(1.65f, 0.72f + pulse * 0.50f, 0.35f, 1.0f)
				: new Color(1.55f, 0.90f + pulse * 0.35f, 0.55f, 1.0f);
		}
		else if (IsOverheated)
		{
			segMod = new Color(1.25f, 0.85f, 0.78f, 1.0f);
		}

		for (int i = 0; i < _segmentSprites.Count; i++)
		{
			if (GodotObject.IsInstanceValid(_segmentSprites[i]))
			{
				if (HitFlashTimer <= 0.0f && i == _openPortSegment)
				{
					float portPulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 10.0f);
					_segmentSprites[i].Modulate = new Color(0.75f + portPulse * 0.45f, 1.35f + portPulse * 0.30f, 1.55f, 1.0f);
				}
				else
				{
					_segmentSprites[i].Modulate = segMod;
				}

				// Lively flame flicker on the top Fire-Head segment!
				if (i == _segmentSprites.Count - 1)
				{
					float baseScale = _segmentHeight / 16.0f;
					float flamePulse = 1.0f + 0.055f * Mathf.Sin(_animTime * 15.0f);
					_segmentSprites[i].Scale = new Vector2(baseScale * SpriteScale.X, baseScale * SpriteScale.Y * flamePulse);
				}
			}
		}

		QueueRedraw();
	}

	/// <summary>
	/// Advances the queued flame wall timers and spawns each wave when ready.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	private void DrainPendingWalls(float dt)
	{
		if (_pendingWalls.Count == 0)
		{
			return;
		}

		var items = _pendingWalls.ToArray();
		items[0].delay -= dt;
		if (items[0].delay <= 0.0f)
		{
			_pendingWalls.Dequeue();
			SpawnFlameWall(items[0].dirX, items[0].speed, items[0].isHigh);
		}
		else
		{
			_pendingWalls.Clear();
			foreach (var item in items)
			{
				_pendingWalls.Enqueue(item);
			}
		}
	}

	/// <summary>
	/// Advances the queued fire rain meteor timers and spawns each meteor when ready.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	private void DrainPendingMeteors(float dt)
	{
		if (_pendingMeteors.Count == 0)
		{
			return;
		}

		var items = _pendingMeteors.ToArray();
		items[0].delay -= dt;
		if (items[0].delay <= 0.0f)
		{
			_pendingMeteors.Dequeue();
			SpawnFireRainMeteor(items[0].targetX);
		}
		else
		{
			_pendingMeteors.Clear();
			foreach (var item in items)
			{
				_pendingMeteors.Enqueue(item);
			}
		}
	}

	/// <summary>
	/// Enqueues a staggered salvo of ground flame waves and elevated barriers in the given direction.
	/// </summary>
	/// <param name="dirX">Horizontal travel direction sign for the salvo.</param>
	private void QueueFlameWallSalvo(float dirX)
	{
		Sfx.FireAttack.Play(this);
		_salvoIndex++;
		int count = IsOverheated ? Mathf.Max(4, WallsPerWave + 1) : WallsPerWave;
		float speed = IsOverheated ? WaveSpeed * 1.18f : WaveSpeed;
		float spacing = IsOverheated ? WaveSpacingSeconds * 0.86f : WaveSpacingSeconds;

		for (int i = 0; i < count; i++)
		{
			float wallSpeed = speed + (i % 2 == 1 ? 14.0f : 0.0f);
			float delay = i == 0 ? 0.0f : spacing;
			// Mix walk-under High Floating Barriers (cyan-violet) with jump-over Low Ground Waves!
			bool isHigh = i > 0 && (i % 2 == 1) && GD.Randf() < 0.65f;
			_pendingWalls.Enqueue((delay, dirX, wallSpeed, isHigh));

			if (_salvoIndex % 2 == 0 && i == 0)
			{
				SpawnFlameWall(-dirX, speed * 0.95f, isHighBarrier: false);
			}
		}
	}

	/// <summary>
	/// Enqueues a sequence of fire rain meteors spread around the player's horizontal position.
	/// </summary>
	/// <param name="player">The active player node to target.</param>
	private void QueueFireRain(Node2D player)
	{
		Sfx.FireAttack.Play(this, pitch: 0.85f);
		int count = IsOverheated ? MeteorsPerRain + 3 : MeteorsPerRain;
		float interval = IsOverheated ? MeteorSpawnInterval * 0.82f : MeteorSpawnInterval;
		float centerX = player.GlobalPosition.X;

		for (int i = 0; i < count; i++)
		{
			float targetX;
			if (i % 3 == 0)
			{
				// Every 3rd meteor targets near the player's current horizontal zone (with slight spread)
				Node2D livePlayer = GetActivePlayer();
				float px = livePlayer != null ? livePlayer.GlobalPosition.X : centerX;
				targetX = px + (float)GD.RandRange(-24.0, 24.0);
			}
			else
			{
				targetX = centerX + (float)GD.RandRange(-RainSpreadHalfWidth, RainSpreadHalfWidth);
			}

			// Avoid dropping directly inside the Firewall tower itself
			if (Mathf.Abs(targetX - GlobalPosition.X) < 18.0f)
			{
				targetX += targetX >= GlobalPosition.X ? 22.0f : -22.0f;
			}

			_pendingMeteors.Enqueue((i == 0 ? 0.0f : interval, targetX));
		}
	}

	/// <summary>
	/// Spawns a single fire rain meteor snapped to the ground at the target horizontal coordinate.
	/// </summary>
	/// <param name="targetX">Horizontal world position for the meteor impact.</param>
	private void SpawnFireRainMeteor(float targetX)
	{
		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		// Raycast straight down to snap the warning shadow cleanly onto the actual floor surface
		float groundY = ResolveGroundY(targetX);

		var meteor = new FireRainMeteor();
		float warnDur = IsOverheated ? MeteorWarningDuration * 0.88f : MeteorWarningDuration;
		meteor.Initialize(MeteorDamage, warnDur);
		worldParent.AddChild(meteor);
		meteor.GlobalPosition = new Vector2(targetX, groundY);
	}

	/// <summary>
	/// Selects the next boss attack type based on player distance, turret availability, and repetition limits.
	/// </summary>
	/// <param name="distToPlayer">Distance to the player in pixels.</param>
	/// <returns>The chosen attack type for the next charge cycle.</returns>
	private FirewallAttackType ChooseNextAttack(float distToPlayer)
	{
		PruneMiniFirewalls();
		int limit = StageMiniLimit;
		bool canDeployMini = _minisDeployedThisStage < limit && _activeMiniFirewalls.Count < limit;

		List<FirewallAttackType> pool = new()
		{
			FirewallAttackType.FlameWaves,
			FirewallAttackType.FireRain
		};

		if (distToPlayer < 95.0f)
		{
			pool.Add(FirewallAttackType.FlameWaves);
		}
		else
		{
			pool.Add(FirewallAttackType.FireRain);
		}

		if (canDeployMini)
		{
			pool.Add(FirewallAttackType.DeployMiniFirewalls);
			if (_activeMiniFirewalls.Count == 0)
			{
				// Prioritize placing mini-firewalls when the current stage hasn't deployed yet
				pool.Add(FirewallAttackType.DeployMiniFirewalls);
			}
		}

		// Avoid repeating the exact same attack more than twice in a row
		if (_sameAttackStreak >= 2)
		{
			pool.RemoveAll(a => a == _chargingAttack);
			if (pool.Count == 0)
			{
				pool.Add(FirewallAttackType.FlameWaves);
			}
		}

		return pool[(int)(GD.Randi() % pool.Count)];
	}

	/// <summary>
	/// Removes freed or invalid turret references from the active mini-firewall list.
	/// </summary>
	private void PruneMiniFirewalls()
	{
		for (int i = _activeMiniFirewalls.Count - 1; i >= 0; i--)
		{
			if (!GodotObject.IsInstanceValid(_activeMiniFirewalls[i]))
			{
				_activeMiniFirewalls.RemoveAt(i);
			}
		}
	}

	/// <summary>
	/// Deferred helper that deploys stage mini-firewalls safely outside physics callbacks.
	/// </summary>
	private void DeployStageMinisDeferred()
	{
		if (CurrentHp <= 0 || IsQueuedForDeletion())
		{
			return;
		}

		Node2D activePlayer = GetActivePlayer();
		if (activePlayer != null)
		{
			DeployMiniFirewalls(activePlayer, StageMiniLimit);
		}
	}

	/// <summary>
	/// Spawns up to the specified number of grounded mini-firewall turrets around the arena.
	/// </summary>
	/// <param name="player">The active player node used to position and orient turrets.</param>
	/// <param name="count">Maximum number of turrets to attempt to deploy.</param>
	private void DeployMiniFirewalls(Node2D player, int count)
	{
		PruneMiniFirewalls();
		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		int limit = StageMiniLimit;
		float sideSign = player.GlobalPosition.X >= GlobalPosition.X ? 1.0f : -1.0f;
		Texture2D tex = HeadSegmentTexture ?? EnemyTexture ?? Sprite?.Texture;

		for (int i = 0; i < count; i++)
		{
			if (_minisDeployedThisStage >= limit || _activeMiniFirewalls.Count >= limit)
			{
				break;
			}

			// Pick a grounded arena spot away from the boss tower and not right on top of the player
			float chosenX = GlobalPosition.X + sideSign * (float)GD.RandRange(MiniSpawnMinDist, MiniSpawnMaxDist);
			for (int attempt = 0; attempt < 6; attempt++)
			{
				float dist = (float)GD.RandRange(MiniSpawnMinDist, MiniSpawnMaxDist);
				float dir = (i == 1 && GD.Randf() < 0.45f) ? -sideSign : sideSign;
				float candidateX = GlobalPosition.X + dir * dist;

				bool tooCloseToPlayer = Mathf.Abs(candidateX - player.GlobalPosition.X) < 26.0f;
				bool tooCloseToTurret = false;
				foreach (MiniFirewallTurret existing in _activeMiniFirewalls)
				{
					if (GodotObject.IsInstanceValid(existing) && Mathf.Abs(existing.GlobalPosition.X - candidateX) < 34.0f)
					{
						tooCloseToTurret = true;
						break;
					}
				}

				if (!tooCloseToPlayer && !tooCloseToTurret)
				{
					chosenX = candidateX;
					break;
				}
			}

			float groundY = ResolveGroundY(chosenX);
			// Each mini-firewall locks onto ONE direction pointing toward the player at placement time
			float shootDirX = player.GlobalPosition.X >= chosenX ? 1.0f : -1.0f;

			var turret = new MiniFirewallTurret();
			turret.Initialize(shootDirX, tex, IsOverheated);
			turret.DestroyedByPlayer += OnMiniFirewallDestroyedByPlayer;
			worldParent.AddChild(turret);
			turret.GlobalPosition = new Vector2(chosenX, groundY);
			_activeMiniFirewalls.Add(turret);
			_minisDeployedThisStage++;
		}
	}

	/// <summary>
	/// Schedules a backfire orb launch when a player destroys one of this boss's mini-turrets.
	/// </summary>
	/// <param name="turretWorldPos">World position of the destroyed turret.</param>
	private void OnMiniFirewallDestroyedByPlayer(Vector2 turretWorldPos)
	{
		if (CurrentHp <= 0 || IsQueuedForDeletion())
		{
			return;
		}

		CallDeferred(nameof(SpawnBackfireOrbDeferred), turretWorldPos);
	}

	/// <summary>
	/// Deferred helper that instantiates a backfire orb flying from a destroyed turret back to the boss.
	/// </summary>
	/// <param name="turretWorldPos">Starting world position of the backfire orb.</param>
	private void SpawnBackfireOrbDeferred(Vector2 turretWorldPos)
	{
		if (CurrentHp <= 0 || IsQueuedForDeletion() || !IsInsideTree())
		{
			return;
		}

		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var orb = new FirewallBackfireOrb();
		orb.Initialize(this, turretWorldPos, bonusDamage: 4);
		worldParent.AddChild(orb);
	}

	/// <summary>
	/// Raycasts downward at the given horizontal position to locate the solid terrain floor height.
	/// </summary>
	/// <param name="x">Horizontal world coordinate to sample.</param>
	/// <returns>The vertical world coordinate of the detected floor, or the boss's Y position as fallback.</returns>
	private float ResolveGroundY(float x)
	{
		PhysicsDirectSpaceState2D space = GetWorld2D()?.DirectSpaceState;
		if (space != null)
		{
			// Exclude self, all players, and all enemies so the shadow ALWAYS lands on solid terrain,
			// never floating on top of the player's hitbox!
			var exclude = new Godot.Collections.Array<Rid> { GetRid() };
			foreach (Node n in GetTree().GetNodesInGroup("player"))
			{
				if (n is CollisionObject2D co) exclude.Add(co.GetRid());
			}
			foreach (Node n in GetTree().GetNodesInGroup("enemy"))
			{
				if (n is CollisionObject2D co) exclude.Add(co.GetRid());
			}

			Vector2 from = new Vector2(x, GlobalPosition.Y - 120.0f);
			Vector2 to = new Vector2(x, GlobalPosition.Y + 120.0f);
			var query = PhysicsRayQueryParameters2D.Create(from, to, 1);
			query.Exclude = exclude;
			query.CollideWithAreas = false;
			query.CollideWithBodies = true;

			for (int step = 0; step < 4; step++)
			{
				var hit = space.IntersectRay(query);
				if (hit.Count == 0)
				{
					break;
				}

				if (hit.TryGetValue("collider", out Variant colVar) && colVar.AsGodotObject() is Node colNode)
				{
					if (colNode.IsInGroup("player") || colNode.IsInGroup("enemy") || colNode is CharacterBody2D)
					{
						if (colNode is CollisionObject2D skipCo)
						{
							exclude.Add(skipCo.GetRid());
							query.Exclude = exclude;
							continue;
						}
					}
				}

				if (hit.TryGetValue("position", out Variant posVar))
				{
					return posVar.AsVector2().Y;
				}
				break;
			}
		}

		return GlobalPosition.Y;
	}

	/// <summary>
	/// Instantiates and launches a single low or elevated flame wall wave.
	/// </summary>
	/// <param name="dirX">Horizontal travel direction sign.</param>
	/// <param name="speed">Movement speed in pixels per second.</param>
	/// <param name="isHighBarrier">Whether to spawn an elevated barrier that can be walked under.</param>
	private void SpawnFlameWall(float dirX, float speed, bool isHighBarrier = false)
	{
		if (FlameWallScene == null)
		{
			return;
		}

		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var wave = FlameWallScene.Instantiate<FlameWallWave>();
		wave.Initialize(dirX, speed, WaveDamage, WaveRange, isHighBarrier);
		worldParent.AddChild(wave);
		// High barrier hovers at -33 px so a standing player (28 px tall) can smoothly walk/run underneath!
		float yOffset = isHighBarrier ? -33.0f : -1.0f;
		wave.GlobalPosition = GlobalPosition + new Vector2(dirX * 14.0f, yOffset);
	}

	/// <summary>
	/// Spawns a fiery burst particle effect at the specified world position.
	/// </summary>
	/// <param name="worldPos">World position where the burst should appear.</param>
	private void SpawnSegmentBreakBurst(Vector2 worldPos)
	{
		if (HitEffectScene == null)
		{
			return;
		}

		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var burst = HitEffectScene.Instantiate<HitEffect>();
		burst.Initialize(Vector2.Up, 1.55f);
		burst.Modulate = new Color(1.0f, 0.58f, 0.22f, 1.0f);
		worldParent.AddChild(burst);
		burst.GlobalPosition = worldPos;
	}

	/// <summary>
	/// Reapplies base sprite settings and rebuilds the stacked firewall segment visuals.
	/// </summary>
	protected override void ApplySpriteVisuals()
	{
		base.ApplySpriteVisuals();
		RebuildSegmentVisuals(ActiveSegments > 0 ? ActiveSegments : _segmentCount);
	}

	/// <summary>
	/// Reconstructs the vertical stack of brick and fire-head sprites for the given segment count.
	/// </summary>
	/// <param name="visibleCount">Number of active segments to display.</param>
	private void RebuildSegmentVisuals(int visibleCount)
	{
		if (!IsInsideTree())
		{
			return;
		}

		_segmentStack ??= GetNodeOrNull<Node2D>("SegmentStack");
		if (_segmentStack == null)
		{
			return;
		}

		foreach (Node child in _segmentStack.GetChildren())
		{
			child.QueueFree();
		}
		_segmentSprites.Clear();

		Texture2D baseTex = BaseSegmentTexture ?? GD.Load<Texture2D>("res://assets/enemies/firewall/firewall_wall.png") ?? EnemyTexture ?? Sprite?.Texture;
		Texture2D headTex = HeadSegmentTexture ?? GD.Load<Texture2D>("res://assets/enemies/firewall/firewall.png") ?? EnemyTexture ?? Sprite?.Texture;
		int count = Mathf.Clamp(visibleCount, 1, _segmentCount);
		float unitScale = _segmentHeight / 16.0f;

		for (int i = 0; i < count; i++)
		{
			bool isHead = (i == count - 1);
			Texture2D segTex = isHead ? headTex : baseTex;
			// Base bricks are 16x16 (centered at half segmentHeight); fire head is 16x32 (brick face bottom half + blazing fire top half!)
			float yPos = isHead
				? -(i * _segmentHeight + _segmentHeight)
				: -(i * _segmentHeight + _segmentHeight * 0.5f);

			var seg = new Sprite2D
			{
				Texture = segTex,
				TextureFilter = TextureFilterEnum.Nearest,
				Scale = new Vector2(unitScale * SpriteScale.X, unitScale * SpriteScale.Y),
				Position = new Vector2(0.0f, yPos),
				ZIndex = i
			};
			_segmentStack.AddChild(seg);
			_segmentSprites.Add(seg);
		}
	}

	/// <summary>
	/// Resizes the body and contact collision shapes and repositions the health bar to match active segments.
	/// </summary>
	private void UpdateCollisionHeight()
	{
		float totalHeight = Mathf.Max(18.0f, ActiveSegments * _segmentHeight);
		float centerY = -totalHeight * 0.5f;

		if (_bodyShape != null && _bodyShape.Shape is RectangleShape2D bodyRect)
		{
			var copy = (RectangleShape2D)bodyRect.Duplicate();
			copy.Size = new Vector2(18.0f, totalHeight);
			_bodyShape.Shape = copy;
			_bodyShape.Position = new Vector2(0.0f, centerY);
		}

		if (_contactShape != null && _contactShape.Shape is RectangleShape2D contactRect)
		{
			var copy = (RectangleShape2D)contactRect.Duplicate();
			copy.Size = new Vector2(24.0f, totalHeight + 4.0f);
			_contactShape.Shape = copy;
			_contactShape.Position = new Vector2(0.0f, centerY - 2.0f);
		}

		if (HpBg != null)
		{
			HpBg.Position = new Vector2(-8.0f, -totalHeight - 10.0f);
		}
	}

	/// <summary>
	/// Updates the boss HUD title text, health bar width, and overheat color.
	/// </summary>
	private void UpdateBossHud()
	{
		if (_bossNameLabel != null)
		{
			string tag = IsOverheated ? " [OVERHEAT]" : "";
			_bossNameLabel.Text = $"FIREWALL BOSS  [{ActiveSegments}/{_segmentCount} SEGMENTS]{tag}";
		}

		if (_bossHpFill != null)
		{
			float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
			_bossHpFill.Size = new Vector2(_bossHpFullWidth * ratio, _bossHpFill.Size.Y);
			_bossHpFill.Color = IsOverheated
				? new Color(1.0f, 0.28f, 0.18f, 1.0f)
				: new Color(0.98f, 0.52f, 0.18f, 1.0f);
		}
	}

	/// <summary>
	/// Draws the Port 80 weakspot highlight and charge telegraphs for active boss attacks.
	/// </summary>
	public override void _Draw()
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

		// Highlight the currently open PORT 80 Weakspot Segment (takes 2x CRIT damage!)
		if (ActiveSegments > 0 && CurrentHp > 0)
		{
			int seg = Mathf.Clamp(_openPortSegment, 0, ActiveSegments - 1);
			float segCenterY = -(seg * _segmentHeight + _segmentHeight * 0.5f);
			float pulse = 0.55f + 0.45f * Mathf.Sin(_animTime * 11.0f);
			Color portCol = new Color(0.45f, 0.96f, 1.0f, 0.85f * pulse);
			PixelArtDraw.PixelBox(this, new Rect2(-12.0f, segCenterY - _segmentHeight * 0.46f, 24.0f, _segmentHeight * 0.92f),
				new Color(0.25f, 0.85f, 1.0f, 0.12f * pulse), portCol, 2.0f);

			if (_uiFont != null)
			{
				DrawString(_uiFont, new Vector2(14.0f, segCenterY + 2.0f), "PORT 80", HorizontalAlignment.Left, -1, 5, new Color(0.55f, 0.98f, 1.0f, 0.95f));
			}
		}

		if (!_isCharging)
		{
			return;
		}

		if (_chargingAttack == FirewallAttackType.FlameWaves)
		{
			float progress = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.01f, WaveChargeDuration), 0.0f, 1.0f);
			bool blinkOn = ((int)(_animTime * 22.0f) % 2) == 0;

			// Clear blinking pixel-art ground warning strip showing incoming ground flames!
			float stripLen = Mathf.Floor((52.0f + progress * 92.0f) / 2.0f) * 2.0f;
			float startX = _pendingDir > 0.0f ? 12.0f : -(12.0f + stripLen);
			Color stripFill = blinkOn
				? new Color(1.0f, 0.24f, 0.12f, 0.72f)
				: new Color(1.0f, 0.78f, 0.22f, 0.38f);
			Color stripTop = blinkOn
				? new Color(1.0f, 0.92f, 0.42f, 0.98f)
				: new Color(1.0f, 0.36f, 0.12f, 0.75f);

			DrawRect(new Rect2(startX, -6.0f, stripLen, 6.0f), stripFill, true);
			DrawRect(new Rect2(startX, -8.0f, stripLen, 2.0f), stripTop, true);

			// Blinking pixel warning chevrons & sparks along the ground lane
			for (float gx = 16.0f; gx < stripLen; gx += 18.0f)
			{
				float wx = _pendingDir > 0.0f ? (12.0f + gx) : -(12.0f + gx);
				Color chevCol = blinkOn ? Colors.White : new Color(1.0f, 0.52f, 0.14f, 0.90f);
				DrawRect(new Rect2(wx, -12.0f, 2.0f, 2.0f), chevCol, true);
				DrawRect(new Rect2(wx - _pendingDir * 2.0f, -14.0f, 2.0f, 2.0f), chevCol, true);
				DrawRect(new Rect2(wx - _pendingDir * 2.0f, -10.0f, 2.0f, 2.0f), chevCol, true);
			}

			Vector2 baseOrigin = new Vector2(_pendingDir * 12.0f, -6.0f);
			PixelArtDraw.PixelCircle(this, baseOrigin, 4.0f + progress * 8.0f, new Color(1.0f, 0.45f, 0.12f, blinkOn ? 0.95f : 0.45f), 2.0f);
			PixelArtDraw.PixelCircle(this, baseOrigin, 2.0f + progress * 4.0f, new Color(1.0f, 0.92f, 0.55f, 0.98f), 2.0f);
		}
		else if (_chargingAttack == FirewallAttackType.DeployMiniFirewalls)
		{
			float progress = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.01f, MiniDeployChargeDuration), 0.0f, 1.0f);
			float radius = 10.0f + progress * 24.0f;
			PixelArtDraw.PixelRing(this, new Vector2(0.0f, -6.0f), radius, new Color(1.0f, 0.55f, 0.14f, 0.88f * (1.0f - progress * 0.3f)), 2.0f);
			PixelArtDraw.PixelLine(this, new Vector2(0.0f, -12.0f), new Vector2(_pendingDir * (18.0f + progress * 22.0f), -4.0f), new Color(1.0f, 0.85f, 0.30f, 0.95f), 2.0f);
		}
		else
		{
			// Stepped pixel-art volcanic fire column launching upward for Fire Rain!
			float progress = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.01f, RainChargeDuration), 0.0f, 1.0f);
			float topY = Mathf.Floor(-(ActiveSegments * _segmentHeight) / 2.0f) * 2.0f;
			float plumeHeight = Mathf.Floor((34.0f + progress * 92.0f) / 2.0f) * 2.0f;

			DrawRect(new Rect2(-6.0f, topY - plumeHeight, 12.0f, plumeHeight), new Color(1.0f, 0.28f, 0.08f, 0.42f + progress * 0.42f), true);
			DrawRect(new Rect2(-4.0f, topY - plumeHeight * 0.84f, 8.0f, plumeHeight * 0.84f), new Color(1.0f, 0.68f, 0.18f, 0.72f + progress * 0.25f), true);
			DrawRect(new Rect2(-2.0f, topY - plumeHeight * 0.62f, 4.0f, plumeHeight * 0.62f), new Color(1.0f, 0.96f, 0.68f, 0.95f), true);

			for (int i = -2; i <= 2; i++)
			{
				float sx = i * 4.5f + Mathf.Sin(_animTime * 22.0f + i) * 2.5f;
				float sy = topY - (progress * 85.0f + Mathf.Abs(i) * 12.0f);
				PixelArtDraw.Plot(this, sx, sy, new Color(1.0f, 0.82f, 0.30f, 0.95f), 2.0f);
			}
		}
	}
}
