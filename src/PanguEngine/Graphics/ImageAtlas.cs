namespace PanguEngine.Graphics;

internal sealed class ImageAtlas
{
    internal const uint PageSize = 1024;

    private readonly GraphicsDevice _graphicsDevice;
    private readonly TextureTable _textureTable;
    private readonly List<ImageAtlasPage> _pages = [];
    private readonly List<RetiringRegion> _retiringRegions = [];
    private ulong _nextPageId;

    internal ImageAtlas(GraphicsDevice graphicsDevice, TextureTable textureTable)
    {
        _graphicsDevice = graphicsDevice;
        _textureTable = textureTable;
    }

    internal ImageAtlasEntry? TryCreate(Image image)
    {
        var width = checked((uint)image.PixelWidth);
        var height = checked((uint)image.PixelHeight);
        foreach (var page in _pages)
        {
            if (page.TryAllocate(width, height, out var region))
                return Upload(image, page, region);
        }

        if (!_textureTable.HasFreeSlot)
            return null;

        var newPage = CreatePage();
        if (newPage is null)
            return null;
        if (!newPage.TryAllocate(width, height, out var newRegion))
            throw new InvalidOperationException("A new image atlas page could not fit an admitted image.");
        return Upload(image, newPage, newRegion);
    }

    internal void Retire(ImageAtlasEntry entry)
    {
        if (entry.IsRetired)
            return;
        entry.IsRetired = true;
        entry.Page.ActiveRegionCount--;
        entry.Page.RetiringRegionCount++;
        _retiringRegions.Add(new RetiringRegion(
            entry,
            new bool[_textureTable.FrameSlotCount]));
        Array.Fill(_retiringRegions[^1].PendingFrames, true);
    }

    internal void AdvanceFrame(uint frameSlot)
    {
        var frameIndex = checked((int)frameSlot);
        for (var index = _retiringRegions.Count - 1; index >= 0; index--)
        {
            var retirement = _retiringRegions[index];
            retirement.PendingFrames[frameIndex] = false;
            if (retirement.PendingFrames.Contains(true) ||
                retirement.Entry.Upload is { IsCompleted: false })
            {
                continue;
            }

            var page = retirement.Entry.Page;
            page.Free(retirement.Entry.Region);
            page.RetiringRegionCount--;
            _retiringRegions.RemoveAt(index);
        }

        RetireExtraEmptyPages();
    }

    internal void Destroy()
    {
        for (var index = _pages.Count - 1; index >= 0; index--)
        {
            var page = _pages[index];
            _textureTable.Retire(page.TextureSlot, page.Destroy);
        }

        _pages.Clear();
        _retiringRegions.Clear();
    }

    private ImageAtlasPage? CreatePage()
    {
        var texture = _graphicsDevice.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8B8A8Srgb,
            Width = PageSize,
            Height = PageSize,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
        });
        TextureView view;
        try
        {
            view = _graphicsDevice.CreateTextureView(
                texture,
                new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        }
        catch
        {
            texture.Destroy();
            throw;
        }

        if (!_textureTable.TryRegister(view, out var textureSlot))
        {
            view.Destroy();
            texture.Destroy();
            return null;
        }

        var page = new ImageAtlasPage(++_nextPageId, texture, view, textureSlot);
        _pages.Add(page);
        return page;
    }

    private ImageAtlasEntry Upload(
        Image image,
        ImageAtlasPage page,
        ImageAtlasRegion region)
    {
        page.ActiveRegionCount++;
        UploadHandle? upload = null;
        Exception? uploadFailure = null;
        try
        {
            upload = _graphicsDevice.UploadTexture(
                page.Texture,
                image.Pixels.Span,
                TextureUploadRegion.Region2D(region.X, region.Y, region.Width, region.Height));
        }
        catch (Exception exception)
        {
            uploadFailure = exception;
        }

        return new ImageAtlasEntry(this, _textureTable, page, region, upload, uploadFailure);
    }

    private void RetireExtraEmptyPages()
    {
        var emptyPages = _pages
            .Where(page => page.ActiveRegionCount == 0 && page.RetiringRegionCount == 0)
            .OrderBy(page => page.Id)
            .ToArray();
        for (var index = 1; index < emptyPages.Length; index++)
        {
            var page = emptyPages[index];
            _pages.Remove(page);
            _textureTable.Retire(page.TextureSlot, page.Destroy);
        }
    }

    private sealed class RetiringRegion(ImageAtlasEntry entry, bool[] pendingFrames)
    {
        internal ImageAtlasEntry Entry { get; } = entry;
        internal bool[] PendingFrames { get; } = pendingFrames;
    }
}

internal sealed class ImageAtlasPage(
    ulong id,
    Texture texture,
    TextureView textureView,
    TextureSlot textureSlot)
{
    private readonly ImageAtlasAllocator _allocator = new(ImageAtlas.PageSize, ImageAtlas.PageSize);
    private bool _destroyed;

    internal ulong Id { get; } = id;
    internal Texture Texture { get; } = texture;
    internal TextureView TextureView { get; } = textureView;
    internal TextureSlot TextureSlot { get; } = textureSlot;
    internal int ActiveRegionCount { get; set; }
    internal int RetiringRegionCount { get; set; }

    internal bool TryAllocate(uint width, uint height, out ImageAtlasRegion region) =>
        _allocator.TryAllocate(width, height, out region);

    internal void Free(ImageAtlasRegion region) => _allocator.Free(region);

    internal void Destroy()
    {
        if (_destroyed)
            return;
        _destroyed = true;

        TextureView.Destroy();
        Texture.Destroy();
    }
}

internal sealed class ImageAtlasEntry : IImageGpuResourceState
{
    private readonly ImageAtlas _atlas;
    private readonly TextureTable _textureTable;
    private Exception? _uploadFailure;
    private bool _uploadFailureObserved;

    internal ImageAtlasEntry(
        ImageAtlas atlas,
        TextureTable textureTable,
        ImageAtlasPage page,
        ImageAtlasRegion region,
        UploadHandle? upload,
        Exception? uploadFailure)
    {
        _atlas = atlas;
        _textureTable = textureTable;
        Page = page;
        Region = region;
        Upload = upload;
        _uploadFailure = uploadFailure;
    }

    public ulong ResourceId { get; set; }
    public bool IsUploadReady => _uploadFailure is null && Upload?.IsReady == true;

    public ImageRenderBinding Binding => new(
        Page.TextureSlot.Index, Page.Texture.Width, Page.Texture.Height, Region);

    internal ImageAtlasPage Page { get; }
    internal UploadHandle? Upload { get; }
    internal ImageAtlasRegion Region { get; }
    internal bool IsRetired { get; set; }

    public bool TryObserveUploadFailure(out Exception? failure, out bool firstObservation)
    {
        failure = UploadFailure;
        firstObservation = failure is not null && !_uploadFailureObserved;
        if (firstObservation)
            _uploadFailureObserved = true;
        return failure is not null;
    }

    public void Publish() => _textureTable.Publish(Page.TextureSlot);

    public void Retire() => _atlas.Retire(this);

    private Exception? UploadFailure
    {
        get
        {
            if (_uploadFailure is null && Upload?.IsFaulted == true)
            {
                _uploadFailure = Upload.Exception ?? new InvalidOperationException(
                    "The image atlas upload faulted without reporting an exception.");
            }

            return _uploadFailure;
        }
    }
}