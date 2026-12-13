using System;

/// <summary>
/// Enumerates all supported enemy monster types.
/// </summary>
public enum EnemyType
{
	Slime = 0,
	Knight = 1,
	Programmer = 2,
	Magnifier = 3,
	Firewall = 4,
	MouseCursor = 5
}

/// <summary>
/// Bitmask flags representing sets of enabled enemy types.
/// </summary>
[Flags]
public enum EnemyFlags
{
	None = 0,
	Slime = 1 << 0,
	Knight = 1 << 1,
	Programmer = 1 << 2,
	Magnifier = 1 << 3,
	Firewall = 1 << 4,
	MouseCursor = 1 << 5,
	All = Slime | Knight | Programmer | Magnifier | Firewall | MouseCursor
}

/// <summary>
/// Maps enemy types to their bitmask flags and Godot scene resource paths.
/// </summary>
public static class EnemyCatalog
{
	/// <summary>
	/// Converts an enemy type to its corresponding bitmask flag.
	/// </summary>
	/// <param name="type">Enemy type to convert.</param>
	/// <returns>Bitmask flag corresponding to <paramref name="type"/>, or <see cref="EnemyFlags.None"/> if unknown.</returns>
	public static EnemyFlags ToFlag(EnemyType type) => type switch
	{
		EnemyType.Slime => EnemyFlags.Slime,
		EnemyType.Knight => EnemyFlags.Knight,
		EnemyType.Programmer => EnemyFlags.Programmer,
		EnemyType.Magnifier => EnemyFlags.Magnifier,
		EnemyType.Firewall => EnemyFlags.Firewall,
		EnemyType.MouseCursor => EnemyFlags.MouseCursor,
		_ => EnemyFlags.None
	};

	/// <summary>
	/// Resolves the packed scene resource path for the given enemy type.
	/// </summary>
	/// <param name="type">Enemy type to look up.</param>
	/// <returns>Resource path of the enemy scene, or an empty string if unknown.</returns>
	public static string GetScenePath(EnemyType type) => type switch
	{
		EnemyType.Slime => "res://scenes/enemies/SlimeEnemy.tscn",
		EnemyType.Knight => "res://scenes/enemies/KnightEnemy.tscn",
		EnemyType.Programmer => "res://scenes/enemies/ProgrammerEnemy.tscn",
		EnemyType.Magnifier => "res://scenes/enemies/MagnifierEnemy.tscn",
		EnemyType.Firewall => "res://scenes/enemies/FirewallEnemy.tscn",
		EnemyType.MouseCursor => "res://scenes/enemies/MouseCursorEnemy.tscn",
		_ => ""
	};
}
