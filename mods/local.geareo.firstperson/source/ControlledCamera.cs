using GRP;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FirstPerson;

internal abstract class ControlledCamera
{
    private readonly Transform camera;
    private readonly Transform overlay;
    private readonly Vector3 cameraLocalPosition;
    private readonly Quaternion cameraLocalRotation;
    private readonly Vector3 overlayLocalPosition;
    private readonly Quaternion overlayLocalRotation;
    private readonly Vector3 overlayOffset;
    private readonly Quaternion overlayRotation;
    private readonly CursorLockMode previousLock = Cursor.lockState;
    private readonly bool previousCursorVisible = Cursor.visible;
    private bool skipMouseSample = true;

    protected readonly PhysicsScene WorldPhysics = Physics.defaultPhysicsScene;
    protected readonly PhysicsScene SimulationPhysics;
    protected readonly int Mask;
    protected float Yaw;
    protected float Pitch;

    internal ProjectSim Simulation { get; }
    internal Project Project { get; }
    internal OrbitCameraController Controller { get; }
    internal abstract ChannelId KeyboardChannel { get; }
    internal virtual bool IsValid => true;
    protected Vector3 CameraPosition => camera.position;
    protected bool HasSeparatePhysics => SimulationPhysics.IsValid() && !SimulationPhysics.Equals(WorldPhysics);

    protected ControlledCamera(ProjectSim sim, OrbitCameraController controller, Project project)
    {
        Simulation = sim;
        Controller = controller;
        Project = project;
        camera = controller.cam.transform;
        cameraLocalPosition = camera.localPosition;
        cameraLocalRotation = camera.localRotation;
        Yaw = camera.eulerAngles.y;
        SimulationPhysics = sim.physicsController.physicsScene;
        Mask = Physics.DefaultRaycastLayers & ~((1 << sim.ghostLayer) | (1 << sim.signalLayer));

        var overlayCamera = controller.overlayCam;
        if (overlayCamera != null && overlayCamera.transform != camera && !overlayCamera.transform.IsChildOf(camera))
        {
            overlay = overlayCamera.transform;
            overlayLocalPosition = overlay.localPosition;
            overlayLocalRotation = overlay.localRotation;
            var inverse = Quaternion.Inverse(camera.rotation);
            overlayOffset = inverse * (overlay.position - camera.position);
            overlayRotation = inverse * overlay.rotation;
        }
    }

    internal void CaptureCursor()
    {
        skipMouseSample = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    internal void Restore()
    {
        Cursor.lockState = previousLock;
        Cursor.visible = previousCursorVisible;
        if (camera != null)
            camera.SetLocalPositionAndRotation(cameraLocalPosition, cameraLocalRotation);
        if (overlay != null)
            overlay.SetLocalPositionAndRotation(overlayLocalPosition, overlayLocalRotation);
    }

    internal abstract void Tick();

    protected void Look(float minPitch, float maxPitch)
    {
        var mouse = Mouse.current;
        if (!skipMouseSample && mouse != null)
        {
            var delta = mouse.delta.ReadValue();
            float sensitivity = .13f * Mathf.Max(.05f, Controller.settings?.mouseSensitivity.value ?? 1f);
            Yaw = Mathf.Repeat(Yaw + delta.x * sensitivity, 360f);
            Pitch = Mathf.Clamp(Pitch - delta.y * sensitivity, minPitch, maxPitch);
        }
        skipMouseSample = false;
    }

    protected void SetPose(Vector3 position, Quaternion rotation)
    {
        camera.SetPositionAndRotation(position, rotation);
        if (overlay != null)
            overlay.SetPositionAndRotation(position + rotation * overlayOffset, rotation * overlayRotation);
    }
}
