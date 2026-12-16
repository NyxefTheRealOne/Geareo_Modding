using GeareoModLoader;
using HarmonyLib;
using GRP;
using UnityEngine;

namespace Hydraulics;

[HarmonyPatch]
public class Mod : IGeareoMod
{
    internal static BepInEx.Logging.ManualLogSource Log;
    internal const string Key = "geareo_oil";
    public void Load(ModContext context)
    {
        Log = context.Log;
        context.Harmony.PatchAll(typeof(Mod));
        patcher = context.Harmony;
    }

    static Harmony patcher;
    static Sprite Drop()
    {
        var t = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float u = x - 31.5f, v = y - 24;
                float d = v < 11 ? MathF.Sqrt(u * u + v * v) - 20 : MathF.Abs(u) - (37 - v) * 0.647f;
                float glint = MathF.Sqrt((u + 8) * (u + 8) + (v + 5) * (v + 5)) - 4;
                t.SetPixel(x, y, new Color(1, 1, 1, Math.Clamp(.5f - Math.Max(d, -glint), 0, 1)));
            }
        t.Apply();
        return Sprite.Create(t, new Rect(0, 0, 64, 64), new Vector2(.5f, .5f));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Catalog), "OnContext")]
    static void Populate(Catalog __instance)
    {
        try
        {
            var c = __instance.config;
            PartCategoryConfig steam = null;
            foreach (var cat in c.categories)
            {
                if (cat.tooltip == "Hydraulics") return;
                if (cat.tooltip == "prj_cat_steam") steam = cat;
            }
            if (steam == null) return;
            var tab = UnityEngine.Object.Instantiate(steam);
            UnityEngine.Object.DontDestroyOnLoad(tab.gameObject);
            tab.name = "Hydraulics";
            tab.tooltip = "Hydraulics";
            tab.icon = Drop();
            var parts = new List<PartDefinitionConfig>();
            void Add(PartDefinitionConfig original, string id, string title, string hint, string color = "#168D95", string fields = "")
            {
                var d = UnityEngine.Object.Instantiate(original);
                UnityEngine.Object.DontDestroyOnLoad(d.gameObject);
                d.category = tab;
                d.name = title;
                d.titleKey = title;
                d.tooltipKey = hint;
                d.copySelected = false;
                d.data = "{\"_m\":{\"" + Key + "\":\"" + id + "\"},\"color\":\"" + color + "\"" + fields + "}";
                parts.Add(d);
            }
            foreach (var d in c.parts)
            {
                if (d.category?.Pointer != steam.Pointer) continue;
                switch (d.part.config.key)
                {
                    case "boiler":
                        Add(d, "pump", "Oil pump", "Feeds the line up to the pressure setting. Adjust delivery and optional signal control in the inspector.", "#E39A35", ",\"pressure\":6,\"useHeat\":false");
                        Add(d, "tank", "Return tank", "Connect to the low side to collect return oil and replenish the line.", "#345469");
                        break;
                    case "pipe":
                        Add(d, "pipe", "Oil pipe", "Rigid oil line. Close unused ends to hold pressure.");
                        break;
                    case "hose": Add(d, "hose", "Hydraulic hose", "Flexible oil line for moving assemblies.", "#254755"); break;
                    case "piston": Add(d, "ram", "Hydraulic piston", "Pump into one end and route the other to a tank. Close both paths to hold."); break;
                    case "valve": Add(d, "valve", "Flow valve", "Set Opening % or use a channel signal. Inline is open and crosswise is closed.", "#DB783B"); break;
                    case "regulator": Add(d, "regulator", "Pressure reducer", "Limits downstream pressure. Install in the direction of flow."); break;
                    case "gauge": Add(d, "gauge", "Oil gauge", "Monitor line pressure. The return tank sits at 1.", "#345469", ",\"min\":0,\"max\":10"); break;
                }
            }
            c.categories.Add(tab);
            foreach (var p in parts) c.parts.Add(p);
            Log.LogInfo($"Registered {parts.Count} hydraulic definitions.");
        }
        catch (Exception ex) { Log.LogError(ex); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PartDefinitionConfig), "get_title")]
    static void Title(PartDefinitionConfig __instance, ref string __result)
    {
        if (__instance.category?.tooltip == "Hydraulics") __result = __instance.titleKey;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PartDefinitionConfig), "get_tooltip")]
    static void Hint(PartDefinitionConfig __instance, ref string __result)
    {
        if (__instance.category?.tooltip == "Hydraulics") __result = __instance.titleKey + "\n" + __instance.tooltipKey;
    }

    // Wait until the game has initialized project serialization.
    [HarmonyPrefix, HarmonyPatch(typeof(ProjectSim), "AddProject")]
    static void OnAdd(ProjectSim __instance)
    {
        if (patcher != null)
        {
            patcher.PatchAll(typeof(Simulation));
            patcher = null;
        }
        Simulation.Track(__instance);
    }
}



