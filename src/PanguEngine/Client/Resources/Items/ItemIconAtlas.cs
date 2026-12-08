using PanguEngine.Graphics;

namespace PanguEngine.Client.Resources.Items;

/// <summary>Owns atlas pages and safely reusable regions for rendered item icons.</summary>
internal sealed class ItemIconAtlas(GraphicsDevice device, TextureTable textureTable)
{
    private const uint PageSize = 1024;
    private readonly List<Page> _pages = [];
    private readonly List<RetiringRegion> _retiringRegions = [];

    /// <summary>Allocates an icon region, filling existing pages before adding another page.</summary>
    internal Entry Allocate(int size)
    {
        var extent = checked((uint)size);
        if (extent > device.MaxTextureDimension2D)
            throw new NotSupportedException("The item icon exceeds the device texture size limit.");
        foreach (var page in _pages)
        {
            if (!page.TryAllocate(extent, out var region))
                continue;
            page.ActiveRegionCount++;
            return new Entry(page, region);
        }

        if (!textureTable.HasFreeSlot)
            throw new InvalidOperationException("The texture table has no free slot for an item atlas page.");
        var newPage = CreatePage(Math.Max(PageSize, extent));
        if (!newPage.TryAllocate(extent, out var newRegion))
            throw new InvalidOperationException("A new item atlas page could not fit its requested region.");
        newPage.ActiveRegionCount++;
        return new Entry(newPage, newRegion);
    }

    /// <summary>Retires a region after its last owner releases it.</summary>
    internal void Retire(Entry entry)
    {
        entry.Page.ActiveRegionCount--;
        entry.Page.RetiringRegionCount++;
        _retiringRegions.Add(new RetiringRegion(entry, textureTable.AllFramesMask));
    }

    /// <summary>Advances region retirement for a frame slot whose prior GPU work has finished.</summary>
    internal void AdvanceFrame(uint frameSlot)
    {
        var remainingFramesMask = (byte)(byte.MaxValue ^ (1 << checked((int)frameSlot)));
        for (var index = _retiringRegions.Count - 1; index >= 0; index--)
        {
            var retirement = _retiringRegions[index];
            retirement.PendingFrames &= remainingFramesMask;
            if (retirement.PendingFrames != 0)
                continue;
            retirement.Entry.Page.Free(retirement.Entry.Region);
            retirement.Entry.Page.RetiringRegionCount--;
            _retiringRegions.RemoveAt(index);
        }

        for (var index = _pages.Count - 1; index >= 0; index--)
        {
            var page = _pages[index];
            if (page.ActiveRegionCount != 0 || page.RetiringRegionCount != 0)
                continue;
            _pages.RemoveAt(index);
            textureTable.Retire(page.Slot, page.Destroy);
        }
    }

    /// <summary>Retires all remaining pages without destroying the borrowed texture table.</summary>
    internal void Destroy()
    {
        foreach (var page in _pages)
            textureTable.Retire(page.Slot, page.Destroy);
        _pages.Clear();
        _retiringRegions.Clear();
    }

    private Page CreatePage(uint size)
    {
        var texture = device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8B8A8Srgb,
            Width = size, Height = size, Depth = 1, MipLevels = 1, ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.ColorAttachment
        });
        var view = device.CreateTextureView(texture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        textureTable.TryRegister(view, out var slot);
        textureTable.Publish(slot);
        var page = new Page(texture, view, slot);
        _pages.Add(page);
        return page;
    }

    internal sealed class Entry(Page page, AtlasRegion region)
    {
        internal Page Page { get; } = page;
        internal AtlasRegion Region { get; } = region;
        internal TextureBinding Binding => new(Page.Slot.Index, Page.Texture.Width, Page.Texture.Height, Region);
    }

    internal sealed class Page(Texture texture, TextureView view, TextureSlot slot)
    {
        private readonly GuillotineAtlasAllocator _allocator = new(texture.Width, texture.Height);

        internal Texture Texture { get; } = texture;
        internal TextureView TextureView { get; } = view;
        internal TextureSlot Slot { get; } = slot;
        internal int ActiveRegionCount { get; set; }
        internal int RetiringRegionCount { get; set; }
        internal bool IsInitialized { get; set; }

        internal bool TryAllocate(uint size, out AtlasRegion region) => _allocator.TryAllocate(size, size, out region);
        internal void Free(AtlasRegion region) => _allocator.Free(region);

        internal void Destroy()
        {
            TextureView.Destroy();
            Texture.Destroy();
        }
    }

    private sealed class RetiringRegion(Entry entry, byte pendingFrames)
    {
        internal Entry Entry { get; } = entry;
        internal byte PendingFrames { get; set; } = pendingFrames;
    }
}