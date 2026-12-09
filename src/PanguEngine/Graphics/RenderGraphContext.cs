namespace PanguEngine.Graphics;

/// <summary>
/// Provides resources and dimensions for the currently executing pass.
/// The context must not be retained beyond execution. Resolved views are borrowed and may be replaced
/// by later executions. Cached views must be resolved and checked again before reuse.
/// </summary>
public sealed class RenderGraphContext
{
    internal RenderGraphContext()
    {
    }

    /// <summary>
    /// Gets the current graphics frame.
    /// </summary>
    public Frame Frame { get; internal set; } = null!;

    /// <summary>
    /// Gets the command list used by the graph.
    /// </summary>
    public CommandList CommandList => Frame.CommandList;

    /// <summary>
    /// Gets the width of the current pass attachments.
    /// </summary>
    public uint Width { get; internal set; }

    /// <summary>
    /// Gets the height of the current pass attachments.
    /// </summary>
    public uint Height { get; internal set; }

    /// <summary>
    /// Resolves a texture declared for this pass to its current frame view.
    /// </summary>
    /// <param name="texture">The graph's logical texture reference.</param>
    /// <returns>The view for the current execution.</returns>
    public TextureView GetTexture(RenderGraphTexture texture) => texture.GetView(Frame.FrameSlot);
}