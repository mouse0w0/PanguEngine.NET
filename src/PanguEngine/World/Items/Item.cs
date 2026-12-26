using PanguEngine.Network.Serialization;
using PanguEngine.Registries;
using PanguEngine.World.Interaction;

namespace PanguEngine.World.Items;

/// <summary>Defines a registered item type.</summary>
public class Item
{
    /// <summary>Encodes and decodes item references using the current session's item identifiers.</summary>
    public static NetworkCodec<Item> NetworkCodec { get; } = NetworkCodecs.RegistryEntry(BuiltinIdTables.Item);

    /// <summary>Uses this item on the selected target or in air.</summary>
    /// <param name="context">The authoritative context for this use.</param>
    /// <returns>The outcome of using the item.</returns>
    public virtual InteractionResult Use(ItemUseContext context) =>
        new(InteractionStatus.NoEffect, context.Hit?.BlockPosition);

    internal static void ValidateRegistration(IRegistry<Item> registry, ResourceKey key, Item item)
    {
        if (item is not BlockItem blockItem)
            return;
        foreach (var entry in registry.Entries)
        {
            if (entry.Value is BlockItem existing && ReferenceEquals(existing.Block, blockItem.Block))
                throw new InvalidOperationException($"Block '{blockItem.Block}' already has item '{entry.Key}'.");
        }
    }
}