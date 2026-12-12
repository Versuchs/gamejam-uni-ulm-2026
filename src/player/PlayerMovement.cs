using Godot;
using System;

public partial class PlayerMovement : CharacterBody2D
{
	public float targetSpeed = 150.0f;
	public float acceleration = 100.0f;
	public float deceleration = 400.0f;
	public float jumpSpeed = -200.0f;
	public float gravity = ProjectSettings.GetSetting("physics/2d/default_gravity").AsSingle();

	private Sprite2D _idleSprite;
	private AnimatedSprite2D _walkSprite;

	public override void _Ready()
	{
		_idleSprite = GetNode<Sprite2D>("IdleSprite");
		_walkSprite = GetNode<AnimatedSprite2D>("WalkSprite");

	}
    public override void _PhysicsProcess(double delta)
    {
        Vector2 velocity = Velocity;

		if (!IsOnFloor())
		{
			velocity.Y += gravity * (float)delta;
		}

		if(Input.IsActionPressed("right"))
		{
			velocity.X += acceleration * (float)delta;
			if (velocity.X > targetSpeed)
			{ 
				velocity.X = targetSpeed;
			}
		}
		else if (Input.IsActionPressed("left"))
		{
			velocity.X -= acceleration * (float)delta;
			if (velocity.X < -targetSpeed)
			{
				velocity.X = -targetSpeed;
			}
		}
		else
		{
			if(velocity.X > 0)
			{
				velocity.X -= deceleration * (float)delta;
				if(velocity.X < 0)
				{
					velocity.X = 0;
				}
			}
			else if(velocity.X < 0)
			{
				velocity.X += deceleration * (float)delta;
				if(velocity.X > 0)
				{
					velocity.X = 0;
				}
			}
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
		_idleSprite.Visible = !isMoving;
		_walkSprite.Visible = isMoving;

		if (isMoving)
		{
			_walkSprite.Play();
			_walkSprite.FlipH = velocityX < 0;
		}
	}
}
