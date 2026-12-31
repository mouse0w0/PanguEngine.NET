using PanguEngine.Registries;

namespace PanguEngine.Client.UI.Huds;

/// <summary>
/// Provides the built-in HUD component definitions.
/// </summary>
public static class BuiltinHuds
{
    /// <summary>
    /// Gets the definition of the built-in crosshair component.
    /// </summary>
    public static HudDefinition Crosshair { get; } = new(static () => new CrosshairHud());

    /// <summary>
    /// Gets the definition of the built-in debug information component.
    /// </summary>
    public static HudDefinition DebugInfo { get; } = new(static () => new DebugInfoHud());

    /// <summary>Gets the definition of the current held item display.</summary>
    public static HudDefinition HeldItem { get; } = new(static () => new HeldItemHud());

    /// <summary>Gets the definition of the recent chat message display.</summary>
    public static HudDefinition Chat { get; } = new(static () => new ChatHud());

    /// <summary>Gets the definition of the server-wide online player list.</summary>
    public static HudDefinition PlayerList { get; } = new(static () => new PlayerListHud());

    internal static void Register(IWritableRegistry<HudDefinition> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "crosshair"), Crosshair);
        registry.Register(ResourceKey.Create("pangu", "debug_info"), DebugInfo);
        registry.Register(ResourceKey.Create("pangu", "held_item"), HeldItem);
        registry.Register(ResourceKey.Create("pangu", "chat"), Chat);
        registry.Register(ResourceKey.Create("pangu", "player_list"), PlayerList);
    }
}