using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes.Showcase;

internal static class UiShowcaseShadows
{
    internal static UiShowcaseExample[] CreateExamples(Action<string> report) =>
        [BoxExamples(), TextExamples(), ClippingExample(report), EditorExample()];

    private static UiShowcaseExample BoxExamples()
    {
        var hard = Surface("hard");
        var expanded = Surface("expanded");
        var contracted = Surface("contracted");
        var hollow = Surface("hollow");
        var inset = Surface("inset");
        var combined = Surface("combined");
        combined.BorderThickness = new Thickness(3, 8, 12, 5);
        return new UiShowcaseExample(
            "边缘与扩散",
            "比较相同偏移下的正负扩散。透明盒子只显示轮廓外的阴影，内阴影则沿边框内缘绘制。",
            UiShowcaseWidgets.Samples(
                UiShowcaseWidgets.Sample("直角 · 硬边", hard),
                UiShowcaseWidgets.Sample("模糊 10 · 扩散 +4", expanded),
                UiShowcaseWidgets.Sample("模糊 10 · 扩散 -4", contracted),
                UiShowcaseWidgets.Sample("透明背景 · 双层外阴影", hollow),
                UiShowcaseWidgets.Sample("胶囊 · 双层内阴影", inset),
                UiShowcaseWidgets.Sample("不等边厚 · 内外组合", combined)));
    }

    private static Panel Surface(string variant)
    {
        var surface = new Panel { Width = 112, Height = 56, Margin = new Thickness(24) };
        surface.Classes.Add("showcase-shadow-surface");
        surface.Classes.Add($"showcase-shadow-{variant}");
        return surface;
    }

    private static UiShowcaseExample TextExamples()
    {
        var hard = new Text
        {
            Content = "硬边投影  Aa 0123",
            FontSize = 22,
            TextShadow = [new TextShadow(2, 2, color: Color.Black)]
        };
        var glow = new Text { Content = "星光  Starlight", FontSize = 26 };
        glow.Classes.Add("showcase-shadow-glow");
        var ghost = new Text { Content = "透明正文 · 只看阴影", FontSize = 18 };
        ghost.Classes.Add("showcase-shadow-ghost");
        var inherited = new Text { Content = "继承的光晕", FontSize = 22, Color = Color.DeepSkyBlue };
        var plain = UiShowcaseWidgets.Caption("text-shadow: none");
        plain.Classes.Add("showcase-shadow-plain");
        var group = UiShowcaseWidgets.Preview(inherited, plain);
        group.Classes.Add("showcase-shadow-inherit");
        var change = UiShowcaseWidgets.ActionButton("showcase-shadow-color", "切换文字颜色", () =>
            inherited.Color = inherited.Color == Color.DeepSkyBlue ? Color.FromSrgbBytes(255, 181, 85) : Color.DeepSkyBlue);
        return new UiShowcaseExample(
            "文字与光晕",
            "上方依次是硬边、双色发光和透明正文。下方从父级继承阴影，切换文字颜色时，省略颜色的光晕也会变色。",
            UiShowcaseWidgets.Column(UiShowcaseWidgets.Preview(hard, glow, ghost), group, change));
    }

    private static UiShowcaseExample ClippingExample(Action<string> report)
    {
        var badge = new Panel
        {
            Width = 124,
            Height = 54,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(40, 91, 167),
            BoxShadow =
            [
                new BoxShadow(0, 2, 4, color: Color.FromSrgbBytes(6, 24, 57, 160), inset: true),
                new BoxShadow(12, 6, 12, 2, Color.FromSrgbBytes(76, 181, 255, 200))
            ],
            TextShadow = [new TextShadow(1, 2, color: Color.Black), new TextShadow(0, 0, 8, Color.DeepSkyBlue)],
            Children =
            {
                new Text
                {
                    Content = "PANGU", FontSize = 21,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        var parent = new Panel
        {
            Background = new SolidColorBrush(16, 24, 38),
            CornerRadius = new CornerRadius(38),
            BoxShadow = [new BoxShadow(0, 5, 10, color: Color.Black)],
            Height = 88,
            Margin = new Thickness(18, 14, 32, 20),
            ClipToBounds = true,
            Children = { badge }
        };
        var toggle = new CheckBox { StyleId = "showcase-shadow-clip", Content = "裁剪子元素", IsChecked = true };
        toggle.Subscribe(CheckBox.IsCheckedProperty, (_, args) =>
        {
            parent.ClipToBounds = args.NewValue == true;
            report(parent.ClipToBounds ? "蓝色投影裁剪在圆角内" : "蓝色投影可以越过右边缘");
        });
        return new UiShowcaseExample(
            "组合与裁剪",
            "切换裁剪，观察右侧标牌的蓝色投影。底板自身的黑色投影始终可见。",
            UiShowcaseWidgets.Column(parent, toggle));
    }

    private static UiShowcaseExample EditorExample()
    {
        var single = new TextBox { Placeholder = "输入文字，或清空以查看占位符" };
        var multiple = new TextArea
        {
            Height = 112,
            Text = "晨光照亮了山谷。\n选中几行文字，比较选区与光标。",
            Placeholder = "多行输入框的占位文字"
        };
        var editors = UiShowcaseWidgets.Column(single, multiple);
        editors.Classes.Add("showcase-shadow-editors");
        return new UiShowcaseExample(
            "输入与选区",
            "输入框带有内阴影。正文和占位文字共用文字阴影，选区、光标和滚动条不投影。",
            editors);
    }
}
