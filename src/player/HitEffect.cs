using Godot;

/// <summary>
/// Crisp pixel-art burst hit effect (replaces smooth vector scaling with stepped pixel sparks).
/// </summary>
public partial class HitEffect : Node2D
{
	[Export] public float Duration { get; set; } = 0.20f;
	[Export] public float StartScale { get; set; } = 0.85f;
	[Export] public float EndScale { get; set; } = 1.15f;

	private float _elapsed;
	private float _scaleMultiplier = 1.0f;
	private float _baseAngle;

	/// <summary>
	/// Initializes the hit effect direction and scale multiplier.
	/// </summary>
	/// <param name="direction">Impact direction used to orient the burst sparks.</param>
	/// <param name="scaleMultiplier">Multiplier applied to the burst size and spread.</param>
	public void Initialize(Vector2 direction, float scaleMultiplier = 1.0f)
	{
		_baseAngle = direction != Vector2.Zero ? direction.Angle() : 0.0f;
		_scaleMultiplier = scaleMultiplier;
	}

	/// <summary>
	/// Hides the legacy sprite and configures nearest-neighbor filtering on entry.
	/// </summary>
	public override void _Ready()
	{
		Sprite2D legacySprite = GetNodeOrNull<Sprite2D>("Sprite2D");
		if (legacySprite != null)
		{
			legacySprite.Visible = false;
		}
		TextureFilter = TextureFilterEnum.Nearest;
	}

	/// <summary>
	/// Advances the effect timer and frees the node once the duration expires.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		_elapsed += (float)delta;
		if (_elapsed >= Duration)
		{
			QueueFree();
			return;
		}
		QueueRedraw();
	}

	/// <summary>
	/// Draws the expanding pixel ring, sparks, and center flash.
	/// </summary>
	public override void _Draw()
	{
		float t = Duration > 0.0f ? Mathf.Clamp(_elapsed / Duration, 0.0f, 1.0f) : 1.0f;
		float px = 2.0f;
		float spread = (4.0f + t * 14.0f) * _scaleMultiplier;
		Color col = Colors.White;
		col.A = 1.0f - t * 0.85f;

		// Expanding stepped pixel ring on frames 1-2
		if (t < 0.6f)
		{
			PixelArtDraw.PixelRing(this, Vector2.Zero, (3.0f + t * 10.0f) * _scaleMultiplier, col * new Color(1, 1, 1, 0.75f), px);
		}

		// 6 crisp flying pixel spark squares radiating outward
		for (int i = 0; i < 6; i++)
		{
			float a = _baseAngle + Mathf.Tau * i / 6.0f + (i % 2 == 0 ? 0.15f : -0.15f);
			Vector2 p = Vector2.FromAngle(a) * (spread * (i % 2 == 0 ? 1.0f : 0.72f));
			PixelArtDraw.Plot(this, p.X, p.Y, col, px);
		}

		// Bright center pixel flash on impact frame
		if (t < 0.35f)
		{
			PixelArtDraw.PixelCrossSpark(this, Vector2.Zero, Mathf.Max(1, Mathf.RoundToInt(2 * _scaleMultiplier)), Colors.White, Colors.White, px);
		}
	}
}
