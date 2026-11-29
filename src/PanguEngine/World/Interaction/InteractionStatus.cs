namespace PanguEngine.World.Interaction;

/// <summary>Describes the outcome of a block interaction.</summary>
internal enum InteractionStatus
{
    Success,
    NoHit,
    Occupied
}