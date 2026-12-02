using PanguEngine.Graphics.Text;

namespace PanguEngine.Graphics;

/// <summary>Provides shared rendering resources for the active presentation host.</summary>
/// <remarks>Resource operations follow the host's render thread and frame cycle.</remarks>
public static class RenderServices
{
    private static TextureTable? _textureTable;
    private static ImageRenderResources? _images;
    private static GlyphRenderResources? _glyphs;

    /// <summary>Gets the shared indexed texture bindings.</summary>
    public static TextureTable TextureTable => _textureTable ?? throw new InvalidOperationException(
        "Render services have not been initialized.");

    /// <summary>Gets the shared rendering resources for image sources.</summary>
    public static ImageRenderResources Images => _images ?? throw new InvalidOperationException(
        "Render services have not been initialized.");

    /// <summary>Gets the shared glyph rendering resources.</summary>
    /// <exception cref="InvalidOperationException">Services are uninitialized or no font manager was configured.</exception>
    public static GlyphRenderResources Glyphs => _glyphs ?? throw new InvalidOperationException(
        "Render services have not been initialized with a font manager.");

    internal static void Initialize(
        GraphicsDevice device,
        uint frameSlotCount,
        FontManager? fontManager = null)
    {
        if (_textureTable is not null)
            throw new InvalidOperationException("Render services are already initialized.");

        _textureTable = new TextureTable(device, frameSlotCount);
        _images = new ImageRenderResources(device, _textureTable);
        if (fontManager is not null)
            _glyphs = new GlyphRenderResources(device, fontManager, _textureTable);
    }

    internal static void PrepareFrame(uint frameSlot)
    {
        Images.AdvanceFrame(frameSlot);
        TextureTable.SynchronizeFrame(frameSlot);
    }

    internal static void SynchronizeAfterBuild(uint frameSlot)
    {
        Images.AdvanceFrame(frameSlot);
        TextureTable.SynchronizeFrame(frameSlot);
    }

    internal static void Shutdown()
    {
        _images?.Destroy();
        _glyphs?.Destroy();
        _textureTable?.Destroy();
        _glyphs = null;
        _images = null;
        _textureTable = null;
    }
}