using PanguEngine.Graphics;
using PanguEngine.Graphics.Vulkan;
using FormatFeatureFlags = Silk.NET.Vulkan.FormatFeatureFlags;

namespace PanguEngine.Tests.Graphics.Vulkan;

public sealed class VulkanAttachmentValidationTests
{
    [Fact]
    public void VertexOnlyPipelineRequiresDepthWithoutColorOutputs()
    {
        VulkanGraphicsDevice.ValidatePipelineStages(ShaderStageFlags.Vertex, 0, TextureFormat.Depth32Float);

        Assert.Throws<ArgumentException>(() => VulkanGraphicsDevice.ValidatePipelineStages(
            ShaderStageFlags.Vertex, 1, TextureFormat.Depth32Float));
        Assert.Throws<InvalidOperationException>(() => VulkanGraphicsDevice.ValidatePipelineStages(
            ShaderStageFlags.Vertex, 0, TextureFormat.Undefined));
    }

    [Theory]
    [InlineData(TextureUsage.ColorAttachment)]
    [InlineData(TextureUsage.DepthStencilAttachment)]
    public void AttachmentSizeUsesFramebufferLimits(TextureUsage usage)
    {
        var description = new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = usage == TextureUsage.ColorAttachment
                ? TextureFormat.R8G8B8A8Srgb
                : TextureFormat.Depth24UnormStencil8,
            Width = 8192, Height = 8192, Depth = 1, MipLevels = 1, ArrayLayers = 1, Usage = usage
        };
        VulkanGraphicsDevice.ValidateAttachmentExtent(description, 8192, 8192);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VulkanGraphicsDevice.ValidateAttachmentExtent(description with { Width = 16384 }, 8192, 8192));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VulkanGraphicsDevice.ValidateAttachmentExtent(description with { Height = 16384 }, 8192, 8192));
    }

    [Fact]
    public void BlendingIsValidatedForEachColorTarget()
    {
        const FormatFeatureFlags features = FormatFeatureFlags.SampledImageBit |
                                            FormatFeatureFlags.SampledImageFilterLinearBit |
                                            FormatFeatureFlags.ColorAttachmentBit |
                                            FormatFeatureFlags.ColorAttachmentBlendBit;
        var color = VulkanTextureFormats.GetSupport(TextureFormat.R8G8B8A8Srgb, features);
        var ids = VulkanTextureFormats.GetSupport(TextureFormat.R32UInt, features);
        var unblendable = VulkanTextureFormats.GetSupport(TextureFormat.R32Float,
            features & ~FormatFeatureFlags.ColorAttachmentBlendBit);

        Assert.Equal(TextureFormatFeatures.LinearFiltering | TextureFormatFeatures.Blending, color.Features);
        VulkanTextureFormats.ValidateColorAttachment(TextureFormat.R8G8B8A8Srgb, color, true);
        VulkanTextureFormats.ValidateColorAttachment(TextureFormat.R32UInt, ids, false);
        Assert.Throws<InvalidOperationException>(() =>
            VulkanTextureFormats.ValidateColorAttachment(TextureFormat.R32UInt, ids, true));
        Assert.Throws<InvalidOperationException>(() =>
            VulkanTextureFormats.ValidateColorAttachment(TextureFormat.R32Float, unblendable, true));
        Assert.Throws<InvalidOperationException>(() =>
            VulkanTextureFormats.ValidateColorAttachment(TextureFormat.R32Float, default, false));
    }

    [Fact]
    public void DepthSamplingRequiresASupportedPureDepthView()
    {
        const FormatFeatureFlags features = FormatFeatureFlags.DepthStencilAttachmentBit |
                                            FormatFeatureFlags.SampledImageBit |
                                            FormatFeatureFlags.SampledImageFilterLinearBit;
        var depth = VulkanTextureFormats.GetSupport(TextureFormat.Depth16Unorm, features);
        var combined = VulkanTextureFormats.GetSupport(TextureFormat.Depth32FloatStencil8, features);

        Assert.Equal(TextureUsage.DepthStencilAttachment | TextureUsage.Sampled, depth.SupportedUsages);
        Assert.Equal(TextureFormatFeatures.LinearFiltering, depth.Features);
        Assert.Equal(TextureUsage.DepthStencilAttachment, combined.SupportedUsages);
        Assert.Equal(TextureFormatFeatures.None, combined.Features);
        Assert.Equal(default(TextureFormatSupport), VulkanTextureFormats.GetSupport(TextureFormat.Depth16Unorm,
            FormatFeatureFlags.SampledImageBit));
    }

    [Fact]
    public void SampledTextureIsNotLimitedByFramebufferSize()
    {
        var description = new TextureDescription
        {
            Dimension = TextureDimension.Type2D, Format = TextureFormat.R8G8B8A8Srgb,
            Width = 16384, Height = 16384, Depth = 1, MipLevels = 1, ArrayLayers = 1, Usage = TextureUsage.Sampled
        };

        VulkanGraphicsDevice.ValidateAttachmentExtent(description, 8192, 8192);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(2f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void DepthClearRejectsValuesOutsideNormalizedRange(float depth)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VulkanCommandList.ValidateDepthClearValue(depth));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void DepthClearAcceptsRangeBoundaries(float depth)
    {
        VulkanCommandList.ValidateDepthClearValue(depth);
    }
}