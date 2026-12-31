namespace PanguEngine.Graphics;

/// <summary>
/// Identifies the format of a vertex attribute.
/// </summary>
public enum VertexAttributeFormat
{
    /// <summary>One 32-bit floating-point component.</summary>
    Float32,

    /// <summary>Two 32-bit floating-point components.</summary>
    Float32x2,

    /// <summary>Three 32-bit floating-point components.</summary>
    Float32x3,

    /// <summary>Four 32-bit floating-point components.</summary>
    Float32x4,

    /// <summary>One 16-bit floating-point component.</summary>
    Float16,

    /// <summary>Two 16-bit floating-point components.</summary>
    Float16x2,

    /// <summary>Four 16-bit floating-point components.</summary>
    Float16x4,

    /// <summary>One 32-bit unsigned integer component.</summary>
    UInt32,

    /// <summary>Two 32-bit unsigned integer components.</summary>
    UInt32x2,

    /// <summary>Three 32-bit unsigned integer components.</summary>
    UInt32x3,

    /// <summary>Four 32-bit unsigned integer components.</summary>
    UInt32x4,

    /// <summary>One 32-bit signed integer component.</summary>
    Int32,

    /// <summary>Two 32-bit signed integer components.</summary>
    Int32x2,

    /// <summary>Three 32-bit signed integer components.</summary>
    Int32x3,

    /// <summary>Four 32-bit signed integer components.</summary>
    Int32x4,

    /// <summary>One 16-bit unsigned integer component.</summary>
    UInt16,

    /// <summary>Two 16-bit unsigned integer components.</summary>
    UInt16x2,

    /// <summary>Four 16-bit unsigned integer components.</summary>
    UInt16x4,

    /// <summary>One 16-bit signed integer component.</summary>
    Int16,

    /// <summary>Two 16-bit signed integer components.</summary>
    Int16x2,

    /// <summary>Four 16-bit signed integer components.</summary>
    Int16x4,

    /// <summary>One 16-bit unsigned normalized component.</summary>
    Unorm16,

    /// <summary>Two 16-bit unsigned normalized components.</summary>
    Unorm16x2,

    /// <summary>Four 16-bit unsigned normalized components.</summary>
    Unorm16x4,

    /// <summary>One 16-bit signed normalized component.</summary>
    Snorm16,

    /// <summary>Two 16-bit signed normalized components.</summary>
    Snorm16x2,

    /// <summary>Four 16-bit signed normalized components.</summary>
    Snorm16x4,

    /// <summary>One 8-bit unsigned integer component.</summary>
    UInt8,

    /// <summary>Two 8-bit unsigned integer components.</summary>
    UInt8x2,

    /// <summary>Four 8-bit unsigned integer components.</summary>
    UInt8x4,

    /// <summary>One 8-bit signed integer component.</summary>
    Int8,

    /// <summary>Two 8-bit signed integer components.</summary>
    Int8x2,

    /// <summary>Four 8-bit signed integer components.</summary>
    Int8x4,

    /// <summary>One 8-bit unsigned normalized component.</summary>
    Unorm8,

    /// <summary>Two 8-bit unsigned normalized components.</summary>
    Unorm8x2,

    /// <summary>Four 8-bit unsigned normalized components.</summary>
    Unorm8x4,

    /// <summary>One 8-bit signed normalized component.</summary>
    Snorm8,

    /// <summary>Two 8-bit signed normalized components.</summary>
    Snorm8x2,

    /// <summary>Four 8-bit signed normalized components.</summary>
    Snorm8x4
}