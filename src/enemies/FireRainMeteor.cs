using Godot;

/// <summary>
/// Telegraphed falling fire meteor hazard that damages the player on impact.
/// </summary>
public partial class FireRainMeteor : Node2D
{
	private const string DefaultHitEffectPath = "res://scenes/player/HitEffect.tscn";

	[Export] public float WarningDuration { get; set; } = 0.68f;
	[Export] public float FallStartHeight { get; set; } = 175.0f;
	[Export] public float ImpactDuration { get; set; } = 0.30f;
	[Export] public float ImpactRadius { get; set; } = 16.0f;
	[Export] public int Damage { get; set; } = 1;

	private float _elapsed;
	private bool _impacted;
	private float _impactElapsed;
	private Vector2[] _sparkDirs;
	private PackedScene _hitEffectScene;

	/// <summary>
	/// Configures the meteor's impact damage and pre-impact warning duration.
	/// </summary>
	/// <param name="damage">Damage dealt to the player if caught in the impact zone.</param>
	/// <param name="warningDuration">Telegraph warning duration in seconds before impact.</param>
	public void Initialize(int damage, float warningDuration = 0.68f)
	{
		Damage = damage;
		WarningDuration = Mathf.Max(0.25f, warningDuration);
	}

	/// <summary>
	/// Loads the impact hit effect and randomizes spark trajectories for the eruption.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 7;
		_hitEffectScene = GD.Load<PackedScene>(DefaultHitEffectPath);
		_sparkDirs = new Vector2[8];
		for (int i = 0; i < _sparkDirs.Length; i++)
		{
			float angle = -Mathf.Pi * (0.12f + 0.76f * ((float)i / (_sparkDirs.Length - 1)));
			float speed = (float)GD.RandRange(22.0, 48.0);
			_sparkDirs[i] = Vector2.FromAngle(angle) * speed;
		}
	}

	/// <summary>
	/// Advances the warning or impact timer, triggering impact and cleanup at completion.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;

		if (!_impacted)
		{
			_elapsed += dt;
			if (_elapsed >= WarningDuration)
			{
				TriggerImpact();
			}
		}
		else
		{
			_impactElapsed += dt;
			if (_impactElapsed >= ImpactDuration)
			{
				QueueFree();
				return;
			}
		}

		QueueRedraw();
	}

	/// <summary>
	/// Checks whether the player is inside the impact radius, deals damage, and spawns a burst effect.
	/// </summary>
	private void TriggerImpact()
	{
		_impacted = true;
		_impactElapsed = 0.0f;

		// Check if player is caught in the shadow zone on impact
		Node2D player = GetTree()?.GetFirstNodeInGroup("player") as Node2D;
		if (player != null)
		{
			PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			if (health != null && !health.IsDead)
			{
				Vector2 delta = player.GlobalPosition - GlobalPosition;
				if (Mathf.Abs(delta.X) <= ImpactRadius + 4.0f && delta.Y <= 12.0f && delta.Y >= -28.0f)
				{
					float pushX = Mathf.IsZeroApprox(delta.X) ? 1.0f : Mathf.Sign(delta.X);
					health.TakeDamage(Damage, new Vector2(pushX, -1.0f).Normalized());
				}
			}
		}

		if (_hitEffectScene != null)
		{
			Node parent = GetParent() ?? GetTree().Root;
			if (parent != null)
			{
				var burst = _hitEffectScene.Instantiate<HitEffect>();
				burst.Initialize(Vector2.Up, 1.35f);
				burst.Modulate = new Color(1.0f, 0.56f, 0.18f, 1.0f);
				parent.AddChild(burst);
				burst.GlobalPosition = GlobalPosition + new Vector2(0.0f, -6.0f);
			}
		}
	}

	/// <summary>
	/// Draws the ground telegraph, falling fireball, or post-impact fiery eruption.
	/// </summary>
	public override void _Draw()
	{
		if (!_impacted)
		{
			float t = Mathf.Clamp(_elapsed / Mathf.Max(0.01f, WarningDuration), 0.0f, 1.0f);

			// 1. Stepped pixel-art ground shadow telegraph so the player can dodge!
			float shadowRx = Mathf.Lerp(5.0f, ImpactRadius, t);
			float shadowRy = Mathf.Lerp(2.0f, 5.0f, t);
			PixelArtDraw.PixelEllipse(this, Vector2.Zero, shadowRx, shadowRy, new Color(0.06f, 0.02f, 0.04f, 0.42f + t * 0.42f), 2.0f);

			float pulse = 0.6f + 0.4f * Mathf.Sin(_elapsed * 28.0f);
			Color ringCol = new Color(1.0f, 0.36f + pulse * 0.25f, 0.12f, 0.55f + t * 0.42f);
			PixelArtDraw.PixelLine(this, new Vector2(-shadowRx, 0.0f), new Vector2(shadowRx, 0.0f), ringCol, 2.0f, dashEvery: 2);
			PixelArtDraw.PixelLine(this, new Vector2(0.0f, -24.0f * t), Vector2.Zero, new Color(1.0f, 0.48f, 0.14f, 0.25f + t * 0.28f), 2.0f, dashEvery: 2);

			// 2. Chunky pixel-art fireball streaking down from the sky!
			if (t >= 0.42f)
			{
				float fallT = (t - 0.42f) / 0.58f;
				float easedFall = fallT * fallT;
				float meteorY = Mathf.Floor(Mathf.Lerp(-FallStartHeight, -4.0f, easedFall) / 2.0f) * 2.0f;
				Vector2 head = new Vector2(0.0f, meteorY);

				float tailLen = Mathf.Floor((24.0f + fallT * 24.0f) / 2.0f) * 2.0f;
				DrawRect(new Rect2(-4.0f, meteorY - tailLen, 8.0f, tailLen), new Color(0.92f, 0.18f, 0.10f, 0.62f), true);
				DrawRect(new Rect2(-2.0f, meteorY - tailLen * 0.72f, 4.0f, tailLen * 0.72f), new Color(1.0f, 0.58f, 0.14f, 0.90f), true);
				DrawRect(new Rect2(-2.0f, meteorY - tailLen * 0.40f, 4.0f, tailLen * 0.40f), new Color(1.0f, 0.92f, 0.42f, 0.95f), true);

				PixelArtDraw.PixelCircle(this, head, 6.0f, new Color(1.0f, 0.36f, 0.10f, 0.95f), 2.0f);
				PixelArtDraw.PixelCircle(this, head, 4.0f, new Color(1.0f, 0.84f, 0.28f, 1.0f), 2.0f);
				PixelArtDraw.Plot(this, head.X, head.Y, Colors.White, 2.0f);
			}
		}
		else
		{
			// 3. Chunky pixel-art fiery eruption pillar + shockwave + flying pixel embers!
			float p = Mathf.Clamp(_impactElapsed / Mathf.Max(0.01f, ImpactDuration), 0.0f, 1.0f);
			float fade = 1.0f - p;

			float shockRx = Mathf.Lerp(ImpactRadius * 0.8f, ImpactRadius * 1.65f, p);
			PixelArtDraw.PixelEllipse(this, Vector2.Zero, shockRx, 4.0f, new Color(1.0f, 0.56f, 0.16f, fade * 0.85f), 2.0f);

			float colHeight = Mathf.Floor(Mathf.Lerp(24.0f, 36.0f, p) / 2.0f) * 2.0f;
			float outerW = Mathf.Max(4.0f, Mathf.Floor(Mathf.Lerp(14.0f, 4.0f, p) / 2.0f) * 2.0f);
			float innerW = Mathf.Max(2.0f, Mathf.Floor(outerW * 0.5f / 2.0f) * 2.0f);
			DrawRect(new Rect2(-outerW * 0.5f, -colHeight, outerW, colHeight), new Color(1.0f, 0.32f, 0.10f, fade * 0.82f), true);
			DrawRect(new Rect2(-innerW * 0.5f, -colHeight * 0.72f, innerW, colHeight * 0.72f), new Color(1.0f, 0.86f, 0.34f, fade * 0.95f), true);

			if (_sparkDirs != null)
			{
				for (int i = 0; i < _sparkDirs.Length; i++)
				{
					Vector2 pos = _sparkDirs[i] * p + new Vector2(0.0f, 32.0f * p * p);
					Color sparkCol = i % 2 == 0
						? new Color(1.0f, 0.85f, 0.32f, fade)
						: new Color(1.0f, 0.42f, 0.14f, fade);
					PixelArtDraw.Plot(this, pos.X, pos.Y, sparkCol, 2.0f);
				}
			}
		}
	}
}
