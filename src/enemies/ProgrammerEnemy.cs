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
	[Export] public float RageChargeDuration { get; set; } = 0.72f;
	[Export] public float ProjectileSpeed { get; set; } = 128.0f;
	[Export] public PackedScene CodeProjectileScene { get; set; }

	[Export]
	public string[] DangerousSnippets { get; set; } = new[]
	{
		"doesDamage=true",
		"for(i<3) dmg()",
		"gravity=-0.2 //levitate",
		"input*=-1 //invert",
		"if(bug){delete();crash();}",
		"speed*=0.5 //slow",
		"while(bug) hit()"
	};

	[Export]
	public string[] CloseRangeDebuffSnippets { get; set; } = new[]
	{
		"input*=-1 //invert",
		"gravity=-0.2 //levitate",
		"speed*=0.5 //slow"
	};

	[Export]
	public string[] HarmlessSnippets { get; set; } = new[]
	{
		"doesDamage=false",
		"hp+=1 //oops! heal",
		"// safe: dmg=0"
	};

	public bool IsEnraged => CurrentHp > 0 && CurrentHp <= MaxHp / 2;

	private float _fireTimer;
	private float _chargeTimer;
	private float _burstFollowupTimer;
	private bool _isCharging;
	private float _facing = -1.0f;
	private float _animTime;
	private Vector2 _lockedAimDir = Vector2.Left;
	private RayCast2D _floorRay;
	private Label _rageLabel;

	protected override void OnEnemyReady()
	{
		_floorRay = GetNodeOrNull<RayCast2D>("FloorRay");
		_rageLabel = GetNodeOrNull<Label>("RageLabel");
		CodeProjectileScene ??= GD.Load<PackedScene>("res://scenes/enemies/CodeProjectile.tscn");
		_fireTimer = FireInterval * 0.55f;
		if (_rageLabel != null)
		{
			_rageLabel.Visible = false;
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
			// Stand ground and furiously type/charge up the 3-way Rage Volley!
			vel.X = Mathf.MoveToward(vel.X, 0.0f, 420.0f * dt);
			_chargeTimer -= dt;
			Vector2 muzzlePos = GlobalPosition + new Vector2(_facing * 12.0f, -14.0f);
			_lockedAimDir = ((player.GlobalPosition + new Vector2(0.0f, -4.0f)) - muzzlePos).Normalized();

			if (_chargeTimer <= 0.0f)
			{
				_isCharging = false;
				_fireTimer = RageFireInterval;
				FireRageTripleVolley(_lockedAimDir);
			}
		}
		else
		{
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
					FireSingleCodeSnippet(toPlayer, dist);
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
					FireSingleCodeSnippet(toPlayer, dist);
					// 35% chance in mid/far range to fire a quick 2-line code burst!
					if (dist >= 75.0f && GD.Randf() < 0.35f)
					{
						_burstFollowupTimer = 0.28f;
					}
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
	}

	private void FireRageTripleVolley(Vector2 centerDir)
	{
		if (CodeProjectileScene == null || DangerousSnippets == null || DangerousSnippets.Length == 0)
		{
			return;
		}

		Vector2 muzzlePos = GlobalPosition + new Vector2(_facing * 12.0f, -14.0f);
		float baseAngle = centerDir.Angle();
		float spread = (float)GD.RandRange(0.22, 0.32);
		float[] angleOffsets = { -spread, 0.0f, spread };

		// Exactly ONE of the 3 simultaneous attacks is harmless/oops-heal, the other TWO are dangerous!
		int harmlessLane = (int)(GD.Randi() % 3);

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

		// Contracting charge ring + glowing energy orb at laptop screen!
		float outerR = Mathf.Lerp(20.0f, 5.0f, progress);
		DrawArc(laptopPos, outerR, 0.0f, Mathf.Tau, 20, new Color(1.0f, 0.42f, 0.35f, 0.35f + progress * 0.55f), 1.6f);
		DrawCircle(laptopPos, 2.5f + progress * 4.5f, new Color(1.0f, 0.82f, 0.35f, 0.45f + progress * 0.45f));
		DrawCircle(laptopPos, 1.5f + progress * 2.0f, Colors.White);

		// Faint 3-lane preview rays showing the incoming triple spread!
		float baseAngle = _lockedAimDir.Angle();
		float[] offsets = { -0.26f, 0.0f, 0.26f };
		foreach (float off in offsets)
		{
			Vector2 d = Vector2.FromAngle(baseAngle + off);
			DrawLine(laptopPos, laptopPos + d * (24.0f + progress * 28.0f), new Color(1.0f, 0.55f, 0.40f, 0.25f + progress * 0.40f), 1.0f);
		}
	}
}
