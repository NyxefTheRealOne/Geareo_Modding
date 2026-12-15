using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using GRP;
using HarmonyLib;

namespace GeareoModLoader;

[BepInPlugin("local.geareo.modloader", "Geareo Mod Loader", Version)]
public sealed class Plugin : BasePlugin
{
    internal const string Version = "1.2.0";
    internal static ManualLogSource Logger { get; private set; } = null!;
    internal static ModLibrary Library { get; private set; } = null!;
    private static MainMenuPage? _page;
    private static ModsMenu? _menu;
    private static bool _menuFailed;

    public override void Load()
    {
        Logger = Log;
        Library = new ModLibrary(Path.Combine(Paths.GameRootPath, "Mods"),
            Path.Combine(Paths.ConfigPath, "GeareoMods", "selection.json"), Log);
        new Harmony("local.geareo.modloader").PatchAll(typeof(Plugin).Assembly);
        Library.Start();
        Log.LogInfo($"Mods menu installed. Discovered {Library.Packages.Count} package(s) in {Library.Root}.");
    }

    [HarmonyPatch(typeof(MainMenuPage), nameof(MainMenuPage.OnContext))]
    private static class MainPageHook
    {
        private static void Postfix(MainMenuPage __instance) => _page = __instance;
    }

    [HarmonyPatch(typeof(MainMenuScene), nameof(MainMenuScene.Update))]
    private static class MainSceneUpdateHook
    {
        private static void Postfix()
        {
            if (_menuFailed)
                return;
            try
            {
                bool visible = _page is not null && _page.isOpen && _page.isTop;
                if (visible && _menu is null)
                    _menu = new ModsMenu(Library);
                _menu?.SetVisible(visible);
                if (visible)
                    _menu?.Tick();
            }
            catch (Exception ex)
            {
                _menuFailed = true;
                _menu?.Destroy();
                _menu = null;
                Logger.LogError($"Could not show the Mods menu: {ex}");
            }
        }
    }

    [HarmonyPatch(typeof(MainMenuScene), nameof(MainMenuScene.OnDispose))]
    private static class MainSceneDisposeHook
    {
        private static void Postfix()
        {
            _menu?.Destroy();
            _menu = null;
            _page = null;
            _menuFailed = false;
        }
    }
}
