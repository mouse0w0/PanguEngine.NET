using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using CursorShape = PanguEngine.Windowing.CursorShape;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class WindowManagerTests
{
    [Fact]
    public void WindowMeasuresContentAndPublishesActualBoundsSeparatelyFromRequests()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(200, 120));
        var content = new WindowLayoutProbe { CoreDesiredSize = new Size(24, 12) };
        var window = new Window(content);
        var changes = new List<Rect>();
        using var subscription = window.Subscribe(Window.BoundsProperty, (_, args) => changes.Add(args.NewValue));
        Assert.True(Window.BoundsProperty.IsReadOnly);
        window.Show();
        windows.PrepareFrame();
        Assert.Equal(new Rect(0, 0, 24, 12), Assert.Single(changes));

        window.X = 10.2;
        window.Y = 15.2;
        window.Width = 50.2;
        window.Height = 30.2;
        Assert.Single(changes);
        windows.PrepareFrame();
        Assert.Equal(new Rect(10, 15, 51, 31), window.Bounds);
        Assert.Equal(10.2, window.X);
        Assert.Equal(15.2, window.Y);
        Assert.Equal(50.2, window.Width);
        Assert.Equal(30.2, window.Height);
        window.ClearValue(Window.HeightProperty);
        windows.PrepareFrame();
        Assert.Equal(new Size(51, 120), content.LastMeasureConstraint);
        Assert.Equal(new Rect(10, 15, 51, 12), window.Bounds);
        content.Width = 36;
        window.ClearValue(Window.WidthProperty);
        windows.PrepareFrame();
        Assert.Equal(new Rect(10, 15, 36, 12), window.Bounds);
        window.X = double.NaN;
        window.Y = double.NaN;
        window.Content = null;
        window.Width = 30;
        window.Height = 10;
        windows.PrepareFrame();
        Assert.Equal(new Rect(0, 0, 30, 10), window.Bounds);
    }

    [Fact]
    public void WindowConstrainsMeasurementAndPlacementWithoutReplacingRequestedDimensions()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 80));
        var content = new WindowLayoutProbe { CoreDesiredSize = new Size(90, 12) };
        var window = new Window(content) { Height = 10, MinHeight = 30, MaxWidth = 50.2 };
        window.Show();
        windows.PrepareFrame();
        Assert.Equal(new Size(51, 30), content.LastMeasureConstraint);
        Assert.Equal(new Size(51, 30), window.Bounds.Size);

        window.MinWidth = 120;
        windows.PrepareFrame();
        Assert.Equal(new Size(120, 30), content.LastMeasureConstraint);
        Assert.Equal(new Size(120, 30), window.Bounds.Size);

        window.ClearValue(Window.MinWidthProperty);
        window.ClearValue(Window.MaxWidthProperty);
        window.ClearValue(Window.MinHeightProperty);
        windows.PrepareFrame();
        Assert.Equal(new Size(90, 10), window.Bounds.Size);
    }

    [Fact]
    public void FillSurfaceFollowsTheViewportAndRestoresRequestedGeometryWithoutChangingFocus()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        var content = new WindowLayoutProbe();
        var tool = new Window(content) { X = 10, Y = 15, Width = 50, Height = 30 };
        var changes = new List<bool>();
        using var subscription = tool.Subscribe(Window.FillSurfaceProperty, (_, args) => changes.Add(args.NewValue));
        tool.Show();
        var active = new Window();
        active.Show();
        surface.Resize(new Size(200, 120));
        windows.PrepareFrame();
        Assert.Equal(new Rect(10, 15, 50, 30), tool.Bounds);

        tool.FillSurface = true;
        windows.PrepareFrame();
        Assert.Equal(surface.Bounds, tool.Bounds);
        Assert.Equal(new Size(200, 120), content.LastMeasureConstraint);
        Assert.Equal(10, tool.X);
        Assert.Equal(15, tool.Y);
        tool.X = 6;
        tool.Y = 8;
        tool.MaxWidth = 40;
        surface.Scale = 2;
        surface.Resize(new Size(301, 181));
        windows.PrepareFrame();
        Assert.Equal(new Rect(0, 0, 150.5, 90.5), tool.Bounds);
        Assert.Equal(tool.Bounds.Size, content.LastArrangeSize);
        Assert.Null(windows.BackgroundWindow);
        Assert.Same(active, windows.FocusedWindow);

        tool.FillSurface = false;
        windows.PrepareFrame();
        Assert.Equal(new Rect(6, 8, 40, 30), tool.Bounds);
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public void SurfaceScaleChangeInvalidatesAndReflowsWindowContent()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Scale = 2;
        surface.Resize(new Size(100, 80));
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
        var window = new Window(root) { FillSurface = true };
        window.Show();

        windows.PrepareFrame();

        Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 50, 40), root.Bounds);

        surface.Scale = 4;
        Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);

        windows.PrepareFrame();

        Assert.Equal(new Size(25, 20), root.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 25, 20), root.Bounds);
    }

    [Fact]
    public void WindowInstanceUsesTheAttachedSurfaceUntilClosedAndCanReopen()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        var editor = new Button();
        var window = new Window(editor) { X = 2, Y = 4, Width = 30, Height = 20 };
        var surfaces = new List<Surface?>();
        var visibility = new List<bool>();
        using var observeSurface = window.Subscribe(Window.SurfaceProperty, (_, args) => surfaces.Add(args.NewValue));
        using var observeVisibility =
            window.Subscribe(Window.IsVisibleProperty, (_, args) => visibility.Add(args.NewValue));

        window.Show();
        Assert.Same(surface, window.Surface);
        Assert.Same(window, windows.FocusedWindow);
        Assert.True(editor.Focus());
        window.Hide();
        Assert.True(window.IsOpen);
        Assert.Same(surface, window.Surface);
        Assert.Null(windows.FocusedWindow);
        Assert.False(editor.IsFocused);
        window.Show();
        Assert.True(editor.IsFocused);
        window.Close();
        Assert.Null(window.Surface);
        Assert.Same(window, editor.Window);
        window.Show();
        Assert.Null(window.FocusedElement);
        Assert.Equal([surface, null, surface], surfaces);
        Assert.Equal([true, false, true, false, true], visibility);
    }

    [Fact]
    public void BackgroundRetainsItsOwnBoundsAndActivatingItDoesNotCoverRegularWindows()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(200, 100));
        var bounds = new Rect(10, 10, 100, 60);
        var background = new Window(new Panel())
        {
            X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height
        };
        var tool = new Window(new Button()) { X = 20, Y = 20, Width = 40, Height = 30 };
        var child = new Window();
        windows.SetBackgroundWindow(background);
        child.Show(background);
        tool.Show();
        background.Focus();
        windows.PrepareFrame();
        Assert.Equal(bounds, background.Bounds);
        Assert.Same(background, windows.FocusedWindow);
        Click(windows, new Point(25, 25));
        Assert.Same(tool, windows.FocusedWindow);

        Click(windows, new Point(150, 80));
        Assert.Null(windows.FocusedWindow);
        tool.Focus();

        windows.SetBackgroundWindow(new Window());
        Assert.False(background.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(tool, windows.FocusedWindow);
        tool.Close();
        Assert.Same(windows.BackgroundWindow, windows.FocusedWindow);
        windows.SetBackgroundWindow(null);
        Assert.Null(windows.FocusedWindow);
    }

    [Fact]
    public void OwnedWindowsKeepTheirVisibilityIntentAndCloseFromTheLeaves()
    {
        var owner = new Window();
        var child = new Window();
        var anchor = new Button();
        var detail = new Window(anchor);
        var hidden = new Window();
        var popup = new Popup { Content = new Button() };
        var changes = new List<Window?>();
        Assert.True(Window.OwnerProperty.IsReadOnly);
        using var observe = child.Subscribe(Window.OwnerProperty, (_, args) =>
        {
            Assert.Same(args.NewValue, child.Owner);
            Assert.Same(args.NewValue?.Surface, child.Surface);
            Assert.Equal(args.NewValue is not null, owner.OwnedWindows.Contains(child));
            changes.Add(args.NewValue);
        });
        owner.Show();
        child.Show(owner);
        detail.Show(child);
        hidden.Show(owner);
        hidden.Hide();
        popup.Show(anchor);
        Assert.Same(detail, popup.Owner);
        Assert.Same(anchor, popup.OwnerElement);
        Assert.Same(popup, Assert.Single(detail.OwnedWindows));
        Assert.Same(owner.Surface, detail.Surface);

        owner.Hide();
        Assert.False(popup.IsOpen);
        Assert.Null(popup.Owner);
        Assert.Null(popup.OwnerElement);
        Assert.Empty(detail.OwnedWindows);
        Assert.True(detail.IsOpen);
        Assert.False(detail.IsVisible);
        Assert.False(child.IsVisible);
        Assert.Null(UIToolkit.WindowManager.FocusedWindow);
        owner.Show();
        Assert.True(child.IsVisible);
        Assert.True(detail.IsVisible);
        Assert.False(hidden.IsVisible);
        Assert.False(popup.IsOpen);
        owner.Hide();
        detail.Hide();
        owner.Show();
        Assert.False(detail.IsVisible);

        var closed = new List<Window>();
        foreach (var window in new[] { owner, child, detail })
        {
            window.Subscribe(Window.IsOpenProperty, (_, args) =>
            {
                if (!args.NewValue)
                    closed.Add(window);
            });
        }

        owner.Close();
        Assert.Equal([detail, child, owner], closed);
        Assert.Equal([owner, null], changes);
        Assert.Empty(owner.OwnedWindows);
        Assert.Empty(child.OwnedWindows);
        Assert.False(hidden.IsOpen);
        Assert.Null(detail.Surface);
    }

    [Fact]
    public void OwnerCannotCoverChildOrBeReplacedWhileChildIsOpen()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Window(new Button()) { Width = 80, Height = 80 };
        var child = new Window(new Button()) { X = 20, Y = 20, Width = 60, Height = 60 };
        var other = new Window();
        owner.Show();
        child.Show(owner);
        other.Show();
        Assert.Throws<InvalidOperationException>(() => child.Show(other));
        Assert.Same(owner, child.Owner);
        owner.Focus();
        windows.PrepareFrame();
        Click(windows, new Point(30, 30));
        Assert.Same(child, windows.FocusedWindow);
        other.Focus();
        child.Focus();
        child.Close();
        Assert.Same(owner, windows.FocusedWindow);
        child.Show(other);
        Assert.Same(other, child.Owner);
        Assert.Empty(owner.OwnedWindows);
    }

    [Fact]
    public void TopMostChangesDrawingAndHoverWithoutTakingKeyboardFocus()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var draws = new List<string>();
        var pin = new WindowLayoutProbe { DrawAction = _ => draws.Add("pin") };
        var editor = new WindowLayoutProbe { Focusable = true, DrawAction = _ => draws.Add("editor") };
        var tool = new Window(pin) { Width = 60, Height = 40 };
        var active = new Window(editor) { Width = 60, Height = 40 };
        var changes = new List<bool>();
        using var subscription = tool.Subscribe(Window.TopMostProperty, (_, args) => changes.Add(args.NewValue));
        Assert.False(tool.TopMost);
        tool.Show();
        active.Show();
        windows.PrepareFrame();
        Assert.True(editor.Focus());
        windows.ProcessPointerMoved(new Point(10, 10));
        Assert.True(editor.IsHovered);

        tool.TopMost = true;
        tool.TopMost = true;
        Assert.True(pin.IsHovered);
        Assert.False(editor.IsHovered);
        Assert.True(editor.IsFocused);
        active.Focus();
        windows.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["editor", "pin"], draws);

        tool.TopMost = false;
        Assert.True(editor.IsHovered);
        Assert.True(editor.IsFocused);
        Assert.Equal([true, false], changes);
        draws.Clear();
        windows.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["pin", "editor"], draws);
    }

    [Fact]
    public void TopMostBranchesKeepOwnerOrderAndLocalSettingsAcrossActivationAndReopening()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Window(new Button()) { Width = 60, Height = 40, TopMost = true };
        var child = new Window(new Button()) { Width = 60, Height = 40 };
        var peer = new Window(new Button()) { Width = 60, Height = 40, TopMost = true };
        var regular = new Window(new Button()) { Width = 60, Height = 40 };
        owner.Show();
        child.Show(owner);
        peer.Show();
        regular.Show();
        windows.PrepareFrame();
        var temporary = new Window();
        temporary.Show();
        temporary.Close();
        Assert.Same(peer, windows.FocusedWindow);
        regular.Focus();
        ClickAndExpect(peer);
        owner.Focus();
        regular.Focus();
        ClickAndExpect(child);
        Assert.False(child.TopMost);

        child.TopMost = true;
        owner.TopMost = false;
        regular.Focus();
        regular.Close();
        Assert.Same(child, windows.FocusedWindow);
        child.TopMost = false;
        ClickAndExpect(peer);
        peer.Hide();
        Assert.Same(child, windows.FocusedWindow);
        owner.TopMost = true;
        child.Close();
        child.Show();
        windows.PrepareFrame();
        ClickAndExpect(owner);

        void ClickAndExpect(Window expected)
        {
            Click(windows, new Point(10, 10));
            Assert.Same(expected, windows.FocusedWindow);
        }
    }

    [Fact]
    public void RegularWindowDrawingUsesItsScaledAndClippedOutputRectangle()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Scale = 1.5;
        surface.Resize(new Size(96, 72));
        var content = new WindowLayoutProbe
        {
            DrawAction = context => context.FillRectangle(new Rect(0, 0, 20, 20), Color.White)
        };
        var window = new Window(content) { X = 10, Y = 8, Width = 12, Height = 10 };
        window.Show();
        windows.PrepareFrame();
        var commands = new DrawCommandList();
        windows.AppendDrawCommands(commands);
        var builder = new DrawBuilder();

        builder.Build(commands, 96, 72);

        Assert.Equal(15f, builder.Vertices[0].X);
        Assert.Equal(12f, builder.Vertices[0].Y);
        Assert.Equal(33f, builder.Vertices[2].X);
        Assert.Equal(27f, builder.Vertices[2].Y);
    }

    [Fact]
    public void ClickingAnExposedWindowBringsItsLocalContentToTheFront()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(120, 100));
        var panel = new Canvas();
        var leftButton = new Button { Width = 35, Height = 20 };
        Canvas.SetLeft(leftButton, 5);
        Canvas.SetTop(leftButton, 5);
        panel.Children.Add(leftButton);
        var rightButton = new Button();
        var left = new Window(panel) { X = 30, Y = 20, Width = 60, Height = 40 };
        var right = new Window(rightButton) { X = 45, Y = 20, Width = 60, Height = 40 };
        var clicks = 0;
        leftButton.Click += (_, _) => clicks++;
        left.Show();
        right.Show();
        windows.PrepareFrame();
        Assert.True(rightButton.Focus());

        Click(windows, new Point(40, 30));
        Click(windows, new Point(50, 30));

        Assert.Equal(2, clicks);
        Assert.Same(left, windows.FocusedWindow);
        Assert.True(leftButton.IsFocused);
        Assert.False(rightButton.IsFocused);

        left.Hide();

        Assert.Same(right, windows.FocusedWindow);
        Assert.True(rightButton.IsFocused);
        Assert.True(left.IsOpen);
    }

    [Fact]
    public void WindowObserversSeeFocusMoveWhenTheActiveWindowIsHidden()
    {
        var first = new Window();
        var second = new Window();
        first.Show();
        second.Show();
        var firstFocus = new List<bool>();
        var secondFocus = new List<bool>();
        using var observeFirst = first.Subscribe(Window.IsFocusedProperty, (_, args) => firstFocus.Add(args.NewValue));
        using var observeSecond =
            second.Subscribe(Window.IsFocusedProperty, (_, args) => secondFocus.Add(args.NewValue));

        second.Hide();

        Assert.Equal([true], firstFocus);
        Assert.Equal([false], secondFocus);
    }

    [Fact]
    public void ClosingAnInactiveWindowDoesNotTakeFocusBackFromTheGame()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var first = new Window(new Panel()) { X = 10, Y = 10, Width = 30, Height = 30 };
        var second = new Window(new Panel()) { X = 20, Y = 20, Width = 30, Height = 30 };
        first.Show();
        second.Show();
        windows.PrepareFrame();

        Assert.True(windows.ProcessPointerPressed(new Point(80, 80), MouseButton.Left, KeyModifiers.None));
        windows.ProcessPointerReleased(new Point(80, 80), MouseButton.Left, KeyModifiers.None);
        Assert.Null(windows.FocusedWindow);

        first.Close();

        Assert.True(second.IsVisible);
        Assert.Null(windows.FocusedWindow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleasingOnAClippedOrCoveredButtonEndsThePressWithoutClicking(bool covered)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(covered ? 120 : 100, 100));
        var button = new Button();
        var clicks = 0;
        var releases = 0;
        button.Click += (_, _) => clicks++;
        button.PointerReleased += (_, _) => releases++;
        var window = new Window(button) { X = 80, Y = 20, Width = 40, Height = 30 };
        window.Show();
        if (covered)
            new Window { X = 100, Y = 20, Width = 20, Height = 30, TopMost = true }.Show();
        windows.PrepareFrame();

        windows.ProcessPointerPressed(new Point(90, 30), MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        windows.ProcessPointerReleased(new Point(105, 30), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, releases);
        Assert.False(button.IsPressed);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void MovingAWindowFromAHoverCallbackClearsHoverBeforeDrawing()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var node = new Panel { Cursor = CursorShape.Hand };
        var window = new Window(node) { X = 10, Y = 10, Width = 20, Height = 20 };
        node.PointerEntered += (_, _) => window.X = 50;
        windows.SetBackgroundWindow(new Window(new Panel()) { FillSurface = true });
        window.Show();
        windows.SynchronizePointerPosition(new Point(15, 15));

        windows.PrepareFrame();

        Assert.False(node.IsHovered);
        Assert.Equal(CursorShape.Arrow, windows.PointerCursor);
    }

    private static void Click(WindowManager windows, Point point)
    {
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
    }
}
