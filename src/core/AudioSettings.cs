using Godot;

/// <summary>Manages loading, saving, and updating audio bus volume levels.</summary>
public static class AudioSettings
{
	public const string Master = "Master";
	public const string Music = "Music";
	public const string Effects = "SFX";

	private const string Path = "user://audio.cfg";
	private static readonly string[] Buses = { Master, Music, Effects };

	/// <summary>Gets the current linear volume percentage of an audio bus.</summary>
	/// <param name="bus">The name of the audio bus.</param>
	/// <returns>The volume level as an integer percentage from 0 to 100.</returns>
	public static int GetVolume(string bus)
	{
		return Mathf.RoundToInt(AudioServer.GetBusVolumeLinear(AudioServer.GetBusIndex(bus)) * 100);
	}

	/// <summary>Sets the linear volume percentage of an audio bus.</summary>
	/// <param name="bus">The name of the audio bus.</param>
	/// <param name="percent">The target volume percentage clamped between 0 and 100.</param>
	public static void SetVolume(string bus, int percent)
	{
		AudioServer.SetBusVolumeLinear(AudioServer.GetBusIndex(bus), Mathf.Clamp(percent, 0, 100) / 100.0f);
	}

	/// <summary>Loads saved audio bus volume levels from the user configuration file.</summary>
	public static void Load()
	{
		using var config = new ConfigFile();
		if (config.Load(Path) != Error.Ok)
		{
			return;
		}

		foreach (string bus in Buses)
		{
			SetVolume(bus, config.GetValue("volume", bus, 100).AsInt32());
		}
	}

	/// <summary>Saves the current audio bus volume levels to the user configuration file.</summary>
	public static void Save()
	{
		using var config = new ConfigFile();
		foreach (string bus in Buses)
		{
			config.SetValue("volume", bus, GetVolume(bus));
		}

		Error error = config.Save(Path);
		if (error != Error.Ok)
		{
			GD.PushWarning($"Could not save audio settings ({error}).");
		}
	}
}
