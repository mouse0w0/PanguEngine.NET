using PanguEngine.Graphics.Vulkan;

namespace PanguEngine.Tests.Graphics.Vulkan;

public sealed class VulkanContextTests
{
    [Theory]
    [InlineData(1u, 0u, 2u)]
    [InlineData(1u, 1u, 1u)]
    [InlineData(2u, 64u, 3u)]
    [InlineData(2u, 2u, 2u)]
    [InlineData(7u, 64u, 8u)]
    [InlineData(8u, 0u, 8u)]
    [InlineData(8u, 8u, 8u)]
    public void FrameSlotCountRespectsSurfaceAndEngineLimits(uint minimum, uint maximum, uint expected)
    {
        Assert.Equal(expected, VulkanContext.SelectFrameSlotCount(minimum, maximum));
    }

    [Theory]
    [InlineData(9u)]
    [InlineData(64u)]
    public void SurfaceMinimumAboveFrameSlotLimitIsRejected(uint minimum)
    {
        Assert.Throws<NotSupportedException>(() => VulkanContext.SelectFrameSlotCount(minimum, 0));
    }
}
