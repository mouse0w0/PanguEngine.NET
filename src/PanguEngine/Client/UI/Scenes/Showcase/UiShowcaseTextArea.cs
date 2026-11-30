using PanguEngine.Graphics.Text;
using PanguEngine.UI.Controls;

namespace PanguEngine.Client.UI.Scenes.Showcase;

/// <summary>Builds multiline text editing samples with wrapping and state comparisons.</summary>
internal static class UiShowcaseTextArea
{
    internal const string EditorId = "showcase-controls-textarea-editor";
    internal const string WrappingId = "showcase-controls-textarea-wrapping";
    internal const string RestoreId = "showcase-controls-textarea-restore";

    private const string SampleText =
        "旅行日志\n\n" +
        "森林里阳光明媚，沿着小路寻找今晚的营地。\n" +
        "到达河岸后补充饮水，检查装备并记录路线。\n" +
        "登上山坡，观察远处的村庄和返回营地的小路。\n\n" +
        "Travel log\n\n" +
        "Follow the woodland path and find a quiet place to camp.\n" +
        "Refill water by the lake, check the supplies, and plan tomorrow's route.\n" +
        "Watch the village from the hill before returning to camp.\n\n" +
        "这是一行用于比较自动换行与横向滚动的长说明：从森林出发，沿河流向北行进，" +
        "经过山坡和村庄后再返回营地；你可以继续在这行末尾输入文字，或关闭自动换行查看整条路线。\n\n" +
        "选中几行文字后，可以复制、剪切、粘贴，再试试撤销和重做。\n" +
        "按 Enter 添加新行，用上下键在行之间移动。\n";

    /// <summary>Creates the interactive multiline input showcase page.</summary>
    /// <returns>The editor, configuration controls, and state samples.</returns>
    internal static UiShowcaseExample CreateExample()
    {
        var editor = new TextArea { StyleId = EditorId, Text = SampleText, Height = 220 };
        var wrapping = new CheckBox { StyleId = WrappingId, Content = "自动换行", IsChecked = true };
        editor.Bind(TextArea.WrappingProperty, wrapping, CheckBox.IsCheckedProperty,
            static value => value == true ? TextWrapping.Wrap : TextWrapping.NoWrap);

        var restore = UiShowcaseWidgets.ActionButton(RestoreId, "恢复示例文字", () => editor.Text = SampleText);
        var placeholder = new TextArea
        {
            StyleId = "showcase-controls-textarea-placeholder",
            Placeholder = "在这里输入多行文字…",
            Height = 96
        };
        var readOnly = new TextArea
        {
            StyleId = "showcase-controls-textarea-readonly",
            Text = "这是只读文本区。\n可以选择、复制和滚动。",
            IsReadOnly = true,
            Height = 96
        };
        var disabled = new TextArea
        {
            StyleId = "showcase-controls-textarea-disabled",
            Text = "这是禁用文本区。\n不接收输入和选择。",
            IsEnabled = false,
            Height = 96
        };

        return new UiShowcaseExample(
            "文本输入区",
            "编辑多行文字，拖动选择；用 Ctrl+C/V 复制粘贴，Ctrl+Z/Y 撤销重做。关闭自动换行可体验横向滚动。",
            UiShowcaseWidgets.Column(
                wrapping,
                editor,
                restore,
                UiShowcaseWidgets.Caption("恢复示例文字会保留当前选项；切换到其他组件再回来，也会保留本页状态。"),
                UiShowcaseWidgets.Samples(
                    UiShowcaseWidgets.Sample("占位符", placeholder),
                    UiShowcaseWidgets.Sample("只读：可选择和复制", readOnly),
                    UiShowcaseWidgets.Sample("禁用", disabled))));
    }
}
