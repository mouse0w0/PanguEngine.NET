namespace PanguEngine.Graphics;

/// <summary>Provides borrowed texture regions for drawing.</summary>
/// <remarks>
/// Resolve on the render thread during draw preparation. The owner publishes the texture
/// binding before recording draws and retains the region until its GPU uses have finished.
/// </remarks>
public interface ITextureSource
{
    /// <summary>Resolves a region for the requested display size without transferring ownership.</summary>
    /// <param name="pixelWidth">The unclipped display width in physical pixels.</param>
    /// <param name="pixelHeight">The unclipped display height in physical pixels.</param>
    /// <returns>The current region, or null when no region is available.</returns>
    TextureBinding? Resolve(double pixelWidth, double pixelHeight);
}