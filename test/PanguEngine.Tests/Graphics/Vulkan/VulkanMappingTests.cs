using PanguEngine.Graphics;
using PanguEngine.Graphics.Vulkan;
using PanguEngine.Tests.UI;
using VkShaderStageFlags = Silk.NET.Vulkan.ShaderStageFlags;
using VkDescriptorType = Silk.NET.Vulkan.DescriptorType;
using VkBlendFactor = Silk.NET.Vulkan.BlendFactor;
using Format = Silk.NET.Vulkan.Format;

namespace PanguEngine.Tests.Graphics.Vulkan;

public sealed class VulkanMappingTests
{
    [Fact]
    public void MapsPushConstantRangeWithoutChangingOffsetOrSize()
    {
        var description = new PushConstantRangeDescription(
            ShaderStageFlags.Vertex | ShaderStageFlags.Fragment,
            4,
            16);

        var actual = VulkanMapping.ToVulkanPushConstantRange(description);

        Assert.Equal(VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, actual.StageFlags);
        Assert.Equal(4u, actual.Offset);
        Assert.Equal(16u, actual.Size);
    }

    [Theory]
    [InlineData(DescriptorType.UniformBuffer, VkDescriptorType.UniformBuffer)]
    [InlineData(DescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer)]
    [InlineData(DescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler)]
    [InlineData(DescriptorType.SampledImage, VkDescriptorType.SampledImage)]
    [InlineData(DescriptorType.Sampler, VkDescriptorType.Sampler)]
    public void MapsDescriptorTypes(DescriptorType type, VkDescriptorType expected)
    {
        Assert.Equal(expected, VulkanMapping.ToVulkanDescriptorType(type));
    }

    [Theory]
    [InlineData(VertexAttributeFormat.UInt32, Format.R32Uint)]
    [InlineData(VertexAttributeFormat.Int32x3, Format.R32G32B32Sint)]
    [InlineData(VertexAttributeFormat.Float16x2, Format.R16G16Sfloat)]
    [InlineData(VertexAttributeFormat.Snorm8x4, Format.R8G8B8A8SNorm)]
    [InlineData(VertexAttributeFormat.Int8x4, Format.R8G8B8A8Sint)]
    [InlineData(VertexAttributeFormat.Unorm16, Format.R16Unorm)]
    public void VertexAttributesPreserveNumericInterpretation(VertexAttributeFormat format, Format expected)
    {
        Assert.Equal(expected, VulkanMapping.ToVulkanVertexAttributeFormat(format));
    }

    [Theory]
    [InlineData(TextureFormat.R16G16Snorm, Format.R16G16SNorm)]
    [InlineData(TextureFormat.R16G16Int, Format.R16G16Sint)]
    [InlineData(TextureFormat.R32UInt, Format.R32Uint)]
    [InlineData(TextureFormat.Depth32FloatStencil8, Format.D32SfloatS8Uint)]
    public void TextureFormatsPreserveChannelTypesInBothDirections(TextureFormat format, Format native)
    {
        Assert.Equal(native, VulkanMapping.ToVulkanFormat(format));
        Assert.Equal(format, VulkanMapping.FromVulkanFormat(native));
    }

    [Fact]
    public void ClearValuesPreserveIntegerBitsAndLinearColorChannels()
    {
        var ids = VulkanMapping.ToVulkanClearColor(TextureFormat.R32G32UInt,
            ColorClearValue.FromUInt(uint.MaxValue, 0x80000001));
        Assert.Equal(uint.MaxValue, ids.Uint32_0);
        Assert.Equal(0x80000001u, ids.Uint32_1);

        var signed = VulkanMapping.ToVulkanClearColor(TextureFormat.R32G32B32A32Int,
            ColorClearValue.FromInt(int.MinValue, -1, int.MaxValue));
        Assert.Equal(int.MinValue, signed.Int32_0);
        Assert.Equal(-1, signed.Int32_1);
        Assert.Equal(int.MaxValue, signed.Int32_2);
        Assert.Equal(0, signed.Int32_3);

        var color = VulkanMapping.ToVulkanClearColor(TextureFormat.B8G8R8A8Srgb, Color.FromLinear(0.25f, 0, 0.75f));
        Assert.Equal(0.25f, color.Float32_0);
        Assert.Equal(0.75f, color.Float32_2);
        Assert.Equal(1f, color.Float32_3);
    }

    [Fact]
    public void IntegerClearChecksOnlyChannelsPresentInTheAttachment()
    {
        var signed = ColorClearValue.FromInt(-128, 127, -129);
        VulkanMapping.ToVulkanClearColor(TextureFormat.R8G8Int, signed);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VulkanMapping.ToVulkanClearColor(TextureFormat.R8G8B8A8Int, signed));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VulkanMapping.ToVulkanClearColor(TextureFormat.R16Int, ColorClearValue.FromInt(32768)));

        var unsigned = ColorClearValue.FromUInt(65535, 65536);
        VulkanMapping.ToVulkanClearColor(TextureFormat.R16UInt, unsigned);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VulkanMapping.ToVulkanClearColor(TextureFormat.R16G16UInt, unsigned));
    }

    [Fact]
    public void OnlyClearLoadsConsumeTheTypedClearValue()
    {
        var device = new GraphicsTestDevice();
        var view = device.CreateSampledView(format: TextureFormat.R32UInt);
        var attachment = new ColorAttachmentDescription(view, Color.Black);

        VulkanMapping.ToVulkanColorAttachment(attachment with { LoadOperation = LoadOperation.Load }, default);
        VulkanMapping.ToVulkanColorAttachment(attachment with { LoadOperation = LoadOperation.DontCare }, default);
        Assert.Throws<ArgumentException>(() => VulkanMapping.ToVulkanColorAttachment(attachment, default));
        Assert.Throws<ArgumentException>(() => VulkanMapping.ToVulkanClearColor(TextureFormat.R32UInt,
            ColorClearValue.FromInt(0)));
    }

    [Fact]
    public void MapsColorAndAlphaBlendFactorsIndependently()
    {
        var description = ColorBlendDescription.Alpha with
        {
            DestinationColorFactor = ColorBlendFactor.OneMinusSourceColor
        };

        var actual = VulkanMapping.ToVulkanColorBlendAttachment(description);

        Assert.Equal(VkBlendFactor.SrcAlpha, actual.SrcColorBlendFactor);
        Assert.Equal(VkBlendFactor.OneMinusSrcColor, actual.DstColorBlendFactor);
        Assert.Equal(VkBlendFactor.One, actual.SrcAlphaBlendFactor);
        Assert.Equal(VkBlendFactor.OneMinusSrcAlpha, actual.DstAlphaBlendFactor);
    }
}