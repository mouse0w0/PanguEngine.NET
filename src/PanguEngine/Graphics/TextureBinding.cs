namespace PanguEngine.Graphics;

/// <summary>Describes a texture region resolved for the current draw preparation.</summary>
/// <param name="TextureIndex">The sampled-image table index.</param>
/// <param name="TextureWidth">The texture width in pixels.</param>
/// <param name="TextureHeight">The texture height in pixels.</param>
/// <param name="Region">The source region in the texture.</param>
public readonly record struct TextureBinding(
    uint TextureIndex,
    uint TextureWidth,
    uint TextureHeight,
    AtlasRegion Region);