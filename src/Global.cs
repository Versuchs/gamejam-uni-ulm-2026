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
    private record SaveData(int CurrentLevel, int UnlockedLevel, LevelTime[] LevelTimes);

    public static Global Instance { get; private set; }

    public int CurrentLevel { get; set; } = 1;
    public int UnlockedLevel { get; set; } = 1;

    public Dictionary<int, double?> LevelTimes { get; set; } = new()
    {
        { 1, null },
        { 2, null },
        { 3, null },
        { 4, null },
        { 5, null }
    };

    public override void _Ready()
    {
        Instance = this;
        LoadGame();
    }

    private string SerializeGame()
    {
        var times = LevelTimes.Select(pair => new LevelTime(pair.Key, pair.Value)).ToArray();
        return JsonSerializer.Serialize(new SaveData(CurrentLevel, UnlockedLevel, times), JsonOptions);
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
            LevelTimes = times;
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
