using Godot;

public partial class HitEffect : Node2D
{
	[Export] public float Duration { get; set; } = 0.16f;
	[Export] public float StartScale { get; set; } = 0.65f;
	[Export] public float EndScale { get; set; } = 1.35f;

	private float _elapsed;
	private float _scaleMultiplier = 1.0f;

	public void Initialize(Vector2 direction, float scaleMultiplier = 1.0f)
	{
		Rotation = direction != Vector2.Zero ? direction.Angle() : 0.0f;
		_scaleMultiplier = scaleMultiplier;
	}

	public override void _Ready()
	{
		Scale = Vector2.One * (StartScale * _scaleMultiplier);
	}

	public override void _Process(double delta)
	{
		_elapsed += (float)delta;
		float t = Duration > 0.0f ? Mathf.Clamp(_elapsed / Duration, 0.0f, 1.0f) : 1.0f;

		float scale = Mathf.Lerp(StartScale, EndScale, t) * _scaleMultiplier;
		Scale = Vector2.One * scale;

		Color modulate = Modulate;
		modulate.A = 1.0f - t;
		Modulate = modulate;

		if (_elapsed >= Duration)
		{
			QueueFree();
		}
	}
}
