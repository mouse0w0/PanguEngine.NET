namespace PanguEngine.World.Blocks;

/// <summary>Defines glass whose faces occlude only matching glass blocks.</summary>
public sealed class GlassBlock : Block
{
    /// <inheritdoc />
    public override BlockLightProperties GetLightProperties(BlockState state) => BlockLightProperties.Transparent;

    /// <inheritdoc />
    public override bool CanOccludeFace(BlockState state, BlockState neighbor, Direction direction) =>
        ReferenceEquals(state.Block, neighbor.Block);
}