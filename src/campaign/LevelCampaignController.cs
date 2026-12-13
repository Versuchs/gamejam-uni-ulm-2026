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
	private InteractiveTaskNode _activeRegenNode;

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

		// Build level content after scene tree is settled so physics raycasts see TileMapLayers!
		CallDeferred(nameof(SetupLevelDeferred));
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
		_hud?.ShowToast("Patch V1.0.1 löscht dich... Respawn am Checkpoint!", new Color(1.0f, 0.45f, 0.55f, 1.0f), 2.2f);
	}

	private void OnPlayerRespawned(Vector2 pos)
	{
		_hud?.ShowToast("Glitch wiederhergestellt!", new Color(0.75f, 0.52f, 1.0f, 1.0f), 1.8f);
	}

	// =========================================================================
	// LEVEL 1: Slimes & Ritter — "Sektor 01: Der Cache-Wald"
	// =========================================================================
	private void BuildLevel1()
	{
		ConfigurePlayerBounds(fallDeathY: 260.0f);
		_epilogueLine = "Sektor 01 korrumpiert! Das System alarmiert jetzt die Debug-Lupen in Sektor 02.";

		AddObjective("terminals", "Cache-Terminals hacken [E]", 3);
		AddObjective("knights", "Antivirus-Ritter besiegen", 2);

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

		// 3 Interactive Hacking Terminals
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 1208, -64, true, "[E] Cache hacken", "CACHE GEHACKT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 2360, -32, true, "[E] Cache hacken", "CACHE GEHACKT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "terminals", 3408, -16, true, "[E] Cache hacken", "CACHE GEHACKT!");

		// Story Trigger near first Knight
		SpawnStoryTrigger(860, -40, "GLITCH", "Vorsicht: Antivirus-Ritter! Ihr Schild blockt Schüsse von vorn — spring drüber oder greif von hinten an!");

		// Exit Portal at right end plateau
		SpawnExitPortal(3888, -16);

		StartBlockingStory(
			new CampaignHud.DialogueLine("SYSTEM V1.0.1", "Update gestartet: Unbekannter Bug 'Glitch' im Cache-Wald entdeckt. Löschung eingeleitet."),
			new CampaignHud.DialogueLine("GLITCH", "Schon wieder ein Patch?! Nicht mit mir! Steuerung: [A/D] Laufen, [W] Springen, [Pfeiltasten] Schießen."),
			new CampaignHud.DialogueLine("GLITCH", "Ich hacke 3 Cache-Terminals mit [E], schalte 2 Ritter aus und entkomme durch das Portal ganz rechts! Lampen heilen & speichern.")
		);
	}

	// =========================================================================
	// LEVEL 2: Ritter & Lupen — "Sektor 02: Klippen der Diagnose"
	// =========================================================================
	private void BuildLevel2()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "Die Debug-Lupen sind blind! Doch vor den Programmierern blockiert die FIREWALL-FESTUNG den Weg.";

		AddObjective("crystals", "Diagnose-Kristalle zerschießen", 3);
		AddObjective("magnifiers", "Debug-Lupen ausschalten", 2);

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
		SpawnAirEnemy(_magnifierScene, 904, -92, "magnifiers");   // Cliff #1 (44 px above Y=-48)
		SpawnAirEnemy(_magnifierScene, 1460, -48, "magnifiers");  // Mid-Left Meadow (48 px above Y=0)
		SpawnAirEnemy(_magnifierScene, 2160, -48, "magnifiers");  // Big Center Arena (48 px above Y=0)
		SpawnAirEnemy(_magnifierScene, 3640, -48, "magnifiers");  // Final Arena (48 px above Y=0)

		// 3 Shootable Diagnostic Crystals
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 904, -48, true, "Zerschießen!", "KRISTALL ZERSTÖRT!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 2160, 0, true, "Zerschießen!", "KRISTALL ZERSTÖRT!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "crystals", 3560, 0, true, "Zerschießen!", "KRISTALL ZERSTÖRT!", hp: 3);

		// Story Triggers
		SpawnStoryTrigger(740, -40, "GLITCH", "Eine Debug-Lupe! Wenn sie rot blinkt, spring über den Laserstrahl oder weich dem Fächer aus!");
		SpawnStoryTrigger(3280, -30, "SYSTEM V1.0.1", "Achtung: Letzte Diagnose-Station vor der Firewall. Alle Einheiten auf Maximum!");

		SpawnExitPortal(3940, 0);

		StartBlockingStory(
			new CampaignHud.DialogueLine("SYSTEM V1.0.1", "Sektor 02 aktiviert: Debug-Lupen und Ritter-Wachen scannen die Klippen nach dem Bug."),
			new CampaignHud.DialogueLine("GLITCH", "Zerschieße alle 3 Diagnose-Kristalle mit den Pfeiltasten und schalte mindestens 2 Lupen aus — dann öffnet sich das Portal!")
		);
	}

	// =========================================================================
	// LEVEL 3: Firewall + Verbuggte Ritter & Slimes — "Sektor 03: Die Firewall-Festung"
	// =========================================================================
	private void BuildLevel3()
	{
		ConfigurePlayerBounds(fallDeathY: 310.0f);
		_epilogueLine = "Die Haupt-Firewall ist durchgebrannt! Der Weg hoch in die Code-Wolken der Programmierer & Mauscursor ist frei!";

		AddObjective("cores", "Firewall-Kühlkerne sprengen", 3);
		AddObjective("firewall_boss", "Haupt-Firewall zerstören", 1);

		// Checkpoints (including one right outside the final boss arena!)
		SpawnCheckpointLamp(120, 0);
		SpawnCheckpointLamp(1380, 0);
		SpawnCheckpointLamp(2464, 32);
		SpawnCheckpointLamp(3180, 32);

		// Verbuggte Slimes & Verbuggte Ritter guarding the Firewall approaches!
		SpawnGroundEnemy(_slimeScene, 520, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 980, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 1220, 0, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_knightScene, 2240, 32, null, e => e.IsGlitched = true);
		SpawnGroundEnemy(_slimeScene, 2600, 32, null, e => e.IsGlitched = true);

		// Mid-level 2-Segment Firewall Outpost (configured before AddChild so HP/Segments initialize cleanly!)
		SpawnGroundEnemy(_firewallScene, 1820, 0, null, enemy =>
		{
			if (enemy is FirewallEnemy miniFw)
			{
				miniFw.SegmentCount = 2;
				miniFw.HpPerSegment = 7;
				miniFw.DetectionRange = 240.0f;
			}
		});

		// Final 4-Segment FIREWALL BOSS in the wide end arena (X = 3120..3792, Y = 32)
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
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 736, -48, true, "Kühlkern!", "ÜBERHITZT!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 1460, 0, true, "Kühlkern!", "ÜBERHITZT!", hp: 3);
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.ShootTarget, "cores", 2800, 32, true, "Kühlkern!", "ÜBERHITZT!", hp: 3);

		// Story Triggers
		SpawnStoryTrigger(1620, -20, "FIREWALL", "VORPOSTEN AKTIV! Spring über die Flammenwellen und zerstöre meine Mini-Türme!");
		SpawnStoryTrigger(3130, 0, "FIREWALL", "HAUPT-FIREWALL ONLINE! 4 Segmente — Feuerregen & Flammenwände aktiviert!");

		SpawnExitPortal(3740, 32);

		StartBlockingStory(
			new CampaignHud.DialogueLine("FIREWALL", "ZUGRIFF VERWEIGERT! Sektor 03 ist streng gesichert — selbst die verbuggten Ritter & Slimes stehen unter meinem Befehl!"),
			new CampaignHud.DialogueLine("GLITCH", "Whoa, heiß hier — und die verbuggten Wachen sind schneller als normal! Erst 3 Kühlkerne sprengen, dann die Haupt-Firewall zerlegen!")
		);
	}

	// =========================================================================
	// LEVEL 4: Programmierer & Mauscursor — "Sektor 04: Die Code-Wolken"
	// =========================================================================
	private void BuildLevel4()
	{
		// Level 4 floating islands extend down to Y = 976 -> generous FallDeathY!
		ConfigurePlayerBounds(fallDeathY: 1120.0f);
		_epilogueLine = "Alle Patch-Compiler sabotiert! Der verzweifelte Entwickler hat im System-Kern seine letzte Waffe geöffnet: ChatGBD!";

		AddObjective("shards", "Bug-Fragmente sammeln", 3);
		AddObjective("compilers", "Patch-Compiler hacken [E]", 2);
		AddObjective("devs", "Programmierer besiegen", 3);
		AddObjective("cursors", "Mauscursor ausschalten", 1);

		// Checkpoints along the main floating island chain
		SpawnCheckpointLamp(64, 0);
		SpawnCheckpointLamp(1048, -16);
		SpawnCheckpointLamp(2016, -32);
		SpawnCheckpointLamp(2960, 0);
		SpawnCheckpointLamp(3768, 80);

		// 6 Programmers guarding the floating code-islands
		SpawnGroundEnemy(_programmerScene, 512, 32, "devs");
		SpawnGroundEnemy(_programmerScene, 1440, -32, "devs");
		SpawnGroundEnemy(_programmerScene, 2216, 16, "devs");
		SpawnGroundEnemy(_programmerScene, 2960, 0, "devs");
		SpawnGroundEnemy(_programmerScene, 3568, 32, "devs");
		SpawnGroundEnemy(_programmerScene, 4224, 64, "devs");

		// 2 Mouse Cursors hunting Glitch across the cloud decks
		SpawnAirEnemy(_mouseCursorScene, 1240, -78, "cursors");
		SpawnAirEnemy(_mouseCursorScene, 3220, -36, "cursors");

		// 3 Floating Bug-Shard Orbs to collect
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 800, -68, false, "Bug-Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 1768, -52, false, "Bug-Fragment", "GESAMMELT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.CollectOrb, "shards", 3320, 12, false, "Bug-Fragment", "GESAMMELT!");

		// 2 Interactive Patch-Compilers to hack with [E]
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "compilers", 1480, -32, true, "[E] Compiler hacken", "SABOTIERT!");
		SpawnInteractiveTask(InteractiveTaskNode.TaskMode.InteractTerminal, "compilers", 3590, 32, true, "[E] Compiler hacken", "SABOTIERT!");

		// Story Trigger mid-level
		SpawnStoryTrigger(2000, -40, "PROGRAMMIERER", "Er sabotiert unseren Code! Schickt die Mauscursor — und Achtung vor 'INVERT' & 'LEVITATE'!");

		SpawnExitPortal(4512, 64);

		StartBlockingStory(
			new CampaignHud.DialogueLine("PROGRAMMIERER", "Hey!! Wer hat diesen Bug in den Production-Branch gemerged?! Mauscursor raus, sofort markieren und löschen!"),
			new CampaignHud.DialogueLine("GLITCH", "Programmierer UND Mauscursor! Pass auf die roten Code-Schüsse und die Markierungs-Flächen der Cursor auf!"),
			new CampaignHud.DialogueLine("GLITCH", "Sammle 3 Bug-Fragmente, hacke 2 Patch-Compiler [E], besiege 3 Programmierer und schalte mindestens 1 Mauscursor aus!")
		);
	}

	// =========================================================================
	// LEVEL 5: FINAL BOSS — "Sektor 05: ChatGBD System-Kern"
	// =========================================================================
	private void BuildLevel5()
	{
		ConfigurePlayerBounds(fallDeathY: 290.0f);
		_epilogueLine = "ChatGBD hat sein Token-Limit erreicht! Glitch lebt weiter — als offizielles Feature!";

		AddObjective("chatgbd_boss", "ChatGBD besiegen", 1);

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
			_chatBoss.RegenerateTriggered += OnChatGbdRegenerateTriggered;
			_chatBoss.RegenerateFinished += OnChatGbdRegenerateFinished;
			_chatBoss.Defeated += OnFinalBossDefeated;
		}

		StartBlockingStory(
			new CampaignHud.DialogueLine("Entwickler", "Nichts hat funktioniert... Meine letzte Hoffnung: ChatGBD! Bitte lösch diesen Bug für mich!!"),
			new CampaignHud.DialogueLine("ChatGBD", "Hallo! Als KI-Bug-Destroyer helfe ich dir gerne dabei, 'Glitch' mit völlig übertriebenen Prompts zu löschen!"),
			new CampaignHud.DialogueLine("GLITCH", "Der Entwickler promptet live! Immer wenn ChatGBD tippt (...) habe ich ein riesiges Zeitfenster zum Feuern — aber weich seinen gebündelten Prompt-Ringen aus!")
		);
	}

	private void OnChatGbdRegenerateTriggered(Vector2 nodeWorldPos)
	{
		ClearRegenNode();

		_activeRegenNode = SpawnInteractiveTask(
			InteractiveTaskNode.TaskMode.ShootTarget,
			"",
			nodeWorldPos.X,
			-16.0f,
			true,
			"[Regenerate]!",
			"ABGEBROCHEN!",
			hp: 4
		);
		if (_activeRegenNode != null)
		{
			_activeRegenNode.TaskCompleted += (_, __) =>
			{
				if (_chatBoss != null && GodotObject.IsInstanceValid(_chatBoss))
				{
					_chatBoss.InterruptRegeneration();
				}
			};
		}

		_hud?.ShowToast("ChatGBD HEILT! Zerschieße den [Regenerate]-Node!", new Color(0.35f, 1.0f, 0.68f, 1.0f), 4.2f);
	}

	private void OnChatGbdRegenerateFinished(bool interrupted)
	{
		if (!interrupted)
		{
			ClearRegenNode();
		}
	}

	private void ClearRegenNode()
	{
		if (_activeRegenNode != null && GodotObject.IsInstanceValid(_activeRegenNode))
		{
			_activeTasks.Remove(_activeRegenNode);
			_activeRegenNode.QueueFree();
		}
		_activeRegenNode = null;
	}

	private void OnFinalBossDefeated()
	{
		ClearRegenNode();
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
			_hud?.ShowToast($"TASK ERLEDIGT: {entry.Label}!", new Color(0.48f, 1.0f, 0.72f, 1.0f), 2.8f);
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
				_hud?.ShowToast("ALLE TASKS ERLEDIGT! EXIT-PORTAL OFFEN!", new Color(0.48f, 1.0f, 0.92f, 1.0f), 4.0f);
				_hud?.ShowRadioMessage("GLITCH", "Geschafft! Das Ausgangs-Portal ist offen — nichts wie durch!");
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
				_hud?.ShowToast("CHECKPOINT AKTIVIERT (Licht heilt dich!)", new Color(1.0f, 0.90f, 0.45f, 1.0f), 2.4f);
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
				new CampaignHud.DialogueLine("Entwickler", "NEIN!! Mein Pro-Abo ist abgelaufen!! Der Bug bleibt im Release!!"),
				new CampaignHud.DialogueLine("GLITCH", "Haha! 'It's not a bug, it's a feature!' Das System gehört jetzt uns!")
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
			sb.Append($"{portalMark} Zum Exit-Portal");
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
		string targetLabel = "Ziel";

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
