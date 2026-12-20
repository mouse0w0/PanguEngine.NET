namespace PanguEngine.World.Blocks;

/// <summary>Defines an opaque block that emits a fixed RGB light.</summary>
public sealed class LightBlock(byte red, byte green, byte blue) : Block
{
    private readonly BlockLightProperties _lightProperties =
        new(false, false, red, green, blue);

    /// <inheritdoc />
    public override BlockLightProperties GetLightProperties(BlockState state) => _lightProperties;
}