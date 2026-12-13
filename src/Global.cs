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
    private record SaveData(int CurrentLevel, int UnlockedLevel, LevelTime[] LevelTimes, int UnlockedHardLevel = 1);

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
        1 => "Sector 01: Cache Woods",
        2 => "Sector 02: Diagnostic Cliffs",
        3 => "Sector 03: Firewall Fortress",
        4 => "Sector 04: Code Clouds",
        5 => "Sector 05: ChatGBD Core (BOSS)",
        6 => "Sector X1: Cursed Labyrinth",
        7 => "Sector X2: Tower of 1000 Lenses",
        8 => "Sector X3: Twin Firewall Citadel",
        9 => "Sector X4: Compiler Labyrinth",
        10 => "Sector X5: ChatGBD PRO CORE (BOSS)",
        _ => $"Level {levelNumber}"
    };

    public static string GetLevelEnemyTag(int levelNumber) => levelNumber switch
    {
        1 => "Slimes & Knights",
        2 => "Knights & Magnifiers",
        3 => "Firewall + Glitched Knights & Slimes",
        4 => "Programmers & Mouse Cursors",
        5 => "FINAL BOSS: ChatGBD",
        6 => "Sequence + Lockdown (Slimes/Knights)",
        7 => "Timed Relays + Upload (Knights/Magnifiers)",
        8 => "Firewall + Glitched Knights & Slimes",
        9 => "Sequence + Upload (Programmers/Cursors)",
        10 => "BOSS GAUNTLET: Firewall + ChatGBD PRO",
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

    public bool CompleteLevel(int levelNumber, double elapsedSeconds)
    {
        int clamped = Mathf.Clamp(levelNumber, 1, 10);
        bool isNewBest = false;

        if (!LevelTimes.TryGetValue(clamped, out double? existing) || existing == null || elapsedSeconds < existing.Value)
        {
            LevelTimes[clamped] = elapsedSeconds;
            isNewBest = true;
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
        return JsonSerializer.Serialize(new SaveData(CurrentLevel, UnlockedLevel, times, UnlockedHardLevel), JsonOptions);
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

            CurrentLevel = data.CurrentLevel;
            UnlockedLevel = data.UnlockedLevel;
            UnlockedHardLevel = Mathf.Clamp(data.UnlockedHardLevel <= 0 ? 1 : data.UnlockedHardLevel, 1, 5);
            LevelTimes = times;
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
