using Godot;
using System;

/// <summary>Empty sandbox root node used for the test world scene.</summary>
public partial class TestWorld : Node2D
{
	// Called when the node enters the scene tree for the first time.
	/// <summary>Called when the test world node enters the scene tree.</summary>
	public override void _Ready()
	{
	}

	// Called every frame. 'delta' is the elapsed time since the previous frame.
	/// <summary>Called every frame to update the test world.</summary>
	/// <param name="delta">The elapsed frame time in seconds.</param>
	public override void _Process(double delta)
	{
	}
}
