using GRP;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hydraulics;

// Only the link inside an oil valve is metered. Its two external connections
// retain their own areas, regardless of the valve handle or control signal.
internal sealed class OilValve
{
    readonly ValvePartSim sim;
    readonly ValvePart part;
    readonly Channel channel;
    bool missingSignal;

    public OilValve(ValvePartSim sim)
    {
        this.sim = sim;
        part = sim.part;
        if (part.useSignal.value) channel = part.project?.hub?.GetChannel(part.channel.value);
    }

    public double Area()
    {
        double opening;
        if (part.useSignal.value)
        {
            var signal = part.signal.value;
            float input = 0;
            if (sim.receiver != null && signal.IsValid() && !missingSignal)
            {
                try { input = sim.receiver.GetValue(signal); }
                catch (Il2CppInterop.Runtime.Il2CppException)
                {
                    // A missing binding must not disable every oil circuit.
                    missingSignal = true;
                    Mod.Log.LogWarning("Unregistered valve signal. Check its channel and binding.");
                }
            }
            if (signal.type == SignalType.Keyboard && channel?.keyboard.value == true &&
                Application.isFocused && Keyboard.current is { } keyboard && signal.inputKey != Key.None &&
                keyboard[signal.inputKey]?.isPressed == true) input = 1;
            opening = ValveLaw.Command(input, part.inverted.value);
        }
        else
        {
            var handle = sim.visual?.trim;
            float angle = handle != null ? handle.localEulerAngles.z : float.NaN;
            opening = ValveLaw.Position(angle, part.trimPosition.value);
        }
        var diameter = 2 * part.radius.value;
        return diameter * diameter * opening;
    }
}
