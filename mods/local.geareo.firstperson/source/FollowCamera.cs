using GRP;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FirstPerson;

internal sealed class FollowCamera : ControlledCamera
{
    private readonly CameraPart part;
    private readonly Transform target;
    private float distance;

    internal CameraPartSim Block { get; }
    internal override ChannelId KeyboardChannel { get; }
    internal override bool IsValid => Block != null && Block.isActiveAndEnabled && target != null;

    internal FollowCamera(CameraSim sim, CameraPartSim block) : base(sim.project, sim.camera, block.part.project)
    {
        Block = block;
        part = block.part;
        KeyboardChannel = KeyboardChannels.EnsureFootChannel(part.project).id;
        target = block.visual != null ? block.visual.transform : block.transform;
        float configured = Mathf.Abs(part.distance.value);
        distance = configured > 1f ? Mathf.Clamp(configured, 1.5f, 35f) : 5f;
        Pitch = 14f;
    }

    internal override void Tick()
    {
        Look(-70f, 78f);
        float scroll = Mouse.current?.scroll.ReadValue().y ?? 0f;
        if (scroll != 0f)
        {
            float steps = Mathf.Abs(scroll) >= 20f ? scroll / 120f : scroll;
            distance = Mathf.Clamp(distance * Mathf.Pow(.85f, steps), 1.5f, 35f);
        }

        var focus = target.position + Vector3.up * .5f;
        var rotation = Quaternion.Euler(Pitch, Yaw, 0f);
        var backward = rotation * Vector3.back;
        float clear = Clearance(WorldPhysics, focus, backward, distance);
        if (HasSeparatePhysics)
            clear = Mathf.Min(clear, Clearance(SimulationPhysics, focus, backward, distance));
        SetPose(focus + backward * clear, rotation);
    }

    private float Clearance(PhysicsScene scene, Vector3 focus, Vector3 backward, float range)
    {
        const float allowance = .5f;
        if (scene.SphereCast(focus + backward * allowance, .16f, backward, out var hit,
                range - allowance, Mask, QueryTriggerInteraction.Ignore))
            return Mathf.Max(allowance, hit.distance + allowance - .05f);
        return range;
    }
}
