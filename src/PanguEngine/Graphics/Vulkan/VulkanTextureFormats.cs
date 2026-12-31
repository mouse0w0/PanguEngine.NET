using Silk.NET.Vulkan;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>Resolves device format capabilities and the limits of specific optimal-tiling images.</summary>
internal static unsafe class VulkanTextureFormats
{
    internal static TextureFormatSupport QuerySupport(PhysicalDevice device, TextureFormat format)
    {
        if (format == TextureFormat.Undefined)
            return default;

        FormatProperties2 properties = new() { SType = StructureType.FormatProperties2 };
        VulkanContext.Vk.GetPhysicalDeviceFormatProperties2(device, VulkanMapping.ToVulkanFormat(format), &properties);
        return GetSupport(format, properties.FormatProperties.OptimalTilingFeatures);
    }

    internal static TextureFormatSupport GetSupport(TextureFormat format, FormatFeatureFlags vkFeatures)
    {
        var info = TextureFormatInfo.Get(format);
        var usages = TextureUsage.None;
        if (info.HasDepth)
        {
            if ((vkFeatures & FormatFeatureFlags.DepthStencilAttachmentBit) == 0)
                return default;
            usages |= TextureUsage.DepthStencilAttachment;
        }
        else if ((vkFeatures & FormatFeatureFlags.ColorAttachmentBit) != 0)
            usages |= TextureUsage.ColorAttachment;

        if (!info.HasStencil && (vkFeatures & FormatFeatureFlags.SampledImageBit) != 0)
            usages |= TextureUsage.Sampled;
        if ((vkFeatures & FormatFeatureFlags.TransferSrcBit) != 0)
            usages |= TextureUsage.TransferSource;
        if ((vkFeatures & FormatFeatureFlags.TransferDstBit) != 0)
            usages |= TextureUsage.TransferDestination;

        var features = TextureFormatFeatures.None;
        var isFloat = info.ValueType == TextureValueType.Float;
        var linearFilter = isFloat && (vkFeatures & FormatFeatureFlags.SampledImageFilterLinearBit) != 0;
        if (linearFilter && (usages & TextureUsage.Sampled) != 0)
            features |= TextureFormatFeatures.LinearFiltering;
        if (isFloat && (usages & TextureUsage.ColorAttachment) != 0 &&
            (vkFeatures & FormatFeatureFlags.ColorAttachmentBlendBit) != 0)
            features |= TextureFormatFeatures.Blending;

        const FormatFeatureFlags blit = FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit |
                                        FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.TransferDstBit;
        if (linearFilter && !info.HasDepth && (vkFeatures & blit) == blit)
            features |= TextureFormatFeatures.MipmapGeneration;
        return new TextureFormatSupport(usages, features);
    }

    internal static void ValidateColorAttachment(TextureFormat format, TextureFormatSupport support, bool blend)
    {
        if ((support.SupportedUsages & TextureUsage.ColorAttachment) == 0)
            throw new InvalidOperationException($"Texture format '{format}' does not support color attachments.");
        if (blend && (support.Features & TextureFormatFeatures.Blending) == 0)
            throw new InvalidOperationException($"Texture format '{format}' does not support color blending.");
    }

    internal static void ValidateImage(in ImageCreateInfo image)
    {
        PhysicalDeviceImageFormatInfo2 info = new()
        {
            SType = StructureType.PhysicalDeviceImageFormatInfo2,
            Format = image.Format,
            Type = image.ImageType,
            Tiling = image.Tiling,
            Usage = image.Usage,
            Flags = image.Flags
        };
        ImageFormatProperties2 properties = new() { SType = StructureType.ImageFormatProperties2 };
        var result = VulkanContext.Vk.GetPhysicalDeviceImageFormatProperties2(
            VulkanContext.PhysicalDevice, &info, &properties);
        if (result != Result.Success)
            throw new InvalidOperationException(
                $"Failed to query '{image.Format}' support for {image.ImageType}, {image.Usage}, {image.Flags}: {result}.");

        var limits = properties.ImageFormatProperties;
        if (image.Extent.Width > limits.MaxExtent.Width || image.Extent.Height > limits.MaxExtent.Height ||
            image.Extent.Depth > limits.MaxExtent.Depth)
            throw new ArgumentOutOfRangeException(nameof(image),
                $"Image extent exceeds the limits for '{image.Format}'.");
        if (image.MipLevels > limits.MaxMipLevels)
            throw new ArgumentOutOfRangeException(nameof(image),
                $"Mip level count exceeds the limit for '{image.Format}'.");
        if (image.ArrayLayers > limits.MaxArrayLayers)
            throw new ArgumentOutOfRangeException(nameof(image),
                $"Array layer count exceeds the limit for '{image.Format}'.");
    }
}