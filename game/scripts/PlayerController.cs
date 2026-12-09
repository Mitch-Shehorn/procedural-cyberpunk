using Godot;

namespace Deniable;

/// <summary>
/// First-person walker with a noclip fly mode for inspecting the generator.
/// N toggles noclip, Esc frees the mouse.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    // Real people walk at about 1.4 m/s and run at 5 to 6; games usually walk a little brisker.
    // Faster than this, the city rushes past like a scale model.
    [Export] public float WalkSpeed { get; set; } = 4f;
    [Export] public float SprintSpeed { get; set; } = 7.5f;
    [Export] public float FlySpeed { get; set; } = 30f;

    /// <summary>About a 1 m jump: enough for a low wall, not a one-storey leap.</summary>
    [Export] public float JumpVelocity { get; set; } = 4.5f;

    /// <summary>
    /// Vertical field of view in degrees. 60 is about 90 degrees across a 16:9 screen, the usual
    /// game default; wider makes everything look small and far away.
    /// </summary>
    [Export] public float FieldOfView { get; set; } = 60f;
    [Export] public float MouseSensitivity { get; set; } = 0.0025f;

    /// <summary>Below this height the player is returned to the spawn point.</summary>
    [Export] public float KillHeight { get; set; } = -100f;

    public bool Noclip { get; private set; }

    private Camera3D _camera = null!;
    private CollisionShape3D _collider = null!;
    private Vector3 _spawn;
    private float _gravity;

    public override void _Ready()
    {
        _spawn = GlobalPosition;
        _gravity = (float)ProjectSettings.GetSetting("physics/3d/default_gravity");
        FloorMaxAngle = Mathf.DegToRad(50f); // tunnel ramps are about 27 degrees

        _collider = new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.4f, Height = 1.8f },
            Position = new Vector3(0f, 0.9f, 0f),
        };
        AddChild(_collider);

        _camera = new Camera3D
        {
            Position = new Vector3(0f, 1.6f, 0f),
            Fov = FieldOfView,
            Far = 1500f,
            Current = true,
        };
        AddChild(_camera);

        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            RotateY(-motion.Relative.X * MouseSensitivity);
            var look = _camera.Rotation;
            look.X = Mathf.Clamp(look.X - motion.Relative.Y * MouseSensitivity, -1.5f, 1.5f);
            _camera.Rotation = look;
        }
        else if (@event.IsActionPressed("toggle_mouse"))
        {
            Input.MouseMode = Input.MouseMode == Input.MouseModeEnum.Captured
                ? Input.MouseModeEnum.Visible
                : Input.MouseModeEnum.Captured;
        }
        else if (@event.IsActionPressed("toggle_noclip"))
        {
            Noclip = !Noclip;
            _collider.Disabled = Noclip;
            Velocity = Vector3.Zero;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var input = Input.GetVector("move_left", "move_right", "move_forward", "move_back");

        if (Noclip)
        {
            Fly(input, dt);
            return;
        }

        Walk(input, dt);

        if (GlobalPosition.Y < KillHeight)
        {
            GlobalPosition = _spawn;
            Velocity = Vector3.Zero;
        }
    }

    private void Walk(Vector2 input, float dt)
    {
        var velocity = Velocity;
        if (!IsOnFloor()) velocity.Y -= _gravity * dt;
        if (IsOnFloor() && Input.IsActionJustPressed("jump")) velocity.Y = JumpVelocity;

        float speed = Input.IsActionPressed("sprint") ? SprintSpeed : WalkSpeed;
        var direction = (Transform.Basis * new Vector3(input.X, 0f, input.Y)).Normalized();
        velocity.X = direction.X * speed;
        velocity.Z = direction.Z * speed;

        Velocity = velocity;
        MoveAndSlide();
    }

    private void Fly(Vector2 input, float dt)
    {
        // Fly where the camera points; jump and descend move straight up and down.
        var direction = _camera.GlobalTransform.Basis * new Vector3(input.X, 0f, input.Y);
        if (Input.IsActionPressed("jump")) direction += Vector3.Up;
        if (Input.IsActionPressed("descend")) direction += Vector3.Down;

        float speed = FlySpeed * (Input.IsActionPressed("sprint") ? 3f : 1f);
        GlobalPosition += direction.Normalized() * speed * dt;
    }
}
