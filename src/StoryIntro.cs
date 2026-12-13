using Godot;

public partial class StoryIntro : StoryComic
{
	public const string ScenePath = "res://scenes/StoryIntro.tscn";

	// Each cut frames the same patch of ground. Coordinates are in the clearing's space.
	private static readonly (Vector2 Focus, float Zoom)[] Shots =
	{
		(new Vector2(280, 128), 1.0f),
		(new Vector2(316, 196), 3.5f),
		(new Vector2(315, 175), 3.0f),
		(new Vector2(284, 151), 1.65f)
	};

	protected override int ShotCount => Shots.Length;
	private Control _picture;
	private Node2D _clearing;

	public override void _Ready()
	{
		GetTree().Paused = false;
		Input.MouseMode = Input.MouseModeEnum.Hidden;
		_picture = GetNode<Control>("Border/Picture");
		_clearing = _picture.GetNode<Node2D>("Clearing");
		base._Ready();
	}

	protected override void Finish()
	{
		if (Global.Instance != null)
			Global.Instance.LoadLevel(1);
		else
			GetTree().ChangeSceneToFile(Global.GetLevelScenePath(1));
	}

	protected override void ShowShot(int index)
	{
		var (focus, zoom) = Shots[index];
		_clearing.Scale = Vector2.One * zoom;
		_clearing.Position = (_picture.Size * 0.5f - focus * zoom).Round();
		_clearing.GetNode<Node2D>("BrokenGround").Visible = index == 1 || index == 2;
		_clearing.GetNode<Node2D>("BrokenMoth").Visible = index == 2;
		_clearing.GetNode<Sprite2D>("Moth").Visible = index == 3;
		_clearing.GetNode<Sprite2D>("Knight").Visible = index == 0;
	}
}
