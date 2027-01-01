using PanguEngine.Registries;
using PanguEngine.World.Blocks;

namespace PanguEngine.World.Items;

/// <summary>Provides the built-in item definitions.</summary>
public static class BuiltinItems
{
    /// <summary>The stone block item.</summary>
    public static BlockItem Stone { get; } = new(BuiltinBlocks.Stone);

    /// <summary>The grass block item.</summary>
    public static BlockItem Grass { get; } = new(BuiltinBlocks.Grass);

    /// <summary>The dirt block item.</summary>
    public static BlockItem Dirt { get; } = new(BuiltinBlocks.Dirt);

    /// <summary>Finds the registered item associated with a block, or null when none is registered.</summary>
    /// <param name="block">The block whose item is requested.</param>
    /// <returns>The corresponding block item.</returns>
    public static BlockItem? FindBlockItem(Block block)
    {
        foreach (var entry in BuiltinRegistries.Item.Entries)
        {
            if (entry.Value is BlockItem item && ReferenceEquals(item.Block, block))
                return item;
        }

        return null;
    }

    internal static void Register(IWritableRegistry<Item> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "stone"), Stone);
        registry.Register(ResourceKey.Create("pangu", "grass"), Grass);
        registry.Register(ResourceKey.Create("pangu", "dirt"), Dirt);
        registry.Register(ResourceKey.Create("pangu", "red_glass"), new BlockItem(BuiltinBlocks.RedGlass));
        registry.Register(ResourceKey.Create("pangu", "green_glass"), new BlockItem(BuiltinBlocks.GreenGlass));
        registry.Register(ResourceKey.Create("pangu", "blue_glass"), new BlockItem(BuiltinBlocks.BlueGlass));
        registry.Register(ResourceKey.Create("pangu", "yellow_glass"), new BlockItem(BuiltinBlocks.YellowGlass));
        registry.Register(ResourceKey.Create("pangu", "red_light"), new BlockItem(BuiltinBlocks.RedLight));
        registry.Register(ResourceKey.Create("pangu", "green_light"), new BlockItem(BuiltinBlocks.GreenLight));
        registry.Register(ResourceKey.Create("pangu", "blue_light"), new BlockItem(BuiltinBlocks.BlueLight));
        registry.Register(ResourceKey.Create("pangu", "white_light"), new BlockItem(BuiltinBlocks.WhiteLight));
        registry.Register(ResourceKey.Create("pangu", "cyan_light"), new BlockItem(BuiltinBlocks.CyanLight));
        registry.Register(ResourceKey.Create("pangu", "magenta_light"), new BlockItem(BuiltinBlocks.MagentaLight));
        registry.Register(ResourceKey.Create("pangu", "yellow_light"), new BlockItem(BuiltinBlocks.YellowLight));
        registry.Register(ResourceKey.Create("pangu", "light_gray"), new BlockItem(BuiltinBlocks.LightGray));
    }
}
