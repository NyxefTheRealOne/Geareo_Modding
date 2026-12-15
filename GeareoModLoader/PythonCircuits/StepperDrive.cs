using System.Globalization;
using GRP;
using UnityEngine;

namespace GeareoPython;

internal sealed class StepperDrive
{
    private readonly HingeJoint joint;
    private readonly float force;
    private float? previousAngle;
    private float speed = 180f;
    private float? target;
    private float? lockedAngle;

    public IntPtr PartPointer { get; }
    public IntPtr Simulation { get; }
    public IntPtr Project { get; }
    public string Name { get; }
    public string Id { get; }
    public float Angle { get; private set; }
    public bool HasAngle => previousAngle.HasValue;

    public StepperDrive(BearingPartSim sim)
    {
        joint = sim.joint;
        var part = sim.part;
        var scaleSetting = PythonCircuitsMod.ReadSetting(part, PythonCircuitsMod.StepperTorqueScaleKey);
        float torqueScale = float.TryParse(scaleSetting, NumberStyles.Float, CultureInfo.InvariantCulture,
            out float scale) && float.IsFinite(scale) ? Math.Clamp(scale, 1f, 16f) : 1f;
        float existingForce = joint.motor.force;
        float bearingTorque = sim.calculatedTorque;
        force = Math.Max(0.01f, Math.Max(float.IsFinite(existingForce) ? existingForce : 0f,
            float.IsFinite(bearingTorque) ? bearingTorque : 0f)) * torqueScale;
        Project = part.project.Pointer;
        Simulation = sim.project.Pointer;
        PartPointer = sim.Pointer;
        Name = part.name.value;
        Id = "id:" + (ulong)part.id;
        target = 0f;
        PythonCircuitsMod.Logger.LogInfo($"Stepper ready: {Name} ({Id}).");
        if (torqueScale > 1f)
            PythonCircuitsMod.Logger.LogDebug($"Stepper {Name} drive torque: {force:G4} ({torqueScale:G4}×).");
    }

    public void Apply(MotorCommand command)
    {
        if (command.Speed is float requestedSpeed && float.IsFinite(requestedSpeed))
            speed = Math.Clamp(requestedSpeed, 0, 3600);
        if (command.Target is float requestedTarget && float.IsFinite(requestedTarget))
            target = Math.Clamp(requestedTarget, -1_000_000, 1_000_000);
        if (command.Locked == true)
            lockedAngle ??= Angle;
        else if (command.Locked == false)
            lockedAngle = null;
    }

    public void Update()
    {
        if (!joint)
            return;
        float current = joint.angle;
        if (!float.IsFinite(current))
            return;
        if (previousAngle is float previous)
        {
            float change = (current - previous) % 360f;
            if (change > 180f)
                change -= 360f;
            else if (change < -180f)
                change += 360f;
            Angle += change;
        }
        previousAngle = current;
        float error = (lockedAngle ?? target ?? Angle) - Angle;
        float limit = lockedAngle.HasValue ? Math.Max(90, speed) : speed;
        var motor = joint.motor;
        motor.targetVelocity = Math.Abs(error) < 0.05f ? 0f : Math.Clamp(8 * error, -limit, limit);
        motor.force = force;
        motor.freeSpin = false;
        joint.useSpring = false;
        joint.motor = motor;
        joint.useMotor = true;
    }
}
