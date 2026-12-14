using PanguEngine.Collections;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Client.UI.Scenes.Showcase;

internal sealed class UiShowcasePopups
{
    private readonly Popup _placement = new() { AutoClose = false };
    private readonly Popup _interaction = new()
    {
        UseWindowBounds = true,
        TargetLocation = AnchorLocation.TopRight,
        PopupLocation = AnchorLocation.TopRight,
        OffsetX = -16,
        OffsetY = 16
    };
    private readonly Popup _menuPopup = new();

    internal UiShowcasePopups(UIShowcaseMenu menu, Action<string> report)
    {
        PlacementTrigger = new Button
        {
            StyleId = "showcase-popup-placement",
            Content = "定位弹层",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed
        };
        PlacementTrigger.Click += (_, _) =>
        {
            if (_placement.IsOpen)
                _placement.Close();
            else
                _placement.Show(PlacementTrigger);
        };

        Example = new UiShowcaseExample("弹层", "打开定位弹层，或向下查看自动关闭、焦点与嵌套菜单。",
            UiShowcaseWidgets.Column(CreatePlacementExample(menu), CreateInteractionExample(menu, report)));
    }

    internal Button PlacementTrigger { get; }

    internal UiShowcaseExample Example { get; }

    internal void Close()
    {
        _placement.Close();
        _interaction.Close();
        _menuPopup.Close();
    }

    private StackPanel CreatePlacementExample(UIShowcaseMenu menu)
    {
        var close = UiShowcaseWidgets.ActionButton("showcase-popup-placement-close", "关闭", _placement.Close);
        close.HorizontalAlignment = HorizontalAlignment.Left;
        var frame = UiShowcaseWidgets.Preview(UiShowcaseWidgets.Caption("定位预览"), close);
        frame.Width = 160;
        UiShowcaseWidgets.SetWindowFrame(menu, _placement, frame);

        var nearEdge = new CheckBox { Content = "将按钮移到右下角" };
        nearEdge.Click += (_, _) =>
        {
            var moveToEdge = nearEdge.IsChecked == true;
            PlacementTrigger.HorizontalAlignment = moveToEdge ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            PlacementTrigger.VerticalAlignment = moveToEdge ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        };
        var windowBounds = new CheckBox { Content = "使用窗口边界" };
        _placement.Bind(Popup.UseWindowBoundsProperty, windowBounds, CheckBox.IsCheckedProperty,
            static value => value == true);

        var targetCorner = new Slider<AnchorLocation?>(new ListSliderValueModel<AnchorLocation?>(
            new ObservableList<AnchorLocation?>([null, AnchorLocation.TopLeft, AnchorLocation.TopRight,
                AnchorLocation.BottomLeft, AnchorLocation.BottomRight])))
        {
            ShowTicks = true
        };
        _placement.Bind(Popup.TargetLocationProperty, targetCorner, Slider<AnchorLocation?>.ValueProperty);
        var targetLabel = UiShowcaseWidgets.Caption(string.Empty);
        targetLabel.Bind(Text.ContentProperty, targetCorner, Slider<AnchorLocation?>.ValueProperty,
            static value => $"目标基点：{CornerLabel(value)}");

        var popupCorner = new Slider<AnchorLocation>(new ListSliderValueModel<AnchorLocation>(
            new ObservableList<AnchorLocation>([AnchorLocation.TopLeft, AnchorLocation.TopRight,
                AnchorLocation.BottomLeft, AnchorLocation.BottomRight])))
        {
            ShowTicks = true
        };
        _placement.Bind(Popup.PopupLocationProperty, popupCorner, Slider<AnchorLocation>.ValueProperty);
        var popupLabel = UiShowcaseWidgets.Caption(string.Empty);
        popupLabel.Bind(Text.ContentProperty, popupCorner, Slider<AnchorLocation>.ValueProperty,
            static value => $"弹层基点：{CornerLabel(value)}");

        var offsetX = new NumericUpDown<double> { Minimum = -80, Maximum = 80, Increment = 4 };
        var offsetY = new NumericUpDown<double> { Minimum = -80, Maximum = 80, Increment = 4, Value = 8 };
        _placement.Bind(Popup.OffsetXProperty, offsetX, NumericUpDown<double>.ValueProperty);
        _placement.Bind(Popup.OffsetYProperty, offsetY, NumericUpDown<double>.ValueProperty);

        return UiShowcaseWidgets.Preview(
            UiShowcaseWidgets.Caption("定位"),
            UiShowcaseWidgets.Caption("弹层打开时可以继续调整。将按钮移到右下角，对比默认基点与右下基点的避让。"),
            new WrapPanel { ItemSpacing = 16, LineSpacing = 8, Children = { nearEdge, windowBounds } },
            new UiShowcaseGallery(120, 2)
            {
                Children =
                {
                    UiShowcaseWidgets.Column(targetLabel, targetCorner), UiShowcaseWidgets.Column(popupLabel, popupCorner),
                    UiShowcaseWidgets.Sample("X 偏移", offsetX), UiShowcaseWidgets.Sample("Y 偏移", offsetY)
                }
            });
    }

    private StackPanel CreateInteractionExample(UIShowcaseMenu menu, Action<string> report)
    {
        var close = UiShowcaseWidgets.ActionButton("showcase-popup-interaction-close", "关闭弹层", _interaction.Close);
        close.Focusable = false;
        UiShowcaseWidgets.SetWindowFrame(menu, _interaction, UiShowcaseWidgets.Preview(
            UiShowcaseWidgets.Caption("焦点仍在输入框，可以继续打字。"), close));

        var autoClose = new CheckBox { Content = "外部点击自动关闭", IsChecked = _interaction.AutoClose };
        autoClose.Click += (_, _) => _interaction.AutoClose = autoClose.IsChecked == true;
        var editor = new TextBox { Placeholder = "打开弹层后继续输入" };
        var open = UiShowcaseWidgets.ActionButton("showcase-popup-interaction", "打开输入弹层", () =>
        {
            if (!_interaction.IsOpen && editor.Focus())
                _interaction.Show(editor);
        });
        var outsideClicks = 0;
        var outside = new Button { StyleId = "showcase-popup-outside", Content = "外部点击：0 次" };
        outside.Click += (_, _) => outside.Content = $"外部点击：{++outsideClicks} 次";

        return UiShowcaseWidgets.Preview(
            UiShowcaseWidgets.Caption("交互"),
            UiShowcaseWidgets.Caption("打开输入弹层后继续打字，再点击外部计数按钮，比较是否收到这次点击。"),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { autoClose, open, outside } },
            editor,
            UiShowcaseWidgets.Caption("菜单和子菜单会显式聚焦首项。打开更多选项后，按 Esc 逐层关闭。"),
            CreateMenuButton(menu, report));
    }

    private Button CreateMenuButton(UIShowcaseMenu menu, Action<string> report)
    {
        var first = Option("showcase-popup-first", "选项一");
        var third = Option("showcase-popup-third", "选项三");
        var submenu = new Popup { TargetLocation = AnchorLocation.TopRight };
        UiShowcaseWidgets.SetWindowFrame(menu, submenu,
            UiShowcaseWidgets.Preview(third, Option("showcase-popup-fourth", "选项四")));
        var more = new Button { StyleId = "showcase-popup-more", Content = "更多选项  ›" };
        more.Click += (_, _) =>
        {
            submenu.Show(more);
            third.Focus();
        };
        UiShowcaseWidgets.SetWindowFrame(menu, _menuPopup,
            UiShowcaseWidgets.Preview(first, Option("showcase-popup-second", "选项二"), more));
        var openMenu = new Button
        {
            StyleId = "showcase-popup-menu",
            Content = "打开嵌套菜单",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        openMenu.Click += (_, _) =>
        {
            _menuPopup.Show(openMenu);
            first.Focus();
        };
        return openMenu;

        Button Option(string id, string label) => UiShowcaseWidgets.ActionButton(id, label, () =>
        {
            _menuPopup.Close();
            report($"弹层菜单：已选择{label}");
        });
    }

    private static string CornerLabel(AnchorLocation? location) => location switch
    {
        AnchorLocation.TopLeft => "左上",
        AnchorLocation.TopRight => "右上",
        AnchorLocation.BottomLeft => "左下",
        AnchorLocation.BottomRight => "右下",
        _ => "默认"
    };
}
