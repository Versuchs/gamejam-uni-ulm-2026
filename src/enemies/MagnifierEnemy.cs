using Godot;
using System.Collections.Generic;

/// <summary>
/// Hovering magnifying-glass enemy that scans for the player and fires escalating prism beams and focal burns.
/// </summary>
[Tool]
public partial class MagnifierEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.Magnifier;

	/// <summary>
	/// Defines the prism and focal-burn attack patterns used by the Magnifier enemy.
	/// </summary>
	private enum AttackPattern
	{
		SingleAimed = 0,
		PrismNova360 = 1,
		PrismFan = 2,
		SpamBarrage = 3,
		MagnifyingBurn = 4
	}

	/// <summary>
	/// Defines the combat state machine stages of the Magnifier enemy.
	/// </summary>
	private enum MagnifierState
	{
		Scan,
		Spotted,
		Charge,
		Lock,
		Fire,
		BetweenBursts,
		Cooldown
	}

	[ExportGroup("Magnifier (Escalating Moon Prism)")]
	[Export] public float HoverAmplitude { get; set; } = 5.0f;
	[Export] public float PatrolRadius { get; set; } = 48.0f;
	[Export] public float MaxLeashRadius { get; set; } = 105.0f;
	[Export] public float PreferredCombatDistanceX { get; set; } = 82.0f;
	[Export] public float HoverMoveSpeed { get; set; } = 78.0f;
	[Export] public float BaseChargeDuration { get; set; } = 0.96f;
	[Export] public float LockDuration { get; set; } = 0.46f;
	[Export] public float BeamDuration { get; set; } = 0.22f;
	[Export] public float BaseCooldownDuration { get; set; } = 1.65f;
	[Export] public float BeamLength { get; set; } = 245.0f;
	[Export] public float BeamHalfWidth { get; set; } = 8.5f;
	[Export] public int BeamDamage { get; set; } = 2;
	[Export] public int SpamBeamDamage { get; set; } = 1;

	private float HpRatio => Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
	private bool IsOvercharged => HpRatio <= 0.65f;
	private bool IsChaosMode => HpRatio <= 0.35f;

	private MagnifierState _state = MagnifierState.Scan;
	private AudioStreamPlayer2D _chargeSound;
	private AttackPattern _pattern = AttackPattern.SingleAimed;
	private AttackPattern _lastPattern = AttackPattern.SingleAimed;

	private Vector2 _homePos;
	private bool _hasHomePos;
	private float _patrolPhase;
	private float _preferredSide = 1.0f;
	private float _time;
	private float _stateTimer;
	private float _stateDuration = 0.5f;
	private float _scanAngle = Mathf.Pi * 0.5f;

	private Vector2 _aimDir = Vector2.Down;
	private float _baseAngle;
	private float _sweepSpeed = 1.9f;
	private int _beamsRemainingInBurst;
	private bool _hitPlayerThisFire;
	private Vector2 _spottedPosWorld;
	private Vector2 _burnSpotWorld;
	private bool _alertedByHit;
	private float _critPopupTimer;
	private string _critPopupText = "";
	private Color _critPopupColor = Colors.White;

	private readonly List<Vector2> _activeBeamDirs = new();
	private Label _phaseLabel;
	private Label _statusPopupLabel;

	private static readonly Color[] PrismSpectrum =
	{
		new Color(1.0f, 0.30f, 0.48f, 1.0f), // crimson-pink
		new Color(1.0f, 0.72f, 0.24f, 1.0f), // prism gold
		new Color(0.42f, 0.98f, 0.72f, 1.0f), // emerald-mint
		new Color(0.32f, 0.92f, 1.0f, 1.0f), // moonlight cyan
		new Color(0.76f, 0.42f, 1.0f, 1.0f)  // cosmic violet
	};

	/// <summary>
	/// Sets the patrol home position and moves the Magnifier directly to it.
	/// </summary>
	/// <param name="worldPos">The world-space anchor position for patrol and leash bounds.</param>
	public void SetHomePosition(Vector2 worldPos)
	{
		_homePos = worldPos;
		_hasHomePos = true;
		GlobalPosition = worldPos;
	}

	/// <summary>
	/// Initializes patrol anchors, phase labels, floating popup label, and defeat audio cleanup.
	/// </summary>
	protected override void OnEnemyReady()
	{
		Defeated += () => _chargeSound?.Stop();
		if (!_hasHomePos)
		{
			_homePos = GlobalPosition;
			_hasHomePos = true;
		}
		_patrolPhase = (float)GD.RandRange(0.0, Mathf.Tau);
		_preferredSide = GD.Randf() < 0.5f ? -1.0f : 1.0f;
		ReceivesKnockback = false;
		_phaseLabel = GetNodeOrNull<Label>("PhaseLabel");
		if (_phaseLabel != null)
		{
			_phaseLabel.Visible = false;
		}

		// Floating feedback label for "BUG FOUND!" & "CRACKED LENS! x2"
		_statusPopupLabel = new Label
		{
			Visible = false,
			Position = new Vector2(-46.0f, -38.0f),
			Size = new Vector2(92.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_statusPopupLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.12f, 1.0f));
		_statusPopupLabel.AddThemeConstantOverride("outline_size", 2);
		_statusPopupLabel.AddThemeFontSizeOverride("font_size", 5);
		AddChild(_statusPopupLabel);
	}

	/// <summary>
	/// Applies damage with a double-damage critical bonus when struck during charge or lock states.
	/// </summary>
	/// <param name="amount">The incoming damage amount.</param>
	/// <param name="hitDirection">The incoming hit direction vector.</param>
	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		int finalDamage = amount;

		// High-Risk / High-Reward Glass Lens Weakness: hitting during Charge or Lock deals 2x CRIT!
		if (_state == MagnifierState.Charge || _state == MagnifierState.Lock)
		{
			finalDamage = amount * 2;
			ShowPopup("CRACKED LENS! x2", new Color(0.55f, 0.96f, 1.0f, 1.0f), 0.72f);
			CallDeferred(nameof(SpawnLensCritBurst));
		}
		else if (_state == MagnifierState.Scan)
		{
			_alertedByHit = true;
		}

		base.TakeDamage(finalDamage, hitDirection);
	}

	/// <summary>
	/// Displays a floating status popup message above the Magnifier.
	/// </summary>
	/// <param name="text">The popup message text.</param>
	/// <param name="color">The font color of the message.</param>
	/// <param name="duration">How long the popup stays visible in seconds.</param>
	private void ShowPopup(string text, Color color, float duration)
	{
		_critPopupText = text;
		_critPopupColor = color;
		_critPopupTimer = duration;
		if (_statusPopupLabel != null)
		{
			_statusPopupLabel.Text = text;
			_statusPopupLabel.AddThemeColorOverride("font_color", color);
			_statusPopupLabel.Position = new Vector2(-46.0f, -36.0f);
			_statusPopupLabel.Modulate = Colors.White;
			_statusPopupLabel.Visible = true;
		}
	}

	/// <summary>
	/// Spawns a cyan glass-shatter burst effect when a lens critical hit lands.
	/// </summary>
	private void SpawnLensCritBurst()
	{
		if (HitEffectScene == null || !IsInsideTree())
		{
			return;
		}

		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		var fx = HitEffectScene.Instantiate<HitEffect>();
		fx.Initialize(Vector2.Up, 1.65f);
		fx.Modulate = new Color(0.62f, 0.96f, 1.0f, 1.0f);
		parent.AddChild(fx);
		fx.GlobalPosition = GlobalPosition + SpriteOffset;
	}

	/// <summary>
	/// Returns the base tint color reflecting normal, overcharged, or chaos mode phases.
	/// </summary>
	/// <returns>The default sprite modulation color.</returns>
	protected override Color GetDefaultModulate()
	{
		if (IsChaosMode)
		{
			return new Color(1.25f, 0.85f, 1.45f, 1.0f);
		}
		if (IsOvercharged)
		{
			return new Color(0.95f, 1.12f, 1.32f, 1.0f);
		}
		return Colors.White;
	}

	/// <summary>
	/// Updates hover movement, scanning, targeting, beam firing, and burst transitions.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_time += dt;

		Node2D player = GetActivePlayer();
		UpdateHoverMovement(dt, player);

		Vector2 lensPos = GlobalPosition + SpriteOffset;

		switch (_state)
		{
			case MagnifierState.Scan:
				_scanAngle = Mathf.Pi * 0.5f + Mathf.Sin(_time * 1.8f + _patrolPhase) * 0.95f;
				if (player != null)
				{
					Vector2 toPlayer = player.GlobalPosition - lensPos;
					float dist = toPlayer.Length();
					bool inRange = dist <= DetectionRange;
					float angleDiff = Mathf.Abs(Mathf.AngleDifference(_scanAngle, toPlayer.Angle()));
					bool spottedInCone = inRange && (angleDiff <= 0.36f || dist <= 62.0f || _alertedByHit);

					if (spottedInCone)
					{
						_alertedByHit = false;
						_spottedPosWorld = player.GlobalPosition;
						_state = MagnifierState.Spotted;
						_stateDuration = 0.28f;
						_stateTimer = _stateDuration;
						ShowPopup("BUG FOUND!", new Color(1.0f, 0.36f, 0.52f, 1.0f), 0.55f);
					}
				}
				break;

			case MagnifierState.Spotted:
				if (player != null)
				{
					_spottedPosWorld = _spottedPosWorld.Lerp(player.GlobalPosition, Mathf.Clamp(dt * 12.0f, 0.0f, 1.0f));
				}
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					if (player != null)
					{
						float dist = lensPos.DistanceTo(player.GlobalPosition);
						BeginRandomAttack(player, lensPos, dist);
					}
					else
					{
						_state = MagnifierState.Scan;
					}
				}
				break;

			case MagnifierState.Charge:
				UpdateChargeAim(dt, player, lensPos);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					RebuildBeamDirections();
					_state = MagnifierState.Lock;
					_stateDuration = _pattern == AttackPattern.SpamBarrage
						? (IsChaosMode ? 0.48f : 0.44f)
						: (_pattern == AttackPattern.MagnifyingBurn ? 0.48f : (IsChaosMode ? LockDuration * 1.08f : LockDuration));
					_stateTimer = _stateDuration;
				}
				break;

			case MagnifierState.Lock:
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = MagnifierState.Fire;
					_chargeSound?.Stop();
					Sfx.BeamShot.Play(this);
					_hitPlayerThisFire = false;
					_stateDuration = _pattern switch
					{
						AttackPattern.SpamBarrage => 0.18f,
						AttackPattern.MagnifyingBurn => 0.28f,
						_ => BeamDuration
					};
					_stateTimer = _stateDuration;
				}
				break;

			case MagnifierState.Fire:
				_stateTimer -= dt;

				if (!_hitPlayerThisFire && player != null)
				{
					if (_pattern == AttackPattern.MagnifyingBurn)
					{
						CheckFocalBurnHit(player);
					}
					else
					{
						int dmg = _pattern == AttackPattern.SpamBarrage ? SpamBeamDamage : BeamDamage;
						foreach (Vector2 dir in _activeBeamDirs)
						{
							if (CheckBeamHit(player, lensPos, dir, dmg))
							{
								break;
							}
						}
					}
				}

				if (_stateTimer <= 0.0f)
				{
					_beamsRemainingInBurst--;
					if (_beamsRemainingInBurst > 0 && player != null && lensPos.DistanceTo(player.GlobalPosition) <= DetectionRange * 1.35f)
					{
						EnterBetweenBurst(player, lensPos);
					}
					else
					{
						_activeBeamDirs.Clear();
						_state = MagnifierState.Cooldown;
						// Occasionally switch preferred combat flank between attacks
						if (GD.Randf() < 0.45f)
						{
							_preferredSide = -_preferredSide;
						}
						float cdMult = IsChaosMode ? 1.08f : (IsOvercharged ? 1.0f : 1.0f);
						_stateDuration = BaseCooldownDuration * cdMult * (float)GD.RandRange(0.92, 1.15);
						_stateTimer = _stateDuration;
					}
				}
				break;

			case MagnifierState.BetweenBursts:
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					if (player == null)
					{
						_state = MagnifierState.Scan;
						break;
					}

					if (_pattern == AttackPattern.SpamBarrage)
					{
						// Snap to player's new position & give a generous telegraph lock before firing!
						_aimDir = (player.GlobalPosition - lensPos).Normalized();
						_baseAngle = _aimDir.Angle() + (float)GD.RandRange(-0.08, 0.08);
						RebuildBeamDirections();
						_state = MagnifierState.Lock;
						_stateDuration = IsChaosMode ? 0.48f : 0.44f;
						_stateTimer = _stateDuration;
					}
					else if (_pattern == AttackPattern.PrismNova360)
					{
						// Offset angle for a criss-cross second Nova wave!
						int count = Mathf.Max(4, _activeBeamDirs.Count);
						_baseAngle += Mathf.Pi / count;
						RebuildBeamDirections();
						_state = MagnifierState.Lock;
						_stateDuration = LockDuration * 1.08f;
						_stateTimer = _stateDuration;
					}
					else
					{
						// Follow-up aimed beam or shotgun fan
						_aimDir = (player.GlobalPosition - lensPos).Normalized();
						_baseAngle = _aimDir.Angle();
						BeginCharge(BaseChargeDuration * 0.82f);
					}
				}
				break;

			case MagnifierState.Cooldown:
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = MagnifierState.Scan;
				}
				break;
		}

		UpdatePhaseVisuals();
		QueueRedraw();
	}

	/// <summary>
	/// Moves the Magnifier smoothly between its sector patrol and combat standoff altitude.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	/// <param name="player">The active player node, or null if unavailable.</param>
	private void UpdateHoverMovement(float dt, Node2D player)
	{
		// Hold steady while locking or firing so the player can read and shoot the Magnifier cleanly
		if (_state == MagnifierState.Lock || _state == MagnifierState.Fire)
		{
			return;
		}

		float bobY = Mathf.Sin(_time * 2.1f + _patrolPhase) * HoverAmplitude;
		Vector2 targetPos;
		float moveSpeed = HoverMoveSpeed;

		bool playerInZone = player != null
			&& _homePos.DistanceTo(player.GlobalPosition) <= DetectionRange + MaxLeashRadius * 0.6f;

		if (playerInZone)
		{
			// Position at a fair, hittable combat standoff inside this Magnifier's own arena leash
			float desiredX = player.GlobalPosition.X + _preferredSide * PreferredCombatDistanceX;
			desiredX = Mathf.Clamp(desiredX, _homePos.X - MaxLeashRadius, _homePos.X + MaxLeashRadius);

			// Dip slightly lower during Cooldown to give the player an inviting shot window
			float altitudeAbovePlayer = _state == MagnifierState.Cooldown ? 28.0f : 42.0f;
			float desiredY = player.GlobalPosition.Y - altitudeAbovePlayer + bobY;
			// Clamp vertical hover near home altitude so it never sinks into the floor or flies off-screen
			desiredY = Mathf.Clamp(desiredY, _homePos.Y - 26.0f, _homePos.Y + 18.0f);

			targetPos = new Vector2(desiredX, desiredY);
			moveSpeed = _state == MagnifierState.Charge ? HoverMoveSpeed * 0.45f : HoverMoveSpeed;
		}
		else
		{
			// Calm horizontal sector patrol around _homePos (never drifts to origin!)
			float patrolX = _homePos.X + Mathf.Sin(_time * 0.85f + _patrolPhase) * PatrolRadius;
			targetPos = new Vector2(patrolX, _homePos.Y + bobY);
			moveSpeed = HoverMoveSpeed * 0.65f;
		}

		GlobalPosition = GlobalPosition.MoveToward(targetPos, moveSpeed * dt);
	}

	/// <summary>
	/// Chooses a weighted attack pattern for the current health phase and begins charging it.
	/// </summary>
	/// <param name="player">The active player node to target.</param>
	/// <param name="lensPos">World position of the Magnifier lens.</param>
	/// <param name="distToPlayer">Distance from the lens to the player in pixels.</param>
	private void BeginRandomAttack(Node2D player, Vector2 lensPos, float distToPlayer)
	{
		// Build weighted attack pool that gets crazier as HP drops!
		List<AttackPattern> pool = new();

		if (IsChaosMode)
		{
			// <= 35% HP: chaotic spam, strong 5-way PrismFan shotgun shots, Focal Burn & double-novas
			pool.Add(AttackPattern.SpamBarrage);
			pool.Add(AttackPattern.SpamBarrage);
			pool.Add(AttackPattern.PrismFan);
			pool.Add(AttackPattern.PrismFan);
			pool.Add(AttackPattern.MagnifyingBurn);
			pool.Add(AttackPattern.PrismNova360);
			if (distToPlayer < 85.0f)
			{
				pool.Add(AttackPattern.PrismNova360);
			}
		}
		else if (IsOvercharged)
		{
			// 35%-65% HP: unlocks SpamBarrage alongside strong Shotgun Fan, Focal Burn, Aimed & Nova!
			pool.Add(AttackPattern.SingleAimed);
			pool.Add(AttackPattern.PrismNova360);
			pool.Add(AttackPattern.PrismFan);
			pool.Add(AttackPattern.PrismFan);
			pool.Add(AttackPattern.MagnifyingBurn);
			pool.Add(AttackPattern.SpamBarrage);
			if (distToPlayer < 85.0f)
			{
				pool.Add(AttackPattern.PrismNova360);
			}
		}
		else
		{
			// > 65% HP: 4 distinct base patterns (Aimed, PrismFan shotgun, Focal Burn, 360° Nova)
			pool.Add(AttackPattern.SingleAimed);
			pool.Add(AttackPattern.PrismFan);
			pool.Add(AttackPattern.MagnifyingBurn);
			pool.Add(AttackPattern.PrismNova360);
			if (distToPlayer < 85.0f)
			{
				pool.Add(AttackPattern.PrismNova360);
			}
		}

		// Prefer picking a different pattern than the previous one for maximum variety
		AttackPattern chosen = pool[(int)(GD.Randi() % pool.Count)];
		if (chosen == _lastPattern && pool.Count > 1)
		{
			chosen = pool[(int)(GD.Randi() % pool.Count)];
		}

		_pattern = chosen;
		_lastPattern = chosen;
		_aimDir = (player.GlobalPosition - lensPos).Normalized();
		_baseAngle = _aimDir.Angle();

		switch (_pattern)
		{
			case AttackPattern.SingleAimed:
				_beamsRemainingInBurst = (IsOvercharged || GD.Randf() < 0.35f) ? 2 : 1;
				_stateDuration = BaseChargeDuration * (IsChaosMode ? 1.05f : 0.95f);
				break;

			case AttackPattern.PrismNova360:
				_beamsRemainingInBurst = IsChaosMode ? 2 : (IsOvercharged && GD.Randf() < 0.5f ? 2 : 1);
				_baseAngle = (float)GD.RandRange(0.0, Mathf.Pi / 4.0);
				_sweepSpeed = (GD.Randf() < 0.5f ? 1.0f : -1.0f) * 0.55f;
				_stateDuration = BaseChargeDuration * (IsChaosMode ? 1.25f : 1.15f);
				break;

			case AttackPattern.PrismFan:
				_beamsRemainingInBurst = IsChaosMode ? 2 : 1;
				_stateDuration = BaseChargeDuration * (IsChaosMode ? 1.10f : 1.0f);
				break;

			case AttackPattern.SpamBarrage:
				// Rhythmic, dodgeable spam barrage: 3 shots in Overcharge, 4 in Chaos Mode
				_beamsRemainingInBurst = IsChaosMode ? 4 : 3;
				_stateDuration = BaseChargeDuration * (IsChaosMode ? 0.98f : 0.88f);
				break;

			case AttackPattern.MagnifyingBurn:
				// Classic magnifying glass focal burn point on the floor beneath the player!
				_beamsRemainingInBurst = IsChaosMode ? 2 : 1;
				_burnSpotWorld = new Vector2(player.GlobalPosition.X, ResolveFloorY(player.GlobalPosition));
				_stateDuration = 0.72f;
				break;
		}

		RebuildBeamDirections();
		BeginCharge(_stateDuration);
	}

	/// <summary>
	/// Transitions into the charging state for the specified duration and starts the charge sound.
	/// </summary>
	/// <param name="duration">Charge duration in seconds.</param>
	private void BeginCharge(float duration)
	{
		_state = MagnifierState.Charge;
		_stateDuration = duration;
		_stateTimer = duration;
		_chargeSound = Sfx.BeamCharge.Play(this);
	}

	/// <summary>
	/// Enters the brief recovery window between consecutive shots in a multi-burst attack.
	/// </summary>
	/// <param name="player">The active player node.</param>
	/// <param name="lensPos">World position of the Magnifier lens.</param>
	private void EnterBetweenBurst(Node2D player, Vector2 lensPos)
	{
		_activeBeamDirs.Clear();
		_state = MagnifierState.BetweenBursts;
		_stateDuration = _pattern switch
		{
			AttackPattern.SpamBarrage => IsChaosMode ? 0.40f : 0.36f,
			AttackPattern.PrismNova360 => 0.52f,
			_ => 0.45f
		};
		_stateTimer = _stateDuration;
	}

	/// <summary>
	/// Tracks the player or sweeps the beam angle while charging the active attack pattern.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	/// <param name="player">The active player node, or null if unavailable.</param>
	/// <param name="lensPos">World position of the Magnifier lens.</param>
	private void UpdateChargeAim(float dt, Node2D player, Vector2 lensPos)
	{
		if (player != null && (_pattern == AttackPattern.SingleAimed || _pattern == AttackPattern.PrismFan || _pattern == AttackPattern.SpamBarrage))
		{
			Vector2 desired = (player.GlobalPosition - lensPos).Normalized();
			float trackRate = IsChaosMode ? 5.0f : (IsOvercharged ? 5.8f : 7.2f);
			_aimDir = _aimDir.Lerp(desired, Mathf.Clamp(dt * trackRate, 0.0f, 1.0f)).Normalized();
			_baseAngle = _aimDir.Angle();
		}
		else if (_pattern == AttackPattern.PrismNova360)
		{
			_baseAngle += _sweepSpeed * dt;
		}
		else if (_pattern == AttackPattern.MagnifyingBurn && player != null)
		{
			float desiredX = Mathf.Lerp(_burnSpotWorld.X, player.GlobalPosition.X, Mathf.Clamp(dt * 4.5f, 0.0f, 1.0f));
			float groundY = ResolveFloorY(new Vector2(desiredX, player.GlobalPosition.Y));
			_burnSpotWorld = new Vector2(desiredX, groundY);
		}

		RebuildBeamDirections();
	}

	/// <summary>
	/// Raycasts downward near a reference point to snap the focal burn onto solid terrain.
	/// </summary>
	/// <param name="refPos">Reference world position above or near the target floor.</param>
	/// <returns>The vertical world coordinate of the detected floor surface.</returns>
	private float ResolveFloorY(Vector2 refPos)
	{
		PhysicsDirectSpaceState2D space = GetWorld2D()?.DirectSpaceState;
		if (space == null)
		{
			return refPos.Y + 14.0f;
		}

		var exclude = new Godot.Collections.Array<Rid> { GetRid() };
		foreach (Node n in GetTree().GetNodesInGroup("player"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}
		foreach (Node n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}

		var query = PhysicsRayQueryParameters2D.Create(
			new Vector2(refPos.X, refPos.Y - 40.0f),
			new Vector2(refPos.X, refPos.Y + 120.0f),
			1u
		);
		query.Exclude = exclude;
		query.CollideWithAreas = false;
		query.CollideWithBodies = true;

		var hit = space.IntersectRay(query);
		if (hit.Count > 0 && hit.TryGetValue("position", out Variant posVar))
		{
			return posVar.AsVector2().Y;
		}

		return refPos.Y + 14.0f;
	}

	/// <summary>
	/// Checks whether the player is inside the active focal burn pillar and applies damage on hit.
	/// </summary>
	/// <param name="player">The active player node to test.</param>
	private void CheckFocalBurnHit(Node2D player)
	{
		Vector2 p = player.GlobalPosition;
		// Vertical burning pillar rising from _burnSpotWorld (half-width 13px, height 96px)
		if (Mathf.Abs(p.X - _burnSpotWorld.X) <= 14.0f && p.Y <= _burnSpotWorld.Y + 6.0f && p.Y >= _burnSpotWorld.Y - 96.0f)
		{
			PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			if (health != null)
			{
				_hitPlayerThisFire = true;
				float pushX = p.X >= _burnSpotWorld.X ? 1.0f : -1.0f;
				DealDamageToPlayer(health, BeamDamage, new Vector2(pushX, -1.0f).Normalized());
			}
		}
	}

	/// <summary>
	/// Recomputes the list of active beam direction vectors for the current attack pattern and phase.
	/// </summary>
	private void RebuildBeamDirections()
	{
		_activeBeamDirs.Clear();

		switch (_pattern)
		{
			case AttackPattern.SingleAimed:
			case AttackPattern.SpamBarrage:
				_activeBeamDirs.Add(Vector2.FromAngle(_baseAngle));
				// In Chaos Mode, occasional twin-beam spam!
				if (_pattern == AttackPattern.SpamBarrage && IsChaosMode && _beamsRemainingInBurst % 2 == 0)
				{
					_activeBeamDirs.Add(Vector2.FromAngle(_baseAngle + 0.34f));
					_activeBeamDirs.Add(Vector2.FromAngle(_baseAngle - 0.34f));
				}
				break;

			case AttackPattern.PrismNova360:
			{
				int count = IsChaosMode ? 10 : (IsOvercharged ? 8 : 6);
				for (int i = 0; i < count; i++)
				{
					_activeBeamDirs.Add(Vector2.FromAngle(_baseAngle + Mathf.Tau * i / count));
				}
				break;
			}

			case AttackPattern.PrismFan:
			{
				int count = IsOvercharged ? 5 : 3;
				float spread = IsOvercharged ? 1.12f : 0.72f;
				for (int i = 0; i < count; i++)
				{
					float t = count == 1 ? 0.0f : ((float)i / (count - 1)) - 0.5f;
					_activeBeamDirs.Add(Vector2.FromAngle(_baseAngle + t * spread));
				}
				break;
			}
		}
	}

	/// <summary>
	/// Updates the floating status popup drift and fade animation.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	protected override void OnEnemyProcess(float dt)
	{
		if (_critPopupTimer > 0.0f)
		{
			_critPopupTimer = Mathf.Max(0.0f, _critPopupTimer - dt);
			if (_statusPopupLabel != null)
			{
				_statusPopupLabel.Position += new Vector2(0.0f, -12.0f * dt);
				Color m = _statusPopupLabel.Modulate;
				m.A = Mathf.Clamp(_critPopupTimer / 0.35f, 0.0f, 1.0f);
				_statusPopupLabel.Modulate = m;
				if (_critPopupTimer <= 0.0f)
				{
					_statusPopupLabel.Visible = false;
				}
			}
		}
	}

	/// <summary>
	/// Updates phase indicator label text, chaos-mode jitter, and default sprite tinting.
	/// </summary>
	private void UpdatePhaseVisuals()
	{
		if (_phaseLabel != null)
		{
			_phaseLabel.Visible = IsOvercharged;
			if (IsChaosMode)
			{
				_phaseLabel.Text = _pattern == AttackPattern.SpamBarrage ? "PRISM SPAM!" : "CHAOS PRISM!";
				_phaseLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.42f, 0.88f, 1.0f));
			}
			else if (IsOvercharged)
			{
				_phaseLabel.Text = "OVERCHARGE!";
				_phaseLabel.AddThemeColorOverride("font_color", new Color(0.58f, 0.96f, 1.0f, 1.0f));
			}
		}

		if (Sprite != null)
		{
			if (IsChaosMode && (_state == MagnifierState.Charge || _state == MagnifierState.Fire))
			{
				float j = ((int)(_time * 54.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.4f;
				Sprite.Offset = new Vector2(j, 0.0f);
			}
			else
			{
				Sprite.Offset = Vector2.Zero;
			}

			if (HitFlashTimer <= 0.0f)
			{
				Sprite.Modulate = GetDefaultModulate();
			}
		}
	}

	/// <summary>
	/// Tests whether a fired prism beam intersects the player and deals damage if hit.
	/// </summary>
	/// <param name="player">The active player node.</param>
	/// <param name="lensPos">World origin of the beam.</param>
	/// <param name="beamDir">Normalized direction vector of the beam.</param>
	/// <param name="damage">Damage dealt on hit.</param>
	/// <returns>True if the beam struck the player; otherwise, false.</returns>
	private bool CheckBeamHit(Node2D player, Vector2 lensPos, Vector2 beamDir, int damage)
	{
		Vector2 segStart = lensPos;
		Vector2 segEnd = lensPos + beamDir * BeamLength;
		Vector2 playerCenter = player.GlobalPosition + new Vector2(0.0f, -2.0f);

		float dist = DistancePointToSegment(playerCenter, segStart, segEnd);
		if (dist <= BeamHalfWidth + 4.5f)
		{
			PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			if (health != null)
			{
				_hitPlayerThisFire = true;
				DealDamageToPlayer(health, damage, beamDir);
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Computes the shortest distance from a point to a 2D line segment.
	/// </summary>
	/// <param name="p">The point to measure from.</param>
	/// <param name="a">The start point of the segment.</param>
	/// <param name="b">The end point of the segment.</param>
	/// <returns>The shortest Euclidean distance in pixels.</returns>
	private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
	{
		Vector2 ab = b - a;
		float lenSq = ab.LengthSquared();
		if (lenSq <= 0.0001f)
		{
			return p.DistanceTo(a);
		}
		float t = Mathf.Clamp((p - a).Dot(ab) / lenSq, 0.0f, 1.0f);
		return p.DistanceTo(a + ab * t);
	}

	/// <summary>
	/// Draws chaos auras, scan cones, lock-on reticles, charge telegraphs, and active prism beams.
	/// </summary>
	public override void _Draw()
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

		Vector2 lens = SpriteOffset;

		if (IsChaosMode)
		{
			float auraR = 12.0f + Mathf.Sin(_time * 16.0f) * 2.0f;
			PixelArtDraw.PixelRing(this, lens, auraR, new Color(0.85f, 0.42f, 1.0f, 0.55f), 2.0f);
		}

		if (_state == MagnifierState.Scan)
		{
			float halfSpread = 0.26f;
			Vector2 left = lens + Vector2.FromAngle(_scanAngle - halfSpread) * 110.0f;
			Vector2 right = lens + Vector2.FromAngle(_scanAngle + halfSpread) * 110.0f;
			Vector2 mid = lens + Vector2.FromAngle(_scanAngle) * 110.0f;
			PixelArtDraw.PixelLine(this, lens, left, new Color(0.45f, 0.90f, 1.0f, 0.35f), 2.0f, dashEvery: 3);
			PixelArtDraw.PixelLine(this, lens, right, new Color(0.45f, 0.90f, 1.0f, 0.35f), 2.0f, dashEvery: 3);
			PixelArtDraw.PixelLine(this, lens, mid, new Color(0.65f, 0.96f, 1.0f, 0.55f), 2.0f, dashEvery: 2);
		}
		else if (_state == MagnifierState.Spotted)
		{
			// Pixel-art red "BUG FOUND!" lock-on crosshair snapping onto the player!
			Vector2 targetLocal = ToLocal(_spottedPosWorld);
			float t = 1.0f - Mathf.Clamp(_stateTimer / Mathf.Max(0.01f, _stateDuration), 0.0f, 1.0f);
			float r = Mathf.Lerp(22.0f, 10.0f, t);
			Color alertCol = new Color(1.0f, 0.28f, 0.42f, 0.95f);

			PixelArtDraw.PixelLine(this, lens, targetLocal, new Color(1.0f, 0.32f, 0.48f, 0.50f), 2.0f, dashEvery: 2);
			PixelArtDraw.PixelRing(this, targetLocal, r, alertCol, 2.0f);
			PixelArtDraw.PixelLine(this, targetLocal + new Vector2(-r - 4, 0), targetLocal + new Vector2(r + 4, 0), alertCol, 2.0f);
			PixelArtDraw.PixelLine(this, targetLocal + new Vector2(0, -r - 4), targetLocal + new Vector2(0, r + 4), alertCol, 2.0f);
		}
		else if (_state == MagnifierState.Charge || _state == MagnifierState.Lock)
		{
			bool locked = _state == MagnifierState.Lock;
			float chargeRatio = locked
				? 1.0f
				: 1.0f - Mathf.Clamp(_stateTimer / Mathf.Max(0.01f, _stateDuration), 0.0f, 1.0f);

			bool heavyGather = _pattern == AttackPattern.PrismNova360 || IsChaosMode;
			DrawMoonGatherEffect(lens, chargeRatio, heavyGather);

			if (_pattern == AttackPattern.MagnifyingBurn)
			{
				DrawFocalBurnTelegraph(lens, chargeRatio, locked);
			}
			else
			{
				for (int i = 0; i < _activeBeamDirs.Count; i++)
				{
					DrawSightline(lens, _activeBeamDirs[i], locked, i);
				}
			}
		}
		else if (_state == MagnifierState.Fire)
		{
			float fade = Mathf.Clamp(_stateTimer / Mathf.Max(0.01f, _stateDuration), 0.0f, 1.0f);

			if (_pattern == AttackPattern.MagnifyingBurn)
			{
				DrawFocalBurnPillar(lens, fade);
			}
			else
			{
				float width = _pattern == AttackPattern.PrismNova360 ? BeamHalfWidth * 0.80f
					: _pattern == AttackPattern.SpamBarrage ? BeamHalfWidth * 0.78f
					: BeamHalfWidth;

				for (int i = 0; i < _activeBeamDirs.Count; i++)
				{
					Color tint = (_pattern == AttackPattern.PrismFan || IsChaosMode)
						? PrismSpectrum[i % PrismSpectrum.Length]
						: new Color(0.66f, 0.24f, 1.0f, 1.0f);
					DrawPrismBeam(lens, _activeBeamDirs[i], fade, width, tint);
				}
			}

			DrawLensBurst(lens, fade, _pattern == AttackPattern.PrismNova360 ? 14.0f : 10.0f);
		}
	}

	/// <summary>
	/// Draws the converging lens rays and ground target ring for the focal burn attack.
	/// </summary>
	/// <param name="lens">Local position of the Magnifier lens.</param>
	/// <param name="chargeRatio">Normalized charge progress from 0 to 1.</param>
	/// <param name="locked">Whether the attack is in its locked telegraph phase.</param>
	private void DrawFocalBurnTelegraph(Vector2 lens, float chargeRatio, bool locked)
	{
		Vector2 spot = ToLocal(_burnSpotWorld);
		float ringR = Mathf.Lerp(22.0f, 10.0f, chargeRatio);
		bool blink = locked && ((int)(_time * 32.0f) % 2 == 0);

		Color rayCol = locked
			? new Color(1.0f, 0.55f, 0.22f, blink ? 0.65f : 0.35f)
			: new Color(0.65f, 0.94f, 1.0f, 0.35f + chargeRatio * 0.25f);
		PixelArtDraw.PixelLine(this, lens + new Vector2(-4.0f, 2.0f), spot + new Vector2(-ringR * 0.65f, 0.0f), rayCol, 2.0f, dashEvery: 2);
		PixelArtDraw.PixelLine(this, lens + new Vector2(4.0f, 2.0f), spot + new Vector2(ringR * 0.65f, 0.0f), rayCol, 2.0f, dashEvery: 2);

		Color spotCol = locked
			? (blink ? new Color(1.0f, 0.28f, 0.20f, 0.95f) : new Color(1.0f, 0.90f, 0.35f, 0.95f))
			: new Color(1.0f, 0.72f, 0.26f, 0.68f + chargeRatio * 0.30f);

		PixelArtDraw.PixelEllipse(this, spot, ringR, 4.0f, new Color(spotCol.R, spotCol.G, spotCol.B, 0.62f), 2.0f);
		PixelArtDraw.PixelCircle(this, spot, 2.0f + chargeRatio * 3.0f, Colors.White, 2.0f);
	}

	/// <summary>
	/// Draws the active vertical pixel-art fire pillar and focusing beam for the focal burn attack.
	/// </summary>
	/// <param name="lens">Local position of the Magnifier lens.</param>
	/// <param name="fade">Remaining alpha factor from 0 to 1.</param>
	private void DrawFocalBurnPillar(Vector2 lens, float fade)
	{
		Vector2 spot = PixelArtDraw.Snap(ToLocal(_burnSpotWorld), 2.0f);
		PixelArtDraw.PixelBeam(this, lens, spot, new Color(0.65f, 0.96f, 1.0f, 0.75f * fade), new Color(1, 1, 1, fade), 2.0f);

		// Chunky stepped pixel-art burn pillar!
		DrawRect(new Rect2(spot.X - 12.0f, spot.Y - 96.0f, 24.0f, 96.0f), new Color(1.0f, 0.34f, 0.12f, 0.52f * fade), true);
		DrawRect(new Rect2(spot.X - 6.0f, spot.Y - 96.0f, 12.0f, 96.0f), new Color(1.0f, 0.78f, 0.26f, 0.85f * fade), true);
		DrawRect(new Rect2(spot.X - 2.0f, spot.Y - 96.0f, 4.0f, 96.0f), new Color(1.0f, 0.98f, 0.85f, fade), true);
		PixelArtDraw.PixelCircle(this, spot, 12.0f, new Color(1.0f, 0.85f, 0.40f, 0.88f * fade), 2.0f);
	}

	/// <summary>
	/// Draws overhead moonlight gathering rays and the growing energy orb inside the lens.
	/// </summary>
	/// <param name="lens">Local position of the Magnifier lens.</param>
	/// <param name="chargeRatio">Normalized charge progress from 0 to 1.</param>
	/// <param name="heavy">Whether to render heavier gathering rays and a contracting ring.</param>
	private void DrawMoonGatherEffect(Vector2 lens, float chargeRatio, bool heavy)
	{
		int rayHalf = heavy ? 3 : 2;
		for (int i = -rayHalf; i <= rayHalf; i++)
		{
			Vector2 skyStart = lens + new Vector2(i * 19.0f + Mathf.Sin(_time * 7.0f + i) * 3.0f, -96.0f);
			Color rayCol = i % 2 == 0
				? new Color(0.55f, 0.92f, 1.0f, 0.30f + chargeRatio * 0.50f)
				: new Color(0.84f, 0.52f, 1.0f, 0.26f + chargeRatio * 0.45f);
			PixelArtDraw.PixelLine(this, skyStart, lens, rayCol, 2.0f, dashEvery: 2);
		}

		if (heavy)
		{
			float ringR = Mathf.Lerp(26.0f, 10.0f, chargeRatio);
			PixelArtDraw.PixelRing(this, lens, ringR, new Color(0.75f, 0.92f, 1.0f, 0.50f + chargeRatio * 0.45f), 2.0f);
		}

		float orbRadius = Mathf.Lerp(2.0f, heavy ? 10.0f : 8.0f, chargeRatio);
		PixelArtDraw.PixelCircle(this, lens, orbRadius + 2.0f, new Color(0.62f, 0.42f, 1.0f, 0.45f + chargeRatio * 0.35f), 2.0f);
		PixelArtDraw.PixelCircle(this, lens, orbRadius, new Color(0.72f, 0.98f, 1.0f, 0.88f), 2.0f);
		PixelArtDraw.PixelCircle(this, lens, Mathf.Max(2.0f, orbRadius * 0.45f), Colors.White, 2.0f);
	}

	/// <summary>
	/// Draws a telegraph sightline along a pending beam trajectory.
	/// </summary>
	/// <param name="lens">Local origin of the sightline.</param>
	/// <param name="dir">Normalized direction vector of the beam.</param>
	/// <param name="locked">Whether the beam trajectory is locked in.</param>
	/// <param name="index">Index of the beam used to select prism spectrum colors.</param>
	private void DrawSightline(Vector2 lens, Vector2 dir, bool locked, int index)
	{
		Color sightCol;
		if (locked)
		{
			sightCol = ((int)(_time * 36.0f) % 2 == 0)
				? new Color(1.0f, 0.35f, 0.72f, 0.95f)
				: new Color(1.0f, 0.95f, 0.55f, 0.95f);
		}
		else if (_pattern == AttackPattern.PrismFan)
		{
			Color s = PrismSpectrum[index % PrismSpectrum.Length];
			sightCol = new Color(s.R, s.G, s.B, 0.62f);
		}
		else
		{
			sightCol = new Color(0.55f, 0.95f, 1.0f, 0.52f);
		}

		PixelArtDraw.PixelLine(this, lens, lens + dir * BeamLength, sightCol, 2.0f, dashEvery: locked ? 0 : 2);
	}

	/// <summary>
	/// Draws a layered pixel-art prism laser beam extending from the lens.
	/// </summary>
	/// <param name="lens">Local origin of the beam.</param>
	/// <param name="dir">Normalized direction vector of the beam.</param>
	/// <param name="fade">Remaining alpha factor from 0 to 1.</param>
	/// <param name="halfWidth">Configured half-width of the beam.</param>
	/// <param name="outerColor">Outer glow color for the beam edges.</param>
	private void DrawPrismBeam(Vector2 lens, Vector2 dir, float fade, float halfWidth, Color outerColor)
	{
		Vector2 beamEnd = lens + dir * BeamLength;
		Vector2 perp = new Vector2(-dir.Y, dir.X);

		// Crisp stepped pixel-art prism laser beam!
		PixelArtDraw.PixelLine(this, lens + perp * 4.0f, beamEnd + perp * 4.0f, new Color(outerColor.R, outerColor.G, outerColor.B, 0.62f * fade), 2.0f);
		PixelArtDraw.PixelLine(this, lens - perp * 4.0f, beamEnd - perp * 4.0f, new Color(outerColor.R, outerColor.G, outerColor.B, 0.62f * fade), 2.0f);
		PixelArtDraw.PixelLine(this, lens + perp * 2.0f, beamEnd + perp * 2.0f, new Color(1.0f, 0.35f, 0.72f, 0.82f * fade), 2.0f);
		PixelArtDraw.PixelLine(this, lens - perp * 2.0f, beamEnd - perp * 2.0f, new Color(0.32f, 0.95f, 1.0f, 0.85f * fade), 2.0f);
		PixelArtDraw.PixelLine(this, lens, beamEnd, new Color(1.0f, 1.0f, 1.0f, fade), 2.0f);
	}

	/// <summary>
	/// Draws the circular flare burst at the lens while firing beams.
	/// </summary>
	/// <param name="lens">Local position of the Magnifier lens.</param>
	/// <param name="fade">Remaining alpha factor from 0 to 1.</param>
	/// <param name="radius">Outer radius of the lens burst in pixels.</param>
	private void DrawLensBurst(Vector2 lens, float fade, float radius)
	{
		PixelArtDraw.PixelCircle(this, lens, radius, new Color(0.75f, 0.95f, 1.0f, 0.82f * fade), 2.0f);
		PixelArtDraw.PixelCircle(this, lens, radius * 0.5f, new Color(1.0f, 1.0f, 1.0f, fade), 2.0f);
	}
}
