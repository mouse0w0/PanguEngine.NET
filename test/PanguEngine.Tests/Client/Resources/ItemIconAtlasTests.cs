using PanguEngine.Graphics;

namespace PanguEngine.Tests.Client.Resources;

public sealed class ItemIconAtlasTests
{
    [Fact]
    public void ExistingPageIsFilledBeforeGrowing()
    {
        using var context = new ItemAtlasContext();
        var first = context.Atlas.Allocate(64);
        var regions = new HashSet<AtlasRegion> { first.Region };
        for (var index = 1; index < 256; index++)
        {
            var entry = context.Atlas.Allocate(64);
            Assert.Same(first.Page, entry.Page);
            Assert.True(regions.Add(entry.Region));
        }

        Assert.NotSame(first.Page, context.Atlas.Allocate(64).Page);
        Assert.Single(context.Device.Uploads);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(3u)]
    [InlineData(8u)]
    public void RegionIsReusedOnlyAfterEveryFrameHasCompleted(uint frameSlotCount)
    {
        using var context = new ItemAtlasContext(frameSlotCount);
        var first = context.Atlas.Allocate(64);
        context.Atlas.Allocate(64);
        context.Atlas.Retire(first);
        for (uint frameSlot = 0; frameSlot + 1 < frameSlotCount; frameSlot++)
        {
            context.Atlas.AdvanceFrame(frameSlot);
            context.Atlas.AdvanceFrame(frameSlot);
        }

        var before = context.Atlas.Allocate(64);
        Assert.NotEqual(first.Region, before.Region);

        context.Atlas.AdvanceFrame(frameSlotCount - 1);
        var after = context.Atlas.Allocate(64);

        Assert.Same(first.Page, after.Page);
        Assert.Equal(first.Region, after.Region);
    }

    [Fact]
    public void EmptyPageReleasesTextureAfterSlotRetirement()
    {
        using var context = new ItemAtlasContext();
        var entry = context.Atlas.Allocate(64);
        context.Table.SynchronizeFrame(0);
        var texture = entry.Page.Texture;
        context.Atlas.Retire(entry);
        context.Atlas.AdvanceFrame(0);
        context.Table.SynchronizeFrame(0);
        Assert.False(texture.IsDestroyed);
        context.Atlas.AdvanceFrame(1);
        context.Table.SynchronizeFrame(1);
        Assert.False(texture.IsDestroyed);
        context.Table.SynchronizeFrame(0);
        Assert.True(texture.IsDestroyed);
    }

    [Fact]
    public void PagesShareCapacityWithOtherTextureOwners()
    {
        using var context = new ItemAtlasContext();
        var view = context.Device.CreateSampledView();
        Assert.True(context.Table.TryRegister(view, out var slot));
        for (var index = 1; index < TextureTable.SlotCount; index++)
            context.Atlas.Allocate(1024);

        Assert.Throws<InvalidOperationException>(() => context.Atlas.Allocate(1024));
        context.Table.Retire(slot, () =>
        {
            view.Destroy();
            view.Texture.Destroy();
        });
    }

    [Fact]
    public void LargeIconUsesAPageThatFitsItsResolution()
    {
        using var context = new ItemAtlasContext();
        var target = context.Atlas.Allocate(2048);

        Assert.Equal(new AtlasRegion(0, 0, 2048, 2048), target.Region);
        Assert.Equal(2048u, target.Page.Texture.Width);
        Assert.Equal(TextureUsage.Sampled | TextureUsage.ColorAttachment, target.Page.Texture.Usage);
        Assert.Throws<NotSupportedException>(() => context.Atlas.Allocate(8192));
    }
}