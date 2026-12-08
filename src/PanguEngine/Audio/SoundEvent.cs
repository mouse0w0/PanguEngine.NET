namespace PanguEngine.Audio;

/// <summary>
/// Identifies a registered sound event and its playback policy.
/// </summary>
public sealed class SoundEvent
{
    /// <summary>
    /// Creates a sound event definition.
    /// </summary>
    /// <param name="category">The category used for volume control.</param>
    /// <param name="broadcastDistance">The maximum distance for server world sound broadcasts.</param>
    /// <param name="referenceDistance">The positive distance at which spatial attenuation begins.</param>
    /// <param name="maxDistance">The positive distance beyond which spatial attenuation is clamped.</param>
    /// <param name="rolloffFactor">The non-negative spatial attenuation rate.</param>
    public SoundEvent(
        SoundCategory category,
        float broadcastDistance = 16,
        float referenceDistance = 1,
        float maxDistance = 16,
        float rolloffFactor = 1)
    {
        ArgumentNullException.ThrowIfNull(category);
        if (!float.IsFinite(broadcastDistance) || broadcastDistance < 0)
            throw new ArgumentOutOfRangeException(nameof(broadcastDistance), broadcastDistance,
                "Broadcast distance must be finite and non-negative.");
        if (!float.IsFinite(referenceDistance) || referenceDistance <= 0)
            throw new ArgumentOutOfRangeException(nameof(referenceDistance), referenceDistance,
                "Reference distance must be finite and positive.");
        if (!float.IsFinite(maxDistance) || maxDistance <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDistance), maxDistance,
                "Maximum distance must be finite and positive.");
        ArgumentOutOfRangeException.ThrowIfGreaterThan(referenceDistance, maxDistance);
        if (!float.IsFinite(rolloffFactor) || rolloffFactor < 0)
            throw new ArgumentOutOfRangeException(nameof(rolloffFactor), rolloffFactor,
                "Rolloff factor must be finite and non-negative.");

        Category = category;
        BroadcastDistance = broadcastDistance;
        ReferenceDistance = referenceDistance;
        MaxDistance = maxDistance;
        RolloffFactor = rolloffFactor;
    }

    /// <summary>The category used for volume control.</summary>
    public SoundCategory Category { get; }

    /// <summary>The maximum distance for server world sound broadcasts, independent of playback volume.</summary>
    public float BroadcastDistance { get; }

    /// <summary>The positive distance at which spatial attenuation begins.</summary>
    public float ReferenceDistance { get; }

    /// <summary>The positive distance beyond which spatial attenuation is clamped.</summary>
    public float MaxDistance { get; }

    /// <summary>The non-negative spatial attenuation rate.</summary>
    public float RolloffFactor { get; }
}
