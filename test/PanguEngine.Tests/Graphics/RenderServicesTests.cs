using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics;

[Collection("RenderServices")]
public sealed class RenderServicesTests
{
    [Fact]
    public void ImageOnlyServicesMaterializeSynchronizeAndReleaseSharedResources()
    {
        var device = new GraphicsTestDevice();
        RenderServices.Initialize(device, 2);
        try
        {
            var image = Image.FromRgba(new byte[] { 1, 2, 3, 4 }, 1, 1);
            var images = RenderServices.Images;
            Assert.Same(images, RenderServices.Images);
            RenderServices.PrepareFrame(0);

            var binding = Assert.IsType<ImageRenderBinding>(images.Resolve(image));
            Assert.Throws<InvalidOperationException>(() => RenderServices.Glyphs);
            Assert.Empty(device.DescriptorSets[0].Updates);
            RenderServices.SynchronizeAfterBuild(0);

            var update = Assert.Single(Assert.Single(device.DescriptorSets[0].Updates));
            Assert.Equal(binding.TextureIndex, update.ArrayElement);
            RenderServices.PrepareFrame(1);
            var nextFrameUpdate = Assert.Single(Assert.Single(device.DescriptorSets[1].Updates));
            Assert.Equal(binding.TextureIndex, nextFrameUpdate.ArrayElement);
            GC.KeepAlive(image);
        }
        finally
        {
            RenderServices.Shutdown();
        }

        Assert.All(device.DescriptorSets, descriptorSet => Assert.True(descriptorSet.IsDestroyed));
        Assert.All(device.Textures, texture => Assert.True(texture.IsDestroyed));
        Assert.All(device.Samplers, sampler => Assert.True(sampler.IsDestroyed));
        Assert.Throws<InvalidOperationException>(() => RenderServices.TextureTable);
        Assert.Throws<InvalidOperationException>(() => RenderServices.Images);
    }
}