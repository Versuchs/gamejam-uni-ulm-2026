using Godot;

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

	public void Initialize(int damage, float warningDuration = 0.68f)
	{
		Damage = damage;
		WarningDuration = Mathf.Max(0.25f, warningDuration);
	}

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

	public override void _Draw()
	{
		if (!_impacted)
		{
			float t = Mathf.Clamp(_elapsed / Mathf.Max(0.01f, WarningDuration), 0.0f, 1.0f);

			// 1. Growing dark-crimson ground shadow telegraph so the player can dodge!
			float shadowRx = Mathf.Lerp(5.0f, ImpactRadius, t);
			float shadowRy = Mathf.Lerp(2.0f, 4.5f, t);
			DrawEllipseFilled(Vector2.Zero, shadowRx, shadowRy, new Color(0.06f, 0.02f, 0.04f, 0.35f + t * 0.45f));

			// Pulsing orange-red danger ring around the ground shadow
			float pulse = 0.6f + 0.4f * Mathf.Sin(_elapsed * 28.0f);
			Color ringCol = new Color(1.0f, 0.36f + pulse * 0.25f, 0.12f, 0.45f + t * 0.50f);
			DrawEllipseOutline(Vector2.Zero, shadowRx + 1.0f, shadowRy + 0.8f, ringCol, 1.4f);

			// Subtle vertical heat-shimmer guide line
			DrawLine(new Vector2(0.0f, -24.0f * t), Vector2.Zero, new Color(1.0f, 0.48f, 0.14f, 0.18f + t * 0.24f), 1.0f);

			// 2. Blazing meteor streaking down from the sky during the second half of the telegraph!
			if (t >= 0.42f)
			{
				float fallT = (t - 0.42f) / 0.58f;
				// Accelerating drop curve
				float easedFall = fallT * fallT;
				float meteorY = Mathf.Lerp(-FallStartHeight, -4.0f, easedFall);
				Vector2 head = new Vector2(0.0f, meteorY);

				// Epic layered flame tail streaking upward behind the falling fireball
				float tailLen = 28.0f + fallT * 26.0f;
				DrawLine(head, head + new Vector2(0.0f, -tailLen), new Color(0.92f, 0.18f, 0.10f, 0.55f), 9.0f);
				DrawLine(head, head + new Vector2(0.0f, -tailLen * 0.72f), new Color(1.0f, 0.52f, 0.14f, 0.85f), 6.0f);
				DrawLine(head, head + new Vector2(0.0f, -tailLen * 0.42f), new Color(1.0f, 0.88f, 0.36f, 0.95f), 3.5f);

				// Blazing meteor core
				DrawCircle(head, 6.5f, new Color(1.0f, 0.38f, 0.12f, 0.85f));
				DrawCircle(head, 4.5f, new Color(1.0f, 0.82f, 0.30f, 1.0f));
				DrawCircle(head, 2.4f, Colors.White);
			}
		}
		else
		{
			// 3. Epic fiery ground impact pillar + shockwave + flying ember sparks!
			float p = Mathf.Clamp(_impactElapsed / Mathf.Max(0.01f, ImpactDuration), 0.0f, 1.0f);
			float fade = 1.0f - p;

			// Expanding fiery ground shockwave
			float shockRx = Mathf.Lerp(ImpactRadius * 0.8f, ImpactRadius * 1.65f, p);
			float shockRy = Mathf.Lerp(4.0f, 7.0f, p);
			DrawEllipseOutline(Vector2.Zero, shockRx, shockRy, new Color(1.0f, 0.56f, 0.16f, fade * 0.9f), 2.0f);

			// Brief erupting fire geyser column
			float colHeight = Mathf.Lerp(26.0f, 36.0f, p);
			float colWidth = Mathf.Lerp(14.0f, 3.0f, p);
			DrawLine(Vector2.Zero, new Vector2(0.0f, -colHeight), new Color(1.0f, 0.32f, 0.10f, fade * 0.75f), colWidth);
			DrawLine(Vector2.Zero, new Vector2(0.0f, -colHeight * 0.7f), new Color(1.0f, 0.84f, 0.34f, fade * 0.95f), colWidth * 0.55f);

			// Radial flying sparks
			if (_sparkDirs != null)
			{
				for (int i = 0; i < _sparkDirs.Length; i++)
				{
					Vector2 pos = _sparkDirs[i] * p + new Vector2(0.0f, 32.0f * p * p);
					Color sparkCol = i % 2 == 0
						? new Color(1.0f, 0.85f, 0.32f, fade)
						: new Color(1.0f, 0.42f, 0.14f, fade);
					DrawRect(new Rect2(pos - new Vector2(1.0f, 1.0f), new Vector2(2.2f, 2.2f)), sparkCol, true);
				}
			}
		}
	}

	private void DrawEllipseFilled(Vector2 center, float rx, float ry, Color color)
	{
		const int segments = 18;
		Vector2[] pts = new Vector2[segments];
		for (int i = 0; i < segments; i++)
		{
			float a = Mathf.Tau * i / segments;
			pts[i] = center + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
		}
		DrawColoredPolygon(pts, color);
	}

	private void DrawEllipseOutline(Vector2 center, float rx, float ry, Color color, float width)
	{
		const int segments = 18;
		Vector2[] pts = new Vector2[segments + 1];
		for (int i = 0; i <= segments; i++)
		{
			float a = Mathf.Tau * i / segments;
			pts[i] = center + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
		}
		DrawPolyline(pts, color, width);
	}
}
