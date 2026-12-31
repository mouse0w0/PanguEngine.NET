namespace PanguEngine.Graphics;

[Flags]
internal enum TextureAspect : byte
{
    None = 0,
    Color = 1,
    Depth = 2,
    Stencil = 4
}

internal enum TextureValueType : byte
{
    Float,
    Int,
    UInt
}

/// <summary>Describes texture aspects, shader value type and the layout of uncompressed color channels.</summary>
internal readonly record struct TextureFormatInfo(
    TextureAspect Aspects,
    TextureValueType ValueType = TextureValueType.Float,
    byte ChannelCount = 0,
    byte ChannelBits = 0)
{
    internal bool HasDepth => (Aspects & TextureAspect.Depth) != 0;
    internal bool HasStencil => (Aspects & TextureAspect.Stencil) != 0;
    internal uint BytesPerPixel => (uint)ChannelCount * ChannelBits / 8;

    internal ulong GetUploadSize(in TextureUploadRegion region) =>
        checked((ulong)region.Width * region.Height * region.Depth * region.LayerCount * BytesPerPixel);

    internal static TextureFormatInfo Get(TextureFormat format) => format switch
    {
        TextureFormat.Undefined => default,
        TextureFormat.R8Unorm or TextureFormat.R8Snorm => new(TextureAspect.Color, TextureValueType.Float, 1, 8),
        TextureFormat.R8UInt => new(TextureAspect.Color, TextureValueType.UInt, 1, 8),
        TextureFormat.R8Int => new(TextureAspect.Color, TextureValueType.Int, 1, 8),
        TextureFormat.R8G8Unorm or TextureFormat.R8G8Snorm => new(TextureAspect.Color, TextureValueType.Float, 2, 8),
        TextureFormat.R8G8UInt => new(TextureAspect.Color, TextureValueType.UInt, 2, 8),
        TextureFormat.R8G8Int => new(TextureAspect.Color, TextureValueType.Int, 2, 8),
        TextureFormat.R8G8B8A8Unorm or TextureFormat.R8G8B8A8Snorm or TextureFormat.R8G8B8A8Srgb or
            TextureFormat.B8G8R8A8Unorm
            or TextureFormat.B8G8R8A8Srgb => new(TextureAspect.Color, TextureValueType.Float, 4, 8),
        TextureFormat.R8G8B8A8UInt => new(TextureAspect.Color, TextureValueType.UInt, 4, 8),
        TextureFormat.R8G8B8A8Int => new(TextureAspect.Color, TextureValueType.Int, 4, 8),

        TextureFormat.R16Unorm or TextureFormat.R16Snorm or TextureFormat.R16Float
            => new(TextureAspect.Color, TextureValueType.Float, 1, 16),
        TextureFormat.R16UInt => new(TextureAspect.Color, TextureValueType.UInt, 1, 16),
        TextureFormat.R16Int => new(TextureAspect.Color, TextureValueType.Int, 1, 16),
        TextureFormat.R16G16Unorm or TextureFormat.R16G16Snorm or TextureFormat.R16G16Float
            => new(TextureAspect.Color, TextureValueType.Float, 2, 16),
        TextureFormat.R16G16UInt => new(TextureAspect.Color, TextureValueType.UInt, 2, 16),
        TextureFormat.R16G16Int => new(TextureAspect.Color, TextureValueType.Int, 2, 16),
        TextureFormat.R16G16B16A16Unorm or TextureFormat.R16G16B16A16Snorm or TextureFormat.R16G16B16A16Float
            => new(TextureAspect.Color, TextureValueType.Float, 4, 16),
        TextureFormat.R16G16B16A16UInt => new(TextureAspect.Color, TextureValueType.UInt, 4, 16),
        TextureFormat.R16G16B16A16Int => new(TextureAspect.Color, TextureValueType.Int, 4, 16),

        TextureFormat.R32UInt => new(TextureAspect.Color, TextureValueType.UInt, 1, 32),
        TextureFormat.R32Int => new(TextureAspect.Color, TextureValueType.Int, 1, 32),
        TextureFormat.R32Float => new(TextureAspect.Color, TextureValueType.Float, 1, 32),
        TextureFormat.R32G32UInt => new(TextureAspect.Color, TextureValueType.UInt, 2, 32),
        TextureFormat.R32G32Int => new(TextureAspect.Color, TextureValueType.Int, 2, 32),
        TextureFormat.R32G32Float => new(TextureAspect.Color, TextureValueType.Float, 2, 32),
        TextureFormat.R32G32B32A32UInt => new(TextureAspect.Color, TextureValueType.UInt, 4, 32),
        TextureFormat.R32G32B32A32Int => new(TextureAspect.Color, TextureValueType.Int, 4, 32),
        TextureFormat.R32G32B32A32Float => new(TextureAspect.Color, TextureValueType.Float, 4, 32),

        TextureFormat.Depth16Unorm or TextureFormat.Depth32Float => new(TextureAspect.Depth),
        TextureFormat.Depth24UnormStencil8 or TextureFormat.Depth32FloatStencil8
            => new(TextureAspect.Depth | TextureAspect.Stencil),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported texture format.")
    };
}