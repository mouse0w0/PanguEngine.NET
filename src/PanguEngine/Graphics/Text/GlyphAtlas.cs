namespace PanguEngine.Graphics.Text;

internal sealed class GlyphAtlas
{
    private const uint PageSize = 1024;

    private readonly GraphicsDevice _graphicsDevice;
    private readonly TextureTable _textureTable;
    private readonly List<GlyphAtlasPage> _pages = [];

    internal GlyphAtlas(GraphicsDevice graphicsDevice, TextureTable textureTable)
    {
        _graphicsDevice = graphicsDevice;
        _textureTable = textureTable;
    }

    internal GlyphAtlasEntry? TryCreate(GlyphBitmap bitmap)
    {
        if (!TryAllocatePageRegion(bitmap, out var page, out var region))
            return null;

        var uploadRegion = TextureUploadRegion.Region2D(
            region.X - 1,
            region.Y - 1,
            region.Width + 2,
            region.Height + 2);
        var uploadData = AddTransparentPadding(bitmap);
        UploadHandle? upload = null;
        Exception? uploadFailure = null;
        try
        {
            upload = _graphicsDevice.UploadTexture(page.Texture, uploadData, uploadRegion);
        }
        catch (Exception exception)
        {
            uploadFailure = exception;
        }

        return new GlyphAtlasEntry(bitmap, page, region, upload, uploadFailure);
    }

    internal void Destroy()
    {
        for (var index = _pages.Count - 1; index >= 0; index--)
        {
            var page = _pages[index];
            _textureTable.Retire(page.TextureSlot, page.Destroy);
        }

        _pages.Clear();
    }

    private bool TryAllocatePageRegion(
        GlyphBitmap bitmap,
        out GlyphAtlasPage page,
        out GlyphAtlasRegion region)
    {
        var paddedWidth = checked((uint)bitmap.Width + 2);
        var paddedHeight = checked((uint)bitmap.Height + 2);
        var dedicated = paddedWidth > PageSize || paddedHeight > PageSize;

        if (!dedicated)
        {
            foreach (var existing in _pages)
            {
                if (!existing.IsDedicated && existing.TryAllocate(
                        (uint)bitmap.Width,
                        (uint)bitmap.Height,
                        out region))
                {
                    page = existing;
                    return true;
                }
            }
        }

        if (!_textureTable.HasFreeSlot)
        {
            page = null!;
            region = default;
            return false;
        }

        page = CreatePage(
            dedicated ? paddedWidth : PageSize,
            dedicated ? paddedHeight : PageSize,
            dedicated);
        if (!page.TryAllocate((uint)bitmap.Width, (uint)bitmap.Height, out region))
            throw new InvalidOperationException("A newly created glyph atlas page could not fit its glyph.");
        return true;
    }

    private GlyphAtlasPage CreatePage(uint width, uint height, bool dedicated)
    {
        var texture = _graphicsDevice.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8Unorm,
            Width = width,
            Height = height,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
        });
        var view = _graphicsDevice.CreateTextureView(
            texture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        if (!_textureTable.TryRegister(view, out var textureSlot))
            throw new InvalidOperationException("The texture table had no slot for a glyph atlas page.");

        var page = new GlyphAtlasPage(
            width,
            height,
            dedicated,
            texture,
            view,
            textureSlot);
        _pages.Add(page);
        return page;
    }

    private static byte[] AddTransparentPadding(GlyphBitmap bitmap)
    {
        var paddedWidth = checked(bitmap.Width + 2);
        var padded = new byte[checked(paddedWidth * (bitmap.Height + 2))];
        for (var row = 0; row < bitmap.Height; row++)
        {
            bitmap.Pixels.Span.Slice(row * bitmap.Width, bitmap.Width).CopyTo(
                padded.AsSpan((row + 1) * paddedWidth + 1, bitmap.Width));
        }

        return padded;
    }
}

internal sealed class GlyphAtlasPage(
    uint width,
    uint height,
    bool isDedicated,
    Texture texture,
    TextureView textureView,
    TextureSlot textureSlot) : GraphicsResource
{
    private readonly GlyphAtlasAllocator _allocator = new(width, height);

    internal uint Width { get; } = width;
    internal uint Height { get; } = height;
    internal bool IsDedicated { get; } = isDedicated;
    internal Texture Texture { get; } = texture;
    internal TextureView TextureView { get; } = textureView;
    internal TextureSlot TextureSlot { get; } = textureSlot;
    internal uint TextureIndex => TextureSlot.Index;

    internal bool TryAllocate(uint width, uint height, out GlyphAtlasRegion region) =>
        _allocator.TryAllocate(width, height, out region);

    public override void Destroy()
    {
        if (IsDestroyed)
            return;
        MarkDestroyed();

        TextureView.Destroy();
        Texture.Destroy();
    }
}

internal sealed class GlyphAtlasEntry
{
    private readonly UploadHandle? _upload;
    private Exception? _uploadFailure;
    private bool _failureObserved;

    internal GlyphAtlasEntry(
        GlyphBitmap bitmap,
        GlyphAtlasPage page,
        GlyphAtlasRegion region,
        UploadHandle? upload,
        Exception? uploadFailure)
    {
        BearingX = bitmap.Left;
        BearingY = bitmap.Top;
        Page = page;
        Region = region;
        _upload = upload;
        _uploadFailure = uploadFailure;
    }

    private GlyphAtlasEntry(GlyphBitmap bitmap)
    {
        BearingX = bitmap.Left;
        BearingY = bitmap.Top;
        IsEmpty = true;
    }

    internal int BearingX { get; }
    internal int BearingY { get; }
    internal GlyphAtlasPage? Page { get; }
    internal GlyphAtlasRegion Region { get; }
    internal bool IsEmpty { get; }

    internal bool IsUploadReady =>
        _uploadFailure is null &&
        _upload is not null &&
        !_upload.IsFaulted &&
        _upload.IsReady;

    internal static GlyphAtlasEntry Empty(GlyphBitmap bitmap) => new(bitmap);

    internal bool TryObserveUploadFailure(
        out Exception? failure,
        out bool firstObservation)
    {
        if (_uploadFailure is null && _upload?.IsFaulted == true)
        {
            _uploadFailure = _upload.Exception ?? new InvalidOperationException(
                "The glyph texture upload faulted without reporting an exception.");
        }

        failure = _uploadFailure;
        if (failure is null)
        {
            firstObservation = false;
            return false;
        }

        firstObservation = !_failureObserved;
        _failureObserved = true;
        return true;
    }
}