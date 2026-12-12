using Godot;
using System.Collections.Generic;

[Tool]
public partial class MouseCursorEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.MouseCursor;

	private enum SelectionShape
	{
		Rectangle = 0,
		Circle = 1,
		Triangle = 2,
		Diamond = 3
	}

	private enum ZonePhase
	{
		Drawing,
		WarningLock,
		ExecuteDelete
	}

	private sealed class ActiveSelectionZone
	{
		public SelectionShape Shape;
		public Vector2 CenterWorld;
		public float Radius;
		public Vector2[] ContourWorld;       // Closed loop of vertices to trace edge-by-edge
		public float[] CumulativeLengths;    // Precomputed cumulative arc lengths along ContourWorld
		public float TotalPerimeter;
		public ZonePhase Phase;
		public float PhaseTimer;
		public float PhaseDuration;
		public bool IsRageZone;
		public bool HitPlayer;
	}

	[ExportGroup("Mouse Cursor Movement & Selection")]
	[Export] public float ChaseSpeed { get; set; } = 220.0f;
	[Export] public float RageChaseSpeed { get; set; } = 280.0f;
	[Export] public float ChaseLeadDistance { get; set; } = 48.0f;
	[Export] public float ZoneLeadTime { get; set; } = 0.38f;
	[Export] public float DrawDuration { get; set; } = 0.42f;
	[Export] public float RageDrawDuration { get; set; } = 0.28f;
	[Export] public float LockDuration { get; set; } = 0.44f;
	[Export] public float ExecuteDuration { get; set; } = 0.20f;
	[Export] public float NormalAttackCooldown { get; set; } = 1.05f;
	[Export] public float ShapeRadius { get; set; } = 25.0f;
	[Export] public int SelectionDamage { get; set; } = 1;

	[ExportGroup("Rage Mode (< 50% HP) — Rapid Edge-Tracing Chain")]
	[Export(PropertyHint.Range, "3,5,1")] public int RageChainLength { get; set; } = 4;
	[Export] public float RageChainStepGap { get; set; } = 0.14f;
	[Export] public float RageChainCooldown { get; set; } = 0.90f;

	public bool IsEnraged => CurrentHp > 0 && CurrentHp <= MaxHp / 2;

	private readonly List<ActiveSelectionZone> _zones = new();
	private ActiveSelectionZone _currentlyDrawingZone;
	private int _chainRemaining;
	private float _spawnTimer;
	private float _time;
	private Vector2 _smoothedPlayerVel;
	private float _lastMoveDirX;
	private float _playerIdleTimer = 1.0f;
	private Label _rageLabel;

	protected override void OnEnemyReady()
	{
		ReceivesKnockback = false;
		// Extra safety: never physically collide with the player body
		foreach (Node node in GetTree().GetNodesInGroup("player"))
		{
			if (node is PhysicsBody2D body)
			{
				AddCollisionExceptionWith(body);
			}
		}

		_rageLabel = GetNodeOrNull<Label>("RageLabel");
		if (_rageLabel != null)
		{
			_rageLabel.Visible = false;
		}
		_spawnTimer = 0.45f;
	}

	protected override Color GetDefaultModulate()
	{
		return IsEnraged ? new Color(1.38f, 0.68f, 0.78f, 1.0f) : Colors.White;
	}

	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_time += dt;
		Node2D player = GetActivePlayer();

		// Track player's movement velocity & walking direction so the cursor leads AHEAD of the player
		if (player is CharacterBody2D pBody)
		{
			_smoothedPlayerVel = _smoothedPlayerVel.Lerp(pBody.Velocity, Mathf.Clamp(dt * 12.0f, 0.0f, 1.0f));
			if (Mathf.Abs(pBody.Velocity.X) > 12.0f)
			{
				_lastMoveDirX = Mathf.Sign(pBody.Velocity.X);
				_playerIdleTimer = 0.0f;
			}
			else
			{
				_playerIdleTimer += dt;
			}
		}
		else
		{
			_smoothedPlayerVel = _smoothedPlayerVel.Lerp(Vector2.Zero, Mathf.Clamp(dt * 8.0f, 0.0f, 1.0f));
			_playerIdleTimer += dt;
		}

		// 1. Update all active zones independently
		UpdateActiveZones(dt, player);

		// 2. If currently drawing a shape, zip the cursor tip rapidly along EVERY edge of the contour!
		if (_currentlyDrawingZone != null)
		{
			float progress = 1.0f - Mathf.Clamp(
				_currentlyDrawingZone.PhaseTimer / Mathf.Max(0.01f, _currentlyDrawingZone.PhaseDuration),
				0.0f, 1.0f
			);
			Vector2 penPos = SamplePointAlongContour(_currentlyDrawingZone, progress);
			GlobalPosition = GlobalPosition.Lerp(penPos, Mathf.Clamp(dt * 42.0f, 0.0f, 1.0f));
		}
		else
		{
			// Not actively tracing an edge right now -> move AHEAD in the direction the player is walking!
			bool playerInRange = player != null && GlobalPosition.DistanceTo(player.GlobalPosition) <= DetectionRange * (IsEnraged ? 1.35f : 1.0f);
			if (playerInRange)
			{
				float speed = IsEnraged ? RageChaseSpeed : ChaseSpeed;
				Vector2 moveLead = ComputeMovementLead(forZone: false, isRage: IsEnraged);
				Vector2 sway = new Vector2(
					Mathf.Sin(_time * (IsEnraged ? 4.8f : 2.5f)) * 12.0f,
					-22.0f + Mathf.Cos(_time * (IsEnraged ? 5.4f : 2.8f)) * 6.0f
				);
				Vector2 targetPos = player.GlobalPosition + moveLead + sway;
				GlobalPosition = GlobalPosition.MoveToward(targetPos, speed * dt);

				_spawnTimer -= dt;
				if (_spawnTimer <= 0.0f)
				{
					if (IsEnraged)
					{
						if (_chainRemaining <= 0)
						{
							_chainRemaining = GD.RandRange(3, Mathf.Clamp(RageChainLength + 1, 3, 5));
						}

						StartDrawingZone(player, isRage: true);
						_chainRemaining--;
					}
					else if (_zones.Count == 0)
					{
						_chainRemaining = 0;
						StartDrawingZone(player, isRage: false);
					}
				}
			}
			else
			{
				_chainRemaining = 0;
			}
		}

		UpdateVisualState();
		QueueRedraw();
	}

	private void StartDrawingZone(Node2D player, bool isRage)
	{
		float playerSpeed = player is CharacterBody2D pBody ? Mathf.Abs(pBody.Velocity.X) : 0.0f;
		SelectionShape shape;
		if (isRage)
		{
			shape = (SelectionShape)(GD.Randi() % 4);
		}
		else if (playerSpeed > 75.0f)
		{
			// Moving fast -> randomly pick wider Rectangle or Diamond leading ahead
			shape = GD.Randf() < 0.5f ? SelectionShape.Rectangle : SelectionShape.Diamond;
		}
		else
		{
			// Stationary/slow -> randomly pick Circle or Triangle (or any shape)
			shape = (SelectionShape)(GD.Randi() % 4);
		}

		Vector2 lead = ComputeMovementLead(forZone: true, isRage: isRage);
		if (isRage)
		{
			lead += new Vector2((float)GD.RandRange(-14.0, 14.0), (float)GD.RandRange(-8.0, 6.0));
		}

		Vector2 center = player.GlobalPosition + new Vector2(0.0f, -4.0f) + lead;
		float radius = ShapeRadius * (float)GD.RandRange(isRage ? 0.82 : 0.90, isRage ? 1.08 : 1.05);

		Vector2[] contour = BuildClosedContour(shape, center, radius);
		float[] cumLen = new float[contour.Length];
		float total = 0.0f;
		cumLen[0] = 0.0f;
		for (int i = 1; i < contour.Length; i++)
		{
			total += contour[i - 1].DistanceTo(contour[i]);
			cumLen[i] = total;
		}

		float drawDur = isRage ? RageDrawDuration : DrawDuration;
		var zone = new ActiveSelectionZone
		{
			Shape = shape,
			CenterWorld = center,
			Radius = radius,
			ContourWorld = contour,
			CumulativeLengths = cumLen,
			TotalPerimeter = Mathf.Max(1.0f, total),
			Phase = ZonePhase.Drawing,
			PhaseTimer = drawDur,
			PhaseDuration = drawDur,
			IsRageZone = isRage,
			HitPlayer = false
		};

		_zones.Add(zone);
		_currentlyDrawingZone = zone;
	}

	private Vector2 ComputeMovementLead(bool forZone, bool isRage)
	{
		// Fade out forward lead smoothly if the player has been standing still
		float moveWeight = 1.0f - Mathf.Clamp((_playerIdleTimer - 0.12f) / 0.35f, 0.0f, 1.0f);
		if (moveWeight <= 0.01f || Mathf.IsZeroApprox(_lastMoveDirX))
		{
			return Vector2.Zero;
		}

		if (forZone)
		{
			float leadTime = ZoneLeadTime * (isRage ? 1.12f : 1.0f);
			float velLeadX = _smoothedPlayerVel.X * leadTime;
			// Ensure the zone projects clearly into the player's running path
			float minAheadX = _lastMoveDirX * (isRage ? 28.0f : 24.0f);
			float finalX = Mathf.Abs(velLeadX) > Mathf.Abs(minAheadX)
				? velLeadX
				: Mathf.Lerp(velLeadX, minAheadX, 0.75f);
			finalX = Mathf.Clamp(finalX, -82.0f, 82.0f) * moveWeight;
			float finalY = Mathf.Clamp(_smoothedPlayerVel.Y * 0.14f, -18.0f, 14.0f) * moveWeight;
			return new Vector2(finalX, finalY);
		}
		else
		{
			float velLeadX = _smoothedPlayerVel.X * (isRage ? 0.52f : 0.45f);
			float minAheadX = _lastMoveDirX * (isRage ? ChaseLeadDistance * 1.15f : ChaseLeadDistance);
			float finalX = Mathf.Abs(velLeadX) > Mathf.Abs(minAheadX)
				? velLeadX
				: minAheadX;
			finalX = Mathf.Clamp(finalX, -90.0f, 90.0f) * moveWeight;
			float finalY = Mathf.Clamp(_smoothedPlayerVel.Y * 0.16f, -22.0f, 14.0f) * moveWeight;
			return new Vector2(finalX, finalY);
		}
	}

	private void UpdateActiveZones(float dt, Node2D player)
	{
		for (int i = _zones.Count - 1; i >= 0; i--)
		{
			ActiveSelectionZone z = _zones[i];
			z.PhaseTimer -= dt;

			if (z.Phase == ZonePhase.ExecuteDelete && !z.HitPlayer && player != null && IsPlayerInsideZone(player, z))
			{
				PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
				if (health != null)
				{
					z.HitPlayer = true;
					Vector2 pushDir = player.GlobalPosition - z.CenterWorld;
					if (pushDir.LengthSquared() < 1.0f)
					{
						pushDir = Vector2.Up;
					}
					DealDamageToPlayer(health, SelectionDamage, pushDir.Normalized());
				}
			}

			if (z.PhaseTimer <= 0.0f)
			{
				if (z.Phase == ZonePhase.Drawing)
				{
					z.Phase = ZonePhase.WarningLock;
					z.PhaseDuration = z.IsRageZone ? LockDuration * 0.90f : LockDuration;
					z.PhaseTimer = z.PhaseDuration;

					if (_currentlyDrawingZone == z)
					{
						_currentlyDrawingZone = null;
						// Immediately chase & start next zone in chain (or enter cooldown)
						if (IsEnraged && _chainRemaining > 0)
						{
							_spawnTimer = RageChainStepGap;
						}
						else
						{
							_spawnTimer = IsEnraged ? RageChainCooldown : NormalAttackCooldown;
						}
					}
				}
				else if (z.Phase == ZonePhase.WarningLock)
				{
					z.Phase = ZonePhase.ExecuteDelete;
					z.PhaseDuration = ExecuteDuration;
					z.PhaseTimer = z.PhaseDuration;
				}
				else
				{
					_zones.RemoveAt(i);
				}
			}
		}
	}

	private void UpdateVisualState()
	{
		if (_rageLabel != null)
		{
			_rageLabel.Visible = IsEnraged;
			if (IsEnraged)
			{
				_rageLabel.Text = _chainRemaining > 0 || _currentlyDrawingZone != null ? "CHAIN!" : "RAGE!";
			}
		}

		if (Sprite != null && HitFlashTimer <= 0.0f)
		{
			Sprite.Offset = Vector2.Zero;
			Sprite.Modulate = GetDefaultModulate();
		}
	}

	private static Vector2 SamplePointAlongContour(ActiveSelectionZone zone, float progress)
	{
		float targetDist = Mathf.Clamp(progress, 0.0f, 1.0f) * zone.TotalPerimeter;
		for (int i = 1; i < zone.ContourWorld.Length; i++)
		{
			if (targetDist <= zone.CumulativeLengths[i] || i == zone.ContourWorld.Length - 1)
			{
				float segStart = zone.CumulativeLengths[i - 1];
				float segLen = Mathf.Max(0.001f, zone.CumulativeLengths[i] - segStart);
				float t = Mathf.Clamp((targetDist - segStart) / segLen, 0.0f, 1.0f);
				return zone.ContourWorld[i - 1].Lerp(zone.ContourWorld[i], t);
			}
		}

		return zone.ContourWorld[0];
	}

	private static bool IsPlayerInsideZone(Node2D player, ActiveSelectionZone zone)
	{
		Vector2 p = player.GlobalPosition;
		Vector2[] samplePoints =
		{
			p,
			p + new Vector2(0.0f, -8.0f),
			p + new Vector2(0.0f, 8.0f)
		};

		foreach (Vector2 pt in samplePoints)
		{
			switch (zone.Shape)
			{
				case SelectionShape.Rectangle:
				{
					Vector2 half = new Vector2(zone.Radius * 1.15f, zone.Radius * 0.85f);
					if (new Rect2(zone.CenterWorld - half, half * 2.0f).HasPoint(pt))
					{
						return true;
					}
					break;
				}
				case SelectionShape.Circle:
					if (pt.DistanceTo(zone.CenterWorld) <= zone.Radius)
					{
						return true;
					}
					break;
				default:
					if (zone.ContourWorld != null && Geometry2D.IsPointInPolygon(pt, zone.ContourWorld))
					{
						return true;
					}
					break;
			}
		}

		return false;
	}

	private static Vector2[] BuildClosedContour(SelectionShape shape, Vector2 center, float radius)
	{
		switch (shape)
		{
			case SelectionShape.Rectangle:
			{
				Vector2 h = new Vector2(radius * 1.15f, radius * 0.85f);
				Vector2 tl = center + new Vector2(-h.X, -h.Y);
				Vector2 tr = center + new Vector2(h.X, -h.Y);
				Vector2 br = center + new Vector2(h.X, h.Y);
				Vector2 bl = center + new Vector2(-h.X, h.Y);
				return new[] { tl, tr, br, bl, tl };
			}
			case SelectionShape.Circle:
			{
				const int segs = 20;
				Vector2[] pts = new Vector2[segs + 1];
				for (int i = 0; i <= segs; i++)
				{
					float a = -Mathf.Pi * 0.5f + Mathf.Tau * i / segs;
					pts[i] = center + Vector2.FromAngle(a) * radius;
				}
				return pts;
			}
			case SelectionShape.Triangle:
			{
				Vector2 top = center + new Vector2(0.0f, -radius * 1.25f);
				Vector2 br = center + new Vector2(radius * 1.2f, radius * 0.95f);
				Vector2 bl = center + new Vector2(-radius * 1.2f, radius * 0.95f);
				return new[] { top, br, bl, top };
			}
			default: // Diamond
			{
				Vector2 top = center + new Vector2(0.0f, -radius * 1.2f);
				Vector2 right = center + new Vector2(radius * 1.25f, 0.0f);
				Vector2 bottom = center + new Vector2(0.0f, radius * 1.2f);
				Vector2 left = center + new Vector2(-radius * 1.25f, 0.0f);
				return new[] { top, right, bottom, left, top };
			}
		}
	}

	public override void _Draw()
	{
		if (Engine.IsEditorHint() || _zones.Count == 0)
		{
			return;
		}

		foreach (ActiveSelectionZone zone in _zones)
		{
			DrawZone(zone);
		}
	}

	private void DrawZone(ActiveSelectionZone zone)
	{
		if (zone.ContourWorld == null || zone.ContourWorld.Length < 3)
		{
			return;
		}

		if (zone.Phase == ZonePhase.Drawing)
		{
			// Trace the edges progressively from 0% -> 100% right behind the cursor tip!
			float progress = 1.0f - Mathf.Clamp(zone.PhaseTimer / Mathf.Max(0.01f, zone.PhaseDuration), 0.0f, 1.0f);
			float drawnDist = progress * zone.TotalPerimeter;

			List<Vector2> partialLocal = new() { ToLocal(zone.ContourWorld[0]) };
			for (int i = 1; i < zone.ContourWorld.Length; i++)
			{
				if (drawnDist >= zone.CumulativeLengths[i])
				{
					partialLocal.Add(ToLocal(zone.ContourWorld[i]));
				}
				else
				{
					float segStart = zone.CumulativeLengths[i - 1];
					float segLen = Mathf.Max(0.001f, zone.CumulativeLengths[i] - segStart);
					float t = Mathf.Clamp((drawnDist - segStart) / segLen, 0.0f, 1.0f);
					Vector2 tipWorld = zone.ContourWorld[i - 1].Lerp(zone.ContourWorld[i], t);
					partialLocal.Add(ToLocal(tipWorld));
					break;
				}
			}

			Color lineCol = zone.IsRageZone
				? new Color(0.95f, 0.58f, 1.0f, 0.98f)
				: new Color(0.55f, 0.86f, 1.0f, 0.98f);
			Color faintFill = zone.IsRageZone
				? new Color(0.75f, 0.28f, 1.0f, 0.12f * progress)
				: new Color(0.22f, 0.56f, 1.0f, 0.12f * progress);

			if (partialLocal.Count >= 3)
			{
				DrawColoredPolygon(partialLocal.ToArray(), faintFill);
			}

			if (partialLocal.Count >= 2)
			{
				DrawPolyline(partialLocal.ToArray(), lineCol, 1.8f);
				// Bright pen-tip spark at the cursor's active drawing point
				DrawCircle(partialLocal[partialLocal.Count - 1], 2.2f, Colors.White);
			}
			return;
		}

		// Completed shape: build local closed contour for filled WarningLock & ExecuteDelete
		Vector2[] fullLocal = new Vector2[zone.ContourWorld.Length];
		for (int i = 0; i < zone.ContourWorld.Length; i++)
		{
			fullLocal[i] = ToLocal(zone.ContourWorld[i]);
		}

		// Polygon fill excludes the duplicate closing vertex
		Vector2[] polyLocal = new Vector2[zone.ContourWorld.Length - 1];
		System.Array.Copy(fullLocal, polyLocal, polyLocal.Length);

		Color fillColor;
		Color borderColor;
		if (zone.Phase == ZonePhase.WarningLock)
		{
			bool blink = ((int)(_time * 28.0f) % 2) == 0;
			fillColor = blink ? new Color(1.0f, 0.28f, 0.38f, 0.36f) : new Color(1.0f, 0.65f, 0.22f, 0.24f);
			borderColor = blink ? new Color(1.0f, 0.45f, 0.52f, 1.0f) : new Color(1.0f, 0.92f, 0.62f, 1.0f);
		}
		else
		{
			float fade = Mathf.Clamp(zone.PhaseTimer / Mathf.Max(0.01f, zone.PhaseDuration), 0.0f, 1.0f);
			fillColor = new Color(1.0f, 0.20f, 0.35f, 0.82f * fade);
			borderColor = new Color(1.0f, 1.0f, 1.0f, fade);
		}

		DrawColoredPolygon(polyLocal, fillColor);
		DrawPolyline(fullLocal, borderColor, 1.6f);
	}
}
