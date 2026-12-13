using PanguEngine.Client.UI;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ScrollBarTests
{
    [Fact]
    public void ArrowPartsUseBarThicknessAndTrackFillsRemainder()
    {
        var bar = new ScrollBar();
        var (manager, _) = OpenBar(bar);
        try
        {
            var decrease = FindPart(bar, "decrease");
            var track = FindPart(bar, "track");
            var increase = FindPart(bar, "increase");

            Assert.Equal(new Rect(0, 0, 16, 16), decrease.LayoutBounds);
            Assert.Equal(new Rect(0, 16, 16, 168), track.LayoutBounds);
            Assert.Equal(new Rect(0, 184, 16, 16), increase.LayoutBounds);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void HiddenArrowsReleaseTheirLayoutSpace()
    {
        var bar = new ScrollBar
        {
            ShowArrows = false,
            Minimum = 10,
            Maximum = 110,
            Value = 60
        };
        var (manager, _) = OpenBar(bar);
        try
        {
            var track = FindPart(bar, "track");
            var thumb = FindPart(bar, "thumb");

            Assert.Equal(new Rect(0, 0, 16, 200), track.LayoutBounds);
            Assert.Equal(16, thumb.LayoutBounds.Height);
            Assert.Equal(92, thumb.LayoutBounds.Y);
            Assert.Equal(Visibility.Collapsed, FindPart(bar, "decrease").Visibility);
            Assert.Equal(Visibility.Collapsed, FindPart(bar, "increase").Visibility);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void ZeroRangeFillsTrackAndDisablesBothArrows()
    {
        var bar = new ScrollBar { Minimum = 40, Maximum = 40, Value = 40 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var thumb = FindPart(bar, "thumb");
            var decrease = FindPart(bar, "decrease");
            var increase = FindPart(bar, "increase");

            Assert.Equal(40, bar.Value);
            Assert.Equal(168, thumb.LayoutBounds.Height);
            Assert.Equal(16, thumb.LayoutBounds.Y);
            Assert.False(decrease.IsEnabled);
            Assert.False(increase.IsEnabled);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void ViewportSizeScalesTheThumbProportionally()
    {
        var bar = new ScrollBar { ViewportSize = 100, Value = 0 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var thumb = FindPart(bar, "thumb");
            Assert.Equal(84, thumb.LayoutBounds.Height);
            Assert.Equal(16, thumb.LayoutBounds.Y);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void TrackShorterThanMinimumThumbAndZeroTrackStayInBounds()
    {
        var shortBar = new ScrollBar { ShowArrows = false, Maximum = 1, Value = 0 };
        var (shortManager, _) = OpenBar(shortBar, height: 8);
        try
        {
            var thumb = FindPart(shortBar, "thumb");
            Assert.Equal(8, thumb.LayoutBounds.Height);
        }
        finally
        {
            shortManager.Destroy();
        }

        var emptyBar = new ScrollBar { Value = 0 };
        var (emptyManager, _) = OpenBar(emptyBar, height: 0);
        try
        {
            var thumb = FindPart(emptyBar, "thumb");
            var track = FindPart(emptyBar, "track");
            Assert.Equal(0, track.LayoutBounds.Height);
            Assert.Equal(0, thumb.LayoutBounds.Height);
        }
        finally
        {
            emptyManager.Destroy();
        }
    }

    [Fact]
    [UIThreadTest(false)]
    public void ValueIsCoercedToTheCurrentRange()
    {
        var bar = new ScrollBar();

        bar.Value = 150;
        Assert.Equal(100, bar.Value);

        bar.Value = -5;
        Assert.Equal(0, bar.Value);

        bar.Maximum = 50;
        bar.Value = 80;
        Assert.Equal(50, bar.Value);

        bar.Minimum = 60;
        Assert.Equal(60, bar.Value);

        bar.Maximum = 200;
        Assert.Equal(60, bar.Value);

        bar.Minimum = 0;
        Assert.Equal(60, bar.Value);
    }

    [Fact]
    [UIThreadTest(false)]
    public void SetValueAndClrWritesShareTheSameCoercedEffectiveValue()
    {
        var bar = new ScrollBar();
        var changes = new List<double>();
        using var subscription = bar.Subscribe(ScrollBar.ValueProperty, (_, args) => changes.Add(args.NewValue));

        bar.SetValue(ScrollBar.ValueProperty, 150);

        Assert.Equal(100, bar.Value);
        Assert.Equal([100d], changes);

        bar.SetValue(ScrollBar.ValueProperty, 100);
        Assert.Equal([100d], changes);
    }

    [Fact]
    [UIThreadTest(false)]
    public void NonFiniteInputFailsBeforeCommittingAndPreservesTheOldValue()
    {
        var bar = new ScrollBar { Value = 25 };

        Assert.Throws<ArgumentOutOfRangeException>(() => bar.Value = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => bar.Minimum = double.PositiveInfinity);
        Assert.Throws<ArgumentException>(() => bar.SmallChange = -1);
        Assert.Throws<ArgumentException>(() => bar.BarThickness = double.NaN);

        Assert.Equal(25, bar.Value);
    }

    [Theory]
    [InlineData(10d)]
    [InlineData(70d)]
    [UIThreadTest(false)]
    public void ClearingValueClampsTheResetValueAndOnlyNotifiesARealChange(double initialValue)
    {
        var bar = new ScrollBar { Minimum = 10, Value = initialValue };
        var changes = new List<double>();
        using var subscription = bar.Subscribe(ScrollBar.ValueProperty, (_, args) => changes.Add(args.NewValue));

        bar.ClearValue(ScrollBar.ValueProperty);

        Assert.Equal(10, bar.Value);
        if (initialValue == 10)
            Assert.Empty(changes);
        else
            Assert.Equal([10d], changes);

        bar.ClearValue(ScrollBar.ValueProperty);
        Assert.Equal(10, bar.Value);

        bar.Minimum = 0;
        Assert.Equal(10, bar.Value);
    }

    [Fact]
    [UIThreadTest(false)]
    public void DirectRangeWritesRejectInvalidInputBeforeChangingFields()
    {
        var bar = new ScrollBar { Minimum = 10, Maximum = 200, ViewportSize = 50, Value = 80 };

        Assert.Throws<ArgumentOutOfRangeException>(() => bar.SetValue(ScrollBar.MinimumProperty, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            bar.SetValue(ScrollBar.MaximumProperty, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => bar.SetValue(ScrollBar.ViewportSizeProperty, -1d));
        Assert.Throws<ArgumentOutOfRangeException>(() => bar.SetValue(ScrollBar.ValueProperty, double.NaN));

        Assert.Equal(10, bar.Minimum);
        Assert.Equal(200, bar.Maximum);
        Assert.Equal(50, bar.ViewportSize);
        Assert.Equal(80, bar.Value);

        bar.ClearValue(ScrollBar.MaximumProperty);
        Assert.Equal(100, bar.Maximum);
        Assert.Equal(80, bar.Value);
    }

    [Fact]
    [UIThreadTest(false)]
    public void OneWayValueBindingClampsSourceWritesAndKeepsTheSourceUnchanged()
    {
        var source = new ScrollBar { Maximum = 1000, Value = 300 };
        var target = new ScrollBar();
        target.Bind(ScrollBar.ValueProperty, source, ScrollBar.ValueProperty);

        Assert.Equal(100, target.Value);
        Assert.Equal(300, source.Value);

        target.Maximum = 50;
        target.Maximum = 200;
        Assert.Equal(50, target.Value);
        Assert.Equal(300, source.Value);
        Assert.True(target.IsBound(ScrollBar.ValueProperty));

        source.Value = 150;
        Assert.Equal(150, target.Value);
    }

    [Fact]
    [UIThreadTest(false)]
    public void TwoWayValueBindingAcceptsTheSourceSettersFinalValue()
    {
        var source = new ScrollBar { Maximum = 50, Value = 48 };
        var target = new ScrollBar();
        target.BindTwoWay(ScrollBar.ValueProperty, source, ScrollBar.ValueProperty);

        target.Value = 64;

        Assert.Equal(50, source.Value);
        Assert.Equal(50, target.Value);
    }

    [Fact]
    public void ArrowPressStepsOnceAndPointerClickedDoesNotRepeatIt()
    {
        var bar = new ScrollBar { Value = 50 };
        var host = new Panel();
        var (manager, _) = OpenBar(bar, host: host);
        try
        {
            var innerClicks = 0;
            var ancestorClicks = 0;
            bar.PointerClicked += (_, _) => innerClicks++;
            host.PointerClicked += (_, _) => ancestorClicks++;
            var windows = manager.Windows;
            windows.ProcessPointerMoved(new Point(8, 192));
            windows.ProcessPointerPressed(new Point(8, 192), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(66, bar.Value);

            windows.ProcessPointerReleased(new Point(8, 192), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(66, bar.Value);

            windows.ProcessPointerMoved(new Point(8, 8));
            windows.ProcessPointerPressed(new Point(8, 8), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(50, bar.Value);
            windows.ProcessPointerReleased(new Point(8, 8), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(2, innerClicks);
            Assert.Equal(0, ancestorClicks);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void TrackPressPagesTowardThePointer()
    {
        var bar = new ScrollBar { Value = 0 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var windows = manager.Windows;
            windows.ProcessPointerMoved(new Point(8, 120));
            windows.ProcessPointerPressed(new Point(8, 120), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(100, bar.Value);
            windows.ProcessPointerReleased(new Point(8, 120), MouseButton.Left, KeyModifiers.None);

            manager.UpdateFrame(new Size(240, 320), 0);
            windows.ProcessPointerMoved(new Point(8, 40));
            windows.ProcessPointerPressed(new Point(8, 40), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(0, bar.Value);
            windows.ProcessPointerReleased(new Point(8, 40), MouseButton.Left, KeyModifiers.None);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void ThumbDragKeepsGrabOffsetAndClampsOutsideTheBar()
    {
        var bar = new ScrollBar { Value = 0 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var windows = manager.Windows;
            windows.ProcessPointerMoved(new Point(8, 24));
            windows.ProcessPointerPressed(new Point(8, 24), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(0, bar.Value);

            windows.ProcessPointerMoved(new Point(8, 32));
            Assert.Equal(8d / 152d * 100d, bar.Value, 9);

            windows.ProcessPointerMoved(new Point(8, 400));
            Assert.Equal(100, bar.Value);

            windows.ProcessPointerReleased(new Point(8, 400), MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerMoved(new Point(8, 100));
            Assert.Equal(100, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void StandaloneWheelMovesAlongTheBarAxisAndConsumesChangedValues()
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var windows = manager.Windows;
            windows.ProcessPointerMoved(new Point(8, 100));
            var handled = windows.ProcessPointerWheel(new Point(8, 100), 0, -1, KeyModifiers.None);

            Assert.True(handled);
            Assert.Equal(98, bar.Value);

            bar.Value = 100;
            manager.UpdateFrame(new Size(240, 320), 0);
            windows.ProcessPointerMoved(new Point(8, 100));
            Assert.False(windows.ProcessPointerWheel(new Point(8, 100), 0, -1, KeyModifiers.None));
            Assert.Equal(100, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void HorizontalBarIgnoresAPlainVerticalWheel()
    {
        var bar = new ScrollBar { Orientation = Orientation.Horizontal, Value = 50 };
        var (manager, _) = OpenBar(bar, 200, 16);
        try
        {
            manager.Windows.ProcessPointerMoved(new Point(100, 8));
            Assert.False(manager.Windows.ProcessPointerWheel(new Point(100, 8), 0, -1, KeyModifiers.None));
            Assert.Equal(50, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void DisablingFocusAndWheelHandlingStillAllowsPointerSteps()
    {
        var bar = new ScrollBar { Focusable = false, IsWheelScrollingEnabled = false, Value = 50 };
        var (manager, menu) = OpenBar(bar);
        try
        {
            var windows = manager.Windows;
            windows.ProcessPointerMoved(new Point(8, 100));

            Assert.False(windows.ProcessPointerWheel(new Point(8, 100), 0, -1, KeyModifiers.None));
            Assert.Equal(50, bar.Value);

            windows.ProcessPointerPressed(new Point(8, 192), MouseButton.Left, KeyModifiers.None);
            Assert.Equal(66, bar.Value);
            Assert.Null(menu.FocusedElement);
            windows.ProcessPointerReleased(new Point(8, 192), MouseButton.Left, KeyModifiers.None);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void UnmodifiedNavigationKeysMoveAlongTheAxisAndConsume()
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, _) = OpenBar(bar);
        try
        {
            Assert.True(bar.Focus());

            var windows = manager.Windows;
            Assert.True(windows.ProcessKeyDown(Key.Down, KeyModifiers.None, false));
            Assert.Equal(66, bar.Value);

            Assert.False(windows.ProcessKeyDown(Key.Left, KeyModifiers.None, false));
            Assert.False(windows.ProcessKeyDown(Key.Down, KeyModifiers.Shift, false));
            Assert.Equal(66, bar.Value);

            windows.ProcessKeyDown(Key.PageDown, KeyModifiers.None, false);
            Assert.Equal(100, bar.Value);

            windows.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
            Assert.Equal(0, bar.Value);

            windows.ProcessKeyDown(Key.End, KeyModifiers.None, false);
            Assert.Equal(100, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void HorizontalNavigationUsesLeftAndRight()
    {
        var bar = new ScrollBar { Orientation = Orientation.Horizontal, Value = 50 };
        var (manager, _) = OpenBar(bar, 200, 16);
        try
        {
            Assert.True(bar.Focus());

            var windows = manager.Windows;
            windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
            Assert.Equal(66, bar.Value);

            windows.ProcessKeyDown(Key.Up, KeyModifiers.None, false);
            Assert.Equal(66, bar.Value);

            windows.ProcessKeyDown(Key.Left, KeyModifiers.None, false);
            Assert.Equal(50, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void StyleDrivenOrientationUpdatesThePseudoClass()
    {
        var bar = new ScrollBar { Width = 100, Height = 200 };
        var manager = new UIManager();
        var scene = new GameMenu(bar);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 200), 0);

        Assert.True(bar.HasPseudoClass(PseudoClass.Vertical));

        scene.SetStyleSheets([StyleSheet.Parse("ScrollBar { orientation: horizontal; }")]);
        manager.UpdateFrame(new Size(100, 200), 0);

        Assert.Equal(Orientation.Horizontal, bar.Orientation);
        Assert.True(bar.HasPseudoClass(PseudoClass.Horizontal));
        Assert.False(bar.HasPseudoClass(PseudoClass.Vertical));
        manager.Close();
    }

    [Fact]
    public void ChangingOrientationWhileTheThumbIsPressedCancelsTheDrag()
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, scene) = OpenBar(bar, width: 100);
        try
        {
            PressThumb(manager.Windows, bar);

            scene.SetStyleSheets([StyleSheet.Parse("ScrollBar { orientation: horizontal; }")]);
            manager.UpdateFrame(new Size(100, 200), 0);

            Assert.Equal(Orientation.Horizontal, bar.Orientation);
            var value = bar.Value;
            manager.Windows.ProcessPointerMoved(new Point(90, 190));
            Assert.Equal(value, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void StyleHidingAPressedBarCancelsInputWithoutSelectorMutationErrors()
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, scene) = OpenBar(bar);
        try
        {
            var thumb = PressThumb(manager.Windows, bar);

            scene.SetStyleSheets([StyleSheet.Parse("ScrollBar { visibility: hidden; }")]);
            manager.UpdateFrame(new Size(16, 200), 0);

            Assert.False(thumb.IsPressed);
            Assert.False(thumb.IsHovered);
            var value = bar.Value;
            manager.UpdateFrame(new Size(16, 200), 0, TimeSpan.FromMilliseconds(1000));
            manager.UpdateFrame(new Size(16, 200), 0, TimeSpan.FromMilliseconds(1400));
            Assert.Equal(value, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void DragWithoutMovementKeepsValueWithArrowsAndPadding()
    {
        var bar = new ScrollBar { Value = 50, Padding = new Thickness(3) };
        var (manager, _) = OpenBar(bar, width: 30);
        try
        {
            var thumb = FindPart(bar, "thumb");
            var point = thumb.LocalToWindow(new Point(2, 2));
            manager.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
            manager.Windows.ProcessPointerMoved(point);

            Assert.Equal(50, bar.Value, 8);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData(Orientation.Vertical)]
    [InlineData(Orientation.Horizontal)]
    public void FirstThumbDragSurvivesFocusInducedLayout(Orientation orientation)
    {
        var vertical = orientation == Orientation.Vertical;
        var size = vertical ? new Size(16, 200) : new Size(200, 16);
        var bar = new ScrollBar
        {
            Orientation = orientation,
            Width = size.Width,
            Height = size.Height,
            Value = 40
        };
        var manager = new UIManager();
        var menu = new GameMenu(bar);
        menu.SetBaseStyleSheets([StyleSheet.Parse("ScrollBar:focus { border-thickness: 1px; }")]);
        manager.Open(menu);
        manager.UpdateFrame(size, 0);
        try
        {
            var thumb = FindPart(bar, "thumb");
            var initialBounds = thumb.LayoutBounds;
            var point = thumb.LocalToWindow(new Point(2, 2));
            Assert.False(bar.IsFocused);
            var windows = manager.Windows;
            windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
            manager.UpdateFrame(size, 0);

            Assert.True(bar.IsFocused);
            Assert.NotEqual(initialBounds, thumb.LayoutBounds);
            windows.ProcessPointerMoved(point);
            Assert.Equal(40, bar.Value);

            var moved = vertical ? new Point(point.X, point.Y + 20) : new Point(point.X + 20, point.Y);
            windows.ProcessPointerMoved(moved);
            Assert.True(bar.Value > 40);

            windows.ProcessPointerReleased(moved, MouseButton.Left, KeyModifiers.None);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData(Orientation.Vertical, 1d)]
    [InlineData(Orientation.Horizontal, 1d)]
    [InlineData(Orientation.Vertical, 1.25d)]
    [InlineData(Orientation.Horizontal, 1.25d)]
    public void RoundedThumbStaysInsideTrackAndZeroPointerMovementDoesNotChangeValue(
        Orientation orientation, double scale)
    {
        var vertical = orientation == Orientation.Vertical;
        var bar = new ScrollBar { Orientation = orientation, ViewportSize = 17, Value = 100, Focusable = false };
        var (manager, _) = OpenBar(bar, vertical ? 16 : 200, vertical ? 200 : 16);
        manager.Surface.Scale = scale;
        manager.UpdateFrame(new Size(240, 320), 0);
        try
        {
            var track = FindPart(bar, "track");
            var thumb = FindPart(bar, "thumb");
            var trackEnd = vertical
                ? track.LayoutBounds.Y + track.LayoutBounds.Height
                : track.LayoutBounds.X + track.LayoutBounds.Width;
            var thumbEnd = vertical
                ? thumb.LayoutBounds.Y + thumb.LayoutBounds.Height
                : thumb.LayoutBounds.X + thumb.LayoutBounds.Width;
            Assert.Equal(trackEnd, thumbEnd, 8);

            bar.Value = 50;
            var local = thumb.LocalToWindow(new Point(2, 2));
            var point = new Point(local.X * scale, local.Y * scale);
            var changes = 0;
            bar.PropertyChanged += (_, eventArgs) =>
            {
                if (ReferenceEquals(eventArgs.Property, ScrollBar.ValueProperty))
                    changes++;
            };
            var windows = manager.Windows;
            windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerMoved(point);

            Assert.Equal(50, bar.Value);
            Assert.Equal(0, changes);
            windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData("release")]
    [InlineData("close")]
    public void ArrowHoldDoesNotResumeAfterCancellation(string finish)
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, menu) = OpenBar(bar);
        try
        {
            StartArrowHold(manager.Windows, bar);
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1000));
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1400));
            Assert.Equal(82, bar.Value);

            if (finish == "close")
            {
                manager.Close();
                manager.Open(menu);
            }
            else
            {
                manager.Windows.ProcessPointerReleased(new Point(8, 195), MouseButton.Left, KeyModifiers.None);
            }

            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1800));
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(2200));
            Assert.Equal(82, bar.Value);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData("disable-bar")]
    [InlineData("disable-host")]
    [InlineData("hide-host")]
    public void LosingInteractivityCancelsTheArrowHoldUntilAnotherPress(string cause)
    {
        var bar = new ScrollBar { Value = 50 };
        var host = new Panel();
        var (manager, _) = OpenBar(bar, host: host);
        try
        {
            StartArrowHold(manager.Windows, bar);
            switch (cause)
            {
                case "disable-bar": bar.IsEnabled = false; break;
                case "disable-host": host.IsEnabled = false; break;
                case "hide-host": host.Visibility = Visibility.Hidden; break;
            }

            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1000));
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1400));
            Assert.Equal(66, bar.Value);

            bar.IsEnabled = true;
            host.IsEnabled = true;
            host.Visibility = Visibility.Visible;
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(1800));
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(2200));
            Assert.Equal(66, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeavingAndReturningBetweenFramesRestartsTheInitialRepeatDelay(bool track)
    {
        var bar = new ScrollBar { Value = 50, Maximum = 1000, LargeChange = 100 };
        var (manager, _) = OpenBar(bar);
        try
        {
            var inside = new Point(8, track ? 150 : 192);
            var windows = manager.Windows;
            windows.ProcessPointerMoved(inside);
            windows.ProcessPointerPressed(inside, MouseButton.Left, KeyModifiers.None);
            var value = bar.Value;
            Assert.Equal(track ? 150 : 66, value);

            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.Zero);
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(350));
            Assert.Equal(value, bar.Value);

            windows.ProcessPointerMoved(new Point(100, 150));
            windows.ProcessPointerMoved(inside);
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(400));
            Assert.Equal(value, bar.Value);

            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(799));
            Assert.Equal(value, bar.Value);
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(800));
            Assert.Equal(value + (track ? 100 : 16), bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    [UIThreadTest(false)]
    public void StandaloneRangeChangeRefreshesGeometryAndKeepsArrangeValid()
    {
        var bar = new ScrollBar
        {
            ShowArrows = false,
            Value = 0,
            BorderThickness = Thickness.Zero,
            Padding = Thickness.Zero
        };
        bar.Measure(new Size(16, 200));
        bar.Arrange(new Rect(0, 0, 16, 200));
        var thumb = FindPart(bar, "thumb");
        Assert.True(bar.IsArrangeValid);
        Assert.Equal(0, thumb.LayoutBounds.Y);

        bar.Value = 50;

        Assert.True(bar.IsArrangeValid);
        Assert.Equal(50, bar.Value);
        Assert.Equal(92, thumb.LayoutBounds.Y);
    }

    [Fact]
    [UIThreadTest(false)]
    public void SynchronizeRangeDuringDirectArrangeDoesNotInvalidateTheHostPass()
    {
        var bar = new ScrollBar();
        var host = new SyncHost(bar);
        host.Measure(new Size(300, 200));
        host.Arrange(new Rect(0, 0, 250, 150));

        Assert.True(host.IsArrangeValid);
        Assert.True(bar.IsArrangeValid);
        Assert.Equal(25, bar.Value);

        host.Arrange(new Rect(0, 0, 120, 90));

        Assert.True(host.IsArrangeValid);
        Assert.True(bar.IsArrangeValid);
        Assert.Equal(25, bar.Value);
    }

    [Fact]
    public void AncestorDisableCancelsAThumbDrag()
    {
        var bar = new ScrollBar { Value = 0 };
        var host = new Panel();
        var (manager, _) = OpenBar(bar, host: host);
        try
        {
            PressThumb(manager.Windows, bar);
            var value = bar.Value;

            host.IsEnabled = false;
            manager.Windows.ProcessPointerMoved(new Point(8, 150));
            Assert.Equal(value, bar.Value);

            host.IsEnabled = true;
            manager.UpdateFrame(new Size(240, 320), 0);
            manager.Windows.ProcessPointerMoved(new Point(8, 150));
            Assert.Equal(value, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void ReattachedBarDoesNotResumeAStaleThumbDrag()
    {
        var bar = new ScrollBar { Value = 0 };
        var host = new Panel();
        var (manager, _) = OpenBar(bar, host: host);
        try
        {
            PressThumb(manager.Windows, bar);
            var value = bar.Value;

            Assert.True(host.Children.Remove(bar));
            manager.UpdateFrame(new Size(240, 320), 0);
            host.Children.Add(bar);
            manager.UpdateFrame(new Size(240, 320), 0);

            manager.Windows.ProcessPointerMoved(new Point(8, 150));
            Assert.Equal(value, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void SizeChangeCancelsTheStaleThumbGrabOffset()
    {
        var bar = new ScrollBar { Value = 0 };
        var (manager, _) = OpenBar(bar);
        try
        {
            PressThumb(manager.Windows, bar);
            Assert.Equal(0, bar.Value);

            bar.Height = 300;
            manager.UpdateFrame(new Size(240, 320), 0);
            Assert.Equal(0, bar.Value);

            manager.Windows.ProcessPointerMoved(new Point(8, 150));
            Assert.Equal(0, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void ThumbDragSurvivesValueUpdates()
    {
        var bar = new ScrollBar { Value = 0 };
        var (manager, _) = OpenBar(bar);
        try
        {
            PressThumb(manager.Windows, bar);

            manager.Windows.ProcessPointerMoved(new Point(8, 150));
            var first = bar.Value;
            Assert.True(first > 0);

            manager.Windows.ProcessPointerMoved(new Point(8, 160));
            Assert.True(bar.Value > first);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void LongFrameStallExecutesOneRepeatWithoutCatchingUp()
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, _) = OpenBar(bar);
        try
        {
            StartArrowHold(manager.Windows, bar);
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(0));
            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(5000));
            Assert.Equal(82, bar.Value);

            manager.UpdateFrame(new Size(240, 320), 0, TimeSpan.FromMilliseconds(5016));
            Assert.Equal(82, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void FocusedMinimumThumbLengthStyleRefreshesGeometry()
    {
        var bar = new ScrollBar { ShowArrows = false, Value = 0 };
        var (manager, scene) = OpenBar(bar);
        try
        {
            var thumb = FindPart(bar, "thumb");
            scene.SetStyleSheets([StyleSheet.Parse("ScrollBar:focus { minimum-thumb-length: 60; }")]);
            manager.UpdateFrame(new Size(16, 200), 0);
            Assert.Equal(16, thumb.LayoutBounds.Height);

            Assert.True(bar.Focus());
            manager.UpdateFrame(new Size(16, 200), 0);

            Assert.Equal(60, thumb.LayoutBounds.Height);
            Assert.True(bar.IsArrangeValid);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData("bar-thickness")]
    [InlineData("minimum-thumb-length")]
    public void NegativeStyleLengthsAreRejectedBeforeCommit(string propertyName)
    {
        var bar = new ScrollBar();
        var manager = new UIManager();
        var scene = new GameMenu(bar);
        manager.Open(scene);
        manager.UpdateFrame(new Size(16, 200), 0);

        var oldThickness = bar.BarThickness;
        var oldThumbLength = bar.MinimumThumbLength;
        scene.SetStyleSheets([StyleSheet.Parse($"ScrollBar {{ {propertyName}: -4; }}", "scrollbar.css")]);
        var error = Assert.Throws<StyleParseException>(() => manager.UpdateFrame(new Size(16, 200), 0));

        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.Equal("scrollbar.css", error.SourceName);
        Assert.Equal(1, error.Line);
        Assert.Equal(13, error.Column);
        Assert.Equal(propertyName.Length, error.Length);
        Assert.Contains("scrollbar.css(1:13)", error.Message);
        Assert.Contains(propertyName, error.Message);
        Assert.Equal("value", Assert.IsType<ArgumentException>(error.InnerException).ParamName);
        Assert.Equal(oldThickness, bar.BarThickness);
        Assert.Equal(oldThumbLength, bar.MinimumThumbLength);
        scene.SetStyleSheets([StyleSheet.Parse($"ScrollBar {{ {propertyName}: 0; }}")]);
        manager.UpdateFrame(new Size(16, 200), 0);
        Assert.Equal(0, propertyName == "bar-thickness" ? bar.BarThickness : bar.MinimumThumbLength);
        manager.Close();
    }

    [Fact]
    public void HorizontalBarMergesDeltaXWithShiftDeltaY()
    {
        var bar = new ScrollBar { Orientation = Orientation.Horizontal, Value = 0 };
        var (manager, _) = OpenBar(bar, 200, 16);
        try
        {
            manager.Windows.ProcessPointerMoved(new Point(100, 8));
            var handled = manager.Windows.ProcessPointerWheel(new Point(100, 8), -1, -1, KeyModifiers.Shift);

            Assert.True(handled);
            Assert.Equal(96, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingFromTheInitialStepDoesNotRestartRepeat(bool track)
    {
        var bar = new ScrollBar { Value = 50 };
        var (manager, scene) = OpenBar(bar);
        using var subscription = bar.Subscribe(ScrollBar.ValueProperty, (_, _) => manager.Close());
        var part = FindPart(bar, track ? "track" : "increase");
        var position = part.LocalToWindow(new Point(8, part.LayoutBounds.Height - 2));

        manager.Windows.ProcessPointerPressed(position, MouseButton.Left, KeyModifiers.None);
        var value = bar.Value;
        Assert.False(scene.IsOpen);
        manager.Open(scene);
        try
        {
            UIToolkit.UpdateFrame(TimeSpan.Zero);
            UIToolkit.UpdateFrame(TimeSpan.FromSeconds(1));
            Assert.Equal(value, bar.Value);
        }
        finally
        {
            manager.Close();
        }
    }

    private static (UIManager Manager, GameMenu Menu) OpenBar(
        ScrollBar bar,
        double width = 16,
        double height = 200,
        Panel? host = null)
    {
        bar.Width = width;
        bar.Height = height;
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        bar.VerticalAlignment = VerticalAlignment.Top;
        host?.Children.Add(bar);
        var menu = new GameMenu(host is null ? bar : host);
        menu.SetBaseStyleSheets([]);
        var manager = new UIManager();
        manager.Open(menu);
        manager.UpdateFrame(new Size(240, 320), 0);
        return (manager, menu);
    }

    private static void StartArrowHold(WindowManager windows, ScrollBar bar)
    {
        windows.ProcessPointerMoved(new Point(8, 192));
        windows.ProcessPointerPressed(new Point(8, 192), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(66, bar.Value);
        windows.ProcessPointerMoved(new Point(8, 195));
    }

    private static ScrollBarPart PressThumb(WindowManager windows, ScrollBar bar)
    {
        var thumb = FindPart(bar, "thumb");
        var point = thumb.LocalToWindow(new Point(2, 2));
        windows.ProcessPointerMoved(point);
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(thumb.IsPressed);
        return thumb;
    }

    private static ScrollBarPart FindPart(ScrollBar bar, string role) =>
        Assert.IsType<ScrollBarPart>(bar.Children.Single(node => node.Classes.Contains($"scrollbar-{role}")));

    private sealed class SyncHost : Control
    {
        internal SyncHost(ScrollBar bar) => Children.Add(bar);

        protected override Size MeasureContent(Size availableSize)
        {
            var bar = (ScrollBar)Children[0];
            bar.Measure(new Size(16, availableSize.Height));
            return new Size(16, availableSize.Height);
        }

        protected override void ArrangeContent(Rect contentBounds)
        {
            var bar = (ScrollBar)Children[0];
            bar.SynchronizeRange(0, 100, 50, 25);
            bar.Arrange(new Rect(contentBounds.X, contentBounds.Y, 16, contentBounds.Height));
        }
    }
}