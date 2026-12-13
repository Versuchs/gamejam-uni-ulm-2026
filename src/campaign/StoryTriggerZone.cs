using Godot;

/// <summary>
/// One-shot trigger zone that displays a story radio message or dialogue when the player walks through.
/// </summary>
public partial class StoryTriggerZone : Area2D
{
	/// <summary>
	/// Emitted once when the player enters the trigger zone.
	/// </summary>
	/// <param name="speaker">Speaker name for the triggered story message.</param>
	/// <param name="message">Dialogue or radio message text to display.</param>
	/// <param name="blocking">Whether the triggered message blocks gameplay.</param>
	[Signal]
	public delegate void StoryTriggeredEventHandler(string speaker, string message, bool blocking);

	private string _speaker = "GLITCH";
	private string _message = "";
	private bool _blocking;
	private Vector2 _boxSize = new Vector2(40.0f, 140.0f);
	private bool _fired;

	/// <summary>
	/// Configures the speaker, message text, trigger box dimensions, and blocking mode.
	/// </summary>
	/// <param name="speaker">Speaker name shown with the message.</param>
	/// <param name="message">Story text to display when triggered.</param>
	/// <param name="boxSize">Size of the rectangular trigger collision box.</param>
	/// <param name="blocking">Whether the dialogue should pause gameplay until dismissed.</param>
	public void Configure(string speaker, string message, Vector2 boxSize, bool blocking = false)
	{
		_speaker = speaker;
		_message = message;
		_boxSize = boxSize;
		_blocking = blocking;
	}

	/// <summary>
	/// Initializes collision filtering, trigger box shape, and body entry listener.
	/// </summary>
	public override void _Ready()
	{
		CollisionLayer = 0u;
		CollisionMask = 1u;
		Monitorable = false;

		var shape = new CollisionShape2D
		{
			Shape = new RectangleShape2D { Size = _boxSize }
		};
		AddChild(shape);
		BodyEntered += OnBodyEntered;
	}

	/// <summary>
	/// Fires the story trigger signal once on player entry and frees the zone.
	/// </summary>
	/// <param name="body">Physics body that entered the trigger zone.</param>
	private void OnBodyEntered(Node2D body)
	{
		if (_fired || body == null || !body.IsInGroup("player"))
		{
			return;
		}

		_fired = true;
		EmitSignal(SignalName.StoryTriggered, _speaker, _message, _blocking);
		QueueFree();
	}
}
