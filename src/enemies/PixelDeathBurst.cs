using Godot;

/// <summary>
/// Retro pixel-art enemy death animation:
/// - Stepped pixel flash core + expanding pixel shockwave ring
/// - Chunky pixel-art debris squares exploding outward with gravity
/// - Rising stepped pixel smoke puffs that dissolve cleanly
/// </summary>
public partial class PixelDeathBurst : Node2D
{
	/// <summary>
	/// Stores simulation state for a single pixel debris particle.
	/// </summary>
	private struct DebrisPixel
	{
		public Vector2 Pos;
		public Vector2 Vel;
		public Color Color;
		public float Size;
		public float Delay;
	}

	private Color _mainColor = new Color(0.76f, 0.42f, 1.0f, 1.0f);
	private Vector2 _hitDir = Vector2.Up;
	private float _scale = 1.0f;
	private float _elapsed;
	private float _duration = 0.56f;
	private DebrisPixel[] _particles;

	/// <summary>
	/// Configures the death burst's primary color, directional bias, and overall scale.
	/// </summary>
	/// <param name="mainColor">Primary tint color for debris and shockwave visuals.</param>
	/// <param name="hitDirection">Direction of the fatal hit used to bias debris velocity.</param>
	/// <param name="scale">Overall burst scale factor.</param>
	public void Initialize(Color mainColor, Vector2 hitDirection, float scale = 1.0f)
	{
		_mainColor = mainColor;
		_hitDir = hitDirection != Vector2.Zero ? hitDirection.Normalized() : Vector2.Up;
		_scale = Mathf.Clamp(scale, 0.8f, 2.6f);
		_duration = 0.50f + _scale * 0.14f;
	}

	/// <summary>
	/// Sets pixel rendering options and generates randomized pixel debris particles.
	/// </summary>
	public override void _Ready()
	{
		ZIndex = 10;
		TextureFilter = TextureFilterEnum.Nearest;

		int count = Mathf.Clamp(Mathf.RoundToInt(16 * _scale), 14, 38);
		_particles = new DebrisPixel[count];
		for (int i = 0; i < count; i++)
		{
			float angle = (Mathf.Tau * i / count) + (float)GD.RandRange(-0.22, 0.22);
			float spd = (float)GD.RandRange(38.0, 118.0) * Mathf.Sqrt(_scale);
			Vector2 vel = Vector2.FromAngle(angle) * spd + _hitDir * 24.0f + new Vector2(0.0f, -38.0f);

			Color c;
			int kind = i % 4;
			if (kind == 0) c = Colors.White;
			else if (kind == 1) c = _mainColor;
			else if (kind == 2) c = _mainColor.Lightened(0.32f);
			else c = _mainColor.Darkened(0.35f);

			_particles[i] = new DebrisPixel
			{
				Pos = new Vector2((float)GD.RandRange(-4.0, 4.0), (float)GD.RandRange(-4.0, 4.0)) * _scale,
				Vel = vel,
				Color = c,
				Size = (i % 3 == 0 ? 3.0f : 2.0f) * (_scale > 1.4f ? 1.3f : 1.0f),
				Delay = (i % 5) * 0.015f
			};
		}
	}

	/// <summary>
	/// Simulates debris gravity and drag and frees the node once the burst finishes.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_elapsed += dt;

		if (_particles != null)
		{
			for (int i = 0; i < _particles.Length; i++)
			{
				if (_elapsed < _particles[i].Delay)
				{
					continue;
				}
				_particles[i].Vel.Y += 290.0f * dt;
				_particles[i].Vel.X *= Mathf.Max(0.0f, 1.0f - 2.2f * dt);
				_particles[i].Pos += _particles[i].Vel * dt;
			}
		}

		if (_elapsed >= _duration)
		{
			QueueFree();
			return;
		}

		QueueRedraw();
	}

	/// <summary>
	/// Draws the impact shockwave, rising smoke puffs, and flying debris squares.
	/// </summary>
	public override void _Draw()
	{
		float t = Mathf.Clamp(_elapsed / _duration, 0.0f, 1.0f);
		float px = 2.0f;

		// 1. Impact pixel flash & expanding pixel shockwave ring (first 40%)
		if (t < 0.42f)
		{
			float rt = t / 0.42f;
			float ringR = Mathf.Lerp(4.0f, 22.0f * _scale, rt);
			PixelArtDraw.PixelRing(this, Vector2.Zero, ringR, new Color(_mainColor.R, _mainColor.G, _mainColor.B, (1.0f - rt) * 0.95f), px);

			if (t < 0.16f)
			{
				PixelArtDraw.PixelCircle(this, Vector2.Zero, 8.0f * _scale * (1.0f - t / 0.16f), Colors.White, px);
			}
		}

		// 2. Rising retro pixel smoke puffs (frames 0.08 -> 0.72)
		if (t >= 0.06f && t < 0.78f)
		{
			float st = (t - 0.06f) / 0.72f;
			float smokeAlpha = (1.0f - st) * 0.65f;
			Color smokeCol = new Color(0.88f, 0.90f, 0.96f, smokeAlpha);
			float r = Mathf.Max(2.0f, (5.5f - st * 3.5f) * _scale);
			PixelArtDraw.PixelCircle(this, new Vector2(-6.0f * _scale - st * 8.0f, -st * 16.0f), r, smokeCol, px);
			PixelArtDraw.PixelCircle(this, new Vector2(6.0f * _scale + st * 8.0f, -st * 14.0f - 2.0f), r, smokeCol, px);
			PixelArtDraw.PixelCircle(this, new Vector2(0.0f, -4.0f - st * 20.0f), r * 1.1f, smokeCol, px);
		}

		// 3. Flying chunky pixel debris squares
		if (_particles != null)
		{
			float fade = t > 0.65f ? 1.0f - ((t - 0.65f) / 0.35f) : 1.0f;
			for (int i = 0; i < _particles.Length; i++)
			{
				if (_elapsed < _particles[i].Delay)
				{
					continue;
				}
				Color c = _particles[i].Color;
				c.A *= fade;
				float sz = Mathf.Round(_particles[i].Size / px) * px;
				sz = Mathf.Max(px, sz);
				Vector2 p = PixelArtDraw.Snap(_particles[i].Pos, px);
				DrawRect(new Rect2(p, new Vector2(sz, sz)), c, true);
			}
		}
	}
}
