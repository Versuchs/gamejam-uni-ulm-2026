using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class Global : Node
{
    private const string SavePath = "user://savegame.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private record LevelTime(int Level, double? Time);
    private record LevelDeath(int Level, int? Deaths);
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

    public static string GetLevelScenePath(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        if (clamped >= 6)
        {
            return $"res://scenes/hard_level_{clamped - 5}.tscn";
        }
        return $"res://scenes/level_{clamped}.tscn";
    }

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

    public void StartNewGame()
    {
        CurrentLevel = 1;
        UnlockedLevel = Mathf.Max(1, UnlockedLevel);
        SaveGame();
        GetTree().ChangeSceneToFile(StoryIntro.ScenePath);
    }

    public void ContinueGame()
    {
        int target = CurrentLevel >= 6
            ? Mathf.Clamp(CurrentLevel, 6, 5 + Mathf.Clamp(UnlockedHardLevel, 1, 5))
            : Mathf.Clamp(CurrentLevel, 1, Mathf.Clamp(UnlockedLevel, 1, 5));
        LoadLevel(target);
    }

    public void LoadLevel(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        CurrentLevel = clamped;
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Hidden;
        GetTree().ChangeSceneToFile(GetLevelScenePath(clamped));
    }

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

    public void ResetLevelRecord(int levelNumber)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        LevelTimes[clamped] = null;
        LevelDeaths[clamped] = null;
        SaveGame();
    }

    public override void _Ready()
    {
        Instance = this;
        AudioSettings.Load();
        Sfx.ConnectMenuButtons(this);
        LoadGame();
    }

    private string SerializeGame()
    {
        var times = LevelTimes.Select(pair => new LevelTime(pair.Key, pair.Value)).ToArray();
        var deaths = LevelDeaths.Select(pair => new LevelDeath(pair.Key, pair.Value)).ToArray();
        return JsonSerializer.Serialize(new SaveData(CurrentLevel, UnlockedLevel, times, UnlockedHardLevel, deaths), JsonOptions);
    }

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
