using Godot;

/// <summary>
/// A smaller deployable Firewall turret placed by the Firewall Boss.
/// Locks onto one horizontal direction (left or right) and fires directional
/// flame bolts at regular intervals until destroyed by the player or expired.
/// </summary>
public partial class MiniFirewallTurret : CharacterBody2D, IDamageable
{
	private const string DefaultFirewallTexturePath = "res://assets/enemies/firewall/firewall.png";
	private const string DefaultHitEffectPath = "res://scenes/player/HitEffect.tscn";

	/// <summary>
	/// Emitted when the player destroys this turret so the parent boss can receive backfire damage.
	/// </summary>
	/// <param name="turretWorldPos">World position where the turret was destroyed.</param>
	[Signal]
	public delegate void DestroyedByPlayerEventHandler(Vector2 turretWorldPos);

	[Export] public int MaxHp { get; set; } = 4;
	[Export] public int BoltDamage { get; set; } = 1;
	[Export] public int ContactDamage { get; set; } = 1;
	[Export] public float BoltSpeed { get; set; } = 152.0f;
	[Export] public float BoltMaxRange { get; set; } = 250.0f;
	[Export] public float FireInterval { get; set; } = 1.45f;
	[Export] public float ChargeDuration { get; set; } = 0.36f;
	[Export] public float SpawnDeployDuration { get; set; } = 0.50f;
	[Export] public float Lifetime { get; set; } = 12.0f;

	public float ShootDirection { get; private set; } = -1.0f;
	public int CurrentHp { get; private set; }

	private Texture2D _texture;
	private PackedScene _hitEffectScene;
	private Sprite2D _sprite;
	private Area2D _contactHitbox;
	private ColorRect _hpBg;
	private ColorRect _hpFill;

	private float _gravity;
	private float _elapsed;
	private float _deployTimer;
	private float _fireTimer;
	private float _chargeTimer;
	private bool _isCharging;
	private float _hitFlashTimer;
	private PlayerHealth _overlappingPlayer;

	/// <summary>
	/// Configures the turret's firing direction, texture, and overheated stats.
	/// </summary>
	/// <param name="shootDirectionX">Horizontal firing direction sign.</param>
	/// <param name="texture">Optional texture override for the turret sprite.</param>
	/// <param name="overheated">Whether to boost fire rate and bolt speed for the overheated phase.</param>
	public void Initialize(float shootDirectionX, Texture2D texture = null, bool overheated = false)
	{
		ShootDirection = shootDirectionX >= 0.0f ? 1.0f : -1.0f;
		_texture = texture;
		if (overheated)
		{
			FireInterval = 1.18f;
			BoltSpeed = 168.0f;
		}
	}

	/// <summary>
	/// Initializes physics settings, collision exceptions, child visuals, and deploy timers.
	/// </summary>
	public override void _Ready()
	{
		AddToGroup("enemy");
		CollisionLayer = 1;
		CollisionMask = 1;

		CurrentHp = Mathf.Max(1, MaxHp);
		_gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();
		_texture ??= GD.Load<Texture2D>(DefaultFirewallTexturePath);
		_hitEffectScene = GD.Load<PackedScene>(DefaultHitEffectPath);

		// Don't physically block/shove the player or other enemies; ContactHitbox handles touch damage
		foreach (Node n in GetTree().GetNodesInGroup("player"))
		{
			if (n is PhysicsBody2D pb) AddCollisionExceptionWith(pb);
		}
		foreach (Node n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n != this && n is PhysicsBody2D pb) AddCollisionExceptionWith(pb);
		}

		BuildNodes();

		_deployTimer = SpawnDeployDuration;
		_fireTimer = 0.55f;
	}

	/// <summary>
	/// Procedurally constructs the turret's collider, sprite, contact hitbox, and health bar.
	/// </summary>
	private void BuildNodes()
	{
		// Solid body collider (for terrain landing + player projectile hits)
		var bodyShape = new CollisionShape2D
		{
			Position = new Vector2(0.0f, -9.0f),
			Shape = new RectangleShape2D { Size = new Vector2(12.0f, 18.0f) }
		};
		AddChild(bodyShape);

		// Mini firewall sprite (scaled-down firewall block)
		_sprite = new Sprite2D
		{
			Texture = _texture,
			TextureFilter = TextureFilterEnum.Nearest,
			Position = new Vector2(0.0f, -9.0f),
			Scale = new Vector2(0.62f, 0.68f),
			FlipH = ShootDirection > 0.0f
		};
		AddChild(_sprite);

		// Contact damage Area2D
		_contactHitbox = new Area2D
		{
			Monitorable = false,
			CollisionLayer = 0,
			CollisionMask = 1
		};
		var contactShape = new CollisionShape2D
		{
			Position = new Vector2(0.0f, -9.0f),
			Shape = new RectangleShape2D { Size = new Vector2(14.0f, 18.0f) }
		};
		_contactHitbox.AddChild(contactShape);
		_contactHitbox.BodyEntered += OnContactBodyEntered;
		_contactHitbox.BodyExited += OnContactBodyExited;
		AddChild(_contactHitbox);

		// Compact HP bar above mini firewall
		_hpBg = new ColorRect
		{
			Visible = false,
			Position = new Vector2(-7.0f, -24.0f),
			Size = new Vector2(14.0f, 2.0f),
			Color = new Color(0.12f, 0.08f, 0.14f, 0.9f)
		};
		_hpFill = new ColorRect
		{
			Size = new Vector2(14.0f, 2.0f),
			Color = new Color(1.0f, 0.55f, 0.18f, 1.0f)
		};
		_hpBg.AddChild(_hpFill);
		AddChild(_hpBg);
	}

	/// <summary>
	/// Applies damage to the turret and emits the destroyed signal if health reaches zero.
	/// </summary>
	/// <param name="amount">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The incoming hit direction vector.</param>
	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		CurrentHp = Mathf.Max(0, CurrentHp - amount);
		_hitFlashTimer = 0.14f;
		UpdateHpBar();

		if (CurrentHp <= 0)
		{
			// Notify parent Firewall Boss to launch a BACKFIRE feedback blast!
			EmitSignal(SignalName.DestroyedByPlayer, GlobalPosition + new Vector2(0.0f, -10.0f));
			ExplodeAndFree(hitDirection);
		}
	}

	/// <summary>
	/// Immediately destroys the turret without emitting the player-destroyed backfire signal.
	/// </summary>
	public void ForceDestroy()
	{
		if (IsQueuedForDeletion())
		{
			return;
		}
		ExplodeAndFree(Vector2.Up);
	}

	/// <summary>
	/// Spawns an explosion effect and frees the turret node.
	/// </summary>
	/// <param name="hitDir">Direction vector used to orient the burst effect.</param>
	private void ExplodeAndFree(Vector2 hitDir)
	{
		if (_hitEffectScene != null)
		{
			Node parent = GetParent() ?? GetTree().Root;
			if (parent != null)
			{
				var burst = _hitEffectScene.Instantiate<HitEffect>();
				burst.Initialize(hitDir, 1.25f);
				burst.Modulate = new Color(1.0f, 0.55f, 0.20f, 1.0f);
				parent.AddChild(burst);
				burst.GlobalPosition = GlobalPosition + new Vector2(0.0f, -9.0f);
			}
		}

		QueueFree();
	}

	/// <summary>
	/// Applies gravity, manages lifetime and deployment, handles contact damage, and fires bolts.
	/// </summary>
	/// <param name="delta">Elapsed physics frame time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_elapsed += dt;

		// Keep snapped to terrain floor
		Vector2 vel = Velocity;
		if (!IsOnFloor())
		{
			vel.Y += _gravity * dt;
		}
		vel.X = 0.0f;
		Velocity = vel;
		MoveAndSlide();

		if (_elapsed >= Lifetime)
		{
			ExplodeAndFree(Vector2.Up);
			return;
		}

		// Spawn materialization grace window
		if (_deployTimer > 0.0f)
		{
			_deployTimer = Mathf.Max(0.0f, _deployTimer - dt);
			return;
		}

		// Contact damage once fully deployed
		if (ContactDamage > 0 && _overlappingPlayer != null && GodotObject.IsInstanceValid(_overlappingPlayer))
		{
			_overlappingPlayer.TakeDamage(ContactDamage, new Vector2(ShootDirection, -1.0f).Normalized());
		}

		// Charge -> Shoot directional fire bolt
		if (_isCharging)
		{
			_chargeTimer -= dt;
			if (_chargeTimer <= 0.0f)
			{
				_isCharging = false;
				FireDirectionalBolt();
				_fireTimer = FireInterval;
			}
		}
		else
		{
			_fireTimer -= dt;
			if (_fireTimer <= 0.0f)
			{
				_isCharging = true;
				_chargeTimer = ChargeDuration;
			}
		}
	}

	/// <summary>
	/// Updates deploy scaling, hit flash, charge pulsing, and redraws turret indicators.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (_hitFlashTimer > 0.0f)
		{
			_hitFlashTimer = Mathf.Max(0.0f, _hitFlashTimer - dt);
		}

		if (_sprite != null)
		{
			float deployT = 1.0f - Mathf.Clamp(_deployTimer / Mathf.Max(0.01f, SpawnDeployDuration), 0.0f, 1.0f);
			float yScale = Mathf.Lerp(0.08f, 0.68f, deployT);
			_sprite.Scale = new Vector2(0.62f, yScale);
			_sprite.Position = new Vector2(0.0f, -9.0f * deployT);

			if (_hitFlashTimer > 0.0f)
			{
				_sprite.Modulate = new Color(2.2f, 1.45f, 1.9f, 1.0f);
			}
			else if (_isCharging)
			{
				float pulse = 0.5f + 0.5f * Mathf.Sin(_elapsed * 32.0f);
				_sprite.Modulate = new Color(1.65f, 0.85f + pulse * 0.45f, 0.42f, 1.0f);
			}
			else
			{
				// Slight flicker when near end of lifetime
				float fadeAlpha = _elapsed > Lifetime - 1.5f
					? (((int)(_elapsed * 18.0f) % 2 == 0) ? 1.0f : 0.45f)
					: 1.0f;
				_sprite.Modulate = new Color(1.12f, 0.90f, 0.78f, fadeAlpha);
			}
		}

		QueueRedraw();
	}

	/// <summary>
	/// Spawns and launches a horizontal fire bolt in the turret's locked firing direction.
	/// </summary>
	private void FireDirectionalBolt()
	{
		Node worldParent = GetParent() ?? GetTree().Root;
		if (worldParent == null)
		{
			return;
		}

		var bolt = new MiniFirewallBolt();
		bolt.Initialize(ShootDirection, BoltSpeed, BoltDamage, BoltMaxRange);
		worldParent.AddChild(bolt);
		bolt.GlobalPosition = GlobalPosition + new Vector2(ShootDirection * 8.0f, -9.0f);
		Sfx.FireAttack.Play(this, pitch: 1.3f, gainDb: -6);
	}

	/// <summary>
	/// Updates the compact health bar visibility and fill width.
	/// </summary>
	private void UpdateHpBar()
	{
		if (_hpBg == null || _hpFill == null)
		{
			return;
		}

		_hpBg.Visible = CurrentHp < MaxHp && CurrentHp > 0;
		float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
		_hpFill.Size = new Vector2(14.0f * ratio, 2.0f);
	}

	/// <summary>
	/// Tracks an overlapping player and applies contact damage if the turret is deployed.
	/// </summary>
	/// <param name="body">The body that entered the contact hitbox.</param>
	private void OnContactBodyEntered(Node2D body)
	{
		PlayerHealth health = body?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}

		_overlappingPlayer = health;
		if (_deployTimer <= 0.0f && ContactDamage > 0)
		{
			health.TakeDamage(ContactDamage, new Vector2(ShootDirection, -1.0f).Normalized());
		}
	}

	/// <summary>
	/// Clears the tracked overlapping player when leaving the contact hitbox.
	/// </summary>
	/// <param name="body">The body that exited the contact hitbox.</param>
	private void OnContactBodyExited(Node2D body)
	{
		PlayerHealth health = body?.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null && health == _overlappingPlayer)
		{
			_overlappingPlayer = null;
		}
	}

	/// <summary>
	/// Draws the summoning glow, directional muzzle arrow, and charge orb.
	/// </summary>
	public override void _Draw()
	{
		// Ground summoning glow while rising
		if (_deployTimer > 0.0f)
		{
			float t = 1.0f - Mathf.Clamp(_deployTimer / Mathf.Max(0.01f, SpawnDeployDuration), 0.0f, 1.0f);
			DrawRect(new Rect2(-10.0f, -2.0f, 20.0f, 3.0f), new Color(1.0f, 0.45f, 0.12f, 0.85f * (1.0f - t * 0.4f)));
			DrawCircle(new Vector2(0.0f, -4.0f), 5.0f + (1.0f - t) * 7.0f, new Color(1.0f, 0.58f, 0.16f, 0.35f));
			return;
		}

		// Clear directional cannon/nozzle indicator showing which single direction this turret fires!
		Vector2 muzzle = new Vector2(ShootDirection * 8.0f, -9.0f);
		Vector2 tip = muzzle + new Vector2(ShootDirection * 5.0f, 0.0f);
		Vector2 topWing = muzzle + new Vector2(ShootDirection * 1.0f, -3.0f);
		Vector2 botWing = muzzle + new Vector2(ShootDirection * 1.0f, 3.0f);

		Color arrowCol = _isCharging
			? new Color(1.0f, 0.92f, 0.45f, 1.0f)
			: new Color(1.0f, 0.46f, 0.14f, 0.90f);

		DrawColoredPolygon(new[] { tip, topWing, botWing }, arrowCol);

		// Muzzle charge orb right before firing
		if (_isCharging)
		{
			float p = 1.0f - Mathf.Clamp(_chargeTimer / Mathf.Max(0.01f, ChargeDuration), 0.0f, 1.0f);
			DrawCircle(muzzle, 2.5f + p * 4.5f, new Color(1.0f, 0.42f, 0.10f, 0.45f + p * 0.40f));
			DrawCircle(muzzle, 1.5f + p * 2.2f, new Color(1.0f, 0.96f, 0.70f, 0.95f));
		}
	}
}

/// <summary>
/// Fast directional fire bolt shot horizontally by a MiniFirewallTurret.
/// </summary>
public partial class MiniFirewallBolt : Area2D
{
	private float _dirX = -1.0f;
	private float _speed = 152.0f;
	private int _damage = 1;
	private float _maxRange = 250.0f;
	private float _traveled;
	private float _time;

	/// <summary>
	/// Configures the fire bolt's direction, speed, damage, and maximum travel range.
	/// </summary>
	/// <param name="dirX">Horizontal travel direction sign.</param>
	/// <param name="speed">Movement speed in pixels per second.</param>
	/// <param name="damage">Damage dealt to the player on impact.</param>
	/// <param name="maxRange">Maximum travel distance before despawning.</param>
	public void Initialize(float dirX, float speed, int damage, float maxRange)
	{
		_dirX = dirX >= 0.0f ? 1.0f : -1.0f;
		_speed = speed;
		_damage = damage;
		_maxRange = maxRange;
	}

	/// <summary>
	/// Sets up the bolt's collision layers, circular hitbox, and collision callback.
	/// </summary>
	public override void _Ready()
	{
		CollisionLayer = 0;
		CollisionMask = 1;
		Monitorable = false;

		var shape = new CollisionShape2D
		{
			Shape = new CircleShape2D { Radius = 4.2f }
		};
		AddChild(shape);
		BodyEntered += OnBodyEntered;
	}

	/// <summary>
	/// Moves the bolt horizontally and frees it once it exceeds its maximum range.
	/// </summary>
	/// <param name="delta">Elapsed physics frame time in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_time += dt;

		float step = _speed * dt;
		GlobalPosition += new Vector2(_dirX * step, 0.0f);
		_traveled += step;

		if (_traveled >= _maxRange)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Requests a redraw each frame to animate the bolt's flickering trail.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		QueueRedraw();
	}

	/// <summary>
	/// Damages the player or destroys the bolt upon hitting solid terrain.
	/// </summary>
	/// <param name="body">The body that collided with the bolt.</param>
	private void OnBodyEntered(Node2D body)
	{
		if (body == null || body.IsInGroup("enemy"))
		{
			return;
		}

		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null)
		{
			health.TakeDamage(_damage, new Vector2(_dirX, -0.6f).Normalized());
			QueueFree();
			return;
		}

		// Hit solid terrain wall
		if (body is StaticBody2D || body is TileMapLayer)
		{
			QueueFree();
		}
	}

	/// <summary>
	/// Draws the bolt's flickering fiery trail and glowing core.
	/// </summary>
	public override void _Draw()
	{
		float flicker = 0.85f + 0.22f * Mathf.Sin(_time * 42.0f);
		Vector2 tail = new Vector2(-_dirX * 10.0f, 0.0f);

		// Fiery comet trail
		DrawLine(tail, Vector2.Zero, new Color(1.0f, 0.28f, 0.06f, 0.55f), 6.0f * flicker);
		DrawLine(tail * 0.6f, Vector2.Zero, new Color(1.0f, 0.68f, 0.18f, 0.82f), 3.6f * flicker);

		// Glowing core fireball
		DrawCircle(Vector2.Zero, 4.6f * flicker, new Color(1.0f, 0.36f, 0.08f, 0.65f));
		DrawCircle(Vector2.Zero, 3.0f * flicker, new Color(1.0f, 0.78f, 0.25f, 0.95f));
		DrawCircle(Vector2.Zero, 1.5f, Colors.White);
	}
}

/// <summary>
/// Glowing energy feedback orb launched from a destroyed Mini-Firewall right back
/// into the main Firewall Boss for bonus BACKFIRE damage!
/// </summary>
public partial class FirewallBackfireOrb : Node2D
{
	private FirewallEnemy _targetBoss;
	private Vector2 _startPos;
	private Vector2 _targetPos;
	private int _bonusDamage = 4;
	private float _duration = 0.48f;
	private float _elapsed;

	/// <summary>
	/// Initializes the backfire orb's target boss, start position, and bonus damage.
	/// </summary>
	/// <param name="targetBoss">The Firewall boss to strike upon arrival.</param>
	/// <param name="startPos">Starting world position of the orb.</param>
	/// <param name="bonusDamage">Bonus backfire damage dealt to the boss.</param>
	public void Initialize(FirewallEnemy targetBoss, Vector2 startPos, int bonusDamage = 4)
	{
		_targetBoss = targetBoss;
		_startPos = startPos;
		_bonusDamage = bonusDamage;
		_targetPos = targetBoss != null ? targetBoss.GlobalPosition + new Vector2(0.0f, -24.0f) : startPos;
	}

	/// <summary>
	/// Sets the orb's draw order and initial world position.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 8;
		GlobalPosition = _startPos;
	}

	/// <summary>
	/// Moves the orb along an arc toward the boss and deals backfire damage on impact.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		_elapsed += (float)delta;
		float t = Mathf.Clamp(_elapsed / Mathf.Max(0.05f, _duration), 0.0f, 1.0f);

		if (_targetBoss != null && GodotObject.IsInstanceValid(_targetBoss))
		{
			_targetPos = _targetBoss.GlobalPosition + new Vector2(0.0f, -24.0f);
		}

		// High dramatic arc slamming back into the Firewall tower!
		Vector2 linear = _startPos.Lerp(_targetPos, t);
		float arcY = -Mathf.Sin(t * Mathf.Pi) * 52.0f;
		GlobalPosition = linear + new Vector2(0.0f, arcY);
		QueueRedraw();

		if (t >= 1.0f)
		{
			if (_targetBoss != null && GodotObject.IsInstanceValid(_targetBoss))
			{
				_targetBoss.ReceiveBackfireDamage(_bonusDamage);
			}
			QueueFree();
		}
	}

	/// <summary>
	/// Draws the pulsing layered energy orb.
	/// </summary>
	public override void _Draw()
	{
		float pulse = 0.85f + 0.25f * Mathf.Sin(_elapsed * 45.0f);
		DrawCircle(Vector2.Zero, 8.5f * pulse, new Color(0.45f, 0.95f, 1.0f, 0.45f));
		DrawCircle(Vector2.Zero, 5.2f * pulse, new Color(1.0f, 0.65f, 0.20f, 0.92f));
		DrawCircle(Vector2.Zero, 2.6f, Colors.White);
	}
}
