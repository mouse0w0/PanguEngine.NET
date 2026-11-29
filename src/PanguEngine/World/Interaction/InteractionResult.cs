using PanguEngine.World.Chunking;

namespace PanguEngine.World.Interaction;

/// <summary>Describes the outcome of one requested block operation.</summary>
/// <param name="Operation">The requested operation.</param>
/// <param name="Status">The outcome of the operation.</param>
/// <param name="Position">The affected or occupied position, or the default position when no block was hit.</param>
internal readonly record struct InteractionResult(
    BlockOperation Operation,
    InteractionStatus Status,
    BlockPos Position)
{
    /// <summary>Whether the requested operation changed a block.</summary>
    internal bool IsSuccess => Status == InteractionStatus.Success;
}