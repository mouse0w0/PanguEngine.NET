using PanguEngine.World.Chunking;

namespace PanguEngine.World.Interaction;

/// <summary>Describes the outcome of one requested interaction.</summary>
/// <param name="Status">The outcome of the action.</param>
/// <param name="Position">The affected or targeted position, or null when none applies.</param>
public readonly record struct InteractionResult(
    InteractionStatus Status,
    BlockPos? Position = null)
{
    /// <summary>Whether the requested action succeeded.</summary>
    public bool IsSuccess => Status == InteractionStatus.Success;
}