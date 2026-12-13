using Godot;

public partial class SettingScreen : Control
{
	private bool _changed;

	public override void _Ready()
	{
		Input.MouseMode = Input.MouseModeEnum.Visible;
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

	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
