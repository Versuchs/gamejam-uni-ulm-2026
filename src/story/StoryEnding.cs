using Godot;

/// <summary>Displays the ending story comic sequence showing the restoration of the clearing.</summary>
public partial class StoryEnding : StoryComic
{
	/// <summary>Emitted when the ending story comic finishes playing.</summary>
	[Signal] public delegate void FinishedEventHandler();

	/// <summary>Represents the ordered story panels of the ending sequence.</summary>
	private enum Panel { Defeat, Corruption, Assembly, Beacon, Restored }
	private static readonly (Vector2 Focus, float Zoom, int MothX)[] Shots =
	{
		(new Vector2(231, 173), 2.35f, 166),
		(new Vector2(280, 128), 1f, 195),
		(new Vector2(302, 81), 1.65f, 237),
		(new Vector2(300, 115), 1.09f, 318),
		(new Vector2(280, 128), 1f, 318)
	};

	protected override int ShotCount => Shots.Length;
	private Node2D _clearing;

	/// <summary>Initializes the clearing scene nodes, hides the cursor, and displays the first shot.</summary>
	public override void _Ready()
	{
		_clearing = GetNode<Node2D>("Border/Picture/Clearing");
		_clearing.GetNode<Sprite2D>("Lamp").Hide();
		_clearing.GetNode<Sprite2D>("WarmPool").Hide();
		Input.MouseMode = Input.MouseModeEnum.Hidden;
		base._Ready();
	}

	/// <summary>Frames the camera and updates clearing visuals for the specified ending panel.</summary>
	/// <param name="index">The zero-based panel index to display.</param>
	protected override void ShowShot(int index)
	{
		Panel panel = (Panel)index;
		bool restored = panel == Panel.Restored;
		var (focus, zoom, mothX) = Shots[index];
		_clearing.Scale = Vector2.One * zoom;
		_clearing.Position = (_clearing.GetParent<Control>().Size / 2 - focus * zoom).Round();

		_clearing.GetNode<Node2D>("FallenCore").Visible = panel is Panel.Defeat or Panel.Corruption;
		_clearing.GetNode<Node2D>("Assembling").Visible = panel == Panel.Assembly;
		_clearing.GetNode<Node2D>("Beacon").Visible = panel is Panel.Beacon or Panel.Restored;
		_clearing.GetNode<Node2D>("WorldTears").Visible = !restored;
		_clearing.GetNode<Sprite2D>("Knight").Visible = restored;
		_clearing.GetNode<Sprite2D>("ReturningSlime").Visible = restored;

		var moth = _clearing.GetNode<Sprite2D>("Moth");
		moth.Position = new Vector2(mothX, moth.Position.Y);
		moth.Texture = panel == Panel.Corruption ? WalkTexture : IdleTexture;
		moth.RegionRect = new Rect2(panel == Panel.Corruption ? 32 : 0, 0, 16, 32);

		int treeFrame = restored ? 0 : 4;
		foreach (string name in new[] { "EastOak", "WestOak", "LeftForeground", "RightForeground" })
			_clearing.GetNode<Sprite2D>(name).RegionRect = new Rect2(treeFrame * 48, 0, 48, 64);
		int tileFrame = restored ? 0 : 4;
		foreach (string name in new[] { "Soil", "Verge" })
			_clearing.GetNode<NinePatchRect>(name).RegionRect = new Rect2(tileFrame * 16, 0, 16, 16);

		_clearing.GetNode<Sprite2D>("Sky").SelfModulate = restored ? Colors.White : new Color(1f, 0.53f, 0.73f);
	}

	[Export] public Texture2D WalkTexture { get; set; }
	[Export] public Texture2D IdleTexture { get; set; }

	/// <summary>Shows the final restored panel and emits the finished signal.</summary>
	protected override void Finish()
	{
		ShowShot((int)Panel.Restored);
		EmitSignal(SignalName.Finished);
	}
}
