using Godot;

/// <summary>Drives multi-layer shader-based night sky parallax scrolling synchronized to the active camera.</summary>
public partial class NightSkyParallax : CanvasLayer
{
	[ExportGroup("Parallax Intensity")]
	[Export] public float HorizontalStrength { get; set; } = 1.0f;
	[Export] public float VerticalStrength { get; set; } = 1.0f;
	[Export] public float AmbientDriftSpeed { get; set; } = 1.0f;

	private ShaderMaterial _skyMat;
	private ShaderMaterial _starsMat;
	private ShaderMaterial _farCloudsMat;
	private ShaderMaterial _midCloudsMat;
	private ShaderMaterial _motesMat;

	private Vector2 _originCameraPos;
	private bool _hasOrigin;
	private float _time;

	/// <summary>Caches shader materials for each parallax background layer.</summary>
	public override void _Ready()
	{
		_skyMat = GetLayerMaterial("SkyLayer");
		_starsMat = GetLayerMaterial("StarsLayer");
		_farCloudsMat = GetLayerMaterial("FarCloudsLayer");
		_midCloudsMat = GetLayerMaterial("MidCloudsLayer");
		_motesMat = GetLayerMaterial("MotesLayer");
	}

	/// <summary>Updates scroll offsets and viewport sizes for all night sky shader layers.</summary>
	/// <param name="delta">The elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		_time += (float)delta * AmbientDriftSpeed;

		Viewport viewport = GetViewport();
		if (viewport == null)
		{
			return;
		}

		Vector2 vpSize = viewport.GetVisibleRect().Size;
		Camera2D camera = viewport.GetCamera2D();
		Vector2 camPos = camera != null ? camera.GetScreenCenterPosition() : Vector2.Zero;

		if (!_hasOrigin && camera != null)
		{
			_originCameraPos = camPos;
			_hasOrigin = true;
		}

		Vector2 d = camPos - _originCameraPos;
		float hx = d.X * HorizontalStrength;
		float vy = d.Y * VerticalStrength;

		// Sky & Moon: gentle clamped sway so the full moon and aurora always stay framed
		UpdateLayer(_skyMat, vpSize, new Vector2(
			Mathf.Clamp(hx * 0.00018f, -0.07f, 0.07f),
			Mathf.Clamp(vy * 0.00018f, -0.045f, 0.045f)
		));

		// Twinkling Starfield: slow cosmic drift + subtle parallax
		UpdateLayer(_starsMat, vpSize, new Vector2(
			hx * 0.00045f + _time * 0.0022f,
			Mathf.Clamp(vy * 0.00025f, -0.05f, 0.05f)
		));

		// Distant Moonlit Clouds & Mountain Peaks
		UpdateLayer(_farCloudsMat, vpSize, new Vector2(
			hx * 0.00110f + _time * 0.0075f,
			Mathf.Clamp(vy * 0.00045f, -0.055f, 0.055f)
		));

		// Midground Dark Cloud Banks & Canopy Silhouettes
		UpdateLayer(_midCloudsMat, vpSize, new Vector2(
			hx * 0.00210f + _time * 0.014f,
			Mathf.Clamp(vy * 0.00065f, -0.058f, 0.058f)
		));

		// Floating Magical Fireflies / Stardust Motes
		UpdateLayer(_motesMat, vpSize, new Vector2(
			hx * 0.00330f - _time * 0.011f,
			Mathf.Clamp(vy * 0.00085f + Mathf.Sin(_time * 0.85f) * 0.012f, -0.058f, 0.058f)
		));
	}

	/// <summary>Retrieves the <see cref="ShaderMaterial"/> assigned to a named layer control.</summary>
	/// <param name="nodeName">The child node path of the layer's <see cref="ColorRect"/>.</param>
	/// <returns>The layer's <see cref="ShaderMaterial"/>, or null if unavailable.</returns>
	private ShaderMaterial GetLayerMaterial(string nodeName)
	{
		ColorRect rect = GetNodeOrNull<ColorRect>(nodeName);
		return rect?.Material as ShaderMaterial;
	}

	/// <summary>Passes the current viewport dimensions and scroll offset to a layer shader.</summary>
	/// <param name="mat">The shader material to update.</param>
	/// <param name="vpSize">The current viewport size in pixels.</param>
	/// <param name="scrollOffset">The normalized parallax scroll offset.</param>
	private static void UpdateLayer(ShaderMaterial mat, Vector2 vpSize, Vector2 scrollOffset)
	{
		if (mat == null)
		{
			return;
		}

		mat.SetShaderParameter("viewport_size", vpSize);
		mat.SetShaderParameter("scroll_offset", scrollOffset);
	}
}
