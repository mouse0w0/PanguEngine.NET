using PanguEngine.Client.UI.Scenes.Showcase;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Client.UI.Scenes;

/// <summary>
/// Hosts component tabs with comparable UI controls, styles, bindings and layouts.
/// </summary>
internal sealed class UIShowcaseScene : GameUIScene
{
    private readonly Action _returnToMainMenu;
    private readonly UiShowcaseShell _shell;

    private double _openingScale;

    internal UIShowcaseScene(StyleSheet sheet, StyleSheet overrides, Action returnToMainMenu)
    {
        _returnToMainMenu = returnToMainMenu;

        _shell = new UiShowcaseShell();
        SetStyleSheets([sheet, overrides]);
        _shell.SetPages([
            .. UiShowcaseControls.CreateExamples(Report),
            new UiShowcaseExample("圆角", "比较圆角背景、边框、形状和内容裁剪；顶部可切换缩放。",
                UiShowcaseWidgets.Examples(UiShowcaseRoundedRectangles.CreateExamples(Report))),
            new UiShowcaseExample("样式", "比较规则、配色和图像画刷。", UiShowcaseWidgets.Examples(UiShowcaseStyles.CreateExamples())),
            new UiShowcaseExample("绑定", "直接编辑输入，体验数据同步。",
                UiShowcaseWidgets.Examples(UiShowcaseBindings.CreateExamples(Report))),
            new UiShowcaseExample("布局", "并列比较对齐、排列、停靠、网格、位置与可见性。",
                UiShowcaseWidgets.Examples(UiShowcaseLayout.CreateExamples()))
        ]);

        _shell.ReturnButton.Click += (_, _) => Return();
        _shell.ScaleEditor.Subscribe(NumericUpDown<double>.ValueProperty, (_, args) => Scale = args.NewValue);
        _shell.RestoreScaleButton.Click += (_, _) =>
        {
            Scale = _openingScale;
            UpdateScaleDisplay();
        };

        Root = _shell;
        UpdateScaleDisplay();
    }

    internal UiShowcaseShell Shell => _shell;

    internal void Return() => _returnToMainMenu();

    internal static UIShowcaseScene CreateForClient()
    {
        using var showcaseStream = Engine.ResourceManager.Open("pangu/ui/showcase.css");
        var sheet = StyleSheet.Parse(showcaseStream, "pangu/ui/showcase.css");
        using var overridesStream = Engine.ResourceManager.Open("pangu/ui/showcase-overrides.css");
        var overrides = StyleSheet.Parse(overridesStream, "pangu/ui/showcase-overrides.css");
        return new UIShowcaseScene(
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
        if (_shell.IsArrangeValid)
            _shell.ApplyViewportMode(new Size(_shell.LayoutBounds.Width, _shell.LayoutBounds.Height));
    }

    private void Report(string message) => _shell.SetFeedback(message);

    private void UpdateScaleDisplay() => _shell.ScaleEditor.Value = Scale;
}
