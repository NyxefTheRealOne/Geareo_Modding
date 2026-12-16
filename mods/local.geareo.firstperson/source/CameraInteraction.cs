using GRP;
using UnityEngine.InputSystem;

namespace FirstPerson;

internal readonly struct CameraInteraction
{
    private readonly Key key;
    private readonly SignalMouse button;

    internal CameraInteraction(Signal signal)
    {
        key = signal?.type == SignalType.Keyboard && signal.inputKey != Key.None && signal.inputKey != Key.Escape
            ? signal.inputKey : Key.E;
        button = signal?.type == SignalType.Mouse ? signal.mouse : SignalMouse.None;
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

    internal bool Held => button switch
    {
        SignalMouse.Left => Mouse.current?.leftButton.isPressed == true,
        SignalMouse.Right => Mouse.current?.rightButton.isPressed == true,
        SignalMouse.Middle => Mouse.current?.middleButton.isPressed == true,
        SignalMouse.ScrollUp or SignalMouse.ScrollDown => false,
        _ => Keyboard.current?[key]?.isPressed == true
    };
}
