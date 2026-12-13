using Godot;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Orchestrates campaign levels 1 through 5, including enemy spawns, tasks, checkpoints, story dialogue, and progression.
/// </summary>
public partial class LevelCampaignController : Node2D
{
	/// <summary>
	/// Tracks progress for a single level objective.
	/// </summary>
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
	private int _deathCount;
	private float _levelFallDeathY = 360.0f;
	private bool _levelCleared;
	private bool _portalUnlockedToastShown;
	private string _epilogueLine = "";

	/// <summary>
	/// Initializes scenes, HUD callbacks, music, and deferred level setup.
	/// </summary>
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

	/// <summary>
	/// Creates the looping music player and starts the gameplay track.
	/// </summary>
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

		PlayMusicTrack("res://assets/audio/music/GamePlay.mp3");
	}

	/// <summary>
	/// Loads and plays a looping music track from the specified resource path.
	/// </summary>
	/// <param name="resPath">Resource path to the audio stream.</param>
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

	/// <summary>
	/// Loads packed scenes for enemies and checkpoint lamps.
	/// </summary>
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

	/// <summary>
	/// Wires player and existing checkpoints, then builds the active campaign level.
	/// </summary>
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

	/// <summary>
	/// Locates player movement, health, and combat components and connects death and respawn events.
	/// </summary>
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

	/// <summary>
	/// Advances the level timer during active gameplay and refreshes the objective tracker.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		if (!_levelCleared && !(_hud?.IsBlockingDialogue ?? false) && !GetTree().Paused)
		{
			_elapsedSeconds += delta;
		}

		RefreshObjectivesUi();
	}

	/// <summary>
	/// Enables or disables player movement and combat input.
	/// </summary>
	/// <param name="enabled">Whether player controls should be active.</param>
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

	/// <summary>
	/// Pauses player controls and plays a blocking dialogue sequence.
	/// </summary>
	/// <param name="lines">Dialogue lines to present in order.</param>
	private void StartBlockingStory(params CampaignHud.DialogueLine[] lines)
	{
		SetPlayerControlsEnabled(false);
		_hud?.StartDialogueSequence(lines, blocking: true);
	}

	/// <summary>
	/// Restores player controls after blocking dialogue ends if the level is not yet cleared.
	/// </summary>
	private void OnBlockingDialogueFinished()
	{
		if (!_levelCleared)
			SetPlayerControlsEnabled(true);
	}

	/// <summary>
	/// Increments the death counter and displays a respawn notification toast.
	/// </summary>
	private void OnPlayerDied()
	{
		_deathCount++;
		_hud?.ShowToast($"Deletion attempt! (Deaths: {_deathCount}) Respawning at Checkpoint...", new Color(1.0f, 0.45f, 0.55f, 1.0f), 2.2f);
	}

	/// <summary>
	/// Displays a toast notification when the player respawns.
	/// </summary>
	/// <param name="pos">World position where the player respawned.</param>
	private void OnPlayerRespawned(Vector2 pos)
	{
		_hud?.ShowToast("Unfinished moth restored!", new Color(0.75f, 0.52f, 1.0f, 1.0f), 1.8f);
	}

	// =========================================================================
	// LEVEL 1: Slimes & Knights — "Act 01: Fantasy Woods"
	// =========================================================================
	/// <summary>
	/// Builds campaign level 1 with slimes, knights, cache terminals, checkpoints, and story triggers.
	/// </summary>
	private void BuildLevel1()
	{
		ConfigurePlayerBounds(fallDeathY: 260.0f);
		_epilogueLine = "The game has noticed the moth! Reality begins to corrupt as Debuggers awaken in the cliffs ahead.";

		AddObjective("terminals", "Hack Cache Terminals [E]", 3);
		AddObjective("knights", "Defeat Fantasy Knights", 2);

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

		// Story Trigger near first Knight — the game first starts noticing the unfinished moth!
		SpawnStoryTrigger(860, -40, "GAME SYSTEM", "[ANOMALY] Unfinished moth entity spotted in Fantasy Woods... Wait — who left this in the final game?! Tip: 3 hits break a Knight's shield!");

		// Exit Portal at right end plateau
		SpawnExitPortal(3888, -16);

		StartBlockingStory(
			new CampaignHud.DialogueLine("NARRATOR", "In an ordinary fantasy game world, a small unfinished moth exists — a leftover from development that somehow made it into the final game."),
			new CampaignHud.DialogueLine("MOTH", "Everything looks like a normal fantasy forest, yet I was never supposed to be here... Controls: [A/D] Move, [W/Space] Jump, [Arrow Keys] Shoot."),
			new CampaignHud.DialogueLine("MOTH", "Let's explore, unlock 3 Cache Terminals with [E], get past 2 Knights, and open the portal ahead! Lamps heal & save.")
		);
	}

	// =========================================================================
	// LEVEL 2: Knights & Magnifiers — "Act 02: Corrupted Cliffs"
	// =========================================================================
	/// <summary>
	/// Builds campaign level 2 with knights, magnifiers, diagnostic crystals, checkpoints, and story triggers.
	/// </summary>
	private void BuildLevel2()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "The Debuggers failed to delete you! Corruption deepens as massive Firewalls lock down the next area.";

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
		SpawnStoryTrigger(740, -40, "MOTH", "A Debugger Magnifier scanning for bugs! Jump over its beam — or shoot it while it charges for 2x CRACKED LENS crit damage!");
		SpawnStoryTrigger(3280, -30, "GAME SYSTEM", "Debuggers failing to eliminate the intruder! Escalating defenses — raising the Firewalls ahead!");

		SpawnExitPortal(3940, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("GAME SYSTEM", "WARNING: Unwanted moth entity confirmed! Corruption spreading across the fantasy world. Deploying Debuggers to erase the bug."),
			new CampaignHud.DialogueLine("MOTH", "The game is aware of me now and the world is starting to corrupt! Shatter 3 Diagnostic Crystals and defeat 2 Debuggers to unlock the portal!")
		);
	}

	// =========================================================================
	// LEVEL 3: Firewall + Glitched Knights & Slimes — "Act 03: Firewall Fortress"
	// =========================================================================
	/// <summary>
	/// Builds campaign level 3 with glitched enemies, firewall encounters, cooling cores, and checkpoints.
	/// </summary>
	private void BuildLevel3()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "The Main Firewall burned out! With automated defenses broken, the Developers themselves step into the game.";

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
		SpawnStoryTrigger(3130, 0, "FIREWALL", "MAIN FIREWALL ONLINE! 4 Segments of pure deletion — Fire Rain & Flame Walls engaged!");

		SpawnExitPortal(3740, 32);

		StartBlockingStory(
			new CampaignHud.DialogueLine("FIREWALL", "INTRUDER ALERT! World corruption critical — even the fantasy Knights & Slimes are glitched now. My Firewalls will burn this moth away!"),
			new CampaignHud.DialogueLine("MOTH", "Everything is corrupting faster — I won't let them delete me! Blow up 3 Cooling Cores and break through the Main Firewall!")
		);
	}

	// =========================================================================
	// LEVEL 4: Programmers & Mouse Cursors — "Act 04: Developer Clouds"
	// (2-tier vertical climb: Lower Deck right -> Staircase up -> Sky Deck left!)
	// =========================================================================
	/// <summary>
	/// Builds campaign level 4 with programmers, mouse cursors, bug shards, patch compilers, and checkpoints.
	/// </summary>
	private void BuildLevel4()
	{
		ConfigurePlayerBounds(fallDeathY: 260.0f);
		_epilogueLine = "Even the Developers couldn't stop you! Ahead lies the game's Central System — guarded by a powerful AI.";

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
		SpawnStoryTrigger(2100, -10, "DEVELOPER", "It's climbing straight toward the Central System! Deploy the Mouse Cursors — throw 'invert()' and 'float()' at it!");

		// Exit Portal on the final upper-west summit plateau (X = 512..704, Y = -592)
		SpawnExitPortal(568, -592);

		StartBlockingStory(
			new CampaignHud.DialogueLine("DEVELOPER", "Debuggers failed, Firewalls failed — we have to stop this unfinished moth ourselves! Grab your laptops and Cursors!"),
			new CampaignHud.DialogueLine("MOTH", "Now even the developers themselves are trying to erase me! Climb the corrupted Code Clouds toward the game's Central System!"),
			new CampaignHud.DialogueLine("MOTH", "Collect 3 Bug Shards, sabotage 2 Patch Compilers [E], defeat 3 Developers, and take out a Mouse Cursor!")
		);
	}

	// =========================================================================
	// LEVEL 5: FINAL BOSS — "Act 05: Central System Core"
	// =========================================================================
	/// <summary>
	/// Builds campaign level 5 featuring the ChatGBD final boss arena and flanking checkpoints.
	/// </summary>
	private void BuildLevel5()
	{
		ConfigurePlayerBounds(fallDeathY: 290.0f);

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
			new CampaignHud.DialogueLine("DEVELOPER", "Nothing worked... The moth reached the Central System! Powerful AI ChatGBD, delete this leftover bug for us!!"),
			new CampaignHud.DialogueLine("ChatGBD", "Central System AI online. Unfinished moth entity classified as an unwanted bug. Commencing total deletion!"),
			new CampaignHud.DialogueLine("MOTH", "I won't be deleted! Tip: Pop its Thought Bubbles when it shields & heals, and shoot the Ultra Prompt Box — or gamble and rush ChatGBD down!")
		);
	}

	/// <summary>
	/// Marks the final boss objective complete and finishes the level.
	/// </summary>
	private void OnFinalBossDefeated()
	{
		IncrementObjective("chatgbd_boss");
		CompleteCurrentLevel();
	}

	// =========================================================================
	// SPAWN & OBJECTIVE HELPERS
	// =========================================================================
	/// <summary>
	/// Sets the vertical fall-death threshold for the level and player health component.
	/// </summary>
	/// <param name="fallDeathY">World Y coordinate below which entities fall to their death.</param>
	private void ConfigurePlayerBounds(float fallDeathY)
	{
		_levelFallDeathY = fallDeathY;
		if (_playerHealth != null)
		{
			_playerHealth.FallDeathY = fallDeathY;
		}
	}

	/// <summary>
	/// Registers a new objective entry for the current level.
	/// </summary>
	/// <param name="key">Unique identifier for the objective.</param>
	/// <param name="label">Display label shown on the HUD.</param>
	/// <param name="target">Required completion count.</param>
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

	/// <summary>
	/// Increments progress on an objective by key, shows status toasts, and checks portal unlock status.
	/// </summary>
	/// <param name="key">Identifier of the objective to advance.</param>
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

	/// <summary>
	/// Checks whether every registered objective in the level is complete.
	/// </summary>
	/// <returns>True if all objectives have reached their targets; otherwise false.</returns>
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

	/// <summary>
	/// Unlocks the exit portal and notifies the player once all objectives are complete.
	/// </summary>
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
				_hud?.ShowRadioMessage("MOTH", "The way forward is unlocked! Let's reach the Exit Portal before deletion catches up!");
			}
		}
	}

	/// <summary>
	/// Spawns a ground enemy snapped to the floor and optionally links its defeat to an objective.
	/// </summary>
	/// <param name="scene">Packed scene of the enemy to instantiate.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	/// <param name="objectiveKey">Optional objective key incremented when the enemy is defeated.</param>
	/// <param name="configureBeforeAdd">Optional callback to configure the enemy before adding it to the scene tree.</param>
	/// <returns>The spawned enemy instance, or null if spawning failed.</returns>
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

	/// <summary>
	/// Spawns an airborne enemy at the given coordinates and optionally links its defeat to an objective.
	/// </summary>
	/// <param name="scene">Packed scene of the enemy to instantiate.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="y">Vertical spawn coordinate.</param>
	/// <param name="objectiveKey">Optional objective key incremented when the enemy is defeated.</param>
	/// <returns>The spawned enemy instance, or null if spawning failed.</returns>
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

	/// <summary>
	/// Spawns a healing checkpoint lamp snapped to the floor and connects its checkpoint trigger.
	/// </summary>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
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

	/// <summary>
	/// Connects a light area node so entering it saves the player's respawn point once.
	/// </summary>
	/// <param name="lightNode">Checkpoint light node to wire.</param>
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

	/// <summary>
	/// Spawns and configures an interactive task node tied to an objective.
	/// </summary>
	/// <param name="mode">Interaction mode for the task node.</param>
	/// <param name="taskKey">Objective key incremented on completion.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Vertical coordinate or raycast hint when floor-snapping.</param>
	/// <param name="snapToFloor">Whether to snap the task to the terrain floor.</param>
	/// <param name="prompt">Prompt label displayed before completion.</param>
	/// <param name="doneText">Feedback text shown upon completion.</param>
	/// <param name="hp">Hit points for shootable targets.</param>
	/// <param name="hackDuration">Hold duration in seconds for hackable terminals.</param>
	/// <returns>The spawned task node, or null if no parent world exists.</returns>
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

	/// <summary>
	/// Spawns a non-blocking story trigger zone that displays a radio dialogue line when entered.
	/// </summary>
	/// <param name="x">Horizontal world coordinate.</param>
	/// <param name="y">Vertical world coordinate.</param>
	/// <param name="speaker">Speaker name shown in the dialogue.</param>
	/// <param name="message">Dialogue text displayed on trigger.</param>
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

	/// <summary>
	/// Spawns the level exit portal snapped to the floor and binds level completion.
	/// </summary>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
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

	/// <summary>
	/// Raycasts downward near the hint height to find the solid floor surface Y coordinate.
	/// </summary>
	/// <param name="x">Horizontal world coordinate to test.</param>
	/// <param name="hintY">Approximate vertical coordinate around which to cast.</param>
	/// <returns>The detected floor Y coordinate, or the original hint height if no hit occurs.</returns>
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

	/// <summary>
	/// Marks the current level cleared, disables controls, and displays the completion overlay.
	/// </summary>
	private void CompleteCurrentLevel()
	{
		if (_levelCleared)
		{
			return;
		}

		_levelCleared = true;
		SetPlayerControlsEnabled(false);

		if (LevelNumber == 5)
			PlayMusicTrack("res://assets/audio/music/StartScreen.mp3");

		ShowLevelCompleteOverlay();
	}

	/// <summary>
	/// Records completion stats and shows the level-complete summary overlay on the HUD.
	/// </summary>
	private void ShowLevelCompleteOverlay()
	{
		var global = Global.Instance;
		bool isNewBest = global != null && global.CompleteLevel(LevelNumber, _elapsedSeconds, _deathCount);
		double? best = global != null && global.LevelTimes.TryGetValue(LevelNumber, out double? val) ? val : _elapsedSeconds;

		_hud?.ShowLevelComplete(
			LevelNumber,
			_elapsedSeconds,
			best,
			isNewBest,
			_epilogueLine,
			isFinalVictory: LevelNumber >= 5,
			deaths: _deathCount
		);
	}

	/// <summary>
	/// Loads the next campaign level or wraps back to level 1 after the final level.
	/// </summary>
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

	/// <summary>
	/// Reloads the current campaign level.
	/// </summary>
	private void OnRestartLevelRequested()
	{
		Global.Instance?.LoadLevel(LevelNumber);
	}

	/// <summary>
	/// Formats current objectives and compass guidance and updates the HUD tracker.
	/// </summary>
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
		_hud.UpdateTracker(Global.GetLevelDisplayName(LevelNumber), _elapsedSeconds, sb.ToString().TrimEnd(), compass, _deathCount);
	}

	/// <summary>
	/// Computes a directional distance hint pointing toward the nearest active task or exit portal.
	/// </summary>
	/// <returns>A formatted compass string, or an empty string if no distant target exists.</returns>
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
