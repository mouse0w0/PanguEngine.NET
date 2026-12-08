using PanguEngine.Client.Rendering.Items;
using PanguEngine.Client.Resources.Items;
using PanguEngine.Graphics;
using PanguEngine.Tests.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Client.Rendering;

public sealed class ItemRendererTests
{
    [Fact]
    public void DrawingNeighborKeepsPageContentsAndUsesItsOwnRegion()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);
        var atlas = new ItemIconAtlas(device, table);
        var first = atlas.Allocate(64);
        var second = atlas.Allocate(64);
        var depth = device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D, Format = TextureFormat.Depth24UnormStencil8,
            Width = 1024, Height = 1024, Depth = 1, MipLevels = 1, ArrayLayers = 1,
            Usage = TextureUsage.DepthStencilAttachment
        });
        var depthView = device.CreateTextureView(depth,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        var pipeline = new TestPipeline();
        var descriptors = table.GetDescriptorSet(0);
        var commands = new RenderGraphTestCommands();

        new ItemRenderer.PreparedIcon(first, depthView, 0).Draw(commands, pipeline, descriptors);
        new ItemRenderer.PreparedIcon(second, depthView, 0).Draw(commands, pipeline, descriptors);

        Assert.Same(first.Page, second.Page);
        Assert.Equal(LoadOperation.Clear, commands.Renderings[0].ColorAttachments[0].LoadOperation);
        Assert.Equal(LoadOperation.Load, commands.Renderings[1].ColorAttachments[0].LoadOperation);
        var region = second.Region;
        Assert.NotEqual(first.Region, region);
        var expected = ((int)region.X, (int)region.Y, region.Width, region.Height);
        Assert.Equal(expected, commands.ColorClearRectangles[1]);
        Assert.Equal(expected, commands.DepthClearRectangles[1]);
        Assert.Equal(expected, commands.Scissors[1]);
        Assert.Equal(((float)region.X, (float)region.Y, (float)region.Width, (float)region.Height),
            commands.Viewports[1]);
        Assert.Equal(new[]
        {
            "begin", "clear-color", "clear-depth-stencil", "end", "sample",
            "begin", "clear-color", "clear-depth-stencil", "end", "sample"
        }, commands.Events);

        pipeline.Destroy();
        depthView.Destroy();
        depth.Destroy();
        atlas.Destroy();
        table.Destroy();
    }

    private sealed class TestPipeline : GraphicsPipeline
    {
        public override void Destroy() => MarkDestroyed();
    }
}