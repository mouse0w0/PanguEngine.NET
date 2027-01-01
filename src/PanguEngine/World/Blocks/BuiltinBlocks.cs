using PanguEngine.Registries;

namespace PanguEngine.World.Blocks;

/// <summary>
/// Provides the built-in block definitions.
/// </summary>
public static class BuiltinBlocks
{
    /// <summary>The built-in air block.</summary>
    public static Block Air { get; } = new AirBlock();

    /// <summary>The built-in stone block.</summary>
    public static Block Stone { get; } = new();

    /// <summary>The built-in grass block.</summary>
    public static Block Grass { get; } = new();

    /// <summary>The built-in dirt block.</summary>
    public static Block Dirt { get; } = new();

    /// <summary>The built-in red glass block.</summary>
    public static Block RedGlass { get; } = new GlassBlock();

    /// <summary>The built-in green glass block.</summary>
    public static Block GreenGlass { get; } = new GlassBlock();

    /// <summary>The built-in blue glass block.</summary>
    public static Block BlueGlass { get; } = new GlassBlock();

    /// <summary>The built-in yellow glass block.</summary>
    public static Block YellowGlass { get; } = new GlassBlock();

    /// <summary>The built-in red example light block.</summary>
    public static Block RedLight { get; } = new LightBlock(15, 0, 0);

    /// <summary>The built-in green example light block.</summary>
    public static Block GreenLight { get; } = new LightBlock(0, 15, 0);

    /// <summary>The built-in blue example light block.</summary>
    public static Block BlueLight { get; } = new LightBlock(0, 0, 15);

    /// <summary>The built-in white example light block.</summary>
    public static Block WhiteLight { get; } = new LightBlock(15, 15, 15);

    /// <summary>The built-in cyan example light block.</summary>
    public static Block CyanLight { get; } = new LightBlock(0, 15, 15);

    /// <summary>The built-in magenta example light block.</summary>
    public static Block MagentaLight { get; } = new LightBlock(15, 0, 15);

    /// <summary>The built-in yellow example light block.</summary>
    public static Block YellowLight { get; } = new LightBlock(15, 15, 0);

    /// <summary>The built-in light gray block.</summary>
    public static Block LightGray { get; } = new();

    /// <summary>
    /// Registers the built-in blocks in the specified registry.
    /// </summary>
    /// <param name="registry">The registry to populate.</param>
    internal static void Register(IWritableRegistry<Block> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "air"), Air);
        registry.Register(ResourceKey.Create("pangu", "stone"), Stone);
        registry.Register(ResourceKey.Create("pangu", "grass"), Grass);
        registry.Register(ResourceKey.Create("pangu", "dirt"), Dirt);
        registry.Register(ResourceKey.Create("pangu", "red_glass"), RedGlass);
        registry.Register(ResourceKey.Create("pangu", "green_glass"), GreenGlass);
        registry.Register(ResourceKey.Create("pangu", "blue_glass"), BlueGlass);
        registry.Register(ResourceKey.Create("pangu", "yellow_glass"), YellowGlass);
        registry.Register(ResourceKey.Create("pangu", "red_light"), RedLight);
        registry.Register(ResourceKey.Create("pangu", "green_light"), GreenLight);
        registry.Register(ResourceKey.Create("pangu", "blue_light"), BlueLight);
        registry.Register(ResourceKey.Create("pangu", "white_light"), WhiteLight);
        registry.Register(ResourceKey.Create("pangu", "cyan_light"), CyanLight);
        registry.Register(ResourceKey.Create("pangu", "magenta_light"), MagentaLight);
        registry.Register(ResourceKey.Create("pangu", "yellow_light"), YellowLight);
        registry.Register(ResourceKey.Create("pangu", "light_gray"), LightGray);
    }
}
