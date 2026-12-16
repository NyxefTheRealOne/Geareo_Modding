using GRP;
using HarmonyLib;
using UnityEngine;

namespace FirstPerson;

[HarmonyPatch]
internal static class KeyboardChannels
{
    private const string FootChannelName = "fps_by_foot";
    private static Routing activeRead;

    internal static Channel EnsureFootChannel(Project project)
    {
        var hub = project.hub;
        var channels = hub.channels;
        for (int i = 0; i < channels.Count; i++)
        {
            var channel = channels[i];
            if (string.Equals(channel.name.value, FootChannelName, StringComparison.OrdinalIgnoreCase))
                return channel;
        }

        var created = hub.CreateChannel();
        created.name.value = FootChannelName;
        created.keyboard.value = false;
        return created;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ProjectPageView), nameof(ProjectPageView.Setup))]
    private static void PrepareEditorChannel(ProjectPageView __instance)
    {
        try
        {
            if (__instance.viewable?.project is { } project)
                EnsureFootChannel(project);
        }
        catch (Exception ex) { Mod.Log.LogWarning($"Could not prepare the on-foot channel. {ex}"); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ProjectSimPage), nameof(ProjectSimPage.OnContext))]
    private static void PrepareSimulationChannel(ProjectSimPage __instance)
    {
        try
        {
            if (__instance.project is { } project)
                EnsureFootChannel(project);
        }
        catch (Exception ex) { Mod.Log.LogWarning($"Could not prepare the simulation keyboard channel. {ex}"); }
    }

    private sealed class Routing
    {
        internal readonly Routing Previous;
        internal readonly ChannelId Channel;
        internal readonly Il2CppSystem.Collections.Generic.List<HubReceiver> Receivers;
        private readonly HashSet<IntPtr> receiverIds = new();

        internal Routing(Routing previous, ChannelId channel, Il2CppSystem.Collections.Generic.List<HubReceiver> receivers)
        {
            Previous = previous;
            Channel = channel;
            Receivers = receivers;
            foreach (var receiver in receivers)
            {
                if (receiver != null)
                    receiverIds.Add(receiver.Pointer);
            }
        }

        internal bool Owns(HubReceiver receiver) => receiverIds.Contains(receiver.Pointer);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(HubSim), nameof(HubSim.ReadGlobal))]
    private static void RouteGlobalKeys(HubSim __instance, out Routing __state)
    {
        __state = null;
        var camera = Mod.ActiveCamera;
        if (camera == null || !camera.IsValid || !Application.isFocused || __instance.project != camera.Simulation)
            return;

        if (__instance.projectByReceivers.TryGetValue(camera.Project, out var receivers))
            activeRead = __state = new Routing(activeRead, camera.KeyboardChannel, receivers);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(HubReceiver), nameof(HubReceiver.SetValue))]
    private static bool FilterGlobalKey(HubReceiver __instance, Signal __0)
    {
        return activeRead == null || __0.type != SignalType.Keyboard || !activeRead.Owns(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(HubSim), nameof(HubSim.ReadGlobal))]
    private static void DeliverKeys(Routing __state)
    {
        if (__state == null)
            return;
        activeRead = __state.Previous;
        if (__state.Channel == ChannelId.none)
            return;

        var keyboard = Kee.instance;
        // Deliver only signals a part is listening for, even on a channel whose
        // normal global keyboard input is off.
        foreach (var receiver in __state.Receivers)
        {
            if (receiver == null || receiver.channel != __state.Channel)
                continue;
            foreach (var signal in receiver.signals)
            {
                if (signal.type == SignalType.Keyboard)
                    receiver.SetValue(signal, keyboard.GetKey(signal.inputKey) ? 1f : 0f);
            }
        }
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(HubSim), nameof(HubSim.ReadGlobal))]
    private static void RestoreRouting(Routing __state)
    {
        if (__state != null)
            activeRead = __state.Previous;
    }
}
