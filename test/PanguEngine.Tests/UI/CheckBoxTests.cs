using PanguEngine.Client.UI;
using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;
using Container = PanguEngine.UI.Container;

namespace PanguEngine.Tests.UI;

[Collection(TextServicesCollection.Name)]
[UIThreadTest]
public sealed class CheckBoxTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, null, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, null)]
    [InlineData(true, null, false)]
    public void UserActivationFollowsTheCompleteStateTable(bool threeState, bool? initial, bool? expected)
    {
        var box = new CheckBox { IsThreeState = threeState, IsChecked = initial };
        var (manager, _) = OpenScene(box);
        Click(manager);
        Assert.Equal(expected, box.IsChecked);
        manager.Close();
    }

    [Fact]
    [UIThreadTest(false)]
    public void ProgrammaticChangesKeepIndeterminateAndDoNotActivate()
    {
        var box = new CheckBox { IsThreeState = true, IsChecked = null };
        var clicks = 0;
        box.Click += (_, _) => clicks++;
        box.IsThreeState = false;
        Assert.Null(box.IsChecked);
        box.IsChecked = true;
        box.IsChecked = null;
        Assert.Equal(0, clicks);
        Assert.True(box.HasPseudoClass(PseudoClass.Indeterminate));
        Assert.False(box.HasPseudoClass(PseudoClass.Checked));
    }

    [Fact]
    public void StateNotificationPrecedesActivationAndCarriesTheNewPseudoClass()
    {
        var box = new CheckBox();
        var (manager, _) = OpenScene(box);
        var calls = new List<string>();
        using var subscription = box.Subscribe(CheckBox.IsCheckedProperty, (_, args) =>
        {
            Assert.Equal(true, args.NewValue);
            Assert.True(box.HasPseudoClass(PseudoClass.Checked));
            calls.Add("state");
        });
        box.Click += (_, _) => calls.Add("click");
        Click(manager);
        Assert.Equal(["state", "click"], calls);
        manager.Close();
    }

    [Fact]
    public void UserChangeWritesBackToTwoWayBinding()
    {
        var source = new CheckBox { IsChecked = null };
        var box = new CheckBox();
        box.BindTwoWay(CheckBox.IsCheckedProperty, source, CheckBox.IsCheckedProperty);
        var (manager, _) = OpenScene(box);
        Click(manager);
        Assert.Equal(false, source.IsChecked);
        Assert.True(box.IsBound(CheckBox.IsCheckedProperty));
        source.IsChecked = true;
        Assert.Equal(true, box.IsChecked);
        manager.Close();
    }

    [Fact]
    public void UserChangeKeepsOneWayBindingWithoutWritingBack()
    {
        var source = new CheckBox();
        var box = new CheckBox();
        box.Bind(CheckBox.IsCheckedProperty, source, CheckBox.IsCheckedProperty);
        var (manager, _) = OpenScene(box);
        Click(manager);
        Assert.Equal(true, box.IsChecked);
        Assert.Equal(false, source.IsChecked);
        Assert.True(box.IsBound(CheckBox.IsCheckedProperty));
        source.IsChecked = null;
        Assert.Null(box.IsChecked);
        manager.Close();
    }

    [Fact]
    [UIThreadTest(false)]
    public void EqualContentDoesNotReformatAndObjectMutationDoesNotRefresh()
    {
        var value = new LabelValue { Value = "first" };
        var box = new CheckBox { Content = value };
        Assert.Equal("first", AutomaticText(box).Content);
        value.Value = "second";
        box.Content = value;
        Assert.Equal(1, value.Calls);
        Assert.Equal("first", AutomaticText(box).Content);
        box.Content = "replacement";
        Assert.Equal("replacement", AutomaticText(box).Content);
    }

    [Fact]
    [UIThreadTest(false)]
    public void FormattingContentRejectsReplacementAndReleasesTheUpdateGuard()
    {
        var box = new CheckBox { Content = "initial" };
        var content = new ReentrantLabel(() => box.Content = "replacement");
        Assert.Throws<InvalidOperationException>(() => box.Content = content);
        Assert.Same(content, box.Content);
        box.Content = "recovered";
        Assert.Equal("recovered", AutomaticText(box).Content);
    }

    [Fact]
    [UIThreadTest(false)]
    public void EmptyAndNullFormattedContentDoNotReserveLabelSpacing()
    {
        var box = new CheckBox();
        box.UpdateStyles();
        box.Measure(Size.Infinite);
        var emptySize = box.DesiredSize;
        foreach (var content in new object?[] { "", new LabelValue(), null })
        {
            box.Content = content;
            box.UpdateStyles();
            box.Measure(Size.Infinite);
            Assert.Equal(emptySize, box.DesiredSize);
        }
    }

    [Fact]
    public void InteractiveContentHandlesItsOwnClickWithoutTogglingTheOuterCheckBox()
    {
        var nested = new Button { Width = 60, Height = 20 };
        var box = new CheckBox { Content = nested };
        var (manager, _) = OpenScene(box);
        var nestedClicks = 0;
        var clicks = 0;
        nested.Click += (_, _) => nestedClicks++;
        box.Click += (_, _) => clicks++;
        Click(manager, new Point(50, 15));
        Assert.Equal(0, clicks);
        Assert.Equal(1, nestedClicks);
        Assert.True(nested.IsHitTestVisible);
        Assert.True(nested.Focusable);
        Assert.True(nested.IsFocused);
        manager.Close();
    }

    [Fact]
    public void OutsideReleaseAndRightClickDoNotToggle()
    {
        var box = new CheckBox();
        var (manager, _) = OpenScene(box);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(150, 70), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        Assert.Equal(false, box.IsChecked);
        manager.Close();
    }

    [Fact]
    public void SpaceActivatesOnceOnReleaseAndEnterDoesNotActivate()
    {
        var box = new CheckBox();
        var (manager, _) = OpenScene(box);
        Assert.True(box.Focus());
        var windows = manager.Windows;
        windows.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        windows.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
        Assert.Equal(false, box.IsChecked);
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, isRepeat: true);
        Assert.Equal(false, box.IsChecked);
        Assert.True(box.HasPseudoClass(PseudoClass.Pressed));
        windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(true, box.IsChecked);
        Assert.False(box.HasPseudoClass(PseudoClass.Pressed));
        manager.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LosingFocusOrDisablingCancelsPendingSpace(bool disable)
    {
        var box = new CheckBox();
        var (manager, scene) = OpenScene(box);
        Assert.True(box.Focus());
        manager.Windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        if (disable)
            box.IsEnabled = false;
        else
            scene.ClearFocus();
        manager.Windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(false, box.IsChecked);
        Assert.False(box.HasPseudoClass(PseudoClass.Pressed));
        manager.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedSpaceDoesNotRestartAnActivationCancelledByFocusLossOrDisabling(bool disable)
    {
        var box = new CheckBox();
        var (manager, scene) = OpenScene(box);
        var clicks = 0;
        box.Click += (_, _) => clicks++;
        Assert.True(box.Focus());
        var windows = manager.Windows;
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        if (disable)
        {
            box.IsEnabled = false;
            box.IsEnabled = true;
        }
        else
            scene.ClearFocus();

        Assert.True(box.Focus());
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, isRepeat: true);
        Assert.False(box.HasPseudoClass(PseudoClass.Pressed));
        windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(false, box.IsChecked);
        Assert.Equal(0, clicks);
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(true, box.IsChecked);
        Assert.Equal(1, clicks);
        manager.Close();
    }

    [Fact]
    public void RawReleaseCallbackCanCancelKeyboardActivation()
    {
        var box = new CheckBox();
        var (manager, _) = OpenScene(box);
        Assert.True(box.Focus());
        box.KeyUp += (_, _) => box.IsEnabled = false;
        manager.Windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        manager.Windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(false, box.IsChecked);
        manager.Close();
    }

    [Fact]
    public void LosingAndRegainingFocusInsideKeyUpStillCancelsActivation()
    {
        var box = new CheckBox();
        var (manager, scene) = OpenScene(box);
        Assert.True(box.Focus());
        box.KeyUp += (_, _) =>
        {
            scene.ClearFocus();
            Assert.True(box.Focus());
        };
        manager.Windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        manager.Windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(false, box.IsChecked);
        manager.Close();
    }

    [Fact]
    [UIThreadTest(false)]
    public void RemovingIncomingContentCannotReenterTheDestinationSlot()
    {
        var incoming = new Panel();
        var replacement = new Panel();
        var source = new Panel();
        source.Children.Add(incoming);
        var box = new CheckBox();
        source.Children.Changed += (_, _) => box.Content = replacement;
        Assert.Throws<InvalidOperationException>(() => box.Content = incoming);
        Assert.Same(incoming, box.Content);
        Assert.Null(replacement.Parent);
        Assert.Null(incoming.Parent);
    }

    [Fact]
    [UIThreadTest(false)]
    public void AuthorStylesControlGeneratedTextWithoutLocalValueMasks()
    {
        var box = new CheckBox { Content = "label" };
        var scene = new Window(box);
        scene.SetStyleSheets([StyleSheet.Parse("CheckBox > Text.checkbox-text { font-size: 23px; color: #123456; }")]);
        box.UpdateStyles();
        var text = AutomaticText(box);
        Assert.Equal(23, text.FontSize);
        Assert.Equal(Color.FromSrgbBytes(18, 52, 86), text.Color);
        Assert.All(text.GetStyleValueSources(Text.FontSizeProperty),
            source => Assert.False(source.IsMaskedByLocalValue));
    }

    [Fact]
    [UIThreadTest(false)]
    public void StateChangesKeepTheSameLayoutSize()
    {
        var box = new CheckBox { Content = new Panel { Width = 40, Height = 12 } };
        box.UpdateStyles();
        box.Measure(Size.Infinite);
        var size = box.DesiredSize;
        foreach (var state in new bool?[] { true, null, false })
        {
            box.IsChecked = state;
            box.UpdateStyles();
            box.Measure(Size.Infinite);
            Assert.Equal(size, box.DesiredSize);
        }
    }

    [Fact]
    [UIThreadTest(false)]
    public void CollapsedContentDropsItsSpacingAndMarginParticipatesInLayout()
    {
        var content = new Panel { Width = 40, Height = 10, Margin = new Thickness(3) };
        var box = new CheckBox { Content = content, Spacing = 9 };
        box.UpdateStyles();
        box.Measure(Size.Infinite);
        var withContent = box.DesiredSize;
        content.Visibility = Visibility.Collapsed;
        box.Measure(Size.Infinite);
        var collapsed = box.DesiredSize;
        Assert.Equal(46 + 9, withContent.Width - collapsed.Width);
        content.Visibility = Visibility.Hidden;
        box.Measure(Size.Infinite);
        Assert.Equal(withContent, box.DesiredSize);
    }

    private static (UIManager Manager, GameMenu Menu) OpenScene(CheckBox box)
    {
        box.Width = 120;
        box.Height = 32;
        var root = new Canvas();
        root.Children.Add(box);
        var manager = new UIManager();
        var scene = new GameMenu(root) { UseLayoutRounding = false };
        manager.Open(scene);
        manager.UpdateFrame(new Size(200, 100), 0);
        return (manager, scene);
    }

    private static void Click(UIManager manager, Point? position = null)
    {
        var point = position ?? new Point(5, 5);
        manager.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
    }

    private static Text AutomaticText(CheckBox box) =>
        Descendants(box).OfType<Text>().Single(text => text.Classes.Contains("checkbox-text"));

    private static IEnumerable<UIElement> Descendants(Container parent)
    {
        foreach (var child in parent.ReadOnlyChildren)
        {
            yield return child;
            if (child is Container nested)
                foreach (var descendant in Descendants(nested))
                    yield return descendant;
        }
    }

    private sealed class ReentrantLabel(Action format)
    {
        public override string ToString()
        {
            format();
            return "obsolete";
        }
    }

    private sealed class LabelValue
    {
        public string? Value { get; set; }
        public int Calls { get; private set; }

        public override string? ToString()
        {
            Calls++;
            return Value;
        }
    }
}