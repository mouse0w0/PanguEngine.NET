using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.Windowing;

namespace PanguEngine.Client.UI.Scenes.Showcase;

/// <summary>Demonstrates draggable windows, topmost stacking, a modal dialog and nested popups.</summary>
internal sealed class UiShowcaseWindows
{
    private static readonly SolidColorBrush InactiveChrome = new(56, 68, 88);
    private static readonly SolidColorBrush FocusedBorder = new(139, 202, 255);

    private readonly UIShowcaseMenu _menu;
    private readonly Dialog<bool> _dialog = new();
    private readonly Popup _popup = new();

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

        var first = Option("showcase-popup-first", "选项一");
        var third = Option("showcase-popup-third", "选项三");
        var submenu = new Popup();
        SetFrame(submenu, UiShowcaseWidgets.Preview(third, Option("showcase-popup-fourth", "选项四")));
        var more = new Button { StyleId = "showcase-popup-more", Content = "更多选项  ›" };
        more.Click += (_, _) => submenu.Show(more, third);
        SetFrame(_popup, UiShowcaseWidgets.Preview(first, Option("showcase-popup-second", "选项二"), more));
        var openPopup = new Button { StyleId = "showcase-windows-popup", Content = "打开弹出窗口" };
        openPopup.Click += (_, _) => _popup.Show(openPopup, first);

        Example = new UiShowcaseExample("窗口与弹窗", "重复点击可打开多个普通窗口和置顶窗口。拖动标题栏比较层级，按 Esc 逐层关闭弹出菜单。",
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { open, topMost, modal, openPopup } });

        Button Option(string id, string label) => UiShowcaseWidgets.ActionButton(id, label, () =>
        {
            _popup.Close();
            menu.Shell.SetFeedback($"弹出窗口：已选择{label}");
        });
    }

    internal UiShowcaseExample Example { get; }

    internal void Close()
    {
        _popup.Close();
        _dialog.Close();
        foreach (var window in OpenWindows.ToArray())
            window.Close();
    }

    internal void FitToSurface()
    {
        foreach (var window in OpenWindows)
            Place(window, window.Position);
        if (_dialog.IsOpen)
            Place(_dialog, _dialog.Position);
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

    private void Place(Window window, Point? position = null)
    {
        var surface = _menu.Surface!.Bounds;
        var size = new Size(Math.Min(304, surface.Width), Math.Min(window == _dialog ? 152 : 112, surface.Height));
        var x = surface.Width - size.Width;
        var y = surface.Height - size.Height;
        var origin = position ?? (window is DemoWindow demo ? Cascade(demo, x, y) : new Point(x / 2, y / 2));
        window.Size = size;
        window.Position = new Point(Math.Clamp(origin.X, 0, x), Math.Clamp(origin.Y, 0, y));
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
            focused => focused ? accent : InactiveChrome);
        DockPanel.SetDock(header, Dock.Top);
        var body = UiShowcaseWidgets.Column(content);
        body.Padding = new Thickness(12);
        SetFrame(window, new DockPanel
        {
            Background = new SolidColorBrush(26, 32, 43), BorderThickness = new Thickness(borderWidth),
            CornerRadius = new CornerRadius(frameRadius), ClipToBounds = true, Children = { header, body }
        });
    }

    private void SetFrame(Window window, Region frame)
    {
        frame.Bind(Region.BorderBrushProperty, window, Window.IsFocusedProperty,
            static focused => focused ? FocusedBorder : InactiveChrome);
        window.SetStyleSheets(_menu.StyleSheets);
        window.Content = frame;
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
                Place(window, new Point(bounds.X / window.Scale + args.WindowPosition.X - offset.X,
                    bounds.Y / window.Scale + args.WindowPosition.Y - offset.Y));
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