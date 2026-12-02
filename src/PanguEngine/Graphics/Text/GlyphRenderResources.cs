using Microsoft.Extensions.Logging;

namespace PanguEngine.Graphics.Text;

/// <summary>Owns and reuses grayscale glyph rendering resources for resolved fonts.</summary>
/// <remarks>Queries and destruction must remain on the creating render thread.</remarks>
public sealed class GlyphRenderResources : GraphicsResource
{
    private static readonly Action<ILogger, uint, Exception?> LogGlyphUploadFailure = LoggerMessage.Define<uint>(
        LogLevel.Error,
        new EventId(2, nameof(LogGlyphUploadFailure)),
        "Glyph {GlyphId} upload failed; subsequent draws will be skipped");

    private readonly FontManager _fontManager;
    private readonly TextureTable _textureTable;
    private readonly GlyphAtlas _glyphAtlas;
    private readonly ILogger _logger = Log.CreateLogger<GlyphRenderResources>();
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly Dictionary<GlyphRasterKey, GlyphAtlasEntry> _entries = [];
    private readonly Dictionary<GlyphRasterKey, GlyphBitmap> _allocationPending = [];

    /// <summary>Creates glyph rendering resources using explicit font and texture dependencies.</summary>
    /// <param name="graphicsDevice">The graphics device.</param>
    /// <param name="fontManager">The borrowed CPU font manager.</param>
    /// <param name="textureTable">The borrowed table used to register glyph pages.</param>
    public GlyphRenderResources(
        GraphicsDevice graphicsDevice,
        FontManager fontManager,
        TextureTable textureTable)
    {
        fontManager.VerifyServiceAccess();
        _fontManager = fontManager;
        _textureTable = textureTable;
        _glyphAtlas = new GlyphAtlas(graphicsDevice, textureTable);
    }

    /// <summary>Resolves and publishes a glyph for the current draw preparation.</summary>
    /// <param name="fontFace">The resolved font face belonging to the font manager.</param>
    /// <param name="glyphId">The shaped glyph identifier.</param>
    /// <param name="pixelSize">The positive rasterization size in pixels.</param>
    /// <returns>A ready binding, or null for an empty, pending, unavailable or failed glyph.</returns>
    /// <remarks>Resolve again for each draw preparation to observe late upload failures.</remarks>
    public GlyphRenderBinding? Resolve(FontFace fontFace, uint glyphId, uint pixelSize)
    {
        ArgumentOutOfRangeException.ThrowIfZero(pixelSize);
        var key = new GlyphRasterKey(fontFace, pixelSize, glyphId, GlyphRasterizationMode.Grayscale);
        var entry = Resolve(key);
        if (entry is null || entry.IsEmpty)
            return null;
        if (entry.TryObserveUploadFailure(out var failure, out var firstObservation))
        {
            if (firstObservation)
                LogGlyphUploadFailure(_logger, glyphId, failure);
            return null;
        }

        if (!entry.IsUploadReady)
            return null;
        var page = entry.Page!;
        _textureTable.Publish(page.TextureSlot);
        return new GlyphRenderBinding(
            page.TextureIndex, page.Width, page.Height, entry.Region,
            entry.BearingX, entry.BearingY);
    }

    /// <summary>Retires owned glyph pages through their texture table.</summary>
    /// <remarks>Continue advancing the table, or close it after all GPU uses have ended.</remarks>
    public override void Destroy()
    {
        VerifyOwnerThread();
        if (IsDestroyed)
            return;
        MarkDestroyed();

        _glyphAtlas.Destroy();
        _entries.Clear();
        _allocationPending.Clear();
    }

    private GlyphAtlasEntry? Resolve(in GlyphRasterKey key)
    {
        VerifyOwnerThread();
        ObjectDisposedException.ThrowIf(IsDestroyed, this);
        if (_entries.TryGetValue(key, out var cached))
            return cached;

        if (!_allocationPending.TryGetValue(key, out var bitmap))
        {
            bitmap = _fontManager.Rasterize(
                key.FontFace,
                key.PixelSize,
                key.GlyphId,
                key.Mode);
            if (bitmap.Width == 0 || bitmap.Height == 0)
            {
                var empty = GlyphAtlasEntry.Empty(bitmap);
                _entries.Add(key, empty);
                return empty;
            }
        }

        var entry = _glyphAtlas.TryCreate(bitmap);
        if (entry is null)
        {
            _allocationPending[key] = bitmap;
            return null;
        }

        _allocationPending.Remove(key);
        _entries.Add(key, entry);
        return entry;
    }

    private void VerifyOwnerThread()
    {
        if (Thread.CurrentThread != _ownerThread)
            throw new InvalidOperationException("Glyph rendering resource access must remain on its owner thread.");
    }
}