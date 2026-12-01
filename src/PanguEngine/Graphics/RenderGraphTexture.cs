namespace PanguEngine.Graphics;

/// <summary>
/// Specifies a fixed texture size, or the execution target size when both dimensions are zero.
/// </summary>
/// <param name="Width">The fixed width in pixels.</param>
/// <param name="Height">The fixed height in pixels.</param>
public readonly record struct RenderGraphTextureSize(uint Width, uint Height)
{
    /// <summary>
    /// Gets the size of the current execution target.
    /// </summary>
    public static RenderGraphTextureSize Target => default;

    internal bool MatchesTarget => Width == 0 && Height == 0;
}

/// <summary>
/// Describes a graph-owned, single-layer two-dimensional texture.
/// </summary>
public readonly record struct RenderGraphTextureDescription
{
    /// <summary>
    /// Gets the texture format.
    /// </summary>
    public required TextureFormat Format { get; init; }

    /// <summary>
    /// Gets all capabilities required by the texture's declared uses.
    /// </summary>
    public required TextureUsage Usage { get; init; }

    /// <summary>
    /// Gets the fixed size, or the execution target size by default.
    /// </summary>
    public RenderGraphTextureSize Size { get; init; }
}

/// <summary>
/// Specifies the required use of a texture after graph execution.
/// </summary>
public enum RenderGraphOutputUsage
{
    /// <summary>
    /// Makes the texture available for shader sampling.
    /// </summary>
    Sampled,

    /// <summary>
    /// Prepares an imported window output for presentation.
    /// </summary>
    Present
}

/// <summary>
/// Identifies a texture declared by a render graph.
/// References must be used only with the graph that created them.
/// </summary>
public sealed class RenderGraphTexture
{
    internal RenderGraphTexture(int index, TextureFormat format,
        RenderGraphTextureDescription? description, uint frameSlotCount)
    {
        Index = index;
        Format = format;
        Description = description;
        var count = description.HasValue ? checked((int)frameSlotCount) : 0;
        Textures = new Texture?[count];
        Views = new TextureView?[count];
    }

    /// <summary>
    /// Gets the declared texture format.
    /// </summary>
    public TextureFormat Format { get; }

    internal int Index { get; }
    internal RenderGraphTextureDescription? Description { get; }
    internal Texture?[] Textures { get; }
    internal TextureView?[] Views { get; }
    internal TextureView? ImportedView { get; set; }
    internal RenderGraphOutputUsage? FinalUsage { get; set; }
    internal bool IsImported => !Description.HasValue;

    internal TextureView GetView(uint frameSlot) => IsImported
        ? ImportedView ?? throw new InvalidOperationException("The imported texture has not been bound.")
        : Views[frameSlot]!;
}