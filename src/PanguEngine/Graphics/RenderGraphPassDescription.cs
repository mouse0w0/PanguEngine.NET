namespace PanguEngine.Graphics;

/// <summary>
/// Describes a color attachment of a render graph pass.
/// </summary>
/// <param name="Texture">The logical attachment texture.</param>
public readonly record struct RenderGraphColorAttachment(RenderGraphTexture Texture)
{
    /// <summary>
    /// Gets the color used when clearing the attachment.
    /// </summary>
    public ClearColor ClearColor { get; init; } = new(0, 0, 0, 1);

    /// <summary>
    /// Gets how existing attachment contents are treated.
    /// </summary>
    public LoadOperation LoadOperation { get; init; } = LoadOperation.Clear;

    /// <summary>
    /// Gets whether the pass output is preserved.
    /// </summary>
    public StoreOperation StoreOperation { get; init; } = StoreOperation.Store;
}

/// <summary>
/// Describes a depth/stencil attachment of a render graph pass.
/// </summary>
/// <param name="Texture">The logical attachment texture.</param>
public readonly record struct RenderGraphDepthStencilAttachment(RenderGraphTexture Texture)
{
    /// <summary>
    /// Gets the depth clear value.
    /// </summary>
    public float DepthClearValue { get; init; } = 1;

    /// <summary>
    /// Gets the stencil clear value.
    /// </summary>
    public uint StencilClearValue { get; init; }

    /// <summary>
    /// Gets the depth load operation.
    /// </summary>
    public LoadOperation DepthLoadOperation { get; init; } = LoadOperation.Clear;

    /// <summary>
    /// Gets the depth store operation.
    /// </summary>
    public StoreOperation DepthStoreOperation { get; init; } = StoreOperation.Store;

    /// <summary>
    /// Gets the stencil load operation.
    /// </summary>
    public LoadOperation StencilLoadOperation { get; init; } = LoadOperation.Clear;

    /// <summary>
    /// Gets the stencil store operation.
    /// </summary>
    public StoreOperation StencilStoreOperation { get; init; } = StoreOperation.Store;

    /// <summary>
    /// Gets whether the attachment is read-only. Existing aspects must be loaded and pipelines must not write them.
    /// </summary>
    public bool ReadOnly { get; init; }
}

/// <summary>
/// Describes the texture uses of a raster pass.
/// Supplied collections must remain unchanged after registration.
/// </summary>
public readonly record struct RenderGraphPassDescription
{
    /// <summary>
    /// Initializes an empty pass description.
    /// </summary>
    public RenderGraphPassDescription()
    {
    }

    /// <summary>
    /// Gets the pass name used in diagnostics.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the textures sampled by the pass.
    /// </summary>
    public IReadOnlyList<RenderGraphTexture> SampledTextures { get; init; } = [];

    /// <summary>
    /// Gets the ordered color attachments.
    /// </summary>
    public IReadOnlyList<RenderGraphColorAttachment> ColorAttachments { get; init; } = [];

    /// <summary>
    /// Gets the optional depth/stencil attachment.
    /// </summary>
    public RenderGraphDepthStencilAttachment? DepthStencilAttachment { get; init; }
}