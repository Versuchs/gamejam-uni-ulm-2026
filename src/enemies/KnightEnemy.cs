using Godot;

/// <summary>
/// Melee knight enemy equipped with a breakable frontal shield, shield rush, and heavy cleave shockwave.
/// </summary>
[Tool]
public partial class KnightEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.Knight;

	/// <summary>
	/// Defines the behavioral states of the Knight enemy.
	/// </summary>
	private enum KnightState
	{
		Patrol,
		Chase,
		ShieldRush,
		Windup,
		Slash,
		Recover,
		Staggered
	}

	[ExportGroup("Knight Behavior & Shield")]
	[Export] public string ColorVariantOverride { get; set; } = "";
	[Export] public float PatrolSpeed { get; set; } = 36.0f;
	[Export] public float ChaseSpeed { get; set; } = 74.0f;
	[Export] public float AttackRange { get; set; } = 30.0f;
	[Export] public int SwordDamage { get; set; } = 1;
	[Export] public float WindupDuration { get; set; } = 0.32f;
	[Export] public float SlashDuration { get; set; } = 0.16f;
	[Export] public float RecoverDuration { get; set; } = 0.78f;
	[Export] public bool ShieldBlocksFrontalShots { get; set; } = true;
	[Export] public int ShieldBlockLimit { get; set; } = 3;
	[Export] public float ShieldBrokenDuration { get; set; } = 1.65f;

	// Shield drops during Windup (counter window!), Slash, Recover, and Staggered (Guard Break)!
	public bool IsShieldRaised => ShieldBlocksFrontalShots
		&& _shieldBrokenTimer <= 0.0f
		&& _state != KnightState.Windup
		&& _state != KnightState.Slash
		&& _state != KnightState.Recover
		&& _state != KnightState.Staggered;

	private KnightState _state = KnightState.Patrol;
	private float _facing = 1.0f;
	private float _stateTimer;
	private float _turnCooldown;
	private float _walkBob;
	private float _shieldBlockFlashTimer;
	private float _shieldBrokenTimer;
	private float _shieldDecayTimer;
	private int _blockedShotsCount;
	private float _rushCooldown;
	private bool _isHeavySlash;
	private bool _hitPlayerThisSlash;
	private float _labelTimer;
	private float _animTime;

	private static readonly string[] KnightColors = { "blue", "green", "red", "yellow" };

	private RayCast2D _floorRay;
	private Area2D _swordHitbox;
	private Label _blockLabel;
	private string _colorVariant = "blue";
	private string _currentAnim = "";

	/// <summary>
	/// Returns the vertical offset for the glitched variant label above the knight.
	/// </summary>
	/// <returns>The local Y offset in pixels.</returns>
	protected override float GetGlitchTagY() => -51.0f;

	/// <summary>
	/// Applies glitched stat modifiers, sets up animations, and initializes raycast and sword hitbox references.
	/// </summary>
	protected override void OnEnemyReady()
	{
		if (IsGlitched)
		{
			PatrolSpeed *= 1.15f;
			ChaseSpeed *= 1.18f;
			RecoverDuration *= 0.85f;
		}

		SetupAnimatedKnightSprite();

		_floorRay = GetNodeOrNull<RayCast2D>("FloorRay");
		_swordHitbox = GetNodeOrNull<Area2D>("SwordHitbox");

		if (_swordHitbox != null)
		{
			_swordHitbox.Monitoring = false;
			_swordHitbox.BodyEntered += OnSwordBodyEntered;
		}

		UpdateFacing();
	}

	/// <summary>
	/// Loads the chosen knight color variant sprite sheets and builds its animated sprite frames.
	/// </summary>
	private void SetupAnimatedKnightSprite()
	{
		string chosen = !string.IsNullOrWhiteSpace(ColorVariantOverride)
			? ColorVariantOverride.Trim().ToLowerInvariant()
			: KnightColors[(int)(GD.Randi() % KnightColors.Length)];
		_colorVariant = chosen;

		Texture2D idleTex = GD.Load<Texture2D>($"res://assets/enemies/knights/{chosen}_knight_idle.png");
		Texture2D walkTex = GD.Load<Texture2D>($"res://assets/enemies/knights/{chosen}_knight_walk.png");
		Texture2D attackTex = GD.Load<Texture2D>($"res://assets/enemies/knights/{chosen}_knight_attack.png");
		Texture2D blockTex = GD.Load<Texture2D>($"res://assets/enemies/knights/{chosen}_knight_block.png");
		if (idleTex == null || walkTex == null)
		{
			return;
		}

		var frames = new SpriteFrames();
		if (frames.HasAnimation("default"))
		{
			frames.RemoveAnimation("default");
		}
		AddStripAnimation(frames, "idle", idleTex, 16, 32, 3.5, true);
		AddStripAnimation(frames, "walk", walkTex, 16, 32, 10.0, true);
		if (attackTex != null)
		{
			AddStripAnimation(frames, "attack", attackTex, 32, 32, 13.5, false);
		}
		if (blockTex != null)
		{
			AddStripAnimation(frames, "block", blockTex, 32, 32, 14.0, false);
		}

		AnimSprite ??= GetNodeOrNull<AnimatedSprite2D>("AnimatedSprite2D");
		if (AnimSprite == null)
		{
			AnimSprite = new AnimatedSprite2D
			{
				Name = "AnimatedSprite2D",
				TextureFilter = TextureFilterEnum.Nearest,
				Position = new Vector2(0.0f, -16.0f),
				Scale = SpriteScale
			};
			AddChild(AnimSprite);
		}
		AnimSprite.SpriteFrames = frames;
		AnimSprite.Visible = true;
		AnimSprite.Play("idle");
		_currentAnim = "idle";

		if (Sprite != null)
		{
			Sprite.Visible = false;
		}
	}

	/// <summary>
	/// Slices a horizontal sprite sheet into frames and registers them as an animation.
	/// </summary>
	/// <param name="frames">The target SpriteFrames resource.</param>
	/// <param name="name">The animation name to add.</param>
	/// <param name="sheet">The source sprite sheet texture.</param>
	/// <param name="frameW">Width of each frame in pixels.</param>
	/// <param name="frameH">Height of each frame in pixels.</param>
	/// <param name="fps">Playback speed in frames per second.</param>
	/// <param name="loop">Whether the animation should loop.</param>
	private static void AddStripAnimation(SpriteFrames frames, string name, Texture2D sheet, int frameW, int frameH, double fps, bool loop)
	{
		frames.AddAnimation(name);
		frames.SetAnimationSpeed(name, fps);
		frames.SetAnimationLoopMode(name, loop ? SpriteFrames.LoopMode.Linear : SpriteFrames.LoopMode.None);
		int count = Mathf.Max(1, sheet.GetWidth() / frameW);
		for (int i = 0; i < count; i++)
		{
			var atlas = new AtlasTexture
			{
				Atlas = sheet,
				Region = new Rect2(i * frameW, 0, frameW, frameH)
			};
			frames.AddFrame(name, atlas);
		}
	}

	/// <summary>
	/// Handles incoming damage, blocking frontal attacks with the shield, triggering guard breaks, and applying windup counter bonuses.
	/// </summary>
	/// <param name="amount">The incoming damage amount.</param>
	/// <param name="hitDirection">The incoming hit direction vector.</param>
	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		// Front-facing shield deflects horizontal/diagonal shots from the front,
		// BUT overheats & breaks after ShieldBlockLimit (3) blocked hits!
		if (IsShieldRaised && IsFrontalAttack(hitDirection))
		{
			_blockedShotsCount++;
			_shieldDecayTimer = 3.2f;
			_shieldBlockFlashTimer = 0.28f;
			KnockbackTimer = 0.08f;
			Velocity = new Vector2(-_facing * 48.0f, Velocity.Y);
			if (AnimSprite != null && AnimSprite.SpriteFrames != null && AnimSprite.SpriteFrames.HasAnimation("block"))
			{
				_currentAnim = "block";
				AnimSprite.Play("block");
				AnimSprite.Frame = 0;
			}

			if (_blockedShotsCount >= Mathf.Max(1, ShieldBlockLimit))
			{
				// GUARD BREAK! Shield shatters -> Knight staggered & vulnerable (pixel pips empty, no text!)
				_blockedShotsCount = 0;
				_shieldBrokenTimer = ShieldBrokenDuration;
				_state = KnightState.Staggered;
				_stateTimer = ShieldBrokenDuration;
				Velocity = new Vector2(-_facing * 95.0f, -65.0f);
				CallDeferred(nameof(SpawnShieldBreakBurst));
			}

			QueueRedraw();
			return;
		}

		// Counter-hit bonus when punishing the Knight during its open Windup stance!
		int finalDamage = amount;
		if (_state == KnightState.Windup)
		{
			finalDamage = amount + 1;
		}

		base.TakeDamage(finalDamage, hitDirection);
	}

	/// <summary>
	/// Displays a floating status popup above the knight for the specified duration.
	/// </summary>
	/// <param name="text">The message text to display.</param>
	/// <param name="color">The font color for the popup.</param>
	/// <param name="duration">Display duration in seconds.</param>
	private void ShowStatusPopup(string text, Color color, float duration)
	{
		if (_blockLabel == null)
		{
			return;
		}

		_blockLabel.Text = text;
		_blockLabel.AddThemeColorOverride("font_color", color);
		_blockLabel.Position = new Vector2(-36.0f, -38.0f);
		_blockLabel.Modulate = Colors.White;
		_blockLabel.Visible = true;
		_labelTimer = duration;
	}

	/// <summary>
	/// Spawns a cyan burst effect when the knight's shield shatters from a guard break.
	/// </summary>
	private void SpawnShieldBreakBurst()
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
		fx.Initialize(new Vector2(_facing, -0.5f).Normalized(), 1.55f);
		fx.Modulate = new Color(0.45f, 0.90f, 1.0f, 1.0f);
		parent.AddChild(fx);
		fx.GlobalPosition = GlobalPosition + new Vector2(_facing * 10.0f, -12.0f);
	}

	/// <summary>
	/// Determines whether an incoming attack arrives from in front of the knight's raised shield.
	/// </summary>
	/// <param name="hitDirection">The travel direction of the incoming attack.</param>
	/// <returns>True if the attack strikes the front shield; otherwise, false.</returns>
	private bool IsFrontalAttack(Vector2 hitDirection)
	{
		if (hitDirection == Vector2.Zero)
		{
			return false;
		}

		Vector2 dir = hitDirection.Normalized();
		// Steep top-down shots bypass the front shield
		if (Mathf.Abs(dir.Y) > 0.78f)
		{
			return false;
		}

		// Incoming projectile moving opposite to the knight's facing hits the front shield
		return Mathf.Sign(dir.X) == -Mathf.Sign(_facing);
	}

	/// <summary>
	/// Runs gravity, timers, and the knight's patrol, chase, shield rush, slash, and stagger state machine.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel.Y += Gravity * dt;
		}

		_animTime += dt;
		if (_shieldBrokenTimer > 0.0f)
		{
			_shieldBrokenTimer = Mathf.Max(0.0f, _shieldBrokenTimer - dt);
		}
		if (_shieldDecayTimer > 0.0f)
		{
			_shieldDecayTimer -= dt;
			if (_shieldDecayTimer <= 0.0f)
			{
				_blockedShotsCount = 0;
			}
		}

		if (_turnCooldown > 0.0f)
		{
			_turnCooldown = Mathf.Max(0.0f, _turnCooldown - dt);
		}
		if (_rushCooldown > 0.0f)
		{
			_rushCooldown = Mathf.Max(0.0f, _rushCooldown - dt);
		}

		if (KnockbackTimer > 0.0f)
		{
			if (_swordHitbox != null && _swordHitbox.Monitoring)
			{
				_swordHitbox.Monitoring = false;
			}
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 380.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			return;
		}

		if (_state != KnightState.Slash && _swordHitbox != null && _swordHitbox.Monitoring)
		{
			_swordHitbox.Monitoring = false;
		}

		Node2D player = GetActivePlayer();
		float distToPlayer = player != null ? GlobalPosition.DistanceTo(player.GlobalPosition) : float.MaxValue;
		bool seesPlayer = player != null && distToPlayer <= DetectionRange && Mathf.Abs(player.GlobalPosition.Y - GlobalPosition.Y) <= 64.0f;

		switch (_state)
		{
			case KnightState.Patrol:
				vel.X = _facing * PatrolSpeed;
				if (IsOnFloor() && _turnCooldown <= 0.0f && (IsOnWall() || (_floorRay != null && !_floorRay.IsColliding())))
				{
					_facing = -_facing;
					_turnCooldown = 0.25f;
					UpdateFacing();
				}
				if (seesPlayer)
				{
					_state = KnightState.Chase;
				}
				break;

			case KnightState.Chase:
				if (!seesPlayer)
				{
					_state = KnightState.Patrol;
					break;
				}

				float dx = player.GlobalPosition.X - GlobalPosition.X;
				if (Mathf.Abs(dx) > 4.0f)
				{
					_facing = Mathf.Sign(dx);
					UpdateFacing();
				}

				if (Mathf.Abs(dx) <= AttackRange && Mathf.Abs(player.GlobalPosition.Y - GlobalPosition.Y) <= 26.0f)
				{
					// Close range: randomly choose quick slash vs heavy delayed lunge cleave
					_isHeavySlash = GD.Randf() < 0.42f;
					_state = KnightState.Windup;
					_stateTimer = _isHeavySlash ? WindupDuration * 1.45f : WindupDuration * (float)GD.RandRange(0.82, 1.05);
					vel.X = 0.0f;
				}
				else if (_rushCooldown <= 0.0f && Mathf.Abs(dx) >= 44.0f && Mathf.Abs(dx) <= 98.0f && IsOnFloor() && (_floorRay == null || _floorRay.IsColliding()) && GD.Randf() < 0.03f)
				{
					// Mid range: aggressive Shield Rush to close distance!
					_state = KnightState.ShieldRush;
					_stateTimer = 0.40f;
					_rushCooldown = (float)GD.RandRange(2.4, 3.8);
				}
				else if (_floorRay != null && !_floorRay.IsColliding() && IsOnFloor())
				{
					vel.X = 0.0f;
				}
				else
				{
					vel.X = _facing * ChaseSpeed;
				}
				break;

			case KnightState.ShieldRush:
				_stateTimer -= dt;
				if (_floorRay != null && !_floorRay.IsColliding() && IsOnFloor())
				{
					vel.X = 0.0f;
					_state = KnightState.Chase;
					break;
				}
				vel.X = _facing * (ChaseSpeed * 1.85f);
				if (player != null && Mathf.Abs(player.GlobalPosition.X - GlobalPosition.X) <= AttackRange + 4.0f)
				{
					_isHeavySlash = false;
					_state = KnightState.Windup;
					_stateTimer = WindupDuration * 0.72f;
				}
				else if (_stateTimer <= 0.0f || IsOnWall())
				{
					_state = KnightState.Chase;
				}
				break;

			case KnightState.Windup:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 420.0f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = KnightState.Slash;
					Sfx.AttackEnemy.Play(this, pitch: _isHeavySlash ? 0.7f : 0.85f);
					_stateTimer = _isHeavySlash ? SlashDuration * 1.25f : SlashDuration;
					_hitPlayerThisSlash = false;
					vel.X = _facing * (_isHeavySlash ? 145.0f : 95.0f);
					if (_swordHitbox != null)
					{
						_swordHitbox.Monitoring = true;
					}
					if (_isHeavySlash)
					{
						SpawnGroundShockwave();
					}
					QueueRedraw();
				}
				break;

			case KnightState.Slash:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 360.0f * dt);
				_stateTimer -= dt;
				QueueRedraw();
				if (_stateTimer <= 0.0f)
				{
					if (_swordHitbox != null)
					{
						_swordHitbox.Monitoring = false;
					}
					_state = KnightState.Recover;
					_stateTimer = RecoverDuration * (_isHeavySlash ? 1.15f : (float)GD.RandRange(0.80, 1.12));
					QueueRedraw();
				}
				break;

			case KnightState.Recover:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 400.0f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_state = seesPlayer ? KnightState.Chase : KnightState.Patrol;
				}
				break;

			case KnightState.Staggered:
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 360.0f * dt);
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					_shieldBrokenTimer = 0.0f;
					_state = seesPlayer ? KnightState.Chase : KnightState.Patrol;
					UpdateFacing();
				}
				break;
		}

		Velocity = vel;
		MoveAndSlide();
	}

	/// <summary>
	/// Spawns a ground-skimming shockwave projectile forward during a heavy slash.
	/// </summary>
	private void SpawnGroundShockwave()
	{
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		var wave = new KnightShockwave();
		wave.Initialize(_facing, 168.0f, SwordDamage, 108.0f);
		parent.AddChild(wave);
		wave.GlobalPosition = GlobalPosition + new Vector2(_facing * 14.0f, -4.0f);
	}

	/// <summary>
	/// Updates visual timers, animated sprite playback, pivot alignment, and status color tints.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	protected override void OnEnemyProcess(float dt)
	{
		if (_shieldBlockFlashTimer > 0.0f)
		{
			_shieldBlockFlashTimer = Mathf.Max(0.0f, _shieldBlockFlashTimer - dt);
			QueueRedraw();
		}

		if (_labelTimer > 0.0f)
		{
			_labelTimer = Mathf.Max(0.0f, _labelTimer - dt);
			if (_blockLabel != null)
			{
				_blockLabel.Position += new Vector2(0.0f, -12.0f * dt);
				Color m = _blockLabel.Modulate;
				m.A = Mathf.Clamp(_labelTimer / 0.35f, 0.0f, 1.0f);
				_blockLabel.Modulate = m;
				if (_labelTimer <= 0.0f)
				{
					_blockLabel.Visible = false;
				}
			}
		}

		if (_state == KnightState.Windup || _state == KnightState.Staggered)
		{
			QueueRedraw();
		}

		// Animate the colorful Knight SpriteFrames cleanly & sync attack frames with Windup/Slash!
		if (AnimSprite != null && AnimSprite.Visible)
		{
			bool facingRight = _facing > 0.0f;
			AnimSprite.FlipH = facingRight;

			if (_state == KnightState.Windup || _state == KnightState.Slash)
			{
				if (_currentAnim != "attack" && AnimSprite.SpriteFrames != null && AnimSprite.SpriteFrames.HasAnimation("attack"))
				{
					_currentAnim = "attack";
					AnimSprite.Animation = "attack";
					AnimSprite.Stop();
				}
				if (_state == KnightState.Windup)
				{
					float windupDur = Mathf.Max(0.05f, _isHeavySlash ? WindupDuration * 1.45f : WindupDuration);
					float p = 1.0f - Mathf.Clamp(_stateTimer / windupDur, 0.0f, 1.0f);
					AnimSprite.Frame = p < 0.5f ? 0 : 1;
				}
				else
				{
					float slashDur = Mathf.Max(0.04f, _isHeavySlash ? SlashDuration * 1.25f : SlashDuration);
					float p = 1.0f - Mathf.Clamp(_stateTimer / slashDur, 0.0f, 1.0f);
					AnimSprite.Frame = Mathf.Clamp(2 + (int)(p * 4.0f), 2, 5);
				}
			}
			else
			{
				string desiredAnim;
				if (_shieldBlockFlashTimer > 0.0f || _state == KnightState.ShieldRush)
				{
					desiredAnim = "block";
				}
				else if (Mathf.Abs(Velocity.X) > 6.0f && IsOnFloor())
				{
					desiredAnim = "walk";
				}
				else
				{
					desiredAnim = "idle";
				}

				if (desiredAnim != _currentAnim && AnimSprite.SpriteFrames != null && AnimSprite.SpriteFrames.HasAnimation(desiredAnim))
				{
					_currentAnim = desiredAnim;
					AnimSprite.Play(desiredAnim);
				}
			}

			// Exact zero-jitter pivot alignment via Position (NEVER Offset, because FlipH mirrors Offset in Godot!)
			bool isWideAnim = _currentAnim == "attack" || _currentAnim == "block";
			float pivotX = isWideAnim ? (facingRight ? 7.0f : -7.0f) : 0.0f;
			AnimSprite.Offset = Vector2.Zero;

			if (_state == KnightState.Staggered)
			{
				float shake = ((int)(_animTime * 42.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.2f;
				AnimSprite.Position = new Vector2(pivotX + shake, -16.0f);
			}
			else
			{
				AnimSprite.Position = new Vector2(pivotX, -16.0f);
			}

			if (HitFlashTimer <= 0.0f)
			{
				if (_state == KnightState.Staggered)
				{
					AnimSprite.Modulate = new Color(1.45f, 0.72f, 0.58f, 1.0f);
				}
				else if (_shieldBlockFlashTimer > 0.0f)
				{
					AnimSprite.Modulate = new Color(0.85f, 1.25f, 1.55f, 1.0f);
				}
				else if (_state == KnightState.Windup)
				{
					AnimSprite.Modulate = new Color(1.55f, 1.42f, 0.85f, 1.0f);
				}
				else
				{
					AnimSprite.Modulate = GetDefaultModulate();
				}
			}

			QueueRedraw();
			return;
		}

		if (Sprite == null)
		{
			return;
		}

		if (Mathf.Abs(Velocity.X) > 6.0f && IsOnFloor())
		{
			_walkBob += dt * 9.0f;
			Sprite.Position = SpriteOffset + new Vector2(0.0f, Mathf.Sin(_walkBob) * 0.9f);
		}
		else if (_state == KnightState.Staggered)
		{
			float shake = ((int)(_animTime * 42.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.2f;
			Sprite.Position = SpriteOffset + new Vector2(shake, 0.0f);
		}
		else
		{
			Sprite.Position = SpriteOffset;
		}

		if (HitFlashTimer <= 0.0f)
		{
			if (_state == KnightState.Staggered)
			{
				Sprite.Modulate = new Color(1.45f, 0.72f, 0.58f, 1.0f);
			}
			else if (_shieldBlockFlashTimer > 0.0f)
			{
				Sprite.Modulate = new Color(0.85f, 1.25f, 1.55f, 1.0f);
			}
			else if (_state == KnightState.Windup)
			{
				Sprite.Modulate = new Color(1.55f, 1.42f, 0.85f, 1.0f);
			}
			else
			{
				Sprite.Modulate = GetDefaultModulate();
			}
		}
	}

	/// <summary>
	/// Draws shield durability pips, stagger stars, windup glint, block sparks, and slash arcs.
	/// </summary>
	public override void _Draw()
	{
		if (Engine.IsEditorHint() || IsDying)
		{
			return;
		}

		// Borderless pixel-art Shield Durability Pips sitting cleanly above the HP bar (no frame!)
		if (ShieldBlocksFrontalShots && (_blockedShotsCount > 0 || _shieldBrokenTimer > 0.0f || _shieldBlockFlashTimer > 0.0f || IsShieldRaised))
		{
			int total = Mathf.Max(1, ShieldBlockLimit);
			int remaining = _shieldBrokenTimer > 0.0f ? 0 : Mathf.Clamp(total - _blockedShotsCount, 0, total);
			float spacing = 6.0f;
			float startX = -((total - 1) * spacing) * 0.5f;
			float pipY = -41.0f;

			for (int i = 0; i < total; i++)
			{
				float px = Mathf.Floor(startX + i * spacing);
				Color fill;
				if (i < remaining)
				{
					bool lowBlink = remaining == 1 && ((int)(_animTime * 16.0f) % 2 == 0);
					fill = remaining == 1
						? (lowBlink ? new Color(1.0f, 0.38f, 0.22f, 1.0f) : new Color(1.0f, 0.78f, 0.28f, 1.0f))
						: new Color(0.38f, 0.92f, 1.0f, 1.0f);
				}
				else
				{
					fill = new Color(0.18f, 0.20f, 0.28f, 0.75f);
				}

				DrawRect(new Rect2(px - 2.0f, pipY - 2.0f, 4.0f, 4.0f), fill, true);
			}
		}

		// Staggered / Shield Broken pixel dizzy stars above head!
		if (_state == KnightState.Staggered)
		{
			Vector2 head = new Vector2(0.0f, -30.0f);
			for (int i = 0; i < 3; i++)
			{
				float a = _animTime * 6.5f + i * (Mathf.Tau / 3.0f);
				Vector2 star = head + new Vector2(Mathf.Cos(a) * 8.0f, Mathf.Sin(a) * 2.5f);
				PixelArtDraw.Plot(this, star.X, star.Y, new Color(1.0f, 0.88f, 0.35f, 0.95f), 2.0f);
			}
		}

		// Pixel-art Counter Window glint while Knight lifts sword during Windup!
		if (_state == KnightState.Windup)
		{
			float pulse = 0.6f + 0.4f * Mathf.Sin(_animTime * 30.0f);
			Vector2 glint = new Vector2(_facing * 6.0f, -24.0f);
			Color glintCol = _isHeavySlash
				? new Color(1.0f, 0.48f, 0.22f, pulse)
				: new Color(1.0f, 0.94f, 0.42f, pulse);
			PixelArtDraw.PixelCrossSpark(this, glint, 2, glintCol, Colors.White, 2.0f);
		}

		// Pixel-art metallic shield deflection spark when blocking a shot!
		if (_shieldBlockFlashTimer > 0.0f)
		{
			float ratio = Mathf.Clamp(_shieldBlockFlashTimer / 0.28f, 0.0f, 1.0f);
			Vector2 shieldPos = new Vector2(_facing * 10.0f, -14.0f);
			float startA = _facing > 0.0f ? -0.95f : Mathf.Pi - 0.95f;
			float endA = _facing > 0.0f ? 0.95f : Mathf.Pi + 0.95f;
			Color arcCol = _blockedShotsCount >= ShieldBlockLimit - 1
				? new Color(1.0f, 0.62f, 0.22f, ratio)
				: new Color(0.45f, 0.85f, 1.0f, ratio);
			PixelArtDraw.PixelArc(this, shieldPos, 11.0f, startA, endA, arcCol, 2.0f);
			PixelArtDraw.PixelCrossSpark(this, shieldPos, 1, arcCol, new Color(1, 1, 1, ratio), 2.0f);
		}

		if (_state != KnightState.Slash)
		{
			return;
		}

		float progress = 1.0f - Mathf.Clamp(_stateTimer / Mathf.Max(0.01f, SlashDuration), 0.0f, 1.0f);
		float alpha = 1.0f - progress * 0.7f;
		Vector2 center = new Vector2(_facing * 12.0f, -14.0f);
		float startAngle = _facing > 0.0f ? -1.10f : Mathf.Pi - 1.10f;
		float endAngle = _facing > 0.0f ? 1.00f : Mathf.Pi + 1.00f;

		PixelArtDraw.PixelArc(this, center, _isHeavySlash ? 18.0f : 15.0f, startAngle, endAngle, new Color(0.75f, 0.92f, 1.0f, alpha * 0.92f), 2.0f);
		PixelArtDraw.PixelArc(this, center, _isHeavySlash ? 16.0f : 13.0f, startAngle, endAngle, new Color(1.0f, 1.0f, 1.0f, alpha), 2.0f);
	}

	/// <summary>
	/// Mirrors the knight's sprites, ledge-check raycast, and sword hitbox to match its facing direction.
	/// </summary>
	private void UpdateFacing()
	{
		if (Sprite != null)
		{
			Sprite.FlipH = _facing < 0.0f;
		}
		if (AnimSprite != null)
		{
			AnimSprite.FlipH = _facing > 0.0f;
		}

		if (_floorRay != null)
		{
			_floorRay.Position = new Vector2(_facing * 11.0f, -4.0f);
		}

		if (_swordHitbox != null)
		{
			_swordHitbox.Position = new Vector2(_facing * 16.0f, -13.0f);
		}
	}

	/// <summary>
	/// Damages the player when struck by the active sword hitbox during a slash.
	/// </summary>
	/// <param name="body">The body that entered the sword hitbox.</param>
	private void OnSwordBodyEntered(Node2D body)
	{
		if (_hitPlayerThisSlash || body == null)
		{
			return;
		}

		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}

		_hitPlayerThisSlash = true;
		DealDamageToPlayer(health, SwordDamage, new Vector2(_facing, -0.8f).Normalized());
	}
}

/// <summary>
/// Ground-skimming spark shockwave launched by the Knight's heavy cleave — jump over it!
/// </summary>
public partial class KnightShockwave : Area2D
{
	private float _dirX = 1.0f;
	private float _speed = 168.0f;
	private int _damage = 1;
	private float _maxDistance = 108.0f;
	private float _traveled;
	private float _time;
	private bool _hitPlayer;

	/// <summary>
	/// Configures the shockwave's travel direction, speed, damage, and maximum distance.
	/// </summary>
	/// <param name="dirX">Horizontal travel direction sign.</param>
	/// <param name="speed">Movement speed in pixels per second.</param>
	/// <param name="damage">Damage dealt to the player on hit.</param>
	/// <param name="maxDistance">Maximum travel distance before despawning.</param>
	public void Initialize(float dirX, float speed, int damage, float maxDistance)
	{
		_dirX = dirX >= 0.0f ? 1.0f : -1.0f;
		_speed = speed;
		_damage = damage;
		_maxDistance = maxDistance;
	}

	/// <summary>
	/// Sets up collision layers, hitbox shape, and collision callbacks for the shockwave.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 5;
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitorable = false;

		var shape = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(12.0f, 8.0f) }
		};
		AddChild(shape);
		BodyEntered += OnBodyEntered;
	}

	/// <summary>
	/// Advances the shockwave horizontally and frees it after traveling its maximum distance.
	/// </summary>
	/// <param name="delta">Elapsed physics frame time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		float step = _speed * dt;
		GlobalPosition += new Vector2(_dirX * step, 0.0f);
		_traveled += step;

		if (_traveled >= _maxDistance)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Queues a redraw each frame to update the fading shockwave visual.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		QueueRedraw();
	}

	/// <summary>
	/// Damages the player or frees the shockwave upon colliding with solid terrain.
	/// </summary>
	/// <param name="body">The body that entered the shockwave area.</param>
	private void OnBodyEntered(Node2D body)
	{
		if (body == null || body.IsInGroup("enemy"))
		{
			return;
		}

		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null && !_hitPlayer)
		{
			_hitPlayer = true;
			health.TakeDamage(_damage, new Vector2(_dirX, -0.9f).Normalized());
			QueueFree();
			return;
		}

		if (body is StaticBody2D || body is TileMapLayer)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Draws the stepped pixel-art ground shockwave crest.
	/// </summary>
	public override void _Draw()
	{
		float fade = 1.0f - Mathf.Clamp(_traveled / Mathf.Max(1.0f, _maxDistance), 0.0f, 1.0f) * 0.65f;
		Color outer = new Color(0.45f, 0.90f, 1.0f, 0.92f * fade);
		Color core = new Color(1.0f, 1.0f, 1.0f, fade);
		DrawRect(new Rect2(-8.0f, 2.0f, 16.0f, 2.0f), outer, true);
		DrawRect(new Rect2(_dirX > 0 ? -4.0f : -6.0f, 0.0f, 10.0f, 2.0f), outer, true);
		DrawRect(new Rect2(_dirX > 0 ? 0.0f : -4.0f, -2.0f, 6.0f, 2.0f), outer, true);
		DrawRect(new Rect2(_dirX > 0 ? 2.0f : -4.0f, -4.0f, 4.0f, 2.0f), core, true);
		DrawRect(new Rect2(-4.0f, 2.0f, 10.0f, 2.0f), core, true);
	}
}
