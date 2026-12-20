using PanguEngine.Registries;

namespace PanguEngine.Chat;

/// <summary>
/// Provides the message categories registered by the engine.
/// </summary>
public static class BuiltinMessageCategories
{
    /// <summary>Gets the category for public player chat.</summary>
    public static MessageCategory Public { get; } = new("公开", alwaysVisible: true);

    /// <summary>Gets the category for general system notifications.</summary>
    public static MessageCategory System { get; } = new("系统", alwaysVisible: true);

    /// <summary>Gets the category for command results and errors.</summary>
    public static MessageCategory Command { get; } = new("指令", alwaysVisible: true);

    internal static void Register(IWritableRegistry<MessageCategory> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "public"), Public);
        registry.Register(ResourceKey.Create("pangu", "system"), System);
        registry.Register(ResourceKey.Create("pangu", "command"), Command);
    }
}
