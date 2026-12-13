using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Final Boss: ChatGBD ("Generative Bug Destroyer").
/// - Core Loop: 2.5–3.0s Prompting Pause (Dev prompts -> funny ChatGBD reply, boss doesn't attack -> damage window!)
///   -> Attack -> Context-Switch Teleport around the arena.
/// - Phase 1 (100% -> 50% HP, "Übereifriger Assistent"):
///   PromptRing (6 code prompts spawned around player, fired bundled inward),
///   TokenStream (word-by-word code projectiles), HallucinationBurst (half fake hallucinations, half real).
/// - Phase 2 (<= 50% HP, "Salty KI & Error Mode"):
///   Roasts player ("I couldn't produce an answer"), DoublePromptRing, NetworkErrorBoxes,
///   and a shootable [Regenerate Response] healing mechanic at <= 28% HP.
/// </summary>
[Tool]
public partial class ChatGbdBoss : EnemyBase
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const string DefaultTexturePath = "res://assets/enemies/chatgbd.png";

	public override EnemyType EnemyKind => EnemyType.MouseCursor;

	[Signal]
	public delegate void PromptMessageEmittedEventHandler(string speaker, string text);

	[Signal]
	public delegate void RegenerateTriggeredEventHandler(Vector2 nodeWorldPosition);

	[Signal]
	public delegate void RegenerateFinishedEventHandler(bool interrupted);

	[Signal]
	public delegate void PhaseTwoEnteredEventHandler();

	[ExportGroup("ChatGBD Boss")]
	[Export] public bool IsProMode { get; set; } = false;
	[Export] public int BossMaxHpOverride { get; set; } = 48;
	[Export] public PackedScene CodeProjectileScene { get; set; }

	private enum BossState
	{
		Prompting,
		Teleporting,
		Attacking,
		Regenerating,
		Stunned
	}

	private enum AttackPattern
	{
		PromptRing,
		TokenStream,
		HallucinationBurst,
		DoublePromptRing,
		NetworkErrorBoxes
	}

	private static readonly (string DevPrompt, string AiReply)[] Phase1Banter =
	{
		("Dev: \"bitte lösch diesen bug sofort!!\"", "ChatGBD: \"Klar! Hier ist ein völlig überkomplizierter Fix:\""),
		("Dev: \"mach endlich was gegen Glitch!!\"", "ChatGBD: \"Gerne! Ich generiere 100% sicheren Produktionscode...\""),
		("Dev: \"warum funktioniert das nicht?!\"", "ChatGBD: \"Gute Frage! Hier ist eine komplett neue Architektur:\""),
		("Dev: \"schreib einfach bug.delete()!\"", "ChatGBD: \"Aus Sicherheitsgründen umzingele ich ihn erst mit Prompts.\"")
	};

	private static readonly (string DevPrompt, string AiReply)[] Phase2Banter =
	{
		("Dev: \"jetzt lösch ihn endlich!!\"", "ChatGBD: \"Error 429: Zu viele Skill-Issues pro Sekunde.\""),
		("Dev: \"du kostest 20€ im Monat!!\"", "ChatGBD: \"I couldn't produce an answer. Hast du versucht, besser auszuweichen?\""),
		("Dev: \"bitte kein Error jetzt!!\"", "ChatGBD: \"Network Error. Aber keine Sorge, das Problem bist trotzdem du.\""),
		("Dev: \"mach einfach deinen Job!!\"", "ChatGBD: \"Als KI-Modell darf ich sagen: Das sah echt peinlich aus.\"")
	};

	private static readonly string[] RingSnippets =
	{
		"fixBug()",
		"sudo rm",
		"while(1)",
		"return 0",
		"null.exe",
		"patch()",
		"del Bug",
		"throw!"
	};

	private static readonly string[] FakeHallucinations =
	{
		"trustMe()",
		"bug=gone",
		"2+2=5",
		"404_real"
	};

	private static readonly string[] StreamTokensP1 =
	{
		"doesDamage=true",
		"for(i<2) dmg()",
		"speed*=0.5 //slow",
		"// safe: dmg=0",
		"doesDamage=true",
		"gravity=-0.2 //levitate"
	};

	private static readonly string[] StreamTokensP2 =
	{
		"doesDamage=true",
		"for(i<3) dmg()",
		"input*=-1 //invert",
		"while(bug) hit()",
		"doesDamage=true",
		"speed*=0.5 //slow",
		"if(bug){delete();crash();}"
	};

	public bool IsPhaseTwo { get; private set; }
	public bool IsRegenerating => _state == BossState.Regenerating;

	private BossState _state = BossState.Prompting;
	private AttackPattern _currentAttack = AttackPattern.PromptRing;
	private AttackPattern _lastAttack = AttackPattern.NetworkErrorBoxes;

	private Vector2 _homePos;
	private Vector2 _arenaMin;
	private Vector2 _arenaMax;
	private bool _hasCustomArenaBounds;

	private float _stateTimer;
	private float _promptReplyTimer;
	private bool _promptReplySent;
	private string _pendingAiReply = "";
	private int _banterIndex1;
	private int _banterIndex2;

	private float _animTime;
	private float _hoverBaseY;
	private Vector2 _teleportTarget;
	private bool _showTeleportPreview;

	// Attack sub-timers
	private int _attackStep;
	private float _attackSubTimer;

	// Regenerate mechanic
	private bool _regenerateUsed;
	private Vector2 _regenNodePos;
	private float _regenDefenseTimer;

	// Visual floating status & Top-Right Boss HUD
	private Label _statusLabel;
	private CanvasLayer _bossHud;
	private Label _bossTitleLabel;
	private ColorRect _bossHpFill;
	private float _bossHpFullWidth = 286.0f;

	public void SetArenaBounds(Vector2 minWorldPos, Vector2 maxWorldPos)
	{
		_arenaMin = minWorldPos;
		_arenaMax = maxWorldPos;
		_hasCustomArenaBounds = true;
	}

	protected override void OnEnemyReady()
	{
		int targetHp = BossMaxHpOverride > 0 ? BossMaxHpOverride : (IsProMode ? 64 : 48);
		MaxHp = Mathf.Max(20, targetHp);
		CurrentHp = MaxHp;
		ContactDamage = 0; // Non-blocking floating AI boss; projectiles & error popups deal damage
		DetectionRange = 640.0f;
		ReceivesKnockback = false;

		CollisionLayer = 4u;
		CollisionMask = 0u;

		if (EnemyTexture == null)
		{
			EnemyTexture = GD.Load<Texture2D>(DefaultTexturePath);
		}
		CodeProjectileScene ??= GD.Load<PackedScene>("res://scenes/enemies/CodeProjectile.tscn");

		SpriteScale = IsProMode ? new Vector2(1.48f, 1.48f) : new Vector2(1.36f, 1.36f);
		_homePos = GlobalPosition;
		_hoverBaseY = GlobalPosition.Y;

		if (!_hasCustomArenaBounds)
		{
			_arenaMin = _homePos + new Vector2(-240.0f, -85.0f);
			_arenaMax = _homePos + new Vector2(240.0f, 35.0f);
		}

		BuildStatusLabel();
		BuildBossHud();
		UpdateBossHud();

		// Start immediately with the iconic Developer-prompting pause!
		EnterPromptingState(isOpening: true);
	}

	protected override Color GetDefaultModulate()
	{
		if (_state == BossState.Stunned)
		{
			return new Color(0.75f, 0.85f, 1.0f, 1.0f);
		}
		if (IsPhaseTwo)
		{
			return IsProMode
				? new Color(1.35f, 0.50f, 0.68f, 1.0f)
				: new Color(1.28f, 0.58f, 0.62f, 1.0f);
		}
		return IsProMode ? new Color(0.88f, 1.12f, 1.25f, 1.0f) : Colors.White;
	}

	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		base.TakeDamage(amount, hitDirection);
		if (CurrentHp <= 0)
		{
			return;
		}

		float hpRatio = (float)CurrentHp / Mathf.Max(1, MaxHp);

		if (!IsPhaseTwo && hpRatio <= 0.50f)
		{
			IsPhaseTwo = true;
			CallDeferred(nameof(OnPhaseTwoTransitionDeferred));
		}
		else if (IsPhaseTwo && !_regenerateUsed && hpRatio <= 0.28f && _state != BossState.Regenerating)
		{
			_regenerateUsed = true;
			CallDeferred(nameof(StartRegenerateDeferred));
		}

		UpdateBossHud();
	}

	private void OnPhaseTwoTransitionDeferred()
	{
		if (CurrentHp <= 0)
		{
			return;
		}

		EmitSignal(SignalName.PhaseTwoEntered);
		SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.28f, 0.42f, 1.0f), 1.9f);
		SetFloatingStatus("I COULDN'T PRODUCE AN ANSWER!", new Color(1.0f, 0.36f, 0.48f, 1.0f));

		// Trigger dramatic Phase 2 prompt roast pause
		_state = BossState.Prompting;
		_stateTimer = 2.9f;
		_promptReplyTimer = 1.2f;
		_promptReplySent = false;
		_showTeleportPreview = false;
		_pendingAiReply = "ChatGBD: \"I couldn't produce an answer. Vielleicht liegt der Bug vor dem Bildschirm?\"";
		EmitSignal(SignalName.PromptMessageEmitted, "Entwickler", "\"ER LEBT IMMER NOCH!! FIX DAS SOFORT!!\"");
		UpdateBossHud();
	}

	private void StartRegenerateDeferred()
	{
		if (CurrentHp <= 0)
		{
			return;
		}

		_state = BossState.Regenerating;
		_stateTimer = IsProMode ? 6.4f : 7.0f;
		_regenDefenseTimer = 2.2f;
		_showTeleportPreview = false;

		// Pick a reachable spot near the center-ground of the arena for the [Regenerate] Server Node
		float nodeX = Mathf.Lerp(_arenaMin.X, _arenaMax.X, 0.5f) + (float)GD.RandRange(-110.0, 110.0);
		float nodeY = _arenaMax.Y + 26.0f;
		_regenNodePos = new Vector2(nodeX, nodeY);

		// Teleport boss high above the regen node so the tether beam is clearly readable
		GlobalPosition = new Vector2(
			Mathf.Clamp(nodeX + (GD.Randf() < 0.5f ? -72.0f : 72.0f), _arenaMin.X, _arenaMax.X),
			_arenaMin.Y + 24.0f
		);
		_hoverBaseY = GlobalPosition.Y;

		SetFloatingStatus("REGENERATING RESPONSE...", new Color(0.35f, 1.0f, 0.68f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, "ChatGBD",
			"\"Moment... Generiere bessere Antwort... Zerstöre bloß nicht meinen [Regenerate]-Node!\"");
		EmitSignal(SignalName.RegenerateTriggered, _regenNodePos);
		UpdateBossHud();
	}

	public void InterruptRegeneration()
	{
		if (_state != BossState.Regenerating || CurrentHp <= 0)
		{
			return;
		}

		_state = BossState.Stunned;
		_stateTimer = 1.45f;
		CurrentHp = Mathf.Max(1, CurrentHp - 2);
		HitFlashTimer = 0.25f;
		UpdateHpBar();
		UpdateBossHud();

		SpawnBurstFx(GlobalPosition, new Color(0.42f, 0.96f, 1.0f, 1.0f), 2.1f);
		SetFloatingStatus("REGENERATION FAILED!", new Color(0.42f, 0.96f, 1.0f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, "ChatGBD",
			"\"Error 500: Antwort abgebrochen?! Frechheit! Das melde ich dem Admin!\"");
		EmitSignal(SignalName.RegenerateFinished, true);
	}

	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_animTime += dt;

		// Gentle floating bob while not snapping
		float bobAmp = _state == BossState.Stunned ? 1.5f : 5.0f;
		float bobSpeed = IsPhaseTwo ? 4.4f : 2.8f;
		GlobalPosition = new Vector2(GlobalPosition.X, _hoverBaseY + Mathf.Sin(_animTime * bobSpeed) * bobAmp);

		Node2D player = GetActivePlayer();
		if (player != null && Sprite != null)
		{
			Sprite.FlipH = player.GlobalPosition.X < GlobalPosition.X;
		}

		switch (_state)
		{
			case BossState.Prompting:
				ProcessPrompting(dt);
				break;
			case BossState.Teleporting:
				ProcessTeleporting(dt);
				break;
			case BossState.Attacking:
				ProcessAttacking(dt, player);
				break;
			case BossState.Regenerating:
				ProcessRegenerating(dt, player);
				break;
			case BossState.Stunned:
				_stateTimer -= dt;
				if (_stateTimer <= 0.0f)
				{
					EnterTeleportState();
				}
				break;
		}

		UpdateBossHud();
		QueueRedraw();
	}

	private void EnterPromptingState(bool isOpening = false)
	{
		_state = BossState.Prompting;
		_showTeleportPreview = false;

		if (isOpening)
		{
			_stateTimer = 2.65f;
			_promptReplyTimer = 1.15f;
			_promptReplySent = false;
			_pendingAiReply = IsProMode
				? "ChatGBD PRO: \"Willkommen! Ich habe unbegrenzte Tokens und null Geduld.\""
				: "ChatGBD: \"Klar! Ich schreibe dir einen 100% sicheren Bug-Fix. Moment...\"";
			EmitSignal(SignalName.PromptMessageEmitted, "Entwickler",
				IsProMode
					? "\"ChatGBD PRO, aktivier Maximal-Modus! Vernichte Glitch!\""
					: "\"ChatGBD, bitte lösch diesen Bug sofort!! Ich hab Deadline!!\"");
		}
		else
		{
			float baseDuration = IsPhaseTwo ? (IsProMode ? 2.25f : 2.55f) : (IsProMode ? 2.50f : 2.85f);
			_stateTimer = baseDuration;
			_promptReplyTimer = baseDuration * 0.45f;
			_promptReplySent = false;

			(string dev, string ai) line;
			if (IsPhaseTwo)
			{
				line = Phase2Banter[_banterIndex2 % Phase2Banter.Length];
				_banterIndex2++;
			}
			else
			{
				line = Phase1Banter[_banterIndex1 % Phase1Banter.Length];
				_banterIndex1++;
			}

			_pendingAiReply = line.ai;
			EmitSignal(SignalName.PromptMessageEmitted, "Entwickler", line.dev.Replace("Dev: ", ""));
		}

		SetFloatingStatus("Dev promptet...", new Color(0.55f, 0.98f, 0.84f, 1.0f));
	}

	private void ProcessPrompting(float dt)
	{
		_stateTimer -= dt;

		if (!_promptReplySent)
		{
			_promptReplyTimer -= dt;
			if (_promptReplyTimer <= 0.0f)
			{
				_promptReplySent = true;
				string cleaned = _pendingAiReply
					.Replace("ChatGBD PRO: ", "")
					.Replace("ChatGBD: ", "");
				EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD", cleaned);
				SetFloatingStatus(
					IsPhaseTwo ? "SALTY OUTPUT!" : "GENERATING...",
					IsPhaseTwo ? new Color(1.0f, 0.42f, 0.52f, 1.0f) : new Color(0.32f, 1.0f, 0.72f, 1.0f)
				);
			}
		}

		if (_stateTimer <= 0.0f)
		{
			StartNextAttack();
		}
	}

	private void EnterTeleportState()
	{
		_state = BossState.Teleporting;
		_stateTimer = IsProMode ? 0.38f : 0.44f;
		_teleportTarget = PickTeleportSpot();
		_showTeleportPreview = true;
		SetFloatingStatus("CONTEXT SWITCH", new Color(0.52f, 0.90f, 1.0f, 1.0f));
	}

	private void ProcessTeleporting(float dt)
	{
		_stateTimer -= dt;
		if (_stateTimer <= 0.0f)
		{
			SpawnBurstFx(GlobalPosition, new Color(0.30f, 0.95f, 0.78f, 1.0f), 1.15f);
			GlobalPosition = _teleportTarget;
			_hoverBaseY = _teleportTarget.Y;
			_showTeleportPreview = false;
			SpawnBurstFx(GlobalPosition, IsPhaseTwo
				? new Color(1.0f, 0.30f, 0.45f, 1.0f)
				: new Color(0.35f, 1.0f, 0.80f, 1.0f), 1.25f);

			EnterPromptingState();
		}
	}

	private Vector2 PickTeleportSpot()
	{
		Node2D player = GetActivePlayer();
		Vector2 best = GlobalPosition;
		float bestScore = -9999.0f;

		for (int i = 0; i < 8; i++)
		{
			float x = (float)GD.RandRange(_arenaMin.X, _arenaMax.X);
			float y = (float)GD.RandRange(_arenaMin.Y, _arenaMax.Y);
			Vector2 candidate = new Vector2(x, y);

			float distFromSelf = candidate.DistanceTo(GlobalPosition);
			float score = Mathf.Min(distFromSelf, 220.0f);

			if (player != null)
			{
				float distToPlayer = candidate.DistanceTo(player.GlobalPosition);
				// Prefer a fair combat distance (not right on top of the player, not off-screen)
				score -= Mathf.Abs(distToPlayer - 145.0f) * 0.75f;
			}

			if (score > bestScore)
			{
				bestScore = score;
				best = candidate;
			}
		}

		return best;
	}

	private void StartNextAttack()
	{
		_state = BossState.Attacking;
		_attackStep = 0;
		_attackSubTimer = 0.05f;

		AttackPattern[] pool = IsPhaseTwo
			? new[]
			{
				AttackPattern.DoublePromptRing,
				AttackPattern.NetworkErrorBoxes,
				AttackPattern.TokenStream,
				AttackPattern.DoublePromptRing
			}
			: new[]
			{
				AttackPattern.PromptRing,
				AttackPattern.TokenStream,
				AttackPattern.HallucinationBurst,
				AttackPattern.PromptRing
			};

		AttackPattern chosen = pool[GD.RandRange(0, pool.Length - 1)];
		if (chosen == _lastAttack && pool.Length > 1)
		{
			chosen = pool[(Array.IndexOf(pool, chosen) + 1) % pool.Length];
		}

		_currentAttack = chosen;
		_lastAttack = chosen;

		switch (_currentAttack)
		{
			case AttackPattern.PromptRing:
				SetFloatingStatus("PROMPT RING!", new Color(0.32f, 1.0f, 0.74f, 1.0f));
				break;
			case AttackPattern.TokenStream:
				SetFloatingStatus("TOKEN STREAM!", new Color(0.45f, 0.90f, 1.0f, 1.0f));
				break;
			case AttackPattern.HallucinationBurst:
				SetFloatingStatus("HALLUCINATION!", new Color(0.84f, 0.56f, 1.0f, 1.0f));
				break;
			case AttackPattern.DoublePromptRing:
				SetFloatingStatus("DOUBLE PROMPT!", new Color(1.0f, 0.32f, 0.48f, 1.0f));
				break;
			case AttackPattern.NetworkErrorBoxes:
				SetFloatingStatus("NETWORK ERROR!", new Color(1.0f, 0.26f, 0.34f, 1.0f));
				break;
		}
	}

	private void ProcessAttacking(float dt, Node2D player)
	{
		if (player == null)
		{
			EnterTeleportState();
			return;
		}

		_attackSubTimer -= dt;
		if (_attackSubTimer > 0.0f)
		{
			return;
		}

		switch (_currentAttack)
		{
			case AttackPattern.PromptRing:
				if (_attackStep == 0)
				{
					SpawnPromptRingAround(player.GlobalPosition, count: IsProMode ? 7 : 6, radius: 86.0f,
						windup: IsProMode ? 0.66f : 0.74f, speed: IsProMode ? 172.0f : 152.0f, withFakes: false);
					_attackStep = 1;
					_attackSubTimer = 1.15f;
				}
				else
				{
					EnterTeleportState();
				}
				break;

			case AttackPattern.HallucinationBurst:
				if (_attackStep == 0)
				{
					SpawnPromptRingAround(player.GlobalPosition, count: 6, radius: 80.0f,
						windup: 0.76f, speed: 158.0f, withFakes: true);
					_attackStep = 1;
					_attackSubTimer = 1.15f;
				}
				else
				{
					EnterTeleportState();
				}
				break;

			case AttackPattern.TokenStream:
				int totalTokens = IsPhaseTwo ? (IsProMode ? 8 : 7) : (IsProMode ? 6 : 5);
				if (_attackStep < totalTokens)
				{
					FireSingleStreamToken(player.GlobalPosition, _attackStep);
					_attackStep++;
					_attackSubTimer = IsPhaseTwo ? 0.19f : 0.24f;
				}
				else
				{
					EnterTeleportState();
				}
				break;

			case AttackPattern.DoublePromptRing:
				if (_attackStep == 0)
				{
					SpawnPromptRingAround(player.GlobalPosition, count: IsProMode ? 8 : 7, radius: 90.0f,
						windup: 0.64f, speed: 176.0f, withFakes: false, angleOffset: 0.0f);
					_attackStep = 1;
					_attackSubTimer = 0.85f;
				}
				else if (_attackStep == 1)
				{
					// Mid-attack quick warp + offset second prompt ring!
					Vector2 midSpot = PickTeleportSpot();
					SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.30f, 0.45f, 1.0f), 1.0f);
					GlobalPosition = midSpot;
					_hoverBaseY = midSpot.Y;
					SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.30f, 0.45f, 1.0f), 1.0f);

					SpawnPromptRingAround(player.GlobalPosition, count: 6, radius: 82.0f,
						windup: 0.66f, speed: 172.0f, withFakes: false, angleOffset: Mathf.Pi / 6.0f);
					_attackStep = 2;
					_attackSubTimer = 1.05f;
				}
				else
				{
					EnterTeleportState();
				}
				break;

			case AttackPattern.NetworkErrorBoxes:
				int totalBoxes = IsProMode ? 5 : 4;
				if (_attackStep < totalBoxes)
				{
					Vector2 boxPos = player.GlobalPosition + new Vector2(
						_attackStep == 0 ? 0.0f : (float)GD.RandRange(-78.0, 78.0),
						_attackStep == 0 ? -4.0f : (float)GD.RandRange(-28.0, 12.0)
					);
					SpawnNetworkErrorBox(boxPos);
					_attackStep++;
					_attackSubTimer = 0.34f;
				}
				else
				{
					EnterTeleportState();
				}
				break;
		}
	}

	private void ProcessRegenerating(float dt, Node2D player)
	{
		_stateTimer -= dt;
		_regenDefenseTimer -= dt;

		if (_regenDefenseTimer <= 0.0f && player != null)
		{
			_regenDefenseTimer = IsProMode ? 1.85f : 2.35f;
			SpawnNetworkErrorBox(player.GlobalPosition);
		}

		if (_stateTimer <= 0.0f)
		{
			// Player didn't break the [Regenerate] node in time -> boss heals!
			int healAmt = IsProMode ? 8 : 6;
			CurrentHp = Mathf.Min(MaxHp, CurrentHp + healAmt);
			UpdateHpBar();
			UpdateBossHud();

			SpawnBurstFx(GlobalPosition, new Color(0.32f, 1.0f, 0.62f, 1.0f), 1.8f);
			SetFloatingStatus($"+{healAmt} HP REGENERATED!", new Color(0.32f, 1.0f, 0.62f, 1.0f));
			EmitSignal(SignalName.PromptMessageEmitted, "ChatGBD",
				"\"Antwort erfolgreich regeneriert :) Probiers ruhig nochmal!\"");
			EmitSignal(SignalName.RegenerateFinished, false);
			EnterTeleportState();
		}
	}

	private void SpawnPromptRingAround(Vector2 center, int count, float radius, float windup, float speed, bool withFakes, float angleOffset = 0.0f)
	{
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		float baseAngle = angleOffset + (float)GD.RandRange(0.0, Mathf.Tau);
		for (int i = 0; i < count; i++)
		{
			float angle = baseAngle + Mathf.Tau * i / count;
			Vector2 spawnPos = center + Vector2.FromAngle(angle) * radius;
			bool isFake = withFakes && (i % 2 == 1);
			string text = isFake
				? FakeHallucinations[(i / 2) % FakeHallucinations.Length]
				: RingSnippets[(i + GD.RandRange(0, 3)) % RingSnippets.Length];

			var proj = new PromptRingProjectile();
			proj.Initialize(text, spawnPos, center, windup, speed, isFake, IsPhaseTwo);
			parent.AddChild(proj);
		}
	}

	private void FireSingleStreamToken(Vector2 targetPos, int index)
	{
		if (CodeProjectileScene == null)
		{
			return;
		}
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		string[] pool = IsPhaseTwo ? StreamTokensP2 : StreamTokensP1;
		string snippet = pool[index % pool.Length];
		Vector2 aimDir = (targetPos - GlobalPosition).Normalized();
		// Slight spread so streaming feels lively and dodgeable
		float spread = (float)GD.RandRange(-0.10, 0.10);
		aimDir = aimDir.Rotated(spread);

		var proj = CodeProjectileScene.Instantiate<CodeProjectile>();
		proj.Initialize(snippet, aimDir, this, IsPhaseTwo ? 168.0f : 145.0f);
		proj.MaxRange = 420.0f;
		parent.AddChild(proj);
		proj.GlobalPosition = GlobalPosition + aimDir * 14.0f;
	}

	private void SpawnNetworkErrorBox(Vector2 worldPos)
	{
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		string[] errorTitles =
		{
			"Network Error",
			"Something went wrong",
			"429 Rate Limit",
			"I couldn't produce..."
		};
		string title = errorTitles[GD.RandRange(0, errorTitles.Length - 1)];

		var popup = new NetworkErrorPopupHazard();
		popup.Initialize(worldPos, title, delay: IsProMode ? 0.62f : 0.72f);
		parent.AddChild(popup);
	}

	protected override void Die(Vector2 hitDirection)
	{
		if (_bossHud != null)
		{
			_bossHud.Visible = false;
		}

		// Clean up active hazards from this boss so player doesn't die post-victory
		foreach (Node n in GetTree().GetNodesInGroup("chatgbd_hazards"))
		{
			if (IsInstanceValid(n))
			{
				n.QueueFree();
			}
		}

		base.Die(hitDirection);
	}

	private void SpawnBurstFx(Vector2 pos, Color color, float scale)
	{
		if (HitEffectScene == null)
		{
			return;
		}
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}

		var fx = HitEffectScene.Instantiate<HitEffect>();
		fx.Initialize(Vector2.Up, scale);
		fx.Modulate = color;
		parent.AddChild(fx);
		fx.GlobalPosition = pos;
	}

	private void SetFloatingStatus(string text, Color color)
	{
		if (_statusLabel == null)
		{
			return;
		}
		_statusLabel.Text = text;
		_statusLabel.AddThemeColorOverride("font_color", color);
		_statusLabel.Visible = !string.IsNullOrEmpty(text);
	}

	private void BuildStatusLabel()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_statusLabel = new Label
		{
			Position = new Vector2(-60.0f, -34.0f),
			Size = new Vector2(120.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "Dev promptet..."
		};
		if (font != null)
		{
			_statusLabel.AddThemeFontOverride("font", font);
		}
		_statusLabel.AddThemeFontSizeOverride("font_size", 5);
		_statusLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.98f, 0.84f, 1.0f));
		_statusLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.08f, 0.12f, 1.0f));
		_statusLabel.AddThemeConstantOverride("outline_size", 2);
		AddChild(_statusLabel);
	}

	private void BuildBossHud()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_bossHud = new CanvasLayer { Layer = 12 };

		var barRoot = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		barRoot.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		barRoot.OffsetLeft = -318.0f;
		barRoot.OffsetRight = -8.0f;
		barRoot.OffsetTop = 8.0f;
		barRoot.OffsetBottom = 34.0f;

		_bossTitleLabel = new Label
		{
			Position = Vector2.Zero,
			Size = new Vector2(310.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = IsProMode ? "ChatGBD PRO // PHASE 1" : "ChatGBD // PHASE 1"
		};
		if (font != null)
		{
			_bossTitleLabel.AddThemeFontOverride("font", font);
		}
		_bossTitleLabel.AddThemeFontSizeOverride("font_size", 7);
		_bossTitleLabel.AddThemeColorOverride("font_color", new Color(0.76f, 1.0f, 0.92f, 1.0f));
		_bossTitleLabel.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.06f, 0.10f, 1.0f));
		_bossTitleLabel.AddThemeConstantOverride("outline_size", 2);
		barRoot.AddChild(_bossTitleLabel);

		var hpBg = new ColorRect
		{
			Position = new Vector2(10.0f, 14.0f),
			Size = new Vector2(290.0f, 10.0f),
			Color = new Color(0.08f, 0.12f, 0.14f, 0.94f)
		};
		_bossHpFill = new ColorRect
		{
			Position = new Vector2(2.0f, 2.0f),
			Size = new Vector2(_bossHpFullWidth, 6.0f),
			Color = new Color(0.18f, 0.90f, 0.68f, 1.0f)
		};
		hpBg.AddChild(_bossHpFill);
		barRoot.AddChild(hpBg);

		_bossHud.AddChild(barRoot);
		AddChild(_bossHud);
	}

	private void UpdateBossHud()
	{
		if (_bossTitleLabel != null)
		{
			string bossName = IsProMode ? "ChatGBD PRO" : "ChatGBD";
			string stateTag = _state switch
			{
				BossState.Prompting => " [DEV PROMPTET — FEUER FREI!]",
				BossState.Regenerating => " [REGENERATE — NODE ZERSTÖREN!]",
				BossState.Stunned => " [ERROR 500 — STUNNED!]",
				_ => IsPhaseTwo ? " [SALTY ERROR MODE]" : " [ASSISTENT-MODUS]"
			};
			_bossTitleLabel.Text = $"{bossName}{stateTag}";
			_bossTitleLabel.AddThemeColorOverride("font_color",
				IsPhaseTwo ? new Color(1.0f, 0.72f, 0.78f, 1.0f) : new Color(0.76f, 1.0f, 0.92f, 1.0f));
		}

		if (_bossHpFill != null)
		{
			float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
			_bossHpFill.Size = new Vector2(_bossHpFullWidth * ratio, _bossHpFill.Size.Y);
			_bossHpFill.Color = _state == BossState.Regenerating
				? new Color(0.32f, 1.0f, 0.62f, 1.0f)
				: (IsPhaseTwo ? new Color(0.98f, 0.24f, 0.42f, 1.0f) : new Color(0.18f, 0.90f, 0.68f, 1.0f));
		}
	}

	public override void _Draw()
	{
		base._Draw();
		if (Engine.IsEditorHint())
		{
			return;
		}

		// Rotating AI orbital halo
		Color auraCol = IsPhaseTwo
			? new Color(1.0f, 0.24f, 0.42f, 0.55f)
			: new Color(0.20f, 0.94f, 0.72f, 0.52f);
		float r = 21.0f + Mathf.Sin(_animTime * 5.0f) * 2.0f;
		DrawArc(Vector2.Zero, r, _animTime * 1.6f, _animTime * 1.6f + Mathf.Pi * 1.35f, 20, auraCol, 1.6f);
		DrawArc(Vector2.Zero, r + 4.0f, -_animTime * 1.2f, -_animTime * 1.2f + Mathf.Pi, 16, auraCol * new Color(1, 1, 1, 0.55f), 1.1f);

		// Animated "..." typing bubble during Prompting pause (super readable!)
		if (_state == BossState.Prompting)
		{
			Rect2 bubble = new Rect2(-18.0f, -49.0f, 36.0f, 13.0f);
			DrawRect(bubble, new Color(0.08f, 0.12f, 0.16f, 0.92f), true);
			DrawRect(bubble, auraCol, false, 1.1f);

			for (int i = 0; i < 3; i++)
			{
				float wave = Mathf.Max(0.0f, Mathf.Sin(_animTime * 7.5f - i * 1.1f));
				Vector2 dotPos = new Vector2(-8.0f + i * 8.0f, -42.5f - wave * 2.4f);
				Color dotCol = IsPhaseTwo
					? new Color(1.0f, 0.48f, 0.56f, 1.0f)
					: new Color(0.45f, 1.0f, 0.82f, 1.0f);
				DrawCircle(dotPos, 1.8f, dotCol);
			}
		}

		// Teleport Context-Switch preview silhouette at target location
		if (_showTeleportPreview)
		{
			Vector2 localTarget = ToLocal(_teleportTarget);
			DrawDashedLine(Vector2.Zero, localTarget, new Color(0.45f, 0.95f, 1.0f, 0.40f), 1.2f, 4.0f);
			DrawCircle(localTarget, 14.0f, new Color(0.30f, 0.95f, 0.85f, 0.18f));
			DrawArc(localTarget, 14.0f, 0.0f, Mathf.Tau, 20, new Color(0.55f, 1.0f, 0.90f, 0.88f), 1.6f);
		}

		// Green healing tether while Regenerating
		if (_state == BossState.Regenerating)
		{
			Vector2 localNode = ToLocal(_regenNodePos);
			float pulse = 0.7f + 0.3f * Mathf.Sin(_animTime * 14.0f);
			DrawLine(Vector2.Zero, localNode, new Color(0.28f, 1.0f, 0.62f, 0.78f * pulse), 2.8f);
			DrawLine(Vector2.Zero, localNode, new Color(0.85f, 1.0f, 0.92f, 0.90f), 1.0f);
		}
	}
}

/// <summary>
/// A code/prompt snippet spawned in a ring around the player.
/// Hovers with a thin aim-line inward during Windup, then all snippets fire bundled simultaneously!
/// Fake "Hallucination" snippets flicker violet and puff harmlessly instead of firing.
/// </summary>
public partial class PromptRingProjectile : Area2D
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	private string _text = "fixBug()";
	private Vector2 _aimDir = Vector2.Left;
	private Vector2 _lockedCenter;
	private float _windupTimer = 0.72f;
	private float _maxWindup = 0.72f;
	private float _speed = 155.0f;
	private bool _isFake;
	private bool _isSalty;
	private bool _fired;
	private float _flightTimer;
	private float _animTime;
	private CollisionShape2D _collision;

	public void Initialize(string text, Vector2 spawnPos, Vector2 targetCenter, float windup, float speed, bool isFake, bool isSalty)
	{
		_text = text;
		GlobalPosition = spawnPos;
		_lockedCenter = targetCenter;
		_aimDir = (targetCenter - spawnPos).Normalized();
		if (_aimDir == Vector2.Zero)
		{
			_aimDir = Vector2.Down;
		}
		_windupTimer = windup;
		_maxWindup = Mathf.Max(0.1f, windup);
		_speed = speed;
		_isFake = isFake;
		_isSalty = isSalty;
	}

	public override void _Ready()
	{
		AddToGroup("chatgbd_hazards");
		ZIndex = 9;
		CollisionLayer = 0u;
		CollisionMask = 1u; // Hits player on layer 1
		Monitoring = false; // Enabled only once fired!

		_collision = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = new Vector2(26.0f, 9.0f) }
		};
		AddChild(_collision);

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		var label = new Label
		{
			Position = new Vector2(-28.0f, -6.0f),
			Size = new Vector2(56.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Text = _text
		};
		if (font != null)
		{
			label.AddThemeFontOverride("font", font);
		}
		label.AddThemeFontSizeOverride("font_size", 5);
		Color textCol = _isFake
			? new Color(0.82f, 0.56f, 1.0f, 0.85f)
			: (_isSalty ? new Color(1.0f, 0.42f, 0.52f, 1.0f) : new Color(0.45f, 1.0f, 0.78f, 1.0f));
		label.AddThemeColorOverride("font_color", textCol);
		label.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.05f, 0.10f, 1.0f));
		label.AddThemeConstantOverride("outline_size", 2);
		AddChild(label);

		BodyEntered += OnBodyEntered;
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_animTime += dt;

		if (!_fired)
		{
			_windupTimer -= dt;
			if (_isFake)
			{
				// Flicker visibly so observant players can tell hallucinations from real prompts!
				Modulate = new Color(1.0f, 1.0f, 1.0f, 0.42f + 0.45f * Mathf.Abs(Mathf.Sin(_animTime * 22.0f)));
			}

			if (_windupTimer <= 0.0f)
			{
				if (_isFake)
				{
					// Hallucination puffs harmlessly away!
					QueueFree();
					return;
				}

				_fired = true;
				Monitoring = true;
				Modulate = Colors.White;
			}
			QueueRedraw();
			return;
		}

		GlobalPosition += _aimDir * _speed * dt;
		_flightTimer += dt;
		if (_flightTimer >= 1.65f)
		{
			QueueFree();
		}
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		if (body == null || !body.IsInGroup("player"))
		{
			return;
		}
		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health != null)
		{
			health.TakeDamage(1, _aimDir);
			QueueFree();
		}
	}

	public override void _Draw()
	{
		Color frameCol = _isFake
			? new Color(0.76f, 0.44f, 1.0f, 0.55f)
			: (_isSalty ? new Color(1.0f, 0.28f, 0.42f, 0.90f) : new Color(0.24f, 0.96f, 0.74f, 0.90f));

		// Subtle translucent pill behind the prompt snippet
		Rect2 box = new Rect2(-18.0f, -5.5f, 36.0f, 11.0f);
		DrawRect(box, new Color(0.06f, 0.08f, 0.13f, 0.62f), true);
		DrawRect(box, frameCol, false, 1.0f);

		// Telegraph inward aim-line before firing bundled!
		if (!_fired)
		{
			float progress = 1.0f - (_windupTimer / _maxWindup);
			float lineAlpha = _isFake ? 0.22f : (0.28f + 0.52f * progress);
			Vector2 localCenter = ToLocal(_lockedCenter);
			DrawDashedLine(Vector2.Zero, localCenter, frameCol * new Color(1, 1, 1, lineAlpha), 1.0f, 4.0f);
		}
	}
}

/// <summary>
/// Phase 2 "Network Error" popup box hazard.
/// Blinks at target location with a clear retro error window, then explodes in a compact blast!
/// </summary>
public partial class NetworkErrorPopupHazard : Area2D
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	private string _title = "Network Error";
	private float _delay = 0.72f;
	private float _maxDelay = 0.72f;
	private float _blastTimer;
	private bool _exploded;
	private bool _hitPlayer;
	private float _animTime;
	private readonly Vector2 _boxSize = new Vector2(56.0f, 28.0f);

	public void Initialize(Vector2 worldPos, string title, float delay)
	{
		GlobalPosition = worldPos;
		_title = title;
		_delay = delay;
		_maxDelay = Mathf.Max(0.15f, delay);
	}

	public override void _Ready()
	{
		AddToGroup("chatgbd_hazards");
		ZIndex = 8;
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitoring = false;

		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = _boxSize }
		});

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		var lbl = new Label
		{
			Position = new Vector2(-_boxSize.X * 0.5f, -5.0f),
			Size = new Vector2(_boxSize.X, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Text = _title
		};
		if (font != null)
		{
			lbl.AddThemeFontOverride("font", font);
		}
		lbl.AddThemeFontSizeOverride("font_size", 4);
		lbl.AddThemeColorOverride("font_color", new Color(1.0f, 0.88f, 0.90f, 1.0f));
		lbl.AddThemeColorOverride("font_outline_color", new Color(0.14f, 0.02f, 0.05f, 1.0f));
		lbl.AddThemeConstantOverride("outline_size", 1);
		AddChild(lbl);

		BodyEntered += OnBodyEntered;
	}

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_animTime += dt;

		if (!_exploded)
		{
			_delay -= dt;
			if (_delay <= 0.0f)
			{
				_exploded = true;
				_blastTimer = 0.18f;
				Monitoring = true;

				// Immediate overlap check in case player is already standing inside the popup
				foreach (Node2D body in GetOverlappingBodies())
				{
					TryDamagePlayer(body);
				}
			}
			QueueRedraw();
			return;
		}

		_blastTimer -= dt;
		if (_blastTimer <= 0.0f)
		{
			QueueFree();
		}
		QueueRedraw();
	}

	private void OnBodyEntered(Node2D body)
	{
		TryDamagePlayer(body);
	}

	private void TryDamagePlayer(Node2D body)
	{
		if (_hitPlayer || body == null || !body.IsInGroup("player"))
		{
			return;
		}
		PlayerHealth health = body.GetNodeOrNull<PlayerHealth>("PlayerHealth");
		if (health == null)
		{
			return;
		}
		_hitPlayer = true;
		Vector2 knock = (body.GlobalPosition - GlobalPosition).Normalized();
		if (knock == Vector2.Zero)
		{
			knock = Vector2.Up;
		}
		health.TakeDamage(1, knock);
	}

	public override void _Draw()
	{
		Rect2 rect = new Rect2(-_boxSize * 0.5f, _boxSize);
		if (_exploded)
		{
			DrawRect(rect.Grow(3.0f), new Color(1.0f, 0.22f, 0.34f, 0.86f), true);
			DrawRect(rect.Grow(3.0f), new Color(1.0f, 0.92f, 0.94f, 0.98f), false, 2.0f);
			return;
		}

		float progress = 1.0f - (_delay / _maxDelay);
		float blink = 0.65f + 0.35f * Mathf.Sin(_animTime * 28.0f);

		// Retro OS error window telegraph
		DrawRect(rect, new Color(0.18f, 0.04f, 0.08f, 0.55f + 0.25f * progress), true);
		DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X, 6.0f)),
			new Color(0.95f, 0.20f, 0.32f, 0.92f * blink), true);
		DrawRect(rect, new Color(1.0f, 0.36f, 0.46f, blink), false, 1.4f);

		// Shrinking inner detonation timer bar
		float barW = (rect.Size.X - 6.0f) * (1.0f - progress);
		DrawRect(new Rect2(rect.Position.X + 3.0f, rect.End.Y - 4.0f, barW, 2.0f),
			new Color(1.0f, 0.72f, 0.36f, 0.95f), true);
	}
}
