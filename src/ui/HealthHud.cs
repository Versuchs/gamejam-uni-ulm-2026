using Godot;
using System.Collections.Generic;

/// <summary>Displays and animates the player's heart health bar and light-healing progress overlay.</summary>
public partial class HealthHud : CanvasLayer
{
	private const string DefaultFullHeartPath = "res://assets/ui/bulb_full.png";
	private const string DefaultEmptyHeartPath = "res://assets/ui/bulb_empty.png";
	private const string DefaultHealHeartPath = "res://assets/ui/bulb_heal_fill.png";

	[Export] public NodePath PlayerHealthPath { get; set; } = "../PlayerHealth";
	[Export] public Texture2D FullHeartTexture { get; set; }
	[Export] public Texture2D EmptyHeartTexture { get; set; }
	[Export] public Texture2D HealFillHeartTexture { get; set; }
	[Export] public Vector2 HeartSize { get; set; } = new Vector2(15.0f, 19.0f);

	/// <summary>Holds the UI controls and pop animation state for a single heart slot.</summary>
	private sealed class HeartSlot
	{
		public Control Root;
		public TextureRect FullIcon;
		public Control HealClip;
		public TextureRect HealIcon;
		public float PopTimer;
	}

	private HBoxContainer _container;
	private PlayerHealth _playerHealth;
	private readonly List<HeartSlot> _slots = new();

	private Vector2 _containerBasePos;
	private float _shakeTimer;
	private float _healPulseTime;
	private int _currentHearts;
	private int _maxHearts;
	private float _healProgress;

	/// <summary>Loads default heart textures and defers binding to the player's health node.</summary>
	public override void _Ready()
	{
		_container = GetNode<HBoxContainer>("HeartContainer");
		_containerBasePos = _container.Position;

		FullHeartTexture ??= GD.Load<Texture2D>(DefaultFullHeartPath);
		EmptyHeartTexture ??= GD.Load<Texture2D>(DefaultEmptyHeartPath);
		HealFillHeartTexture ??= GD.Load<Texture2D>(DefaultHealHeartPath);

		CallDeferred(nameof(BindToPlayerHealth));
	}

	/// <summary>Disconnects all player health event handlers when leaving the scene tree.</summary>
	public override void _ExitTree()
	{
		UnbindFromPlayerHealth();
	}

	/// <summary>Updates damage shake, heal pop, and active light-healing pulse animations.</summary>
	/// <param name="delta">The elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;

		// Subtle HUD shake when taking damage
		if (_shakeTimer > 0.0f)
		{
			_shakeTimer = Mathf.Max(0.0f, _shakeTimer - dt);
			float intensity = (_shakeTimer / 0.22f) * 3.0f;
			float offsetX = Mathf.Sin(_shakeTimer * 95.0f) * intensity;
			float offsetY = Mathf.Cos(_shakeTimer * 75.0f) * intensity * 0.5f;
			_container.Position = _containerBasePos + new Vector2(offsetX, offsetY);
			if (_shakeTimer <= 0.0f)
			{
				_container.Position = _containerBasePos;
			}
		}

		// Scale-pop animation on newly healed hearts
		for (int i = 0; i < _slots.Count; i++)
		{
			HeartSlot slot = _slots[i];
			if (slot.PopTimer > 0.0f)
			{
				slot.PopTimer = Mathf.Max(0.0f, slot.PopTimer - dt);
				float t = 1.0f - (slot.PopTimer / 0.28f);
				float scale = 1.0f + Mathf.Sin(t * Mathf.Pi) * 0.35f;
				slot.Root.Scale = Vector2.One * scale;
				if (slot.PopTimer <= 0.0f)
				{
					slot.Root.Scale = Vector2.One;
				}
			}
		}

		// Gentle pulse on the currently-filling heart while standing in light
		if (_healProgress > 0.0f && _currentHearts >= 0 && _currentHearts < _slots.Count)
		{
			_healPulseTime += dt * 7.0f;
			HeartSlot activeSlot = _slots[_currentHearts];
			float glow = 0.85f + 0.15f * Mathf.Sin(_healPulseTime);
			activeSlot.HealIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, glow);
		}
	}

	/// <summary>Locates the player health node, subscribes to its signals, and syncs the HUD.</summary>
	private void BindToPlayerHealth()
	{
		UnbindFromPlayerHealth();

		if (!PlayerHealthPath.IsEmpty)
		{
			_playerHealth = GetNodeOrNull<PlayerHealth>(PlayerHealthPath);
		}

		_playerHealth ??= GetTree()?.GetFirstNodeInGroup("player_health") as PlayerHealth;
		if (_playerHealth == null)
		{
			return;
		}

		_playerHealth.HealthChanged += OnHealthChanged;
		_playerHealth.Damaged += OnDamaged;
		_playerHealth.Healed += OnHealed;
		_playerHealth.HealProgressChanged += OnHealProgressChanged;

		OnHealthChanged(_playerHealth.CurrentHearts, _playerHealth.MaxHearts);
		OnHealProgressChanged(_playerHealth.HealProgress);
	}

	/// <summary>Unsubscribes from the currently bound player health node if still valid.</summary>
	private void UnbindFromPlayerHealth()
	{
		if (_playerHealth == null || !GodotObject.IsInstanceValid(_playerHealth))
		{
			_playerHealth = null;
			return;
		}

		_playerHealth.HealthChanged -= OnHealthChanged;
		_playerHealth.Damaged -= OnDamaged;
		_playerHealth.Healed -= OnHealed;
		_playerHealth.HealProgressChanged -= OnHealProgressChanged;
		_playerHealth = null;
	}

	/// <summary>Recreates the heart UI slots to match the specified maximum heart count.</summary>
	/// <param name="maxHearts">The total number of heart slots to create.</param>
	private void RebuildHeartSlots(int maxHearts)
	{
		foreach (Node child in _container.GetChildren())
		{
			child.QueueFree();
		}
		_slots.Clear();

		for (int i = 0; i < maxHearts; i++)
		{
			var root = new Control
			{
				CustomMinimumSize = HeartSize,
				Size = HeartSize,
				PivotOffset = HeartSize * 0.5f,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};

			var emptyIcon = CreateHeartTextureRect(EmptyHeartTexture);
			root.AddChild(emptyIcon);

			var fullIcon = CreateHeartTextureRect(FullHeartTexture);
			root.AddChild(fullIcon);

			var healClip = new Control
			{
				ClipContents = true,
				Visible = false,
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Size = new Vector2(HeartSize.X, 0.0f),
				Position = new Vector2(0.0f, HeartSize.Y)
			};

			var healIcon = CreateHeartTextureRect(HealFillHeartTexture);
			healIcon.Size = HeartSize;
			healIcon.Position = new Vector2(0.0f, -HeartSize.Y);
			healClip.AddChild(healIcon);
			root.AddChild(healClip);

			_container.AddChild(root);

			_slots.Add(new HeartSlot
			{
				Root = root,
				FullIcon = fullIcon,
				HealClip = healClip,
				HealIcon = healIcon
			});
		}
	}

	/// <summary>Creates a pixel-crisp texture rect configured for a heart icon.</summary>
	/// <param name="texture">The texture to display in the icon.</param>
	/// <returns>The configured <see cref="TextureRect"/> control.</returns>
	private TextureRect CreateHeartTextureRect(Texture2D texture)
	{
		return new TextureRect
		{
			Texture = texture,
			TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			Size = HeartSize,
			CustomMinimumSize = HeartSize,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
	}

	/// <summary>Updates displayed hearts and rebuilds slots when maximum health changes.</summary>
	/// <param name="currentHearts">The player's current heart count.</param>
	/// <param name="maxHearts">The player's maximum heart count.</param>
	private void OnHealthChanged(int currentHearts, int maxHearts)
	{
		_currentHearts = currentHearts;
		if (maxHearts != _maxHearts || _slots.Count != maxHearts)
		{
			_maxHearts = maxHearts;
			RebuildHeartSlots(maxHearts);
		}

		RefreshHearts();
	}

	/// <summary>Triggers the HUD shake timer when the player takes damage.</summary>
	/// <param name="amount">The amount of damage taken.</param>
	/// <param name="currentHearts">The remaining heart count after damage.</param>
	/// <param name="maxHearts">The player's maximum heart count.</param>
	/// <param name="knockbackDir">The knockback direction vector of the hit.</param>
	private void OnDamaged(int amount, int currentHearts, int maxHearts, Vector2 knockbackDir)
	{
		_shakeTimer = 0.22f;
	}

	/// <summary>Starts the scale-pop animation on newly restored hearts.</summary>
	/// <param name="amount">The number of hearts healed.</param>
	/// <param name="currentHearts">The current heart count after healing.</param>
	/// <param name="maxHearts">The player's maximum heart count.</param>
	private void OnHealed(int amount, int currentHearts, int maxHearts)
	{
		int startIdx = Mathf.Max(0, currentHearts - amount);
		for (int i = startIdx; i < currentHearts && i < _slots.Count; i++)
		{
			_slots[i].PopTimer = 0.28f;
		}
	}

	/// <summary>Updates the fractional heal fill progress for the next empty heart.</summary>
	/// <param name="progress">The normalized heal progress between 0 and 1.</param>
	private void OnHealProgressChanged(float progress)
	{
		_healProgress = Mathf.Clamp(progress, 0.0f, 1.0f);
		RefreshHealOverlay();
	}

	/// <summary>Updates the visibility of filled heart icons and refreshes the heal overlay.</summary>
	private void RefreshHearts()
	{
		for (int i = 0; i < _slots.Count; i++)
		{
			_slots[i].FullIcon.Visible = i < _currentHearts;
		}

		RefreshHealOverlay();
	}

	/// <summary>Updates the clipping height and visibility of the partial-heal heart overlay.</summary>
	private void RefreshHealOverlay()
	{
		for (int i = 0; i < _slots.Count; i++)
		{
			HeartSlot slot = _slots[i];
			bool showFill = i == _currentHearts && _healProgress > 0.001f && _currentHearts < _maxHearts;
			slot.HealClip.Visible = showFill;

			if (showFill)
			{
				float fillHeight = HeartSize.Y * _healProgress;
				slot.HealClip.Position = new Vector2(0.0f, HeartSize.Y - fillHeight);
				slot.HealClip.Size = new Vector2(HeartSize.X, fillHeight);
				slot.HealIcon.Position = new Vector2(0.0f, fillHeight - HeartSize.Y);
				slot.HealIcon.Size = HeartSize;
			}
		}
	}
}
