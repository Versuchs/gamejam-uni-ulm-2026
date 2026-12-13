using Godot;

public partial class SettingScreen : Control
{
	private readonly int _masterBus = AudioServer.GetBusIndex("Master");

	public override void _Ready()
	{
		Input.MouseMode = Input.MouseModeEnum.Visible;
		var slider = GetNode<HSlider>("HSlider");
		slider.SetValueNoSignal(AudioServer.GetBusVolumeLinear(_masterBus) * 100);
		slider.ValueChanged += _on_h_slider_value_changed;
	}

	private void _on_h_slider_value_changed(double value)
	{
		AudioServer.SetBusVolumeLinear(_masterBus, (float)(value / 100));
	}

	private void _on_button_pressed()
	{
		GetTree().ChangeSceneToFile("res://scenes/StartScreen.tscn");
	}
}
