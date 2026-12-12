using System;

public enum EnemyType
{
	Slime = 0,
	Knight = 1,
	Programmer = 2,
	Magnifier = 3,
	Firewall = 4,
	MouseCursor = 5
}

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

public static class EnemyCatalog
{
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
