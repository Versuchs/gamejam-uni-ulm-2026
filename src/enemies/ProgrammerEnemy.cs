using Godot;

[Tool]
public partial class ProgrammerEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.Programmer;

	[ExportGroup("Programmer Behavior")]
	[Export] public float MoveSpeed { get; set; } = 44.0f;
	[Export] public float PreferredRange { get; set; } = 115.0f;
	[Export] public float FireInterval { get; set; } = 1.80f;
	[Export] public float RageFireInterval { get; set; } = 1.45f;
	[Export] public float RageChargeDuration { get; set; } = 0.78f;
	[Export] public float ProjectileSpeed { get; set; } = 108.0f;
	[Export] public PackedScene CodeProjectileScene { get; set; }

	[Export]
	public string[] DangerousSnippets { get; set; } = new[]
	{
		"dmg=true",
		"for(i)dmg",
		"float()",
		"invert()",
		"del();crash();",
		"slow()",
		"while()hit"
	};

	[Export]
	public string[] CloseRangeDebuffSnippets { get; set; } = new[]
	{
		"invert()",
		"float()",
		"slow()"
	};

	[Export]
	public string[] HarmlessSnippets { get; set; } = new[]
	{
		"dmg=false",
		"heal(1)",
		"//safe"
	};

	public bool IsEnraged => CurrentHp > 0 && CurrentHp <= MaxHp / 2;

	private float _fireTimer;
	private float _chargeTimer;
	private float _burstFollowupTimer;
	private bool _isCharging;
	private bool _isLaptopAttacking;
	private bool _laptopShotFired;
	private float _laptopAnimTimer;
	private float _laptopCloseTimer;
	private Vector2 _pendingShotToPlayer;
	private float _pendingShotDist;
	private string _currentAnim = "";
	private float _facing = -1.0f;
	private float _animTime;
	private Vector2 _lockedAimDir = Vector2.Left;
	private RayCast2D _floorRay;
	private Label _rageLabel;

	protected override void OnEnemyReady()
	{
		SetupAnimatedProgrammerSprite();
		_floorRay = GetNodeOrNull<RayCast2D>("FloorRay");
		_rageLabel = GetNodeOrNull<Label>("RageLabel");
		CodeProjectileScene ??= GD.Load<PackedScene>("res://scenes/enemies/CodeProjectile.tscn");
		_fireTimer = FireInterval * 0.55f;
		if (_rageLabel != null)
		{
			_rageLabel.Visible = false;
		}
	}

	private void SetupAnimatedProgrammerSprite()
	{
		Texture2D idleTex = GD.Load<Texture2D>("res://assets/enemies/programmer_idle.png");
		Texture2D walkTex = GD.Load<Texture2D>("res://assets/enemies/programmer_walk.png");
		Texture2D attackTex = GD.Load<Texture2D>("res://assets/enemies/programmer_attack.png");
		if (idleTex == null || walkTex == null)
		{
			return;
		}

		var frames = new SpriteFrames();
		if (frames.HasAnimation("default"))
		{
			frames.RemoveAnimation("default");
		}
		AddStripAnim(frames, "idle", idleTex, 16, 32, 3.5, true);
		AddStripAnim(frames, "walk", walkTex, 16, 32, 9.5, true);
		if (attackTex != null)
		{
			AddStripAnim(frames, "attack", attackTex, 32, 32, 12.0, false);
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

	private static void AddStripAnim(SpriteFrames frames, string name, Texture2D sheet, int frameW, int frameH, double fps, bool loop)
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

	protected override Color GetDefaultModulate()
	{
		return IsEnraged ? new Color(1.28f, 0.78f, 0.82f, 1.0f) : Colors.White;
	}

	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_animTime += dt;
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel.Y += Gravity * dt;
		}

		if (KnockbackTimer > 0.0f)
		{
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 360.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			return;
		}

		Node2D player = GetActivePlayer();
		if (player == null)
		{
			_isCharging = false;
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 320.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			UpdateVisualState();
			return;
		}

		Vector2 toPlayer = player.GlobalPosition - GlobalPosition;
		float dist = toPlayer.Length();
		if (dist > DetectionRange)
		{
			_isCharging = false;
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 320.0f * dt);
			Velocity = vel;
			MoveAndSlide();
			UpdateVisualState();
			return;
		}

		if (Mathf.Abs(toPlayer.X) > 4.0f)
		{
			_facing = Mathf.Sign(toPlayer.X);
			if (Sprite != null)
			{
				Sprite.FlipH = _facing < 0.0f;
			}
			if (_floorRay != null)
			{
				_floorRay.Position = new Vector2(_facing * 10.0f, -4.0f);
			}
		}

		if (_isCharging)
		{
			// Stand ground with laptop wide open and furiously charge up the 3-way Rage Volley!
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 420.0f * dt);
			_chargeTimer -= dt;
			Vector2 muzzlePos = GlobalPosition + new Vector2(_facing * 12.0f, -14.0f);
			_lockedAimDir = ((player.GlobalPosition + new Vector2(0.0f, -4.0f)) - muzzlePos).Normalized();

			if (_chargeTimer <= 0.0f)
			{
				_isCharging = false;
				_laptopCloseTimer = 0.22f;
				_fireTimer = RageFireInterval;
				FireRageTripleVolley(_lockedAimDir);
			}
		}
		else if (_isLaptopAttacking)
		{
			// Open laptop (frames 0..4), fire code right at open laptop frame 4, then close laptop (frames 5..6)!
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 380.0f * dt);
			_laptopAnimTimer += dt;
			_pendingShotToPlayer = toPlayer;
			_pendingShotDist = dist;

			if (!_laptopShotFired && _laptopAnimTimer >= 0.30f)
			{
				_laptopShotFired = true;
				FireSingleCodeSnippet(_pendingShotToPlayer, _pendingShotDist);
			}

			if (_laptopAnimTimer >= 0.54f)
			{
				_isLaptopAttacking = false;
				if (dist >= 75.0f && GD.Randf() < 0.35f)
				{
					_burstFollowupTimer = 0.24f;
				}
			}
		}
		else
		{
			if (_laptopCloseTimer > 0.0f)
			{
				_laptopCloseTimer = Mathf.Max(0.0f, _laptopCloseTimer - dt);
			}

			float speed = IsEnraged ? MoveSpeed * 1.25f : MoveSpeed;
			float absDx = Mathf.Abs(toPlayer.X);
			if (absDx > PreferredRange + 24.0f && (_floorRay == null || _floorRay.IsColliding()))
			{
				vel.X = _facing * speed;
			}
			else if (absDx < PreferredRange - 45.0f)
			{
				vel.X = -_facing * (speed * 0.75f);
			}
			else
			{
				vel.X = Mathf.MoveToward(vel.X, 0.0f, 320.0f * dt);
			}

			if (_burstFollowupTimer > 0.0f)
			{
				_burstFollowupTimer -= dt;
				if (_burstFollowupTimer <= 0.0f)
				{
					_isLaptopAttacking = true;
					_laptopShotFired = false;
					_laptopAnimTimer = 0.16f; // Quick re-open for followup burst
				}
			}

			_fireTimer -= dt;
			if (_fireTimer <= 0.0f)
			{
				if (IsEnraged)
				{
					_isCharging = true;
					_chargeTimer = RageChargeDuration * (float)GD.RandRange(0.88, 1.10);
				}
				else
				{
					_fireTimer = FireInterval * (float)GD.RandRange(0.82, 1.18);
					_isLaptopAttacking = true;
					_laptopShotFired = false;
					_laptopAnimTimer = 0.0f;
				}
			}
		}

		Velocity = vel;
		MoveAndSlide();
		UpdateVisualState();
	}

	private void UpdateVisualState()
	{
		if (_rageLabel != null)
		{
			_rageLabel.Visible = IsEnraged;
			if (IsEnraged)
			{
				_rageLabel.Text = _isCharging ? "COMPILING x3!" : "RAGE!";
			}
		}

		if (AnimSprite != null && AnimSprite.Visible)
		{
			bool facingRight = _facing > 0.0f;
			AnimSprite.FlipH = facingRight;

			if (_isCharging || _isLaptopAttacking || _laptopCloseTimer > 0.0f)
			{
				if (_currentAnim != "attack")
				{
					_currentAnim = "attack";
					AnimSprite.Animation = "attack";
					AnimSprite.Stop();
				}

				int frameIdx;
				if (_isCharging)
				{
					float chargeProg = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.05f, RageChargeDuration), 0.0f, 1.0f);
					// Open laptop from 0 -> 4 and hold wide open at frame 4 while charging!
					frameIdx = chargeProg < 0.35f ? Mathf.Clamp((int)(chargeProg / 0.35f * 4.0f), 0, 4) : 4;
				}
				else if (_isLaptopAttacking)
				{
					// Smoothly scrub frames 0..6 (open -> shoot at 4 -> close)
					frameIdx = Mathf.Clamp((int)(_laptopAnimTimer / 0.54f * 7.0f), 0, 6);
				}
				else
				{
					// Closing laptop after Rage volley (frames 5 -> 6)
					frameIdx = _laptopCloseTimer > 0.11f ? 5 : 6;
				}

				AnimSprite.Frame = frameIdx;
				float jitter = _isCharging ? (((int)(_animTime * 48.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.2f) : 0.0f;
				AnimSprite.Offset = Vector2.Zero;
				AnimSprite.Position = new Vector2((facingRight ? 8.0f : -8.0f) + jitter, -16.0f);
			}
			else
			{
				string desired = Mathf.Abs(Velocity.X) > 6.0f ? "walk" : "idle";
				if (_currentAnim != desired)
				{
					_currentAnim = desired;
					AnimSprite.Play(desired);
				}
				AnimSprite.Offset = Vector2.Zero;
				AnimSprite.Position = new Vector2(0.0f, -16.0f);
			}

			if (HitFlashTimer <= 0.0f)
			{
				if (_isCharging)
				{
					float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 28.0f);
					AnimSprite.Modulate = new Color(1.45f, 0.75f + pulse * 0.55f, 0.65f, 1.0f);
				}
				else
				{
					AnimSprite.Modulate = GetDefaultModulate();
				}
			}

			QueueRedraw();
			return;
		}

		if (Sprite != null)
		{
			if (_isCharging)
			{
				// Rapid furious typing jitter + bright charging flash!
				float jitter = ((int)(_animTime * 48.0f) % 2 == 0 ? 1.0f : -1.0f) * 1.3f;
				Sprite.Offset = new Vector2(jitter, 0.0f);
				if (HitFlashTimer <= 0.0f)
				{
					float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 28.0f);
					Sprite.Modulate = new Color(1.45f, 0.75f + pulse * 0.55f, 0.65f, 1.0f);
				}
			}
			else
			{
				Sprite.Offset = Vector2.Zero;
				if (HitFlashTimer <= 0.0f)
				{
					Sprite.Modulate = _fireTimer <= 0.28f
						? new Color(0.85f, 1.45f, 1.05f, 1.0f)
						: GetDefaultModulate();
				}
			}
		}

		QueueRedraw();
	}

	private void FireSingleCodeSnippet(Vector2 toPlayer, float distToPlayer)
	{
		if (CodeProjectileScene == null || DangerousSnippets == null || DangerousSnippets.Length == 0)
		{
			return;
		}

		string snippet;
		// Close range: 65% chance to panic-fire a CC debuff (invert/levitate/slow)!
		if (distToPlayer < 72.0f && CloseRangeDebuffSnippets != null && CloseRangeDebuffSnippets.Length > 0 && GD.Randf() < 0.65f)
		{
			snippet = CloseRangeDebuffSnippets[GD.Randi() % CloseRangeDebuffSnippets.Length];
		}
		else if (HarmlessSnippets != null && HarmlessSnippets.Length > 0 && GD.Randf() < 0.16f)
		{
			snippet = HarmlessSnippets[GD.Randi() % HarmlessSnippets.Length];
		}
		else
		{
			snippet = DangerousSnippets[GD.Randi() % DangerousSnippets.Length];
		}

		Vector2 muzzlePos = GlobalPosition + new Vector2(_facing * 12.0f, -14.0f);
		Vector2 aimDir = ((GlobalPosition + toPlayer + new Vector2(0.0f, -4.0f)) - muzzlePos).Normalized();
		SpawnCodeProjectile(snippet, aimDir, muzzlePos, ProjectileSpeed);
		Sfx.ProgrammerAttack.Play(this);
	}

	private void FireRageTripleVolley(Vector2 centerDir)
	{
		if (CodeProjectileScene == null || DangerousSnippets == null || DangerousSnippets.Length == 0)
		{
			return;
		}

		Vector2 muzzlePos = GlobalPosition + new Vector2(_facing * 12.0f, -14.0f);
		float baseAngle = centerDir.Angle();
		float spread = (float)GD.RandRange(0.30, 0.40);
		float[] angleOffsets = { -spread, 0.0f, spread };

		// Exactly ONE of the 3 simultaneous attacks is harmless/oops-heal, the other TWO are dangerous!
		int harmlessLane = (int)(GD.Randi() % 3);
		Sfx.ProgrammerAttack.Play(this, pitch: 0.9f);

		for (int i = 0; i < 3; i++)
		{
			string snippet;
			if (i == harmlessLane && HarmlessSnippets != null && HarmlessSnippets.Length > 0)
			{
				snippet = HarmlessSnippets[GD.Randi() % HarmlessSnippets.Length];
			}
			else
			{
				snippet = DangerousSnippets[GD.Randi() % DangerousSnippets.Length];
			}

			Vector2 dir = Vector2.FromAngle(baseAngle + angleOffsets[i]);
			SpawnCodeProjectile(snippet, dir, muzzlePos, ProjectileSpeed * (float)GD.RandRange(1.02, 1.14));
		}
	}

	private void SpawnCodeProjectile(string snippet, Vector2 direction, Vector2 muzzlePos, float speed)
	{
		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var proj = CodeProjectileScene.Instantiate<CodeProjectile>();
		proj.Initialize(snippet, direction, this, speed);
		worldParent.AddChild(proj);
		proj.GlobalPosition = muzzlePos;
	}

	public override void _Draw()
	{
		if (Engine.IsEditorHint() || !_isCharging)
		{
			return;
		}

		float progress = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.01f, RageChargeDuration), 0.0f, 1.0f);
		Vector2 laptopPos = new Vector2(_facing * 10.0f, -13.0f);

		// Pixel-art contracting charge ring + glowing pixel orb at open laptop!
		float outerR = Mathf.Lerp(18.0f, 4.0f, progress);
		PixelArtDraw.PixelRing(this, laptopPos, outerR, new Color(1.0f, 0.42f, 0.35f, 0.45f + progress * 0.50f), 2.0f);
		PixelArtDraw.PixelCircle(this, laptopPos, 2.0f + progress * 4.0f, new Color(1.0f, 0.82f, 0.35f, 0.70f + progress * 0.30f), 2.0f);
		PixelArtDraw.Plot(this, laptopPos.X, laptopPos.Y, Colors.White, 2.0f);

		// Crisp dashed pixel 3-lane preview rays showing the incoming triple spread!
		float baseAngle = _lockedAimDir.Angle();
		float[] offsets = { -0.34f, 0.0f, 0.34f };
		foreach (float off in offsets)
		{
			Vector2 d = Vector2.FromAngle(baseAngle + off);
			PixelArtDraw.PixelLine(this, laptopPos, laptopPos + d * (22.0f + progress * 24.0f), new Color(1.0f, 0.55f, 0.40f, 0.35f + progress * 0.42f), 2.0f, dashEvery: 2);
		}
	}
}
