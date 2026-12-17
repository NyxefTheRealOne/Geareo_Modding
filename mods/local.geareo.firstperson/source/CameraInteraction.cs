using GRP;
using UnityEngine.InputSystem;

namespace FirstPerson;

internal readonly struct CameraInteraction
{
    private readonly Key key;
    private readonly SignalMouse button;

    internal CameraInteraction(Signal signal)
    {
        button = signal?.type == SignalType.Mouse ? signal.mouse : SignalMouse.None;
        // The serialized SignalKey uses Unity's physical key codes.
        var configured = (Key)(int)(signal?.key ?? SignalKey.None);
        bool hasKey = signal?.type == SignalType.Keyboard && configured != Key.None
            && configured != Key.Escape && Enum.IsDefined(typeof(Key), configured);
        key = hasKey ? configured : Key.F;
        EntrySignal = hasKey || button != SignalMouse.None
            ? signal : new Signal { type = SignalType.Keyboard, key = SignalKey.F };
    }

    internal string Label => button switch
    {
        SignalMouse.Left => "LMB",
        SignalMouse.Right => "RMB",
        SignalMouse.Middle => "MMB",
        SignalMouse.ScrollUp => "Scroll Up",
        SignalMouse.ScrollDown => "Scroll Down",
        _ => Keyboard.current?[key]?.displayName ?? key.ToString()
    };

    internal bool Pressed => button switch
    {
        SignalMouse.Left => Mouse.current?.leftButton.wasPressedThisFrame == true,
        SignalMouse.Right => Mouse.current?.rightButton.wasPressedThisFrame == true,
        SignalMouse.Middle => Mouse.current?.middleButton.wasPressedThisFrame == true,
        SignalMouse.ScrollUp => Mouse.current?.scroll.ReadValue().y > 0f,
        SignalMouse.ScrollDown => Mouse.current?.scroll.ReadValue().y < 0f,
        _ => Keyboard.current?[key]?.wasPressedThisFrame == true
    };

    internal Signal EntrySignal { get; }
}
