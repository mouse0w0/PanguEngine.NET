namespace PanguEngine.Graphics;

/// <summary>Identifies operations supported by a texture format on a graphics device.</summary>
[Flags]
public enum TextureFormatFeatures
{
    /// <summary>No additional operations are supported.</summary>
    None = 0,

    /// <summary>Shaders can sample the texture with linear texel and mip filtering.</summary>
    LinearFiltering = 1 << 0,

    /// <summary>Color attachments support blending.</summary>
    Blending = 1 << 1,

    /// <summary>Mip levels can be generated using linear filtering independently of shader sampling.</summary>
    MipmapGeneration = 1 << 2
}