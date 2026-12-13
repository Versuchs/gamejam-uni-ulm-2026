using Godot;
using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Orchestrates the 5 custom Hard Mode / Challenge Levels (X1-X5) with deeper,
/// longer, multi-stage interactive quests:
/// - Strict Ordered Terminal Sequences (#1 -> #2 -> #3 -> #4)
/// - Timed Relay Chains (must finish within countdown or relays reset!)
/// - Keycards & Solid Security Laser Gates
/// - Hold-the-Zone Data Uploads under active enemy ambushes
/// - Vault Lockdown Multi-Wave Survival & the Multi-Boss Omega Kernel Gauntlet
/// </summary>
public partial class HardLevelController : Node2D
{
	private sealed class ObjectiveEntry
	{
		public string Key;
		public string Label;
		public int Current;
		public int Target;
		public bool Done => Current >= Target;
	}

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
	private InteractiveTaskNode _omegaRegenNode;

	private double _elapsedSeconds;
	private float _levelFallDeathY = 300.0f;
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

		CallDeferred(nameof(SetupHardLevelDeferred));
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
				_hud?.ShowToast("LOCKDOWN WIEDER AKTIV!", new Color(1.0f, 0.45f, 0.32f, 1.0f), 2.0f);
			}
		}

		RefreshObjectivesUi();
	}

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

			_hud?.ShowToast("ZEIT ABGELAUFEN! Alle Relais zurückgesetzt!", new Color(1.0f, 0.35f, 0.42f, 1.0f), 3.4f);
		}
	}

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

	private void StartBlockingStory(params CampaignHud.DialogueLine[] lines)
	{
		SetPlayerControlsEnabled(false);
		_hud?.StartDialogueSequence(lines, blocking: true);
	}

	private void OnBlockingDialogueFinished()
	{
		if (_levelCleared)
		{
			ShowHardLevelCompleteOverlay();
			return;
		}
		SetPlayerControlsEnabled(true);
	}

	private void OnPlayerDied()
	{
		_hud?.ShowToast("HARD MODE: Zurück zum letzten Checkpoint!", new Color(1.0f, 0.42f, 0.50f, 1.0f), 2.2f);
	}

	private void OnPlayerRespawned(Vector2 pos)
	{
		// Prevent X1 Vault Lockdown softlock: if player respawns left of the closed entrance gate, open it!
		if (HardLevelNumber == 1 && _lockdownTriggered && !_lockdownCompleted && _lockGateLeft != null && pos.X < 2624.0f)
		{
			_lockGateLeft.SetOpen(true);
			_hud?.ShowToast("Tor kurz geöffnet — zurück in den Tresor!", new Color(0.55f, 0.96f, 1.0f, 1.0f), 2.8f);
			return;
		}

		_hud?.ShowToast("Neustart am Checkpoint!", new Color(0.75f, 0.52f, 1.0f, 1.0f), 1.6f);
	}

	// =========================================================================
	// HARD LEVEL 1: Sektor X1 — Das Verfluchte Labyrinth (Slimes & Ritter)
	// =========================================================================
	private void BuildHardLevel1()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Das Labyrinth-Protokoll ist geknackt! Als nächstes wartet der Turm der tausend Linsen.";

		AddObjective("seq_x1", "Sequenz-Nodes #1->#4 hacken [E]", 4);
		AddObjective("knights_x1", "Antivirus-Ritter besiegen", 5);
		AddObjective("lockdown_x1", "Tresor-Lockdown (2 Wellen)", 2);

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
		trigger.Configure("SYSTEM X1", "TRESOR-LOCKDOWN AKTIVIERT! Überlebe 2 Gegner-Wellen!", new Vector2(44.0f, 160.0f));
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
			new CampaignHud.DialogueLine("SYSTEM HARD-MODE", "SEKTOR X1: DAS VERFLUCHTE LABYRINTH. Erweiterte Sicherheits-Quests aktiv!"),
			new CampaignHud.DialogueLine("GLITCH", "Heftig! 4 Nodes müssen in EXAKTER Reihenfolge (#1 → #2 → #3 → #4) gehackt werden – oben, unten und über dem Abgrund!"),
			new CampaignHud.DialogueLine("GLITCH", "Erledige 5 Ritter und überlebe am Ende den 2-Wellen-Tresor-Lockdown! Tipp: 3 Treffer brechen den Ritter-Schild!")
		);
	}

	private void StartX1LockdownWave1()
	{
		_lockGateLeft?.SetOpen(false);
		_lockGateRight?.SetOpen(false);
		_lockdownWave = 1;
		_lockdownEnemiesAlive = 4;
		_hud?.ShowToast("TRESOR-LOCKDOWN: WELLE 1/2!", new Color(1.0f, 0.45f, 0.32f, 1.0f), 3.0f);

		SpawnLockdownEnemy(_slimeScene, 2720, 0, null);
		SpawnLockdownEnemy(_knightScene, 2816, -48, "knights_x1");
		SpawnLockdownEnemy(_knightScene, 3136, -48, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 3200, 0, null);
	}

	private void StartX1LockdownWave2()
	{
		_lockdownWave = 2;
		_lockdownEnemiesAlive = 5;
		_hud?.ShowToast("TRESOR-LOCKDOWN: WELLE 2/2 (FINAL)!", new Color(1.0f, 0.30f, 0.42f, 1.0f), 3.2f);

		SpawnLockdownEnemy(_slimeScene, 2690, 0, null);
		SpawnLockdownEnemy(_knightScene, 2784, 0, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 2960, 0, null);
		SpawnLockdownEnemy(_knightScene, 3150, 0, "knights_x1");
		SpawnLockdownEnemy(_slimeScene, 3210, -48, null);
	}

	private void SpawnLockdownEnemy(PackedScene scene, float x, float hintY, string bonusObjectiveKey)
	{
		EnemyBase e = SpawnGroundEnemy(scene, x, hintY, bonusObjectiveKey);
		if (e != null)
		{
			e.Defeated += OnX1LockdownEnemyDefeated;
		}
	}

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
			_hud?.ShowToast("LOCKDOWN ÜBERLEBT! Laser-Tore offen!", new Color(0.45f, 1.0f, 0.72f, 1.0f), 3.5f);
		}
	}

	// =========================================================================
	// HARD LEVEL 2: Sektor X2 — Turm der tausend Linsen (Ritter & Lupen)
	// =========================================================================
	private void BuildHardLevel2()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Alle Prisma-Relais und Debug-Lupen ausgeschaltet! Nächstes Ziel: Zitadelle der doppelten Firewall.";

		AddObjective("relay_x2", "ZEIT-RELAIS (26s) zerschießen", 3);
		AddObjective("keys_x2", "Keycards für Ost-Tor sammeln", 2);
		AddObjective("upload_x2", "Ost-Upload halten (10s)", 1);
		AddObjective("mags_x2", "Debug-Lupen ausschalten", 4);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1584, 0);
		SpawnCheckpointLamp(2416, 0);

		// Quest 1: 26-second Timed Relay Chain across Tiers 2 & 3!
		var relays = new List<InteractiveTaskNode>
		{
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 580, -48, true, "Relais A!", "AKTIV!", hp: 2, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 992, -96, true, "Relais B!", "AKTIV!", hp: 2, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "relay_x2", 1424, -48, true, "Relais C!", "AKTIV!", hp: 2, keepAlive: true)
		};
		SetupTimedRelay("relay_x2", relays, 26.0f);

		// Quest 2: 2 Keycards (Upper Tower + Lower Vault) unlocking the East Laser Gate at X=2336
		_sectorGate = SpawnLaserGate(2336, 0, 120.0f, "2 KEYCARDS NÖTIG", startOpen: false);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "keys_x2", 1920, -116, false, "Keycard #1", "KEYCARD!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "keys_x2", 2128, 32, false, "Keycard #2", "KEYCARD!");

		// Quest 3: 10s Hold-the-Zone Upload in the East Arena (triggers ambush!)
		UploadHoldZone zone = SpawnUploadZone("upload_x2", "PRISMA-UPLOAD", 2784, 0, 10.0f, 52.0f);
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
			new CampaignHud.DialogueLine("SYSTEM HARD-MODE", "SEKTOR X2: TURM DER TAUSEND LINSEN. Zeit-Relais & Laser-Schranken aktiv!"),
			new CampaignHud.DialogueLine("GLITCH", "Zerschieße zuerst alle 3 Relais-Kristalle innerhalb von 26 Sekunden (sonst resetten sie!), sammle dann 2 Keycards für das Ost-Tor!"),
			new CampaignHud.DialogueLine("GLITCH", "Dahinter wartet ein 10-Sekunden-Upload unter Beschuss! Tipp: Schieß auf Lupen während sie laden für 2x Crit!")
		);
	}

	private void SpawnX2UploadAmbush()
	{
		_hud?.ShowToast("HINTERHALT! Halte die Upload-Zone!", new Color(1.0f, 0.45f, 0.35f, 1.0f), 3.0f);
		SpawnGroundEnemy(_knightScene, 2560, 0, null);
		SpawnAirEnemy(_magnifierScene, 2680, -64, "mags_x2");
	}

	// =========================================================================
	// HARD LEVEL 3: Sektor X3 — Zitadelle der doppelten Firewall (Firewall + Verbuggte Ritter & Slimes)
	// =========================================================================
	private void BuildHardLevel3()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Beide Firewalls geschmolzen! Jetzt tief hinein ins Compiler-Labyrinth der Programmierer & Mauscursor!";

		AddObjective("cool_x3", "ZEIT-KÜHLKERNE (24s) sprengen", 3);
		AddObjective("outpost_x3", "3-Segment Vorposten besiegen", 1);
		AddObjective("gate_x3", "Zitadellen-Tor hacken [E]", 1);
		AddObjective("upload_x3", "Überladungs-Zone halten (10s)", 1);
		AddObjective("overlord_x3", "5-Segment OVERLORD FIREWALL", 1);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1456, 0);
		SpawnCheckpointLamp(2368, 0);

		// Verbuggte Slimes & Verbuggte Ritter defending the Firewall fortress
		SpawnGroundEnemy(_slimeScene, 420, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 760, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1120, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 1680, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 2500, 0, null, e => e.IsGlitched = true);

		// Quest 1: 24-second Timed Cooling Core chain on the catwalks
		var cores = new List<InteractiveTaskNode>
		{
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 544, -48, true, "Kühlkern #1", "GESPRENGT!", hp: 3, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 912, -48, true, "Kühlkern #2", "GESPRENGT!", hp: 3, keepAlive: true),
			SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cool_x3", 1248, -48, true, "Kühlkern #3", "GESPRENGT!", hp: 3, keepAlive: true)
		};
		SetupTimedRelay("cool_x3", cores, 24.0f);

		// Quest 2: 3-Segment Outpost Firewall + Locked Gate Terminal
		_sectorGate = SpawnLaserGate(2272, 0, 128.0f, "TOR GESPERRT", startOpen: false);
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
				_hud?.ShowToast("Vorposten zerstört! Hacke das Tor-Terminal [E]!", new Color(0.48f, 1.0f, 0.78f, 1.0f), 3.4f);
			};
		}

		InteractiveTaskNode gateTerm = SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "gate_x3", 2208, 0, true, "[E] Zitadelle öffnen", "TOR OFFEN!", hackDuration: 1.1f);
		gateTerm.CanActivateCheck = () => _outpostFirewallDead;
		gateTerm.LockedHintText = "Erst Vorposten besiegen!";

		// Quest 3: 10s Overload Hold Zone in front of the 5-Segment Overlord Firewall
		SpawnUploadZone("upload_x3", "OVERLOAD-ZONE", 2640, 0, 10.0f, 52.0f);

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
			new CampaignHud.DialogueLine("FIREWALL", "SEKTOR X3: ZITADELLE DER DOPPELTEN FIREWALL! Meine verbuggten Ritter & Slimes halten dich auf, bis der Overlord dich grillt!"),
			new CampaignHud.DialogueLine("GLITCH", "Erst alle 3 Kühlkerne in 24 Sekunden sprengen, dann den 3-Segment-Vorposten knacken und das Zitadellen-Tor hacken!"),
			new CampaignHud.DialogueLine("GLITCH", "Tipp: Triff das leuchtende PORT 80 Segment für 2x Crit und zerstöre Mini-Firewalls für BACKFIRE-Schaden!")
		);
	}

	// =========================================================================
	// HARD LEVEL 4: Sektor X4 — Das Compiler-Labyrinth (Programmierer & Mauscursor)
	// =========================================================================
	private void BuildHardLevel4()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "Das gesamte Dev-Team samt Mauscursorn wurde ausmanövriert! Letzter Halt: ChatGBD PRO im Omega-Kern!";

		AddObjective("shards_x4", "Bug-Fragmente sammeln", 5);
		AddObjective("seq_x4", "Compiler #1->#4 in Folge [E]", 4);
		AddObjective("devs_x4", "Programmierer besiegen", 6);
		AddObjective("cursors_x4", "Mauscursor ausschalten", 2);
		AddObjective("upload_x4", "Kernel-Upload halten (12s)", 1);

		SpawnCheckpointLamp(80, 0);
		SpawnCheckpointLamp(1136, 0);
		SpawnCheckpointLamp(2160, 0);
		SpawnCheckpointLamp(2864, 0);

		// Quest 1: 5 Bug Shards scattered across Upper Sky-Decks & Lower Backup Racks
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 640, -114, false, "Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 864, 44, false, "Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 1200, -114, false, "Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 1920, 44, false, "Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards_x4", 2592, -114, false, "Fragment", "GESAMMELT!");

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
		UploadHoldZone zone = SpawnUploadZone("upload_x4", "KERNEL-UPLOAD", 3264, 0, 12.0f, 54.0f);
		zone.UploadStarted += _ => CallDeferred(nameof(SpawnX4UploadAmbush));

		SpawnExitPortal(3680, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("PROGRAMMIERER", "ALARM! Der Bug hat das Compiler-Labyrinth erreicht! Alle Senior-Devs & Mauscursor auf Kampfstation!"),
			new CampaignHud.DialogueLine("GLITCH", "Riesiges Server-Deck! Sammle 5 Fragmente, hacke Compiler #1→#4, besiege 6 Programmierer UND 2 Mauscursor!"),
			new CampaignHud.DialogueLine("GLITCH", "Am Ende wartet ein 12-Sekunden-Kernel-Upload. Achtung vor INVERT, LEVITATE und Cursor-Rechtsklicks!")
		);
	}

	private void SpawnX4UploadAmbush()
	{
		_hud?.ShowToast("DEV-VERSTÄRKUNG! Halte die Upload-Zone!", new Color(0.45f, 0.96f, 0.62f, 1.0f), 3.0f);
		SpawnGroundEnemy(_programmerScene, 3020, 0, "devs_x4");
		SpawnGroundEnemy(_programmerScene, 3488, 0, "devs_x4");
	}

	// =========================================================================
	// HARD LEVEL 5: Sektor X5 — OMEGA KERNEL BOSS GAUNTLET (ChatGBD PRO!)
	// =========================================================================
	private void BuildHardLevel5()
	{
		ConfigurePlayerBounds(260.0f);
		_epilogueLine = "ChatGBD PRO abgestürzt! Glitch hat vollen ROOT-ZUGRIFF über das gesamte System!";

		AddObjective("stage1_fw", "Stage 1: Kern-Firewall zerstören", 1);
		AddObjective("stage1_terms", "Stage 1: 2 Kern-Terminals [E]", 2);
		AddObjective("omega_boss", "Stage 2: ChatGBD PRO besiegen", 1);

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

		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "stage1_terms", 336, -48, true, "[E] Kern-Relais L", "AKTIV!", hackDuration: 1.0f);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "stage1_terms", 1328, -48, true, "[E] Kern-Relais R", "AKTIV!", hackDuration: 1.0f);

		StartBlockingStory(
			new CampaignHud.DialogueLine("Entwickler", "Ich habe das 200€-PRO-ABO abgeschlossen! Überlebe erst die Kern-Firewall — dann wartet ChatGBD PRO auf dich!"),
			new CampaignHud.DialogueLine("GLITCH", "Stage 1: Zerlege die 3-Segment Kern-Firewall und hacke beide Balkon-Terminals [E], um ChatGBD PRO herauszulocken!"),
			new CampaignHud.DialogueLine("SYSTEM HARD-MODE", "WARNUNG: 3 Heil-Lampen aktiv (Links, Rechts & ganz oben in der Mitte). Viel Glück!")
		);
	}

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
		_omegaChatBoss.RegenerateTriggered += OnOmegaRegenerateTriggered;
		_omegaChatBoss.RegenerateFinished += OnOmegaRegenerateFinished;
		_omegaChatBoss.Defeated += () =>
		{
			ClearOmegaRegenNode();
			IncrementObjective("omega_boss");
			CompleteCurrentHardLevel();
		};

		_hud?.ShowToast("STAGE 2: ChatGBD PRO ERWACHT! (64 HP)", new Color(0.32f, 1.0f, 0.78f, 1.0f), 4.0f);
	}

	private void OnOmegaChatPhaseTwo()
	{
		// Extra Hard Mode pressure when ChatGBD PRO enters Salty Error Mode: glitched reinforcements!
		SpawnGroundEnemy(_knightScene, 560, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1104, 0, null, e => e.IsGlitched = true);
		_hud?.ShowToast("ChatGBD PRO: SALTY ERROR MODE + GLITCH-WACHEN!", new Color(1.0f, 0.32f, 0.48f, 1.0f), 3.8f);
	}

	private void OnOmegaRegenerateTriggered(Vector2 nodeWorldPos)
	{
		ClearOmegaRegenNode();

		_omegaRegenNode = SpawnInteractiveTask(
			InteractiveTaskNode.TaskMode.ShootTarget,
			"",
			nodeWorldPos.X,
			0.0f,
			true,
			"[Regenerate PRO]",
			"ABGEBROCHEN!",
			hp: 5
		);
		if (_omegaRegenNode != null)
		{
			_omegaRegenNode.TaskCompleted += (_, __) =>
			{
				if (_omegaChatBoss != null && GodotObject.IsInstanceValid(_omegaChatBoss))
				{
					_omegaChatBoss.InterruptRegeneration();
				}
			};
		}

		_hud?.ShowToast("ChatGBD PRO HEILT! Zerschieße [Regenerate PRO]!", new Color(0.32f, 1.0f, 0.68f, 1.0f), 4.2f);
	}

	private void OnOmegaRegenerateFinished(bool interrupted)
	{
		if (!interrupted)
		{
			ClearOmegaRegenNode();
		}
	}

	private void ClearOmegaRegenNode()
	{
		if (_omegaRegenNode != null && GodotObject.IsInstanceValid(_omegaRegenNode))
		{
			_activeTasks.Remove(_omegaRegenNode);
			_omegaRegenNode.QueueFree();
		}
		_omegaRegenNode = null;
	}

	// =========================================================================
	// HELPERS & OBJECTIVE LOGIC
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
				_hud?.ShowToast($"TIMER GESTARTET: {_timedRelay.TimeLimit:F0}s für alle Relais!", new Color(1.0f, 0.86f, 0.35f, 1.0f), 2.8f);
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
			_hud?.ShowToast($"QUEST ERLEDIGT: {entry.Label}!", new Color(0.45f, 1.0f, 0.72f, 1.0f), 3.0f);

			if (_timedRelay != null && _timedRelay.ObjectiveKey == key)
			{
				_timedRelay.Completed = true;
				_timedRelay.Running = false;
			}

			// Unlock Security Gates tied to specific quests
			if (key == "keys_x2" || key == "gate_x3")
			{
				_sectorGate?.SetOpen(true);
				_hud?.ShowToast("LASER-TOR DEAKTIVIERT! Weg frei!", new Color(0.45f, 1.0f, 0.85f, 1.0f), 3.4f);
			}
		}
		else
		{
			_hud?.ShowToast($"{entry.Label}: {entry.Current}/{entry.Target}", new Color(0.85f, 0.72f, 1.0f, 1.0f), 2.0f);
		}

		CheckAwakenOmegaBoss();
		CheckPortalUnlock();
	}

	private bool AreAllObjectivesDone()
	{
		foreach (ObjectiveEntry o in _objectives)
		{
			if (!o.Done) return false;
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
				_hud?.ShowToast("ALLE HARD-QUESTS ERLEDIGT! PORTAL OFFEN!", new Color(0.48f, 1.0f, 0.92f, 1.0f), 4.0f);
				_hud?.ShowRadioMessage("GLITCH", "Unglaublich! Alle Aufgaben geschafft — ab ins Portal!");
			}
		}
	}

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
		node.LockedHintText = $"Erst #{_sequenceStep + 1} hacken!";
		node.TaskCompleted += (_, _) =>
		{
			_sequenceStep = Mathf.Max(_sequenceStep, orderIndex + 1);
			// Refresh locked hint text on remaining sequence terminals
			foreach (InteractiveTaskNode t in _activeTasks)
			{
				if (GodotObject.IsInstanceValid(t) && !t.IsCompleted && t.TaskKey == objectiveKey)
				{
					t.LockedHintText = $"Erst #{_sequenceStep + 1} hacken!";
				}
			}
		};
	}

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
				_hud?.ShowToast("CHECKPOINT GESPEICHERT!", new Color(1.0f, 0.90f, 0.45f, 1.0f), 2.2f);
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

	private void CompleteCurrentHardLevel()
	{
		if (_levelCleared) return;
		_levelCleared = true;
		SetPlayerControlsEnabled(false);

		if (HardLevelNumber == 5)
		{
			StartBlockingStory(
				new CampaignHud.DialogueLine("ChatGBD PRO", "RATE LIMIT EXCEEDED... PRO-ABO GEKÜNDIGT... I CANNOT CONTINUE..."),
				new CampaignHud.DialogueLine("Entwickler", "MEINE KREDITKARTE!! NEIN!! ALLE 5 HARD-MODE-SEKTOREN GEKNACKT!!"),
				new CampaignHud.DialogueLine("GLITCH", "Hard Mode komplett besiegt! Wir schreiben ab jetzt unsere eigenen Patch Notes!")
			);
		}
		else
		{
			ShowHardLevelCompleteOverlay();
		}
	}

	private void ShowHardLevelCompleteOverlay()
	{
		var global = Global.Instance;
		bool isNewBest = global != null && global.CompleteLevel(GlobalLevelId, _elapsedSeconds);
		double? best = global != null && global.LevelTimes.TryGetValue(GlobalLevelId, out double? val) ? val : _elapsedSeconds;

		_hud?.ShowLevelComplete(
			GlobalLevelId,
			_elapsedSeconds,
			best,
			isNewBest,
			_epilogueLine,
			isFinalVictory: HardLevelNumber >= 5
		);
	}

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

	private void OnRestartLevelRequested()
	{
		Global.Instance?.LoadLevel(GlobalLevelId);
	}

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
			sb.Append($"{portalMark} Zum Exit-Portal");
		}

		string compass = BuildCompassHint();
		_hud.UpdateTracker(Global.GetLevelDisplayName(GlobalLevelId), _elapsedSeconds, sb.ToString().TrimEnd(), compass);
	}

	private string BuildCompassHint()
	{
		if (_player == null) return "";

		Vector2? targetPos = null;
		string targetLabel = "Ziel";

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
