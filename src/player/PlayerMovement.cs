using Godot;
using System;

public partial class PlayerMovement : CharacterBody2D
{
	public float targetSpeed = 150.0f;
	public float acceleration = 100.0f;
	public float deceleration = 800.0f;
	public float jumpSpeed = -200.0f;
	public float gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();

	private Sprite2D _idleSprite;
	private AnimatedSprite2D _sprite;
	private AnimatedSprite2D _jumpSprite;

	public override void _Ready()
	{
		_sprite = GetNode<AnimatedSprite2D>("Animation");

	}
    public override void _PhysicsProcess(double delta)
    {
        Vector2 velocity = Velocity;

		if (!IsOnFloor())
		{
			velocity.Y += gravity * (float)delta;
		}

		float inputDir = Input.GetAxis("left", "right");

		if (inputDir != 0)
		{
			bool isTurning = Mathf.Sign(velocity.X) != Mathf.Sign(inputDir) && velocity.X != 0;
			float rate = isTurning ? deceleration : acceleration;

			velocity.X = Mathf.MoveToward(velocity.X, inputDir * targetSpeed, rate * (float)delta);
		}
		else
		{
			velocity.X = Mathf.MoveToward(velocity.X, 0, deceleration * (float)delta);
		}

		if(Input.IsActionPressed("jump") && IsOnFloor())
		{
			velocity.Y = jumpSpeed;
		}

		UpdateSpriteRenderer(velocity.X);
        Velocity = velocity;
		MoveAndSlide();
    }

	public void UpdateSpriteRenderer(float velocityX)
	{
		bool isMoving = velocityX != 0;

		if(velocityX != 0)
		{
			_sprite.FlipH = velocityX < 0;
		}
		if (!IsOnFloor() && Input.IsActionPressed("jump") && !isMoving)
		{
			_sprite.Play("jump");
		}
		else if(velocityX != 0)
		{
			_sprite.Play("walk");
		}
		else
		{
			_sprite.Play("idle");
		}
	}
}
