using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;

namespace PanguEngine.Tests.UI;

internal class UIToolkitTestContext : IDisposable
{
    private readonly WindowManager _windows;
    private readonly double _originalScale = UIToolkit.DefaultScale;
    private readonly int _originalWheelScrollLines = UIToolkit.WheelScrollLines;

    internal UIToolkitTestContext()
        : this(NullLogger.Instance)
    {
    }

    internal UIToolkitTestContext(ILogger logger)
    {
        Logger = logger;
        LayoutEngine = new TextLayoutEngine(FontManager);
        UIToolkit.Initialize(FontManager, LayoutEngine, Clipboard, Logger, 1, 3);
        _windows = UIToolkit.WindowManager;
    }

    internal FontManager FontManager { get; } = new();
    internal TextLayoutEngine LayoutEngine { get; }
    internal MemoryClipboard Clipboard { get; } = new();
    internal ILogger Logger { get; }

    public void Dispose()
    {
        if (_windows.Surface is not null)
            _windows.DetachSurface();
        UIToolkit.Shutdown();
        FontManager.Destroy();
        Clipboard.Destroy();
        UIToolkit.DefaultScale = _originalScale;
        UIToolkit.WheelScrollLines = _originalWheelScrollLines;
    }
}
