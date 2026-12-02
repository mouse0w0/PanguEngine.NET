using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics.Text;

public sealed class GlyphRenderResourcesTests
{
    [Fact]
    public void GlyphCacheDistinguishesSizeAndIdWithTransparentPadding()
    {
        using var context = new GlyphContext();
        var key = context.CreateKey("A", 20);
        var first = context.Resolve(key);

        Assert.Equal(first, context.Resolve(key));
        var upload = Assert.Single(context.Device.Uploads.Where(upload => upload.Region is not null));
        var region = upload.Region!.Value;
        Assert.Equal(first.Region.Width + 2, region.Width);
        Assert.Equal(first.Region.Height + 2, region.Height);
        Assert.Equal(checked((int)(region.Width * region.Height)), upload.Data.Length);
        Assert.All(GetUploadBorder(upload.Data, region), value => Assert.Equal(0, value));

        var second = context.Resolve(context.CreateKey("B", 20));
        Assert.Equal(first.TextureIndex, second.TextureIndex);
        Assert.NotEqual(first.Region, second.Region);
        var larger = context.Resolve(key with { PixelSize = 40 });
        Assert.NotEqual(first, larger);
        Assert.Equal(larger, context.Resolve(key with { PixelSize = 40 }));
        Assert.Equal(3, context.Device.Uploads.Count(upload => upload.Region is not null));
    }

    [Fact]
    public void EmptyGlyphDoesNotAllocateTextureOrUpload()
    {
        using var context = new GlyphContext();
        var key = context.CreateKey(" ", 20);
        var textureCount = context.Device.Textures.Count;
        var uploadCount = context.Device.Uploads.Count;

        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));

        Assert.Equal(textureCount, context.Device.Textures.Count);
        Assert.Equal(uploadCount, context.Device.Uploads.Count);
    }

    [Fact]
    public void FullPagesAppendWithoutMovingExistingGlyphs()
    {
        using var context = new GlyphContext();
        var keys = context.CreateKeys("ABCDEFGHIJKLMNOPQRSTUVWXYZ", 400);
        var first = context.Resolve(keys[0]);
        Assert.True(keys.Skip(1).Any(key => context.Resolve(key).TextureIndex != first.TextureIndex));
        Assert.Equal(first, context.Resolve(keys[0]));
    }

    [Fact]
    public void OversizedGlyphUsesAnExactPaddedTexture()
    {
        using var context = new GlyphContext();
        var glyph = context.Resolve(context.CreateKey("盘", 3000));

        Assert.Equal(glyph.Region.Width + 2, glyph.PageWidth);
        Assert.Equal(glyph.Region.Height + 2, glyph.PageHeight);
        Assert.Equal(TextureFormat.R8Unorm, context.Device.Textures[^1].Format);
    }

    [Fact]
    public void ForeignFontFaceFailsBeforeAllocatingGpuState()
    {
        using var context = new GlyphContext();
        using var foreign = new TextFontContext();
        var run = Assert.Single(Assert.Single(foreign.CreateLayout("A").Lines).GlyphRuns);
        var glyph = Assert.Single(run.Glyphs);
        var textureCount = context.Device.Textures.Count;
        var uploadCount = context.Device.Uploads.Count;

        Assert.Throws<ArgumentException>(() => context.Resources.Resolve(run.FontFace, glyph.GlyphId, 20));

        Assert.Equal(textureCount, context.Device.Textures.Count);
        Assert.Equal(uploadCount, context.Device.Uploads.Count);
    }

    [Fact]
    public void PendingGlyphPublishesWhenReadyAndRemainsFailedAfterLateFault()
    {
        using var context = new GlyphContext();
        var upload = new TestUploadHandle();
        context.Device.UploadHandle = upload;
        var key = context.CreateKey("A", 20);

        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        context.Table.SynchronizeFrame(0);
        Assert.Empty(context.Device.DescriptorSets[0].Updates);

        upload.SetReady();
        var ready = context.Resolve(key);
        context.Table.SynchronizeFrame(0);
        var update = Assert.Single(Assert.Single(context.Device.DescriptorSets[0].Updates));
        Assert.Equal(ready.TextureIndex, update.ArrayElement);

        var failure = new InvalidOperationException("glyph upload failed late");
        upload.SetFaulted(failure);
        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
    }

    [Fact]
    public void SynchronousUploadFailureIsCachedWithoutRetrying()
    {
        using var context = new GlyphContext();
        var failure = new InvalidOperationException("glyph upload failed");
        context.Device.UploadException = failure;
        var key = context.CreateKey("A", 20);

        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        context.Device.UploadException = null;
        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
    }

    [Fact]
    public void PageCreationFailurePropagatesWithoutUploading()
    {
        using var context = new GlyphContext();
        var failure = new InvalidOperationException("view creation failed");
        context.Device.ViewCreationException = failure;
        var key = context.CreateKey("A", 20);

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => context.Resolve(key)));
        Assert.DoesNotContain(context.Device.Uploads, upload => upload.Region is not null);
    }

    [Fact]
    public void DestroyRetiresPagesAfterBothFramesAndLeavesTableUsable()
    {
        using var context = new GlyphContext();
        var key = context.CreateKey("A", 20);
        var binding = context.Resolve(key);
        context.Table.SynchronizeFrame(0);
        context.Table.SynchronizeFrame(1);
        var view = context.Device.TextureViews[^1];

        context.Resources.Destroy();
        context.Resources.Destroy();
        Assert.False(view.IsDestroyed);
        context.Table.SynchronizeFrame(0);
        Assert.False(view.IsDestroyed);
        context.Table.SynchronizeFrame(1);
        Assert.True(view.IsDestroyed);
        Assert.True(view.Texture.IsDestroyed);
        Assert.Throws<ObjectDisposedException>(() => context.Resolve(key));

        var replacement = context.Device.CreateSampledView();
        Assert.True(context.Table.TryRegister(replacement, out var slot));
        Assert.Equal(binding.TextureIndex, slot.Index);
        context.Table.Retire(slot, () =>
        {
            replacement.Destroy();
            replacement.Texture.Destroy();
        });
    }

    [Fact]
    public void CapacityPendingGlyphCreatesItsPageAfterASlotRetires()
    {
        using var context = new GlyphContext();
        TextureSlot lastSlot = default;
        for (var index = 0; index < TextureTable.SlotCount; index++)
            Assert.True(context.Table.TryRegister(context.Device.TextureViews[0], out lastSlot));
        var key = context.CreateKey("A", 20);
        var textureCount = context.Device.Textures.Count;

        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        Assert.Null(context.Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));
        Assert.Equal(textureCount, context.Device.Textures.Count);

        context.Table.Retire(lastSlot, () => { });
        context.Table.SynchronizeFrame(0);
        context.Table.SynchronizeFrame(1);

        Assert.Equal(lastSlot.Index, context.Resolve(key).TextureIndex);
    }

    private static IEnumerable<byte> GetUploadBorder(byte[] data, TextureUploadRegion region)
    {
        var width = checked((int)region.Width);
        var height = checked((int)region.Height);
        for (var x = 0; x < width; x++)
        {
            yield return data[x];
            yield return data[(height - 1) * width + x];
        }

        for (var y = 1; y < height - 1; y++)
        {
            yield return data[y * width];
            yield return data[y * width + width - 1];
        }
    }

    private sealed class GlyphContext : IDisposable
    {
        private readonly TextFontContext _fonts = new();
        private readonly RenderResourcesContext _resources;

        internal GlyphContext()
        {
            _resources = new RenderResourcesContext(_fonts.FontManager);
        }

        internal GraphicsTestDevice Device => _resources.Device;
        internal TextureTable Table => _resources.Table;
        internal GlyphRenderResources Resources => _resources.Glyphs!;

        internal GlyphRenderBinding Resolve(GlyphRasterKey key) =>
            Assert.IsType<GlyphRenderBinding>(Resources.Resolve(key.FontFace, key.GlyphId, key.PixelSize));

        internal GlyphRasterKey CreateKey(string text, uint pixelSize) => Assert.Single(CreateKeys(text, pixelSize));

        internal IReadOnlyList<GlyphRasterKey> CreateKeys(string text, uint pixelSize)
        {
            var layout = _fonts.CreateLayout(text);
            return Assert.Single(layout.Lines).GlyphRuns.SelectMany(run => run.Glyphs.Select(glyph =>
                    new GlyphRasterKey(run.FontFace, pixelSize, glyph.GlyphId, GlyphRasterizationMode.Grayscale)))
                .ToArray();
        }

        public void Dispose()
        {
            _resources.Dispose();
            _fonts.Dispose();
        }
    }
}