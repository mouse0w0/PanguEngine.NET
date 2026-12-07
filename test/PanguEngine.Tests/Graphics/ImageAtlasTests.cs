using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics;

public sealed class ImageAtlasTests
{
    [Fact]
    public void SmallImagesSharePageAndUploadExactRegionsWithoutPadding()
    {
        using var context = new AtlasContext(frameSlotCount: 1);

        var first = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 5)));
        var second = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(3, 2)));

        Assert.Same(first.Page, second.Page);
        Assert.Equal((4u, 5u), (first.Region.Width, first.Region.Height));
        var uploads = context.Device.Uploads.Where(upload => upload.Region is not null).ToArray();
        Assert.Equal(2, uploads.Length);
        Assert.Equal((4u, 5u), (uploads[0].Region!.Value.Width, uploads[0].Region!.Value.Height));
        Assert.Equal(4 * 5 * 4, uploads[0].Data.Length);
    }

    [Fact]
    public void PublishedPageDoesNotMakeAnotherRegionReadyOrHideItsFailure()
    {
        using var context = new AtlasContext(frameSlotCount: 1);
        var first = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));
        first.Publish();
        context.Table.SynchronizeFrame(0);
        var upload = new TestUploadHandle();
        context.Device.UploadHandle = upload;
        var second = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));

        Assert.Same(first.Page, second.Page);
        Assert.True(first.IsUploadReady);
        Assert.False(second.IsUploadReady);

        upload.SetReady();
        Assert.True(second.IsUploadReady);
        var failure = new InvalidOperationException("second region failed");
        upload.SetFaulted(failure);
        Assert.False(second.IsUploadReady);
        Assert.True(second.TryObserveUploadFailure(out var actual, out _));
        Assert.Same(failure, actual);
        second.Retire();
        Assert.True(first.IsUploadReady);
        Assert.False(first.IsRetired);
    }

    [Fact]
    public void RuntimePageViewFailureReleasesOnlyItsUncommittedTexture()
    {
        using var context = new AtlasContext(frameSlotCount: 1);
        var failure = new InvalidOperationException("page view creation failed");
        context.Device.ViewCreationException = failure;

        var actual = Assert.Throws<InvalidOperationException>(() => context.Atlas.TryCreate(Image(4, 4)));

        Assert.Same(failure, actual);
        Assert.True(context.Device.Textures[^1].IsDestroyed);
        Assert.False(context.Device.Textures[0].IsDestroyed);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(3u)]
    [InlineData(8u)]
    public void RetiredRegionIsReusedOnlyAfterEveryFrameCompletes(uint frameSlotCount)
    {
        using var context = new AtlasContext(frameSlotCount);
        var first = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));
        context.Atlas.TryCreate(Image(4, 4));
        first.Retire();
        for (uint frameSlot = 0; frameSlot + 1 < frameSlotCount; frameSlot++)
        {
            context.Atlas.AdvanceFrame(frameSlot);
            context.Atlas.AdvanceFrame(frameSlot);
        }

        var before = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));
        Assert.NotEqual(first.Region, before.Region);

        context.Atlas.AdvanceFrame(frameSlotCount - 1);
        var after = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));

        Assert.Same(first.Page, after.Page);
        Assert.Equal(first.Region, after.Region);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(3u)]
    [InlineData(8u)]
    public void RegionWaitsForFramesAndUploadCompletionBeforeFreeing(uint frameSlotCount)
    {
        var upload = TestUploadHandle.Ready();
        using var context = new AtlasContext(frameSlotCount, upload);
        var entry = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(4, 4)));
        entry.Retire();
        entry.Retire();

        for (uint frameSlot = 0; frameSlot < frameSlotCount; frameSlot++)
        {
            context.Atlas.AdvanceFrame(frameSlot);
            context.Atlas.AdvanceFrame(frameSlot);
            Assert.Equal(1, entry.Page.RetiringRegionCount);
        }
        Assert.Equal(1, entry.Page.RetiringRegionCount);

        upload.SetSucceeded();
        context.Atlas.AdvanceFrame(0);
        Assert.Equal(0, entry.Page.RetiringRegionCount);
    }

    [Fact]
    public void EmptyAndDestroyedAtlasPagesRetireTheirTextureSlots()
    {
        using var context = new AtlasContext(frameSlotCount: 1);
        var first = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(1024, 1024)));
        var second = Assert.IsType<ImageAtlasEntry>(context.Atlas.TryCreate(Image(1024, 1024)));

        first.Retire();
        second.Retire();
        context.Atlas.AdvanceFrame(0);
        context.Table.SynchronizeFrame(0);

        Assert.False(first.Page.Texture.IsDestroyed);
        Assert.True(second.Page.Texture.IsDestroyed);
        Assert.True(second.Page.TextureView.IsDestroyed);

        context.Atlas.Destroy();
        Assert.False(first.Page.Texture.IsDestroyed);
        context.Table.SynchronizeFrame(0);

        Assert.True(first.Page.Texture.IsDestroyed);
        Assert.True(first.Page.TextureView.IsDestroyed);
        var view = context.Device.CreateSampledView();
        Assert.True(context.Table.TryRegister(view, out var reused));
        Assert.Equal(first.Page.TextureSlot.Index, reused.Index);
        context.Table.Retire(reused, () =>
        {
            view.Destroy();
            view.Texture.Destroy();
        });
    }

    [Fact]
    public void CapacityFailureRetriesAfterTextureSlotRetires()
    {
        using var context = new AtlasContext(frameSlotCount: 1);
        TextureSlot lastSlot = default;
        for (var index = 0; index < TextureTable.SlotCount; index++)
            Assert.True(context.Table.TryRegister(context.Device.TextureViews[0], out lastSlot));

        var textureCount = context.Device.Textures.Count;

        Assert.Null(context.Atlas.TryCreate(Image(4, 4)));
        Assert.Null(context.Atlas.TryCreate(Image(4, 4)));
        Assert.Equal(textureCount, context.Device.Textures.Count);

        context.Table.Retire(lastSlot, () => { });
        context.Table.SynchronizeFrame(0);
        Assert.NotNull(context.Atlas.TryCreate(Image(4, 4)));
    }

    private static Image Image(int width, int height) =>
        PanguEngine.Graphics.Image.FromRgba(new byte[checked(width * height * 4)], width, height);

    private sealed class AtlasContext : IDisposable
    {
        internal AtlasContext(uint frameSlotCount, UploadHandle? upload = null)
        {
            Device = new GraphicsTestDevice();
            if (upload is not null)
                Device.UploadHandle = upload;
            Table = new TextureTable(Device, frameSlotCount);
            Atlas = new ImageAtlas(Device, Table);
        }

        internal GraphicsTestDevice Device { get; }
        internal TextureTable Table { get; }
        internal ImageAtlas Atlas { get; }

        public void Dispose()
        {
            Atlas.Destroy();
            Table.Destroy();
        }
    }
}
