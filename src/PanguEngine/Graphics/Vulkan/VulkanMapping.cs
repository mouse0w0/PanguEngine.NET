using Silk.NET.Vulkan;
using VKShaderStageFlags = Silk.NET.Vulkan.ShaderStageFlags;
using VkFrontFace = Silk.NET.Vulkan.FrontFace;
using VkPrimitiveTopology = Silk.NET.Vulkan.PrimitiveTopology;
using VkVertexInputRate = Silk.NET.Vulkan.VertexInputRate;
using VkDescriptorType = Silk.NET.Vulkan.DescriptorType;

namespace PanguEngine.Graphics.Vulkan;

internal static class VulkanMapping
{
    internal static Format ToVulkanFormat(TextureFormat format)
    {
        return format switch
        {
            TextureFormat.Undefined => Format.Undefined,
            TextureFormat.R8G8B8A8Unorm => Format.R8G8B8A8Unorm,
            TextureFormat.R8G8B8A8Srgb => Format.R8G8B8A8Srgb,
            TextureFormat.B8G8R8A8Unorm => Format.B8G8R8A8Unorm,
            TextureFormat.B8G8R8A8Srgb => Format.B8G8R8A8Srgb,
            TextureFormat.R8Unorm => Format.R8Unorm,
            TextureFormat.R16Float => Format.R16Sfloat,
            TextureFormat.R16G16B16A16Float => Format.R16G16B16A16Sfloat,
            TextureFormat.Depth32Float => Format.D32Sfloat,
            TextureFormat.Depth24UnormStencil8 => Format.D24UnormS8Uint,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported texture format.")
        };
    }

    internal static TextureFormat FromVulkanFormat(Format format)
    {
        return format switch
        {
            Format.Undefined => TextureFormat.Undefined,
            Format.R8G8B8A8Unorm => TextureFormat.R8G8B8A8Unorm,
            Format.R8G8B8A8Srgb => TextureFormat.R8G8B8A8Srgb,
            Format.B8G8R8A8Unorm => TextureFormat.B8G8R8A8Unorm,
            Format.B8G8R8A8Srgb => TextureFormat.B8G8R8A8Srgb,
            Format.R8Unorm => TextureFormat.R8Unorm,
            Format.R16Sfloat => TextureFormat.R16Float,
            Format.R16G16B16A16Sfloat => TextureFormat.R16G16B16A16Float,
            Format.D32Sfloat => TextureFormat.Depth32Float,
            Format.D24UnormS8Uint => TextureFormat.Depth24UnormStencil8,
            _ => throw new NotSupportedException($"Vulkan texture format '{format}' is not supported.")
        };
    }

    internal static uint GetTextureBytesPerPixel(TextureFormat format)
    {
        return format switch
        {
            TextureFormat.R8G8B8A8Unorm => 4,
            TextureFormat.R8G8B8A8Srgb => 4,
            TextureFormat.B8G8R8A8Unorm => 4,
            TextureFormat.B8G8R8A8Srgb => 4,
            TextureFormat.R8Unorm => 1,
            TextureFormat.R16Float => 2,
            TextureFormat.R16G16B16A16Float => 8,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported texture format.")
        };
    }

    internal static bool HasDepthAspect(TextureFormat format)
    {
        return format is TextureFormat.Depth32Float or TextureFormat.Depth24UnormStencil8;
    }

    internal static bool HasStencilAspect(TextureFormat format)
    {
        return format is TextureFormat.Depth24UnormStencil8;
    }

    internal static bool IsDepthStencilFormat(TextureFormat format)
    {
        return HasDepthAspect(format) || HasStencilAspect(format);
    }

    internal static ImageAspectFlags ToVulkanImageAspect(TextureFormat format)
    {
        return format switch
        {
            TextureFormat.Undefined => ImageAspectFlags.None,
            TextureFormat.R8G8B8A8Unorm => ImageAspectFlags.ColorBit,
            TextureFormat.R8G8B8A8Srgb => ImageAspectFlags.ColorBit,
            TextureFormat.B8G8R8A8Unorm => ImageAspectFlags.ColorBit,
            TextureFormat.B8G8R8A8Srgb => ImageAspectFlags.ColorBit,
            TextureFormat.R8Unorm => ImageAspectFlags.ColorBit,
            TextureFormat.R16Float => ImageAspectFlags.ColorBit,
            TextureFormat.R16G16B16A16Float => ImageAspectFlags.ColorBit,
            TextureFormat.Depth32Float => ImageAspectFlags.DepthBit,
            TextureFormat.Depth24UnormStencil8 => ImageAspectFlags.DepthBit | ImageAspectFlags.StencilBit,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported texture format.")
        };
    }

    internal static Filter ToVulkanFilter(FilterMode mode)
    {
        return mode switch
        {
            FilterMode.Nearest => Filter.Nearest,
            FilterMode.Linear => Filter.Linear,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), "Unsupported filter mode.")
        };
    }

    internal static SamplerMipmapMode ToVulkanMipmapMode(MipmapMode mode)
    {
        return mode switch
        {
            MipmapMode.Nearest => SamplerMipmapMode.Nearest,
            MipmapMode.Linear => SamplerMipmapMode.Linear,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), "Unsupported mipmap mode.")
        };
    }

    internal static SamplerAddressMode ToVulkanAddressMode(WrapMode mode)
    {
        return mode switch
        {
            WrapMode.Repeat => SamplerAddressMode.Repeat,
            WrapMode.MirroredRepeat => SamplerAddressMode.MirroredRepeat,
            WrapMode.ClampToEdge => SamplerAddressMode.ClampToEdge,
            WrapMode.ClampToBorder => SamplerAddressMode.ClampToBorder,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), "Unsupported wrap mode.")
        };
    }

    internal static VKShaderStageFlags ToVulkanShaderStageFlags(ShaderStage stage)
    {
        return stage switch
        {
            ShaderStage.Vertex => VKShaderStageFlags.VertexBit,
            ShaderStage.Fragment => VKShaderStageFlags.FragmentBit,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage,
                "Unsupported shader stage.")
        };
    }

    internal static VKShaderStageFlags ToVulkanShaderStageFlags(ShaderStageFlags stageFlags)
    {
        var result = VKShaderStageFlags.None;
        if (stageFlags.HasFlag(ShaderStageFlags.Vertex))
            result |= VKShaderStageFlags.VertexBit;
        if (stageFlags.HasFlag(ShaderStageFlags.Fragment))
            result |= VKShaderStageFlags.FragmentBit;

        return result;
    }

    internal static PushConstantRange ToVulkanPushConstantRange(PushConstantRangeDescription description)
    {
        return new PushConstantRange
        {
            StageFlags = ToVulkanShaderStageFlags(description.Stages),
            Offset = description.Offset,
            Size = description.Size
        };
    }

    internal static VkVertexInputRate ToVulkanVertexInputRate(VertexInputRate inputRate)
    {
        return inputRate switch
        {
            VertexInputRate.Vertex => VkVertexInputRate.Vertex,
            VertexInputRate.Instance => VkVertexInputRate.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(inputRate), "Unsupported vertex input rate.")
        };
    }

    internal static Format ToVulkanVertexAttributeFormat(VertexAttributeFormat format)
    {
        return format switch
        {
            VertexAttributeFormat.Float32 => Format.R32Sfloat,
            VertexAttributeFormat.Float32x2 => Format.R32G32Sfloat,
            VertexAttributeFormat.Float32x3 => Format.R32G32B32Sfloat,
            VertexAttributeFormat.Float32x4 => Format.R32G32B32A32Sfloat,
            VertexAttributeFormat.Float16 => Format.R16Sfloat,
            VertexAttributeFormat.Float16x2 => Format.R16G16Sfloat,
            VertexAttributeFormat.Float16x4 => Format.R16G16B16A16Sfloat,
            VertexAttributeFormat.UInt32 => Format.R32Uint,
            VertexAttributeFormat.UInt32x2 => Format.R32G32Uint,
            VertexAttributeFormat.UInt32x3 => Format.R32G32B32Uint,
            VertexAttributeFormat.UInt32x4 => Format.R32G32B32A32Uint,
            VertexAttributeFormat.Int32 => Format.R32Sint,
            VertexAttributeFormat.Int32x2 => Format.R32G32Sint,
            VertexAttributeFormat.Int32x3 => Format.R32G32B32Sint,
            VertexAttributeFormat.Int32x4 => Format.R32G32B32A32Sint,
            VertexAttributeFormat.UInt16 => Format.R16Uint,
            VertexAttributeFormat.UInt16x2 => Format.R16G16Uint,
            VertexAttributeFormat.UInt16x4 => Format.R16G16B16A16Uint,
            VertexAttributeFormat.Int16 => Format.R16Sint,
            VertexAttributeFormat.Int16x2 => Format.R16G16Sint,
            VertexAttributeFormat.Int16x4 => Format.R16G16B16A16Sint,
            VertexAttributeFormat.Unorm16 => Format.R16Unorm,
            VertexAttributeFormat.Unorm16x2 => Format.R16G16Unorm,
            VertexAttributeFormat.Unorm16x4 => Format.R16G16B16A16Unorm,
            VertexAttributeFormat.Snorm16 => Format.R16SNorm,
            VertexAttributeFormat.Snorm16x2 => Format.R16G16SNorm,
            VertexAttributeFormat.Snorm16x4 => Format.R16G16B16A16SNorm,
            VertexAttributeFormat.UInt8 => Format.R8Uint,
            VertexAttributeFormat.UInt8x2 => Format.R8G8Uint,
            VertexAttributeFormat.UInt8x4 => Format.R8G8B8A8Uint,
            VertexAttributeFormat.Int8 => Format.R8Sint,
            VertexAttributeFormat.Int8x2 => Format.R8G8Sint,
            VertexAttributeFormat.Int8x4 => Format.R8G8B8A8Sint,
            VertexAttributeFormat.Unorm8 => Format.R8Unorm,
            VertexAttributeFormat.Unorm8x2 => Format.R8G8Unorm,
            VertexAttributeFormat.Unorm8x4 => Format.R8G8B8A8Unorm,
            VertexAttributeFormat.Snorm8 => Format.R8SNorm,
            VertexAttributeFormat.Snorm8x2 => Format.R8G8SNorm,
            VertexAttributeFormat.Snorm8x4 => Format.R8G8B8A8SNorm,
            _ => throw new ArgumentOutOfRangeException(nameof(format), "Unsupported vertex attribute format.")
        };
    }

    internal static VkDescriptorType ToVulkanDescriptorType(DescriptorType type) => type switch
    {
        DescriptorType.UniformBuffer => VkDescriptorType.UniformBuffer,
        DescriptorType.StorageBuffer => VkDescriptorType.StorageBuffer,
        DescriptorType.CombinedImageSampler => VkDescriptorType.CombinedImageSampler,
        DescriptorType.SampledImage => VkDescriptorType.SampledImage,
        DescriptorType.Sampler => VkDescriptorType.Sampler,
        _ => throw new ArgumentOutOfRangeException(nameof(type), "Unsupported descriptor type.")
    };

    internal static VkPrimitiveTopology ToVulkanPrimitiveTopology(PrimitiveTopology topology)
    {
        return topology switch
        {
            PrimitiveTopology.PointList => VkPrimitiveTopology.PointList,
            PrimitiveTopology.LineList => VkPrimitiveTopology.LineList,
            PrimitiveTopology.LineStrip => VkPrimitiveTopology.LineStrip,
            PrimitiveTopology.TriangleList => VkPrimitiveTopology.TriangleList,
            PrimitiveTopology.TriangleStrip => VkPrimitiveTopology.TriangleStrip,
            PrimitiveTopology.TriangleFan => VkPrimitiveTopology.TriangleFan,
            _ => throw new ArgumentOutOfRangeException(nameof(topology), topology,
                "Unsupported primitive topology.")
        };
    }

    internal static CullModeFlags ToVulkanCullMode(CullMode cullMode)
    {
        return cullMode switch
        {
            CullMode.None => CullModeFlags.None,
            CullMode.Front => CullModeFlags.FrontBit,
            CullMode.Back => CullModeFlags.BackBit,
            _ => throw new ArgumentOutOfRangeException(nameof(cullMode), "Unsupported cull mode.")
        };
    }

    internal static VkFrontFace ToVulkanFrontFace(FrontFace frontFace)
    {
        return frontFace switch
        {
            FrontFace.Clockwise => VkFrontFace.Clockwise,
            FrontFace.CounterClockwise => VkFrontFace.CounterClockwise,
            _ => throw new ArgumentOutOfRangeException(nameof(frontFace), "Unsupported front face.")
        };
    }

    internal static PipelineColorBlendAttachmentState ToVulkanColorBlendAttachment(ColorBlendDescription description)
    {
        return new PipelineColorBlendAttachmentState
        {
            ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit |
                             ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            BlendEnable = description.Enabled,
            SrcColorBlendFactor = ToVulkanColorBlendFactor(description.SourceColorFactor),
            DstColorBlendFactor = ToVulkanColorBlendFactor(description.DestinationColorFactor),
            ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = ToVulkanColorBlendFactor(description.SourceAlphaFactor),
            DstAlphaBlendFactor = ToVulkanColorBlendFactor(description.DestinationAlphaFactor),
            AlphaBlendOp = BlendOp.Add
        };
    }

    private static BlendFactor ToVulkanColorBlendFactor(ColorBlendFactor factor) => factor switch
    {
        ColorBlendFactor.Zero => BlendFactor.Zero,
        ColorBlendFactor.One => BlendFactor.One,
        ColorBlendFactor.SourceAlpha => BlendFactor.SrcAlpha,
        ColorBlendFactor.OneMinusSourceAlpha => BlendFactor.OneMinusSrcAlpha,
        ColorBlendFactor.OneMinusSourceColor => BlendFactor.OneMinusSrcColor,
        _ => throw new ArgumentOutOfRangeException(nameof(factor))
    };

    internal static CompareOp ToVulkanCompareOp(CompareOperation operation)
    {
        return operation switch
        {
            CompareOperation.Never => CompareOp.Never,
            CompareOperation.Less => CompareOp.Less,
            CompareOperation.Equal => CompareOp.Equal,
            CompareOperation.LessOrEqual => CompareOp.LessOrEqual,
            CompareOperation.Greater => CompareOp.Greater,
            CompareOperation.NotEqual => CompareOp.NotEqual,
            CompareOperation.GreaterOrEqual => CompareOp.GreaterOrEqual,
            CompareOperation.Always => CompareOp.Always,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported compare operation.")
        };
    }

    internal static StencilOp ToVulkanStencilOp(StencilOperation operation)
    {
        return operation switch
        {
            StencilOperation.Keep => StencilOp.Keep,
            StencilOperation.Zero => StencilOp.Zero,
            StencilOperation.Replace => StencilOp.Replace,
            StencilOperation.IncrementAndClamp => StencilOp.IncrementAndClamp,
            StencilOperation.DecrementAndClamp => StencilOp.DecrementAndClamp,
            StencilOperation.Invert => StencilOp.Invert,
            StencilOperation.IncrementAndWrap => StencilOp.IncrementAndWrap,
            StencilOperation.DecrementAndWrap => StencilOp.DecrementAndWrap,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported stencil operation.")
        };
    }

    internal static StencilOpState ToVulkanStencilOpState(StencilFaceDescription description)
    {
        return new StencilOpState
        {
            FailOp = ToVulkanStencilOp(description.StencilFailOperation),
            PassOp = ToVulkanStencilOp(description.PassOperation),
            DepthFailOp = ToVulkanStencilOp(description.DepthFailOperation),
            CompareOp = ToVulkanCompareOp(description.CompareOperation),
            CompareMask = description.CompareMask,
            WriteMask = description.WriteMask,
            Reference = description.Reference
        };
    }

    internal static AttachmentLoadOp ToVulkanLoadOperation(LoadOperation operation)
    {
        return operation switch
        {
            LoadOperation.Load => AttachmentLoadOp.Load,
            LoadOperation.Clear => AttachmentLoadOp.Clear,
            LoadOperation.DontCare => AttachmentLoadOp.DontCare,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), "Unsupported load operation.")
        };
    }

    internal static AttachmentStoreOp ToVulkanStoreOperation(StoreOperation operation)
    {
        return operation switch
        {
            StoreOperation.Store => AttachmentStoreOp.Store,
            StoreOperation.DontCare => AttachmentStoreOp.DontCare,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), "Unsupported store operation.")
        };
    }

    internal static IndexType ToVulkanIndexType(IndexFormat format)
    {
        return format switch
        {
            IndexFormat.UInt16 => IndexType.Uint16,
            IndexFormat.UInt32 => IndexType.Uint32,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported index format.")
        };
    }

    internal static ImageType ToVulkanImageType(TextureDimension dimension)
    {
        return dimension switch
        {
            TextureDimension.Type1D => ImageType.Type1D,
            TextureDimension.Type2D => ImageType.Type2D,
            TextureDimension.Type3D => ImageType.Type3D,
            _ => throw new InvalidOperationException("Unsupported texture dimension.")
        };
    }

    internal static ImageViewType ToVulkanImageViewType(TextureViewDimension dimension)
    {
        return dimension switch
        {
            TextureViewDimension.Type1D => ImageViewType.Type1D,
            TextureViewDimension.Type1DArray => ImageViewType.Type1DArray,
            TextureViewDimension.Type2D => ImageViewType.Type2D,
            TextureViewDimension.Type2DArray => ImageViewType.Type2DArray,
            TextureViewDimension.Type3D => ImageViewType.Type3D,
            TextureViewDimension.Cube => ImageViewType.TypeCube,
            TextureViewDimension.CubeArray => ImageViewType.TypeCubeArray,
            _ => throw new InvalidOperationException("Unsupported texture view dimension.")
        };
    }

    internal static ImageUsageFlags ToVulkanImageUsage(TextureUsage usage)
    {
        var result = ImageUsageFlags.None;
        if (usage.HasFlag(TextureUsage.TransferSource))
            result |= ImageUsageFlags.TransferSrcBit;
        if (usage.HasFlag(TextureUsage.TransferDestination))
            result |= ImageUsageFlags.TransferDstBit;
        if (usage.HasFlag(TextureUsage.Sampled))
            result |= ImageUsageFlags.SampledBit;
        if (usage.HasFlag(TextureUsage.ColorAttachment))
            result |= ImageUsageFlags.ColorAttachmentBit;
        if (usage.HasFlag(TextureUsage.DepthStencilAttachment))
            result |= ImageUsageFlags.DepthStencilAttachmentBit;
        return result;
    }
}