using PanguEngine.Client.Resources.Items;
using PanguEngine.Client.UI.Controls;
using PanguEngine.Tests.UI;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using PanguEngine.World.Items;

namespace PanguEngine.Tests.Client.Resources;

[Collection(UIToolkitCollection.Name)]
public sealed class ItemViewTests
{
    [Fact]
    [UIThreadTest]
    public void PendingTextureCanBePublishedAndResolvedFromTheSameDrawCommands()
    {
        var cache = new ItemIconCache();
        var view = new ItemView(cache) { Item = BuiltinItems.Dirt, Width = 64, Height = 64 };
        var scene = new UIScene(view) { Scale = 1 };
        scene.Open();
        try
        {
            scene.PrepareFrame(new Size(64, 64));
            var commands = scene.CreateDrawCommandList();
            var builder = new DrawBuilder();
            using var resources = new ItemAtlasContext();
            var requests = new List<ItemIconCache.Entry>();
            cache.CollectRequests(requests);
            Assert.Empty(requests);

            builder.Build(commands, 64, 64);

            Assert.Equal(0, builder.IndexCount);
            cache.CollectRequests(requests);
            var request = Assert.Single(requests);
            Assert.Equal(64, request.RequestedResolution);
            var icon = resources.Atlas.Allocate(64);
            cache.Publish(request, icon);

            builder.Build(commands, 64, 64);

            Assert.Equal(6, builder.IndexCount);
            var binding = icon.Binding;
            Assert.Equal(binding.TextureIndex, builder.Vertices[0].TextureIndex);
            Assert.Single(resources.Device.Uploads);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void DrawCommandsRecordedBeforeSceneCloseDoNotResolveRetiredRegion()
    {
        var cache = new ItemIconCache();
        var scene = new UIScene(new ItemView(cache) { Item = BuiltinItems.Stone, Width = 64, Height = 64 });
        scene.Open();
        try
        {
            scene.PrepareFrame(new Size(64, 64));
            var commands = scene.CreateDrawCommandList();
            var source = Assert.Single(commands.OfType<DrawTextureCommand>()).Source;
            var builder = new DrawBuilder();
            using var resources = new ItemAtlasContext();
            builder.Build(commands, 64, 64);
            var requests = new List<ItemIconCache.Entry>();
            cache.CollectRequests(requests);
            var icon = resources.Atlas.Allocate(64);
            cache.Publish(Assert.Single(requests), icon);
            cache.IconRetired += resources.Atlas.Retire;

            scene.Close();
            Assert.Null(source.Resolve(64, 64));
            builder.Build(commands, 64, 64);

            Assert.Equal(0, builder.IndexCount);
            Assert.Single(resources.Device.Uploads);
        }
        finally
        {
            if (scene.IsOpen)
                scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void ViewCrossingWindowEdgeShowsOnlyVisibleHalfOfImage()
    {
        var cache = new ItemIconCache();
        var item = new Item();
        var view = new ItemView(cache) { Item = item, Width = 64, Height = 64 };
        Canvas.SetLeft(view, -32);
        var canvas = new Canvas();
        canvas.Children.Add(view);
        var scene = new UIScene(canvas) { Scale = 1 };
        scene.Open();
        try
        {
            var entry = cache.Acquire(item);
            using var resources = new ItemAtlasContext();
            var icon = resources.Atlas.Allocate(64);
            cache.Publish(entry, icon);
            cache.Release(entry);
            scene.PrepareFrame(new Size(64, 64));
            var builder = new DrawBuilder();

            builder.Build(scene.CreateDrawCommandList(), 64, 64);

            Assert.Equal(0f, builder.Vertices[0].X);
            Assert.Equal(32f, builder.Vertices[2].X);
            Assert.Equal(32f / 1024, builder.Vertices[0].U);
            Assert.Equal(64f / 1024, builder.Vertices[2].U);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void HiddenMountedViewProtectsImageBeforeItsFirstDraw()
    {
        var cache = new ItemIconCache();
        var item = new Item();
        var first = new ItemView(cache) { Item = item };
        var hidden = new ItemView(cache) { Visibility = Visibility.Hidden };
        var root = new Panel();
        root.Children.Add(first);
        root.Children.Add(hidden);
        var scene = new UIScene(root);
        using var resources = new ItemAtlasContext();
        var retired = new List<ItemIconAtlas.Entry>();
        cache.IconRetired += retired.Add;
        scene.Open();
        try
        {
            var entry = cache.Acquire(item);
            var requests = new List<ItemIconCache.Entry>();
            cache.CollectRequests(requests);
            Assert.Empty(requests);
            var icon = resources.Atlas.Allocate(32);
            cache.Publish(entry, icon);
            cache.Release(entry);

            hidden.Item = item;
            first.Item = null;

            Assert.Empty(retired);
            root.Children.Remove(hidden);
            Assert.Same(icon, Assert.Single(retired));
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void ClosingAndReopeningSceneReleasesAndRestoresProtection()
    {
        var cache = new ItemIconCache();
        var item = new Item();
        var scene = new UIScene(new ItemView(cache) { Item = item });
        using var resources = new ItemAtlasContext();
        var retired = new List<ItemIconAtlas.Entry>();
        cache.IconRetired += retired.Add;
        for (var cycle = 0; cycle < 2; cycle++)
        {
            scene.Open();
            try
            {
                var entry = cache.Acquire(item);
                cache.Publish(entry, resources.Atlas.Allocate(32));
                cache.Release(entry);
                Assert.Equal(cycle, retired.Count);
            }
            finally
            {
                scene.Close();
            }

            Assert.Equal(cycle + 1, retired.Count);
        }
    }
}