using Godot;

/// <summary>Base controller for multi-panel story comic sequences with keyboard navigation.</summary>
public abstract partial class StoryComic : Control
{
	private int _shot;
	protected abstract int ShotCount { get; }
	/// <summary>Displays the comic shot at the specified index.</summary>
	/// <param name="index">The zero-based shot index to render.</param>
	protected abstract void ShowShot(int index);
	/// <summary>Completes the comic sequence and triggers the post-story transition.</summary>
	protected abstract void Finish();

	/// <summary>Displays the initial shot when the comic enters the scene tree.</summary>
	public override void _Ready() => ShowShot(0);

	/// <summary>Handles advancing, rewinding, or skipping comic shots from user input.</summary>
	/// <param name="input">The unhandled input event.</param>
	public override void _UnhandledInput(InputEvent input)
	{
		bool next = input.IsActionPressed("ui_right");
		bool previous = input.IsActionPressed("ui_left");
		bool skip = input.IsActionPressed("ui_cancel");
		if (!next && !previous && !skip)
			return;

		GetViewport().SetInputAsHandled();
		if (skip || (next && _shot == ShotCount - 1))
		{
			SetProcessUnhandledInput(false);
			Finish();
			return;
		}

		_shot = next ? _shot + 1 : Mathf.Max(0, _shot - 1);
		ShowShot(_shot);
	}
}
