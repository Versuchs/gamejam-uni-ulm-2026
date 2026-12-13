using Godot;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Orchestrates each of the 5 campaign levels inside the existing level_1..level_5 scenes:
/// - Populates level-appropriate enemies (respecting LevelEnemyConfig), healing checkpoints,
///   interactive tasks, story trigger zones, and the exit portal.
/// - Ground-snaps floor entities onto the real TileMapLayer terrain so nothing floats or clips.
/// - Drives Story Dialogues, Live Objective Tracker, Checkpoint saving, and Level Progression.
/// </summary>
public partial class LevelCampaignController : Node2D
{
	private sealed class ObjectiveEntry
	{
		public string Key;
		public string Label;
		public int Current;
		public int Target;
		public bool Done => Current >= Target;
	}

	[Export(PropertyHint.Range, "1,5,1")]
	public int LevelNumber { get; set; } = 1;

	private PackedScene _slimeScene;
	private PackedScene _knightScene;
	private PackedScene _magnifierScene;
	private PackedScene _firewallScene;
	private PackedScene _programmerScene;
	private PackedScene _mouseCursorScene;
	private PackedScene _chatGbdScene;
	private PackedScene _lightSourceScene;

	private CampaignHud _hud;
	private LevelExitPortal _exitPortal;
	private PlayerMovement _player;
	private PlayerHealth _playerHealth;
	private PlayerCombat _playerCombat;

	private readonly List<ObjectiveEntry> _objectives = new();
	private readonly List<InteractiveTaskNode> _activeTasks = new();
	private readonly HashSet<Node> _activatedCheckpoints = new();

	private ChatGbdBoss _chatBoss;
	private AudioStreamPlayer _musicPlayer;

	private double _elapsedSeconds;
	private float _levelFallDeathY = 360.0f;
	private bool _levelCleared;
	private bool _portalUnlockedToastShown;
	private string _epilogueLine = "";

	public override void _Ready()
	{
		LoadScenes();

		_hud = new CampaignHud();
		AddChild(_hud);
		_hud.DialogueFinished += OnBlockingDialogueFinished;
		_hud.NextLevelRequested += OnNextLevelRequested;
		_hud.RestartLevelRequested += OnRestartLevelRequested;

		SetupLevelMusic();

		// Build level content after scene tree is settled so physics raycasts see TileMapLayers!
		CallDeferred(nameof(SetupLevelDeferred));
	}

	private void SetupLevelMusic()
	{
		_musicPlayer = new AudioStreamPlayer
		{
			Name = "LevelMusicPlayer",
			Bus = AudioSettings.Music,
			ProcessMode = ProcessModeEnum.Always,
			VolumeDb = -10.0f
		};
		AddChild(_musicPlayer);
		_musicPlayer.Finished += () =>
		{
			if (GodotObject.IsInstanceValid(_musicPlayer) && _musicPlayer.Stream != null)
			{
				_musicPlayer.Play();
			}
		};

		PlayMusicTrack("res://assets/audio/GamePlay.mp3");
	}

	private void PlayMusicTrack(string resPath)
	{
		if (_musicPlayer == null)
		{
			return;
		}
		AudioStream stream = GD.Load<AudioStream>(resPath);
		if (stream == null)
		{
			return;
		}
		if (stream is AudioStreamMP3 mp3)
		{
			mp3.Loop = true;
		}
		else if (stream is AudioStreamWav wav)
		{
			wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
			wav.LoopBegin = 0;
			wav.LoopEnd = wav.Data.Length / 4;
		}
		_musicPlayer.Stream = stream;
		_musicPlayer.Play();
	}

	private void LoadScenes()
	{
		_slimeScene = GD.Load<PackedScene>("res://scenes/enemies/SlimeEnemy.tscn");
		_knightScene = GD.Load<PackedScene>("res://scenes/enemies/KnightEnemy.tscn");
		_magnifierScene = GD.Load<PackedScene>("res://scenes/enemies/MagnifierEnemy.tscn");
		_firewallScene = GD.Load<PackedScene>("res://scenes/enemies/FirewallEnemy.tscn");
		_programmerScene = GD.Load<PackedScene>("res://scenes/enemies/ProgrammerEnemy.tscn");
		_mouseCursorScene = GD.Load<PackedScene>("res://scenes/enemies/MouseCursorEnemy.tscn");
		_chatGbdScene = GD.Load<PackedScene>("res://scenes/enemies/ChatGbdBoss.tscn");
		_lightSourceScene = GD.Load<PackedScene>("res://scenes/environment/LightSource.tscn");
	}

	private void SetupLevelDeferred()
	{
		FindPlayerReferences();

		// Wire any pre-existing LightSources in the scene as checkpoints too
		foreach (Node node in GetTree().GetNodesInGroup("light_source"))
		{
			WireCheckpointLight(node);
		}
		foreach (Node child in GetParent().GetChildren())
		{
			if (child is LightSource ls)
			{
				WireCheckpointLight(ls);
			}
		}

		switch (LevelNumber)
		{
			case 1: BuildLevel1(); break;
			case 2: BuildLevel2(); break;
			case 3: BuildLevel3(); break;
			case 4: BuildLevel4(); break;
			case 5: BuildLevel5(); break;
			default: BuildLevel1(); break;
		}

		RefreshObjectivesUi();
	}

	private void FindPlayerReferences()
	{
		Node playerNode = GetTree().GetFirstNodeInGroup("player");
		if (playerNode == null)
		{
			foreach (Node child in GetParent().GetChildren())
			{
				if (child is PlayerMovement pm)
				{
					playerNode = pm;
					break;
				}
			}
		}

		_player = playerNode as PlayerMovement;
		if (_player != null)
		{
			_playerHealth = _player.GetNodeOrNull<PlayerHealth>("PlayerHealth");
			_playerCombat = _player.GetNodeOrNull<PlayerCombat>("PlayerCombat");

			if (_playerHealth != null)
			{
				_playerHealth.PlayerDied += OnPlayerDied;
				_playerHealth.PlayerRespawned += OnPlayerRespawned;
			}
		}
	}

	public override void _Process(double delta)
	{
		if (!_levelCleared && !(_hud?.IsBlockingDialogue ?? false) && !GetTree().Paused)
		{
			_elapsedSeconds += delta;
		}

		RefreshObjectivesUi();
	}

	private void SetPlayerControlsEnabled(bool enabled)
	{
		if (_player != null)
		{
			_player.InputEnabled = enabled;
			if (!enabled)
			{
				_player.Velocity = Vector2.Zero;
			}
		}
		if (_playerCombat != null)
		{
			_playerCombat.CombatEnabled = enabled;
		}
	}

	private void StartBlockingStory(params CampaignHud.DialogueLine[] lines)
	{
		SetPlayerControlsEnabled(false);
		_hud?.StartDialogueSequence(lines, blocking: true);
	}

	private void OnBlockingDialogueFinished()
	{
		if (_levelCleared)
		{
			ShowLevelCompleteOverlay();
			return;
		}

		SetPlayerControlsEnabled(true);
	}

	private void OnPlayerDied()
	{
		_hud?.ShowToast("Patch V1.0.1 deleted you... Respawning at Checkpoint!", new Color(1.0f, 0.45f, 0.55f, 1.0f), 2.2f);
	}

	private void OnPlayerRespawned(Vector2 pos)
	{
		_hud?.ShowToast("Glitch restored!", new Color(0.75f, 0.52f, 1.0f, 1.0f), 1.8f);
	}

	// =========================================================================
	// LEVEL 1: Slimes & Knights — "Sector 01: Cache Woods"
	// =========================================================================
	private void BuildLevel1()
	{
		ConfigurePlayerBounds(fallDeathY: 260.0f);
		_epilogueLine = "Sector 01 corrupted! The system is alerting the Debug Magnifiers in Sector 02.";

		AddObjective("terminals", "Hack Cache Terminals [E]", 3);
		AddObjective("knights", "Defeat Antivirus Knights", 2);

		// Healing Checkpoint Lamps across the 3900 px forest
		SpawnCheckpointLamp(1024, -16);
		SpawnCheckpointLamp(2200, -16);
		SpawnCheckpointLamp(3180, -16);

		// Slimes (4)
		SpawnGroundEnemy(_slimeScene, 520, -16, null);
		SpawnGroundEnemy(_slimeScene, 1376, -16, null);
		SpawnGroundEnemy(_slimeScene, 1952, -48, null);
		SpawnGroundEnemy(_slimeScene, 2752, -16, null);

		// Knights (3)
		SpawnGroundEnemy(_knightScene, 1060, -16, "knights");
		SpawnGroundEnemy(_knightScene, 2320, -32, "knights");
		SpawnGroundEnemy(_knightScene, 3480, -16, "knights");

		// 3 Interactive Hacking Terminals (opens directional arrow minigame!)
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 1208, -64, true, "[E] Hack Cache", "CACHE HACKED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 2360, -32, true, "[E] Hack Cache", "CACHE HACKED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 3408, -16, true, "[E] Hack Cache", "CACHE HACKED!");

		// Story Trigger near first Knight
		SpawnStoryTrigger(860, -40, "GLITCH", "Watch out: Antivirus Knights! Their shields block frontal shots — hit them 3 times to Guard Break, or jump behind them!");

		// Exit Portal at right end plateau
		SpawnExitPortal(3888, -16);

		StartBlockingStory(
			new CampaignHud.DialogueLine("SYSTEM V1.0.1", "Update started: Rogue bug 'Glitch' detected in Cache Woods. Initiating deletion."),
			new CampaignHud.DialogueLine("GLITCH", "Another patch?! Not on my watch! Controls: [A/D] Move, [W/Space] Jump, [Arrow Keys] Shoot."),
			new CampaignHud.DialogueLine("GLITCH", "I'll hack 3 Cache Terminals with [E], take down 2 Knights, and escape through the Exit Portal on the right! Lamps heal & save.")
		);
	}

	// =========================================================================
	// LEVEL 2: Knights & Magnifiers — "Sector 02: Diagnostic Cliffs"
	// =========================================================================
	private void BuildLevel2()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "The Debug Magnifiers are blind! Ahead lies the FIREWALL FORTRESS blocking the way to the Programmers.";

		AddObjective("crystals", "Destroy Diagnostic Crystals", 3);
		AddObjective("magnifiers", "Eliminate Debug Magnifiers", 2);

		// Checkpoints
		SpawnCheckpointLamp(72, 0);
		SpawnCheckpointLamp(1088, 0);
		SpawnCheckpointLamp(1960, 0);
		SpawnCheckpointLamp(3380, 0);

		// Knights (3)
		SpawnGroundEnemy(_knightScene, 544, 0, null);
		SpawnGroundEnemy(_knightScene, 1416, 0, null);
		SpawnGroundEnemy(_knightScene, 2240, 0, null);

		// Magnifiers (4) evenly distributed across Level 2's cliffs & arenas at hittable hover heights
		SpawnAirEnemy(_magnifierScene, 904, -92, "magnifiers");
		SpawnAirEnemy(_magnifierScene, 1460, -48, "magnifiers");
		SpawnAirEnemy(_magnifierScene, 2160, -48, "magnifiers");
		SpawnAirEnemy(_magnifierScene, 3640, -48, "magnifiers");

		// 3 Shootable Diagnostic Crystals
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 904, -48, true, "Shoot Crystal!", "SHATTERED!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 2160, 0, true, "Shoot Crystal!", "SHATTERED!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 3560, 0, true, "Shoot Crystal!", "SHATTERED!", hp: 3);

		// Story Triggers
		SpawnStoryTrigger(740, -40, "GLITCH", "A Debug Magnifier! Jump over its laser beam or shoot it while it charges for 2x CRACKED LENS crit damage!");
		SpawnStoryTrigger(3280, -30, "SYSTEM V1.0.1", "Alert: Final diagnostic station before the Firewall. All units to maximum output!");

		SpawnExitPortal(3940, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("SYSTEM V1.0.1", "Sector 02 active: Debug Magnifiers and Knight Guards are scanning the cliffs for the bug."),
			new CampaignHud.DialogueLine("GLITCH", "Shoot all 3 Diagnostic Crystals with the arrow keys and take out at least 2 Magnifiers to open the Exit Portal!")
		);
	}

	// =========================================================================
	// LEVEL 3: Firewall + Glitched Knights & Slimes — "Sector 03: Firewall Fortress"
	// =========================================================================
	private void BuildLevel3()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "The Main Firewall burned out! The path up to the Code Clouds of the Programmers & Mouse Cursors is open!";

		AddObjective("cores", "Destroy Cooling Cores", 3);
		AddObjective("firewall_boss", "Destroy Main Firewall", 1);

		// Checkpoints (including one right outside the final boss arena!)
		SpawnCheckpointLamp(120, 0);
		SpawnCheckpointLamp(1380, 0);
		SpawnCheckpointLamp(2464, 32);
		SpawnCheckpointLamp(3180, 32);

		// Glitched Slimes & Glitched Knights guarding the Firewall approaches!
		SpawnGroundEnemy(_slimeScene, 520, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 980, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1220, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 2240, 32, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 2600, 32, null, e => e.IsGlitched = true);

		// Mid-level 2-Segment Firewall Outpost
		SpawnGroundEnemy(_firewallScene, 1820, 0, null, enemy =>
		{
			if (enemy is FirewallEnemy miniFw)
			{
				miniFw.SegmentCount = 2;
				miniFw.HpPerSegment = 7;
				miniFw.DetectionRange = 240.0f;
			}
		});

		// Final 4-Segment FIREWALL BOSS in the wide end arena
		SpawnGroundEnemy(_firewallScene, 3600, 32, "firewall_boss", enemy =>
		{
			if (enemy is FirewallEnemy bossFw)
			{
				bossFw.SegmentCount = 4;
				bossFw.HpPerSegment = 11;
				bossFw.DetectionRange = 340.0f;
			}
		});

		// 3 Shootable Cooling Cores along the bridge gauntlet
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 736, -48, true, "Cooling Core!", "OVERHEATED!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 1460, 0, true, "Cooling Core!", "OVERHEATED!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 2800, 32, true, "Cooling Core!", "OVERHEATED!", hp: 3);

		// Story Triggers
		SpawnStoryTrigger(1620, -20, "FIREWALL", "OUTPOST ACTIVE! Jump over the flame waves and destroy my mini-turrets!");
		SpawnStoryTrigger(3130, 0, "FIREWALL", "MAIN FIREWALL ONLINE! 4 Segments — Fire Rain & Flame Walls engaged!");

		SpawnExitPortal(3740, 32);

		StartBlockingStory(
			new CampaignHud.DialogueLine("FIREWALL", "ACCESS DENIED! Sector 03 is under lockdown — even the Glitched Knights & Slimes obey my command!"),
			new CampaignHud.DialogueLine("GLITCH", "Whoa, it's hot in here — and those Glitched guards are way faster! First blow up 3 Cooling Cores, then dismantle the Main Firewall!")
		);
	}

	// =========================================================================
	// LEVEL 4: Programmers & Mouse Cursors — "Sector 04: Code Clouds"
	// (2-tier vertical climb: Lower Deck right -> Staircase up -> Sky Deck left!)
	// =========================================================================
	private void BuildLevel4()
	{
		ConfigurePlayerBounds(fallDeathY: 260.0f);
		_epilogueLine = "All Patch Compilers sabotaged! In desperation, the Developer just opened their ultimate weapon in the Core: ChatGBD!";

		AddObjective("shards", "Collect Bug Shards", 3);
		AddObjective("compilers", "Hack Patch Compilers [E]", 2);
		AddObjective("devs", "Defeat Programmers", 3);
		AddObjective("cursors", "Eliminate Mouse Cursors", 1);

		// Checkpoints along the lower deck, base of staircase, and upper sky-deck
		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(800, -64);
		SpawnCheckpointLamp(1888, 16);
		SpawnCheckpointLamp(2144, -528);
		SpawnCheckpointLamp(1560, -576);

		// 6 Programmers guarding lower islands & upper sky-deck plateaus
		SpawnGroundEnemy(_programmerScene, 360, -48, "devs");
		SpawnGroundEnemy(_programmerScene, 940, -64, "devs");
		SpawnGroundEnemy(_programmerScene, 1260, -32, "devs");
		SpawnGroundEnemy(_programmerScene, 2048, 16, "devs");
		SpawnGroundEnemy(_programmerScene, 2280, -528, "devs");
		SpawnGroundEnemy(_programmerScene, 816, -592, "devs");

		// 2 Mouse Cursors patrolling the Lower & Upper Cloud Arenas
		SpawnAirEnemy(_mouseCursorScene, 920, -124, "cursors");
		SpawnAirEnemy(_mouseCursorScene, 1450, -640, "cursors");

		// 3 Floating Bug-Shard Orbs (Lower Deck, Staircase Midpoint, Upper Crown)
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 624, -108, false, "Bug Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 2072, -334, false, "Bug Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 1152, -692, false, "Bug Shard", "COLLECTED!");

		// 2 Interactive Patch-Compilers to hack with [E] (Lower Arena B & Upper Center Arena)
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "compilers", 1160, -32, true, "[E] Hack Compiler", "SABOTAGED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "compilers", 1440, -576, true, "[E] Hack Compiler", "SABOTAGED!");

		// Story Trigger at the foot of the cloud staircase
		SpawnStoryTrigger(2100, -10, "PROGRAMMER", "It's climbing to the upper cloud servers! Deploy the Mouse Cursors — watch out for 'invert()' & 'float()'!");

		// Exit Portal on the final upper-west summit plateau (X = 512..704, Y = -592)
		SpawnExitPortal(568, -592);

		StartBlockingStory(
			new CampaignHud.DialogueLine("PROGRAMMER", "Hey!! Who merged this bug into the production branch?! Cursors out, select and delete it!"),
			new CampaignHud.DialogueLine("GLITCH", "Programmers AND Mouse Cursors! Climb all the way to the upper Code Clouds and watch out for code debuffs!"),
			new CampaignHud.DialogueLine("GLITCH", "Collect 3 Bug Shards, hack 2 Patch Compilers [E], defeat 3 Programmers, and take out at least 1 Mouse Cursor!")
		);
	}

	// =========================================================================
	// LEVEL 5: FINAL BOSS — "Sector 05: ChatGBD System Core"
	// =========================================================================
	private void BuildLevel5()
	{
		ConfigurePlayerBounds(fallDeathY: 290.0f);
		_epilogueLine = "ChatGBD hit its Free Token Limit! Glitch lives on — as an official Feature!";

		AddObjective("chatgbd_boss", "Defeat ChatGBD", 1);

		// Two flank healing checkpoints so the player can recover between boss phases
		SpawnCheckpointLamp(352, -16);
		SpawnCheckpointLamp(992, -16);

		// Spawn Final Boss: ChatGBD ("Generative Bug Destroyer")
		Node world = GetParent();
		if (_chatGbdScene != null && world != null)
		{
			_chatBoss = _chatGbdScene.Instantiate<ChatGbdBoss>();
			_chatBoss.BossMaxHpOverride = 48;
			_chatBoss.IsProMode = false;
			_chatBoss.Position = new Vector2(704.0f, -108.0f);
			_chatBoss.SetArenaBounds(new Vector2(300.0f, -156.0f), new Vector2(1060.0f, -44.0f));
			world.AddChild(_chatBoss);
			_chatBoss.GlobalPosition = new Vector2(704.0f, -108.0f);

			_chatBoss.PromptMessageEmitted += (speaker, text) => _hud?.ShowRadioMessage(speaker, text);
			_chatBoss.Defeated += OnFinalBossDefeated;
		}

		StartBlockingStory(
			new CampaignHud.DialogueLine("Developer", "Nothing worked... My last hope: ChatGBD! Please delete this bug for me!!"),
			new CampaignHud.DialogueLine("ChatGBD", "Hello! As an AI Bug Destroyer, I would be delighted to delete 'Glitch' with massively overengineered prompts!"),
			new CampaignHud.DialogueLine("GLITCH", "Tips: Pop its Thought Bubbles when it shields & heals! When it types an Ultra Prompt, shoot the Prompt Box—or gamble and rush ChatGBD down!")
		);
	}

	private void OnFinalBossDefeated()
	{
		IncrementObjective("chatgbd_boss");
		CompleteCurrentLevel();
	}

	// =========================================================================
	// SPAWN & OBJECTIVE HELPERS
	// =========================================================================
	private void ConfigurePlayerBounds(float fallDeathY)
	{
		_levelFallDeathY = fallDeathY;
		if (_playerHealth != null)
		{
			_playerHealth.FallDeathY = fallDeathY;
		}
	}

	private void AddObjective(string key, string label, int target)
	{
		_objectives.Add(new ObjectiveEntry
		{
			Key = key,
			Label = label,
			Current = 0,
			Target = Mathf.Max(1, target)
		});
	}

	private void IncrementObjective(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}

		ObjectiveEntry entry = _objectives.Find(o => o.Key == key);
		if (entry == null || entry.Done)
		{
			return;
		}

		entry.Current = Mathf.Min(entry.Target, entry.Current + 1);

		if (entry.Done)
		{
			_hud?.ShowToast($"TASK COMPLETE: {entry.Label}!", new Color(0.48f, 1.0f, 0.72f, 1.0f), 2.8f);
		}
		else
		{
			_hud?.ShowToast($"{entry.Label}: {entry.Current}/{entry.Target}", new Color(0.85f, 0.72f, 1.0f, 1.0f), 2.0f);
		}

		CheckPortalUnlock();
	}

	private bool AreAllObjectivesDone()
	{
		foreach (ObjectiveEntry o in _objectives)
		{
			if (!o.Done)
			{
				return false;
			}
		}
		return true;
	}

	private void CheckPortalUnlock()
	{
		if (_exitPortal == null || _exitPortal.IsUnlocked)
		{
			return;
		}

		if (AreAllObjectivesDone())
		{
			_exitPortal.SetUnlocked(true);
			if (!_portalUnlockedToastShown)
			{
				_portalUnlockedToastShown = true;
				_hud?.ShowToast("ALL TASKS COMPLETE! EXIT PORTAL OPEN!", new Color(0.48f, 1.0f, 0.92f, 1.0f), 4.0f);
				_hud?.ShowRadioMessage("GLITCH", "Done! The Exit Portal is wide open — let's get out of here!");
			}
		}
	}

	private EnemyBase SpawnGroundEnemy(PackedScene scene, float x, float hintY, string objectiveKey, System.Action<EnemyBase> configureBeforeAdd = null)
	{
		if (scene == null)
		{
			return null;
		}

		Node world = GetParent();
		if (world == null)
		{
			return null;
		}

		float groundY = SnapToFloorY(x, hintY);
		var enemy = scene.Instantiate<EnemyBase>();
		enemy.Position = new Vector2(x, groundY);
		configureBeforeAdd?.Invoke(enemy);
		world.AddChild(enemy);
		enemy.GlobalPosition = new Vector2(x, groundY);
		enemy.ConfigureFallBounds(_levelFallDeathY, 240.0f);

		if (!string.IsNullOrEmpty(objectiveKey))
		{
			enemy.Defeated += () => IncrementObjective(objectiveKey);
		}

		return enemy;
	}

	private EnemyBase SpawnAirEnemy(PackedScene scene, float x, float y, string objectiveKey)
	{
		if (scene == null)
		{
			return null;
		}

		Node world = GetParent();
		if (world == null)
		{
			return null;
		}

		var enemy = scene.Instantiate<EnemyBase>();
		Vector2 spawnPos = new Vector2(x, y);
		enemy.Position = spawnPos;
		world.AddChild(enemy);
		enemy.GlobalPosition = spawnPos;
		enemy.ConfigureFallBounds(_levelFallDeathY, 0.0f);

		if (enemy is MagnifierEnemy mag)
		{
			mag.SetHomePosition(spawnPos);
		}

		if (!string.IsNullOrEmpty(objectiveKey))
		{
			enemy.Defeated += () => IncrementObjective(objectiveKey);
		}

		return enemy;
	}

	private void SpawnCheckpointLamp(float x, float hintY)
	{
		if (_lightSourceScene == null)
		{
			return;
		}

		Node world = GetParent();
		if (world == null)
		{
			return;
		}

		float groundY = SnapToFloorY(x, hintY);
		var lamp = _lightSourceScene.Instantiate<LightSource>();
		world.AddChild(lamp);
		lamp.GlobalPosition = new Vector2(x, groundY);
		WireCheckpointLight(lamp);
	}

	private void WireCheckpointLight(Node lightNode)
	{
		if (lightNode is not Area2D area)
		{
			return;
		}

		area.BodyEntered += (Node2D body) =>
		{
			if (body == null || !body.IsInGroup("player") || _playerHealth == null)
			{
				return;
			}

			if (_activatedCheckpoints.Add(lightNode))
			{
				_playerHealth.SetSpawnPoint(area.GlobalPosition + new Vector2(0.0f, -18.0f));
				_hud?.ShowToast("CHECKPOINT ACTIVATED (Light heals you!)", new Color(1.0f, 0.90f, 0.45f, 1.0f), 2.4f);
			}
		};
	}

	private InteractiveTaskNode SpawnInteractiveTask(
		InteractiveTaskNode.TaskMode mode,
		string taskKey,
		float x,
		float hintY,
		bool snapToFloor,
		string prompt,
		string doneText,
		int hp = 3,
		float hackDuration = 0.85f)
	{
		Node world = GetParent();
		if (world == null)
		{
			return null;
		}

		float y = snapToFloor ? SnapToFloorY(x, hintY) : hintY;
		var task = new InteractiveTaskNode();
		task.Configure(mode, taskKey, prompt, doneText, hp, hackDuration);
		world.AddChild(task);
		task.GlobalPosition = new Vector2(x, y);
		task.TaskCompleted += (_, key) => IncrementObjective(key);
		_activeTasks.Add(task);
		return task;
	}

	private void SpawnStoryTrigger(float x, float y, string speaker, string message)
	{
		Node world = GetParent();
		if (world == null)
		{
			return;
		}

		var trigger = new StoryTriggerZone();
		trigger.Configure(speaker, message, new Vector2(44.0f, 220.0f), blocking: false);
		world.AddChild(trigger);
		trigger.GlobalPosition = new Vector2(x, y);
		trigger.StoryTriggered += (spk, msg, blocking) =>
		{
			if (blocking)
			{
				StartBlockingStory(new CampaignHud.DialogueLine(spk, msg));
			}
			else
			{
				_hud?.ShowRadioMessage(spk, msg);
			}
		};
	}

	private void SpawnExitPortal(float x, float hintY)
	{
		Node world = GetParent();
		if (world == null)
		{
			return;
		}

		float groundY = SnapToFloorY(x, hintY);
		_exitPortal = new LevelExitPortal();
		world.AddChild(_exitPortal);
		_exitPortal.GlobalPosition = new Vector2(x, groundY);
		_exitPortal.PortalEntered += CompleteCurrentLevel;
		CheckPortalUnlock();
	}

	private float SnapToFloorY(float x, float hintY)
	{
		PhysicsDirectSpaceState2D space = GetWorld2D()?.DirectSpaceState;
		if (space == null)
		{
			return hintY;
		}

		var exclude = new Godot.Collections.Array<Rid>();
		foreach (Node n in GetTree().GetNodesInGroup("player"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}
		foreach (Node n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}

		var query = PhysicsRayQueryParameters2D.Create(
			new Vector2(x, hintY - 44.0f),
			new Vector2(x, hintY + 84.0f),
			1u
		);
		query.Exclude = exclude;
		query.CollideWithAreas = false;
		query.CollideWithBodies = true;

		var hit = space.IntersectRay(query);
		if (hit.Count > 0 && hit.TryGetValue("position", out Variant posVar))
		{
			return posVar.AsVector2().Y;
		}

		return hintY;
	}

	private void CompleteCurrentLevel()
	{
		if (_levelCleared)
		{
			return;
		}

		_levelCleared = true;
		SetPlayerControlsEnabled(false);

		if (LevelNumber == 5)
		{
			StartBlockingStory(
				new CampaignHud.DialogueLine("ChatGBD", "I'm sorry, I cannot continue this conversation... [FREE TOKEN LIMIT REACHED]"),
				new CampaignHud.DialogueLine("Developer", "NOOO!! My Pro subscription expired!! The bug is shipping in the release!!"),
				new CampaignHud.DialogueLine("GLITCH", "Haha! 'It's not a bug, it's a feature!' The system belongs to us now!")
			);
		}
		else
		{
			ShowLevelCompleteOverlay();
		}
	}

	private void ShowLevelCompleteOverlay()
	{
		var global = Global.Instance;
		bool isNewBest = global != null && global.CompleteLevel(LevelNumber, _elapsedSeconds);
		double? best = global != null && global.LevelTimes.TryGetValue(LevelNumber, out double? val) ? val : _elapsedSeconds;

		_hud?.ShowLevelComplete(
			LevelNumber,
			_elapsedSeconds,
			best,
			isNewBest,
			_epilogueLine,
			isFinalVictory: LevelNumber >= 5
		);
	}

	private void OnNextLevelRequested()
	{
		if (LevelNumber >= 5)
		{
			Global.Instance?.LoadLevel(1);
		}
		else
		{
			Global.Instance?.LoadLevel(LevelNumber + 1);
		}
	}

	private void OnRestartLevelRequested()
	{
		Global.Instance?.LoadLevel(LevelNumber);
	}

	private void RefreshObjectivesUi()
	{
		if (_hud == null)
		{
			return;
		}

		var sb = new StringBuilder();
		foreach (ObjectiveEntry o in _objectives)
		{
			string mark = o.Done ? "[X]" : "[ ]";
			sb.AppendLine($"{mark} {o.Label} ({o.Current}/{o.Target})");
		}
		if (_exitPortal != null)
		{
			string portalMark = _exitPortal.IsUnlocked ? ">>>" : "[ ]";
			sb.Append($"{portalMark} Reach the Exit Portal");
		}

		string compass = BuildCompassHint();
		_hud.UpdateTracker(Global.GetLevelDisplayName(LevelNumber), _elapsedSeconds, sb.ToString().TrimEnd(), compass);
	}

	private string BuildCompassHint()
	{
		if (_player == null)
		{
			return "";
		}

		Vector2? targetPos = null;
		string targetLabel = "Target";

		// 1. Point to nearest incomplete InteractiveTaskNode first
		float bestDist = float.MaxValue;
		foreach (InteractiveTaskNode task in _activeTasks)
		{
			if (GodotObject.IsInstanceValid(task) && !task.IsCompleted)
			{
				float d = _player.GlobalPosition.DistanceTo(task.GlobalPosition);
				if (d < bestDist)
				{
					bestDist = d;
					targetPos = task.GlobalPosition;
					targetLabel = "Task";
				}
			}
		}

		// 2. Otherwise point to unlocked Exit Portal
		if (targetPos == null && _exitPortal != null && GodotObject.IsInstanceValid(_exitPortal))
		{
			targetPos = _exitPortal.GlobalPosition;
			targetLabel = _exitPortal.IsUnlocked ? "EXIT PORTAL" : "Portal";
		}

		if (targetPos == null)
		{
			return "";
		}

		Vector2 delta = targetPos.Value - _player.GlobalPosition;
		int meters = Mathf.RoundToInt(delta.Length() / 16.0f);
		if (meters <= 2)
		{
			return "";
		}

		string arrow = delta.X >= 18.0f ? "->" : (delta.X <= -18.0f ? "<-" : (delta.Y < 0.0f ? "^" : "v"));
		return $"{arrow} {targetLabel} ({meters}m)";
	}
}
