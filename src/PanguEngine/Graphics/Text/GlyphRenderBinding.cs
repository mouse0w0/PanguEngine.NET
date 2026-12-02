namespace PanguEngine.Graphics.Text;

/// <summary>Describes a glyph resource resolved for the current draw preparation.</summary>
/// <param name="TextureIndex">The sampled-image table index.</param>
/// <param name="PageWidth">The texture width in pixels.</param>
/// <param name="PageHeight">The texture height in pixels.</param>
/// <param name="Region">The glyph region in the texture.</param>
/// <param name="Left">The horizontal bearing from the glyph origin.</param>
/// <param name="Top">The vertical bearing above the glyph baseline.</param>
public readonly record struct GlyphRenderBinding(
    uint TextureIndex,
    uint PageWidth,
    uint PageHeight,
    GlyphAtlasRegion Region,
    int Left,
    int Top);