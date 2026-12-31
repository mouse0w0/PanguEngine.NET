namespace PanguEngine.Graphics;

/// <summary>Describes the capabilities of a texture format on a graphics device.</summary>
/// <param name="SupportedUsages">
/// Individually supported usages. Depth formats require <see cref="TextureUsage.DepthStencilAttachment"/>.
/// </param>
/// <param name="Features">Supported operations, subject to the texture's actual usage and dimensions.</param>
public readonly record struct TextureFormatSupport(
    TextureUsage SupportedUsages,
    TextureFormatFeatures Features);