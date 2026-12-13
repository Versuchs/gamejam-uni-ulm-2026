using Godot;

/// <summary>
/// Reusable spawn marker: pick any EnemyType in the Inspector (and optionally override
/// its texture) to control which monster appears at this spot in a level.
/// </summary>
public partial class EnemySpawnSlot : Marker2D
{
	[Export] public EnemyType Monster { get; set; } = EnemyType.Slime;
	[Export] public Texture2D OverrideTexture { get; set; }

	/// <summary>
	/// Spawns the configured enemy scene if allowed in this level, then frees the marker.
	/// </summary>
	public override void _Ready()
	{
		if (!LevelEnemyConfig.IsAllowedInScene(GetTree(), Monster))
		{
			QueueFree();
			return;
		}

		string scenePath = EnemyCatalog.GetScenePath(Monster);
		if (string.IsNullOrEmpty(scenePath))
		{
			return;
		}

		PackedScene packed = GD.Load<PackedScene>(scenePath);
		if (packed == null)
		{
			GD.PushWarning($"EnemySpawnSlot: Could not load {scenePath}");
			return;
		}

		Node2D instance = packed.Instantiate<Node2D>();
		if (OverrideTexture != null && instance is EnemyBase enemy)
		{
			enemy.EnemyTexture = OverrideTexture;
		}

		Node parent = GetParent() ?? GetTree().CurrentScene;
		if (parent != null)
		{
			parent.CallDeferred(Node.MethodName.AddChild, instance);
			instance.GlobalPosition = GlobalPosition;
		}

		QueueFree();
	}
}
