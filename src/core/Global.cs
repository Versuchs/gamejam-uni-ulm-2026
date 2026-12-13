using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>Autoload singleton that manages game progression, level metadata, and save persistence.</summary>
public partial class Global : Node
{
    private const string SavePath = "user://savegame.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    /// <summary>Serializable record storing the best completion time for a level.</summary>
    /// <param name="Level">The one-based level identifier.</param>
    /// <param name="Time">The best completion time in seconds, or null if not yet completed.</param>
    private record LevelTime(int Level, double? Time);
    /// <summary>Serializable record storing the lowest death count for a level.</summary>
    /// <param name="Level">The one-based level identifier.</param>
    /// <param name="Deaths">The fewest deaths recorded, or null if not yet completed.</param>
    private record LevelDeath(int Level, int? Deaths);
    /// <summary>Serializable payload representing the persisted game save state.</summary>
    /// <param name="CurrentLevel">The active or last played level number.</param>
    /// <param name="UnlockedLevel">The highest unlocked normal-mode level.</param>
    /// <param name="LevelTimes">The array of recorded best level times.</param>
    /// <param name="UnlockedHardLevel">The highest unlocked hard-mode level.</param>
    /// <param name="LevelDeaths">The array of recorded best level death counts.</param>
    private record SaveData(int CurrentLevel, int UnlockedLevel, LevelTime[] LevelTimes, int UnlockedHardLevel = 1, LevelDeath[] LevelDeaths = null);

    public static Global Instance { get; private set; }

    public int CurrentLevel { get; set; } = 1;
    public int UnlockedLevel { get; set; } = 1;
    public int UnlockedHardLevel { get; set; } = 1;
    public bool OpenLevelSelectInHardMode { get; set; } = false;
    public bool HasSaveFile { get; private set; }

    public Dictionary<int, double?> LevelTimes { get; set; } = new()
    {
        { 1, null }, { 2, null }, { 3, null }, { 4, null }, { 5, null },
        { 6, null }, { 7, null }, { 8, null }, { 9, null }, { 10, null }
    };

    public Dictionary<int, int?> LevelDeaths { get; set; } = new()
    {
        { 1, null }, { 2, null }, { 3, null }, { 4, null }, { 5, null },
        { 6, null }, { 7, null }, { 8, null }, { 9, null }, { 10, null }
    };

    /// <summary>Resolves the scene resource path for the given level number.</summary>
    /// <param name="levelNumber">The level number between 1 and 10.</param>
    /// <returns>The Godot resource path to the corresponding level scene.</returns>
    public static string GetLevelScenePath(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        if (clamped >= 6)
        {
            return $"res://scenes/levels/hard_level_{clamped - 5}.tscn";
        }
        return $"res://scenes/levels/level_{clamped}.tscn";
    }

    /// <summary>Gets the full display title for the given level number.</summary>
    /// <param name="levelNumber">The level number to look up.</param>
    /// <returns>The formatted display name of the level.</returns>
    public static string GetLevelDisplayName(int levelNumber) => levelNumber switch
    {
        1 => "Lvl 1: The Fantasy Game",
        2 => "Lvl 2: First Glitches",
        3 => "Lvl 3: Firewall Lockdown",
        4 => "Lvl 4: Developer Realm",
        5 => "Lvl 5: Last Hope: ChatGBD",
        6 => "X1: Corrupted Fantasy",
        7 => "X2: Debugger Spire",
        8 => "X3: Firewall Citadel",
        9 => "X4: Developer Labyrinth",
        10 => "X5: Last Hope: ChatGBD PRO",
        _ => $"Level {levelNumber}"
    };

    /// <summary>Gets the short theme tag associated with the given level number.</summary>
    /// <param name="levelNumber">The level number to look up.</param>
    /// <returns>The short tag name for the level, or an empty string if unknown.</returns>
    public static string GetLevelEnemyTag(int levelNumber) => levelNumber switch
    {
        1 => "The Fantasy Game",
        2 => "First Glitches",
        3 => "Firewall Lockdown",
        4 => "Developer Realm",
        5 => "Last Hope: ChatGBD",
        6 => "Corrupted Fantasy",
        7 => "Debugger Spire",
        8 => "Firewall Citadel",
        9 => "Developer Labyrinth",
        10 => "Last Hope: ChatGBD PRO",
        _ => ""
    };

    /// <summary>Starts a new playthrough from level 1, saves progress, and opens the story intro.</summary>
    public void StartNewGame()
    {
        CurrentLevel = 1;
        UnlockedLevel = Mathf.Max(1, UnlockedLevel);
        SaveGame();
        GetTree().ChangeSceneToFile(StoryIntro.ScenePath);
    }

    /// <summary>Loads the player's current unlocked level to resume the game.</summary>
    public void ContinueGame()
    {
        int target = CurrentLevel >= 6
            ? Mathf.Clamp(CurrentLevel, 6, 5 + Mathf.Clamp(UnlockedHardLevel, 1, 5))
            : Mathf.Clamp(CurrentLevel, 1, Mathf.Clamp(UnlockedLevel, 1, 5));
        LoadLevel(target);
    }

    /// <summary>Unpauses the game, hides the cursor, and switches to the specified level scene.</summary>
    /// <param name="levelNumber">The level number to load, clamped between 1 and 10.</param>
    public void LoadLevel(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        CurrentLevel = clamped;
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Hidden;
        GetTree().ChangeSceneToFile(GetLevelScenePath(clamped));
    }

    /// <summary>Records completion stats for a level, unlocks the next level, and saves progress.</summary>
    /// <param name="levelNumber">The completed level number between 1 and 10.</param>
    /// <param name="elapsedSeconds">The completion duration in seconds.</param>
    /// <param name="deaths">The number of player deaths during the run.</param>
    /// <returns>True if the completion time set a new personal best; otherwise false.</returns>
    public bool CompleteLevel(int levelNumber, double elapsedSeconds, int deaths = 0)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        bool isNewBest = false;

        if (!LevelTimes.TryGetValue(clamped, out double? existing) || existing == null || elapsedSeconds < existing.Value)
        {
            LevelTimes[clamped] = elapsedSeconds;
            isNewBest = true;
        }

        if (!LevelDeaths.TryGetValue(clamped, out int? existingDeaths) || existingDeaths == null || deaths < existingDeaths.Value)
        {
            LevelDeaths[clamped] = Mathf.Max(0, deaths);
        }

        if (clamped >= 6)
        {
            int hardIdx = clamped - 5;
            if (hardIdx < 5)
            {
                UnlockedHardLevel = Mathf.Max(UnlockedHardLevel, hardIdx + 1);
                CurrentLevel = clamped + 1;
            }
            else
            {
                UnlockedHardLevel = 5;
                CurrentLevel = 10;
            }
        }
        else if (clamped < 5)
        {
            UnlockedLevel = Mathf.Max(UnlockedLevel, clamped + 1);
            CurrentLevel = clamped + 1;
        }
        else
        {
            UnlockedLevel = 5;
            CurrentLevel = 5;
        }

        SaveGame();
        return isNewBest;
    }

    /// <summary>Clears the saved time and death records for a specific level and persists the change.</summary>
    /// <param name="levelNumber">The level number whose records should be cleared.</param>
    public void ResetLevelRecord(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        LevelTimes[clamped] = null;
        LevelDeaths[clamped] = null;
        SaveGame();
    }

    /// <summary>Initializes the singleton instance, loads audio settings, wires menu SFX, and loads save data.</summary>
    public override void _Ready()
    {
        Instance = this;
        AudioSettings.Load();
        Sfx.ConnectMenuButtons(this);
        LoadGame();
    }

    /// <summary>Serializes the current game progress and level records to JSON.</summary>
    /// <returns>A formatted JSON string representing the current save state.</returns>
    private string SerializeGame()
    {
        var times = LevelTimes.Select(pair => new LevelTime(pair.Key, pair.Value)).ToArray();
        var deaths = LevelDeaths.Select(pair => new LevelDeath(pair.Key, pair.Value)).ToArray();
        return JsonSerializer.Serialize(new SaveData(CurrentLevel, UnlockedLevel, times, UnlockedHardLevel, deaths), JsonOptions);
    }

    /// <summary>Writes the current save data atomically to disk.</summary>
    /// <returns>True if the save succeeded; otherwise false.</returns>
    public bool SaveGame()
    {
        var path = ProjectSettings.GlobalizePath(SavePath);
        try
        {
            var json = SerializeGame();
            // Replace the previous save only after the new file is complete.
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, true);
            HasSaveFile = true;
            GD.Print($"Spielstand gespeichert\n{json}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushError($"Could not save game: {ex.Message}");
            return false;
        }
    }

    /// <summary>Loads and validates saved game progress from disk.</summary>
    /// <returns>True if a valid save file was loaded; otherwise false.</returns>
    public bool LoadGame()
    {
        var path = ProjectSettings.GlobalizePath(SavePath);
        if (!File.Exists(path))
        {
            GD.Print($"Kein Spielstand gefunden. Aktuelle Daten\n{SerializeGame()}");
            return false;
        }

        try
        {
            var data = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(path), JsonOptions);
            if (data?.LevelTimes == null || data.CurrentLevel < 1 || data.UnlockedLevel < 1)
                throw new JsonException("Invalid level data.");

            var times = LevelTimes.Keys.ToDictionary(level => level, _ => (double?)null);
            foreach (var entry in data.LevelTimes)
            {
                if (entry == null || entry.Level < 1 || entry.Time < 0)
                    throw new JsonException("Invalid level time.");

                times[entry.Level] = entry.Time;
            }

            var deaths = LevelDeaths.Keys.ToDictionary(level => level, _ => (int?)null);
            if (data.LevelDeaths != null)
            {
                foreach (var entry in data.LevelDeaths)
                {
                    if (entry != null && entry.Level >= 1 && entry.Deaths >= 0)
                    {
                        deaths[entry.Level] = entry.Deaths;
                    }
                }
            }

            CurrentLevel = data.CurrentLevel;
            UnlockedLevel = data.UnlockedLevel;
            UnlockedHardLevel = Mathf.Clamp(data.UnlockedHardLevel <= 0 ? 1 : data.UnlockedHardLevel, 1, 5);
            LevelTimes = times;
            LevelDeaths = deaths;
            HasSaveFile = true;
            GD.Print($"Spielstand geladen\n{SerializeGame()}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning($"Could not load game: {ex.Message}");
            return false;
        }
    }
}
