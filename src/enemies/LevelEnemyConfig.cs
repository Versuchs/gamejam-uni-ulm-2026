using Godot;

/// <summary>
/// Place this node in any level to choose via checkboxes which monster types
/// are active in that level.
/// </summary>
public partial class LevelEnemyConfig : Node
{
	[Export]
	public EnemyFlags EnabledMonsters { get; set; } = EnemyFlags.All;

	public override void _EnterTree()
	{
		AddToGroup("level_enemy_config");
	}

	public bool IsEnemyEnabled(EnemyType type)
	{
		EnemyFlags flag = EnemyCatalog.ToFlag(type);
		return (EnabledMonsters & flag) != 0;
	}

	public static bool IsAllowedInScene(SceneTree tree, EnemyType type)
	{
		if (tree == null)
		{
			return true;
		}

		if (tree.GetFirstNodeInGroup("level_enemy_config") is LevelEnemyConfig config)
		{
			return config.IsEnemyEnabled(type);
		}

		return true;
	}
}
