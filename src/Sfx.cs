using Godot;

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

	private Sfx(string file, float volumeDb)
	{
		_stream = GD.Load<AudioStream>($"res://assets/audio/sfx/{file}");
		_volumeDb = volumeDb;
		_name = "Sfx" + System.IO.Path.GetFileNameWithoutExtension(file);
	}

	// Reuse one voice per sound and source. It follows the actor and pauses with the level.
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
