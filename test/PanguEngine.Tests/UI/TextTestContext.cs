using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;

namespace PanguEngine.Tests.UI;

internal sealed class TextTestContext : IDisposable
{
    private const string SourceFamily = "Source Han Sans CN";
    private readonly WindowManager _windows;
    private readonly double _originalScale = UIToolkit.DefaultScale;
    private readonly int _originalWheelScrollLines = UIToolkit.WheelScrollLines;

    private static readonly string FontPath = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "Fonts",
        "SourceHanSansCN-Regular.otf");

    internal TextTestContext()
        : this(NullLogger.Instance)
    {
    }

    internal TextTestContext(ILogger logger)
    {
        Logger = logger;
        TextServices.Initialize();
        using var stream = File.OpenRead(FontPath);
        var font = Assert.Single(FontManager.Register(stream, 0));
        FontManager.DefaultFont = font;
        DefaultFace = FontManager.Match(font);
        UIToolkit.Initialize(FontManager, LayoutEngine, Clipboard, Logger, 1, 3);
        _windows = UIToolkit.WindowManager;
    }

    internal FontManager FontManager => TextServices.FontManager;
    internal TextLayoutEngine LayoutEngine => TextServices.TextLayoutEngine;
    internal FontFace DefaultFace { get; }
    internal MemoryClipboard Clipboard { get; } = new();
    internal ILogger Logger { get; }

    internal Font RegisterAlias(string familyName = "Testxx Han Sans CN")
    {
        var data = File.ReadAllBytes(FontPath);
        var source = Encoding.BigEndianUnicode.GetBytes(SourceFamily);
        var target = Encoding.BigEndianUnicode.GetBytes(familyName);
        Assert.Equal(source.Length, target.Length);
        var replacements = 0;
        for (var index = 0; index <= data.Length - source.Length; index++)
        {
            if (!data.AsSpan(index, source.Length).SequenceEqual(source))
                continue;
            target.CopyTo(data, index);
            replacements++;
            index += source.Length - 1;
        }

        Assert.NotEqual(0, replacements);

        using var stream = new MemoryStream(data, writable: false);
        return Assert.Single(FontManager.Register(stream, 0));
    }

    public void Dispose()
    {
        if (_windows.Surface is not null)
            _windows.DetachSurface();
        UIToolkit.Shutdown();
        TextServices.Shutdown();
        Clipboard.Destroy();
        UIToolkit.DefaultScale = _originalScale;
        UIToolkit.WheelScrollLines = _originalWheelScrollLines;
    }
}