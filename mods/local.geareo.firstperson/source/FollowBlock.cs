using System.Text.Json.Nodes;
using GRP;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Rhizomatic.ImUI;
using System.Reflection;
using UnityEngine;

namespace FirstPerson;

[HarmonyPatch]
internal static class FollowBlock
{
    private const string PartTag = "geareo_first_person_follow";
    private const string ChannelTag = "geareo_first_person_keyboard_channel";
    private static CameraPart inspectorPart;
    internal static readonly Dictionary<IntPtr, CameraPartSim> LiveBlocks = new();
    private const string Title = "Follow Camera";
    private const string Hint = "Click in orbit view or use the crosshair prompt on foot.";

    [HarmonyPrefix, HarmonyPatch(typeof(Catalog), nameof(Catalog.OnContext))]
    private static void AddPart(Catalog __instance)
    {
        try
        {
            var parts = __instance.config.parts;
            PartDefinitionConfig camera = null;
            int cameraIndex = -1;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.titleKey == Title)
                    return;
                if (part.part?.config?.TryCast<CameraPartConfig>() != null && camera == null)
                {
                    camera = part;
                    cameraIndex = i;
                }
            }
            if (camera == null)
                return;

            var data = string.IsNullOrWhiteSpace(camera.data)
                ? new JsonObject() : JsonNode.Parse(camera.data).AsObject();
            if (data["_m"] is not JsonObject metadata)
                data["_m"] = metadata = new JsonObject();
            metadata[PartTag] = "true";

            var copy = UnityEngine.Object.Instantiate(camera);
            UnityEngine.Object.DontDestroyOnLoad(copy.gameObject);
            copy.name = Title;
            copy.titleKey = Title;
            copy.tooltipKey = Hint;
            copy.copySelected = false;
            copy.data = data.ToJsonString();
            parts.Insert(cameraIndex + 1, copy);
            Mod.Log.LogInfo($"Added {Title} next to Camera in {camera.category.tooltip}.");
        }
        catch (Exception ex) { Mod.Log.LogError($"Could not add the follow camera block. {ex}"); }
    }

    internal static bool Matches(Part part) => part?.metadata?[PartTag]?.ToString() == "true";

    internal static ChannelId KeyboardChannel(CameraPart part)
    {
        return int.TryParse(part.metadata?[ChannelTag]?.ToString(), out int id)
            ? id : part.project.hub.defaultChannel;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPart), nameof(CameraPart.OnExpositorUI))]
    private static void InspectorStart(CameraPart __instance)
    {
        inspectorPart = Matches(__instance) ? __instance : null;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(CameraPart), nameof(CameraPart.OnExpositorUI))]
    private static void InspectorEnd() => inspectorPart = null;

    [HarmonyPostfix, HarmonyPatch(typeof(CameraPart), nameof(CameraPart.OnExpositorUI))]
    private static void DrawKeyboardChannel(CameraPart __instance, ImUIBuilder __0)
    {
        if (!Matches(__instance)) return;
        int previous = KeyboardChannel(__instance);
        int selected = ChannelImUIViewExt.Channel(__0, "Keyboard channel", previous, Array.Empty<ViewParam>());
        if (selected != previous)
            __instance.metadata[ChannelTag] = new JValue(selected);
    }

    // Part.Field builds both the label and the control. Skip the entire
    // named row before either view is allocated.
    [HarmonyPatch]
    private static class HideEntryRow
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            typeof(Part).GetMethods(AccessTools.allDeclared)
                .Where(m => m.Name == "Field" && m.IsGenericMethodDefinition)
                .Select(m => m.MakeGenericMethod(typeof(int)));

        private static bool Prefix(Part __instance, string __1, ref int __result)
        {
            if (inspectorPart == null || __instance.Pointer != inspectorPart.Pointer
                || !string.Equals(__1, "channel", StringComparison.OrdinalIgnoreCase)) return true;
            __result = inspectorPart.channel.value;
            return false;
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPartSim), nameof(CameraPartSim.Setup))]
    private static void BindEntryChannel(CameraPartSim __instance)
    {
        var part = __instance.part;
        if (!Matches(part)) return;
        part.channel.value = KeyboardChannels.EnsureFootChannel(part.project).id;
        var input = new CameraInteraction(part.signal.value);
        if (part.signal.value != input.EntrySignal)
            part.signal.value = input.EntrySignal;
        LiveBlocks[__instance.Pointer] = __instance;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(HubSim), nameof(HubSim.AddReceiver))]
    private static void RegisterEntryReceiver(Part __0, ref ChannelId __1)
    {
        if (!Matches(__0)) return;
        __1 = KeyboardChannels.EnsureFootChannel(__0.project).id;
        Mod.Log.LogInfo($"Registering Follow Camera entry on fps_by_foot (channel {__1}).");
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPartSim), nameof(CameraPartSim.SimTick))]
    private static bool ReadEntrySignal(CameraPartSim __instance) => !Matches(__instance.part);

    [HarmonyPrefix, HarmonyPatch(typeof(CameraSim), nameof(CameraSim.ToggleCamera))]
    private static bool ToggleFollowBlock(CameraSim __instance, CameraPartSim __0) =>
        Mod.ActiveCamera?.Simulation != __instance.project && !Matches(__0?.part);

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPartSim), nameof(CameraPartSim.End))]
    private static void OnPartRemoved(CameraPartSim __instance)
    {
        LiveBlocks.Remove(__instance.Pointer);
        if (Mod.ActiveCamera is FollowCamera follow && follow.Block == __instance)
            Mod.LeaveFollowCamera();
    }
}
