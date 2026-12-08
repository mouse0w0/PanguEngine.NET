namespace PanguEngine.World.Interaction;

/// <summary>Describes the outcome of an interaction.</summary>
public enum InteractionStatus
{
    /// <summary>The requested action succeeded.</summary>
    Success,

    /// <summary>No eligible target was hit.</summary>
    NoHit,

    /// <summary>The target position is occupied.</summary>
    Occupied,

    /// <summary>The selected target has no corresponding item.</summary>
    NoItem,

    /// <summary>The item did not perform an action.</summary>
    NoEffect
}