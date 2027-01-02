using PanguEngine.Input;

namespace PanguEngine.Desktop.Sdl;

/// <summary>Maps SDL mouse button numbers to engine mouse buttons.</summary>
internal static class SdlMouseMapping
{
    /// <summary>Gets the mouse buttons supported by the SDL input implementation.</summary>
    internal static IReadOnlyList<MouseButton> SupportedButtons { get; } =
    [
        MouseButton.Left,
        MouseButton.Middle,
        MouseButton.Right,
        MouseButton.Button4,
        MouseButton.Button5,
        MouseButton.Button6,
        MouseButton.Button7,
        MouseButton.Button8,
        MouseButton.Button9,
        MouseButton.Button10,
        MouseButton.Button11,
        MouseButton.Button12
    ];

    /// <summary>Tries to translate a one-based SDL button number to an engine mouse button.</summary>
    internal static bool TryGetButton(byte button, out MouseButton result)
    {
        result = button switch
        {
            1 => MouseButton.Left,
            2 => MouseButton.Middle,
            3 => MouseButton.Right,
            >= 4 and <= 12 => (MouseButton)(button - 1),
            _ => MouseButton.Unknown
        };

        return result != MouseButton.Unknown;
    }
}