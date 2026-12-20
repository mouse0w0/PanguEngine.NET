namespace PanguEngine.Registries;

/// <summary>
/// Provides resource keys for built-in registries.
/// </summary>
public static class RegistryKeys
{
    /// <summary>The key of the registry catalog.</summary>
    public static ResourceKey Registry { get; } = ResourceKey.Create("pangu", "registry");

    /// <summary>The key of the block registry.</summary>
    public static ResourceKey Block { get; } = ResourceKey.Create("pangu", "block");

    /// <summary>The key of the item registry.</summary>
    public static ResourceKey Item { get; } = ResourceKey.Create("pangu", "item");

    /// <summary>The key of the sound category registry.</summary>
    public static ResourceKey SoundCategory { get; } = ResourceKey.Create("pangu", "sound_category");

    /// <summary>The key of the sound event registry.</summary>
    public static ResourceKey SoundEvent { get; } = ResourceKey.Create("pangu", "sound_event");

    /// <summary>The key of the message category registry.</summary>
    public static ResourceKey MessageCategory { get; } = ResourceKey.Create("pangu", "message_category");

    /// <summary>The key of the server command registry.</summary>
    public static ResourceKey Command { get; } = ResourceKey.Create("pangu", "command");

    /// <summary>The key of the HUD component registry.</summary>
    public static ResourceKey Hud { get; } = ResourceKey.Create("pangu", "hud");

    /// <summary>The key of the input action registry.</summary>
    public static ResourceKey InputAction { get; } = ResourceKey.Create("pangu", "input_action");

    /// <summary>The key of the input context registry.</summary>
    public static ResourceKey InputContext { get; } = ResourceKey.Create("pangu", "input_context");

    /// <summary>The key of the entity component type registry.</summary>
    public static ResourceKey EntityComponentType { get; } = ResourceKey.Create("pangu", "entity_component_type");

    /// <summary>The key of the entity type registry.</summary>
    public static ResourceKey EntityType { get; } = ResourceKey.Create("pangu", "entity_type");

    /// <summary>The key of the serverbound Play packet registry.</summary>
    public static ResourceKey ServerboundPacket { get; } = ResourceKey.Create("pangu", "serverbound_packet");

    /// <summary>The key of the clientbound Play packet registry.</summary>
    public static ResourceKey ClientboundPacket { get; } = ResourceKey.Create("pangu", "clientbound_packet");
}
