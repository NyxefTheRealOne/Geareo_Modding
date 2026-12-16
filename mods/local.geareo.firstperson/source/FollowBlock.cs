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
    private static bool drawingInspector;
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
        drawingInspector = Matches(__instance);
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(CameraPart), nameof(CameraPart.OnExpositorUI))]
    private static void InspectorEnd() => drawingInspector = false;

    [HarmonyPostfix, HarmonyPatch(typeof(CameraPart), nameof(CameraPart.OnExpositorUI))]
    private static void OutputChannel(CameraPart __instance, ImUIBuilder __0)
    {
        if (!Matches(__instance)) return;
        drawingInspector = false;
        int before = KeyboardChannel(__instance);
        int after = ChannelImUIViewExt.Channel(__0, "Keyboard channel", before, Array.Empty<ViewParam>());
        if (after != before)
            __instance.metadata[ChannelTag] = new JValue(after);
    }

    [HarmonyPatch]
    private static class HideEntryChannel
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            typeof(ChannelImUIViewExt).GetMethods().Where(m => m.Name == "Channel" && m.ReturnType == typeof(int));

        private static bool Prefix(object[] __args, ref int __result)
        {
            if (!drawingInspector) return true;
            __result = __args.OfType<int>().First();
            return false;
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraSim), nameof(CameraSim.ToggleCamera))]
    private static bool ToggleFollowBlock(CameraSim __instance, CameraPartSim __0)
    {
        if (!Matches(__0?.part))
        {
            Mod.ReleaseCustomCamera(__instance.project);
            return true;
        }
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPartSim), nameof(CameraPartSim.End))]
    private static void OnPartRemoved(CameraPartSim __instance)
    {
        if (Mod.ActiveCamera is FollowCamera follow && follow.Block == __instance)
            Mod.LeaveFollowCamera();
    }
}
