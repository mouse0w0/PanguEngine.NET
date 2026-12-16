using PanguEngine.Collections;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Templates;

namespace PanguEngine.Client.UI.Scenes.Showcase;

internal static class UiShowcaseComboBox
{
    internal static UiShowcaseExample CreateExample()
    {
        var refreshRates = new ObservableList<int?>([30, 60, 120, 144, 165, 240]);
        var rateTemplate = new FuncDataTemplate<int?>(rate => new Text { Content = $"{rate} Hz" });
        return new UiShowcaseExample(
            "下拉框",
            "候选和只选择主框用模板显示 Hz，可编辑主框只显示数字。输入 14 试筛选，或输入 75 后按 Enter 提交自定义值。上下键预览，Esc 取消。",
            UiShowcaseWidgets.Samples(
                Sample("只选择", filterOnInput: false, allowCustom: false),
                Sample("输入时筛选", filterOnInput: true, allowCustom: false),
                Sample("只允许自定义值", filterOnInput: false, allowCustom: true),
                Sample("筛选并允许自定义值", filterOnInput: true, allowCustom: true)));

        StackPanel Sample(string title, bool filterOnInput, bool allowCustom)
        {
            var box = new ComboBox<int?>
            {
                ItemsSource = refreshRates,
                ItemTemplate = rateTemplate,
                FilterOnInput = filterOnInput,
                AllowCustom = allowCustom,
                Value = 60,
                ValueParser = static text => int.TryParse(text, out var rate) ? rate : null
            };
            var committed = UiShowcaseWidgets.Label(string.Empty);
            committed.Bind(Text.ContentProperty, box, ComboBox<int?>.ValueProperty,
                static value => value is { } rate ? $"已提交：{rate} Hz" : "已提交：无");
            return UiShowcaseWidgets.Sample(title, UiShowcaseWidgets.Column(box, committed));
        }
    }
}