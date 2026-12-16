using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.Windowing;

namespace PanguEngine.Client.UI.Scenes.Showcase;

/// <summary>Demonstrates draggable windows, topmost stacking and a modal dialog.</summary>
internal sealed class UiShowcaseWindows
{
    private readonly UIShowcaseMenu _menu;
    private readonly Dialog<bool> _dialog = new();

    private sealed class DemoWindow(int number) : Window
    {
        internal int Number { get; } = number;
    }

    private IEnumerable<DemoWindow> OpenWindows => _menu.OwnedWindows.OfType<DemoWindow>();

    internal UiShowcaseWindows(UIShowcaseMenu menu)
    {
        _menu = menu;
        var open = WindowButton("showcase-windows-open", "普通窗口", new SolidColorBrush(38, 83, 151),
            "拖动标题栏移动窗口，背景仍可操作。");
        var topMost = WindowButton("showcase-windows-topmost", "置顶窗口", new SolidColorBrush(22, 104, 90),
            "点击普通窗口，这个窗口仍在它上方。", topMost: true);

        var cancel = UiShowcaseWidgets.ActionButton("showcase-dialog-cancel", "取消", () => _dialog.Close(false));
        var confirm = UiShowcaseWidgets.ActionButton("showcase-dialog-confirm", "确定", () => _dialog.Close(true));
        confirm.Classes.Add("showcase-primary");
        SetContent(_dialog, "模态窗口", "showcase-dialog-close", new SolidColorBrush(96, 66, 150),
            UiShowcaseWidgets.Caption("关闭此窗口后，才能继续操作背景。"),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { cancel, confirm } });
        var modal = UiShowcaseWidgets.ActionButton("showcase-windows-modal", "打开模态窗口", async () =>
        {
            Place(_dialog);
            var result = _dialog.ShowModal(menu);
            cancel.Focus();
            var confirmed = await result;
            if (menu.IsOpen && open.IsEffectivelyVisible)
                menu.Shell.SetFeedback(confirmed ? "模态窗口：已确定" : "模态窗口：已取消");
        });

        Example = new UiShowcaseExample("窗口", "可重复打开普通窗口和置顶窗口。拖动标题栏比较层级，打开模态窗口后尝试操作背景。",
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { open, topMost, modal } });
    }

    internal UiShowcaseExample Example { get; }

    internal void Close()
    {
        _dialog.Close();
        foreach (var window in OpenWindows.ToArray())
            window.Close();
    }

    internal void FitToSurface()
    {
        foreach (var window in OpenWindows)
            Place(window, window.X, window.Y);
        if (_dialog.IsOpen)
            Place(_dialog, _dialog.X, _dialog.Y);
    }

    private Button WindowButton(string id, string title, SolidColorBrush accent, string message, bool topMost = false)
    {
        var closeId = topMost ? "showcase-topmost-close" : "showcase-window-close";
        return UiShowcaseWidgets.ActionButton(id, "打开" + title, () =>
        {
            var previous = OpenWindows.LastOrDefault(candidate => candidate.TopMost == topMost);
            var window = new DemoWindow((previous?.Number ?? 0) + 1) { TopMost = topMost };
            var name = $"{title} {window.Number}";
            SetContent(window, name, closeId, accent, UiShowcaseWidgets.Caption(message));
            Place(window);
            window.Show(_menu);
            _menu.Shell.SetFeedback($"{name} 已打开");
        });
    }

    private void Place(Window window, double x = double.NaN, double y = double.NaN)
    {
        var surface = _menu.Surface!.Bounds;
        var width = Math.Min(304, surface.Width);
        var height = Math.Min(window == _dialog ? 152 : 112, surface.Height);
        var maxX = surface.Width - width;
        var maxY = surface.Height - height;
        var autoX = double.IsNaN(x);
        var autoY = double.IsNaN(y);
        if (autoX || autoY)
        {
            var origin = window is DemoWindow demo ? Cascade(demo, maxX, maxY) : new Point(maxX / 2, maxY / 2);
            if (autoX) x = origin.X;
            if (autoY) y = origin.Y;
        }

        window.Width = width;
        window.Height = height;
        window.X = Math.Clamp(x, 0, maxX);
        window.Y = Math.Clamp(y, 0, maxY);
    }

    private static Point Cascade(DemoWindow window, double maxX, double maxY)
    {
        var index = window.Number - 1;
        var left = maxX / 2 - Math.Min(72, maxX / 4);
        var x = (left + index * 32) % (maxX + 1);
        var y = maxY / 2 + ((window.TopMost ? 76 : 20) + index * 36) % (maxY / 2 + 1);
        return new Point(window.TopMost ? maxX - x : x, y);
    }

    private void SetContent(Window window, string title, string closeId, SolidColorBrush accent,
        params UIElement[] content)
    {
        const double frameRadius = 8;
        const double borderWidth = 2;
        const double headerRadius = frameRadius - borderWidth;

        var close = UiShowcaseWidgets.ActionButton(closeId, "关闭", () =>
        {
            window.Close();
            if (window != _dialog)
                _menu.Shell.SetFeedback($"{title} 已关闭");
        });
        close.Padding = new Thickness(10, 2);
        DockPanel.SetDock(close, Dock.Right);
        var header = new DockPanel
        {
            Height = 44, Padding = new Thickness(6),
            CornerRadius = new CornerRadius(headerRadius, headerRadius, 0, 0),
            Children = { close, CreateDragHandle(window, title) }
        };
        header.Bind(Region.BackgroundProperty, window, Window.IsFocusedProperty,
            focused => focused ? accent : UiShowcaseWidgets.InactiveWindowChrome);
        DockPanel.SetDock(header, Dock.Top);
        var body = UiShowcaseWidgets.Column(content);
        body.Padding = new Thickness(12);
        UiShowcaseWidgets.SetWindowFrame(_menu, window, new DockPanel
        {
            Background = new SolidColorBrush(26, 32, 43), BorderThickness = new Thickness(borderWidth),
            CornerRadius = new CornerRadius(frameRadius), ClipToBounds = true, Children = { header, body }
        });
    }

    private Panel CreateDragHandle(Window window, string title)
    {
        var label = UiShowcaseWidgets.Label(title);
        label.Classes.Add("showcase-example-title");
        label.IsHitTestVisible = false;
        label.VerticalAlignment = VerticalAlignment.Center;
        var grip = new Panel { Cursor = CursorShape.ResizeAll, Padding = new Thickness(6, 0), Children = { label } };
        Point? grab = null;
        grip.PointerPressed += (_, args) =>
        {
            if (args.Button == MouseButton.Left)
                grab = args.WindowPosition;
        };
        grip.PointerMoved += (_, args) =>
        {
            if (grab is { } offset && window.OutputBounds is { } bounds)
                Place(window, bounds.X / window.Scale + args.WindowPosition.X - offset.X,
                    bounds.Y / window.Scale + args.WindowPosition.Y - offset.Y);
        };
        grip.PointerReleased += (_, args) =>
        {
            if (args.Button == MouseButton.Left)
                grab = null;
        };
        grip.PointerCanceled += (_, _) => grab = null;
        return grip;
    }
}
