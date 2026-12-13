using Godot;

public partial class SettingScreen : Control
{
	[Signal]
	public delegate void ClosedEventHandler();

	public bool IsOverlayMode { get; set; }

	private bool _changed;

	public override void _Ready()
	{
		Input.MouseMode = Input.MouseModeEnum.Visible;

		if (IsOverlayMode)
		{
			// Level music is already playing behind the pause menu — don't double-play preview track!
			AudioStreamPlayer preview = GetNodeOrNull<AudioStreamPlayer>("MusicPreview");
			if (preview != null)
			{
				preview.Stop();
				preview.QueueFree();
			}

			CanvasItem bg = GetNodeOrNull<CanvasItem>("NightSkyBackground");
			if (bg != null)
			{
				bg.Visible = false;
			}

			ColorRect dim = GetNodeOrNull<ColorRect>("ColorRect");
			if (dim != null)
			{
				dim.Color = new Color(0.03f, 0.04f, 0.09f, 0.86f);
			}
		}

		BindSlider(AudioSettings.Master);
		BindSlider(AudioSettings.Music);
		var effects = BindSlider(AudioSettings.Effects);

		// Play one sample when the slider settles, including keyboard and wheel changes.
		var sample = Sfx.Jump.CreateMenuPlayer(this);
		var delay = new Timer { OneShot = true, WaitTime = 0.18 };
		AddChild(delay);
		delay.Timeout += () => sample.Play();
		effects.ValueChanged += _ => delay.Start();
	}

	private HSlider BindSlider(string bus)
	{
		var slider = GetNode<HSlider>($"Volumes/{bus}Slider");
		var label = GetNode<Label>($"Volumes/{bus}Value");
		int percent = AudioSettings.GetVolume(bus);
		slider.SetValueNoSignal(percent);
		label.Text = $"{percent}%";
		slider.ValueChanged += value =>
		{
			AudioSettings.SetVolume(bus, (int)value);
			label.Text = $"{value:0}%";
			_changed = true;
		};
		return slider;
	}

	public override void _ExitTree()
	{
		if (_changed)
		{
			AudioSettings.Save();
		}
	}

	public void CloseOverlay()
	{
		if (IsOverlayMode)
		{
			EmitSignal(SignalName.Closed);
			QueueFree();
		}
	}

	private void _on_button_pressed()
	{
		if (IsOverlayMode)
		{
			CloseOverlay();
			return;
		}
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
