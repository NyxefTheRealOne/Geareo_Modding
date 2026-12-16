using System.Reflection;
using GRP;
using GRP.Pages.NSShortcuts;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FirstPerson;

[HarmonyPatch]
internal static class WalkShortcuts
{
    internal const string Sprint = "first_person_sprint";
    internal const string Jump = "first_person_jump";

    [HarmonyPrefix, HarmonyPatch(typeof(Main), nameof(Main.Start))]
    private static void AddBindings(Main __instance)
    {
        try
        {
            var actions = __instance.config.shortcutController.shortcuts;
            ShortcutActionConfig template = null;
            foreach (var action in actions)
            {
                if (action.key == Sprint)
                    return;
                if (action.key == "move_forward")
                    template = action;
            }
            if (template == null)
                return;

            var sprint = CopyBinding(template, Sprint, Key.LeftShift);
            var jump = CopyBinding(template, Jump, Key.Space);
            actions.Add(sprint);
            actions.Add(jump);
        }
        catch (Exception ex) { Mod.Log.LogWarning($"Could not register walking shortcuts. {ex}"); }
    }

    [HarmonyPatch]
    private static class ShortcutNames
    {
        private static MethodBase TargetMethod()
        {
            var factory = AccessTools.Inner(typeof(ShortcutsPage), "__c__DisplayClass1_0");
            return AccessTools.Method(factory, "__ctor_b__1");
        }

        private static void Postfix(ShortcutAction __0, ShortcutActionViewable __result)
        {
            switch (__0.config.key)
            {
                case Sprint: __result.name = "First Person: Sprint"; break;
                case Jump: __result.name = "First Person: Jump"; break;
            }
        }
    }

    private static ShortcutActionConfig CopyBinding(ShortcutActionConfig template, string name, Key key)
    {
        var copy = UnityEngine.Object.Instantiate(template);
        UnityEngine.Object.DontDestroyOnLoad(copy.gameObject);
        copy.key = name;
        copy.defaultBindings = new Il2CppSystem.Collections.Generic.List<KeyBindingData>();
        var keys = new Il2CppSystem.Collections.Generic.List<Key>();
        keys.Add(key);
        copy.defaultBindings.Add(new KeyBindingData { keys = keys });
        return copy;
    }
}
