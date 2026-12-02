using PanguEngine.Graphics.Text;

namespace PanguEngine.Tests.UI;

internal sealed class TextFontContext : IDisposable
{
    private static readonly string FontPath = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "Fonts",
        "SourceHanSansCN-Regular.otf");

    private readonly TextLayoutEngine _layoutEngine;
    private readonly Font _font;

    internal TextFontContext()
    {
        using var stream = File.OpenRead(FontPath);
        _font = Assert.Single(FontManager.Register(stream, 0));
        FontManager.DefaultFont = _font;
        _layoutEngine = new TextLayoutEngine(FontManager);
    }

    internal FontManager FontManager { get; } = new();

    internal TextLayout CreateLayout(string text) =>
        _layoutEngine.Layout(new TextLayoutRequest(
            text,
            _font,
            16,
            double.PositiveInfinity,
            1,
            TextWrapping.NoWrap,
            TextAlignment.Left));

    public void Dispose() => FontManager.Destroy();
}