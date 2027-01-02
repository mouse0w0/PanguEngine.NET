namespace PanguEngine.Graphics;

/// <summary>
/// Base class for graphics backend implementations.
/// </summary>
public abstract class GraphicsBackend
{
    /// <summary>
    /// Gets the graphics device created by the backend.
    /// </summary>
    public abstract GraphicsDevice Device { get; }

    /// <summary>
    /// Gets whether the backend has been destroyed.
    /// </summary>
    public abstract bool IsDestroyed { get; }

    /// <summary>Advances pending graphics uploads on the render thread.</summary>
    internal abstract void PumpUploads();

    /// <summary>Releases resources that the GPU no longer uses.</summary>
    internal abstract void CollectDeferredReleases();

    /// <summary>
    /// Destroys the graphics backend after all window presenters have been released.
    /// </summary>
    internal abstract void Destroy();
}