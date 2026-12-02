using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;

namespace PanguEngine.Tests.UI;

internal sealed class RenderResourcesContext : IDisposable
{
    internal RenderResourcesContext(FontManager? fonts = null)
    {
        Table = new TextureTable(Device, 2);
        Images = new ImageRenderResources(Device, Table);
        if (fonts is not null)
            Glyphs = new GlyphRenderResources(Device, fonts, Table);
    }

    internal GraphicsTestDevice Device { get; } = new();
    internal TextureTable Table { get; }
    internal ImageRenderResources Images { get; }
    internal GlyphRenderResources? Glyphs { get; }

    public void Dispose()
    {
        Images.Destroy();
        Glyphs?.Destroy();
        Table.Destroy();
    }
}