namespace PanguEngine.World.Interaction;

/// <summary>Identifies the interaction requested by a player.</summary>
internal enum InteractionAction
{
    /// <summary>Attacks the selected target.</summary>
    Attack,

    /// <summary>Uses the held item on a target or in air.</summary>
    Use,

    /// <summary>Selects the item corresponding to the target.</summary>
    Pick
}