using PanguEngine.Client.Resources.Items;
using PanguEngine.Graphics;
using PanguEngine.World.Items;

namespace PanguEngine.Tests.Client.Resources;

public sealed class ItemIconCacheTests
{
    [Fact]
    public void SharedReferencesProtectIconUntilLastRelease()
    {
        using var context = new ItemAtlasContext();
        var cache = new ItemIconCache();
        var retired = new List<ItemIconAtlas.Entry>();
        cache.IconRetired += retired.Add;
        var first = cache.Acquire(new Item());
        var second = cache.Acquire(first.Item);
        var icon = context.Atlas.Allocate(32);
        cache.Publish(first, icon);

        cache.Release(first);

        Assert.Same(first, second);
        Assert.Same(icon, second.Icon);
        Assert.Empty(retired);
        cache.Release(second);
        Assert.Same(icon, Assert.Single(retired));
        Assert.Null(cache.Resolve(first, 32));
        Assert.NotSame(first, cache.Acquire(first.Item));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetainedSourceAfterReleaseOrClearDoesNotRequestResolution(bool clear)
    {
        using var context = new ItemAtlasContext();
        var cache = new ItemIconCache();
        var entry = cache.Acquire(new Item());
        cache.Resolve(entry, 32);
        cache.Publish(entry, context.Atlas.Allocate(32));
        if (clear)
            cache.Clear();
        else
            cache.Release(entry);
        var replacement = cache.Acquire(entry.Item);

        Assert.Null(((ITextureSource)entry).Resolve(1_073_741_825, 32));

        Assert.Equal(32, entry.RequestedResolution);
        Assert.Equal(0, replacement.RequestedResolution);
        var requests = new List<ItemIconCache.Entry>();
        cache.CollectRequests(requests);
        Assert.Empty(requests);
    }

    [Fact]
    public void LastReleaseRemovesPendingRequest()
    {
        var cache = new ItemIconCache();
        var entry = cache.Acquire(new Item());
        cache.Resolve(entry, 64);
        cache.Release(entry);

        var requests = new List<ItemIconCache.Entry>();
        cache.CollectRequests(requests);

        Assert.Empty(requests);
        Assert.NotSame(entry, cache.Acquire(entry.Item));
    }

    [Fact]
    public void UpgradeRetiresOldRegionAndKeepsLargerResolution()
    {
        using var context = new ItemAtlasContext();
        var cache = new ItemIconCache();
        var retired = new List<ItemIconAtlas.Entry>();
        cache.IconRetired += retired.Add;
        var entry = cache.Acquire(new Item());
        var icon = context.Atlas.Allocate(32);
        cache.Publish(entry, icon);

        Assert.Equal(icon.Binding, Assert.IsType<TextureBinding>(cache.Resolve(entry, 96)));
        Assert.Equal(128, entry.RequestedResolution);
        cache.Publish(entry, context.Atlas.Allocate(128));
        cache.Resolve(entry, 16);

        Assert.Same(icon, Assert.Single(retired));
        Assert.Equal(128u, entry.Icon!.Region.Width);
        Assert.Equal(128, entry.RequestedResolution);
    }
}