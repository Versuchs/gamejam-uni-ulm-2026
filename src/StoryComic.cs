using Godot;

public abstract partial class StoryComic : Control
{
	private int _shot;
	protected abstract int ShotCount { get; }
	protected abstract void ShowShot(int index);
	protected abstract void Finish();

	public override void _Ready() => ShowShot(0);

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
