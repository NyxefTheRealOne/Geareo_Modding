using System.Text.Json.Nodes;
using GRP;
using HarmonyLib;
using UnityEngine;

namespace FirstPerson;

[HarmonyPatch]
internal static class FollowBlock
{
    private const string PartTag = "geareo_first_person_follow";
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

    [HarmonyPrefix, HarmonyPatch(typeof(CameraSim), nameof(CameraSim.ToggleCamera))]
    private static bool ToggleFollowBlock(CameraSim __instance, CameraPartSim __0)
    {
        if (!Matches(__0?.part))
        {
            Mod.ReleaseCustomCamera(__instance.project);
            return true;
        }
        return !Mod.TryToggleFollow(__instance, __0);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CameraPartSim), nameof(CameraPartSim.End))]
    private static void OnPartRemoved(CameraPartSim __instance)
    {
        if (Mod.ActiveCamera is FollowCamera follow && follow.Block == __instance)
            Mod.LeaveFollowCamera();
    }
}
