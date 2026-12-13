using Godot;
using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Orchestrates hard-mode challenge levels X1 through X5 with ordered terminals, timed relays, security gates, upload zones, and boss gauntlets.
/// </summary>
public partial class HardLevelController : Node2D
{
	/// <summary>
	/// Tracks progress for a single hard-mode objective.
	/// </summary>
	private sealed class ObjectiveEntry
	{
		public string Key;
		public string Label;
		public int Current;
		public int Target;
		public bool Done => Current >= Target;
	}

	/// <summary>
	/// Holds runtime countdown state for a timed relay chain challenge.
	/// </summary>
	private sealed class TimedRelayState
	{
		public string ObjectiveKey;
		public List<InteractiveTaskNode> Nodes = new();
		public float TimeLimit;
		public float Remaining;
		public bool Running;
		public bool Completed;
	}

	[Export(PropertyHint.Range, "1,5,1")]
	public int HardLevelNumber { get; set; } = 1;

	// Global level ID for saving times/unlocks: 6..10 correspond to Hard Levels X1..X5
	private int GlobalLevelId => 5 + Mathf.Clamp(HardLevelNumber, 1, 5);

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
	private readonly List<UploadHoldZone> _activeUploadZones = new();
	private readonly HashSet<Node> _activatedCheckpoints = new();

	// Ordered sequence tracking
	private int _sequenceStep;

	// Timed relay challenge tracking
	private TimedRelayState _timedRelay;

	// Hard Level 1 Vault Lockdown state
	private SecurityLaserGate _lockGateLeft;
	private SecurityLaserGate _lockGateRight;
	private bool _lockdownTriggered;
	private bool _lockdownCompleted;
	private int _lockdownWave;
	private int _lockdownEnemiesAlive;

	// Hard Level 2 & 3 Security Gate state
	private SecurityLaserGate _sectorGate;
	private bool _outpostFirewallDead;

	// Hard Level 5 Omega Boss Gauntlet state
	private bool _omegaBossAwakened;
	private ChatGbdBoss _omegaChatBoss;
	private AudioStreamPlayer _musicPlayer;

	private double _elapsedSeconds;
	private int _deathCount;
	private float _levelFallDeathY = 300.0f;
	private bool _levelCleared;
	private bool _portalUnlockedToastShown;
	private string _epilogueLine = "";

	/// <summary>
	/// Initializes scenes, HUD callbacks, music, and deferred hard-level setup.
	/// </summary>
	public override void _Ready()
	{
		LoadScenes();

		_hud = new CampaignHud();
		AddChild(_hud);
		_hud.DialogueFinished += OnBlockingDialogueFinished;
		_hud.NextLevelRequested += OnNextLevelRequested;
		_hud.RestartLevelRequested += OnRestartLevelRequested;

		SetupHardLevelMusic();

		CallDeferred(nameof(SetupHardLevelDeferred));
	}

	/// <summary>
	/// Creates the looping music player and starts the gameplay track.
	/// </summary>
	private void SetupHardLevelMusic()
	{
		_musicPlayer = new AudioStreamPlayer
		{
			Name = "HardLevelMusicPlayer",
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
	/// Wires player references and builds the selected hard-mode level.
	/// </summary>
	private void SetupHardLevelDeferred()
	{
		FindPlayerReferences();

		switch (HardLevelNumber)
		{
			case 1: BuildHardLevel1(); break;
			case 2: BuildHardLevel2(); break;
			case 3: BuildHardLevel3(); break;
			case 4: BuildHardLevel4(); break;
			case 5: BuildHardLevel5(); break;
			default: BuildHardLevel1(); break;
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
	/// Advances level and relay timers, enforces vault lockdown re-entry, and refreshes the HUD.
	/// </summary>
	/// <param name="delta">Elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
		float dt = (float)delta;
		if (!_levelCleared && !(_hud?.IsBlockingDialogue ?? false) && !GetTree().Paused)
		{
			_elapsedSeconds += delta;
			UpdateTimedRelay(dt);

			// If player re-enters the X1 Vault after respawning outside, smoothly close the entrance gate again
			if (HardLevelNumber == 1 && _lockdownTriggered && !_lockdownCompleted
				&& _lockGateLeft != null && _lockGateLeft.IsOpen
				&& _player != null && _player.GlobalPosition.X >= 2680.0f)
			{
				_lockGateLeft.SetOpen(false);
				_hud?.ShowToast("LOCKDOWN RE-ENGAGED!", new Color(1.0f, 0.45f, 0.32f, 1.0f), 2.0f);
			}
		}

		RefreshObjectivesUi();
	}

	/// <summary>
	/// Counts down the active timed relay challenge and resets all relay nodes if time expires.
	/// </summary>
	/// <param name="dt">Elapsed frame time in seconds.</param>
	private void UpdateTimedRelay(float dt)
	{
		if (_timedRelay == null || !_timedRelay.Running || _timedRelay.Completed)
		{
			return;
		}

		_timedRelay.Remaining -= dt;
		if (_timedRelay.Remaining <= 0.0f)
		{
			// Time expired! Reset all relays in this chain!
			_timedRelay.Running = false;
			_timedRelay.Remaining = _timedRelay.TimeLimit;
			foreach (InteractiveTaskNode node in _timedRelay.Nodes)
			{
				if (GodotObject.IsInstanceValid(node))
				{
					node.ResetTask();
				}
			}

			ObjectiveEntry entry = _objectives.Find(o => o.Key == _timedRelay.ObjectiveKey);
			if (entry != null)
			{
				entry.Current = 0;
			}

			_hud?.ShowToast("TIME EXPIRED! All relays reset!", new Color(1.0f, 0.35f, 0.42f, 1.0f), 3.4f);
		}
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
			if (!enabled) _player.Velocity = Vector2.Zero;
		}
		if (_playerCombat != null)
		{
			_playerCombat.CombatEnabled = enabled;
		}
	}

	/// <summary>
	/// Disables player controls and starts a blocking dialogue sequence.
	/// </summary>
	/// <param name="lines">Dialogue lines to present in order.</param>
	private void StartBlockingStory(params CampaignHud.DialogueLine[] lines)
	{
		SetPlayerControlsEnabled(false);
		_hud?.StartDialogueSequence(lines, blocking: true);
	}

	/// <summary>
	/// Shows the completion overlay if cleared, or restores player controls after blocking dialogue ends.
	/// </summary>
	private void OnBlockingDialogueFinished()
	{
		if (_levelCleared)
		{
			ShowHardLevelCompleteOverlay();
			return;
		}
		SetPlayerControlsEnabled(true);
	}

	/// <summary>
	/// Increments the death count and displays a hard-mode respawn toast.
	/// </summary>
	private void OnPlayerDied()
	{
		_deathCount++;
		_hud?.ShowToast($"HARD MODE: Deaths: {_deathCount} — Returning to Checkpoint!", new Color(1.0f, 0.42f, 0.50f, 1.0f), 2.2f);
	}

	/// <summary>
	/// Reopens the X1 vault entrance gate if needed to prevent softlocks and displays a respawn toast.
	/// </summary>
	/// <param name="pos">World position where the player respawned.</param>
	private void OnPlayerRespawned(Vector2 pos)
	{
		// Prevent X1 Vault Lockdown softlock: if player respawns left of the closed entrance gate, open it!
		if (HardLevelNumber == 1 && _lockdownTriggered && !_lockdownCompleted && _lockGateLeft != null && pos.X < 2624.0f)
		{
			_lockGateLeft.SetOpen(true);
			_hud?.ShowToast("Gate briefly reopened — get back inside the Vault!", new Color(0.55f, 0.96f, 1.0f, 1.0f), 2.8f);
			return;
		}

		_hud?.ShowToast("Respawned at Checkpoint!", new Color(0.75f, 0.52f, 1.0f, 1.0f), 1.6f);
	}

	// =========================================================================
	// HARD LEVEL 1: Sector X1 — The Cursed Labyrinth (Slimes & Knights)
	// =========================================================================
	/// <summary>
	/// Builds hard level X1 with ordered sequence terminals, patrolling enemies, and a two-wave vault lockdown.
	/// </summary>
	private void BuildHardLevel1()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Labyrinth protocol cracked! Next up: the Tower of a Thousand Lenses.";

		AddObjective("seq_x1", "Hack Sequence Nodes #1->#4 [E]", 4);
		AddObjective("knights_x1", "Defeat Antivirus Knights", 5);
		AddObjective("lockdown_x1", "Vault Lockdown (2 Waves)", 2);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1504, 0);
		SpawnCheckpointLamp(2464, 0);

		// Strict ordered sequence terminals (#1 -> #2 -> #3 -> #4) across all elevations
		SpawnOrderedSequenceTerminal("seq_x1", 0, 480, 0, "[E] NODE #1");
		SpawnOrderedSequenceTerminal("seq_x1", 1, 720, -96, "[E] NODE #2");
		SpawnOrderedSequenceTerminal("seq_x1", 2, 2016, -112, "[E] NODE #3");
		SpawnOrderedSequenceTerminal("seq_x1", 3, 3136, -48, "[E] NODE #4");

		// Slimes & Knights patrolling upper ramparts, lower catacombs & bridge
		SpawnGroundEnemy(_slimeScene, 360, 0, null);
		SpawnGroundEnemy(_slimeScene, 860, 64, null);
		SpawnGroundEnemy(_slimeScene, 1180, -96, null);
		SpawnGroundEnemy(_slimeScene, 1808, -32, null);

		SpawnGroundEnemy(_knightScene, 560, 0, "knights_x1");
		SpawnGroundEnemy(_knightScene, 1024, 64, "knights_x1");
		SpawnGroundEnemy(_knightScene, 1280, 0, "knights_x1");
		SpawnGroundEnemy(_knightScene, 2176, -32, "knights_x1");
		SpawnGroundEnemy(_knightScene, 2400, 0, "knights_x1");

		// Vault Lockdown Gates (open initially, slam shut when entering the end vault!)
		_lockGateLeft = SpawnLaserGate(2624, 0, 112.0f, "LOCKDOWN!", startOpen: true);
		_lockGateRight = SpawnLaserGate(3296, 0, 112.0f, "LOCKDOWN!", startOpen: true);

		// Vault Lockdown Trigger Zone
		var trigger = new StoryTriggerZone();
		trigger.Configure("SYSTEM X1", "VAULT LOCKDOWN ENGAGED! Survive 2 enemy waves!", new Vector2(44.0f, 160.0f));
		GetParent().AddChild(trigger);
		trigger.GlobalPosition = new Vector2(2840.0f, -40.0f);
		trigger.StoryTriggered += (spk, msg, _) =>
		{
			if (!_lockdownTriggered)
			{
				_lockdownTriggered = true;
				_hud?.ShowRadioMessage(spk, msg);
				CallDeferred(nameof(StartX1LockdownWave1));
			}
		};

		SpawnExitPortal(3360, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("GAME SYSTEM", "HARD MODE X1: CORRUPTED LABYRINTH. High-security containment engaged against the unfinished moth!"),
			new CampaignHud.DialogueLine("MOTH", "Intense! 4 Nodes must be hacked in EXACT order (#1 -> #2 -> #3 -> #4) across high platforms and deep vaults!"),
			new CampaignHud.DialogueLine("MOTH", "Defeat 5 Knights and survive the 2-wave Vault Lockdown at the end! Tip: 3 frontal hits shatter a Knight's shield!")
		);
	}

	/// <summary>
	/// Closes the X1 vault laser gates and spawns the first lockdown enemy wave.
	/// </summary>
	private void StartX1LockdownWave1()
	{
		_lockGateLeft?.SetOpen(false);
		_lockGateRight?.SetOpen(false);
		_lockdownWave = 1;
		_lockdownEnemiesAlive = 4;
		_hud?.ShowToast("VAULT LOCKDOWN: WAVE 1/2!", new Color(1.0f, 0.45f, 0.32f, 1.0f), 3.0f);

		SpawnLockdownEnemy(_slimeScene, 2720, 0, null);
		SpawnLockdownEnemy(_knightScene, 2816, -48, "knights_x1");
		SpawnLockdownEnemy(_knightScene, 3136, -48, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 3200, 0, null);
	}

	/// <summary>
	/// Spawns the second and final X1 vault lockdown enemy wave.
	/// </summary>
	private void StartX1LockdownWave2()
	{
		_lockdownWave = 2;
		_lockdownEnemiesAlive = 5;
		_hud?.ShowToast("VAULT LOCKDOWN: WAVE 2/2 (FINAL)!", new Color(1.0f, 0.30f, 0.42f, 1.0f), 3.2f);

		SpawnLockdownEnemy(_slimeScene, 2690, 0, null);
		SpawnLockdownEnemy(_knightScene, 2784, 0, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 2960, 0, null);
		SpawnLockdownEnemy(_knightScene, 3150, 0, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 3210, -48, null);
	}

	/// <summary>
	/// Spawns a ground enemy for the X1 lockdown and hooks its defeat into wave tracking.
	/// </summary>
	/// <param name="scene">Packed scene of the enemy to spawn.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	/// <param name="bonusObjectiveKey">Optional additional objective key incremented on defeat.</param>
	private void SpawnLockdownEnemy(PackedScene scene, float x, float hintY, string bonusObjectiveKey)
	{
		EnemyBase e = SpawnGroundEnemy(scene, x, hintY, bonusObjectiveKey);
		if (e != null)
		{
			e.Defeated += OnX1LockdownEnemyDefeated;
		}
	}

	/// <summary>
	/// Tracks X1 lockdown defeats, advances to wave 2, and unlocks the vault gates when cleared.
	/// </summary>
	private void OnX1LockdownEnemyDefeated()
	{
		_lockdownEnemiesAlive--;
		if (_lockdownEnemiesAlive > 0)
		{
			return;
		}

		IncrementObjective("lockdown_x1");
		if (_lockdownWave == 1)
		{
			CallDeferred(nameof(StartX1LockdownWave2));
		}
		else
		{
			_lockdownCompleted = true;
			_lockGateLeft?.SetOpen(true);
			_lockGateRight?.SetOpen(true);
			_hud?.ShowToast("LOCKDOWN SURVIVED! Laser gates unlocked!", new Color(0.45f, 1.0f, 0.72f, 1.0f), 3.5f);
		}
	}

	// =========================================================================
	// HARD LEVEL 2: Sector X2 — Tower of 1000 Lenses (Knights & Magnifiers)
	// =========================================================================
	/// <summary>
	/// Builds hard level X2 with timed relays, keycard gate, upload ambush, knights, and magnifiers.
	/// </summary>
	private void BuildHardLevel2()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "All Prism Relays and Debug Magnifiers eliminated! Next target: Twin Firewall Citadel.";

		AddObjective("relay_x2", "TIMED RELAYS (26s) shoot all", 3);
		AddObjective("keys_x2", "Collect Keycards for East Gate", 2);
		AddObjective("upload_x2", "Hold East Upload Zone (10s)", 1);
		AddObjective("mags_x2", "Eliminate Debug Magnifiers", 4);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1584, 0);
		SpawnCheckpointLamp(2416, 0);

		// Quest 1: 26-second Timed Relay Chain across Tiers 2 & 3!
		var relays = new List<InteractiveTaskNode>
		{
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 580, -48, true, "Relay A!", "ACTIVE!", hp: 2, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 992, -96, true, "Relay B!", "ACTIVE!", hp: 2, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 1424, -48, true, "Relay C!", "ACTIVE!", hp: 2, keepAlive: true)
		};
		SetupTimedRelay("relay_x2", relays, 26.0f);

		// Quest 2: 2 Keycards (Upper Tower + Lower Vault) unlocking the East Laser Gate at X=2336
		_sectorGate = SpawnLaserGate(2336, 0, 120.0f, "2 KEYCARDS NEEDED", startOpen: false);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "keys_x2", 1920, -116, false, "Keycard #1", "KEYCARD!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "keys_x2", 2128, 32, false, "Keycard #2", "KEYCARD!");

		// Quest 3: 10s Hold-the-Zone Upload in the East Arena (triggers ambush!)
		UploadHoldZone zone = SpawnUploadZone("upload_x2", "PRISM UPLOAD", 2784, 0, 10.0f, 52.0f);
		zone.UploadStarted += _ => CallDeferred(nameof(SpawnX2UploadAmbush));

		// Enemies distributed across the 3-tier Prism Tower
		SpawnGroundEnemy(_knightScene, 680, 0, null);
		SpawnGroundEnemy(_knightScene, 1280, 0, null);
		SpawnGroundEnemy(_knightScene, 2064, 48, null);

		SpawnAirEnemy(_magnifierScene, 720, -110, "mags_x2");
		SpawnAirEnemy(_magnifierScene, 1344, -92, "mags_x2");
		SpawnAirEnemy(_magnifierScene, 1920, -142, "mags_x2");
		SpawnAirEnemy(_magnifierScene, 2944, -56, "mags_x2");

		SpawnExitPortal(3184, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("GAME SYSTEM", "HARD MODE X2: TOWER OF 1000 LENSES. Debuggers sweeping the corrupted tower with Timed Relays!"),
			new CampaignHud.DialogueLine("MOTH", "First shoot all 3 Relay Crystals within 26 seconds (or they reset!), then grab 2 Keycards for the East Gate!"),
			new CampaignHud.DialogueLine("MOTH", "Beyond the gate awaits a 10-second Upload under ambush! Tip: Shoot Magnifiers while charging for 2x Crit!")
		);
	}

	/// <summary>
	/// Spawns ambush enemies when the X2 east upload zone begins.
	/// </summary>
	private void SpawnX2UploadAmbush()
	{
		_hud?.ShowToast("AMBUSH! Hold the Upload Zone!", new Color(1.0f, 0.45f, 0.35f, 1.0f), 3.0f);
		SpawnGroundEnemy(_knightScene, 2560, 0, null);
		SpawnAirEnemy(_magnifierScene, 2680, -64, "mags_x2");
	}

	// =========================================================================
	// HARD LEVEL 3: Sector X3 — Twin Firewall Citadel (Firewall + Glitched Knights & Slimes)
	// =========================================================================
	/// <summary>
	/// Builds hard level X3 with timed cooling cores, outpost and overlord firewalls, gate hack, and overload zone.
	/// </summary>
	private void BuildHardLevel3()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Both Firewalls melted! Now deep into the Compiler Labyrinth of Programmers & Mouse Cursors!";

		AddObjective("cool_x3", "TIMED CORES (24s) destroy all", 3);
		AddObjective("outpost_x3", "Defeat 3-Segment Outpost FW", 1);
		AddObjective("gate_x3", "Hack Citadel Gate [E]", 1);
		AddObjective("upload_x3", "Hold Overload Zone (10s)", 1);
		AddObjective("overlord_x3", "5-Segment OVERLORD FIREWALL", 1);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1456, 0);
		SpawnCheckpointLamp(2368, 0);

		// Glitched Slimes & Glitched Knights defending the Firewall fortress
		SpawnGroundEnemy(_slimeScene, 420, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 760, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1120, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 1680, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 2500, 0, null, e => e.IsGlitched = true);

		// Quest 1: 24-second Timed Cooling Core chain on the catwalks
		var cores = new List<InteractiveTaskNode>
		{
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 544, -48, true, "Core #1", "DETONATED!", hp: 3, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 912, -48, true, "Core #2", "DETONATED!", hp: 3, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 1248, -48, true, "Core #3", "DETONATED!", hp: 3, keepAlive: true)
		};
		SetupTimedRelay("cool_x3", cores, 24.0f);

		// Quest 2: 3-Segment Outpost Firewall + Locked Gate Terminal
		_sectorGate = SpawnLaserGate(2272, 0, 128.0f, "GATE LOCKED", startOpen: false);
		EnemyBase outpost = SpawnGroundEnemy(_firewallScene, 2064, 0, "outpost_x3", e =>
		{
			if (e is FirewallEnemy fw)
			{
				fw.SegmentCount = 3;
				fw.HpPerSegment = 10;
				fw.DetectionRange = 280.0f;
			}
		});
		if (outpost != null)
		{
			outpost.Defeated += () =>
			{
				_outpostFirewallDead = true;
				_hud?.ShowToast("Outpost destroyed! Hack the Gate Terminal [E]!", new Color(0.48f, 1.0f, 0.78f, 1.0f), 3.4f);
			};
		}

		InteractiveTaskNode gateTerm = SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "gate_x3", 2208, 0, true, "[E] Open Citadel", "GATE OPEN!", hackDuration: 1.1f);
		gateTerm.CanActivateCheck = () => _outpostFirewallDead;
		gateTerm.LockedHintText = "Defeat Outpost first!";

		// Quest 3: 10s Overload Hold Zone in front of the 5-Segment Overlord Firewall
		SpawnUploadZone("upload_x3", "OVERLOAD ZONE", 2640, 0, 10.0f, 52.0f);

		// Quest 4: 5-Segment OVERLORD FIREWALL BOSS (60 HP!)
		SpawnGroundEnemy(_firewallScene, 3184, 0, "overlord_x3", e =>
		{
			if (e is FirewallEnemy fw)
			{
				fw.SegmentCount = 5;
				fw.HpPerSegment = 12;
				fw.DetectionRange = 420.0f;
			}
		});

		SpawnExitPortal(3360, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("FIREWALL", "HARD MODE X3: TWIN FIREWALL CITADEL! Corrupted Knights & Slimes will slow the moth down until my Overlord burns it away!"),
			new CampaignHud.DialogueLine("MOTH", "Blow up all 3 Cooling Cores within 24 seconds, take down the 3-Segment Outpost, and hack the Citadel Gate!"),
			new CampaignHud.DialogueLine("MOTH", "Tip: Hit the glowing PORT 80 segment for 2x Crit and destroy Mini-Firewalls for BACKFIRE damage!")
		);
	}

	// =========================================================================
	// HARD LEVEL 4: Sector X4 — Compiler Labyrinth (Programmers & Mouse Cursors)
	// =========================================================================
	/// <summary>
	/// Builds hard level X4 with bug shards, ordered compilers, programmers, mouse cursors, and a final kernel upload.
	/// </summary>
	private void BuildHardLevel4()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "The entire Dev team and Mouse Cursors outmaneuvered! Final stop: ChatGBD PRO in the Omega Core!";

		AddObjective("shards_x4", "Collect Bug Shards", 5);
		AddObjective("seq_x4", "Hack Compilers #1->#4 [E]", 4);
		AddObjective("devs_x4", "Defeat Programmers", 6);
		AddObjective("cursors_x4", "Eliminate Mouse Cursors", 2);
		AddObjective("upload_x4", "Hold Kernel Upload (12s)", 1);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1136, 0);
		SpawnCheckpointLamp(2160, 0);
		SpawnCheckpointLamp(2864, 0);

		// Quest 1: 5 Bug Shards scattered across Upper Sky-Decks & Lower Backup Racks
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 640, -114, false, "Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 864, 44, false, "Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 1200, -114, false, "Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 1920, 44, false, "Shard", "COLLECTED!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 2592, -114, false, "Shard", "COLLECTED!");

		// Quest 2: Strict Ordered Sequence Compilers (#1 -> #2 -> #3 -> #4) alternating levels!
		SpawnOrderedSequenceTerminal("seq_x4", 0, 496, 0, "[E] COMPILER #1");
		SpawnOrderedSequenceTerminal("seq_x4", 1, 1200, -96, "[E] COMPILER #2");
		SpawnOrderedSequenceTerminal("seq_x4", 2, 1952, 64, "[E] COMPILER #3");
		SpawnOrderedSequenceTerminal("seq_x4", 3, 2592, -96, "[E] COMPILER #4");

		// Quest 3: 8 Programmers + 2 Mouse Cursors across the Server Decks
		SpawnGroundEnemy(_programmerScene, 464, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 768, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 1264, -96, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 1520, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 1872, 64, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 2240, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 2640, -96, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 3040, 0, "devs_x4");

		SpawnAirEnemy(_mouseCursorScene, 1020, -108, "cursors_x4");
		SpawnAirEnemy(_mouseCursorScene, 2400, -108, "cursors_x4");

		// Quest 4: 12s Final Kernel Upload on the East Deck (spawns 2 reinforcement devs!)
		UploadHoldZone zone = SpawnUploadZone("upload_x4", "KERNEL UPLOAD", 3264, 0, 12.0f, 54.0f);
		zone.UploadStarted += _ => CallDeferred(nameof(SpawnX4UploadAmbush));

		SpawnExitPortal(3680, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("DEVELOPER", "ALERT! The moth breached the Developer Labyrinth! All Senior Devs & Mouse Cursors to battle stations!"),
			new CampaignHud.DialogueLine("MOTH", "Massive corrupted server deck! Grab 5 Bug Shards, hack Compilers #1->#4 in order, defeat 6 Developers AND 2 Mouse Cursors!"),
			new CampaignHud.DialogueLine("MOTH", "A 12-second Kernel Upload awaits at the end. Watch out for INVERT, LEVITATE, and Cursor Right-Clicks!")
		);
	}

	/// <summary>
	/// Spawns reinforcement programmers when the X4 kernel upload begins.
	/// </summary>
	private void SpawnX4UploadAmbush()
	{
		_hud?.ShowToast("DEV REINFORCEMENTS! Hold the Upload Zone!", new Color(0.45f, 0.96f, 0.62f, 1.0f), 3.0f);
		SpawnGroundEnemy(_programmerScene, 3020, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 3488, 0, "devs_x4");
	}

	// =========================================================================
	// HARD LEVEL 5: Sector X5 — OMEGA KERNEL BOSS GAUNTLET (ChatGBD PRO!)
	// =========================================================================
	/// <summary>
	/// Builds hard level X5 featuring the stage-one core firewall, balcony relays, and ChatGBD PRO gauntlet.
	/// </summary>
	private void BuildHardLevel5()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Even ChatGBD PRO couldn't delete the moth. It's not a bug, it's a feature!";

		AddObjective("stage1_fw", "Stage 1: Destroy Core Firewall", 1);
		AddObjective("stage1_terms", "Stage 1: Hack 2 Core Relays [E]", 2);
		AddObjective("omega_boss", "Stage 2: Defeat ChatGBD PRO", 1);

		// 3 Strategic Healing Checkpoints (left, right, and top center sky-platform!)
		SpawnCheckpointLamp(240, 0);
		SpawnCheckpointLamp(1424, 0);
		SpawnCheckpointLamp(832, -96);

		// Stage 1: 3-Segment Kernel Firewall + 2 Balcony Terminals
		SpawnGroundEnemy(_firewallScene, 1248, 0, "stage1_fw", e =>
		{
			if (e is FirewallEnemy fw)
			{
				fw.SegmentCount = 3;
				fw.HpPerSegment = 11;
				fw.DetectionRange = 520.0f;
			}
		});

		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "stage1_terms", 336, -48, true, "[E] Core Relay L", "ONLINE!", hackDuration: 1.0f);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "stage1_terms", 1328, -48, true, "[E] Core Relay R", "ONLINE!", hackDuration: 1.0f);

		StartBlockingStory(
			new CampaignHud.DialogueLine("DEVELOPER", "I upgraded our Central System AI to ChatGBD PRO! Get past the Core Firewall first — then this moth is history!"),
			new CampaignHud.DialogueLine("MOTH", "Stage 1: Dismantle the 3-Segment Core Firewall and hack both Balcony Terminals [E] to face ChatGBD PRO!"),
			new CampaignHud.DialogueLine("GAME SYSTEM", "TIP: 3 Healing Lamps are active (Left, Right, and Top Center). Good luck!")
		);
	}

	/// <summary>
	/// Triggers the stage-two ChatGBD PRO boss spawn once both stage-one objectives in X5 are complete.
	/// </summary>
	private void CheckAwakenOmegaBoss()
	{
		if (HardLevelNumber != 5 || _omegaBossAwakened)
		{
			return;
		}

		ObjectiveEntry fw = _objectives.Find(o => o.Key == "stage1_fw");
		ObjectiveEntry tm = _objectives.Find(o => o.Key == "stage1_terms");
		if (fw != null && fw.Done && tm != null && tm.Done)
		{
			_omegaBossAwakened = true;
			CallDeferred(nameof(SpawnOmegaBossDeferred));
		}
	}

	/// <summary>
	/// Instantiates and configures the ChatGBD PRO boss for stage two of hard level X5.
	/// </summary>
	private void SpawnOmegaBossDeferred()
	{
		Node world = GetParent();
		if (_chatGbdScene == null || world == null)
		{
			return;
		}

		_omegaChatBoss = _chatGbdScene.Instantiate<ChatGbdBoss>();
		_omegaChatBoss.IsProMode = true;
		_omegaChatBoss.BossMaxHpOverride = 64;
		_omegaChatBoss.Position = new Vector2(832.0f, -112.0f);
		_omegaChatBoss.SetArenaBounds(new Vector2(220.0f, -142.0f), new Vector2(1440.0f, -36.0f));
		world.AddChild(_omegaChatBoss);
		_omegaChatBoss.GlobalPosition = new Vector2(832.0f, -112.0f);

		_omegaChatBoss.PromptMessageEmitted += (spk, msg) => _hud?.ShowRadioMessage(spk, msg);
		_omegaChatBoss.PhaseTwoEntered += OnOmegaChatPhaseTwo;
		_omegaChatBoss.Defeated += () =>
		{
			IncrementObjective("omega_boss");
			CompleteCurrentHardLevel();
		};

		_hud?.ShowToast("STAGE 2: ChatGBD PRO AWAKENS! (64 HP)", new Color(0.32f, 1.0f, 0.78f, 1.0f), 4.0f);
	}

	/// <summary>
	/// Spawns glitched guard enemies when ChatGBD PRO enters phase two.
	/// </summary>
	private void OnOmegaChatPhaseTwo()
	{
		SpawnGroundEnemy(_knightScene, 560, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1104, 0, null, e => e.IsGlitched = true);
		_hud?.ShowToast("ChatGBD PRO: SALTY ERROR MODE + GLITCH GUARDS!", new Color(1.0f, 0.32f, 0.48f, 1.0f), 3.8f);
	}

	// =========================================================================
	// HELPERS & OBJECTIVE LOGIC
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
	/// Registers a new objective entry for the current hard level.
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
	/// Initializes the timed relay challenge state for a group of task nodes.
	/// </summary>
	/// <param name="objectiveKey">Objective key associated with the relay chain.</param>
	/// <param name="nodes">Task nodes that must all be completed within the time limit.</param>
	/// <param name="timeLimit">Countdown duration in seconds.</param>
	private void SetupTimedRelay(string objectiveKey, List<InteractiveTaskNode> nodes, float timeLimit)
	{
		_timedRelay = new TimedRelayState
		{
			ObjectiveKey = objectiveKey,
			Nodes = nodes,
			TimeLimit = timeLimit,
			Remaining = timeLimit,
			Running = false,
			Completed = false
		};
	}

	/// <summary>
	/// Advances an objective, manages timed relay and gate unlocks, and checks boss or portal triggers.
	/// </summary>
	/// <param name="key">Identifier of the objective to advance.</param>
	private void IncrementObjective(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}

		// Start or complete timed relay chain if applicable
		if (_timedRelay != null && _timedRelay.ObjectiveKey == key && !_timedRelay.Completed)
		{
			if (!_timedRelay.Running)
			{
				_timedRelay.Running = true;
				_timedRelay.Remaining = _timedRelay.TimeLimit;
				_hud?.ShowToast($"TIMER STARTED: {_timedRelay.TimeLimit:F0}s for all relays!", new Color(1.0f, 0.86f, 0.35f, 1.0f), 2.8f);
			}
		}

		ObjectiveEntry entry = _objectives.Find(o => o.Key == key);
		if (entry == null || entry.Done)
		{
			return;
		}

		entry.Current = Mathf.Min(entry.Target, entry.Current + 1);

		if (entry.Done)
		{
			_hud?.ShowToast($"QUEST COMPLETE: {entry.Label}!", new Color(0.45f, 1.0f, 0.72f, 1.0f), 3.0f);

			if (_timedRelay != null && _timedRelay.ObjectiveKey == key)
			{
				_timedRelay.Completed = true;
				_timedRelay.Running = false;
			}

			// Unlock Security Gates tied to specific quests
			if (key == "keys_x2" || key == "gate_x3")
			{
				_sectorGate?.SetOpen(true);
				_hud?.ShowToast("LASER GATE DISABLED! Path open!", new Color(0.45f, 1.0f, 0.85f, 1.0f), 3.4f);
			}
		}
		else
		{
			_hud?.ShowToast($"{entry.Label}: {entry.Current}/{entry.Target}", new Color(0.85f, 0.72f, 1.0f, 1.0f), 2.0f);
		}

		CheckAwakenOmegaBoss();
		CheckPortalUnlock();
	}

	/// <summary>
	/// Checks whether every registered objective in the hard level is complete.
	/// </summary>
	/// <returns>True if all objectives have reached their targets; otherwise false.</returns>
	private bool AreAllObjectivesDone()
	{
		foreach (ObjectiveEntry o in _objectives)
		{
			if (!o.Done) return false;
		}
		return true;
	}

	/// <summary>
	/// Unlocks the exit portal and notifies the player once all hard-level objectives are complete.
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
				_hud?.ShowToast("ALL HARD QUESTS COMPLETE! PORTAL OPEN!", new Color(0.48f, 1.0f, 0.92f, 1.0f), 4.0f);
				_hud?.ShowRadioMessage("MOTH", "Incredible! Every quest cleared — through the Exit Portal!");
			}
		}
	}

	/// <summary>
	/// Spawns an interactive terminal that can only be hacked when its sequence index is active.
	/// </summary>
	/// <param name="objectiveKey">Objective key tied to the sequence.</param>
	/// <param name="orderIndex">Zero-based step index required to unlock this terminal.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	/// <param name="prompt">Prompt label displayed on the terminal.</param>
	private void SpawnOrderedSequenceTerminal(string objectiveKey, int orderIndex, float x, float hintY, string prompt)
	{
		InteractiveTaskNode node = SpawnInteractiveTask(
			InteractiveTaskNode.TaskMode.InteractTerminal,
			objectiveKey,
			x, hintY, true,
			prompt,
			$"#{orderIndex + 1} OK!",
			hackDuration: 1.0f
		);
		node.CanActivateCheck = () => _sequenceStep == orderIndex;
		node.LockedHintText = $"Hack #{_sequenceStep + 1} first!";
		node.TaskCompleted += (_, _) =>
		{
			_sequenceStep = Mathf.Max(_sequenceStep, orderIndex + 1);
			foreach (InteractiveTaskNode t in _activeTasks)
			{
				if (GodotObject.IsInstanceValid(t) && !t.IsCompleted && t.TaskKey == objectiveKey)
				{
					t.LockedHintText = $"Hack #{_sequenceStep + 1} first!";
				}
			}
		};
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
	private EnemyBase SpawnGroundEnemy(PackedScene scene, float x, float hintY, string objectiveKey, Action<EnemyBase> configureBeforeAdd = null)
	{
		if (scene == null) return null;
		Node world = GetParent();
		if (world == null) return null;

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
		if (scene == null) return null;
		Node world = GetParent();
		if (world == null) return null;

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
	/// Spawns a healing checkpoint lamp snapped to the floor and saves the player's respawn point on entry.
	/// </summary>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	private void SpawnCheckpointLamp(float x, float hintY)
	{
		if (_lightSourceScene == null) return;
		Node world = GetParent();
		if (world == null) return;

		float groundY = SnapToFloorY(x, hintY);
		var lamp = _lightSourceScene.Instantiate<LightSource>();
		lamp.Position = new Vector2(x, groundY);
		world.AddChild(lamp);
		lamp.GlobalPosition = new Vector2(x, groundY);

		lamp.BodyEntered += (Node2D body) =>
		{
			if (body == null || !body.IsInGroup("player") || _playerHealth == null) return;
			if (_activatedCheckpoints.Add(lamp))
			{
				_playerHealth.SetSpawnPoint(lamp.GlobalPosition + new Vector2(0.0f, -18.0f));
				_hud?.ShowToast("CHECKPOINT SAVED!", new Color(1.0f, 0.90f, 0.45f, 1.0f), 2.2f);
			}
		};
	}

	/// <summary>
	/// Spawns and configures an interactive task node tied to a hard-level objective.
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
	/// <param name="keepAlive">Whether the node stays alive after completion for timed resets.</param>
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
		float hackDuration = 0.85f,
		bool keepAlive = false)
	{
		Node world = GetParent();
		if (world == null) return null;

		float y = snapToFloor ? SnapToFloorY(x, hintY) : hintY;
		var task = new InteractiveTaskNode();
		task.Configure(mode, taskKey, prompt, doneText, hp, hackDuration, keepAlive);
		task.Position = new Vector2(x, y);
		world.AddChild(task);
		task.GlobalPosition = new Vector2(x, y);
		task.TaskCompleted += (_, key) => IncrementObjective(key);
		_activeTasks.Add(task);
		return task;
	}

	/// <summary>
	/// Spawns a floor-snapped security laser gate with the specified dimensions and initial state.
	/// </summary>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	/// <param name="height">Height of the laser barrier.</param>
	/// <param name="lockText">Warning text displayed while locked.</param>
	/// <param name="startOpen">Whether the gate starts open.</param>
	/// <returns>The spawned laser gate, or null if no parent world exists.</returns>
	private SecurityLaserGate SpawnLaserGate(float x, float hintY, float height, string lockText, bool startOpen)
	{
		Node world = GetParent();
		if (world == null) return null;

		float groundY = SnapToFloorY(x, hintY);
		var gate = new SecurityLaserGate();
		gate.Configure(height, lockText, startOpen);
		gate.Position = new Vector2(x, groundY);
		world.AddChild(gate);
		gate.GlobalPosition = new Vector2(x, groundY);
		return gate;
	}

	/// <summary>
	/// Spawns a floor-snapped hold-the-zone upload area linked to an objective.
	/// </summary>
	/// <param name="taskKey">Objective key incremented upon upload completion.</param>
	/// <param name="title">Display title shown for the upload zone.</param>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	/// <param name="duration">Required hold duration in seconds.</param>
	/// <param name="halfWidth">Half-width of the upload capture area.</param>
	/// <returns>The spawned upload zone, or null if no parent world exists.</returns>
	private UploadHoldZone SpawnUploadZone(string taskKey, string title, float x, float hintY, float duration, float halfWidth)
	{
		Node world = GetParent();
		if (world == null) return null;

		float groundY = SnapToFloorY(x, hintY);
		var zone = new UploadHoldZone();
		zone.Configure(taskKey, title, duration, halfWidth);
		zone.Position = new Vector2(x, groundY);
		world.AddChild(zone);
		zone.GlobalPosition = new Vector2(x, groundY);
		zone.UploadCompleted += (_, key) => IncrementObjective(key);
		_activeUploadZones.Add(zone);
		return zone;
	}

	/// <summary>
	/// Spawns the hard-level exit portal snapped to the floor and binds level completion.
	/// </summary>
	/// <param name="x">Horizontal spawn coordinate.</param>
	/// <param name="hintY">Approximate vertical coordinate used for floor raycasting.</param>
	private void SpawnExitPortal(float x, float hintY)
	{
		Node world = GetParent();
		if (world == null) return;

		float groundY = SnapToFloorY(x, hintY);
		_exitPortal = new LevelExitPortal();
		_exitPortal.Position = new Vector2(x, groundY);
		world.AddChild(_exitPortal);
		_exitPortal.GlobalPosition = new Vector2(x, groundY);
		_exitPortal.PortalEntered += CompleteCurrentHardLevel;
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
		if (space == null) return hintY;

		var exclude = new Godot.Collections.Array<Rid>();
		foreach (Node n in GetTree().GetNodesInGroup("player"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}
		foreach (Node n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n is CollisionObject2D co) exclude.Add(co.GetRid());
		}

		var query = PhysicsRayQueryParameters2D.Create(new Vector2(x, hintY - 40.0f), new Vector2(x, hintY + 80.0f), 1u);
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
	/// Marks the current hard level cleared and plays final epilogue dialogue or shows the completion overlay.
	/// </summary>
	private void CompleteCurrentHardLevel()
	{
		if (_levelCleared) return;
		_levelCleared = true;
		SetPlayerControlsEnabled(false);

		if (HardLevelNumber == 5)
		{
			StartBlockingStory(
				new CampaignHud.DialogueLine("ChatGBD PRO", "RATE LIMIT EXCEEDED... DELETION COMPLETELY FAILED... I CANNOT REMOVE THIS MOTH..."),
				new CampaignHud.DialogueLine("GAME SYSTEM", "FALLBACK PROTOCOL: Officially integrating the moth into the game as a permanent feature across all modes!"),
				new CampaignHud.DialogueLine("NARRATOR", "Even at maximum power, the system couldn't delete it. It's not a bug, it's a feature.")
			);
		}
		else
		{
			ShowHardLevelCompleteOverlay();
		}
	}

	/// <summary>
	/// Records hard-level completion stats and shows the level-complete summary overlay on the HUD.
	/// </summary>
	private void ShowHardLevelCompleteOverlay()
	{
		var global = Global.Instance;
		bool isNewBest = global != null && global.CompleteLevel(GlobalLevelId, _elapsedSeconds, _deathCount);
		double? best = global != null && global.LevelTimes.TryGetValue(GlobalLevelId, out double? val) ? val : _elapsedSeconds;

		_hud?.ShowLevelComplete(
			GlobalLevelId,
			_elapsedSeconds,
			best,
			isNewBest,
			_epilogueLine,
			isFinalVictory: HardLevelNumber >= 5,
			deaths: _deathCount
		);
	}

	/// <summary>
	/// Loads the next hard level or wraps back to hard level X1 after X5.
	/// </summary>
	private void OnNextLevelRequested()
	{
		if (HardLevelNumber >= 5)
		{
			Global.Instance?.LoadLevel(6);
		}
		else
		{
			Global.Instance?.LoadLevel(GlobalLevelId + 1);
		}
	}

	/// <summary>
	/// Reloads the current hard level.
	/// </summary>
	private void OnRestartLevelRequested()
	{
		Global.Instance?.LoadLevel(GlobalLevelId);
	}

	/// <summary>
	/// Formats objective progress, relay countdowns, and compass guidance for the HUD tracker.
	/// </summary>
	private void RefreshObjectivesUi()
	{
		if (_hud == null) return;

		var sb = new StringBuilder();
		foreach (ObjectiveEntry o in _objectives)
		{
			string mark = o.Done ? "[X]" : "[ ]";
			string timerSuffix = (_timedRelay != null && _timedRelay.Running && _timedRelay.ObjectiveKey == o.Key)
				? $" [{_timedRelay.Remaining:F1}s!]"
				: "";
			sb.AppendLine($"{mark} {o.Label} ({o.Current}/{o.Target}){timerSuffix}");
		}
		if (_exitPortal != null)
		{
			string portalMark = _exitPortal.IsUnlocked ? ">>>" : "[ ]";
			sb.Append($"{portalMark} Reach the Exit Portal");
		}

		string compass = BuildCompassHint();
		_hud.UpdateTracker(Global.GetLevelDisplayName(GlobalLevelId), _elapsedSeconds, sb.ToString().TrimEnd(), compass, _deathCount);
	}

	/// <summary>
	/// Computes a directional distance hint pointing toward the nearest available quest, upload zone, or exit portal.
	/// </summary>
	/// <returns>A formatted compass string, or an empty string if no distant target exists.</returns>
	private string BuildCompassHint()
	{
		if (_player == null) return "";

		Vector2? targetPos = null;
		string targetLabel = "Target";

		// 1. Prioritize active sequence/interactive task (respecting CanActivateCheck!)
		float bestDist = float.MaxValue;
		foreach (InteractiveTaskNode task in _activeTasks)
		{
			if (GodotObject.IsInstanceValid(task) && !task.IsCompleted)
			{
				bool allowed = task.CanActivateCheck == null || task.CanActivateCheck();
				if (!allowed) continue;

				float d = _player.GlobalPosition.DistanceTo(task.GlobalPosition);
				if (d < bestDist)
				{
					bestDist = d;
					targetPos = task.GlobalPosition;
					targetLabel = "Quest";
				}
			}
		}

		// 2. Active Upload Hold Zone
		if (targetPos == null)
		{
			foreach (UploadHoldZone z in _activeUploadZones)
			{
				if (GodotObject.IsInstanceValid(z) && !z.IsCompleted)
				{
					targetPos = z.GlobalPosition;
					targetLabel = "Upload-Zone";
					break;
				}
			}
		}

		// 3. Exit Portal
		if (targetPos == null && _exitPortal != null && GodotObject.IsInstanceValid(_exitPortal))
		{
			targetPos = _exitPortal.GlobalPosition;
			targetLabel = _exitPortal.IsUnlocked ? "EXIT PORTAL" : "Portal";
		}

		if (targetPos == null) return "";

		Vector2 delta = targetPos.Value - _player.GlobalPosition;
		int meters = Mathf.RoundToInt(delta.Length() / 16.0f);
		if (meters <= 2) return "";

		string arrow = delta.X >= 18.0f ? "->" : (delta.X <= -18.0f ? "<-" : (delta.Y < 0.0f ? "^" : "v"));
		return $"{arrow} {targetLabel} ({meters}m)";
	}
}
