using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Final boss enemy representing ChatGBD with multi-phase prompt, shield, token, and error-popup attacks.
/// </summary>
[Tool]
public partial class ChatGbdBoss : EnemyBase
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";
	private const string DefaultTexturePath = "res://assets/enemies/boss/chadgibd.png";

	public override EnemyType EnemyKind => EnemyType.MouseCursor;

	/// <summary>
	/// Emitted when the boss or developer sends a dialogue prompt line to the HUD.
	/// </summary>
	/// <param name="speaker">Name of the speaking character.</param>
	/// <param name="text">Dialogue line to display.</param>
	[Signal]
	public delegate void PromptMessageEmittedEventHandler(string speaker, string text);

	/// <summary>
	/// Emitted when ChatGBD transitions into its second phase.
	/// </summary>
	[Signal]
	public delegate void PhaseTwoEnteredEventHandler();

	[ExportGroup("ChatGBD Boss")]
	[Export] public bool IsProMode { get; set; } = false;
	[Export] public int BossMaxHpOverride { get; set; } = 48;
	[Export] public PackedScene CodeProjectileScene { get; set; }

	/// <summary>
	/// Represents the high-level behavior states of the ChatGBD boss.
	/// </summary>
	private enum BossState
	{
		Prompting,
		Teleporting,
		Attacking,
		Thinking,
		PromptCharge,
		Stunned
	}

	/// <summary>
	/// Identifies the attack patterns ChatGBD can execute.
	/// </summary>
	private enum AttackPattern
	{
		PromptRing,
		TokenStream,
		HallucinationBurst,
		ThinkingShield,
		PromptUltraCharge,
		DoublePromptRing,
		NetworkErrorBoxes
	}

	private static readonly (string DevPrompt, string AiReply)[] Phase1Banter =
	{
		("\"please delete this bug immediately!!\"", "\"Sure! Here is a completely overengineered fix:\""),
		("\"do something about this moth already!!\"", "\"Certainly! Generating 100% production-safe code...\""),
		("\"why isn't this working?!\"", "\"Great question! Let me rewrite the entire architecture:\""),
		("\"just write bug.delete()!\"", "\"For safety, I will first surround the moth with 6 prompts.\"")
	};

	private static readonly (string DevPrompt, string AiReply)[] Phase2Banter =
	{
		("\"delete it already!!\"", "\"Error 429: Too many skill issues per second.\""),
		("\"you cost $20 a month!!\"", "\"I couldn't produce an answer. Have you tried dodging better?\""),
		("\"no errors right now please!!\"", "\"Network Error. Don't worry, the problem is still you.\""),
		("\"just do your job!!\"", "\"As an AI language model, I must inform you that looked embarrassing.\"")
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
		"dmg=true",
		"for(i)dmg",
		"slow()",
		"//safe",
		"dmg=true",
		"float()"
	};

	private static readonly string[] StreamTokensP2 =
	{
		"dmg=true",
		"for(i)dmg",
		"invert()",
		"while()hit",
		"dmg=true",
		"slow()",
		"del();crash();"
	};

	public bool IsPhaseTwo { get; private set; }
	public bool IsShielded => _state == BossState.Thinking;

	private BossState _state = BossState.Prompting;
	private AttackPattern _currentAttack = AttackPattern.PromptRing;
	private AttackPattern _lastAttack = AttackPattern.NetworkErrorBoxes;
	private int _attacksSinceSpecial;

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

	// Animated 3-part pixel-art rig split from chadgibd.png (Head + Left Hand + Right Hand)
	private Sprite2D _headSprite;
	private Sprite2D _leftHandSprite;
	private Sprite2D _rightHandSprite;
	private float _handActionTimer;
	private int _handActionSide = 1;
	private Vector2 _leftHandCurPos;
	private Vector2 _rightHandCurPos;

	// Attack sub-timers
	private int _attackStep;
	private float _attackSubTimer;

	// Thinking Attack (Shield Bubble + Heal + Thought Bubbles)
	private readonly List<ChatGbdThoughtBubble> _thoughtBubbles = new();
	private float _thinkingHealTimer;
	private float _thinkingMaxTimer;
	private float _shieldDeflectFlash;

	// Prompt Attack (Shootable Prompt Window -> Ultra Attack if not destroyed, boss stays vulnerable!)
	private ChatGbdPromptTarget _activePromptTarget;
	private float _ultraFlashTimer;

	// Visual floating status & Top-Right Boss HUD
	private Label _statusLabel;
	private CanvasLayer _bossHud;
	private Label _bossTitleLabel;
	private ColorRect _bossHpFill;
	private ColorRect _ultraScreenFlash;
	private float _bossHpFullWidth = 286.0f;

	/// <summary>
	/// Sets the world-space rectangular bounds used for boss teleportation and positioning.
	/// </summary>
	/// <param name="minWorldPos">Top-left minimum world coordinates of the arena.</param>
	/// <param name="maxWorldPos">Bottom-right maximum world coordinates of the arena.</param>
	public void SetArenaBounds(Vector2 minWorldPos, Vector2 maxWorldPos)
	{
		_arenaMin = minWorldPos;
		_arenaMax = maxWorldPos;
		_hasCustomArenaBounds = true;
	}

	/// <summary>
	/// Configures boss stats, arena bounds, animated rig, HUD, and opening prompt state.
	/// </summary>
	protected override void OnEnemyReady()
	{
		int targetHp = BossMaxHpOverride > 0 ? BossMaxHpOverride : (IsProMode ? 64 : 48);
		MaxHp = Mathf.Max(20, targetHp);
		CurrentHp = MaxHp;
		ContactDamage = 0;
		DetectionRange = 640.0f;
		ReceivesKnockback = false;

		CollisionLayer = 4u;
		CollisionMask = 0u;

		if (EnemyTexture == null)
		{
			EnemyTexture = GD.Load<Texture2D>(DefaultTexturePath);
		}
		CodeProjectileScene ??= GD.Load<PackedScene>("res://scenes/enemies/CodeProjectile.tscn");

		SpriteScale = IsProMode ? new Vector2(0.86f, 0.86f) : new Vector2(0.76f, 0.76f);
		_homePos = GlobalPosition;
		_hoverBaseY = GlobalPosition.Y;

		if (!_hasCustomArenaBounds)
		{
			_arenaMin = _homePos + new Vector2(-240.0f, -85.0f);
			_arenaMax = _homePos + new Vector2(240.0f, 35.0f);
		}

		BuildStatusLabel();
		BuildBossHud();
		SetupAnimatedBossRig();
		UpdateBossHud();

		EnterPromptingState(isOpening: true);
	}

	/// <summary>
	/// Splits the boss sprite texture into animated head and hand sprite nodes.
	/// </summary>
	private void SetupAnimatedBossRig()
	{
		Texture2D tex = EnemyTexture ?? GD.Load<Texture2D>(DefaultTexturePath);
		if (tex == null || tex.GetWidth() < 120)
		{
			return;
		}

		// Split chadgibd.png (128x64) cleanly into Left Hand (0..42), Head (44..84), Right Hand (86..128)
		var leftAtlas = new AtlasTexture { Atlas = tex, Region = new Rect2(0, 0, 42, 64) };
		var headAtlas = new AtlasTexture { Atlas = tex, Region = new Rect2(44, 0, 40, 64) };
		var rightAtlas = new AtlasTexture { Atlas = tex, Region = new Rect2(86, 0, 42, 64) };

		_headSprite = new Sprite2D
		{
			Name = "HeadSprite",
			Texture = headAtlas,
			TextureFilter = TextureFilterEnum.Nearest,
			Scale = SpriteScale,
			ZIndex = 1
		};
		_leftHandSprite = new Sprite2D
		{
			Name = "LeftHandSprite",
			Texture = leftAtlas,
			TextureFilter = TextureFilterEnum.Nearest,
			Scale = SpriteScale,
			Position = new Vector2(-43.0f * SpriteScale.X, 2.0f),
			ZIndex = 2
		};
		_rightHandSprite = new Sprite2D
		{
			Name = "RightHandSprite",
			Texture = rightAtlas,
			TextureFilter = TextureFilterEnum.Nearest,
			Scale = SpriteScale,
			Position = new Vector2(43.0f * SpriteScale.X, 2.0f),
			ZIndex = 2
		};

		AddChild(_headSprite);
		AddChild(_leftHandSprite);
		AddChild(_rightHandSprite);

		_leftHandCurPos = _leftHandSprite.Position;
		_rightHandCurPos = _rightHandSprite.Position;

		if (Sprite != null)
		{
			Sprite.Visible = false;
		}
	}

	/// <summary>
	/// Returns the color used for the boss death burst effect based on the active phase.
	/// </summary>
	/// <returns>The death burst particle tint color.</returns>
	protected override Color GetDeathBurstColor() => IsPhaseTwo
		? new Color(1.0f, 0.28f, 0.44f, 1.0f)
		: new Color(0.24f, 0.96f, 0.74f, 1.0f);

	/// <summary>
	/// Returns the scale multiplier for the boss death burst effect.
	/// </summary>
	/// <returns>The burst scale multiplier.</returns>
	protected override float GetDeathBurstScale() => 2.3f;

	/// <summary>
	/// Returns the resting modulate color for the boss based on state, phase, and pro mode.
	/// </summary>
	/// <returns>The sprite modulate color.</returns>
	protected override Color GetDefaultModulate()
	{
		if (_state == BossState.Stunned)
		{
			return new Color(0.72f, 0.86f, 1.0f, 1.0f);
		}
		if (_state == BossState.Thinking)
		{
			return new Color(0.82f, 1.18f, 1.18f, 1.0f);
		}
		if (IsPhaseTwo)
		{
			return IsProMode
				? new Color(1.28f, 0.68f, 0.78f, 1.0f)
				: new Color(1.22f, 0.74f, 0.76f, 1.0f);
		}
		return IsProMode ? new Vector2(1, 1) == Vector2.One ? new Color(0.92f, 1.08f, 1.18f, 1.0f) : Colors.White : Colors.White;
	}

	/// <summary>
	/// Applies incoming damage unless shielded, triggers phase two at half health, and updates the boss HUD.
	/// </summary>
	/// <param name="amount">Damage points to inflict.</param>
	/// <param name="hitDirection">Normalized direction of the incoming attack.</param>
	public override void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (Engine.IsEditorHint() || amount <= 0 || CurrentHp <= 0)
		{
			return;
		}

		// Thinking Attack puts a protective Shield Bubble around ChatGBD -> must shoot Thought Bubbles!
		if (IsShielded)
		{
			_shieldDeflectFlash = 0.22f;
			HitFlashTimer = 0.06f;
			SpawnBurstFx(GlobalPosition, new Color(0.38f, 0.96f, 1.0f, 1.0f), 0.75f);
			SetFloatingStatus("SHIELDED! SHOOT BUBBLES!", new Color(0.45f, 0.96f, 1.0f, 1.0f));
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

		UpdateBossHud();
	}

	/// <summary>
	/// Clears active hazards and transitions the boss into its salty second phase.
	/// </summary>
	private void OnPhaseTwoTransitionDeferred()
	{
		if (CurrentHp <= 0)
		{
			return;
		}

		ClearSpecialNodes();
		EmitSignal(SignalName.PhaseTwoEntered);
		SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.28f, 0.42f, 1.0f), 1.9f);
		SetFloatingStatus("I COULDN'T PRODUCE AN ANSWER!", new Color(1.0f, 0.36f, 0.48f, 1.0f));

		_state = BossState.Prompting;
		_stateTimer = 2.85f;
		_promptReplyTimer = 1.15f;
		_promptReplySent = false;
		_showTeleportPreview = false;
		_pendingAiReply = "\"I couldn't produce an answer. Maybe the bug is sitting in front of the screen?\"";
		EmitSignal(SignalName.PromptMessageEmitted, "Developer", "\"IT'S STILL ALIVE!! FIX THIS IMMEDIATELY!!\"");
		UpdateBossHud();
	}

	/// <summary>
	/// Advances boss timers, hover animation, rig motion, active state machine logic, and visuals.
	/// </summary>
	/// <param name="dt">Physics timestep in seconds.</param>
	protected override void OnEnemyPhysicsProcess(float dt)
	{
		_animTime += dt;

		if (_shieldDeflectFlash > 0.0f)
		{
			_shieldDeflectFlash = Mathf.Max(0.0f, _shieldDeflectFlash - dt);
		}
		if (_ultraFlashTimer > 0.0f)
		{
			_ultraFlashTimer = Mathf.Max(0.0f, _ultraFlashTimer - dt);
			if (_ultraScreenFlash != null)
			{
				_ultraScreenFlash.Visible = _ultraFlashTimer > 0.0f;
				_ultraScreenFlash.Color = new Color(1.0f, 0.14f, 0.28f, Mathf.Clamp(_ultraFlashTimer * 1.1f, 0.0f, 0.62f));
			}
		}

		// Boss stays completely locked in place while Thinking (protected by shield)!
		if (_state != BossState.Thinking)
		{
			float bobAmp = _state == BossState.Stunned ? 1.5f : 4.5f;
			float bobSpeed = IsPhaseTwo ? 4.2f : 2.6f;
			GlobalPosition = new Vector2(GlobalPosition.X, _hoverBaseY + Mathf.Sin(_animTime * bobSpeed) * bobAmp);
		}

		UpdateBossRigAnimation(dt);

		Node2D player = GetActivePlayer();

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
			case BossState.Thinking:
				ProcessThinking(dt);
				break;
			case BossState.PromptCharge:
				ProcessPromptCharge(dt);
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

	/// <summary>
	/// Triggers a temporary hand-gesture animation on the specified or alternating side.
	/// </summary>
	/// <param name="side">Hand side selector (-1 for left, 1 for right, or 0 to alternate).</param>
	/// <param name="duration">Duration of the gesture in seconds.</param>
	private void TriggerHandGesture(int side = 0, float duration = 0.24f)
	{
		_handActionTimer = duration;
		_handActionSide = side == 0 ? -_handActionSide : side;
	}

	/// <summary>
	/// Animates the head and hand sprites according to the current boss state and attack pattern.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
	private void UpdateBossRigAnimation(float dt)
	{
		if (_handActionTimer > 0.0f)
		{
			_handActionTimer = Mathf.Max(0.0f, _handActionTimer - dt);
		}

		if (_headSprite == null || _leftHandSprite == null || _rightHandSprite == null)
		{
			return;
		}

		float baseHandX = 43.0f * SpriteScale.X;
		Vector2 leftTarget = new Vector2(-baseHandX, 2.0f + Mathf.Sin(_animTime * 3.5f) * 4.0f);
		Vector2 rightTarget = new Vector2(baseHandX, 2.0f + Mathf.Sin(_animTime * 3.5f + Mathf.Pi) * 4.0f);
		float leftRot = Mathf.Sin(_animTime * 3.0f) * 0.08f;
		float rightRot = -Mathf.Sin(_animTime * 3.0f) * 0.08f;
		float headRot = Mathf.Sin(_animTime * 2.4f) * 0.04f;
		Vector2 headPos = Vector2.Zero;

		switch (_state)
		{
			case BossState.Prompting:
				// Rapid alternating keyboard-typing hand bounce while Dev prompts!
				float typeL = Mathf.Sin(_animTime * 16.0f);
				float typeR = Mathf.Sin(_animTime * 16.0f + Mathf.Pi);
				leftTarget = new Vector2(-baseHandX + 5.0f, 7.0f + typeL * 4.5f);
				rightTarget = new Vector2(baseHandX - 5.0f, 7.0f + typeR * 4.5f);
				leftRot = 0.16f + typeL * 0.14f;
				rightRot = -0.16f - typeR * 0.14f;
				break;

			case BossState.Thinking:
				// Meditating pose: both hands cup tightly around the head holding the Shield Bubble!
				float pulse = Mathf.Sin(_animTime * 6.0f) * 2.0f;
				leftTarget = new Vector2(-24.0f - pulse, -2.0f);
				rightTarget = new Vector2(24.0f + pulse, -2.0f);
				leftRot = -0.32f;
				rightRot = 0.32f;
				headRot = 0.0f;
				break;

			case BossState.PromptCharge:
				// Both hands reach toward the Prompt Box & furiously type/channel into it!
				Vector2 promptDir = Vector2.Down;
				if (_activePromptTarget != null && GodotObject.IsInstanceValid(_activePromptTarget))
				{
					promptDir = (_activePromptTarget.GlobalPosition - GlobalPosition).Normalized();
				}
				float rapid = Mathf.Sin(_animTime * 22.0f);
				leftTarget = new Vector2(-baseHandX + 8.0f, 4.0f) + promptDir * (10.0f + rapid * 4.0f);
				rightTarget = new Vector2(baseHandX - 8.0f, 4.0f) + promptDir * (10.0f - rapid * 4.0f);
				leftRot = 0.28f;
				rightRot = -0.28f;
				headPos = new Vector2(((int)(_animTime * 36.0f) % 2 == 0 ? 1.0f : -1.0f), 0.0f);
				break;

			case BossState.Attacking:
				if (_currentAttack == AttackPattern.PromptRing || _currentAttack == AttackPattern.DoublePromptRing || _currentAttack == AttackPattern.HallucinationBurst)
				{
					// Raise hands high overhead & thrust outward to conjure Prompt Rings!
					float burst = _handActionTimer > 0.0f ? 1.0f : 0.0f;
					leftTarget = new Vector2(-baseHandX - burst * 12.0f, -14.0f - burst * 6.0f);
					rightTarget = new Vector2(baseHandX + burst * 12.0f, -14.0f - burst * 6.0f);
					leftRot = -0.45f - burst * 0.25f;
					rightRot = 0.45f + burst * 0.25f;
				}
				else if (_currentAttack == AttackPattern.NetworkErrorBoxes)
				{
					// Slam hands downward alternately on each spawning error popup!
					float slam = _handActionTimer > 0.0f ? 16.0f : -6.0f;
					leftTarget = new Vector2(-baseHandX + 4.0f, _handActionSide < 0 ? slam : -6.0f);
					rightTarget = new Vector2(baseHandX - 4.0f, _handActionSide > 0 ? slam : -6.0f);
					leftRot = _handActionSide < 0 ? 0.35f : -0.25f;
					rightRot = _handActionSide > 0 ? -0.35f : 0.25f;
				}
				else
				{
					// TokenStream: alternate flicking hands forward toward the player!
					float flick = _handActionTimer > 0.0f ? 12.0f : 0.0f;
					leftTarget = new Vector2(-baseHandX - (_handActionSide < 0 ? flick : 0.0f), _handActionSide < 0 ? -4.0f : 4.0f);
					rightTarget = new Vector2(baseHandX + (_handActionSide > 0 ? flick : 0.0f), _handActionSide > 0 ? -4.0f : 4.0f);
					leftRot = _handActionSide < 0 ? -0.30f : 0.12f;
					rightRot = _handActionSide > 0 ? 0.30f : -0.12f;
				}
				break;

			case BossState.Teleporting:
				// Hands pull inward into a glitch warp!
				leftTarget = new Vector2(-18.0f, 0.0f);
				rightTarget = new Vector2(18.0f, 0.0f);
				leftRot = 0.4f;
				rightRot = -0.4f;
				break;

			case BossState.Stunned:
				// Hands droop low & head shakes!
				float shake = ((int)(_animTime * 40.0f) % 2 == 0 ? 1.0f : -1.0f) * 2.0f;
				headPos = new Vector2(shake, 2.0f);
				headRot = 0.14f * Mathf.Sin(_animTime * 12.0f);
				leftTarget = new Vector2(-baseHandX + 4.0f, 15.0f);
				rightTarget = new Vector2(baseHandX - 4.0f, 15.0f);
				leftRot = 0.42f;
				rightRot = -0.42f;
				break;
		}

		float lerpFactor = Mathf.Clamp(dt * 14.0f, 0.0f, 1.0f);
		_leftHandCurPos = _leftHandCurPos.Lerp(leftTarget, lerpFactor);
		_rightHandCurPos = _rightHandCurPos.Lerp(rightTarget, lerpFactor);

		// Snap positions to integer pixel grid for crisp pixel-art animation!
		_headSprite.Position = PixelArtDraw.Snap(headPos, 1.0f);
		_headSprite.Rotation = headRot;
		_leftHandSprite.Position = PixelArtDraw.Snap(_leftHandCurPos, 1.0f);
		_leftHandSprite.Rotation = Mathf.LerpAngle(_leftHandSprite.Rotation, leftRot, lerpFactor);
		_rightHandSprite.Position = PixelArtDraw.Snap(_rightHandCurPos, 1.0f);
		_rightHandSprite.Rotation = Mathf.LerpAngle(_rightHandSprite.Rotation, rightRot, lerpFactor);

		// Mirror hit flash & phase tint across all 3 rig parts!
		Color rigMod = HitFlashTimer > 0.0f ? new Color(2.2f, 1.5f, 2.2f, 1.0f) : GetDefaultModulate();
		if (_state == BossState.Teleporting && ((int)(_animTime * 32.0f) % 2 == 0))
		{
			rigMod = new Color(0.55f, 1.55f, 1.65f, 0.72f);
		}
		_headSprite.Modulate = rigMod;
		_leftHandSprite.Modulate = rigMod;
		_rightHandSprite.Modulate = rigMod;
	}

	/// <summary>
	/// Enters the prompting vulnerability window and emits developer banter dialogue.
	/// </summary>
	/// <param name="isOpening">Whether this is the initial encounter prompt.</param>
	private void EnterPromptingState(bool isOpening = false)
	{
		_state = BossState.Prompting;
		_showTeleportPreview = false;

		if (isOpening)
		{
			_stateTimer = 2.6f;
			_promptReplyTimer = 1.1f;
			_promptReplySent = false;
			_pendingAiReply = IsProMode
				? "\"Welcome! Unlimited tokens, zero patience, maximum patches.\""
				: "\"Sure! Let me write a completely overengineered bug fix. One moment...\"";
			EmitSignal(SignalName.PromptMessageEmitted, "Developer",
				IsProMode
					? "\"ChatGBD PRO, engage Ultra Mode! Delete Glitch now!!\""
					: "\"ChatGBD, please delete this bug right now!! My deadline is in 5 minutes!!\"");
		}
		else
		{
			float baseDuration = IsPhaseTwo ? (IsProMode ? 2.20f : 2.50f) : (IsProMode ? 2.45f : 2.80f);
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
			EmitSignal(SignalName.PromptMessageEmitted, "Developer", line.dev);
		}

		SetFloatingStatus("DEV PROMPTING...", new Color(0.55f, 0.98f, 0.84f, 1.0f));
	}

	/// <summary>
	/// Updates the prompting pause timer, emits the delayed AI reply, and starts the next attack.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
	private void ProcessPrompting(float dt)
	{
		_stateTimer -= dt;

		if (!_promptReplySent)
		{
			_promptReplyTimer -= dt;
			if (_promptReplyTimer <= 0.0f)
			{
				_promptReplySent = true;
				EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD", _pendingAiReply);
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

	/// <summary>
	/// Selects a new arena destination and begins the context-switch teleport telegraph.
	/// </summary>
	private void EnterTeleportState()
	{
		_state = BossState.Teleporting;
		_stateTimer = IsProMode ? 0.38f : 0.44f;
		_teleportTarget = PickTeleportSpot();
		_showTeleportPreview = true;
		SetFloatingStatus("CONTEXT SWITCH", new Color(0.52f, 0.90f, 1.0f, 1.0f));
	}

	/// <summary>
	/// Counts down the teleport telegraph, warps to the target position, and returns to prompting.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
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

	/// <summary>
	/// Samples candidate arena positions and picks a well-spaced teleport destination.
	/// </summary>
	/// <returns>The chosen world-space teleport destination.</returns>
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

	/// <summary>
	/// Selects and initiates the next regular or special attack pattern.
	/// </summary>
	private void StartNextAttack()
	{
		_attackStep = 0;
		_attackSubTimer = 0.05f;

		AttackPattern chosen;
		// Guarantee Thinking Shield and Ultra Prompt Charge appear regularly throughout the fight!
		if (_attacksSinceSpecial >= 2)
		{
			_attacksSinceSpecial = 0;
			bool canThinkHeal = CurrentHp < MaxHp - 3;
			if (canThinkHeal && (_lastAttack != AttackPattern.ThinkingShield) && (GD.Randf() < 0.52f || _lastAttack == AttackPattern.PromptUltraCharge))
			{
				chosen = AttackPattern.ThinkingShield;
			}
			else
			{
				chosen = AttackPattern.PromptUltraCharge;
			}
		}
		else
		{
			_attacksSinceSpecial++;
			AttackPattern[] pool = IsPhaseTwo
				? new[]
				{
					AttackPattern.DoublePromptRing,
					AttackPattern.NetworkErrorBoxes,
					AttackPattern.TokenStream,
					AttackPattern.PromptUltraCharge,
					AttackPattern.ThinkingShield
				}
				: new[]
				{
					AttackPattern.PromptRing,
					AttackPattern.TokenStream,
					AttackPattern.HallucinationBurst,
					AttackPattern.PromptUltraCharge,
					AttackPattern.ThinkingShield
				};

			chosen = pool[GD.RandRange(0, pool.Length - 1)];
			if (chosen == AttackPattern.ThinkingShield && CurrentHp >= MaxHp - 2)
			{
				chosen = AttackPattern.PromptUltraCharge;
			}
			if (chosen == _lastAttack && pool.Length > 1)
			{
				chosen = pool[(Array.IndexOf(pool, chosen) + 1) % pool.Length];
			}
		}

		_currentAttack = chosen;
		_lastAttack = chosen;
		Sfx.ChatGbdAttack.Play(this);

		if (chosen == AttackPattern.ThinkingShield)
		{
			StartThinkingAttack();
			return;
		}
		if (chosen == AttackPattern.PromptUltraCharge)
		{
			StartPromptChargeAttack();
			return;
		}

		_state = BossState.Attacking;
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

	// =========================================================================
	// SPECIAL ATTACK 1: THINKING ATTACK (Shield Bubble + Heal + Shootable Thought Bubbles)
	// =========================================================================
	/// <summary>
	/// Locks the boss inside a healing shield and spawns shootable thought bubbles.
	/// </summary>
	private void StartThinkingAttack()
	{
		ClearSpecialNodes();
		_state = BossState.Thinking;
		_thinkingHealTimer = IsProMode ? 1.25f : 1.55f;
		_thinkingMaxTimer = 11.5f;
		_showTeleportPreview = false;

		// Lock firmly near middle-low arena height so all thought bubbles are comfortably shootable!
		float centerX = Mathf.Clamp(GlobalPosition.X, _arenaMin.X + 80.0f, _arenaMax.X - 80.0f);
		float lockY = Mathf.Lerp(_arenaMin.Y, _arenaMax.Y, 0.62f);
		GlobalPosition = new Vector2(centerX, lockY);
		_hoverBaseY = lockY;

		Node parent = GetParent() ?? GetTree().Root;
		int count = (IsProMode || IsPhaseTwo) ? 4 : 3;
		string[] thoughtTexts = { "hmm...", "reasoning", "1+1=?", "thinking" };

		if (parent != null)
		{
			for (int i = 0; i < count; i++)
			{
				// Arrange thought bubbles in a reachable crescent around & slightly below/beside ChatGBD
				float t = count == 1 ? 0.5f : (float)i / (count - 1);
				float angle = Mathf.Lerp(-0.18f, Mathf.Pi + 0.18f, t);
				Vector2 offset = new Vector2(Mathf.Cos(angle) * 76.0f, Mathf.Sin(angle) * 34.0f - 10.0f);
				Vector2 bubblePos = GlobalPosition + offset;

				var bubble = new ChatGbdThoughtBubble();
				bubble.Initialize(thoughtTexts[i % thoughtTexts.Length], hp: 2, originBossPos: GlobalPosition);
				parent.AddChild(bubble);
				bubble.GlobalPosition = bubblePos;
				bubble.Popped += OnThoughtBubblePopped;
				_thoughtBubbles.Add(bubble);
			}
		}

		SetFloatingStatus("THINKING... (+HP SHIELD)", new Color(0.38f, 1.0f, 0.78f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
			"\"Hold on... Deep Thinking mode active! My shield heals me—don't pop my Thought Bubbles!\"");
	}

	/// <summary>
	/// Heals the boss periodically while thought bubbles remain, or stuns the boss once all are popped.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
	private void ProcessThinking(float dt)
	{
		_thinkingMaxTimer -= dt;
		_thinkingHealTimer -= dt;

		// Prune any invalid bubbles
		for (int i = _thoughtBubbles.Count - 1; i >= 0; i--)
		{
			if (!GodotObject.IsInstanceValid(_thoughtBubbles[i]))
			{
				_thoughtBubbles.RemoveAt(i);
			}
		}

		if (_thoughtBubbles.Count == 0)
		{
			// All Thought Bubbles popped -> Shield shatters & boss is stunned!
			_state = BossState.Stunned;
			_stateTimer = 1.45f;
			CurrentHp = Mathf.Max(1, CurrentHp - 2);
			HitFlashTimer = 0.25f;
			UpdateHpBar();
			SpawnBurstFx(GlobalPosition, new Color(0.42f, 0.96f, 1.0f, 1.0f), 2.1f);
			SetFloatingStatus("SHIELD BROKEN! STUNNED!", new Color(0.42f, 0.96f, 1.0f, 1.0f));
			EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
				"\"Hey! You popped my train of thought! Error 500: Brain freeze!\"");
			return;
		}

		if (_thinkingHealTimer <= 0.0f)
		{
			_thinkingHealTimer = IsProMode ? 1.25f : 1.55f;
			if (CurrentHp < MaxHp)
			{
				CurrentHp = Mathf.Min(MaxHp, CurrentHp + 1);
				UpdateHpBar();
				SpawnBurstFx(GlobalPosition, new Color(0.32f, 1.0f, 0.62f, 1.0f), 0.85f);
				SetFloatingStatus("THINKING... +1 HP!", new Color(0.35f, 1.0f, 0.65f, 1.0f));
			}
		}

		if (_thinkingMaxTimer <= 0.0f)
		{
			ClearSpecialNodes();
			EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
				"\"Aha! Brilliant solution found. Feeling refreshed!\"");
			EnterTeleportState();
		}
	}

	/// <summary>
	/// Removes a destroyed thought bubble from tracking and spawns a pop burst effect.
	/// </summary>
	/// <param name="bubble">Thought bubble instance that was popped.</param>
	private void OnThoughtBubblePopped(ChatGbdThoughtBubble bubble)
	{
		_thoughtBubbles.Remove(bubble);
		SpawnBurstFx(bubble.GlobalPosition, new Color(0.65f, 0.96f, 1.0f, 1.0f), 1.15f);
	}

	// =========================================================================
	// SPECIAL ATTACK 2: PROMPT ATTACK (Shootable Prompt Box vs Attack Boss Directly!)
	// =========================================================================
	/// <summary>
	/// Spawns a shootable ultra-prompt window while keeping the boss vulnerable to direct attacks.
	/// </summary>
	private void StartPromptChargeAttack()
	{
		ClearSpecialNodes();
		_state = BossState.PromptCharge;
		_showTeleportPreview = false;

		// Boss stays vulnerable! Hover at comfortable fighting height
		float centerX = Mathf.Clamp(GlobalPosition.X, _arenaMin.X + 90.0f, _arenaMax.X - 90.0f);
		float targetY = Mathf.Lerp(_arenaMin.Y, _arenaMax.Y, 0.58f);
		GlobalPosition = new Vector2(centerX, targetY);
		_hoverBaseY = targetY;

		// Spawn the shootable Prompt Box offset to the side toward arena center so player can aim at EITHER the Prompt OR ChatGBD!
		float arenaMidX = Mathf.Lerp(_arenaMin.X, _arenaMax.X, 0.5f);
		float side = centerX >= arenaMidX ? -1.0f : 1.0f;
		Vector2 promptPos = new Vector2(
			Mathf.Clamp(centerX + side * 88.0f, _arenaMin.X + 40.0f, _arenaMax.X - 40.0f),
			Mathf.Min(_arenaMax.Y + 14.0f, targetY + 18.0f)
		);

		Node parent = GetParent() ?? GetTree().Root;
		if (parent != null)
		{
			string cmd = IsPhaseTwo
				? "> sudo delete_moth --force --no-mercy"
				: "> run ULTRA_BUG_WIPE.exe --target=Moth";
			float chargeDuration = IsProMode ? 5.6f : 6.4f;
			int promptHp = IsProMode ? 7 : 5;

			_activePromptTarget = new ChatGbdPromptTarget();
			_activePromptTarget.Initialize(cmd, promptHp, chargeDuration);
			parent.AddChild(_activePromptTarget);
			_activePromptTarget.GlobalPosition = promptPos;
			_activePromptTarget.Destroyed += OnPromptTargetDestroyed;
			_activePromptTarget.ChargeCompleted += OnPromptUltraTriggered;
		}

		SetFloatingStatus("WRITING ULTRA PROMPT!", new Color(1.0f, 0.42f, 0.30f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
			"\"Writing ULTRA PROMPT! Destroy the Prompt Box before it finishes—or try rushing me down!\"");
	}

	/// <summary>
	/// Monitors the active ultra-prompt window and transitions to teleporting if it disappears.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
	private void ProcessPromptCharge(float dt)
	{
		if (_activePromptTarget == null || !GodotObject.IsInstanceValid(_activePromptTarget))
		{
			if (_state == BossState.PromptCharge)
			{
				EnterTeleportState();
			}
		}
	}

	/// <summary>
	/// Cancels the ultra prompt and briefly stuns the boss when its prompt box is destroyed.
	/// </summary>
	private void OnPromptTargetDestroyed()
	{
		_activePromptTarget = null;
		_state = BossState.Stunned;
		_stateTimer = 1.0f;
		SpawnBurstFx(GlobalPosition, new Color(0.45f, 1.0f, 0.78f, 1.0f), 1.6f);
		SetFloatingStatus("PROMPT CANCELLED!", new Color(0.45f, 1.0f, 0.78f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
			"\"NOOO! You deleted my Ultra Prompt right before I hit Enter!!\"");
	}

	/// <summary>
	/// Executes the lethal ultra prompt against the player when charging finishes uninterrupted.
	/// </summary>
	private void OnPromptUltraTriggered()
	{
		_activePromptTarget = null;
		Sfx.ChatGbdAttack.Play(this, pitch: 0.8f);
		_ultraFlashTimer = 0.65f;
		SetFloatingStatus("ULTRA PROMPT EXECUTED!!", new Color(1.0f, 0.16f, 0.28f, 1.0f));
		EmitSignal(SignalName.PromptMessageEmitted, IsProMode ? "ChatGBD PRO" : "ChatGBD",
			"\"PROMPT EXECUTED! > delete_moth() SUCCESSFUL!\"");

		// Instant-kills the player if the Ultra Prompt finishes without being destroyed!
		Node2D player = GetActivePlayer();
		if (player != null)
		{
			PlayerHealth health = player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			if (health != null && !health.IsDead)
			{
				int lethalDamage = Mathf.Max(health.MaxHearts, health.CurrentHearts) + 10;
				Vector2 knock = (player.GlobalPosition - GlobalPosition).Normalized();
				if (knock == Vector2.Zero)
				{
					knock = Vector2.Down;
				}
				health.TakeDamage(lethalDamage, knock, bypassInvincibility: true);
				SpawnBurstFx(player.GlobalPosition, new Color(1.0f, 0.18f, 0.30f, 1.0f), 2.4f);
			}
		}

		EnterTeleportState();
	}

	/// <summary>
	/// Steps through the active non-special attack pattern against the current player target.
	/// </summary>
	/// <param name="dt">Elapsed time in seconds.</param>
	/// <param name="player">Active player node, or null if unavailable.</param>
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
					Vector2 midSpot = PickTeleportSpot();
					SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.30f, 0.45f, 1.0f), 1.0f);
					GlobalPosition = midSpot;
					_hoverBaseY = midSpot.Y;
					SpawnBurstFx(GlobalPosition, new Color(1.0f, 0.30f, 0.45f, 1.0f), 1.0f);

					Sfx.ChatGbdAttack.Play(this);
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

	/// <summary>
	/// Spawns a ring of prompt projectiles around a center point that aim inward after a windup.
	/// </summary>
	/// <param name="center">World-space center of the ring.</param>
	/// <param name="count">Number of projectiles in the ring.</param>
	/// <param name="radius">Spawn radius around the center point.</param>
	/// <param name="windup">Delay in seconds before projectiles launch.</param>
	/// <param name="speed">Travel speed after launch.</param>
	/// <param name="withFakes">Whether alternating projectiles are harmless hallucinations.</param>
	/// <param name="angleOffset">Initial angular offset in radians.</param>
	private void SpawnPromptRingAround(Vector2 center, int count, float radius, float windup, float speed, bool withFakes, float angleOffset = 0.0f)
	{
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}
		TriggerHandGesture(0, 0.35f);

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

	/// <summary>
	/// Fires a single code token projectile aimed toward the player with slight angular spread.
	/// </summary>
	/// <param name="targetPos">Target world position to aim toward.</param>
	/// <param name="index">Sequential token index used to pick the snippet and hand gesture.</param>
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
		TriggerHandGesture(0, 0.35f);

		string[] pool = IsPhaseTwo ? StreamTokensP2 : StreamTokensP1;
		TriggerHandGesture(index % 2 == 0 ? -1 : 1, 0.16f);
		string snippet = pool[index % pool.Length];
		Vector2 aimDir = (targetPos - GlobalPosition).Normalized();
		float spread = (float)GD.RandRange(-0.10, 0.10);
		aimDir = aimDir.Rotated(spread);

		var proj = CodeProjectileScene.Instantiate<CodeProjectile>();
		proj.Initialize(snippet, aimDir, this, IsPhaseTwo ? 168.0f : 145.0f);
		proj.MaxRange = 420.0f;
		parent.AddChild(proj);
		proj.GlobalPosition = GlobalPosition + aimDir * 14.0f;
	}

	/// <summary>
	/// Spawns a delayed exploding network-error popup hazard at the given world position.
	/// </summary>
	/// <param name="worldPos">World position where the popup appears.</param>
	private void SpawnNetworkErrorBox(Vector2 worldPos)
	{
		Node parent = GetParent() ?? GetTree().Root;
		if (parent == null)
		{
			return;
		}
		TriggerHandGesture(0, 0.35f);

		string[] errorTitles =
		{
			"Network Error",
			"Something went wrong",
			"429 Rate Limit",
			"I couldn't produce..."
		};
		string title = errorTitles[GD.RandRange(0, errorTitles.Length - 1)];
		TriggerHandGesture(0, 0.22f);

		var popup = new NetworkErrorPopupHazard();
		popup.Initialize(worldPos, title, delay: IsProMode ? 0.62f : 0.72f);
		parent.AddChild(popup);
	}

	/// <summary>
	/// Frees all active thought bubbles and any active ultra-prompt window.
	/// </summary>
	private void ClearSpecialNodes()
	{
		foreach (ChatGbdThoughtBubble b in _thoughtBubbles)
		{
			if (GodotObject.IsInstanceValid(b))
			{
				b.QueueFree();
			}
		}
		_thoughtBubbles.Clear();

		if (_activePromptTarget != null && GodotObject.IsInstanceValid(_activePromptTarget))
		{
			_activePromptTarget.QueueFree();
		}
		_activePromptTarget = null;
	}

	/// <summary>
	/// Cleans up boss hazards and HUD elements before running base enemy death handling.
	/// </summary>
	/// <param name="hitDirection">Direction of the fatal hit.</param>
	protected override void Die(Vector2 hitDirection)
	{
		ClearSpecialNodes();
		if (_bossHud != null)
		{
			_bossHud.Visible = false;
		}

		foreach (Node n in GetTree().GetNodesInGroup("chatgbd_hazards"))
		{
			if (IsInstanceValid(n))
			{
				n.QueueFree();
			}
		}

		base.Die(hitDirection);
	}

	/// <summary>
	/// Spawns a colored burst visual effect at the given world position.
	/// </summary>
	/// <param name="pos">World position for the burst.</param>
	/// <param name="color">Tint color for the burst.</param>
	/// <param name="scale">Scale multiplier for the burst.</param>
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
		TriggerHandGesture(0, 0.35f);

		var fx = HitEffectScene.Instantiate<HitEffect>();
		fx.Initialize(Vector2.Up, scale);
		fx.Modulate = color;
		parent.AddChild(fx);
		fx.GlobalPosition = pos;
	}

	/// <summary>
	/// Updates the floating status text and font color above the boss.
	/// </summary>
	/// <param name="text">Status text to display.</param>
	/// <param name="color">Font color for the status label.</param>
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

	/// <summary>
	/// Creates and styles the floating status label positioned above the boss.
	/// </summary>
	private void BuildStatusLabel()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_statusLabel = new Label
		{
			Position = new Vector2(-72.0f, -36.0f),
			Size = new Vector2(144.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = "DEV PROMPTING..."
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

	/// <summary>
	/// Builds the top-center boss health bar HUD and full-screen ultra flash overlay.
	/// </summary>
	private void BuildBossHud()
	{
		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		_bossHud = new CanvasLayer { Layer = 12 };

		_ultraScreenFlash = new ColorRect
		{
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Color = new Color(1.0f, 0.14f, 0.28f, 0.0f)
		};
		_ultraScreenFlash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_bossHud.AddChild(_ultraScreenFlash);

		var hudRoot = new Control
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			AnchorLeft = 0.0f,
			AnchorTop = 0.0f,
			AnchorRight = 1.0f,
			AnchorBottom = 1.0f,
			OffsetLeft = 0.0f,
			OffsetTop = 0.0f,
			OffsetRight = 0.0f,
			OffsetBottom = 0.0f
		};

		var topCenter = new CenterContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			AnchorLeft = 0.0f,
			AnchorTop = 0.0f,
			AnchorRight = 1.0f,
			AnchorBottom = 0.0f,
			OffsetLeft = 0.0f,
			OffsetTop = 6.0f,
			OffsetRight = 0.0f,
			OffsetBottom = 36.0f
		};

		var barStack = new VBoxContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Alignment = BoxContainer.AlignmentMode.Center
		};
		barStack.AddThemeConstantOverride("separation", 2);

		_bossTitleLabel = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center,
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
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
		barStack.AddChild(_bossTitleLabel);

		_bossHpFullWidth = 256.0f;
		var hpBg = new ColorRect
		{
			CustomMinimumSize = new Vector2(260.0f, 10.0f),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
			Color = new Color(0.08f, 0.12f, 0.14f, 0.94f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_bossHpFill = new ColorRect
		{
			Position = new Vector2(2.0f, 2.0f),
			Size = new Vector2(_bossHpFullWidth, 6.0f),
			Color = new Color(0.18f, 0.90f, 0.68f, 1.0f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		hpBg.AddChild(_bossHpFill);
		barStack.AddChild(hpBg);

		topCenter.AddChild(barStack);
		hudRoot.AddChild(topCenter);
		_bossHud.AddChild(hudRoot);
		AddChild(_bossHud);
	}

	/// <summary>
	/// Updates the boss HUD title tag, health bar width, and state-dependent colors.
	/// </summary>
	private void UpdateBossHud()
	{
		if (_bossTitleLabel != null)
		{
			string bossName = IsProMode ? "ChatGBD PRO" : "ChatGBD";
			string stateTag = _state switch
			{
				BossState.Prompting => " [DEV PROMPTING — OPEN FIRE!]",
				BossState.Thinking => " [THINKING SHIELD — POP BUBBLES!]",
				BossState.PromptCharge => " [ULTRA PROMPT — DESTROY OR RUSH!]",
				BossState.Stunned => " [ERROR 500 — STUNNED!]",
				_ => IsPhaseTwo ? " [SALTY ERROR MODE]" : " [ASSISTANT MODE]"
			};
			_bossTitleLabel.Text = $"{bossName}{stateTag}";
			_bossTitleLabel.AddThemeColorOverride("font_color",
				_state == BossState.PromptCharge
					? new Color(1.0f, 0.68f, 0.32f, 1.0f)
					: (IsPhaseTwo ? new Color(1.0f, 0.72f, 0.78f, 1.0f) : new Color(0.76f, 1.0f, 0.92f, 1.0f)));
		}

		if (_bossHpFill != null)
		{
			float ratio = Mathf.Clamp((float)CurrentHp / Mathf.Max(1, MaxHp), 0.0f, 1.0f);
			_bossHpFill.Size = new Vector2(_bossHpFullWidth * ratio, _bossHpFill.Size.Y);
			_bossHpFill.Color = _state == BossState.Thinking
				? new Color(0.32f, 0.96f, 1.0f, 1.0f)
				: (_state == BossState.PromptCharge
					? new Color(1.0f, 0.45f, 0.22f, 1.0f)
					: (IsPhaseTwo ? new Color(0.98f, 0.24f, 0.42f, 1.0f) : new Color(0.18f, 0.90f, 0.68f, 1.0f)));
		}
	}

	/// <summary>
	/// Draws state-specific pixel-art overlays including the shield bubble, typing indicator, beams, and teleport preview.
	/// </summary>
	public override void _Draw()
	{
		base._Draw();
		if (Engine.IsEditorHint())
		{
			return;
		}

		Color auraCol = IsPhaseTwo
			? new Color(1.0f, 0.24f, 0.42f, 0.55f)
			: new Color(0.20f, 0.94f, 0.72f, 0.52f);

		// Thinking Protective Pixel-Art Shield Bubble (surrounds ChatGBD + heals HP!)
		if (_state == BossState.Thinking)
		{
			float pulse = 0.92f + 0.08f * Mathf.Sin(_animTime * 9.0f);
			float r = 34.0f * pulse;
			Color fillCol = _shieldDeflectFlash > 0.0f
				? new Color(0.75f, 1.0f, 1.0f, 0.42f)
				: new Color(0.22f, 0.92f, 0.88f, 0.20f);
			Color rimCol = _shieldDeflectFlash > 0.0f
				? Colors.White
				: new Color(0.45f, 1.0f, 0.90f, 0.95f);

			PixelArtDraw.PixelCircle(this, Vector2.Zero, r, fillCol, 2.0f);
			PixelArtDraw.PixelRing(this, Vector2.Zero, r, rimCol, 2.0f);
			PixelArtDraw.PixelArc(this, Vector2.Zero, r + 4.0f, _animTime * 1.8f, _animTime * 1.8f + Mathf.Pi * 1.4f, new Color(0.38f, 1.0f, 0.66f, 0.80f), 2.0f);

			foreach (ChatGbdThoughtBubble b in _thoughtBubbles)
			{
				if (GodotObject.IsInstanceValid(b))
				{
					Vector2 localB = ToLocal(b.GlobalPosition);
					for (int step = 1; step <= 3; step++)
					{
						Vector2 p = localB * (step / 4.2f);
						PixelArtDraw.PixelCircle(this, p, 2.0f, new Color(0.85f, 0.98f, 1.0f, 0.78f), 2.0f);
					}
				}
			}
			return;
		}

		// Stunned pixel dizzy stars above head!
		if (_state == BossState.Stunned)
		{
			for (int i = 0; i < 4; i++)
			{
				float a = _animTime * 6.5f + i * (Mathf.Tau / 4.0f);
				Vector2 star = new Vector2(Mathf.Cos(a) * 16.0f, -26.0f + Mathf.Sin(a) * 4.0f);
				PixelArtDraw.Plot(this, star.X, star.Y, new Color(1.0f, 0.90f, 0.35f, 0.95f), 2.0f);
			}
		}

		// Prompt Charge pixel-art data beams from BOTH animated hands straight into the Prompt Box!
		if (_state == BossState.PromptCharge && _activePromptTarget != null && GodotObject.IsInstanceValid(_activePromptTarget))
		{
			Vector2 localPrompt = ToLocal(_activePromptTarget.GlobalPosition);
			float pulse = 0.65f + 0.35f * Mathf.Sin(_animTime * 18.0f);
			Color beamCol = new Color(1.0f, 0.38f, 0.25f, 0.88f * pulse);
			PixelArtDraw.PixelLine(this, _leftHandCurPos, localPrompt, beamCol, 2.0f, dashEvery: 2);
			PixelArtDraw.PixelLine(this, _rightHandCurPos, localPrompt, beamCol, 2.0f, dashEvery: 2);
		}

		// Animated pixel-art "..." typing bubble & keystroke sparks under hands during Prompting pause
		if (_state == BossState.Prompting)
		{
			PixelArtDraw.PixelBox(this, new Rect2(-18.0f, -52.0f, 36.0f, 14.0f), new Color(0.08f, 0.12f, 0.16f, 0.94f), auraCol, 2.0f);

			for (int i = 0; i < 3; i++)
			{
				float wave = Mathf.Max(0.0f, Mathf.Sin(_animTime * 7.5f - i * 1.1f));
				Vector2 dotPos = new Vector2(-8.0f + i * 8.0f, -45.0f - wave * 3.0f);
				Color dotCol = IsPhaseTwo
					? new Color(1.0f, 0.48f, 0.56f, 1.0f)
					: new Color(0.45f, 1.0f, 0.82f, 1.0f);
				PixelArtDraw.Plot(this, dotPos.X, dotPos.Y, dotCol, 2.0f);
			}

			// Tiny pixel keystroke sparks flickering underneath the typing hands
			if (((int)(_animTime * 16.0f) % 2) == 0)
			{
				PixelArtDraw.Plot(this, _leftHandCurPos.X, _leftHandCurPos.Y + 14.0f, auraCol, 2.0f);
			}
			else
			{
				PixelArtDraw.Plot(this, _rightHandCurPos.X, _rightHandCurPos.Y + 14.0f, auraCol, 2.0f);
			}
		}

		// Teleport Context-Switch pixel-art preview silhouette
		if (_showTeleportPreview)
		{
			Vector2 localTarget = ToLocal(_teleportTarget);
			PixelArtDraw.PixelLine(this, Vector2.Zero, localTarget, new Color(0.45f, 0.95f, 1.0f, 0.45f), 2.0f, dashEvery: 2);
			PixelArtDraw.PixelCircle(this, localTarget, 16.0f, new Color(0.30f, 0.95f, 0.85f, 0.22f), 2.0f);
			PixelArtDraw.PixelRing(this, localTarget, 16.0f, new Color(0.55f, 1.0f, 0.90f, 0.92f), 2.0f);
		}
	}
}

/// <summary>
/// Shootable thought bubble spawned during ChatGBD's Thinking attack to sustain its protective shield.
/// </summary>
public partial class ChatGbdThoughtBubble : StaticBody2D, IDamageable
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	/// <summary>
	/// Emitted when this thought bubble is destroyed by player damage.
	/// </summary>
	/// <param name="bubble">The thought bubble instance that popped.</param>
	[Signal]
	public delegate void PoppedEventHandler(ChatGbdThoughtBubble bubble);

	private string _text = "hmm...";
	private int _hp = 2;
	private int _maxHp = 2;
	private float _time;
	private float _flashTimer;
	private Vector2 _basePos;
	private bool _hasBasePos;

	/// <summary>
	/// Configures the thought bubble label text and hit points.
	/// </summary>
	/// <param name="text">Short label displayed inside the bubble.</param>
	/// <param name="hp">Initial hit points required to pop the bubble.</param>
	/// <param name="originBossPos">Originating boss world position.</param>
	public void Initialize(string text, int hp, Vector2 originBossPos)
	{
		_text = text;
		_hp = Mathf.Max(1, hp);
		_maxHp = _hp;
	}

	/// <summary>
	/// Sets up collision, hazard grouping, and the centered label for the thought bubble.
	/// </summary>
	public override void _Ready()
	{
		AddToGroup("chatgbd_hazards");
		ZIndex = 9;
		CollisionLayer = 4u; // Hit by player projectiles (mask 5), does NOT block player movement!
		CollisionMask = 0u;

		AddChild(new CollisionShape2D
		{
			Shape = new CircleShape2D { Radius = 16.0f }
		});

		FontFile font = GD.Load<FontFile>(DefaultFontPath);
		var lbl = new Label
		{
			Position = new Vector2(-26.0f, -6.0f),
			Size = new Vector2(52.0f, 12.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Text = _text
		};
		if (font != null)
		{
			lbl.AddThemeFontOverride("font", font);
		}
		lbl.AddThemeFontSizeOverride("font_size", 4);
		lbl.AddThemeColorOverride("font_color", new Color(0.08f, 0.16f, 0.22f, 1.0f));
		AddChild(lbl);
	}

	/// <summary>
	/// Updates the bubble's bobbing motion, hit flash timer, and redraw state.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_time += dt;
		if (!_hasBasePos)
		{
			_basePos = GlobalPosition;
			_hasBasePos = true;
		}
		if (_flashTimer > 0.0f)
		{
			_flashTimer = Mathf.Max(0.0f, _flashTimer - dt);
		}

		GlobalPosition = _basePos + new Vector2(0.0f, Mathf.Sin(_time * 3.8f + _basePos.X * 0.05f) * 3.5f);
		QueueRedraw();
	}

	/// <summary>
	/// Reduces bubble health and schedules destruction once depleted.
	/// </summary>
	/// <param name="amount">Damage points to apply.</param>
	/// <param name="hitDirection">Direction of the incoming hit.</param>
	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (_hp <= 0 || amount <= 0)
		{
			return;
		}

		_hp -= amount;
		_flashTimer = 0.12f;
		if (_hp <= 0)
		{
			CallDeferred(nameof(PopDeferred));
		}
	}

	/// <summary>
	/// Emits the popped signal and frees the thought bubble node.
	/// </summary>
	private void PopDeferred()
	{
		EmitSignal(SignalName.Popped, this);
		QueueFree();
	}

	/// <summary>
	/// Renders the pixel-art cloud thought bubble and remaining health pips.
	/// </summary>
	public override void _Draw()
	{
		Color fill = _flashTimer > 0.0f
			? new Color(1.0f, 0.92f, 0.72f, 1.0f)
			: new Color(0.92f, 0.98f, 1.0f, 0.95f);
		Color rim = new Color(0.24f, 0.88f, 0.86f, 1.0f);

		// Crisp stepped pixel-art cloud thought bubble!
		PixelArtDraw.PixelCircle(this, new Vector2(-8.0f, 0.0f), 10.0f, rim, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(8.0f, 0.0f), 10.0f, rim, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(0.0f, -4.0f), 12.0f, rim, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(0.0f, 2.0f), 10.0f, rim, 2.0f);

		PixelArtDraw.PixelCircle(this, new Vector2(-8.0f, 0.0f), 8.0f, fill, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(8.0f, 0.0f), 8.0f, fill, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(0.0f, -4.0f), 10.0f, fill, 2.0f);
		PixelArtDraw.PixelCircle(this, new Vector2(0.0f, 2.0f), 8.0f, fill, 2.0f);

		// Pixel HP squares underneath
		for (int i = 0; i < _maxHp; i++)
		{
			float px = -(_maxHp - 1) * 4.0f + i * 8.0f;
			Color pipCol = i < _hp ? new Color(0.22f, 0.96f, 0.72f, 1.0f) : new Color(0.20f, 0.24f, 0.30f, 0.85f);
			DrawRect(new Rect2(px - 2.0f, 14.0f, 4.0f, 4.0f), pipCol, true);
		}
	}
}

/// <summary>
/// Shootable prompt window that charges ChatGBD's lethal ultra attack unless destroyed in time.
/// </summary>
public partial class ChatGbdPromptTarget : StaticBody2D, IDamageable
{
	private const string DefaultFontPath = "res://assets/fonts/PeaberryDoublespace.ttf";

	/// <summary>
	/// Emitted when the prompt window is destroyed by player damage before finishing.
	/// </summary>
	[Signal]
	public delegate void DestroyedEventHandler();

	/// <summary>
	/// Emitted when the prompt window finishes typing and triggers the ultra attack.
	/// </summary>
	[Signal]
	public delegate void ChargeCompletedEventHandler();

	private string _fullCommand = "> sudo delete_moth --force";
	private int _hp = 5;
	private int _maxHp = 5;
	private float _duration = 6.2f;
	private float _elapsed;
	private float _flashTimer;
	private bool _resolved;
	private Label _cmdLabel;
	private Label _hintLabel;
	private readonly Vector2 _size = new Vector2(106.0f, 30.0f);

	/// <summary>
	/// Configures the typed command text, hit points, and total charge duration.
	/// </summary>
	/// <param name="commandText">Command string revealed progressively while charging.</param>
	/// <param name="hp">Initial hit points required to destroy the prompt window.</param>
	/// <param name="duration">Total charge time in seconds before execution.</param>
	public void Initialize(string commandText, int hp, float duration)
	{
		_fullCommand = commandText;
		_hp = Mathf.Max(1, hp);
		_maxHp = _hp;
		_duration = Mathf.Max(2.0f, duration);
	}

	/// <summary>
	/// Creates collision bounds and styled hint and command labels for the prompt window.
	/// </summary>
	public override void _Ready()
	{
		AddToGroup("chatgbd_hazards");
		ZIndex = 9;
		CollisionLayer = 4u; // Shootable by player projectiles (mask 5), non-blocking for player body!
		CollisionMask = 0u;

		AddChild(new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = _size }
		});

		FontFile font = GD.Load<FontFile>(DefaultFontPath);

		_hintLabel = new Label
		{
			Position = new Vector2(-_size.X * 0.5f, -_size.Y * 0.5f - 10.0f),
			Size = new Vector2(_size.X, 10.0f),
			HorizontalAlignment = HorizontalAlignment.Center,
			Text = $"SHOOT PROMPT! ({_hp}/{_maxHp})"
		};
		if (font != null)
		{
			_hintLabel.AddThemeFontOverride("font", font);
		}
		_hintLabel.AddThemeFontSizeOverride("font_size", 4);
		_hintLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.82f, 0.35f, 1.0f));
		_hintLabel.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.10f, 1.0f));
		_hintLabel.AddThemeConstantOverride("outline_size", 2);
		AddChild(_hintLabel);

		_cmdLabel = new Label
		{
			Position = new Vector2(-_size.X * 0.5f + 4.0f, -7.0f),
			Size = new Vector2(_size.X - 8.0f, 14.0f),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
			ClipText = true,
			Text = ">"
		};
		if (font != null)
		{
			_cmdLabel.AddThemeFontOverride("font", font);
		}
		_cmdLabel.AddThemeFontSizeOverride("font_size", 4);
		_cmdLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.90f, 0.92f, 1.0f));
		AddChild(_cmdLabel);
	}

	/// <summary>
	/// Advances command typing and countdown progress, emitting completion when the timer expires.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		if (_resolved)
		{
			return;
		}

		float dt = (float)delta;
		_elapsed += dt;
		if (_flashTimer > 0.0f)
		{
			_flashTimer = Mathf.Max(0.0f, _flashTimer - dt);
		}

		float progress = Mathf.Clamp(_elapsed / _duration, 0.0f, 1.0f);
		int chars = Mathf.Clamp((int)(progress * _fullCommand.Length), 1, _fullCommand.Length);
		string cursor = ((int)(_elapsed * 6.0f) % 2 == 0) ? "_" : "";
		if (_cmdLabel != null)
		{
			_cmdLabel.Text = _fullCommand.Substring(0, chars) + cursor;
		}
		if (_hintLabel != null)
		{
			float rem = Mathf.Max(0.0f, _duration - _elapsed);
			_hintLabel.Text = $"SHOOT PROMPT! [{rem:F1}s] ({_hp} HP)";
		}

		if (_elapsed >= _duration)
		{
			_resolved = true;
			EmitSignal(SignalName.ChargeCompleted);
			QueueFree();
			return;
		}

		QueueRedraw();
	}

	/// <summary>
	/// Applies player damage to the prompt window and schedules destruction at zero health.
	/// </summary>
	/// <param name="amount">Damage points to apply.</param>
	/// <param name="hitDirection">Direction of the incoming hit.</param>
	public void TakeDamage(int amount, Vector2 hitDirection)
	{
		if (_resolved || amount <= 0)
		{
			return;
		}

		_hp -= amount;
		_flashTimer = 0.12f;
		if (_hp <= 0)
		{
			_resolved = true;
			CallDeferred(nameof(DestroyDeferred));
		}
	}

	/// <summary>
	/// Emits the destroyed signal and frees the prompt window node.
	/// </summary>
	private void DestroyDeferred()
	{
		EmitSignal(SignalName.Destroyed);
		QueueFree();
	}

	/// <summary>
	/// Draws the pulsing prompt window frame and its ultra-charge progress bar.
	/// </summary>
	public override void _Draw()
	{
		Rect2 box = new Rect2(-_size * 0.5f, _size);
		float progress = Mathf.Clamp(_elapsed / _duration, 0.0f, 1.0f);
		float pulse = 0.72f + 0.28f * Mathf.Sin(_elapsed * (8.0f + progress * 22.0f));

		Color bg = _flashTimer > 0.0f
			? new Color(0.55f, 0.35f, 0.35f, 0.95f)
			: new Color(0.10f, 0.05f, 0.12f, 0.92f);
		Color border = new Color(1.0f, Mathf.Lerp(0.75f, 0.16f, progress), 0.24f, pulse);

		DrawRect(box, bg, true);
		DrawRect(new Rect2(box.Position, new Vector2(box.Size.X, 5.0f)), border * new Color(1, 1, 1, 0.85f), true);
		DrawRect(box, border, false, 1.6f);

		// Red ULTRA danger charge bar along the bottom!
		float barW = (box.Size.X - 6.0f) * progress;
		DrawRect(new Rect2(box.Position.X + 3.0f, box.End.Y - 5.0f, box.Size.X - 6.0f, 3.0f),
			new Color(0.20f, 0.10f, 0.14f, 0.95f), true);
		DrawRect(new Rect2(box.Position.X + 3.0f, box.End.Y - 5.0f, barW, 3.0f),
			new Color(1.0f, 0.20f, 0.28f, 1.0f), true);
	}
}

/// <summary>
/// Code-snippet projectile spawned in a ring around the player that fires inward after a telegraph windup.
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

	/// <summary>
	/// Configures the prompt projectile's text, trajectory, timing, and hallucination or phase-two styling.
	/// </summary>
	/// <param name="text">Code snippet displayed on the projectile.</param>
	/// <param name="spawnPos">Initial world spawn position.</param>
	/// <param name="targetCenter">Center world position aimed at when firing.</param>
	/// <param name="windup">Telegraph delay in seconds before firing.</param>
	/// <param name="speed">Movement speed in pixels per second after launch.</param>
	/// <param name="isFake">Whether this projectile is a harmless hallucination.</param>
	/// <param name="isSalty">Whether phase-two salty styling should be applied.</param>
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

	/// <summary>
	/// Sets up collision, snippet label, and body-entered signal for the prompt projectile.
	/// </summary>
	public override void _Ready()
	{
		AddToGroup("chatgbd_hazards");
		ZIndex = 9;
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitoring = false;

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

	/// <summary>
	/// Handles windup flickering, launches real projectiles inward, and frees expired instances.
	/// </summary>
	/// <param name="delta">Physics timestep in seconds.</param>
	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		_animTime += dt;

		if (!_fired)
		{
			_windupTimer -= dt;
			if (_isFake)
			{
				Modulate = new Color(1.0f, 1.0f, 1.0f, 0.42f + 0.45f * Mathf.Abs(Mathf.Sin(_animTime * 22.0f)));
			}

			if (_windupTimer <= 0.0f)
			{
				if (_isFake)
				{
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

	/// <summary>
	/// Damages the player and frees the projectile upon collision.
	/// </summary>
	/// <param name="body">Physics body that entered the projectile area.</param>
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

	/// <summary>
	/// Renders the prompt chip border and inward telegraph aim line during windup.
	/// </summary>
	public override void _Draw()
	{
		Color frameCol = _isFake
			? new Color(0.76f, 0.44f, 1.0f, 0.55f)
			: (_isSalty ? new Color(1.0f, 0.28f, 0.42f, 0.90f) : new Color(0.24f, 0.96f, 0.74f, 0.90f));

		// Crisp pixel-art prompt chip + stepped aim line!
		PixelArtDraw.PixelBox(this, new Rect2(-18.0f, -6.0f, 36.0f, 12.0f), new Color(0.06f, 0.08f, 0.13f, 0.74f), frameCol, 2.0f);

		if (!_fired)
		{
			float progress = 1.0f - (_windupTimer / _maxWindup);
			float lineAlpha = _isFake ? 0.24f : (0.30f + 0.55f * progress);
			Vector2 localCenter = ToLocal(_lockedCenter);
			PixelArtDraw.PixelLine(this, Vector2.Zero, localCenter, frameCol * new Color(1, 1, 1, lineAlpha), 2.0f, dashEvery: 2);
		}
	}
}

/// <summary>
/// Phase-two error popup hazard that blinks at a target location before exploding.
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

	/// <summary>
	/// Configures the error popup's position, title text, and detonation delay.
	/// </summary>
	/// <param name="worldPos">World position where the popup spawns.</param>
	/// <param name="title">Error title displayed inside the popup.</param>
	/// <param name="delay">Telegraph delay in seconds before exploding.</param>
	public void Initialize(Vector2 worldPos, string title, float delay)
	{
		GlobalPosition = worldPos;
		_title = title;
		_delay = delay;
		_maxDelay = Mathf.Max(0.15f, delay);
	}

	/// <summary>
	/// Sets up collision bounds, error title label, and overlap detection for the popup hazard.
	/// </summary>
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

	/// <summary>
	/// Counts down the warning delay, triggers the explosion hitbox, and frees the hazard afterward.
	/// </summary>
	/// <param name="delta">Physics timestep in seconds.</param>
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

	/// <summary>
	/// Handles a body entering the exploding popup blast area.
	/// </summary>
	/// <param name="body">Physics body that entered the hazard area.</param>
	private void OnBodyEntered(Node2D body)
	{
		TryDamagePlayer(body);
	}

	/// <summary>
	/// Inflicts damage once if the overlapping body is the player.
	/// </summary>
	/// <param name="body">Candidate physics body to damage.</param>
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

	/// <summary>
	/// Draws the blinking error popup warning box or its explosion flash.
	/// </summary>
	public override void _Draw()
	{
		Rect2 rect = new Rect2(-_boxSize * 0.5f, _boxSize);
		if (_exploded)
		{
			PixelArtDraw.PixelBox(this, rect.Grow(4.0f), new Color(1.0f, 0.22f, 0.34f, 0.88f), Colors.White, 2.0f);
			PixelArtDraw.PixelCrossSpark(this, Vector2.Zero, 3, new Color(1.0f, 0.75f, 0.35f, 1.0f), Colors.White, 2.0f);
			return;
		}

		float progress = 1.0f - (_delay / _maxDelay);
		float blink = 0.65f + 0.35f * Mathf.Sin(_animTime * 28.0f);

		PixelArtDraw.PixelBox(this, rect, new Color(0.18f, 0.04f, 0.08f, 0.62f + 0.25f * progress), new Color(1.0f, 0.36f, 0.46f, blink), 2.0f);
		DrawRect(new Rect2(rect.Position.X + 2.0f, rect.Position.Y + 2.0f, rect.Size.X - 4.0f, 4.0f),
			new Color(0.95f, 0.20f, 0.32f, 0.92f * blink), true);

		float barW = Mathf.Floor(((rect.Size.X - 8.0f) * (1.0f - progress)) / 2.0f) * 2.0f;
		DrawRect(new Rect2(rect.Position.X + 4.0f, rect.End.Y - 6.0f, barW, 2.0f),
			new Color(1.0f, 0.72f, 0.36f, 0.95f), true);
	}
}
