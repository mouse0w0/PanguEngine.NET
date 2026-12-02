using System.Runtime.CompilerServices;
using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics;

public sealed class ImageRenderResourcesTests
{
    [Fact]
    public void ImagesAreMaterializedOncePerInstanceAndShareAtlasPages()
    {
        using var first = new RenderResourcesContext();
        using var second = new RenderResourcesContext();
        var image = CreateImage();
        var otherImage = CreateImage();

        var binding = Assert.IsType<ImageRenderBinding>(first.Images.Resolve(image));
        Assert.Equal(binding, Assert.IsType<ImageRenderBinding>(first.Images.Resolve(image)));
        var sharedPage = Assert.IsType<ImageRenderBinding>(first.Images.Resolve(otherImage));
        Assert.IsType<ImageRenderBinding>(second.Images.Resolve(image));

        Assert.Equal(binding.TextureIndex, sharedPage.TextureIndex);
        Assert.Equal(2, first.Device.Uploads.Count(upload => upload.Region is not null));
        Assert.Single(second.Device.Uploads.Where(upload => upload.Region is not null));
        GC.KeepAlive(image);
        GC.KeepAlive(otherImage);
    }

    [Fact]
    public void OversizedImageUsesStandaloneTextureRegion()
    {
        using var context = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[1025 * 4], 1025, 1);

        var binding = Assert.IsType<ImageRenderBinding>(context.Images.Resolve(image));

        Assert.Equal((1025u, 1u), (binding.TextureWidth, binding.TextureHeight));
        Assert.Equal(new ImageAtlasRegion(0, 0, 1025, 1), binding.Region);
        Assert.Single(context.Device.Uploads.Where(upload => upload.Texture.Width == 1025 && upload.Region is null));
        GC.KeepAlive(image);
    }

    [Fact]
    public void CollectedImagesReleaseRegionsOnlyWhenOwnerAdvancesFrames()
    {
        using var context = new RenderResourcesContext();
        var reference = ResolveUnrootedImage(context.Images, out var previous);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.False(reference.TryGetTarget(out _));

        context.Images.AdvanceFrame(0);
        context.Images.AdvanceFrame(1);
        var image = Image.FromRgba(new byte[1024 * 1024 * 4], 1024, 1024);
        var reused = Assert.IsType<ImageRenderBinding>(context.Images.Resolve(image));

        Assert.Equal(previous, reused);
        Assert.Single(context.Device.Uploads.Select(upload => upload.Texture).Where(texture => texture.Width == 1024)
            .Distinct());
        GC.KeepAlive(image);
    }

    [Fact]
    public void OperationsRequireTheOwnerThreadAndRejectClosedResources()
    {
        using var context = new RenderResourcesContext();
        var image = CreateImage();
        var failures = new Exception?[3];
        var thread = new Thread(() =>
        {
            failures[0] = Record.Exception(() => context.Images.Resolve(image));
            failures[1] = Record.Exception(() => context.Images.AdvanceFrame(0));
            failures[2] = Record.Exception(context.Images.Destroy);
        });
        thread.Start();
        thread.Join();
        Assert.All(failures, failure => Assert.IsType<InvalidOperationException>(failure));

        context.Images.Destroy();
        Assert.Throws<ObjectDisposedException>(() => context.Images.Resolve(image));
        Assert.Throws<ObjectDisposedException>(() => context.Images.AdvanceFrame(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1025)]
    public void DestroyRetiresResourcesAndLeavesBorrowedTableUsable(int width)
    {
        using var context = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[width * 4], width, 1);
        var binding = Assert.IsType<ImageRenderBinding>(context.Images.Resolve(image));
        context.Table.SynchronizeFrame(0);
        context.Table.SynchronizeFrame(1);
        var view = context.Device.TextureViews[1];

        context.Images.Destroy();
        context.Images.Destroy();
        Assert.False(view.IsDestroyed);
        context.Table.SynchronizeFrame(0);
        Assert.False(view.IsDestroyed);
        context.Table.SynchronizeFrame(1);
        Assert.True(view.IsDestroyed);
        Assert.True(view.Texture.IsDestroyed);
        Assert.False(context.Table.DescriptorSetLayout.IsDestroyed);

        var replacement = context.Device.CreateSampledView();
        Assert.True(context.Table.TryRegister(replacement, out var reused));
        Assert.Equal(binding.TextureIndex, reused.Index);
        context.Table.Retire(reused, () =>
        {
            replacement.Destroy();
            replacement.Texture.Destroy();
        });
        GC.KeepAlive(image);
    }

    [Theory]
    [InlineData(1024, 1024)]
    [InlineData(1025, 1)]
    public void RetiredViewDestructionFailureStopsBeforeBackingTextureAndRemainingResources(int width, int height)
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);
        var images = new ImageRenderResources(device, table);
        var first = Image.FromRgba(new byte[width * height * 4], width, height);
        var second = Image.FromRgba(new byte[width * height * 4], width, height);
        Assert.IsType<ImageRenderBinding>(images.Resolve(first));
        Assert.IsType<ImageRenderBinding>(images.Resolve(second));
        var firstView = device.TextureViews[1];
        var secondView = device.TextureViews[2];
        var expected = new InvalidOperationException("view destroy failed");
        firstView.DestroyException = expected;
        images.Destroy();

        var actual = Assert.Throws<InvalidOperationException>(table.Destroy);

        Assert.Same(expected, actual);
        Assert.False(firstView.Texture.IsDestroyed);
        Assert.False(secondView.IsDestroyed);
        Assert.False(secondView.Texture.IsDestroyed);
        Assert.All(device.Samplers, sampler => Assert.False(sampler.IsDestroyed));
        GC.KeepAlive(first);
        GC.KeepAlive(second);
    }

    [Fact]
    public void SynchronousUploadFailureIsCachedWithoutAffectingOtherImages()
    {
        using var context = new RenderResourcesContext();
        var failure = new InvalidOperationException("upload failed");
        context.Device.UploadException = failure;
        var image = CreateImage();

        Assert.Null(context.Images.Resolve(image));
        context.Device.UploadException = null;
        Assert.Null(context.Images.Resolve(image));

        var healthy = CreateImage();
        Assert.IsType<ImageRenderBinding>(context.Images.Resolve(healthy));
        Assert.Single(context.Device.TextureViews.Where(view => view.Width == 1024));
        context.Images.AdvanceFrame(0);
        context.Images.AdvanceFrame(1);
        GC.KeepAlive(image);
        GC.KeepAlive(healthy);
    }

    [Fact]
    public void PendingImagePublishesWhenReadyAndRemainsFailedAfterLateFault()
    {
        using var context = new RenderResourcesContext();
        var upload = new TestUploadHandle();
        context.Device.UploadHandle = upload;
        var image = CreateImage();

        Assert.Null(context.Images.Resolve(image));
        context.Table.SynchronizeFrame(0);
        Assert.Empty(context.Device.DescriptorSets[0].Updates);

        upload.SetReady();
        var binding = Assert.IsType<ImageRenderBinding>(context.Images.Resolve(image));
        context.Table.SynchronizeFrame(0);
        var update = Assert.Single(Assert.Single(context.Device.DescriptorSets[0].Updates));
        Assert.Equal(binding.TextureIndex, update.ArrayElement);

        var failure = new InvalidOperationException("late upload failure");
        upload.SetFaulted(failure);
        Assert.Null(context.Images.Resolve(image));
        Assert.Null(context.Images.Resolve(image));
        GC.KeepAlive(image);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Image> ResolveUnrootedImage(ImageRenderResources resources,
        out ImageRenderBinding binding)
    {
        var image = Image.FromRgba(new byte[1024 * 1024 * 4], 1024, 1024);
        binding = Assert.IsType<ImageRenderBinding>(resources.Resolve(image));
        return new WeakReference<Image>(image);
    }

    private static Image CreateImage() => Image.FromRgba(new byte[] { 1, 2, 3, 4 }, 1, 1);
}