using PanguEngine.Registries;
using Silk.NET.Maths;

namespace PanguEngine.Input;

/// <summary>
/// Provides the built-in logical input actions.
/// </summary>
public static class BuiltinInputActions
{
    /// <summary>The two-dimensional movement action.</summary>
    public static InputAction Move { get; } = new(InputValueType.Axis2D,
    [
        InputBinding.Axis2D("forward", BuiltinInputContexts.Game, Key.W, new Vector2D<double>(0, 1)),
        InputBinding.Axis2D("backward", BuiltinInputContexts.Game, Key.S, new Vector2D<double>(0, -1)),
        InputBinding.Axis2D("left", BuiltinInputContexts.Game, Key.A, new Vector2D<double>(-1, 0)),
        InputBinding.Axis2D("right", BuiltinInputContexts.Game, Key.D, new Vector2D<double>(1, 0))
    ]);

    /// <summary>The relative pointer look action.</summary>
    public static InputAction Look { get; } = new(InputValueType.Axis2D,
    [
        InputBinding.Axis2D(
            "default",
            BuiltinInputContexts.Game,
            InputSource.MouseMove,
            new Vector2D<double>(1, 1))
    ]);

    /// <summary>The attack action.</summary>
    public static InputAction Attack { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, MouseButton.Left)]);

    /// <summary>The item use action.</summary>
    public static InputAction Use { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, MouseButton.Right)]);

    /// <summary>The target item picking action.</summary>
    public static InputAction Pick { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, MouseButton.Middle)]);

    /// <summary>The pointer capture action.</summary>
    public static InputAction CapturePointer { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, MouseButton.Left, priority: 100)]);

    /// <summary>The action that opens the chat input.</summary>
    public static InputAction OpenChat { get; } = new(InputValueType.Button,
    [
        InputBinding.Button("default", BuiltinInputContexts.Game, Key.Enter),
        InputBinding.Button("keypad", BuiltinInputContexts.Game, Key.KeypadEnter)
    ]);

    /// <summary>The action that opens the command input with a slash prefix.</summary>
    public static InputAction OpenCommand { get; } = new(InputValueType.Button,
    [
        InputBinding.Button("default", BuiltinInputContexts.Game, Key.Slash),
        InputBinding.Button("keypad", BuiltinInputContexts.Game, Key.KeypadDivide)
    ]);

    /// <summary>The action held to display online players.</summary>
    public static InputAction ShowPlayerList { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, Key.Tab)]);

    /// <summary>The pause toggle action.</summary>
    public static InputAction TogglePause { get; } = new(InputValueType.Button,
    [
        InputBinding.Button("game", BuiltinInputContexts.Game, Key.Escape),
        InputBinding.Button("ui", BuiltinInputContexts.Ui, Key.Escape)
    ]);

    /// <summary>The action that toggles the HUD and block selection outline.</summary>
    public static InputAction ToggleHud { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, Key.F1)]);

    /// <summary>The debug information toggle action.</summary>
    public static InputAction ToggleDebugInfo { get; } = new(InputValueType.Button,
        [InputBinding.Button("default", BuiltinInputContexts.Game, Key.F3)]);

    internal static void Register(IWritableRegistry<InputAction> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "move"), Move);
        registry.Register(ResourceKey.Create("pangu", "look"), Look);
        registry.Register(ResourceKey.Create("pangu", "attack"), Attack);
        registry.Register(ResourceKey.Create("pangu", "use"), Use);
        registry.Register(ResourceKey.Create("pangu", "pick"), Pick);
        registry.Register(ResourceKey.Create("pangu", "capture_pointer"), CapturePointer);
        registry.Register(ResourceKey.Create("pangu", "open_chat"), OpenChat);
        registry.Register(ResourceKey.Create("pangu", "open_command"), OpenCommand);
        registry.Register(ResourceKey.Create("pangu", "show_player_list"), ShowPlayerList);
        registry.Register(ResourceKey.Create("pangu", "toggle_pause"), TogglePause);
        registry.Register(ResourceKey.Create("pangu", "toggle_hud"), ToggleHud);
        registry.Register(ResourceKey.Create("pangu", "toggle_debug_info"), ToggleDebugInfo);
    }
}