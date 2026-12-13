using Godot;
using System.Collections.Generic;

/// <summary>
/// Flying desktop cursor enemy that traces geometric selection zones and deletes players caught inside.
/// </summary>
[Tool]
public partial class MouseCursorEnemy : EnemyBase
{
	public override EnemyType EnemyKind => EnemyType.MouseCursor;

	/// <summary>
	/// Defines the geometric selection zone shapes traced by the cursor enemy.
	/// </summary>
	private enum SelectionShape
	{
		Rectangle = 0,
		Circle = 1,
		Triangle = 2,
		Diamond = 3
	}

	/// <summary>
	/// Tracks the lifecycle phase of an active selection zone.
	/// </summary>
	private enum ZonePhase
	{
		Drawing,
		WarningLock,
		ExecuteDelete
	}

	/// <summary>
	/// Represents the context-menu attack commands available to the cursor enemy.
	/// </summary>
	private enum CursorCommand
	{
		Delete = 0,
		CopyPaste = 1,
		RageChain = 2
	}

	/// <summary>
	/// Holds runtime geometry, timing, and state data for a single active selection zone.
	/// </summary>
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
		public bool SpawnPasteOnLock;
		public bool IsPasteEcho;
		public Vector2 PasteSourceWorld;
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
	[Export] public float NotRespondingDuration { get; set; } = 1.55f;
	[Export] public float ContextMenuDuration { get; set; } = 0.52f;

	public bool IsEnraged => CurrentHp > 0 && CurrentHp <= MaxHp / 2;
	public bool IsNotResponding => _notRespondingTimer > 0.0f;

	private readonly List<ActiveSelectionZone> _zones = new();
	private ActiveSelectionZone _currentlyDrawingZone;
	private int _chainRemaining;
	private float _spawnTimer;
	private float _time;
	private float _contextMenuTimer;
	private CursorCommand _pendingCommand = CursorCommand.Delete;
	private Vector2 _contextMenuWorldPos;
	private float _notRespondingTimer;
	private Vector2 _smoothedPlayerVel;
	private float _lastMoveDirX;
	private float _playerIdleTimer = 1.0f;
	private Label _rageLabel;
	private Font _uiFont;

	/// <summary>
	/// Disables player body collisions, loads UI assets, and initializes the attack timer.
	/// </summary>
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
		_uiFont = GD.Load<Font>("res://assets/fonts/PeaberryDoublespace.ttf") ?? ThemeDB.FallbackFont;
		_spawnTimer = 0.45f;
	}

	/// <summary>
	/// Returns the cursor's default sprite tint, shifting pinkish-red when enraged.
	/// </summary>
	/// <returns>The default sprite modulation color.</returns>
	protected override Color GetDefaultModulate()
	{
		return IsEnraged ? new Color(1.38f, 0.68f, 0.78f, 1.0f) : Colors.White;
	}

	/// <summary>
	/// Tracks player velocity, updates selection zones, handles freezes and context menus, and steers the cursor.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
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

		// 1b. "Keine Rückmeldung..." (Not Responding) freeze window after a Rage Chain!
		if (_notRespondingTimer > 0.0f)
		{
			_notRespondingTimer = Mathf.Max(0.0f, _notRespondingTimer - dt);
			UpdateVisualState();
			QueueRedraw();
			return;
		}

		// 1c. Right-Click Context Menu telegraphing right before launching an attack!
		if (_contextMenuTimer > 0.0f)
		{
			_contextMenuTimer -= dt;
			if (_contextMenuTimer <= 0.0f && player != null)
			{
				ExecutePendingCommand(player);
			}
			UpdateVisualState();
			QueueRedraw();
			return;
		}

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
					if (IsEnraged && _chainRemaining > 0)
					{
						// Already mid-chain -> draw next zone immediately without re-opening context menu
						StartDrawingZone(player, isRage: true, spawnPasteOnLock: false);
						_chainRemaining--;
					}
					else if (_zones.Count == 0 || IsEnraged)
					{
						// Open the retro Right-Click Context Menu to clearly telegraph the next attack!
						OpenContextMenu();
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

	/// <summary>
	/// Opens the retro right-click context menu and selects the next attack command.
	/// </summary>
	private void OpenContextMenu()
	{
		Sfx.MouseClick.Play(this);
		if (IsEnraged)
		{
			// In Rage Mode: alternate between Rage Chain and Copy & Paste!
			_pendingCommand = GD.Randf() < 0.62f ? CursorCommand.RageChain : CursorCommand.CopyPaste;
		}
		else
		{
			// Normal Mode: mix standard Delete and Copy & Paste!
			_pendingCommand = GD.Randf() < 0.50f ? CursorCommand.CopyPaste : CursorCommand.Delete;
		}

		_contextMenuWorldPos = GlobalPosition + new Vector2(8.0f, -6.0f);
		_contextMenuTimer = ContextMenuDuration;
	}

	/// <summary>
	/// Launches the queued context-menu attack command against the player.
	/// </summary>
	/// <param name="player">The active player node to target.</param>
	private void ExecutePendingCommand(Node2D player)
	{
		switch (_pendingCommand)
		{
			case CursorCommand.RageChain:
				_chainRemaining = GD.RandRange(3, Mathf.Clamp(RageChainLength, 3, 4));
				StartDrawingZone(player, isRage: true, spawnPasteOnLock: false);
				_chainRemaining--;
				break;

			case CursorCommand.CopyPaste:
				_chainRemaining = 0;
				StartDrawingZone(player, isRage: IsEnraged, spawnPasteOnLock: true);
				break;

			default:
				_chainRemaining = 0;
				StartDrawingZone(player, isRage: false, spawnPasteOnLock: false);
				break;
		}
	}

	/// <summary>
	/// Creates a new selection zone ahead of the player and begins tracing its contour.
	/// </summary>
	/// <param name="player">The active player node to lead and target.</param>
	/// <param name="isRage">Whether the zone uses faster rage-mode settings.</param>
	/// <param name="spawnPasteOnLock">Whether to spawn a copy-paste echo zone once drawing completes.</param>
	private void StartDrawingZone(Node2D player, bool isRage, bool spawnPasteOnLock)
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
			SpawnPasteOnLock = spawnPasteOnLock,
			IsPasteEcho = false,
			HitPlayer = false
		};

		_zones.Add(zone);
		_currentlyDrawingZone = zone;
	}

	/// <summary>
	/// Spawns a Ctrl+V echo selection zone offset from a source zone in warning-lock phase.
	/// </summary>
	/// <param name="source">The original selection zone being duplicated.</param>
	/// <param name="player">The active player node used to choose the paste direction.</param>
	private void SpawnPasteEchoZone(ActiveSelectionZone source, Node2D player)
	{
		float dirX = !Mathf.IsZeroApprox(_lastMoveDirX) ? _lastMoveDirX : (GD.Randf() < 0.5f ? 1.0f : -1.0f);
		if (player != null && Mathf.Abs(player.GlobalPosition.X - source.CenterWorld.X) > 10.0f)
		{
			dirX = Mathf.Sign(player.GlobalPosition.X - source.CenterWorld.X);
		}

		Vector2 pasteCenter = source.CenterWorld + new Vector2(dirX * (source.Radius * 2.05f), (float)GD.RandRange(-10.0, 6.0));
		Vector2[] contour = BuildClosedContour(source.Shape, pasteCenter, source.Radius);
		float[] cumLen = new float[contour.Length];
		float total = 0.0f;
		cumLen[0] = 0.0f;
		for (int i = 1; i < contour.Length; i++)
		{
			total += contour[i - 1].DistanceTo(contour[i]);
			cumLen[i] = total;
		}

		var echo = new ActiveSelectionZone
		{
			Shape = source.Shape,
			CenterWorld = pasteCenter,
			Radius = source.Radius,
			ContourWorld = contour,
			CumulativeLengths = cumLen,
			TotalPerimeter = Mathf.Max(1.0f, total),
			Phase = ZonePhase.WarningLock,
			PhaseDuration = LockDuration * 1.32f, // generous warning so the Ctrl+V Paste is super fair & readable!
			PhaseTimer = LockDuration * 1.32f,
			IsRageZone = source.IsRageZone,
			SpawnPasteOnLock = false,
			IsPasteEcho = true,
			PasteSourceWorld = source.CenterWorld,
			HitPlayer = false
		};

		_zones.Add(echo);
	}

	/// <summary>
	/// Computes a forward predictive offset based on smoothed player movement velocity.
	/// </summary>
	/// <param name="forZone">True to compute lead for zone placement; false for cursor chasing.</param>
	/// <param name="isRage">Whether to apply rage-mode lead multipliers.</param>
	/// <returns>The predicted offset vector in pixels.</returns>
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

	/// <summary>
	/// Advances timers on all active zones, transitions their phases, and damages players caught during execution.
	/// </summary>
	/// <param name="dt">Elapsed physics frame time in seconds.</param>
	/// <param name="player">The active player node, or null if unavailable.</param>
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

					if (z.SpawnPasteOnLock)
					{
						z.SpawnPasteOnLock = false;
						SpawnPasteEchoZone(z, player);
					}

					if (_currentlyDrawingZone == z)
					{
						_currentlyDrawingZone = null;
						// Immediately chase & start next zone in chain (or trigger "Keine Rückmeldung..." freeze after Rage Chain!)
						if (IsEnraged && _chainRemaining > 0)
						{
							_spawnTimer = RageChainStepGap;
						}
						else if (_pendingCommand == CursorCommand.RageChain && IsEnraged)
						{
							_notRespondingTimer = NotRespondingDuration;
							_spawnTimer = RageChainCooldown;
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

	/// <summary>
	/// Updates the status label and cursor tint for enraged and not-responding states.
	/// </summary>
	private void UpdateVisualState()
	{
		if (_rageLabel != null)
		{
			if (IsNotResponding)
			{
				_rageLabel.Visible = true;
				_rageLabel.Text = "Not Responding...";
				_rageLabel.AddThemeColorOverride("font_color", new Color(0.65f, 0.92f, 1.0f, 1.0f));
			}
			else if (IsEnraged)
			{
				_rageLabel.Visible = true;
				_rageLabel.Text = _chainRemaining > 0 || _currentlyDrawingZone != null ? "CHAIN!" : "RAGE!";
				_rageLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.36f, 0.48f, 1.0f));
			}
			else
			{
				_rageLabel.Visible = false;
			}
		}

		if (Sprite != null && HitFlashTimer <= 0.0f)
		{
			Sprite.Offset = Vector2.Zero;
			Sprite.Modulate = IsNotResponding
				? new Color(0.75f, 0.85f, 1.0f, 0.88f)
				: GetDefaultModulate();
		}
	}

	/// <summary>
	/// Samples a world-space point along a zone's closed perimeter at the given normalized progress.
	/// </summary>
	/// <param name="zone">The selection zone whose contour is sampled.</param>
	/// <param name="progress">Normalized distance along the perimeter from 0 to 1.</param>
	/// <returns>The interpolated world position on the contour.</returns>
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

	/// <summary>
	/// Checks whether any of the player's vertical body sample points lie inside the selection zone.
	/// </summary>
	/// <param name="player">The player node to test.</param>
	/// <param name="zone">The selection zone to test against.</param>
	/// <returns>True if the player overlaps the zone; otherwise, false.</returns>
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

	/// <summary>
	/// Builds a closed world-space polygon contour for the specified selection shape.
	/// </summary>
	/// <param name="shape">The geometric shape to construct.</param>
	/// <param name="center">World-space center of the shape.</param>
	/// <param name="radius">Base radius of the shape in pixels.</param>
	/// <returns>An array of vertices forming a closed loop.</returns>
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

	/// <summary>
	/// Draws all active selection zones, the context menu popup, and the not-responding spinner.
	/// </summary>
	public override void _Draw()
	{
		if (Engine.IsEditorHint())
		{
			return;
		}

		foreach (ActiveSelectionZone zone in _zones)
		{
			DrawZone(zone);
		}

		if (_contextMenuTimer > 0.0f)
		{
			DrawContextMenu();
		}

		if (IsNotResponding)
		{
			DrawLoadingSpinner();
		}
	}

	/// <summary>
	/// Draws the retro OS right-click context menu highlighting the pending attack command.
	/// </summary>
	private void DrawContextMenu()
	{
		Vector2 origin = ToLocal(_contextMenuWorldPos);
		float menuW = 68.0f;
		float rowH = 11.0f;
		float menuH = rowH * 3.0f + 4.0f;

		// Classic retro OS popup window
		DrawRect(new Rect2(origin.X + 2, origin.Y + 2, menuW, menuH), new Color(0.0f, 0.0f, 0.0f, 0.45f));
		DrawRect(new Rect2(origin.X, origin.Y, menuW, menuH), new Color(0.92f, 0.93f, 0.96f, 0.96f));
		DrawRect(new Rect2(origin.X, origin.Y, menuW, menuH), new Color(0.22f, 0.25f, 0.34f, 1.0f), false, 1.2f);

		string[] labels = { "Delete", "Copy & Paste", "Rage Chain" };
		int selectedIdx = (int)_pendingCommand;
		bool clickFlash = _contextMenuTimer < 0.14f && ((int)(_time * 36.0f) % 2 == 0);

		for (int i = 0; i < 3; i++)
		{
			Rect2 rowRect = new Rect2(origin.X + 2, origin.Y + 2 + i * rowH, menuW - 4, rowH);
			bool isSelected = i == selectedIdx;
			if (isSelected)
			{
				Color hl = clickFlash
					? new Color(1.0f, 0.42f, 0.56f, 1.0f)
					: (IsEnraged ? new Color(0.76f, 0.18f, 0.36f, 1.0f) : new Color(0.18f, 0.44f, 0.88f, 1.0f));
				DrawRect(rowRect, hl);
			}

			if (_uiFont != null)
			{
				Color textCol = isSelected ? Colors.White : new Color(0.14f, 0.16f, 0.22f, 1.0f);
				DrawString(_uiFont, new Vector2(rowRect.Position.X + 3, rowRect.Position.Y + 8.5f), labels[i], HorizontalAlignment.Left, -1, 5, textCol);
			}
		}
	}

	/// <summary>
	/// Draws the spinning blue loading ring while the cursor is frozen in its not-responding state.
	/// </summary>
	private void DrawLoadingSpinner()
	{
		// Pixel-art spinning blue loading ring around the frozen cursor!
		Vector2 c = SpriteOffset;
		PixelArtDraw.PixelCircle(this, c, 12.0f, new Color(0.15f, 0.55f, 0.95f, 0.18f), 2.0f);
		float startA = _time * 7.5f;
		PixelArtDraw.PixelArc(this, c, 11.0f, startA, startA + Mathf.Pi * 1.35f, new Color(0.35f, 0.85f, 1.0f, 0.95f), 2.0f);
		PixelArtDraw.PixelArc(this, c, 11.0f, startA + Mathf.Pi * 1.45f, startA + Mathf.Pi * 1.80f, new Color(0.85f, 0.96f, 1.0f, 0.70f), 2.0f);
	}

	/// <summary>
	/// Draws an individual selection zone according to its drawing, warning-lock, or execute phase.
	/// </summary>
	/// <param name="zone">The selection zone to render.</param>
	private void DrawZone(ActiveSelectionZone zone)
	{
		if (zone.ContourWorld == null || zone.ContourWorld.Length < 3)
		{
			return;
		}

		if (zone.Phase == ZonePhase.Drawing)
		{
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
				? new Color(0.75f, 0.28f, 1.0f, 0.14f * progress)
				: new Color(0.22f, 0.56f, 1.0f, 0.14f * progress);

			if (partialLocal.Count >= 3)
			{
				DrawColoredPolygon(partialLocal.ToArray(), faintFill);
			}

			// Stepped pixel-art marching edges + pixel tip spark!
			for (int i = 1; i < partialLocal.Count; i++)
			{
				PixelArtDraw.PixelLine(this, partialLocal[i - 1], partialLocal[i], lineCol, 2.0f);
			}
			if (partialLocal.Count >= 2)
			{
				PixelArtDraw.PixelCrossSpark(this, partialLocal[partialLocal.Count - 1], 1, lineCol, Colors.White, 2.0f);
			}
			return;
		}

		Vector2[] fullLocal = new Vector2[zone.ContourWorld.Length];
		for (int i = 0; i < zone.ContourWorld.Length; i++)
		{
			fullLocal[i] = ToLocal(zone.ContourWorld[i]);
		}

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
		for (int i = 1; i < fullLocal.Length; i++)
		{
			PixelArtDraw.PixelLine(this, fullLocal[i - 1], fullLocal[i], borderColor, 2.0f);
		}

		if (zone.IsPasteEcho)
		{
			Vector2 centerLocal = ToLocal(zone.CenterWorld);
			Vector2 srcLocal = ToLocal(zone.PasteSourceWorld);
			PixelArtDraw.PixelLine(this, srcLocal, centerLocal, new Color(0.45f, 0.94f, 1.0f, 0.78f), 2.0f, dashEvery: 2);
			if (_uiFont != null)
			{
				DrawString(_uiFont, centerLocal + new Vector2(-14.0f, 2.0f), "Ctrl+V", HorizontalAlignment.Left, -1, 5, Colors.White);
			}
		}
	}
}
