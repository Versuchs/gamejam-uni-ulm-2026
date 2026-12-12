
using Godot;

public partial class EnemieMovement : CharacterBody2D
{
    private CharacterBody2D playerNode;

    private float speed = 35.0f;
    private int gravity = 15;

    [Export(PropertyHint.Range, "-1,1,1")]
    public int dir = 1;

    private Sprite2D sprite;
    private RayCast2D rightRay;
    private RayCast2D rightWallRay;
    private RayCast2D leftRay;
    private RayCast2D leftWallRay;

    public override void _Ready()
    {
        playerNode = GetParent().GetNode<CharacterBody2D>("Player");

        sprite = GetNode<Sprite2D>("Sprite2D");

        rightRay = GetNode<RayCast2D>("rightay");
		rightWallRay = GetNode<RayCast2D>("rightwallay");

		leftRay = GetNode<RayCast2D>("leftay");
		leftWallRay = GetNode<RayCast2D>("leftwallay");

        if (dir == 0)
        {
            dir = 1;
        }

        sprite.FlipH = dir != 1;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (dir == 1 && (!rightRay.IsColliding() ||
                         rightWallRay.IsColliding()))
        {
            sprite.FlipH = true;
            dir = 0;
            WaitDirChange(-1);
        }

        if (dir == -1 && (!leftRay.IsColliding() ||
                          leftWallRay.IsColliding()))
        {
            sprite.FlipH = false;
            dir = 0;
            WaitDirChange(1);
        }

        Vector2 velocity = Velocity;

        velocity.X = Mathf.Lerp(
            velocity.X, dir * speed, 10.0f * (float)delta
        );

        velocity.Y += gravity;

        Velocity = velocity;

        MoveAndSlide();
    }

    private async void WaitDirChange(int desiredDir)
    {
        await ToSignal(
            GetTree().CreateTimer(0.5),
            SceneTreeTimer.SignalName.Timeout
        );

        dir = desiredDir;
    }

    private void OnArea2DBodyEntered(Node2D body)
    {
        if (body == playerNode)
        {
            GetTree().CallDeferred(
                SceneTree.MethodName.ReloadCurrentScene
            );
        }
    }
}
