using Godot;

/// <summary>
/// One-shot trigger zone that displays a story radio message or dialogue when the player walks through.
/// </summary>
public partial class StoryTriggerZone : Area2D
{
	[Signal]
	public delegate void StoryTriggeredEventHandler(string speaker, string message, bool blocking);

	private string _speaker = "GLITCH";
	private string _message = "";
	private bool _blocking;
	private Vector2 _boxSize = new Vector2(40.0f, 140.0f);
	private bool _fired;

	public void Configure(string speaker, string message, Vector2 boxSize, bool blocking = false)
	{
		_speaker = speaker;
		_message = message;
		_boxSize = boxSize;
		_blocking = blocking;
	}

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
