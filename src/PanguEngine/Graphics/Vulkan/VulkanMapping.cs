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
            TextureFormat.R8Unorm => Format.R8Unorm,
            TextureFormat.R8Snorm => Format.R8SNorm,
            TextureFormat.R8UInt => Format.R8Uint,
            TextureFormat.R8Int => Format.R8Sint,
            TextureFormat.R8G8Unorm => Format.R8G8Unorm,
            TextureFormat.R8G8Snorm => Format.R8G8SNorm,
            TextureFormat.R8G8UInt => Format.R8G8Uint,
            TextureFormat.R8G8Int => Format.R8G8Sint,
            TextureFormat.R8G8B8A8Unorm => Format.R8G8B8A8Unorm,
            TextureFormat.R8G8B8A8Snorm => Format.R8G8B8A8SNorm,
            TextureFormat.R8G8B8A8UInt => Format.R8G8B8A8Uint,
            TextureFormat.R8G8B8A8Int => Format.R8G8B8A8Sint,
            TextureFormat.R8G8B8A8Srgb => Format.R8G8B8A8Srgb,
            TextureFormat.B8G8R8A8Unorm => Format.B8G8R8A8Unorm,
            TextureFormat.B8G8R8A8Srgb => Format.B8G8R8A8Srgb,
            TextureFormat.R16Unorm => Format.R16Unorm,
            TextureFormat.R16Snorm => Format.R16SNorm,
            TextureFormat.R16UInt => Format.R16Uint,
            TextureFormat.R16Int => Format.R16Sint,
            TextureFormat.R16Float => Format.R16Sfloat,
            TextureFormat.R16G16Unorm => Format.R16G16Unorm,
            TextureFormat.R16G16Snorm => Format.R16G16SNorm,
            TextureFormat.R16G16UInt => Format.R16G16Uint,
            TextureFormat.R16G16Int => Format.R16G16Sint,
            TextureFormat.R16G16Float => Format.R16G16Sfloat,
            TextureFormat.R16G16B16A16Unorm => Format.R16G16B16A16Unorm,
            TextureFormat.R16G16B16A16Snorm => Format.R16G16B16A16SNorm,
            TextureFormat.R16G16B16A16UInt => Format.R16G16B16A16Uint,
            TextureFormat.R16G16B16A16Int => Format.R16G16B16A16Sint,
            TextureFormat.R16G16B16A16Float => Format.R16G16B16A16Sfloat,
            TextureFormat.R32UInt => Format.R32Uint,
            TextureFormat.R32Int => Format.R32Sint,
            TextureFormat.R32Float => Format.R32Sfloat,
            TextureFormat.R32G32UInt => Format.R32G32Uint,
            TextureFormat.R32G32Int => Format.R32G32Sint,
            TextureFormat.R32G32Float => Format.R32G32Sfloat,
            TextureFormat.R32G32B32A32UInt => Format.R32G32B32A32Uint,
            TextureFormat.R32G32B32A32Int => Format.R32G32B32A32Sint,
            TextureFormat.R32G32B32A32Float => Format.R32G32B32A32Sfloat,
            TextureFormat.Depth16Unorm => Format.D16Unorm,
            TextureFormat.Depth32Float => Format.D32Sfloat,
            TextureFormat.Depth24UnormStencil8 => Format.D24UnormS8Uint,
            TextureFormat.Depth32FloatStencil8 => Format.D32SfloatS8Uint,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported texture format.")
        };
    }

    internal static TextureFormat FromVulkanFormat(Format format)
    {
        return format switch
        {
            Format.Undefined => TextureFormat.Undefined,
            Format.R8Unorm => TextureFormat.R8Unorm,
            Format.R8SNorm => TextureFormat.R8Snorm,
            Format.R8Uint => TextureFormat.R8UInt,
            Format.R8Sint => TextureFormat.R8Int,
            Format.R8G8Unorm => TextureFormat.R8G8Unorm,
            Format.R8G8SNorm => TextureFormat.R8G8Snorm,
            Format.R8G8Uint => TextureFormat.R8G8UInt,
            Format.R8G8Sint => TextureFormat.R8G8Int,
            Format.R8G8B8A8Unorm => TextureFormat.R8G8B8A8Unorm,
            Format.R8G8B8A8SNorm => TextureFormat.R8G8B8A8Snorm,
            Format.R8G8B8A8Uint => TextureFormat.R8G8B8A8UInt,
            Format.R8G8B8A8Sint => TextureFormat.R8G8B8A8Int,
            Format.R8G8B8A8Srgb => TextureFormat.R8G8B8A8Srgb,
            Format.B8G8R8A8Unorm => TextureFormat.B8G8R8A8Unorm,
            Format.B8G8R8A8Srgb => TextureFormat.B8G8R8A8Srgb,
            Format.R16Unorm => TextureFormat.R16Unorm,
            Format.R16SNorm => TextureFormat.R16Snorm,
            Format.R16Uint => TextureFormat.R16UInt,
            Format.R16Sint => TextureFormat.R16Int,
            Format.R16Sfloat => TextureFormat.R16Float,
            Format.R16G16Unorm => TextureFormat.R16G16Unorm,
            Format.R16G16SNorm => TextureFormat.R16G16Snorm,
            Format.R16G16Uint => TextureFormat.R16G16UInt,
            Format.R16G16Sint => TextureFormat.R16G16Int,
            Format.R16G16Sfloat => TextureFormat.R16G16Float,
            Format.R16G16B16A16Unorm => TextureFormat.R16G16B16A16Unorm,
            Format.R16G16B16A16SNorm => TextureFormat.R16G16B16A16Snorm,
            Format.R16G16B16A16Uint => TextureFormat.R16G16B16A16UInt,
            Format.R16G16B16A16Sint => TextureFormat.R16G16B16A16Int,
            Format.R16G16B16A16Sfloat => TextureFormat.R16G16B16A16Float,
            Format.R32Uint => TextureFormat.R32UInt,
            Format.R32Sint => TextureFormat.R32Int,
            Format.R32Sfloat => TextureFormat.R32Float,
            Format.R32G32Uint => TextureFormat.R32G32UInt,
            Format.R32G32Sint => TextureFormat.R32G32Int,
            Format.R32G32Sfloat => TextureFormat.R32G32Float,
            Format.R32G32B32A32Uint => TextureFormat.R32G32B32A32UInt,
            Format.R32G32B32A32Sint => TextureFormat.R32G32B32A32Int,
            Format.R32G32B32A32Sfloat => TextureFormat.R32G32B32A32Float,
            Format.D16Unorm => TextureFormat.Depth16Unorm,
            Format.D32Sfloat => TextureFormat.Depth32Float,
            Format.D24UnormS8Uint => TextureFormat.Depth24UnormStencil8,
            Format.D32SfloatS8Uint => TextureFormat.Depth32FloatStencil8,
            _ => throw new NotSupportedException($"Vulkan texture format '{format}' is not supported.")
        };
    }

    internal static ImageAspectFlags ToVulkanImageAspect(TextureFormat format)
    {
        return TextureFormatInfo.Get(format).Aspects switch
        {
            TextureAspect.None => ImageAspectFlags.None,
            TextureAspect.Color => ImageAspectFlags.ColorBit,
            TextureAspect.Depth => ImageAspectFlags.DepthBit,
            TextureAspect.Depth | TextureAspect.Stencil => ImageAspectFlags.DepthBit | ImageAspectFlags.StencilBit,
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

    internal static RenderingAttachmentInfo ToVulkanColorAttachment(
        in ColorAttachmentDescription description, ImageView imageView)
    {
        return new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = imageView,
            ImageLayout = ImageLayout.ColorAttachmentOptimal,
            LoadOp = ToVulkanLoadOperation(description.LoadOperation),
            StoreOp = ToVulkanStoreOperation(description.StoreOperation),
            ClearValue = description.LoadOperation == LoadOperation.Clear
                ? new ClearValue { Color = ToVulkanClearColor(description.Attachment.Format, description.ClearColor) }
                : default
        };
    }

    internal static ClearColorValue ToVulkanClearColor(TextureFormat format, in ColorClearValue color)
    {
        color.Validate(format);
        // VkClearColorValue is a union. Copy the channel bits without converting between numeric types.
        return new ClearColorValue
        {
            Uint32_0 = color.RBits,
            Uint32_1 = color.GBits,
            Uint32_2 = color.BBits,
            Uint32_3 = color.ABits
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