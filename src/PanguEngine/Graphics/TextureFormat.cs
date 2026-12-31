namespace PanguEngine.Graphics;

/// <summary>
/// Pixel formats supported by texture resources.
/// </summary>
public enum TextureFormat
{
    /// <summary>No texture format is specified.</summary>
    Undefined,

    /// <summary>One 8-bit unsigned normalized channel.</summary>
    R8Unorm,

    /// <summary>One 8-bit signed normalized channel.</summary>
    R8Snorm,

    /// <summary>One 8-bit unsigned integer channel.</summary>
    R8UInt,

    /// <summary>One 8-bit signed integer channel.</summary>
    R8Int,

    /// <summary>Two 8-bit unsigned normalized channels.</summary>
    R8G8Unorm,

    /// <summary>Two 8-bit signed normalized channels.</summary>
    R8G8Snorm,

    /// <summary>Two 8-bit unsigned integer channels.</summary>
    R8G8UInt,

    /// <summary>Two 8-bit signed integer channels.</summary>
    R8G8Int,

    /// <summary>Four 8-bit unsigned normalized channels in RGBA order.</summary>
    R8G8B8A8Unorm,

    /// <summary>Four 8-bit signed normalized channels in RGBA order.</summary>
    R8G8B8A8Snorm,

    /// <summary>Four 8-bit unsigned integer channels in RGBA order.</summary>
    R8G8B8A8UInt,

    /// <summary>Four 8-bit signed integer channels in RGBA order.</summary>
    R8G8B8A8Int,

    /// <summary>8-bit sRGB color and linear alpha in RGBA order.</summary>
    R8G8B8A8Srgb,

    /// <summary>Four 8-bit unsigned normalized channels in BGRA order.</summary>
    B8G8R8A8Unorm,

    /// <summary>8-bit sRGB color and linear alpha in BGRA order.</summary>
    B8G8R8A8Srgb,

    /// <summary>One 16-bit unsigned normalized channel.</summary>
    R16Unorm,

    /// <summary>One 16-bit signed normalized channel.</summary>
    R16Snorm,

    /// <summary>One 16-bit unsigned integer channel.</summary>
    R16UInt,

    /// <summary>One 16-bit signed integer channel.</summary>
    R16Int,

    /// <summary>One 16-bit floating-point channel.</summary>
    R16Float,

    /// <summary>Two 16-bit unsigned normalized channels.</summary>
    R16G16Unorm,

    /// <summary>Two 16-bit signed normalized channels.</summary>
    R16G16Snorm,

    /// <summary>Two 16-bit unsigned integer channels.</summary>
    R16G16UInt,

    /// <summary>Two 16-bit signed integer channels.</summary>
    R16G16Int,

    /// <summary>Two 16-bit floating-point channels.</summary>
    R16G16Float,

    /// <summary>Four 16-bit unsigned normalized channels in RGBA order.</summary>
    R16G16B16A16Unorm,

    /// <summary>Four 16-bit signed normalized channels in RGBA order.</summary>
    R16G16B16A16Snorm,

    /// <summary>Four 16-bit unsigned integer channels in RGBA order.</summary>
    R16G16B16A16UInt,

    /// <summary>Four 16-bit signed integer channels in RGBA order.</summary>
    R16G16B16A16Int,

    /// <summary>Four 16-bit floating-point channels in RGBA order.</summary>
    R16G16B16A16Float,

    /// <summary>One 32-bit unsigned integer channel.</summary>
    R32UInt,

    /// <summary>One 32-bit signed integer channel.</summary>
    R32Int,

    /// <summary>One 32-bit floating-point channel.</summary>
    R32Float,

    /// <summary>Two 32-bit unsigned integer channels.</summary>
    R32G32UInt,

    /// <summary>Two 32-bit signed integer channels.</summary>
    R32G32Int,

    /// <summary>Two 32-bit floating-point channels.</summary>
    R32G32Float,

    /// <summary>Four 32-bit unsigned integer channels in RGBA order.</summary>
    R32G32B32A32UInt,

    /// <summary>Four 32-bit signed integer channels in RGBA order.</summary>
    R32G32B32A32Int,

    /// <summary>Four 32-bit floating-point channels in RGBA order.</summary>
    R32G32B32A32Float,

    /// <summary>One 16-bit unsigned normalized depth component.</summary>
    Depth16Unorm,

    /// <summary>One 32-bit floating-point depth component.</summary>
    Depth32Float,

    /// <summary>24-bit unsigned normalized depth and 8-bit stencil.</summary>
    Depth24UnormStencil8,

    /// <summary>32-bit floating-point depth and 8-bit stencil.</summary>
    Depth32FloatStencil8
}