using Godot;

public interface IDamageable
{
	void TakeDamage(int amount, Vector2 hitDirection);
}

public interface IPositionalDamageable : IDamageable
{
	void TakeDamageAt(int amount, Vector2 hitDirection, Vector2 hitWorldPos);
}

public static class DamageHelper
{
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

	public static bool IsDamageable(Node node)
	{
		return node is IDamageable
			|| node.HasMethod("TakeDamage")
			|| node.HasMethod("take_damage");
	}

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
