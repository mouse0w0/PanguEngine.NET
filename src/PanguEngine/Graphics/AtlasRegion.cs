namespace PanguEngine.Graphics;

/// <summary>Describes a region in atlas pixels.</summary>
/// <param name="X">The left pixel coordinate.</param>
/// <param name="Y">The top pixel coordinate.</param>
/// <param name="Width">The region width.</param>
/// <param name="Height">The region height.</param>
public readonly record struct AtlasRegion(
    uint X,
    uint Y,
    uint Width,
    uint Height);
