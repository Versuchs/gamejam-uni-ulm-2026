
using Godot;

/// <summary>
/// Simple patrolling enemy controller that turns around at ledges and walls.
/// </summary>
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

    /// <summary>
    /// Caches player, sprite, and raycast references and initializes patrol facing.
    /// </summary>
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

    /// <summary>
    /// Updates patrol movement, gravity, and edge or wall turnaround detection.
    /// </summary>
    /// <param name="delta">Elapsed physics step time in seconds.</param>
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

    /// <summary>
    /// Waits briefly before resuming patrol in the reversed direction.
    /// </summary>
    /// <param name="desiredDir">Target horizontal direction (-1 or 1) after the pause.</param>
    private async void WaitDirChange(int desiredDir)
    {
        await ToSignal(
            GetTree().CreateTimer(0.5),
            SceneTreeTimer.SignalName.Timeout
        );

        dir = desiredDir;
    }

    /// <summary>
    /// Reloads the current scene when the player enters the enemy's contact area.
    /// </summary>
    /// <param name="body">Physics body that entered the contact area.</param>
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
