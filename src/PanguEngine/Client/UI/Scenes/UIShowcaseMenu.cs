using PanguEngine.Client.UI.Scenes.Showcase;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Client.UI.Scenes;

/// <summary>
/// Hosts component tabs with comparable UI controls, styles, bindings and layouts.
/// </summary>
internal sealed class UIShowcaseMenu : GameMenu
{
    private readonly Action _returnToMainMenu;
    private readonly UiShowcaseShell _shell;
    private readonly UiShowcaseWindows _windows;
    private Rect _lastSurfaceBounds;
    private double _openingScale;

    internal UIShowcaseMenu(StyleSheet sheet, StyleSheet overrides, Action returnToMainMenu)
    {
        _returnToMainMenu = returnToMainMenu;

        SetStyleSheets([sheet, overrides]);
        _windows = new UiShowcaseWindows(this);
        var popups = new UiShowcasePopups(this, Report);
        _shell = new UiShowcaseShell(popups.PlacementTrigger);
        _shell.SetPages([
            _windows.Example,
            popups.Example,
            .. UiShowcaseControls.CreateExamples(Report),
            new UiShowcaseExample("圆角", "比较圆角背景、边框、形状和内容裁剪；顶部可切换缩放。",
                UiShowcaseWidgets.Examples(UiShowcaseRoundedRectangles.CreateExamples(Report))),
            new UiShowcaseExample("阴影", "比较文字与盒子阴影。调整缩放，观察偏移、模糊和边缘的变化。",
                UiShowcaseWidgets.Examples(UiShowcaseShadows.CreateExamples(Report))),
            new UiShowcaseExample("样式", "比较规则、配色和图像画刷。", UiShowcaseWidgets.Examples(UiShowcaseStyles.CreateExamples())),
            new UiShowcaseExample("绑定", "直接编辑输入，体验数据同步。",
                UiShowcaseWidgets.Examples(UiShowcaseBindings.CreateExamples(Report))),
            new UiShowcaseExample("布局", "并列比较对齐、排列、停靠、网格、位置与可见性。",
                UiShowcaseWidgets.Examples(UiShowcaseLayout.CreateExamples()))
        ]);

        var windowsTab = _shell.PageTabs.Items[0];
        var popupsTab = _shell.PageTabs.Items[1];
        _shell.PageTabs.SelectionChanged += (_, args) =>
        {
            if (ReferenceEquals(args.OldItem, windowsTab))
                _windows.Close();
            if (ReferenceEquals(args.OldItem, popupsTab))
                popups.Close();
            popups.PlacementTrigger.Visibility = ReferenceEquals(args.NewItem, popupsTab)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };
        _shell.ReturnButton.Click += (_, _) => Return();
        _shell.ScaleEditor.Subscribe(NumericUpDown<double>.ValueProperty, (_, args) =>
        {
            if (Surface is { } surface && !surface.Scale.Equals(args.NewValue))
                surface.Scale = args.NewValue;
        });
        _shell.RestoreScaleButton.Click += (_, _) =>
        {
            Surface!.Scale = _openingScale;
            UpdateScaleDisplay();
        };

        Content = _shell;
    }

    internal UiShowcaseShell Shell => _shell;

    internal void Return() => _returnToMainMenu();

    internal static UIShowcaseMenu CreateForClient()
    {
        using var showcaseStream = Engine.ResourceManager.Open("pangu/ui/showcase.css");
        var sheet = StyleSheet.Parse(showcaseStream, "pangu/ui/showcase.css");
        using var overridesStream = Engine.ResourceManager.Open("pangu/ui/showcase-overrides.css");
        var overrides = StyleSheet.Parse(overridesStream, "pangu/ui/showcase-overrides.css");
        return new UIShowcaseMenu(
            sheet,
            overrides,
            static () =>
            {
                var engine = ClientEngine.Current;
                engine.Ui.Open(new MainMenu(engine));
            });
    }

    /// <inheritdoc />
    protected override void OnOpening()
    {
        _openingScale = Scale;
        UpdateScaleDisplay();
    }

    /// <inheritdoc />
    protected override void OnFrameUpdate(double alpha)
    {
        var bounds = Surface!.Bounds;
        if (_lastSurfaceBounds != bounds)
        {
            _lastSurfaceBounds = bounds;
            _windows.FitToSurface();
        }

        if (_shell.IsArrangeValid)
            _shell.ApplyViewportMode(new Size(_shell.Bounds.Width, _shell.Bounds.Height));
    }

    private void Report(string message) => _shell.SetFeedback(message);

    private void UpdateScaleDisplay() => _shell.ScaleEditor.Value = Scale;
}
