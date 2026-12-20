using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Input;
using PanguEngine.Network.Packets;
using PanguEngine.Server.Commands;
using PanguEngine.World.Blocks;
using PanguEngine.World.Entities;
using PanguEngine.World.Items;

namespace PanguEngine.Registries;

/// <summary>
/// Registers built-in engine registries.
/// </summary>
public static class BuiltinRegistries
{
    /// <summary>The built-in block registry.</summary>
    public static readonly DefaultedRegistry<Block> Block =
        new(RegistryKeys.Block, ResourceKey.Create("pangu", "air"));

    /// <summary>The built-in item registry.</summary>
    public static readonly Registry<Item> Item = new(RegistryKeys.Item, World.Items.Item.ValidateRegistration);

    /// <summary>The built-in sound category registry.</summary>
    public static readonly Registry<SoundCategory> SoundCategory = new(RegistryKeys.SoundCategory);

    /// <summary>The built-in sound event registry.</summary>
    public static readonly Registry<SoundEvent> SoundEvent = new(RegistryKeys.SoundEvent);

    /// <summary>The built-in message category registry.</summary>
    public static readonly Registry<MessageCategory> MessageCategory = new(RegistryKeys.MessageCategory);

    /// <summary>The built-in server command registry.</summary>
    public static readonly Registry<Command> Command = new(RegistryKeys.Command);

    /// <summary>The built-in HUD component registry.</summary>
    public static readonly Registry<HudDefinition> Hud = new(RegistryKeys.Hud);

    /// <summary>The built-in input action registry.</summary>
    public static readonly Registry<InputAction> InputAction = new(RegistryKeys.InputAction);

    /// <summary>The built-in input context registry.</summary>
    public static readonly Registry<InputContext> InputContext = new(RegistryKeys.InputContext);

    /// <summary>The built-in entity component type registry.</summary>
    public static readonly Registry<ComponentType> EntityComponentType =
        new(RegistryKeys.EntityComponentType, (current, _, value) => value.ValidateRegistration(current));

    /// <summary>The built-in entity type registry.</summary>
    public static readonly Registry<EntityType> EntityType =
        new(RegistryKeys.EntityType, (_, _, value) => value.ValidateRegistration(EntityComponentType));

    /// <summary>The built-in registry for Play packets sent to the server.</summary>
    public static readonly Registry<ServerboundPacketType> ServerboundPacket =
        new(RegistryKeys.ServerboundPacket, ServerboundPacketType.ValidateRegistration);

    /// <summary>The built-in registry for Play packets sent to the client.</summary>
    public static readonly Registry<ClientboundPacketType> ClientboundPacket =
        new(RegistryKeys.ClientboundPacket, ClientboundPacketType.ValidateRegistration);

    /// <summary>
    /// Registers the built-in registries in the specified registry manager.
    /// </summary>
    /// <param name="manager">The registry manager to populate.</param>
    internal static void Register(RegistryManager manager)
    {
        manager.Register(Block);
        manager.Register(Item);
        manager.Register(SoundCategory);
        manager.Register(SoundEvent);
        manager.Register(MessageCategory);
        manager.Register(Command);
        manager.Register(Hud);
        manager.Register(InputAction);
        manager.Register(InputContext);
        manager.Register(EntityComponentType);
        manager.Register(EntityType);
        manager.Register(ServerboundPacket);
        manager.Register(ClientboundPacket);
    }
}
