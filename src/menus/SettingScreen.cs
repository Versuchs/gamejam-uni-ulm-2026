using Godot;

/// <summary>Controls the audio settings screen in standalone or pause-menu overlay mode.</summary>
public partial class SettingScreen : Control
{
	/// <summary>Emitted when the settings screen closes in overlay mode.</summary>
	[Signal]
	public delegate void ClosedEventHandler();

	public bool IsOverlayMode { get; set; }

	private bool _changed;

	/// <summary>Configures overlay visuals, binds volume sliders, and sets up the SFX preview timer.</summary>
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

	/// <summary>Binds a volume slider and value label to the specified audio bus.</summary>
	/// <param name="bus">The name of the audio bus to bind.</param>
	/// <returns>The bound <see cref="HSlider"/> control.</returns>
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

	/// <summary>Saves audio settings to disk if any volume slider was modified.</summary>
	public override void _ExitTree()
	{
		if (_changed)
		{
			AudioSettings.Save();
		}
	}

	/// <summary>Emits the closed signal and frees the screen when running as an overlay.</summary>
	public void CloseOverlay()
	{
		if (IsOverlayMode)
		{
			EmitSignal(SignalName.Closed);
			QueueFree();
		}
	}

	/// <summary>Closes the overlay or returns to the start screen when the back button is pressed.</summary>
	private void _on_button_pressed()
	{
		if (IsOverlayMode)
		{
			CloseOverlay();
			return;
		}
		GetTree().ChangeSceneToFile("res://scenes/menus/StartScreen.tscn");
	}
}
