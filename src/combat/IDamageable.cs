using Godot;

/// <summary>Defines an entity capable of receiving directional damage.</summary>
public interface IDamageable
{
	/// <summary>Applies damage to this entity from a given hit direction.</summary>
	/// <param name="amount">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The direction vector of the incoming attack.</param>
	void TakeDamage(int amount, Vector2 hitDirection);
}

/// <summary>Defines a damageable entity that also tracks the world-space impact position.</summary>
public interface IPositionalDamageable : IDamageable
{
	/// <summary>Applies damage to this entity at a specific world-space hit location.</summary>
	/// <param name="amount">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The direction vector of the incoming attack.</param>
	/// <param name="hitWorldPos">The world-space position where the hit occurred.</param>
	void TakeDamageAt(int amount, Vector2 hitDirection, Vector2 hitWorldPos);
}

/// <summary>Provides helper methods to locate damageable nodes and invoke damage callbacks.</summary>
public static class DamageHelper
{
	/// <summary>Finds a damageable target on the given node or its direct parent.</summary>
	/// <param name="node">The starting node to inspect.</param>
	/// <returns>The damageable node if found; otherwise null.</returns>
	public static Node FindDamageableTarget(Node node)
	{
		if (node == null)
		{
			return null;
		}

		if (IsDamageable(node))
		{
			return node;
		}

		Node parent = node.GetParent();
		if (parent != null && IsDamageable(parent))
		{
			return parent;
		}

		return null;
	}

	/// <summary>Checks whether a node implements damage interfaces or exposes a damage method.</summary>
	/// <param name="node">The node to check.</param>
	/// <returns>True if the node can receive damage; otherwise false.</returns>
	public static bool IsDamageable(Node node)
	{
		return node is IDamageable
			|| node.HasMethod("TakeDamage")
			|| node.HasMethod("take_damage");
	}

	/// <summary>Attempts to apply directional damage to a candidate node or its parent.</summary>
	/// <param name="candidate">The collided or targeted node.</param>
	/// <param name="damage">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The direction vector of the hit.</param>
	/// <returns>True if damage was applied to a valid target; otherwise false.</returns>
	public static bool TryApplyDamage(Node candidate, int damage, Vector2 hitDirection)
	{
		Node target = FindDamageableTarget(candidate);
		if (target == null)
		{
			return false;
		}

		if (target is IDamageable damageable)
		{
			damageable.TakeDamage(damage, hitDirection);
			return true;
		}

		if (TryInvokeDamageMethod(target, "TakeDamage", damage, hitDirection))
		{
			return true;
		}

		return TryInvokeDamageMethod(target, "take_damage", damage, hitDirection);
	}

	/// <summary>Attempts to apply positional damage, falling back to directional damage if unsupported.</summary>
	/// <param name="candidate">The collided or targeted node.</param>
	/// <param name="damage">The amount of damage to inflict.</param>
	/// <param name="hitDirection">The direction vector of the hit.</param>
	/// <param name="hitWorldPos">The world-space impact position.</param>
	/// <returns>True if damage was applied to a valid target; otherwise false.</returns>
	public static bool TryApplyDamageAt(Node candidate, int damage, Vector2 hitDirection, Vector2 hitWorldPos)
	{
		Node target = FindDamageableTarget(candidate);
		if (target == null)
		{
			return false;
		}

		if (target is IPositionalDamageable positional)
		{
			positional.TakeDamageAt(damage, hitDirection, hitWorldPos);
			return true;
		}

		return TryApplyDamage(candidate, damage, hitDirection);
	}

	/// <summary>Dynamically calls a named damage method on a target node with matching argument count.</summary>
	/// <param name="target">The target node exposing the damage method.</param>
	/// <param name="methodName">The name of the method to invoke.</param>
	/// <param name="damage">The damage value to pass.</param>
	/// <param name="hitDirection">The hit direction vector to pass if accepted.</param>
	/// <returns>True if the method existed and was invoked; otherwise false.</returns>
	private static bool TryInvokeDamageMethod(Node target, string methodName, int damage, Vector2 hitDirection)
	{
		if (!target.HasMethod(methodName))
		{
			return false;
		}

		int argCount = GetMethodArgumentCount(target, methodName);
		if (argCount >= 2)
		{
			target.Call(methodName, damage, hitDirection);
		}
		else
		{
			target.Call(methodName, damage);
		}

		return true;
	}

	/// <summary>Inspects a node's method metadata to determine how many arguments a method accepts.</summary>
	/// <param name="target">The node to inspect.</param>
	/// <param name="methodName">The method name to look up.</param>
	/// <returns>The declared parameter count, or 1 if not found.</returns>
	private static int GetMethodArgumentCount(Node target, string methodName)
	{
		foreach (var method in target.GetMethodList())
		{
			if (method.TryGetValue("name", out Variant nameVariant) && nameVariant.AsString() == methodName)
			{
				if (method.TryGetValue("args", out Variant argsVariant))
				{
					return argsVariant.AsGodotArray().Count;
				}
			}
		}

		return 1;
	}
}
