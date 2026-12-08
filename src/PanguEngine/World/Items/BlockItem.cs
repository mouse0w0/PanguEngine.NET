using PanguEngine.Audio;
using PanguEngine.World.Blocks;
using PanguEngine.World.Interaction;

namespace PanguEngine.World.Items;

/// <summary>Defines an item that places the default state of its associated block.</summary>
/// <param name="block">The block associated with this item.</param>
public sealed class BlockItem(Block block) : Item
{
    /// <summary>The block placed and displayed by this item.</summary>
    public Block Block { get; } = block;

    /// <inheritdoc/>
    public override InteractionResult Use(ItemUseContext context)
    {
        if (context.Hit is not { } hit)
            return new(InteractionStatus.NoHit);

        var position = hit.BlockPosition.Offset(hit.Face);
        if (!context.World.GetBlock(position).IsAir)
            return new(InteractionStatus.Occupied, position);

        context.World.SetBlock(position, Block.DefaultState);
        context.World.PlaySoundAt(BuiltinSoundEvents.BlockPlace,
            new(position.X + 0.5, position.Y + 0.5, position.Z + 0.5));
        return new(InteractionStatus.Success, position);
    }
}