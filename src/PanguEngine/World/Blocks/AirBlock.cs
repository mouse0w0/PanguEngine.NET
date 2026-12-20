using PanguEngine.World.Chunking;

namespace PanguEngine.World.Blocks;

/// <summary>
/// Defines the built-in air block type.
/// </summary>
public sealed class AirBlock : Block
{
    /// <inheritdoc/>
    public override bool IsAir => true;

    /// <inheritdoc />
    public override BlockLightProperties GetLightProperties(BlockState state) => BlockLightProperties.Transparent;

    /// <inheritdoc/>
    public override bool CanOccludeFace(BlockState state, BlockState neighbor, Direction direction) => false;

    /// <inheritdoc/>
    public override IBlockShape GetSelectionShape(
        BlockState state,
        IReadOnlyBlockAccessor blockAccessor,
        BlockPos position)
    {
        return BlockShape.Empty;
    }
}