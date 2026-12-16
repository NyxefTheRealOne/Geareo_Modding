using GRP;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FirstPerson;

internal sealed class WalkCamera : ControlledCamera
{
    private const float EyeHeight = 1.65f;
    private const float WalkSpeed = 3.5f;
    private const float SprintSpeed = 6f;
    private const float JumpSpeed = 5f;
    private const float Radius = .23f;
    private const float Skin = .025f;
    private const float StepHeight = .23f;
    private static readonly Vector3 Up = Vector3.up;

    private readonly Vector3 spawn;
    private readonly float? virtualGround;
    private readonly ShortcutAction sprint;
    private readonly ShortcutAction jump;

    private Vector3 feet;
    private float fallSpeed;
    private float bobPhase;
    private float bobWeight;
    private bool grounded = true;
    private bool jumpHeld;

    internal override ChannelId KeyboardChannel { get; }

    internal WalkCamera(ProjectSim sim, OrbitCameraController controller, Project project, ChannelId keyboardChannel)
        : base(sim, controller, project)
    {
        KeyboardChannel = keyboardChannel;
        var shortcuts = Main.Of(project.context)?.shortcutController;
        sprint = shortcuts?.GetAction(WalkShortcuts.Sprint);
        jump = shortcuts?.GetAction(WalkShortcuts.Jump);

        var start = CameraPosition + Up * StepHeight;
        if (FindFloor(start, 250f, out var floor))
            feet = floor.point;
        else
        {
            // Some project backgrounds have only a visual floor.
            virtualGround = Mathf.Min(0f, CameraPosition.y - EyeHeight);
            feet = new Vector3(start.x, virtualGround.Value, start.z);
        }
        spawn = feet;
    }

    internal override void Tick()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        Look(-85f, 85f);

        // Input System binds physical keys, so W/A match Z/Q on AZERTY by default.
        var move = new Vector3(
            Held(Controller.moveRightAction) - Held(Controller.moveLeftAction), 0,
            Held(Controller.moveForwardAction) - Held(Controller.moveBackAction));
        var heading = Quaternion.Euler(0, Yaw, 0);
        bool sprinting = sprint?.GetKey() ?? (Keyboard.current?.leftShiftKey.isPressed == true);
        var previousFeet = feet;
        float speed = sprinting ? SprintSpeed : WalkSpeed;
        Move(heading * Vector3.ClampMagnitude(move, 1f) * (speed * dt), speed, dt);
        bool jumpDown = jump?.GetKey() ?? (Keyboard.current?.spaceKey.isPressed == true);
        bool jumpPressed = jump?.GetKeyDown() ?? (Keyboard.current?.spaceKey.wasPressedThisFrame == true);
        if (grounded && !jumpHeld && (jumpDown || jumpPressed))
            fallSpeed = -JumpSpeed;
        jumpHeld = jumpDown;
        grounded = ApplyGravity(dt);

        var distance = Vector3.ProjectOnPlane(feet - previousFeet, Up).magnitude;
        bool stepping = distance > .0001f && grounded;
        bobWeight = Mathf.MoveTowards(bobWeight, stepping ? 1f : 0f, dt * 7f);
        if (stepping)
            bobPhase = Mathf.Repeat(bobPhase + distance * 3.4f, 2f * Mathf.PI);

        var offset = new Vector3(Mathf.Sin(bobPhase) * .028f, Mathf.Sin(bobPhase * 2f) * .035f, 0) * bobWeight;
        var eye = feet + Up * EyeHeight + heading * offset;
        var rotation = Quaternion.Euler(Pitch, Yaw, Mathf.Sin(bobPhase) * .45f * bobWeight);
        SetPose(eye, rotation);
    }

    private static int Held(ShortcutAction action) => action != null && action.GetKey() ? 1 : 0;

    private void Move(Vector3 displacement, float speed, float dt)
    {
        // A second sweep lets the player slide along walls at oblique angles.
        Rigidbody pushed = null;
        for (int pass = 0; pass < 2; pass++)
        {
            float distance = displacement.magnitude;
            if (distance < .0001f)
                return;
            var direction = displacement / distance;
            if (!Sweep(direction, distance + Skin, out var hit))
            {
                feet += displacement;
                return;
            }

            var traveled = Mathf.Clamp(hit.distance - Skin, 0f, distance);
            feet += direction * traveled;
            var wallNormal = Vector3.ProjectOnPlane(hit.normal, Up).normalized;
            var body = hit.rigidbody;
            if (body != null && !body.isKinematic && body != pushed)
            {
                Push(body, hit.point, -wallNormal, direction, speed, dt);
                pushed = body;
            }
            displacement = Vector3.ProjectOnPlane(direction * (distance - traveled), wallNormal);
        }
    }

    private static void Push(Rigidbody body, Vector3 contact, Vector3 inward, Vector3 movement, float speed, float dt)
    {
        float approach = speed * Vector3.Dot(movement, inward);
        float closingSpeed = approach - Mathf.Max(0f, Vector3.Dot(body.GetPointVelocity(contact), inward));
        if (approach <= 0f || closingSpeed <= 0f)
            return;

        // Cap the impulse so light pieces stay controllable and heavy builds
        // still need more effort to move. Contact position lets loose parts turn.
        float impulse = Mathf.Min(32f * closingSpeed, body.mass * closingSpeed * 10f) * dt;
        body.AddForceAtPosition(inward * impulse, contact, ForceMode.Impulse);
    }

    private bool ApplyGravity(float dt)
    {
        fallSpeed = Mathf.Min(fallSpeed + 18f * dt, 18f);
        float fall = fallSpeed * dt;
        if (fall < 0f)
        {
            float rise = -fall;
            if (Sweep(Up, rise + Skin, out var ceiling))
            {
                rise = Mathf.Max(0f, ceiling.distance - Skin);
                fallSpeed = 0f;
            }
            feet += Up * rise;
            return false;
        }
        float ground = float.NegativeInfinity;
        if (FindFloor(feet + Up * StepHeight, StepHeight + Mathf.Max(fall, .08f), out var floor))
            ground = floor.point.y;
        if (virtualGround.HasValue)
            ground = Mathf.Max(ground, virtualGround.Value);

        if (feet.y - Mathf.Max(fall, .08f) <= ground)
        {
            feet.y = ground;
            fallSpeed = 0f;
            return true;
        }

        feet.y -= fall;
        if (feet.y < spawn.y - 35f)
        {
            feet = spawn;
            fallSpeed = 0f;
        }
        return false;
    }

    private bool FindFloor(Vector3 start, float distance, out RaycastHit hit)
    {
        bool found = WorldPhysics.Raycast(start, Vector3.down, out hit, distance, Mask, QueryTriggerInteraction.Ignore);
        if (HasSeparatePhysics
            && SimulationPhysics.Raycast(start, Vector3.down, out var other, distance, Mask, QueryTriggerInteraction.Ignore)
            && (!found || other.distance < hit.distance))
        {
            hit = other;
            found = true;
        }
        return found && hit.normal.y >= .55f;
    }

    private bool Sweep(Vector3 direction, float distance, out RaycastHit hit)
    {
        var bottom = feet + Up * (Radius + StepHeight);
        var top = feet + Up * (EyeHeight - Radius + .12f);
        bool found = WorldPhysics.CapsuleCast(bottom, top, Radius, direction, out hit, distance, Mask, QueryTriggerInteraction.Ignore);
        if (HasSeparatePhysics
            && SimulationPhysics.CapsuleCast(bottom, top, Radius, direction, out var other, distance, Mask, QueryTriggerInteraction.Ignore)
            && (!found || other.distance < hit.distance))
        {
            hit = other;
            found = true;
        }
        return found;
    }
}
