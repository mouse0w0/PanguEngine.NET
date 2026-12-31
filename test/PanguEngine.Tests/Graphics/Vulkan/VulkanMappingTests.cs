using PanguEngine.Graphics;
using PanguEngine.Graphics.Vulkan;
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