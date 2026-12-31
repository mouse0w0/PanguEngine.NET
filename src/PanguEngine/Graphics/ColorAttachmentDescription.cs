using System.Diagnostics.CodeAnalysis;

namespace PanguEngine.Graphics;

/// <summary>
/// Describes a color attachment used by a rendering operation.
/// </summary>
public readonly record struct ColorAttachmentDescription
{
    public ColorAttachmentDescription()
    {
    }

    /// <summary>
    /// Creates a color attachment description.
    /// </summary>
    /// <param name="attachment">The color attachment texture view.</param>
    /// <param name="clearColor">The clear value matching the attachment's numeric type.</param>
    [SetsRequiredMembers]
    public ColorAttachmentDescription(TextureView attachment, ColorClearValue clearColor)
    {
        Attachment = attachment;
        ClearColor = clearColor;
    }

    /// <summary>
    /// The color attachment texture view.
    /// </summary>
    public required TextureView Attachment { get; init; }

    /// <summary>
    /// The typed clear value used only when the load operation is <see cref="LoadOperation.Clear"/>.
    /// </summary>
    public required ColorClearValue ClearColor { get; init; }

    /// <summary>
    /// The color attachment load operation.
    /// </summary>
    public LoadOperation LoadOperation { get; init; } = LoadOperation.Clear;

    /// <summary>
    /// The color attachment store operation.
    /// </summary>
    public StoreOperation StoreOperation { get; init; } = StoreOperation.Store;
}