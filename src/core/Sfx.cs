using Godot;

/// <summary>Defines preloaded sound effects and helper methods for positional and UI playback.</summary>
public sealed class Sfx
{
	public static readonly Sfx Walk = new("Walk.wav", -2);
	public static readonly Sfx Jump = new("Jump.wav", 5);
	public static readonly Sfx AttackEnemy = new("AttackEnemy.wav", -11);
	public static readonly Sfx PlayerHit = new("PlayerHit.wav", 5);
	public static readonly Sfx Death = new("Death.wav", 5);
	public static readonly Sfx Heal = new("Heal.wav", 3);
	public static readonly Sfx PortalSuck = new("PortalSuck.wav", -4);
	public static readonly Sfx SlimeJump = new("SlimeJump.wav", -2);
	public static readonly Sfx BeamCharge = new("BeamCharge.wav", -14);
	public static readonly Sfx BeamShot = new("BeamShot.wav", -5);
	public static readonly Sfx FireAttack = new("FireAttack.wav", 4);
	public static readonly Sfx ProgrammerAttack = new("ProgrammerAttack.wav", -8);
	public static readonly Sfx ChatGbdAttack = new("ChatGBDAttack.wav", 6);
	public static readonly Sfx MouseClick = new("MouseClick.mp3", -7);

	private readonly AudioStream _stream;
	private readonly float _volumeDb;
	private readonly string _name;

	/// <summary>Initializes a sound effect definition with its audio asset and base volume.</summary>
	/// <param name="file">The audio file name under the SFX assets directory.</param>
	/// <param name="volumeDb">The base playback volume in decibels.</param>
	private Sfx(string file, float volumeDb)
	{
		_stream = GD.Load<AudioStream>($"res://assets/audio/sfx/{file}");
		_volumeDb = volumeDb;
		_name = "Sfx" + System.IO.Path.GetFileNameWithoutExtension(file);
	}

	// Reuse one voice per sound and source. It follows the actor and pauses with the level.
	/// <summary>Plays this sound effect from a 2D node, reusing or creating an attached audio player.</summary>
	/// <param name="source">The 2D node emitting the sound.</param>
	/// <param name="pitch">The pitch multiplier for playback.</param>
	/// <param name="gainDb">Additional volume offset in decibels.</param>
	/// <returns>The <see cref="AudioStreamPlayer2D"/> used to play the sound.</returns>
	public AudioStreamPlayer2D Play(Node2D source, float pitch = 1.0f, float gainDb = 0.0f)
	{
		var player = source.GetNodeOrNull<AudioStreamPlayer2D>(_name);
		if (player == null)
		{
			player = new AudioStreamPlayer2D
			{
				Name = _name,
				Stream = _stream,
				Bus = AudioSettings.Effects,
				MaxDistance = 520.0f,
				PanningStrength = 0.5f
			};
			source.AddChild(player);
		}

		player.VolumeDb = _volumeDb + gainDb;
		player.PitchScale = pitch;
		player.Play();
		return player;
	}

	/// <summary>Creates a non-positional audio player attached to a parent node for menu playback.</summary>
	/// <param name="parent">The parent node that will own the created player.</param>
	/// <returns>The newly created <see cref="AudioStreamPlayer"/>.</returns>
	public AudioStreamPlayer CreateMenuPlayer(Node parent)
	{
		var player = new AudioStreamPlayer
		{
			Name = _name,
			Stream = _stream,
			VolumeDb = _volumeDb,
			Bus = AudioSettings.Effects,
			ProcessMode = Node.ProcessModeEnum.Always
		};
		parent.AddChild(player);
		return player;
	}

	// Keep clicks audible in pause menus and across scene changes.
	/// <summary>Connects a shared click sound to all buttons added to the scene tree.</summary>
	/// <param name="autoload">The persistent autoload node hosting the click audio player.</param>
	public static void ConnectMenuButtons(Node autoload)
	{
		var click = MouseClick.CreateMenuPlayer(autoload);
		var playClick = Callable.From(() => click.Play());
		autoload.GetTree().NodeAdded += node =>
		{
			if (node is BaseButton button && !button.IsConnected(BaseButton.SignalName.ButtonDown, playClick))
			{
				button.Connect(BaseButton.SignalName.ButtonDown, playClick);
			}
		};
	}
}
