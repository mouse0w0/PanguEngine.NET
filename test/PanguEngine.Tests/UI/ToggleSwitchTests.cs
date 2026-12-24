using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ToggleSwitchTests
{
    [Fact]
    [UIThreadTest(false)]
    public void SameValueDoesNotNotifyAndClearValueResetsState()
    {
        var control = new ToggleSwitch();
        var changes = new List<bool>();
        using var subscription = control.Subscribe(ToggleSwitch.IsOnProperty,
            (_, args) => changes.Add(args.NewValue));

        Assert.False(control.IsOn);
        control.IsOn = true;
        control.IsOn = true;
        control.ClearValue(ToggleSwitch.IsOnProperty);

        Assert.Equal([true, false], changes);
        Assert.False(control.IsOn);
        Assert.False(control.HasPseudoClass(PseudoClass.Checked));
    }

    [Fact]
    [UIThreadTest(false)]
    public void StateIsCommittedBeforeSubscriptionsAndSurvivesTheirExceptions()
    {
        var control = new ToggleSwitch();
        var error = new InvalidOperationException("state subscriber");
        using var subscription = control.Subscribe(ToggleSwitch.IsOnProperty, (_, args) =>
        {
            Assert.Equal(args.NewValue, control.IsOn);
            Assert.True(control.HasPseudoClass(PseudoClass.Checked));
            throw error;
        });

        var actual = Assert.Throws<InvalidOperationException>(() => control.IsOn = true);

        Assert.Same(error, actual);
        Assert.True(control.IsOn);
        Assert.True(control.HasPseudoClass(PseudoClass.Checked));
    }

    [Fact]
    [UIThreadTest(false)]
    public void ReentrantStateChangeKeepsTheFinalPseudoClassAndBindingValue()
    {
        var source = new ToggleSwitch();
        var target = new ToggleSwitch();
        target.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, ToggleSwitch.IsOnProperty) && target.IsOn)
                target.IsOn = false;
        };
        target.BindTwoWay(ToggleSwitch.IsOnProperty, source, ToggleSwitch.IsOnProperty);

        target.IsOn = true;

        Assert.False(source.IsOn);
        Assert.False(target.IsOn);
        Assert.False(target.HasPseudoClass(PseudoClass.Checked));
    }

    [Fact]
    public void ClickingTheThumbTogglesOnceAndTargetsTheControl()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            var thumb = FindThumb(control);
            var point = control.LocalToWindow(new Point(
                thumb.Bounds.X + thumb.Bounds.Width / 2,
                thumb.Bounds.Y + thumb.Bounds.Height / 2));
            UIElement? source = null;
            var changes = 0;
            control.PointerClicked += (_, args) => source = args.Source;
            using var subscription = control.Subscribe(ToggleSwitch.IsOnProperty, (_, _) => changes++);

            Click(window, point);

            Assert.Same(control, source);
            Assert.True(control.IsOn);
            Assert.Equal(1, changes);
            Assert.False(control.IsPressed);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(MouseButton.Right)]
    [InlineData(MouseButton.Middle)]
    public void OtherButtonsDoNotToggleAndContinueBubbling(MouseButton button)
    {
        var control = new ToggleSwitch();
        var (window, root) = OpenWindow(control);
        try
        {
            var bubbled = false;
            root.PointerClicked += (_, args) => bubbled = args.Button == button;

            Click(window, new Point(20, 20), button);

            Assert.False(control.IsOn);
            Assert.True(bubbled);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void ReleasingOutsideDoesNotToggle()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            window.ProcessPointerPressed(new Point(20, 20), MouseButton.Left, KeyModifiers.None);
            window.ProcessPointerReleased(new Point(100, 70), MouseButton.Left, KeyModifiers.None);

            Assert.False(control.IsOn);
            Assert.False(control.IsPressed);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("ancestor-disabled")]
    [InlineData("hidden")]
    [InlineData("ancestor-hidden")]
    [InlineData("detached")]
    [InlineData("closed")]
    [InlineData("window-focus")]
    public void UnavailabilityCancelsPendingPointerClick(string reason)
    {
        var control = new ToggleSwitch();
        var (window, root) = OpenSharedWindow(control);
        var windows = UIToolkit.WindowManager;
        try
        {
            windows.ProcessPointerPressed(new Point(20, 20), MouseButton.Left, KeyModifiers.None);
            MakeUnavailable(reason, window, root, control);
            windows.ProcessPointerReleased(new Point(20, 20), MouseButton.Left, KeyModifiers.None);

            Assert.False(control.IsOn);
            Assert.False(control.IsPressed);
        }
        finally
        {
            windows.DetachSurface();
        }
    }

    [Fact]
    public void HandledPointerClickSuppressesDefaultToggle()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            control.PointerClicked += (_, args) => args.Handled = true;

            Click(window, new Point(20, 20));

            Assert.False(control.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void DisablingAnAncestorInPointerClickSuppressesDefaultToggle()
    {
        var control = new ToggleSwitch();
        var (window, root) = OpenWindow(control);
        try
        {
            control.PointerClicked += (_, _) => root.IsEnabled = false;

            Click(window, new Point(20, 20));

            Assert.False(control.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PointerCallbackExceptionSuppressesToggleAndPreservesException()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            var error = new InvalidOperationException("pointer callback");
            control.PointerClicked += (_, _) => throw error;
            window.ProcessPointerPressed(new Point(20, 20), MouseButton.Left, KeyModifiers.None);

            var actual = Assert.Throws<InvalidOperationException>(() =>
                window.ProcessPointerReleased(new Point(20, 20), MouseButton.Left, KeyModifiers.None));

            Assert.Same(error, actual);
            Assert.False(control.IsOn);
            Assert.False(control.IsPressed);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void EnterTogglesOnInitialDownOnly()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            Assert.True(window.ProcessKeyDown(Key.Enter, KeyModifiers.None, false));
            Assert.True(control.IsOn);
            window.ProcessKeyDown(Key.Enter, KeyModifiers.None, true);
            window.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
            window.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
            Assert.True(control.IsOn);

            window.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

            Assert.False(control.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void SpaceTogglesOnlyOnPairedRelease()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
            Assert.False(control.IsOn);
            window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
            window.ProcessKeyDown(Key.Space, KeyModifiers.None, true);
            Assert.False(control.IsOn);
            Assert.True(control.HasPseudoClass(PseudoClass.Pressed));
            Assert.False(control.IsPressed);

            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

            Assert.True(control.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
            Assert.True(control.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(Key.Space)]
    [InlineData(Key.Enter)]
    public void RepeatAfterFocusLossCannotReactivateAKey(Key key)
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            window.ProcessKeyDown(key, KeyModifiers.None, false);
            var state = control.IsOn;
            window.ClearFocus();
            Assert.True(control.Focus());

            window.ProcessKeyDown(key, KeyModifiers.None, true);
            window.ProcessKeyUp(key, KeyModifiers.None, false);

            Assert.Equal(state, control.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("ancestor-disabled")]
    [InlineData("hidden")]
    [InlineData("ancestor-hidden")]
    [InlineData("detached")]
    [InlineData("closed")]
    [InlineData("window-focus")]
    public void UnavailabilityCancelsSpaceEvenAfterInputIsRestored(string reason)
    {
        var control = new ToggleSwitch();
        var (window, root) = OpenSharedWindow(control);
        var windows = UIToolkit.WindowManager;
        try
        {
            Assert.True(control.Focus());
            windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
            MakeUnavailable(reason, window, root, control);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
            control.IsEnabled = true;
            control.Visibility = Visibility.Visible;
            root.IsEnabled = true;
            root.Visibility = Visibility.Visible;
            if (control.Parent is null)
                root.Children.Add(control);
            if (!window.IsOpen)
                windows.SetBackgroundWindow(window);
            windows.ProcessFocusChanged(true);
            windows.PrepareFrame();
            Assert.True(control.Focus());

            windows.ProcessKeyDown(Key.Space, KeyModifiers.None, true);
            windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

            Assert.False(control.IsOn);
        }
        finally
        {
            windows.DetachSurface();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanceledOrThrowingSpaceReleaseConsumesThePair(bool throws)
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            var error = new InvalidOperationException("key callback");
            control.KeyUp += (_, args) =>
            {
                if (throws)
                    throw error;
                args.Handled = true;
            };
            Assert.True(control.Focus());
            window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

            if (throws)
                Assert.Same(error, Assert.Throws<InvalidOperationException>(() =>
                    window.ProcessKeyUp(Key.Space, KeyModifiers.None, false)));
            else
                window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

            Assert.False(control.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void LosingFocusInSpaceReleaseCallbackSuppressesDefaultToggle()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            control.KeyUp += (_, _) => window.ClearFocus();
            window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

            Assert.False(control.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(Key.Space)]
    [InlineData(Key.Enter)]
    public void RefocusingInKeyDownCallbackAllowsDefaultKeyboardAction(Key key)
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            control.KeyDown += (_, _) =>
            {
                window.ClearFocus();
                Assert.True(control.Focus());
            };

            window.ProcessKeyDown(key, KeyModifiers.None, false);
            window.ProcessKeyUp(key, KeyModifiers.None, false);

            Assert.True(control.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RefocusingInSpaceReleaseCallbackAllowsToggleAndWriteBack()
    {
        var source = new ToggleSwitch();
        var control = new ToggleSwitch();
        control.BindTwoWay(ToggleSwitch.IsOnProperty, source, ToggleSwitch.IsOnProperty);
        var (window, _) = OpenWindow(control);
        try
        {
            Assert.True(control.Focus());
            control.KeyUp += (_, _) =>
            {
                window.ClearFocus();
                Assert.True(control.Focus());
            };
            window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

            Assert.True(control.IsOn);
            Assert.True(source.IsOn);
            Assert.False(control.HasPseudoClass(PseudoClass.Pressed));
            window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
            Assert.True(control.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void UserClickWritesThroughTwoWayBindingAndUnbindPreservesState()
    {
        var source = new ToggleSwitch { IsOn = true };
        var target = new ToggleSwitch();
        target.BindTwoWay(ToggleSwitch.IsOnProperty, source, ToggleSwitch.IsOnProperty);
        Assert.True(target.IsOn);
        var (window, _) = OpenWindow(target);
        try
        {
            Click(window, new Point(20, 20));

            Assert.False(source.IsOn);
            Assert.False(target.IsOn);
            Assert.True(target.IsBound(ToggleSwitch.IsOnProperty));
            source.IsOn = true;
            Assert.True(target.IsOn);
            target.Unbind(ToggleSwitch.IsOnProperty);
            source.IsOn = false;
            Assert.True(target.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void OneWayUserClickKeepsBindingWithoutWritingBack()
    {
        var source = new ToggleSwitch();
        var target = new ToggleSwitch();
        target.Bind(ToggleSwitch.IsOnProperty, source, ToggleSwitch.IsOnProperty);
        var (window, _) = OpenWindow(target);
        try
        {
            Click(window, new Point(20, 20));

            Assert.True(target.IsOn);
            Assert.False(source.IsOn);
            Assert.True(target.IsBound(ToggleSwitch.IsOnProperty));
            source.IsOn = true;
            source.IsOn = false;
            Assert.False(target.IsOn);
            source.IsOn = true;
            target.ClearValue(ToggleSwitch.IsOnProperty);
            Assert.False(target.IsBound(ToggleSwitch.IsOnProperty));
            Assert.False(target.IsOn);
            Assert.True(source.IsOn);
            source.IsOn = false;
            source.IsOn = true;
            Assert.False(target.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void DisabledControlStillAcceptsProgrammaticAndBoundStateUpdates()
    {
        var source = new ToggleSwitch();
        var target = new ToggleSwitch { IsEnabled = false };
        target.BindTwoWay(ToggleSwitch.IsOnProperty, source, ToggleSwitch.IsOnProperty);
        var (window, _) = OpenWindow(target);
        try
        {
            Click(window, new Point(20, 20));
            Assert.False(target.IsOn);
            Assert.False(target.Focus());

            target.IsOn = true;
            Assert.True(source.IsOn);
            source.IsOn = false;
            Assert.False(target.IsOn);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(1d, false)]
    [InlineData(1.25d, false)]
    [InlineData(1.25d, true)]
    [InlineData(2d, true)]
    public void StateMovesThumbBetweenContentEndpoints(double scale, bool rounding)
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            window.Scale = scale;
            window.UseLayoutRounding = rounding;
            window.PrepareFrame(new Size(120, 80));
            var thumb = FindThumb(control);
            var off = thumb.Bounds;
            var tolerance = rounding ? 1 / scale : 1e-9;
            Assert.InRange(Math.Abs(off.X - control.ContentBounds.X), 0, tolerance);
            AssertCentered(control.ContentBounds, off, tolerance);

            control.IsOn = true;
            Assert.False(control.IsArrangeValid);
            window.PrepareFrame(new Size(120, 80));
            var on = thumb.Bounds;

            Assert.True(on.X > off.X);
            Assert.InRange(Math.Abs(on.X + on.Width -
                                    (control.ContentBounds.X + control.ContentBounds.Width)), 0, tolerance);
            AssertCentered(control.ContentBounds, on, tolerance);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(12d, 10d, 1d, false)]
    [InlineData(0d, 0d, 1d, false)]
    [InlineData(12d, 10d, 1.25d, true)]
    [InlineData(0d, 0d, 1.25d, true)]
    [InlineData(12d, 10d, 1.25d, false)]
    public void AutomaticThumbShrinksToAvailableContent(
        double width, double height, double scale, bool rounding)
    {
        var control = new ToggleSwitch { Width = width, Height = height };
        var (window, _) = OpenWindow(control);
        try
        {
            window.Scale = scale;
            window.UseLayoutRounding = rounding;
            var tolerance = rounding ? 1 / scale : 1e-9;
            foreach (var isOn in new[] { false, true })
            {
                control.IsOn = isOn;
                window.PrepareFrame(new Size(120, 80));
                var thumb = FindThumb(control).Bounds;

                Assert.InRange(thumb.Width, 0, control.ContentBounds.Width + tolerance);
                Assert.InRange(thumb.Height, 0, control.ContentBounds.Height + tolerance);
                Assert.InRange(Math.Abs(thumb.X - control.ContentBounds.X), 0, tolerance);
                AssertCentered(control.ContentBounds, thumb, tolerance);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void AuthorStylesConfigureTrackAndThumbAndLocalValuesTakePrecedence()
    {
        var control = new ToggleSwitch();
        var (window, _) = OpenWindow(control);
        try
        {
            window.SetStyleSheets([
                StyleSheet.Parse("""
                                 ToggleSwitch { width: 60px; padding: 4px; background-color: #112233; }
                                 ToggleSwitch:checked { background-color: #445566; }
                                 ToggleSwitch .toggle-switch-thumb { padding: 5px; background-color: #778899; }
                                 """)
            ]);
            window.PrepareFrame(new Size(120, 80));
            Assert.Equal(60, control.Bounds.Width);
            Assert.Equal(new SolidColorBrush(17, 34, 51), control.Background);
            var thumb = FindThumb(control);
            Assert.Equal(new Thickness(5), thumb.Padding);
            Assert.Equal(new SolidColorBrush(Color.LightSlateGray), thumb.Background);

            control.IsOn = true;
            window.PrepareFrame(new Size(120, 80));
            Assert.Equal(new SolidColorBrush(68, 85, 102), control.Background);
            var local = new SolidColorBrush(1, 2, 3);
            control.Background = local;
            control.IsOn = false;
            window.PrepareFrame(new Size(120, 80));
            Assert.Same(local, control.Background);
            control.ClearValue(Region.BackgroundProperty);
            Assert.Equal(new SolidColorBrush(17, 34, 51), control.Background);
        }
        finally
        {
            window.Close();
        }
    }

    private static (Window Window, Canvas Root) OpenWindow(ToggleSwitch control)
    {
        var root = new Canvas();
        Canvas.SetLeft(control, 10);
        Canvas.SetTop(control, 10);
        root.Children.Add(control);
        var window = new Window(root) { UseLayoutRounding = false };
        window.Show();
        window.PrepareFrame(new Size(120, 80));
        return (window, root);
    }

    private static (Window Window, Canvas Root) OpenSharedWindow(ToggleSwitch control)
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Resize(new Size(120, 80));
        var root = new Canvas();
        Canvas.SetLeft(control, 10);
        Canvas.SetTop(control, 10);
        root.Children.Add(control);
        var window = new Window(root) { UseLayoutRounding = false, FillSurface = true };
        windows.SetBackgroundWindow(window);
        windows.PrepareFrame();
        return (window, root);
    }

    private static void Click(Window window, Point point, MouseButton button = MouseButton.Left)
    {
        window.ProcessPointerPressed(point, button, KeyModifiers.None);
        window.ProcessPointerReleased(point, button, KeyModifiers.None);
    }

    private static Panel FindThumb(ToggleSwitch control) =>
        Assert.IsType<Panel>(control.ReadOnlyChildren.Single(node => node.Classes.Contains("toggle-switch-thumb")));

    private static void AssertCentered(Rect content, Rect thumb, double tolerance) =>
        Assert.InRange(Math.Abs(content.Y + content.Height / 2 - thumb.Y - thumb.Height / 2), 0, tolerance);

    private static void MakeUnavailable(string reason, Window window, Canvas root, ToggleSwitch control)
    {
        switch (reason)
        {
            case "disabled":
                control.IsEnabled = false;
                break;
            case "ancestor-disabled":
                root.IsEnabled = false;
                break;
            case "hidden":
                control.Visibility = Visibility.Hidden;
                break;
            case "ancestor-hidden":
                root.Visibility = Visibility.Hidden;
                break;
            case "detached":
                root.Children.Remove(control);
                break;
            case "closed":
                window.Close();
                break;
            case "window-focus":
                UIToolkit.WindowManager.ProcessFocusChanged(false);
                break;
        }
    }
}
