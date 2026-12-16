using BepInEx.Logging;
using GeareoModLoader;
using GRP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Rhizomatic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FirstPerson;

[HarmonyPatch]
public sealed class Mod : IGeareoMod
{
    internal static ManualLogSource Log { get; private set; }
    private static ProjectSimPageView page;
    private static GameObject buttonObject;
    private static GameObject crosshair;
    private static TextMeshProUGUI label;
    private static TextMeshProUGUI interactionPrompt;
    private static WalkCamera suspendedWalk;
    internal static ControlledCamera ActiveCamera { get; private set; }
    private static int escapeFrame = -1;
    private static int cameraSwitchFrame = -1;
    private static bool failed;

    public void Load(ModContext context)
    {
        Log = context.Log;
        context.Harmony.PatchAll(typeof(Mod).Assembly);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ProjectSimPageView), nameof(ProjectSimPageView.Update))]
    private static void UpdateButton(ProjectSimPageView __instance)
    {
        if (failed)
            return;

        try
        {
            if (__instance.page == null || !__instance.page.isOpen || !__instance.page.isTop)
            {
                if (page == __instance)
                    SetVisible(false);
                return;
            }

            if (page != __instance)
            {
                RemoveButton();
                page = __instance;
            }

            var sim = page.sim;
            bool running = sim != null && sim.started && !sim.isBusy
                && sim.timeScale.value > 0f && !sim.paused.value;
            if (running && buttonObject == null)
                CreateButton();
            SetVisible(running);
            if (running && ActiveCamera == null)
                TryClickFollowBlock(sim, __instance.port);
        }
        catch (Exception ex) { Fail(ex); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ProjectSimPageView), nameof(ProjectSimPageView.OnPageClose))]
    private static void CloseSimulation(ProjectSimPageView __instance)
    {
        if (page == __instance)
            RemoveButton();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(OrbitCameraController), nameof(OrbitCameraController.Update))]
    private static bool UpdateCamera(OrbitCameraController __instance)
    {
        var camera = ActiveCamera;
        if (camera == null || camera.Controller != __instance)
            return true;

        try
        {
            if (!Application.isFocused)
            {
                ExitCamera();
                return true;
            }

            if (escapeFrame != Time.frameCount && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                HandleEscape();
                return ActiveCamera == null;
            }

            if (!camera.IsValid)
            {
                LeaveFollowCamera();
                return ActiveCamera == null;
            }

            if (Cursor.lockState != CursorLockMode.Locked)
                camera.CaptureCursor();
            camera.Tick();
            if (camera is WalkCamera walk)
                UpdateInteraction(walk);
            return false;
        }
        catch (Exception ex)
        {
            Fail(ex);
            return true;
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(WorldPointableManager), nameof(WorldPointableManager.GetDown))]
    private static void IgnoreMiddleClick(ref WorldPointerType __0, ref bool __result)
    {
        if (ActiveCamera != null && __0 == WorldPointerType.Middle)
        {
            __0 = WorldPointerType.None;
            __result = false;
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(OrbitCameraController), nameof(OrbitCameraController.AttachTo))]
    private static bool BlockObjectFocus(OrbitCameraController __instance) =>
        ActiveCamera?.Controller != __instance;

    private static void ClearObjectFocus(OrbitCameraController controller)
    {
        if (controller.anchor != null)
            controller._targetPosition_k__BackingField = controller.anchor.position;
        controller._attachedTo_k__BackingField = null;
        controller._attachedPosition_k__BackingField = Vector3.zero;
        controller.startAttachedTo = null;
        controller.startAttachedPosition = Vector3.zero;
        controller.isGo = false;
        controller.isGoRotation = false;
        controller.isGoZoom = false;
        controller.isGoZ = false;
        controller.locked = false;
        controller.lockedZoom = false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(BackHandler), nameof(BackHandler.Pop))]
    private static bool HandleBack(ref bool __result)
    {
        if (ActiveCamera == null && escapeFrame != Time.frameCount)
            return true;

        if (escapeFrame != Time.frameCount)
            HandleEscape();
        __result = true;
        return false;
    }

    private static void HandleEscape()
    {
        escapeFrame = Time.frameCount;
        if (ActiveCamera is FollowCamera)
            LeaveFollowCamera();
        else
            ExitCamera();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(OrbitCameraController), nameof(OrbitCameraController.OnDisable))]
    private static void ReleaseCamera(OrbitCameraController __instance)
    {
        if (ActiveCamera?.Controller == __instance)
            ExitCamera();
    }

    private static void CreateButton()
    {
        // The simulation's Close button occupies the editor's Play position.
        var stop = page.transform.Find("Canvas/Content/Top/SImControl/Close");
        var template = page.transform.Find("Canvas/Content/Top/Freeze");
        if (stop == null || template == null)
            throw new InvalidOperationException("The simulation toolbar could not be found.");

        var rect = AddRect("First Person", stop, new Vector2(.5f, 0), new Vector2(0, -23), new Vector2(72, 36));
        buttonObject = rect.gameObject;
        var fill = AddImage(rect, template.Find("Field").GetComponent<Image>());
        var borderRect = AddRect("Border", rect, new Vector2(.5f, .5f), Vector2.zero, rect.sizeDelta);
        AddImage(borderRect, template.Find("Field/Border").GetComponent<Image>()).raycastTarget = false;

        var button = buttonObject.AddComponent<Button>();
        button.targetGraphic = fill;
        button.colors = template.GetComponent<Button>().colors;
        button.onClick.AddListener((Action)ToggleWalking);

        var style = template.Find("Text").GetComponent<TextMeshProUGUI>();
        var textRect = AddRect("Label", rect, new Vector2(.5f, .5f), Vector2.zero, rect.sizeDelta);
        label = textRect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = style.font;
        label.fontSize = 21;
        label.color = style.color;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        label.text = "FPS";
        CreateCrosshair(page.transform.Find("Canvas/Content"), style);
    }

    private static void CreateCrosshair(Transform parent, TextMeshProUGUI style)
    {
        var center = new Vector2(.5f, .5f);
        var root = AddRect("First Person Crosshair", parent, center, Vector2.zero, Vector2.zero);
        crosshair = root.gameObject;
        AddLine("Horizontal outline", 16, 5, new Color(.07f, .06f, .04f, .85f));
        AddLine("Vertical outline", 5, 16, new Color(.07f, .06f, .04f, .85f));
        AddLine("Horizontal", 14, 2, new Color(1f, .94f, .82f));
        AddLine("Vertical", 2, 14, new Color(1f, .94f, .82f));

        var prompt = AddRect("Enter Follow Camera", root, center, new Vector2(0, -31), new Vector2(360, 28));
        interactionPrompt = prompt.gameObject.AddComponent<TextMeshProUGUI>();
        interactionPrompt.font = style.font;
        interactionPrompt.fontSize = 21;
        interactionPrompt.color = style.color;
        interactionPrompt.alignment = TextAlignmentOptions.Center;
        interactionPrompt.raycastTarget = false;
        interactionPrompt.gameObject.SetActive(false);
        crosshair.SetActive(false);

        void AddLine(string name, float width, float height, Color color)
        {
            var line = AddRect(name, root, center, Vector2.zero, new Vector2(width, height));
            var image = line.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }
    }

    private static RectTransform AddRect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var item = new GameObject(name, new[] { Il2CppType.Of<RectTransform>() });
        var rect = item.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static Image AddImage(RectTransform rect, Image sample)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = sample.sprite;
        image.type = sample.type;
        image.color = sample.color;
        return image;
    }

    private static void ToggleWalking()
    {
        try
        {
            if (ActiveCamera != null)
            {
                if (ActiveCamera is FollowCamera)
                    LeaveFollowCamera();
                else
                    ExitCamera();
                return;
            }

            if (buttonObject == null || !buttonObject.activeInHierarchy)
                return;
            var sim = page.sim;
            var controller = sim.cameraSim?.camera;
            if (controller == null || !controller.isActiveAndEnabled || controller.cam == null)
                return;

            var project = page.viewable.project;
            var channel = KeyboardChannels.EnsureFootChannel(project);
            ReleaseBuiltInCamera(sim.cameraSim);
            ClearObjectFocus(controller);
            EnterCamera(new WalkCamera(sim, controller, project, channel.id));
        }
        catch (Exception ex) { Fail(ex); }
    }

    private static void EnterFollowCamera(CameraSim sim, CameraPartSim block)
    {
        if (failed || page == null || page.sim != sim.project || buttonObject == null || !buttonObject.activeInHierarchy)
            return;

        try
        {
            if (cameraSwitchFrame == Time.frameCount)
                return;
            if (ActiveCamera == null)
            {
                ReleaseBuiltInCamera(sim);
                ClearObjectFocus(sim.camera);
            }
            var camera = new FollowCamera(sim, block);
            suspendedWalk = ActiveCamera as WalkCamera;
            cameraSwitchFrame = Time.frameCount;
            EnterCamera(camera);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private static void UpdateInteraction(WalkCamera walk)
    {
        var cameraSim = walk.Simulation.cameraSim;
        if (cameraSim == null || cameraSwitchFrame == Time.frameCount)
            return;

        var ray = walk.Controller.cam.ViewportPointToRay(new Vector3(.5f, .5f, 0f));
        var target = FindFollowBlock(cameraSim, ray, 4.5f);
        if (target == null)
        {
            SetInteractionPrompt(null);
            return;
        }

        var input = new CameraInteraction(target.part.signal.value);
        SetInteractionPrompt($"[{input.Label}] Enter Follow Camera");
        if (input.Pressed)
            EnterFollowCamera(cameraSim, target);
    }

    private static void SetInteractionPrompt(string text)
    {
        if (interactionPrompt == null)
            return;
        bool visible = text != null;
        if (visible && interactionPrompt.text != text)
            interactionPrompt.text = text;
        if (interactionPrompt.gameObject.activeSelf != visible)
            interactionPrompt.gameObject.SetActive(visible);
    }

    private static void TryClickFollowBlock(ProjectSim sim, WorldPointablePort port)
    {
        var mouse = Mouse.current;
        var cameraSim = sim.cameraSim;
        if (mouse == null || !mouse.leftButton.wasReleasedThisFrame || port == null
            || port.isPointerOverUI || !port.isPointerInside || cameraSim?.camera?.cam == null)
            return;

        var ray = cameraSim.camera.cam.ScreenPointToRay(mouse.position.ReadValue());
        var target = FindFollowBlock(cameraSim, ray, 1000f);
        if (target != null)
            EnterFollowCamera(cameraSim, target);
    }

    private static CameraPartSim FindFollowBlock(CameraSim cameraSim, Ray ray, float reach)
    {
        var sim = cameraSim.project;
        var physics = sim.physicsController.physicsScene;
        var world = Physics.defaultPhysicsScene;
        int mask = Physics.DefaultRaycastLayers & ~((1 << sim.ghostLayer) | (1 << sim.signalLayer));
        RaycastHit hit = default;
        bool hitSomething = physics.IsValid() && physics.Raycast(ray.origin, ray.direction, out hit, reach,
            mask, QueryTriggerInteraction.Ignore);
        if (!world.Equals(physics) && world.Raycast(ray.origin, ray.direction, out var other, reach,
                mask, QueryTriggerInteraction.Ignore)
            && (!hitSomething || other.distance < hit.distance))
        {
            hit = other;
            hitSomething = true;
        }
        if (!hitSomething || hit.collider == null)
            return null;

        var target = hit.collider.GetComponentInParent<CameraPartSim>()
            ?? hit.collider.GetComponentInParent<SimShape>()?.part?.TryCast<CameraPartSim>();
        if (target != null && target.project == sim && FollowBlock.Matches(target.part))
            return target;

        var parts = cameraSim.allCameraParts;
        if (parts == null)
            return null;
        foreach (var block in parts)
        {
            if (block != null && FollowBlock.Matches(block.part) && block.colliders?.Contains(hit.collider) == true)
                return block;
        }
        return null;
    }

    private static void ReleaseBuiltInCamera(CameraSim sim)
    {
        if (sim.currentCamera != null)
            sim.EndCamera(sim.currentCamera);
    }

    private static void EnterCamera(ControlledCamera camera)
    {
        ActiveCamera = camera;
        camera.CaptureCursor();
        label.text = "ESC";
        crosshair.SetActive(true);
        SetInteractionPrompt(null);
    }

    internal static void LeaveFollowCamera()
    {
        if (ActiveCamera is not FollowCamera follow)
            return;
        if (suspendedWalk == null)
        {
            ExitCamera();
            return;
        }

        var walk = suspendedWalk;
        suspendedWalk = null;
        follow.Restore();
        cameraSwitchFrame = Time.frameCount;
        EnterCamera(walk);
    }

    private static void ExitCamera()
    {
        var previous = ActiveCamera;
        if (previous == null)
            return;

        cameraSwitchFrame = Time.frameCount;
        ActiveCamera = null;
        previous.Restore();
        suspendedWalk?.Restore();
        suspendedWalk = null;
        SetInteractionPrompt(null);
        if (label != null)
            label.text = "FPS";
        if (crosshair != null)
            crosshair.SetActive(false);
    }

    private static void SetVisible(bool visible)
    {
        if (!visible)
            ExitCamera();
        if (buttonObject != null && buttonObject.activeSelf != visible)
            buttonObject.SetActive(visible);
    }

    private static void RemoveButton()
    {
        ExitCamera();
        if (buttonObject != null)
            UnityEngine.Object.Destroy(buttonObject);
        if (crosshair != null)
            UnityEngine.Object.Destroy(crosshair);
        buttonObject = null;
        crosshair = null;
        interactionPrompt = null;
        label = null;
        page = null;
    }

    private static void Fail(Exception ex)
    {
        failed = true;
        Log.LogError(ex);
        RemoveButton();
    }
}
