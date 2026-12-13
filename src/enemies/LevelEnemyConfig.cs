using Godot;

/// <summary>
/// Place this node in any level to choose via checkboxes which monster types
/// are active in that level.
/// </summary>
public partial class LevelEnemyConfig : Node
{
	[Export]
	public EnemyFlags EnabledMonsters { get; set; } = EnemyFlags.All;

	/// <summary>
	/// Registers this configuration node in the level enemy configuration group.
	/// </summary>
	public override void _EnterTree()
	{
		AddToGroup("level_enemy_config");
	}

	/// <summary>
	/// Checks whether the specified enemy type is enabled in this level configuration.
	/// </summary>
	/// <param name="type">Enemy type to check.</param>
	/// <returns>True if the enemy type is enabled; otherwise, false.</returns>
	public bool IsEnemyEnabled(EnemyType type)
	{
		EnemyFlags flag = EnemyCatalog.ToFlag(type);
		return (EnabledMonsters & flag) != 0;
	}

	/// <summary>
	/// Checks whether the specified enemy type is allowed in the active scene tree.
	/// </summary>
	/// <param name="tree">Scene tree to search for a level enemy configuration.</param>
	/// <param name="type">Enemy type to check.</param>
	/// <returns>True if allowed or if no configuration exists; otherwise, false.</returns>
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
