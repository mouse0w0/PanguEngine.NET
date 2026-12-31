namespace PanguEngine.Graphics;

/// <summary>Identifies the category of texture values a sampler can read.</summary>
public enum SamplerValueType
{
    /// <summary>Floating-point, normalized, sRGB and depth values.</summary>
    Float,

    /// <summary>Signed and unsigned integer values, using nearest filtering without anisotropy.</summary>
    Integer
}