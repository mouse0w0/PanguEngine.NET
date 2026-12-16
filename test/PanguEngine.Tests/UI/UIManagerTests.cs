using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.Registries;
using PanguEngine.Threading;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using static PanguEngine.Tests.UI.TestThread;
using CursorShape = PanguEngine.Windowing.CursorShape;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class UIManagerTests
{
    [Fact]
    public void PointerCursorFollowsOnlyTheCurrentSceneAcrossItsLifecycle()
    {
        var manager = new UIManager();
        var first = new GameMenu(new Panel { Cursor = CursorShape.Hand });
        var second = new GameMenu(new Panel { Cursor = CursorShape.Crosshair });
        var notifications = 0;
        CursorShape? sceneChangeCursor = null;
        manager.CurrentMenuChanged += (_, _) => sceneChangeCursor = manager.Windows.PointerCursor;
        manager.Windows.PointerCursorChanged += (sender, _) =>
        {
            Assert.Same(manager.Windows, sender);
            notifications++;
        };
        manager.Open(first);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));
        Assert.Equal(CursorShape.Hand, manager.Windows.PointerCursor);
        var beforeEqualUpdate = notifications;
        manager.Windows.SynchronizePointerPosition(new Point(6, 5));
        Assert.Equal(beforeEqualUpdate, notifications);

        var beforeSceneSwitch = notifications;
        sceneChangeCursor = null;
        manager.Open(second);
        Assert.Equal(beforeSceneSwitch, notifications);
        Assert.Equal(CursorShape.Arrow, sceneChangeCursor);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));
        Assert.Equal(CursorShape.Crosshair, manager.Windows.PointerCursor);
        first.FillSurface = false;
        first.X = 50;
        first.Y = 50;
        first.Width = 40;
        first.Height = 40;
        first.Show();
        manager.UpdateFrame(new Size(100, 100), 0);
        var beforeOldSceneChanges = notifications;
        first.ProcessPointerMoved(new Point(5, 5));
        Assert.Equal(CursorShape.Hand, first.PointerCursor);
        Assert.Equal(CursorShape.Crosshair, manager.Windows.PointerCursor);
        Assert.Equal(beforeOldSceneChanges, notifications);
        first.Close();

        var beforeClose = notifications;
        sceneChangeCursor = null;
        manager.Close();
        Assert.Equal(beforeClose, notifications);
        Assert.Equal(CursorShape.Arrow, manager.Windows.PointerCursor);
        Assert.Equal(CursorShape.Arrow, sceneChangeCursor);
        manager.Open(second);
        var beforeReopenedHover = notifications;
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(CursorShape.Crosshair, manager.Windows.PointerCursor);
        Assert.True(notifications > beforeReopenedHover);
        var beforeDestroy = notifications;
        sceneChangeCursor = null;
        manager.Destroy();
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));
        Assert.Equal(beforeDestroy, notifications);
        Assert.Equal(CursorShape.Arrow, manager.Windows.PointerCursor);
        Assert.Equal(CursorShape.Arrow, sceneChangeCursor);
    }

    [Fact]
    public void PointerCursorNotificationCanReplaceTheCurrentScene()
    {
        var manager = new UIManager();
        var firstRoot = new Panel { Cursor = CursorShape.Hand };
        var first = new GameMenu(firstRoot);
        var second = new GameMenu(new Panel { Cursor = CursorShape.Crosshair });
        manager.Open(first);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));
        manager.Windows.PointerCursorChanged += (_, _) =>
        {
            if (ReferenceEquals(manager.CurrentMenu, first))
                manager.Open(second);
        };

        firstRoot.Cursor = CursorShape.Wait;

        Assert.Same(second, manager.CurrentMenu);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));
        Assert.Equal(CursorShape.Crosshair, manager.Windows.PointerCursor);
        manager.Destroy();
    }

    [Fact]
    public void WindowMeasuresContentAndPublishesActualBoundsSeparatelyFromRequests()
    {
        var ui = new UIManager();
        var content = new TestNode { CoreDesiredSize = new Size(24, 12) };
        var window = new Window(content);
        var changes = new List<Rect>();
        using var subscription = window.Subscribe(Window.BoundsProperty, (_, args) => changes.Add(args.NewValue));
        Assert.True(Window.BoundsProperty.IsReadOnly);
        window.Show();
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(0, 0, 24, 12), Assert.Single(changes));

        window.X = 10.2;
        window.Y = 15.2;
        window.Width = 50.2;
        window.Height = 30.2;
        Assert.Single(changes);
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(10, 15, 51, 31), window.Bounds);
        Assert.Equal(10.2, window.X);
        Assert.Equal(15.2, window.Y);
        Assert.Equal(50.2, window.Width);
        Assert.Equal(30.2, window.Height);
        window.ClearValue(Window.HeightProperty);
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Size(51, 120), content.LastMeasureConstraint);
        Assert.Equal(new Rect(10, 15, 51, 12), window.Bounds);
        content.Width = 36;
        window.ClearValue(Window.WidthProperty);
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(10, 15, 36, 12), window.Bounds);
        window.X = double.NaN;
        window.Y = double.NaN;
        window.Content = null;
        window.Width = 30;
        window.Height = 10;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(0, 0, 30, 10), window.Bounds);
        ui.Destroy();
    }

    [Fact]
    public void WindowConstrainsMeasurementAndPlacementWithoutReplacingRequestedDimensions()
    {
        var ui = new UIManager();
        var content = new TestNode { CoreDesiredSize = new Size(90, 12) };
        var window = new Window(content) { Height = 10, MinHeight = 30, MaxWidth = 50.2 };
        window.Show();
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Size(51, 30), content.LastMeasureConstraint);
        Assert.Equal(new Size(51, 30), window.Bounds.Size);

        window.MinWidth = 120;
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Size(120, 30), content.LastMeasureConstraint);
        Assert.Equal(new Size(120, 30), window.Bounds.Size);

        window.ClearValue(Window.MinWidthProperty);
        window.ClearValue(Window.MaxWidthProperty);
        window.ClearValue(Window.MinHeightProperty);
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Size(90, 10), window.Bounds.Size);
        ui.Destroy();
    }

    [Fact]
    public void FillSurfaceFollowsTheViewportAndRestoresRequestedGeometryWithoutChangingFocus()
    {
        var ui = new UIManager();
        var content = new TestNode();
        var tool = new Window(content) { X = 10, Y = 15, Width = 50, Height = 30 };
        var changes = new List<bool>();
        using var subscription = tool.Subscribe(Window.FillSurfaceProperty, (_, args) => changes.Add(args.NewValue));
        tool.Show();
        var active = new Window();
        active.Show();
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(10, 15, 50, 30), tool.Bounds);

        tool.FillSurface = true;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(ui.Surface.Bounds, tool.Bounds);
        Assert.Equal(new Size(200, 120), content.LastMeasureConstraint);
        Assert.Equal(10, tool.X);
        Assert.Equal(15, tool.Y);
        tool.X = 6;
        tool.Y = 8;
        tool.MaxWidth = 40;
        ui.Surface.Scale = 2;
        ui.UpdateFrame(new Size(301, 181), 0);
        Assert.Equal(new Rect(0, 0, 150.5, 90.5), tool.Bounds);
        Assert.Equal(tool.Bounds.Size, content.LastArrangeSize);
        Assert.Null(ui.Windows.BackgroundWindow);
        Assert.Same(active, ui.Windows.FocusedWindow);

        tool.FillSurface = false;
        ui.UpdateFrame(new Size(301, 181), 0);
        Assert.Equal(new Rect(6, 8, 40, 30), tool.Bounds);
        Assert.Equal([true, false], changes);
        ui.Destroy();
    }

    [Fact]
    public void PopupPositionOverridesAnchorAndKeepsRequestedGeometryAcrossSurfaceChanges()
    {
        var ui = new UIManager();
        var anchor = new Panel();
        var owner = new Window(anchor) { X = 10, Y = 20, Width = 40, Height = 20 };
        owner.Show();
        var popup = new Popup
        {
            Content = new Panel { Width = 16, Height = 12 },
            X = 80, Y = 60,
            Width = 50, Height = 30,
            OffsetX = 3,
            OffsetY = 4
        };
        popup.Show(owner);
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Rect(50, 50, 50, 30), popup.Bounds);
        ui.UpdateFrame(new Size(40, 20), 0);
        Assert.Equal(new Rect(0, 0, 40, 20), popup.Bounds);
        owner.X = 30;
        owner.Y = 40;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(80, 60, 50, 30), popup.Bounds);
        popup.FillSurface = true;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(ui.Surface.Bounds, popup.Bounds);
        popup.FillSurface = false;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(80, 60, 50, 30), popup.Bounds);
        popup.X = double.NaN;
        popup.ClearValue(Window.YProperty);
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(33, 44, 50, 30), popup.Bounds);
        popup.Width = double.NaN;
        popup.Height = double.NaN;
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(33, 44, 16, 12), popup.Bounds);
        popup.Close();
        popup.Show(anchor);
        ui.UpdateFrame(new Size(200, 120), 0);
        Assert.Equal(new Rect(33, 64, 16, 12), popup.Bounds);
        ui.Destroy();
    }

    [Fact]
    public void PopupAnchorsAndFlipsOnlyOnTheAxisWithoutAnExplicitCoordinate()
    {
        var ui = new UIManager();
        var owner = new Window { X = 60, Y = 60, Width = 20, Height = 10 };
        owner.Show();
        var content = new TestNode { CoreDesiredSize = new Size(30, 20) };
        var popup = new Popup
        {
            Content = content, X = 0,
            TargetLocation = AnchorLocation.BottomRight, OffsetX = 3, OffsetY = 4
        };
        popup.Show(owner);
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Size(100, 56), content.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 36, 30, 20), popup.Bounds);

        popup.MinHeight = 70;
        ui.UpdateFrame(new Size(100, 80), 0);
        Assert.Equal(new Size(100, 56), content.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 30, 56), popup.Bounds);
        ui.UpdateFrame(new Size(100, 160), 0);
        Assert.Equal(new Rect(0, 74, 30, 70), popup.Bounds);

        popup.ClearValue(Window.MinHeightProperty);
        popup.ClearValue(Window.XProperty);
        popup.Y = 75;
        popup.OffsetY = double.MaxValue;
        ui.Surface.Scale = 2;
        ui.UpdateFrame(new Size(200, 160), 0);
        Assert.Equal(new Size(57, 80), content.LastMeasureConstraint);
        Assert.Equal(new Rect(27, 60, 30, 20), popup.Bounds);
        ui.Destroy();
    }

    [Fact]
    public void WindowInstanceUsesTheAttachedSurfaceUntilClosedAndCanReopen()
    {
        var manager = new UIManager();
        try
        {
            var editor = new Button();
            var window = new Window(editor) { X = 2, Y = 4, Width = 30, Height = 20 };
            var surfaces = new List<Surface?>();
            var visibility = new List<bool>();
            using var observeSurface =
                window.Subscribe(Window.SurfaceProperty, (_, args) => surfaces.Add(args.NewValue));
            using var observeVisibility =
                window.Subscribe(Window.IsVisibleProperty, (_, args) => visibility.Add(args.NewValue));

            window.Show();
            Assert.Same(manager.Surface, window.Surface);
            Assert.Same(window, UIToolkit.WindowManager.FocusedWindow);
            Assert.True(editor.Focus());
            window.Hide();
            Assert.True(window.IsOpen);
            Assert.Same(manager.Surface, window.Surface);
            Assert.Null(manager.Windows.FocusedWindow);
            Assert.False(editor.IsFocused);
            window.Show();
            Assert.True(editor.IsFocused);
            window.Close();
            Assert.Null(window.Surface);
            Assert.Same(window, editor.Window);
            window.Show();
            Assert.Null(window.FocusedElement);
            Assert.Equal([manager.Surface, null, manager.Surface], surfaces);
            Assert.Equal([true, false, true, false, true], visibility);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    public void ToolPopupRemainsFocusedWhenTheMainMenuChanges()
    {
        var manager = new UIManager();
        try
        {
            var first = new GameMenu();
            manager.Open(first);
            var anchor = new Button();
            var tool = new Window(anchor);
            tool.Show();
            Assert.True(anchor.Focus());
            var option = new Button();
            var popup = new Popup { Content = option };
            manager.Windows.OpenPopup(popup, anchor);
            Assert.True(option.Focus());
            var second = new GameMenu();
            manager.Open(second);

            Assert.False(first.IsOpen);
            Assert.Same(second, manager.CurrentMenu);
            Assert.Same(popup, manager.Windows.FocusedWindow);
            Assert.Same(option, popup.FocusedElement);
            Assert.Same(tool.Surface, popup.Surface);
            popup.Close();
            Assert.True(anchor.IsFocused);
            tool.Close();
            Assert.Same(second, manager.Windows.FocusedWindow);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    public void MenuPresentationIsIndependentOfGameUpdatesAndBackgroundRegistration()
    {
        var ui = new UIManager();
        try
        {
            var current = new GameMenu();
            var bounds = new Rect(8, 6, 32, 20);
            var updates = 0;
            var candidate = new RecordingScene(new Panel())
            {
                X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height,
                FrameAction = _ => updates++
            };
            ui.Open(current);
            candidate.Show();
            ui.UpdateFrame(new Size(200, 100), 0);
            Assert.Same(current, ui.CurrentMenu);
            Assert.Same(current, UIToolkit.WindowManager.BackgroundWindow);
            Assert.Equal(ui.Surface.Bounds, current.Bounds);
            Assert.Same(candidate, ui.Windows.FocusedWindow);
            Assert.Equal(ui.Surface.Bounds, candidate.Bounds);
            candidate.FillSurface = false;
            ui.UpdateFrame(new Size(200, 100), 0);
            Assert.Equal(bounds, candidate.Bounds);
            Assert.Equal(0, updates);
            Assert.True(ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));
            candidate.Hide();
            Assert.Same(current, ui.Windows.FocusedWindow);
            candidate.Close();

            ui.Open(candidate);
            Assert.Same(candidate, ui.CurrentMenu);
            ui.UpdateFrame(new Size(200, 100), 0);
            Assert.Equal(bounds, candidate.Bounds);
            Assert.Equal(1, updates);
            candidate.FillSurface = true;
            ui.Surface.Scale = 2;
            ui.UpdateFrame(new Size(300, 180), 0);
            Assert.Equal(new Rect(0, 0, 150, 90), candidate.Bounds);
            Assert.Equal(2, updates);
            Assert.False(ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));
            candidate.Close();
            Assert.Null(ui.CurrentMenu);
            Assert.Null(ui.Windows.BackgroundWindow);
            Assert.True(ui.Windows.Hosts(ui.Surface));
            ui.UpdateFrame(new Size(320, 200), 0);
            Assert.Equal(new Size(320, 200), ui.Surface.OutputSize);
        }
        finally
        {
            ui.Destroy();
        }
    }

    [Fact]
    public void BackgroundRetainsItsOwnBoundsAndActivatingItDoesNotCoverRegularWindows()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Resize(new Size(200, 100));
        var bounds = new Rect(10, 10, 100, 60);
        var background = new Window(new Panel())
        {
            X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height
        };
        var tool = new Window(new Button()) { X = 20, Y = 20, Width = 40, Height = 30 };
        var child = new Window();
        try
        {
            windows.SetBackgroundWindow(background);
            child.Show(background);
            tool.Show();
            background.Focus();
            windows.PrepareFrame();
            Assert.Equal(bounds, background.Bounds);
            Assert.Same(background, windows.FocusedWindow);
            var point = new Point(25, 25);
            windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
            Assert.Same(tool, windows.FocusedWindow);

            var outside = new Point(150, 80);
            windows.ProcessPointerPressed(outside, MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerReleased(outside, MouseButton.Left, KeyModifiers.None);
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
        finally
        {
            windows.DetachSurface();
        }
    }

    [Fact]
    public void OwnedWindowsKeepTheirVisibilityIntentAndCloseFromTheLeaves()
    {
        var ui = new UIManager();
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
        ui.Windows.Show(owner);
        child.Show(owner);
        detail.Show(child);
        hidden.Show(owner);
        hidden.Hide();
        ui.Windows.OpenPopup(popup, anchor);
        Assert.Same(detail, popup.Owner);
        Assert.Same(anchor, popup.OwnerElement);
        Assert.Same(popup, Assert.Single(detail.OwnedWindows));
        Assert.Same(ui.Surface, detail.Surface);

        owner.Hide();
        Assert.False(popup.IsOpen);
        Assert.Null(popup.Owner);
        Assert.Null(popup.OwnerElement);
        Assert.Empty(detail.OwnedWindows);
        Assert.True(detail.IsOpen);
        Assert.False(detail.IsVisible);
        Assert.False(child.IsVisible);
        Assert.Null(ui.Windows.FocusedWindow);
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
        ui.Destroy();
    }

    [Fact]
    public void OwnerCannotCoverChildOrBeReplacedWhileChildIsOpen()
    {
        var ui = new UIManager();
        var owner = new Window(new Button()) { Width = 80, Height = 80 };
        var child = new Window(new Button()) { X = 20, Y = 20, Width = 60, Height = 60 };
        var other = new Window();
        ui.Windows.Show(owner);
        child.Show(owner);
        ui.Windows.Show(other);
        Assert.Throws<InvalidOperationException>(() => child.Show(other));
        Assert.Same(owner, child.Owner);
        owner.Focus();
        ui.UpdateFrame(new Size(100, 100), 0);
        ui.Windows.ProcessPointerPressed(new Point(30, 30), MouseButton.Left, KeyModifiers.None);
        ui.Windows.ProcessPointerReleased(new Point(30, 30), MouseButton.Left, KeyModifiers.None);
        Assert.Same(child, ui.Windows.FocusedWindow);
        other.Focus();
        child.Focus();
        child.Close();
        Assert.Same(owner, ui.Windows.FocusedWindow);
        child.Show(other);
        Assert.Same(other, child.Owner);
        Assert.Empty(owner.OwnedWindows);
        ui.Destroy();
    }

    [Fact]
    public void TopMostChangesDrawingAndHoverWithoutTakingKeyboardFocus()
    {
        var ui = new UIManager();
        var draws = new List<string>();
        var pin = new TestNode { DrawAction = _ => draws.Add("pin") };
        var editor = new TestNode { Focusable = true, DrawAction = _ => draws.Add("editor") };
        var tool = new Window(pin) { Width = 60, Height = 40 };
        var active = new Window(editor) { Width = 60, Height = 40 };
        var changes = new List<bool>();
        using var subscription = tool.Subscribe(Window.TopMostProperty, (_, args) => changes.Add(args.NewValue));
        Assert.False(tool.TopMost);
        tool.Show();
        active.Show();
        ui.UpdateFrame(new Size(100, 100), 0);
        Assert.True(editor.Focus());
        ui.Windows.ProcessPointerMoved(new Point(10, 10));
        Assert.True(editor.IsHovered);

        tool.TopMost = true;
        tool.TopMost = true;
        Assert.True(pin.IsHovered);
        Assert.False(editor.IsHovered);
        Assert.True(editor.IsFocused);
        active.Focus();
        ui.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["editor", "pin"], draws);

        tool.TopMost = false;
        Assert.True(editor.IsHovered);
        Assert.True(editor.IsFocused);
        Assert.Equal([true, false], changes);
        draws.Clear();
        ui.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["pin", "editor"], draws);
        ui.Destroy();
    }

    [Fact]
    public void TopMostBranchesKeepOwnerOrderAndLocalSettingsAcrossActivationAndReopening()
    {
        var ui = new UIManager();
        var owner = new Window(new Button()) { Width = 60, Height = 40, TopMost = true };
        var child = new Window(new Button()) { Width = 60, Height = 40 };
        var peer = new Window(new Button()) { Width = 60, Height = 40, TopMost = true };
        var regular = new Window(new Button()) { Width = 60, Height = 40 };
        owner.Show();
        child.Show(owner);
        peer.Show();
        regular.Show();
        ui.UpdateFrame(new Size(100, 100), 0);
        var temporary = new Window();
        temporary.Show();
        temporary.Close();
        Assert.Same(peer, ui.Windows.FocusedWindow);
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
        Assert.Same(child, ui.Windows.FocusedWindow);
        child.TopMost = false;
        ClickAndExpect(peer);
        peer.Hide();
        Assert.Same(child, ui.Windows.FocusedWindow);
        owner.TopMost = true;
        child.Close();
        child.Show();
        ui.UpdateFrame(new Size(100, 100), 0);
        ClickAndExpect(owner);
        ui.Destroy();

        void ClickAndExpect(Window expected)
        {
            var point = new Point(10, 10);
            ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
            ui.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
            Assert.Same(expected, ui.Windows.FocusedWindow);
        }
    }

    [Fact]
    public void MenuSwitchClosesOwnedWindowsAndPreservesIndependentTools()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        var independent = new Window();
        var child = new Window();
        ui.Open(menu);
        child.Show(menu);
        ui.Windows.Show(independent);
        ui.Open(new GameMenu());
        Assert.False(child.IsOpen);
        Assert.Null(child.Owner);
        Assert.True(independent.IsOpen);
        Assert.Same(independent, ui.Windows.FocusedWindow);
        Assert.Throws<InvalidOperationException>(() => child.Show(menu));
        ui.Destroy();
    }

    [Fact]
    public void HudCannotHostAnInteractivePopup()
    {
        var manager = new UIManager();
        var hud = manager.Hud.Window;
        var popup = new Popup { Content = new Button() };
        Assert.Throws<InvalidOperationException>(() => manager.Windows.OpenPopup(popup, hud.Content!));
        Assert.Null(manager.Windows.FocusedWindow);
        Assert.False(popup.IsOpen);
        manager.Destroy();
    }

    [Fact]
    public void WindowPlacementUsesTheWindowBoundsAndKeepsTheOwnerElementAssociation()
    {
        var ui = new UIManager();
        var anchor = new Button { Width = 20, Height = 20 };
        var popup = new Popup
        {
            Content = new Panel { Width = 20, Height = 15, Focusable = true },
            UseWindowBounds = true,
            OffsetX = 5,
            OffsetY = 15
        };
        Assert.Throws<InvalidOperationException>(() => popup.Show(anchor));

        Canvas.SetLeft(anchor, 40);
        Canvas.SetTop(anchor, 20);
        var source = new Canvas { Children = { anchor } };
        var tool = new Window(source) { X = 20, Y = 10, Width = 80, Height = 60 };
        var target = new Panel();
        var menu = new GameMenu(target);
        ui.Open(menu);
        tool.Show();
        popup.Show(anchor);
        Assert.Same(tool, ui.Windows.FocusedWindow);
        Assert.True(popup.Content!.Focus());
        Assert.Same(tool, popup.Owner);
        Assert.Same(anchor, popup.OwnerElement);
        Assert.Same(popup.Content, popup.FocusedElement);
        ui.UpdateFrame(new Size(200, 100), 0);
        Assert.Equal(new Point(25, 25), new Point(popup.Bounds.X, popup.Bounds.Y));
        popup.UseWindowBounds = false;
        ui.UpdateFrame(new Size(200, 100), 0);
        Assert.Equal(new Point(65, 65), new Point(popup.Bounds.X, popup.Bounds.Y));
        Assert.Same(anchor, popup.OwnerElement);

        target.Children.Add(anchor);
        ui.UpdateFrame(new Size(200, 100), 0);
        Assert.False(popup.IsOpen);
        Assert.Null(popup.Owner);
        Assert.Null(popup.OwnerElement);
        Assert.Empty(tool.OwnedWindows);

        popup.Show(anchor);
        Assert.Same(menu, popup.Owner);
        Assert.Same(popup, Assert.Single(menu.OwnedWindows));
        ui.Destroy();
    }

    [Fact]
    public void PopupFollowsScrolledOwnerBeyondTheScrollViewport()
    {
        var manager = new UIManager();
        var trigger = new Button { Width = 30, Height = 20 };
        var content = new Canvas { Width = 50, Height = 100 };
        Canvas.SetTop(trigger, 20);
        content.Children.Add(trigger);
        var viewport = new ScrollView
        {
            Width = 50,
            Height = 40,
            BorderThickness = Thickness.Zero,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = content
        };
        var page = new Canvas();
        page.Children.Add(viewport);
        var option = new Button { Width = 40, Height = 20 };
        var popup = new Popup { Content = option };
        var selections = 0;
        option.Click += (_, _) => selections++;
        var scene = new GameMenu(page);
        trigger.Click += (_, _) => popup.Show(trigger);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        viewport.ScrollTo(0, 10);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(10, 15), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(10, 15), MouseButton.Left, KeyModifiers.None);
        Assert.True(popup.IsOpen);
        manager.UpdateFrame(new Size(100, 100), 0);
        viewport.ScrollTo(0, 0);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(10, 55), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(10, 55), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, selections);
        manager.Destroy();
    }

    [Fact]
    public void ClickOnRoundedPopupEdgeDismissesWithoutActivatingPageButton()
    {
        var manager = new UIManager();
        var button = new Button();
        var pageClicks = 0;
        button.Click += (_, _) => pageClicks++;
        var popup = new Popup
        {
            Content = new Button { Width = 20, Height = 20 }, OffsetX = 5.125, OffsetY = 10
        };
        manager.Surface.Scale = 2;
        var menu = new GameMenu(button);
        manager.Open(menu);
        popup.Show(menu);
        manager.UpdateFrame(new Size(100, 100), 0);

        var position = new Point(50, 30);
        Assert.True(manager.Windows.ProcessPointerPressed(position, MouseButton.Left, KeyModifiers.None));
        manager.Windows.ProcessPointerReleased(position, MouseButton.Left, KeyModifiers.None);

        Assert.False(popup.IsOpen);
        Assert.Equal(0, pageClicks);

        manager.Windows.ProcessPointerPressed(position, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(position, MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, pageClicks);
        manager.Destroy();
    }

    [Fact]
    public void PopupScrollViewCanScrollAfterBeingConstrainedByWindowEdge()
    {
        var manager = new UIManager();
        var owner = new Panel { Width = 1, Height = 1 };
        Canvas.SetTop(owner, 49);
        var view = new ScrollView { Width = 40, Content = new Panel { Height = 80 } };
        var popup = new Popup { Content = view };
        manager.Open(new GameMenu(new Canvas { Children = { owner } }));
        popup.Show(owner);

        manager.UpdateFrame(new Size(100, 100), 0);
        view.ScrollTo(0, 20);

        Assert.True(view.Offset.Y > 0);
        manager.Destroy();
    }

    [Fact]
    public void PopupCommandsInWrappedRowsRemainClickable()
    {
        var manager = new UIManager();
        var owner = new Panel { Width = 1, Height = 1 };
        Canvas.SetLeft(owner, 50);
        Canvas.SetTop(owner, 80);
        var content = new WrapPanel { Width = 50, Orientation = Orientation.Horizontal };
        content.Children.Add(new Button { Width = 40, Height = 20 });
        var second = new Button { Width = 40, Height = 20 };
        content.Children.Add(second);
        var activations = 0;
        second.Click += (_, _) => activations++;
        var popup = new Popup { Content = content };
        manager.Open(new GameMenu(new Canvas { Children = { owner } }));
        popup.Show(owner);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(55, 65), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(55, 65), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, activations);
        manager.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PopupStaysAboveAnOverlappingWindowShownAfterItOpens(bool topMost)
    {
        var manager = new UIManager();
        var owner = new TestNode { DrawAction = DrawRectangle };
        var overlay = new TestNode
        {
            Width = 20,
            Height = 20,
            DrawAction = context => context.FillRectangle(new Rect(0, 0, 10, 10), Color.Black)
        };
        var popup = new Popup { Content = overlay };
        var toolContent = new TestNode
        {
            Width = 20,
            Height = 20,
            DrawAction = context => context.FillRectangle(new Rect(0, 0, 10, 10), Color.Red)
        };
        var tool = new Window(toolContent) { Width = 20, Height = 20, TopMost = topMost };
        var pointerEvents = new List<string>();
        toolContent.PointerPressed += (_, _) => pointerEvents.Add("tool press");
        toolContent.PointerReleased += (_, _) => pointerEvents.Add("tool release");
        overlay.PointerPressed += (_, _) => pointerEvents.Add("popup press");
        overlay.PointerReleased += (_, _) => pointerEvents.Add("popup release");
        var menu = new GameMenu(owner);
        manager.Open(menu);
        popup.Show(menu);
        manager.Windows.Show(tool);
        tool.TopMost = !topMost;
        tool.TopMost = topMost;
        manager.UpdateFrame(new Size(100, 100), 0);

        var commands = new DrawCommandList();
        manager.AppendDrawCommands(commands);

        Assert.Collection(commands.OfType<FillRectangleCommand>(),
            page => Assert.Equal(Color.White, page.Color),
            toolFill => Assert.Equal(Color.Red, toolFill.Color),
            popupFill => Assert.Equal(Color.Black, popupFill.Color));

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["popup press", "popup release"], pointerEvents);
        manager.Destroy();
    }

    [Fact]
    public void RegularWindowDrawingUsesItsScaledAndClippedOutputRectangle()
    {
        var manager = new UIManager();
        var content = new TestNode
        {
            DrawAction = context => context.FillRectangle(new Rect(0, 0, 20, 20), Color.White)
        };
        var window = new Window(content) { X = 10, Y = 8, Width = 12, Height = 10 };
        manager.Surface.Scale = 1.5;
        manager.Open(new GameMenu(new TestNode()));
        manager.Windows.Show(window);
        manager.UpdateFrame(new Size(96, 72), 0);
        var commands = new DrawCommandList();
        manager.AppendDrawCommands(commands);
        var builder = new DrawBuilder();

        builder.Build(commands, 96, 72);

        Assert.Equal(15f, builder.Vertices[0].X);
        Assert.Equal(12f, builder.Vertices[0].Y);
        Assert.Equal(33f, builder.Vertices[2].X);
        Assert.Equal(27f, builder.Vertices[2].Y);
        manager.Destroy();
    }

    [Fact]
    public void RemovingPopupOwnerDuringHoverClosesPopupAndLeavesThePageDrawable()
    {
        var manager = new UIManager();
        var owner = new Button { Height = 20, VerticalAlignment = VerticalAlignment.Top };
        var focusTarget = new TestNode { Focusable = true };
        var pageDraws = 0;
        focusTarget.DrawAction = _ => pageDraws++;
        var page = new Panel();
        page.Children.Add(focusTarget);
        page.Children.Add(owner);
        manager.Open(new GameMenu(page));
        Assert.True(focusTarget.Focus());
        focusTarget.GotFocus += (_, _) => focusTarget.Width = 30;
        var option = new Button { Width = 25, Height = 25 };
        option.PointerEntered += (_, _) => page.Children.Remove(owner);
        var popup = new Popup { Content = option };
        manager.Windows.OpenPopup(popup, owner);
        manager.Windows.SynchronizePointerPosition(new Point(5, 25));

        manager.UpdateFrame(new Size(100, 100), 0);
        manager.AppendDrawCommands(new DrawCommandList());

        Assert.False(popup.IsOpen);
        Assert.True(focusTarget.IsFocused);
        Assert.Equal(1, pageDraws);
        manager.Destroy();
    }

    [Fact]
    public void OpeningPopupDuringPressStateChangeDoesNotRefocusThePage()
    {
        var manager = new UIManager();
        var owner = new Button();
        var page = new GameMenu(owner);
        manager.Open(page);
        manager.UpdateFrame(new Size(100, 100), 0);
        var option = new Button();
        var popup = new Popup { Content = option };
        using var subscription = owner.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (args.NewValue)
            {
                manager.Windows.OpenPopup(popup, owner);
                Assert.True(option.Focus());
            }
        });

        manager.Windows.ProcessPointerPressed(new Point(10, 10), MouseButton.Left, KeyModifiers.None);

        Assert.True(option.IsFocused);
        Assert.Null(page.FocusedElement);
        Assert.False(owner.IsPressed);
        manager.Destroy();
    }

    [Fact]
    public void PopupFocusRequestRechecksItsTargetAfterTheOwnerLosesFocus()
    {
        var manager = new UIManager();
        var owner = new Button();
        manager.Open(new GameMenu(owner));
        Assert.True(owner.Focus());
        var option = new Button();
        var popup = new Popup { Content = option };
        owner.LostFocus += (_, _) => popup.Content = new Panel();

        popup.Show(owner);
        Assert.True(owner.IsFocused);
        Assert.False(option.Focus());

        Assert.True(popup.IsOpen);
        Assert.Null(option.Window);
        Assert.Same(manager.CurrentMenu, manager.Windows.FocusedWindow);
        Assert.True(owner.IsFocused);
        manager.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingContentClosesThePopupOnlyWhenItsOwnerElementIsRemoved(bool hasOwnerElement)
    {
        var manager = new UIManager();
        var owner = new Button();
        manager.Open(new GameMenu(owner));
        var menu = manager.CurrentMenu!;
        var popup = new Popup { Content = new Button(), UseWindowBounds = true };
        if (hasOwnerElement)
            popup.Show(owner);
        else
            popup.Show(menu);
        var replacement = new Button();
        menu.Content = replacement;

        Assert.Equal(!hasOwnerElement, popup.IsOpen);
        Assert.Null(owner.Window);
        Assert.Same(menu, replacement.Window);
        Assert.Same(menu, manager.Windows.FocusedWindow);
        Assert.True(menu.IsOpen);
        manager.Destroy();
    }

    [Fact]
    public void PopupReflowsAgainstTheSurfaceWhenItsScaleChanges()
    {
        var manager = new UIManager();
        var popup = new Popup { Content = new Panel { Width = 20, Height = 20 }, OffsetX = 40, OffsetY = 40 };
        var menu = new GameMenu(new Panel()) { UseLayoutRounding = false };
        manager.Open(menu);
        popup.Show(menu);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(new Rect(40, 40, 20, 20), popup.Bounds);

        manager.Surface.Scale = 2;
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Same(manager.Surface, popup.Surface);
        Assert.Equal(new Rect(0, 0, 50, 50), manager.Surface.Bounds);
        Assert.Equal(new Rect(30, 30, 20, 20), popup.Bounds);
        Assert.False(popup.UseLayoutRounding);
        popup.Close();
        Assert.True(popup.UseLayoutRounding);
        manager.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingFocusedPopupRestoresOwnerFocusBeforeTheNextExplicitRequest(bool removeOriginalFocus)
    {
        var manager = new UIManager();
        var button = new Button();
        var anchor = new Button();
        var root = new Panel();
        root.Children.Add(button);
        root.Children.Add(anchor);
        var page = new GameMenu(root);
        manager.Open(page);
        Assert.True(button.Focus());
        var firstOption = new Button();
        var first = new Popup { Content = firstOption };
        var nextOption = new Button();
        var next = new Popup { Content = nextOption };
        var focusRestorations = 0;
        button.GotFocus += (_, _) => focusRestorations++;

        manager.Windows.OpenPopup(first, anchor);
        Assert.True(firstOption.Focus());
        Assert.Same(firstOption, first.FocusedElement);
        Assert.Null(page.FocusedElement);

        manager.Windows.OpenPopup(next, anchor);
        Assert.False(first.IsOpen);
        Assert.True(button.IsFocused);
        Assert.True(nextOption.Focus());
        Assert.Same(nextOption, next.FocusedElement);
        Assert.Equal(1, focusRestorations);

        if (removeOriginalFocus)
            root.Children.Remove(button);

        Assert.True(manager.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.False(next.IsOpen);
        Assert.Same(removeOriginalFocus ? null : button, page.FocusedElement);
        Assert.Equal(removeOriginalFocus ? 1 : 2, focusRestorations);
        Assert.False(anchor.IsFocused);
        manager.Destroy();
    }

    [Fact]
    public void NestedPopupReplacementKeepsAncestorsAndEscapeRestoresFocusOneLevelAtATime()
    {
        var ui = new UIManager();
        var trigger = new Button();
        var menu = new GameMenu(trigger);
        ui.Open(menu);
        Assert.True(trigger.Focus());
        var item = new Button();
        var root = new Popup { Content = item };
        var subItem = new Button();
        var child = new Popup { Content = subItem };
        var leaf = new Popup { Content = new Button() };
        root.Show(trigger);
        Assert.True(item.Focus());
        child.Show(item);
        Assert.True(subItem.Focus());
        leaf.Show(subItem);
        leaf.Focus();
        Assert.Same(menu, root.Owner);
        Assert.Same(child, leaf.Owner);
        Assert.Same(root, child.Owner);
        Assert.Same(ui.Surface, leaf.Surface);
        Assert.Throws<InvalidOperationException>(() => new Window().Show(root));
        Assert.Throws<InvalidOperationException>(() => { _ = new Window().ShowModal(root); });
        Assert.Same(leaf, ui.Windows.FocusedWindow);

        var replacement = new Popup { Content = new Button() };
        ui.Windows.OpenPopup(replacement, item);
        Assert.True(replacement.Content!.Focus());
        Assert.False(leaf.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(replacement, Assert.Single(root.OwnedWindows));
        Assert.True(replacement.Content!.IsFocused);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(replacement.IsOpen);
        Assert.True(item.IsFocused);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(root.IsOpen);
        Assert.True(trigger.IsFocused);
        ui.Destroy();
    }

    [Fact]
    public void PopupKeepsRightAlignmentAndUpdatesTheFlippedOffsetFromABinding()
    {
        var ui = new UIManager();
        var anchor = new Button { Width = 40, Height = 20, FontSize = 4 };
        Canvas.SetLeft(anchor, 100);
        Canvas.SetTop(anchor, 75);
        ui.Open(new GameMenu(new Canvas { Children = { anchor } }));
        var popup = new Popup
        {
            Content = new Panel { Width = 70, Height = 30 },
            TargetLocation = AnchorLocation.BottomRight,
            PopupLocation = AnchorLocation.TopRight
        };
        popup.Bind(Popup.OffsetYProperty, anchor, UIElement.FontSizeProperty);
        popup.Show(anchor);

        ui.UpdateFrame(new Size(160, 100), 0);

        Assert.Equal(new Rect(70, 41, 70, 30), popup.Bounds);
        anchor.FontSize = 8;
        ui.UpdateFrame(new Size(160, 100), 0);
        Assert.Equal(new Rect(70, 37, 70, 30), popup.Bounds);
        ui.Destroy();
    }

    [Theory]
    [InlineData(10, 50)]
    [InlineData(110, 80)]
    public void SubmenuFlipsAtTheEdgeAndParentReceivesTheFirstClick(int x, int expectedX)
    {
        var ui = new UIManager();
        var trigger = new Button();
        var menu = new GameMenu(trigger);
        ui.Open(menu);
        var parentItem = new Panel { Width = 40, Height = 30 };
        var parent = new Popup { Content = parentItem, UseWindowBounds = true, OffsetX = x, OffsetY = 10 };
        var child = new Popup
        {
            Content = new Panel { Width = 30, Height = 20 }, TargetLocation = AnchorLocation.TopRight
        };
        parent.Show(trigger);
        child.Show(parentItem);
        var tool = new Window(new Panel()) { Width = 160, Height = 100 };
        ui.Windows.Show(tool);
        ui.UpdateFrame(new Size(160, 100), 0);
        Assert.Equal(new Rect(expectedX, 10, 30, 20), child.Bounds);
        var childClicks = 0;
        child.Content!.PointerClicked += (_, _) => childClicks++;
        var childPoint = new Point(expectedX + 5, 15);
        ui.Windows.ProcessPointerPressed(childPoint, MouseButton.Left, KeyModifiers.None);
        ui.Windows.ProcessPointerReleased(childPoint, MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, childClicks);
        Assert.Same(menu, ui.Windows.FocusedWindow);

        var clicks = 0;
        var next = new Popup { Content = new Button(), TargetLocation = AnchorLocation.TopRight };
        parentItem.PointerClicked += (_, _) =>
        {
            Assert.False(child.IsOpen);
            clicks++;
            next.Show(parentItem);
        };
        var point = new Point(x + 5, 15);
        Assert.True(ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None));
        ui.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, clicks);
        Assert.Same(menu, ui.Windows.FocusedWindow);
        Assert.Same(parent, next.Owner);
        ui.Destroy();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OutsideClickPassesThroughWhenNeitherPopupClosesAutomatically(bool rootAutoClose, bool childAutoClose)
    {
        var ui = new UIManager();
        var trigger = new Button { Width = 40, Height = 30 };
        var outsideButton = new Button { Width = 40, Height = 30 };
        Canvas.SetLeft(outsideButton, 100);
        Canvas.SetTop(outsideButton, 60);
        var menu = new GameMenu(new Canvas { Children = { trigger, outsideButton } });
        ui.Open(menu);
        Assert.True(trigger.Focus());
        var item = new Panel { Width = 40, Height = 30 };
        var root = new Popup { Content = item, UseWindowBounds = true, AutoClose = rootAutoClose };
        var child = new Popup { AutoClose = childAutoClose, Content = new Panel { Width = 20, Height = 20 } };
        root.Show(trigger);
        ui.Windows.OpenPopup(child, item);
        ui.UpdateFrame(new Size(160, 100), 0);
        var wheelEvents = 0;
        var clicks = 0;
        outsideButton.PointerWheel += (_, _) => wheelEvents++;
        outsideButton.Click += (_, _) => clicks++;
        var outside = new Point(125, 80);
        Assert.True(ui.Windows.ProcessPointerWheel(outside, 0, 1, KeyModifiers.None));
        Assert.Equal(0, wheelEvents);
        ui.Windows.ProcessPointerPressed(outside, MouseButton.Left, KeyModifiers.None);
        ui.Windows.ProcessPointerReleased(outside, MouseButton.Left, KeyModifiers.None);
        var passesThrough = !rootAutoClose && !childAutoClose;
        Assert.Equal(!rootAutoClose, root.IsOpen);
        Assert.Equal(passesThrough, child.IsOpen);
        Assert.Equal(passesThrough ? 1 : 0, clicks);
        Assert.Equal(passesThrough, outsideButton.IsFocused);
        Assert.Equal(!passesThrough, trigger.IsFocused);
        if (passesThrough)
        {
            Assert.False(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
            Assert.True(child.IsOpen);
            ui.Windows.ProcessFocusChanged(false);
            Assert.False(root.IsOpen);
            Assert.False(child.IsOpen);
        }

        ui.Destroy();
    }

    [Fact]
    public void ClosingAnUnavailablePopupDoesNotSwallowInputInTheFocusedWindow()
    {
        var ui = new UIManager();
        var anchor = new Button();
        var editor = new Button();
        var menu = new GameMenu(new Panel { Children = { anchor, editor } });
        ui.Open(menu);
        Assert.True(editor.Focus());
        var popup = new Popup();
        popup.Show(anchor);
        anchor.IsEnabled = false;
        Assert.True(popup.IsOpen);
        var keys = new List<Key>();
        editor.KeyDown += (_, args) => keys.Add(args.Key);

        Assert.False(ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));

        Assert.False(popup.IsOpen);
        Assert.True(editor.IsFocused);
        Assert.Equal(Key.A, Assert.Single(keys));
        ui.Destroy();
    }

    [Fact]
    public void InvalidatingAnAncestorAnchorClosesItsWholePopupBranch()
    {
        var ui = new UIManager();
        var trigger = new Button();
        var menu = new GameMenu(trigger);
        ui.Open(menu);
        var item = new Button();
        var root = new Popup { Content = item };
        var child = new Popup { Content = new Button() };
        var leaf = new Popup { Content = new Button() };
        ui.Windows.OpenPopup(root, trigger);
        root.Focus();
        ui.Windows.OpenPopup(child, item);
        ui.Windows.OpenPopup(leaf, child.Content!);
        item.IsEnabled = false;
        ui.UpdateFrame(new Size(160, 100), 0);
        Assert.False(leaf.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(root, ui.Windows.FocusedWindow);
        item.IsEnabled = true;
        ui.Windows.OpenPopup(child, item);
        menu.Content = new Button();
        Assert.False(root.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(menu, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("hide")]
    [InlineData("modal")]
    [InlineData("focus-loss")]
    public void DismissingNestedPopupsNeverLeavesAnOrphanedRoot(string operation)
    {
        var ui = new UIManager();
        var trigger = new Button();
        var owner = new Window(trigger);
        ui.Windows.Show(owner);
        var root = new Popup { Content = new Button() };
        var child = new Popup { Content = new Button() };
        ui.Windows.OpenPopup(root, trigger);
        ui.Windows.OpenPopup(child, root.Content!);
        switch (operation)
        {
            case "replace":
                var next = new Popup();
                ui.Windows.OpenPopup(next, trigger);
                Assert.Same(owner, ui.Windows.FocusedWindow);
                break;
            case "hide":
                owner.Hide();
                owner.Show();
                Assert.Same(owner, ui.Windows.FocusedWindow);
                break;
            case "modal":
                var dialog = new Window();
                _ = dialog.ShowModal(owner);
                Assert.Same(dialog, ui.Windows.FocusedWindow);
                break;
            case "focus-loss":
                ui.Windows.ProcessFocusChanged(false);
                ui.Windows.ProcessFocusChanged(true);
                Assert.Same(owner, ui.Windows.FocusedWindow);
                break;
        }

        Assert.False(root.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Null(child.Owner);
        Assert.Empty(root.OwnedWindows);
        ui.Destroy();
    }

    [Fact]
    public void ClosingThePopupParentRestoresFocusToTheNextWindow()
    {
        var manager = new UIManager();
        var editor = new Button();
        var fallback = new Window(editor);
        var anchor = new Button();
        var parent = new Window(anchor);
        var popup = new Popup { Content = new Button() };
        manager.Windows.Show(fallback);
        Assert.True(editor.Focus());
        manager.Windows.Show(parent);
        manager.Windows.OpenPopup(popup, anchor);

        manager.Windows.Close(parent);

        Assert.False(parent.IsOpen);
        Assert.False(popup.IsOpen);
        Assert.Same(fallback, manager.Windows.FocusedWindow);
        Assert.True(editor.IsFocused);
        manager.Destroy();
    }

    [Fact]
    public void SwitchingMenusClosesOnlyTheOldMenuAndItsPopup()
    {
        var manager = new UIManager();
        var button = new Button();
        var page = new GameMenu(button);
        manager.Open(page);
        Assert.True(button.Focus());
        var popup = new Popup { Content = new Button() };
        manager.Windows.OpenPopup(popup, button);
        var restoredOldFocus = false;
        button.GotFocus += (_, _) => restoredOldFocus = true;

        var next = new GameMenu(new Panel());
        var surface = page.Surface;
        manager.Open(next);

        Assert.Same(next, manager.CurrentMenu);
        Assert.Same(surface, next.Surface);
        Assert.False(page.IsOpen);
        Assert.False(popup.IsOpen);
        Assert.Null(popup.Surface);
        Assert.False(restoredOldFocus);
        next.Close();
        Assert.Null(manager.CurrentMenu);
        Assert.Null(next.Surface);
        Assert.Same(next, next.Content!.Window);
        manager.Destroy();
    }

    [Fact]
    public void ClickingAnExposedWindowBringsItsLocalContentToTheFront()
    {
        var manager = new UIManager();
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
        manager.Open(new GameMenu(new Panel()));
        manager.Windows.Show(left);
        manager.Windows.Show(right);
        manager.UpdateFrame(new Size(120, 100), 0);
        Assert.True(rightButton.Focus());

        manager.Windows.ProcessPointerPressed(new Point(40, 30), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(40, 30), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(50, 30), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(50, 30), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(2, clicks);
        Assert.Same(left, manager.Windows.FocusedWindow);
        Assert.True(leftButton.IsFocused);
        Assert.False(rightButton.IsFocused);

        manager.Windows.Hide(left);

        Assert.Same(right, manager.Windows.FocusedWindow);
        Assert.True(rightButton.IsFocused);
        Assert.True(left.IsOpen);
        manager.Destroy();
    }

    [Fact]
    public void RegularWindowKeepsItsContentAndFocusAcrossMenuChanges()
    {
        var manager = new UIManager();
        var editor = new Button();
        var window = new Window(editor) { X = 20, Y = 20, Width = 60, Height = 40 };
        manager.Open(new GameMenu(new Panel()));
        manager.Windows.Show(window);
        Assert.True(editor.Focus());

        manager.Open(new GameMenu(new Panel()));
        manager.Close();

        Assert.Same(window, manager.Windows.FocusedWindow);
        Assert.Same(window, editor.Window);
        Assert.Same(editor, window.FocusedElement);
        manager.Destroy();
    }

    [Fact]
    public void WindowObserversSeeFocusMoveWhenTheActiveWindowIsHidden()
    {
        var manager = new UIManager();
        var first = new Window(new Panel());
        var second = new Window(new Panel());
        manager.Windows.Show(first);
        manager.Windows.Show(second);
        var firstFocus = new List<bool>();
        var secondFocus = new List<bool>();
        using var observeFirst = first.Subscribe(Window.IsFocusedProperty, (_, args) => firstFocus.Add(args.NewValue));
        using var observeSecond =
            second.Subscribe(Window.IsFocusedProperty, (_, args) => secondFocus.Add(args.NewValue));

        manager.Windows.Hide(second);

        Assert.Equal([true], firstFocus);
        Assert.Equal([false], secondFocus);
        manager.Destroy();
    }

    [Fact]
    public void PopupFromRegularWindowReceivesClicksBeyondItsParentWindow()
    {
        var manager = new UIManager();
        var trigger = new Button();
        var parent = new Window(trigger) { X = 30, Y = 40, Width = 40, Height = 30 };
        var option = new Button { Width = 30, Height = 20 };
        var popup = new Popup { Content = option, UseWindowBounds = true, OffsetX = 5, OffsetY = 30 };
        manager.Open(new GameMenu(new Panel()));
        manager.Windows.Show(parent);
        manager.UpdateFrame(new Size(120, 100), 0);
        Assert.True(trigger.Focus());
        var selections = 0;
        option.Click += (_, _) =>
        {
            selections++;
            manager.Windows.Close(popup);
        };
        popup.Show(trigger);
        manager.UpdateFrame(new Size(120, 100), 0);
        Assert.True(trigger.IsFocused);

        manager.Windows.ProcessPointerPressed(new Point(45, 80), MouseButton.Left, KeyModifiers.None);
        Assert.True(popup.IsOpen);
        Assert.True(option.IsFocused);
        manager.Windows.ProcessPointerReleased(new Point(45, 80), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, selections);
        Assert.False(popup.IsOpen);
        Assert.Same(parent, manager.Windows.FocusedWindow);
        Assert.True(trigger.IsFocused);
        manager.Destroy();
    }

    [Fact]
    public void ClosingAnInactiveWindowDoesNotTakeFocusBackFromTheGame()
    {
        var manager = new UIManager();
        var first = new Window(new Panel()) { X = 10, Y = 10, Width = 30, Height = 30 };
        var second = new Window(new Panel()) { X = 20, Y = 20, Width = 30, Height = 30 };
        manager.Windows.Show(first);
        manager.Windows.Show(second);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.True(manager.Windows.ProcessPointerPressed(new Point(80, 80), MouseButton.Left, KeyModifiers.None));
        manager.Windows.ProcessPointerReleased(new Point(80, 80), MouseButton.Left, KeyModifiers.None);
        Assert.Null(manager.Windows.FocusedWindow);

        manager.Windows.Close(first);

        Assert.True(second.IsVisible);
        Assert.Null(manager.Windows.FocusedWindow);
        manager.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleasingOnAClippedOrCoveredButtonEndsThePressWithoutClicking(bool covered)
    {
        var manager = new UIManager();
        var button = new Button();
        var clicks = 0;
        var releases = 0;
        button.Click += (_, _) => clicks++;
        button.PointerReleased += (_, _) => releases++;
        var window = new Window(button) { X = 80, Y = 20, Width = 40, Height = 30 };
        manager.Open(new GameMenu(new Panel()));
        manager.Windows.Show(window);
        if (covered)
            new Window { X = 100, Y = 20, Width = 20, Height = 30, TopMost = true }.Show();
        manager.UpdateFrame(new Size(covered ? 120 : 100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(90, 30), MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        manager.Windows.ProcessPointerReleased(new Point(105, 30), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, releases);
        Assert.False(button.IsPressed);
        Assert.Equal(0, clicks);
        manager.Destroy();
    }

    [Fact]
    public void MovingAWindowFromAHoverCallbackClearsHoverBeforeDrawing()
    {
        var manager = new UIManager();
        var node = new Panel { Cursor = CursorShape.Hand };
        var window = new Window(node) { X = 10, Y = 10, Width = 20, Height = 20 };
        node.PointerEntered += (_, _) => window.X = 50;
        manager.Open(new GameMenu(new Panel()));
        manager.Windows.Show(window);
        manager.Windows.SynchronizePointerPosition(new Point(15, 15));

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.False(node.IsHovered);
        Assert.Equal(CursorShape.Arrow, manager.Windows.PointerCursor);
        manager.Destroy();
    }

    [Fact]
    public void HoverScaleChangeRelayoutsTheHudBeforeDrawing()
    {
        var manager = new UIManager();
        var draws = 0;
        var hud = new TestNode { DrawAction = _ => draws++ };
        InitializeHud(manager, hud);
        var root = new Panel();
        root.PointerEntered += (_, _) => manager.Surface.Scale = 2;
        manager.Open(new GameMenu(root));
        manager.Windows.SynchronizePointerPosition(new Point(5, 5));

        manager.UpdateFrame(new Size(200, 100), 0);
        manager.AppendDrawCommands(new DrawCommandList());

        Assert.Equal(new Size(100, 50), hud.LastArrangeSize);
        Assert.Equal(1, draws);
        manager.Destroy();
    }

    [Fact]
    public void MenuOperationsKeepHudMounted()
    {
        var manager = new UIManager();
        var draws = new List<string>();
        var hudRoot = new TestNode { DrawAction = _ => draws.Add("hud") };
        var key = InitializeHud(manager, hudRoot);
        var scene = new GameMenu(new TestNode { DrawAction = _ => draws.Add("menu") });
        var tool = new Window(new TestNode { DrawAction = _ => draws.Add("tool") })
        {
            X = 4, Y = 4, Width = 40, Height = 20
        };

        manager.Open(scene);
        manager.Windows.Show(tool);
        manager.UpdateFrame(new Size(200, 100), 0);
        manager.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["hud", "menu", "tool"], draws);

        var hud = manager.Hud.Get(key);
        Assert.Same(hudRoot, hud.Root);
        Assert.Same(manager.Hud.Window.Content, hudRoot.Parent);
        Assert.Same(manager.Hud.Window, hudRoot.Window);
        Assert.Same(scene, manager.CurrentMenu);

        draws.Clear();
        scene.Close();
        manager.UpdateFrame(new Size(200, 100), 0);
        manager.AppendDrawCommands(new DrawCommandList());
        Assert.Equal(["hud", "tool"], draws);
        Assert.Same(tool, manager.Windows.FocusedWindow);
        manager.Destroy();
    }

    [Fact]
    public void UpdateLayoutsHudWhenCurrentSceneIsAbsent()
    {
        var manager = new UIManager();
        var hudRoot = new TestNode { CoreDesiredSize = new Size(5, 5) };
        var key = InitializeHud(manager, hudRoot);

        manager.UpdateFrame(new Size(200, 100), 0);

        Assert.True(manager.Hud.Get(key).Root.IsArrangeValid);
        manager.Destroy();
    }

    [Fact]
    public void OpenPublishesCurrentSceneAfterOpened()
    {
        var manager = new UIManager();
        manager.UpdateFrame(new Size(200, 100), 0);
        var root = new TestNode();
        GameMenu? openingCurrent = null;
        GameMenu? openedCurrent = null;
        var scene = new RecordingScene(root);
        scene.Opening = () =>
        {
            openingCurrent = manager.CurrentMenu;
            Assert.Equal(manager.Surface.Bounds, scene.Bounds);
            manager.Surface.Scale = 2;
        };
        scene.Opened = () => openedCurrent = manager.CurrentMenu;

        manager.Open(scene);

        Assert.Null(openingCurrent);
        Assert.Null(openedCurrent);
        Assert.Same(scene, manager.CurrentMenu);
        Assert.Equal(new Rect(0, 0, 100, 50), scene.Bounds);
        Assert.Same(scene, root.Window);
    }

    [Fact]
    public void CloseClearsCurrentSceneBeforeClosingCallbacks()
    {
        var manager = new UIManager();
        var root = new TestNode();
        GameMenu? closingCurrent = null;
        GameMenu? closedCurrent = null;
        var scene = new RecordingScene(root);
        scene.Closing = () => closingCurrent = manager.CurrentMenu;
        scene.Closed = () => closedCurrent = manager.CurrentMenu;
        manager.Open(scene);

        manager.Close();

        Assert.Null(closingCurrent);
        Assert.Null(closedCurrent);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
    }

    [Fact]
    public void ReplaceFullyClosesOldSceneBeforeOpeningNewScene()
    {
        var manager = new UIManager();
        var oldRoot = new TestNode();
        var newRoot = new TestNode();
        var events = new List<string>();
        var oldScene = new RecordingScene(oldRoot);
        var newScene = new RecordingScene(newRoot);
        oldScene.Closing = () => Record("old-closing");
        oldScene.Closed = () => Record("old-closed");
        newScene.Opening = () => Record("new-opening");
        newScene.Opened = () => Record("new-opened");
        manager.Open(oldScene);

        manager.Open(newScene);

        Assert.Equal(["old-closing", "old-closed", "new-opening", "new-opened"], events);
        Assert.Same(oldScene, oldRoot.Window);
        Assert.Same(newScene, newRoot.Window);
        Assert.Same(newScene, manager.CurrentMenu);

        void Record(string name)
        {
            events.Add(name);
        }
    }

    [Fact]
    public void OpeningCurrentSceneIsANoOp()
    {
        var manager = new UIManager();
        var openedCalls = 0;
        var closingCalls = 0;
        var scene = new RecordingScene(new TestNode());
        scene.Opened = () => openedCalls++;
        scene.Closing = () => closingCalls++;

        manager.Open(scene);
        manager.Open(scene);

        Assert.Equal(1, openedCalls);
        Assert.Equal(0, closingCalls);
        Assert.Same(scene, manager.CurrentMenu);
    }

    [Fact]
    public void OpenRejectsAlreadyOpenSceneWithoutReplacingCurrentScene()
    {
        var manager = new UIManager();
        var current = new GameMenu(new TestNode());
        manager.Open(current);
        var unavailable = new GameMenu(new TestNode());
        unavailable.Show();

        Assert.Throws<ArgumentNullException>(() => manager.Open(null!));
        Assert.Throws<InvalidOperationException>(() => manager.Open(unavailable));

        Assert.Same(current, manager.CurrentMenu);
        unavailable.Close();
        manager.Close();
    }

    [Fact]
    public void MenuCanBeReopenedAfterThePreviousHostDetaches()
    {
        var first = new UIManager();
        var scene = new GameMenu(new TestNode());
        first.Open(scene);

        first.Destroy();
        var second = new UIManager();
        second.Open(scene);

        Assert.Null(first.CurrentMenu);
        Assert.Same(second.Surface, scene.Surface);
        Assert.Same(scene, second.CurrentMenu);
        second.Destroy();
    }

    [Fact]
    public void LifecycleCallbacksRejectUpdateAndDestroy()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var scene = new RecordingScene(new TestNode());
        scene.Opening = Capture;
        scene.Opened = Capture;
        scene.Closing = Capture;
        scene.Closed = Capture;

        manager.Open(scene);
        manager.Close();

        Assert.Equal(8, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));

        void Capture()
        {
            errors.Add(Record.Exception(manager.Update));
            errors.Add(Record.Exception(manager.Destroy));
        }
    }

    [Theory]
    [InlineData("opening")]
    [InlineData("opened")]
    [InlineData("closing")]
    [InlineData("closed")]
    public void LifecycleCallbackQueuesSceneRequests(string hook)
    {
        var manager = new UIManager();
        var first = new RecordingScene(new TestNode());
        var second = new RecordingScene(new TestNode());
        var third = new RecordingScene(new TestNode());
        var notifications = new List<(GameMenu? Old, GameMenu? New)>();
        manager.CurrentMenuChanged += (oldScene, newScene) => notifications.Add((oldScene, newScene));
        GameMenu? currentDuringCallback = null;
        Action callback = () =>
        {
            currentDuringCallback = manager.CurrentMenu;
            manager.Open(second);
            manager.Close();
            manager.Close();
            manager.Open(third);
            Assert.Same(currentDuringCallback, manager.CurrentMenu);
        };

        switch (hook)
        {
            case "opening":
                first.Opening = callback;
                break;
            case "opened":
                first.Opened = callback;
                break;
            case "closing":
                first.Closing = callback;
                break;
            case "closed":
                first.Closed = callback;
                break;
        }

        manager.Open(first);
        if (hook is "closing" or "closed")
            manager.Close();

        Assert.Null(currentDuringCallback);
        Assert.Same(third, manager.CurrentMenu);
        var expected = hook is "closing" or "closed"
            ? new (GameMenu? Old, GameMenu? New)[]
            {
                (null, first), (first, null), (null, second), (second, null), (null, third)
            }
            : new (GameMenu? Old, GameMenu? New)[]
            {
                (null, first), (first, second), (second, null), (null, third)
            };
        Assert.Equal(expected, notifications);
        manager.Destroy();
    }

    [Fact]
    public void NotificationSubscribersObserveEachTransitionNewScene()
    {
        var manager = new UIManager();
        var first = new GameMenu(new TestNode());
        var second = new GameMenu(new TestNode());
        var third = new GameMenu(new TestNode());
        var events = new List<(string Subscriber, GameMenu? New)>();
        var queued = false;
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            events.Add(("first", newScene));
            if (!queued && ReferenceEquals(newScene, first))
            {
                queued = true;
                Assert.Throws<InvalidOperationException>(manager.Update);
                Assert.Throws<InvalidOperationException>(() => manager.AppendDrawCommands(new DrawCommandList()));
                Assert.Throws<InvalidOperationException>(manager.Destroy);
                manager.Open(second);
                manager.Open(third);
            }
        };
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            events.Add(("second", newScene));
            Assert.Same(manager.CurrentMenu, newScene);
        };

        manager.Open(first);
        manager.Close();

        var expected = new (string Subscriber, GameMenu? New)[]
        {
            ("first", first), ("second", first),
            ("first", second), ("second", second),
            ("first", third), ("second", third),
            ("first", null), ("second", null)
        };
        Assert.Equal(expected, events);
        manager.Destroy();
    }

    [Fact]
    public void NotificationCanCloseAndReopenSameScene()
    {
        var manager = new UIManager();
        var scene = new RecordingScene(new TestNode());
        var openedCalls = 0;
        var closedCalls = 0;
        scene.Opened = () => openedCalls++;
        scene.Closed = () => closedCalls++;
        var queued = false;
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            if (queued || !ReferenceEquals(newScene, scene))
                return;

            queued = true;
            manager.Close();
            manager.Open(scene);
            manager.Open(scene);
        };

        manager.Open(scene);

        Assert.Same(scene, manager.CurrentMenu);
        Assert.Equal(2, openedCalls);
        Assert.Equal(1, closedCalls);
        manager.Destroy();
    }

    [Fact]
    public void LifecycleCallbackFailureDropsQueuedRequests()
    {
        var manager = new UIManager();
        var expected = new InvalidOperationException("opening");
        var second = new RecordingScene(new TestNode());
        var secondOpened = 0;
        second.Opened = () => secondOpened++;
        var first = new RecordingScene(new TestNode())
        {
            Opening = () =>
            {
                manager.Open(second);
                manager.Close();
                throw expected;
            }
        };

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(first));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Equal(0, secondOpened);
        manager.Destroy();
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu(new TestNode())));
    }

    [Fact]
    public void NotificationFailureDropsQueuedRequests()
    {
        var manager = new UIManager();
        var expected = new InvalidOperationException("changed");
        var first = new RecordingScene(new TestNode());
        var second = new RecordingScene(new TestNode());
        var secondOpened = 0;
        second.Opened = () => secondOpened++;
        var queued = false;
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            if (queued || !ReferenceEquals(newScene, first))
                return;

            queued = true;
            manager.Open(second);
            throw expected;
        };

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(first));

        Assert.Same(expected, actual);
        Assert.Same(first, manager.CurrentMenu);
        Assert.Equal(0, secondOpened);
        manager.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DequeuedTargetFailureKeepsPreviouslyCommittedScene(bool precedingSuccess)
    {
        var manager = new UIManager();
        var first = new RecordingScene(new TestNode());
        var middle = new GameMenu(new TestNode());
        var closingCalls = 0;
        first.Closing = () => closingCalls++;
        var occupied = new GameMenu(new TestNode());
        var tail = new RecordingScene(new TestNode());
        var tailOpened = 0;
        tail.Opened = () => tailOpened++;
        occupied.Show();
        var queued = false;
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            if (queued || !ReferenceEquals(newScene, first))
                return;

            queued = true;
            if (precedingSuccess)
                manager.Open(middle);
            manager.Open(occupied);
            manager.Open(tail);
        };
        var changes = new List<(GameMenu? Old, GameMenu? New)>();
        manager.CurrentMenuChanged += (oldScene, newScene) => changes.Add((oldScene, newScene));

        Assert.Throws<InvalidOperationException>(() => manager.Open(first));

        Assert.Same(precedingSuccess ? middle : first, manager.CurrentMenu);
        Assert.Equal(precedingSuccess ? 1 : 0, closingCalls);
        (GameMenu? Old, GameMenu? New)[] expected = precedingSuccess
            ? [(null, first), (first, middle)]
            : [(null, first)];
        Assert.Equal(expected, changes);
        Assert.Equal(0, tailOpened);
        occupied.Close();
        manager.Destroy();
    }

    [Fact]
    public void CloseFailureStopsSceneChangeNotifications()
    {
        var manager = new UIManager();
        var closeError = new InvalidOperationException("close");
        var notifyError = new InvalidOperationException("notify");
        var failedChangeNotified = false;
        var oldScene = new RecordingScene(new TestNode())
        {
            Closing = () => throw closeError
        };
        var next = new RecordingScene(new TestNode());
        var tail = new RecordingScene(new TestNode());
        var openedCalls = 0;
        next.Opened = () => openedCalls++;
        tail.Opened = () => openedCalls++;
        var queued = false;
        manager.CurrentMenuChanged += (_, newScene) =>
        {
            if (!queued && ReferenceEquals(newScene, oldScene))
            {
                queued = true;
                manager.Open(next);
                manager.Open(tail);
                return;
            }

            failedChangeNotified = true;
            throw notifyError;
        };

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(oldScene));

        Assert.Same(closeError, actual);
        Assert.False(failedChangeNotified);
        Assert.Null(manager.CurrentMenu);
        Assert.Equal(0, openedCalls);
        manager.Destroy();
    }

    [Fact]
    public void DestroyLifecycleCallbacksRejectNestedManagerOperations()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var scene = new RecordingScene(new TestNode());
        scene.Closing = Capture;
        scene.Closed = Capture;
        manager.Open(scene);

        manager.Destroy();

        Assert.Equal(8, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu(new TestNode())));

        void Capture() => CaptureNestedOperationErrors(manager, errors);
    }

    [Fact]
    public void LayoutCallbacksRejectNestedManagerOperations()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var root = new TestNode
        {
            CoreDesiredSize = new Size(5, 5),
            MeasureAction = () => CaptureNestedOperationErrors(manager, errors),
            ArrangeAction = () => CaptureNestedOperationErrors(manager, errors)
        };
        var scene = new GameMenu(root);
        manager.Open(scene);

        manager.UpdateFrame(new Size(20, 20), 0);

        Assert.Equal(8, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Same(scene, manager.CurrentMenu);
        manager.Close();
    }

    [Fact]
    public void HudLayoutRejectsNestedManagerOperations()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var node = new TestNode
        {
            CoreDesiredSize = new Size(5, 5),
            MeasureAction = () => CaptureNestedOperationErrors(manager, errors),
            ArrangeAction = () => CaptureNestedOperationErrors(manager, errors)
        };
        InitializeHud(manager, node);

        manager.UpdateFrame(new Size(20, 20), 0);

        Assert.Equal(8, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        manager.Destroy();
    }

    [Fact]
    public void ToolkitPostRunsBeforeManagerLayout()
    {
        var manager = new UIManager();
        var events = new List<string>();
        var root = new TestNode
        {
            CoreDesiredSize = new Size(5, 5),
            MeasureAction = () => events.Add("measure"),
            ArrangeAction = () => events.Add("arrange")
        };
        var scene = new GameMenu(root);
        manager.Open(scene);
        UIToolkit.Post(() =>
        {
            manager.Surface.Scale = 2;
            events.Add("post");
        });

        manager.UpdateFrame(new Size(20, 10), 0);

        Assert.Equal(["post", "measure", "arrange"], events);
        Assert.Equal(new Size(10, 5), root.LastMeasureConstraint);
        manager.Close();
    }

    [Fact]
    public void PostedLayoutRoundingChangeAppliesDuringTheSameUpdate()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(10.25, 10.25) };
        var scene = new GameMenu(root);
        manager.Open(scene);
        UIToolkit.Post(() => scene.UseLayoutRounding = false);

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(new Size(10.25, 10.25), root.DesiredSize);
        manager.Close();
    }

    [Fact]
    public void LayoutRoundingChangeInvalidatesAndReflowsLayout()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(10.25, 10.25) };
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(new Size(11, 11), root.DesiredSize);

        scene.UseLayoutRounding = false;

        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(new Size(10.25, 10.25), root.DesiredSize);
        manager.Close();
    }

    [Fact]
    public void UpdateAppliesCurrentSceneScaleAndReflowsWhenScaleChanges()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(5, 5) };
        var scene = new GameMenu(root);
        manager.Surface.Scale = 2;
        manager.Open(scene);

        manager.UpdateFrame(new Size(100, 80), 0);

        Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 50, 40), root.Bounds);

        manager.Surface.Scale = 4;
        Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);

        manager.UpdateFrame(new Size(100, 80), 0);

        Assert.Equal(new Size(25, 20), root.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 25, 20), root.Bounds);
        manager.Close();
    }

    [Fact]
    public void MenuSwitchesKeepTheSharedSurfaceScale()
    {
        var manager = new UIManager();
        var firstRoot = new TestNode { CoreDesiredSize = new Size(5, 5) };
        var secondRoot = new TestNode { CoreDesiredSize = new Size(5, 5) };
        manager.Surface.Scale = 2;
        var first = new GameMenu(firstRoot);
        var second = new GameMenu(secondRoot);

        manager.Open(first);
        manager.UpdateFrame(new Size(100, 80), 0);
        manager.Open(second);
        manager.UpdateFrame(new Size(100, 80), 0);

        Assert.Null(first.Surface);
        Assert.Equal(new Size(50, 40), firstRoot.LastMeasureConstraint);
        Assert.Same(manager.Surface, second.Surface);
        Assert.Equal(2, second.Scale);
        Assert.Equal(new Size(50, 40), secondRoot.LastMeasureConstraint);
        manager.Close();
    }

    [Fact]
    public void ReopeningReusesLayoutCacheUntilLayoutEnvironmentChanges()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(10.25, 10.25) };
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Close();
        var measureCalls = root.MeasureCalls;
        var arrangeCalls = root.ArrangeCalls;

        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Close();

        Assert.Equal(measureCalls, root.MeasureCalls);
        Assert.Equal(arrangeCalls, root.ArrangeCalls);

        scene.UseLayoutRounding = false;
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(measureCalls + 1, root.MeasureCalls);
        Assert.Equal(arrangeCalls + 1, root.ArrangeCalls);
        manager.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToolkitCallbacksSwitchScenesAndPrepareTheReplacement(bool fromTicker)
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(5, 5) };
        var scene = new GameMenu(root);
        var events = new List<string>();
        var replacementRoot = new TestNode { MeasureAction = () => events.Add("layout") };
        var replacement = new RecordingScene(replacementRoot) { FrameAction = _ => events.Add("frame") };
        manager.Open(scene);

        void Switch()
        {
            events.Add("switch");
            manager.Close();
            manager.Open(replacement);
        }

        var switching = UIToolkit.CreateTicker(_ => Switch());
        var pending = UIToolkit.CreateTicker(_ => events.Add("old-tick"));
        var newTicker = UIToolkit.CreateTicker(_ => events.Add("new-tick"));
        if (fromTicker)
            switching.Start();
        else
            UIToolkit.Post(Switch);
        pending.Start();
        newTicker.Start();

        try
        {
            manager.UpdateFrame(new Size(20, 10), 0);
            Assert.Equal(["switch", "old-tick", "new-tick", "frame", "layout"], events);
            Assert.Same(replacement, manager.CurrentMenu);
            Assert.False(scene.IsOpen);
            Assert.True(pending.IsActive);
            Assert.Equal(0, root.MeasureCalls);
            Assert.True(replacementRoot.IsArrangeValid);

            events.Clear();
            switching.Stop();
            manager.UpdateFrame(new Size(20, 10), 0);
            Assert.Equal(["old-tick", "new-tick", "frame"], events);
        }
        finally
        {
            switching.Stop();
            pending.Stop();
            newTicker.Stop();
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DispatchedReplacementKeepsOldSceneUntilQueueRuns(bool fromFrameCallback)
    {
        var queue = new EngineWorkQueue();
        var dispatcher = new EngineDispatcher(queue);
        var manager = new UIManager();
        var events = new List<string>();
        var oldScene = new RecordingScene(new TestNode
        {
            CoreDesiredSize = new Size(10, 10),
            DrawAction = DrawRectangle
        });
        var replacement = new RecordingScene(new TestNode
        {
            CoreDesiredSize = new Size(10, 10),
            MeasureAction = () => events.Add("layout"),
            DrawAction = DrawRectangle
        }) { FrameAction = _ => events.Add("frame") };
        Task change = Task.CompletedTask;
        manager.Open(oldScene);

        void Replace()
        {
            change = dispatcher.InvokeAsync(() =>
            {
                manager.Open(replacement);
                UIToolkit.Post(() => events.Add("post"));
            });
        }

        if (fromFrameCallback)
            oldScene.FrameAction = _ => Replace();
        else
            UIToolkit.Post(Replace);

        manager.UpdateFrame(new Size(20, 10), 0);

        Assert.Same(oldScene, oldScene.Content!.Window);
        Assert.Same(oldScene, manager.CurrentMenu);
        Assert.False(change.IsCompleted);
        Assert.False(replacement.IsOpen);
        Assert.Empty(events);
        Assert.False(replacement.Content!.IsMeasureValid);
        var commands = new DrawCommandList();
        manager.AppendDrawCommands(commands);
        Assert.Single(commands.OfType<FillRectangleCommand>());

        queue.RunPending();
        Assert.True(change.IsCompletedSuccessfully);
        Assert.Same(replacement, manager.CurrentMenu);
        Assert.False(oldScene.IsOpen);

        manager.UpdateFrame(new Size(20, 10), 0);

        Assert.Equal(["post", "frame", "layout"], events);
        Assert.True(replacement.Content!.IsArrangeValid);
        commands.Clear();
        manager.AppendDrawCommands(commands);
        Assert.Single(commands.OfType<FillRectangleCommand>());
        manager.Destroy();
        queue.Destroy();
        await change;
    }

    [Fact]
    public void UpdateUsesViewportBoundsAndExistingLayoutCaches()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(5, 5) };
        manager.Open(new GameMenu(root));

        manager.UpdateFrame(new Size(20, 10), 0);

        Assert.Equal(new Size(20, 10), root.LastMeasureConstraint);
        Assert.Equal(new Size(20, 10), root.LastArrangeSize);
        Assert.Equal(new Rect(0, 0, 20, 10), root.Bounds);
        Assert.Equal(1, root.MeasureCalls);
        Assert.Equal(1, root.ArrangeCalls);

        manager.UpdateFrame(new Size(20, 10), 0);
        Assert.Equal(1, root.MeasureCalls);
        Assert.Equal(1, root.ArrangeCalls);

        manager.UpdateFrame(new Size(30, 15), 0);
        Assert.Equal(2, root.MeasureCalls);
        Assert.Equal(2, root.ArrangeCalls);
        Assert.Equal(new Rect(0, 0, 30, 15), root.Bounds);
        manager.Close();
    }

    [Fact]
    public void InvalidViewportRejectsLayoutAfterTheIndependentToolkitUpdate()
    {
        var manager = new UIManager();
        var calls = 0;
        var scene = new GameMenu(new TestNode());
        manager.Open(scene);
        UIToolkit.Post(() => calls++);

        Assert.Throws<ArgumentOutOfRangeException>(() => manager.UpdateFrame(Size.Infinite, 0));
        Assert.Equal(1, calls);

        manager.UpdateFrame(new Size(20, 10), 0);
        Assert.Equal(1, calls);
        manager.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    public void WrongThreadManagerOperationsFailWithoutChangingState()
    {
        var manager = new UIManager();
        var scene = new GameMenu(new TestNode());
        manager.Open(scene);

        var errors = RunOnBackgroundThread(() =>
            (Open: Record.Exception(() => manager.Open(new GameMenu(new TestNode()))),
                Close: Record.Exception(manager.Close),
                Update: Record.Exception(() => manager.UpdateFrame(new Size(20, 20), 0)),
                Destroy: Record.Exception(manager.Destroy)));

        Assert.IsType<InvalidOperationException>(errors.Open);
        Assert.IsType<InvalidOperationException>(errors.Close);
        Assert.IsType<InvalidOperationException>(errors.Update);
        Assert.IsType<InvalidOperationException>(errors.Destroy);
        Assert.Same(scene, manager.CurrentMenu);
        manager.Close();
    }

    [Fact]
    public void CurrentSceneChangedPublishesOnlyFinalTransitions()
    {
        var manager = new UIManager();
        var first = new GameMenu(new TestNode());
        var second = new GameMenu(new TestNode());
        var changes = new List<(GameMenu? Old, GameMenu? New)>();
        manager.CurrentMenuChanged += (oldScene, newScene) => changes.Add((oldScene, newScene));

        manager.Open(first);
        manager.Open(second);
        manager.Open(second);
        manager.Close();

        Assert.Equal(3, changes.Count);
        Assert.Null(changes[0].Old);
        Assert.Same(first, changes[0].New);
        Assert.Same(first, changes[1].Old);
        Assert.Same(second, changes[1].New);
        Assert.Same(second, changes[2].Old);
        Assert.Null(changes[2].New);
    }

    [Fact]
    public void FailedReplacementStopsBeforePublishingSceneChange()
    {
        var manager = new UIManager();
        var expected = new InvalidOperationException("closing");
        var oldScene = new RecordingScene(new TestNode())
        {
            Closing = () => throw expected
        };
        var replacement = new GameMenu(new TestNode());
        var changes = new List<(GameMenu? Old, GameMenu? New)>();
        manager.CurrentMenuChanged += (old, current) => changes.Add((old, current));
        manager.Open(oldScene);
        changes.Clear();

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(replacement));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Empty(changes);
    }

    [Fact]
    public void DestroyStopsBeforeHudAndNotificationWhenSceneCloseFails()
    {
        var manager = new UIManager();
        var expected = new InvalidOperationException("closing");
        var scene = new RecordingScene(new TestNode())
        {
            Closing = () => throw expected
        };
        var changes = new List<(GameMenu? Old, GameMenu? New)>();
        manager.CurrentMenuChanged += (old, current) => changes.Add((old, current));
        manager.Open(scene);
        changes.Clear();

        var actual = Assert.Throws<InvalidOperationException>(manager.Destroy);

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.True(manager.Hud.Window.IsOpen);
        Assert.Empty(changes);
    }

    [Fact]
    public void DestroyClosesSceneAndIsIdempotent()
    {
        var manager = new UIManager();
        var scene = new GameMenu(new TestNode());
        manager.Open(scene);

        manager.Destroy();
        manager.Destroy();

        Assert.Null(manager.CurrentMenu);
        Assert.False(manager.Windows.Hosts(manager.Surface));
        Assert.Same(scene, scene.Content!.Window);
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu(new TestNode())));
        Assert.Throws<ObjectDisposedException>(manager.Close);
        Assert.Throws<ObjectDisposedException>(() => manager.UpdateFrame(new Size(20, 20), 0));
    }

    [Fact]
    public void DestroyDuringToolkitPostIsRejectedAndLayoutContinues()
    {
        var manager = new UIManager();
        var root = new TestNode { CoreDesiredSize = new Size(5, 5) };
        var scene = new GameMenu(root);
        var events = new List<string>();
        manager.Open(scene);
        UIToolkit.Post(() =>
        {
            events.Add("current-start");
            Assert.Throws<InvalidOperationException>(manager.Destroy);
            events.Add("current-end");
        });
        UIToolkit.Post(() => events.Add("remaining"));

        manager.UpdateFrame(new Size(20, 10), 0);

        Assert.Equal(["current-start", "current-end", "remaining"], events);
        Assert.Equal(1, root.MeasureCalls);
        Assert.Equal(1, root.ArrangeCalls);
        Assert.Same(scene, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public async Task HoverRefreshCanDispatchSceneReplacement()
    {
        var queue = new EngineWorkQueue();
        var dispatcher = new EngineDispatcher(queue);
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = new TestNode { Width = 20, Height = 20, DrawAction = DrawRectangle };
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
        var replacement = new GameMenu(new TestNode
        {
            CoreDesiredSize = new Size(10, 10),
            DrawAction = DrawRectangle
        });
        Exception? updateError = null;
        Task change = Task.CompletedTask;
        leaf.PointerExited += (_, _) =>
        {
            updateError = Record.Exception(() => manager.UpdateFrame(new Size(100, 100), 0));
            Assert.Throws<InvalidOperationException>(() => manager.Open(replacement));
            change = dispatcher.InvokeAsync(() => manager.Open(replacement));
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        leaf.IsHitTestVisible = false;

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.IsType<InvalidOperationException>(updateError);
        Assert.Same(scene, manager.CurrentMenu);
        Assert.False(change.IsCompleted);
        var commands = new DrawCommandList();
        manager.AppendDrawCommands(commands);
        Assert.Single(commands.OfType<FillRectangleCommand>());

        queue.RunPending();
        Assert.True(change.IsCompletedSuccessfully);
        Assert.Same(replacement, manager.CurrentMenu);
        manager.UpdateFrame(new Size(100, 100), 0);
        commands.Clear();
        manager.AppendDrawCommands(commands);
        Assert.Single(commands.OfType<FillRectangleCommand>());
        manager.Destroy();
        queue.Destroy();
        await change;
    }

    [Fact]
    public void ToolkitPrecedesAllGameFrameCallbacksAndLayout()
    {
        var events = new List<string>();
        var manager = new UIManager { IsGameActive = true };
        var hud = new RecordingHud(new TestNode { MeasureAction = () => events.Add("hud-layout") })
        {
            FixedAction = () => events.Add("hud-fixed"),
            FrameAction = alpha =>
            {
                Assert.Equal(0.75, alpha);
                events.Add("hud-frame");
            }
        };
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "updates"), new HudDefinition(() => hud));
        definitions.Freeze();
        manager.InitializeHud(definitions);
        UIToolkit.Post(() => events.Add("hud-post"));
        var scene = new RecordingScene(new TestNode { MeasureAction = () => events.Add("scene-layout") })
        {
            FixedAction = () => events.Add("scene-fixed"),
            FrameAction = alpha =>
            {
                Assert.Equal(0.75, alpha);
                events.Add("scene-frame");
            }
        };
        manager.Open(scene);
        UIToolkit.Post(() => events.Add("scene-post"));

        manager.Update();
        Assert.Equal(["hud-fixed", "scene-fixed"], events);
        events.Clear();
        manager.UpdateFrame(new Size(100, 100), 0.75);

        Assert.Equal(["hud-post", "scene-post", "hud-frame", "scene-frame", "hud-layout", "scene-layout"], events);
        events.Clear();
        manager.UpdateFrame(new Size(100, 100), 0.75);
        Assert.Equal(["hud-frame", "scene-frame"], events);
        manager.Destroy();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HudPostAndFrameCallbackCanDispatchSceneOpening(bool fromFrameCallback)
    {
        var queue = new EngineWorkQueue();
        var dispatcher = new EngineDispatcher(queue);
        var events = new List<string>();
        var manager = new UIManager { IsGameActive = true };
        var hud = new RecordingHud(new TestNode());
        var scene = new RecordingScene(new TestNode
        {
            CoreDesiredSize = new Size(10, 10),
            MeasureAction = () => events.Add("layout"),
            DrawAction = DrawRectangle
        }) { FrameAction = _ => events.Add("scene-frame") };
        Task change = Task.CompletedTask;

        void OpenScene()
        {
            hud.FrameAction = null;
            events.Add("hud-request");
            change = dispatcher.InvokeAsync(() =>
            {
                manager.Open(scene);
                UIToolkit.Post(() => events.Add("scene-post"));
            });
        }

        if (fromFrameCallback)
            hud.FrameAction = _ => OpenScene();
        else
            UIToolkit.Post(OpenScene);
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "opener"), new HudDefinition(() => hud));
        definitions.Freeze();
        manager.InitializeHud(definitions);

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(["hud-request"], events);
        Assert.Null(manager.CurrentMenu);
        Assert.False(change.IsCompleted);
        Assert.False(scene.Content!.IsMeasureValid);
        var commands = new DrawCommandList();
        manager.AppendDrawCommands(commands);
        Assert.Empty(commands.OfType<FillRectangleCommand>());

        queue.RunPending();
        Assert.True(change.IsCompletedSuccessfully);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(["hud-request", "scene-post", "scene-frame", "layout"], events);
        Assert.True(scene.Content!.IsArrangeValid);
        commands.Clear();
        manager.AppendDrawCommands(commands);
        Assert.Single(commands.OfType<FillRectangleCommand>());
        manager.Destroy();
        queue.Destroy();
        await change;
    }

    [Fact]
    public async Task DispatchedCloseRunsOutsideFramePreparation()
    {
        var queue = new EngineWorkQueue();
        var dispatcher = new EngineDispatcher(queue);
        var manager = new UIManager();
        Task change = Task.CompletedTask;
        var scene = new RecordingScene(new TestNode())
        {
            FrameAction = _ => change = dispatcher.InvokeAsync(manager.Close)
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(scene, manager.CurrentMenu);
        Assert.True(scene.Content!.IsArrangeValid);
        Assert.False(change.IsCompleted);

        queue.RunPending();

        Assert.Null(manager.CurrentMenu);
        Assert.False(scene.IsOpen);
        Assert.True(change.IsCompletedSuccessfully);
        manager.Destroy();
        queue.Destroy();
        await change;
    }

    [Fact]
    public async Task DispatchedOpeningFailureIsReportedThroughTask()
    {
        var queue = new EngineWorkQueue();
        var dispatcher = new EngineDispatcher(queue);
        var manager = new UIManager();
        var failure = new InvalidOperationException("opening failed");
        var replacement = new RecordingScene
        {
            Opening = () => throw failure
        };
        Task change = Task.CompletedTask;
        var scene = new RecordingScene
        {
            FrameAction = _ => change = dispatcher.InvokeAsync(() => manager.Open(replacement))
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(scene, manager.CurrentMenu);
        queue.RunPending();
        Assert.Null(manager.CurrentMenu);
        manager.Destroy();
        queue.Destroy();

        Assert.True(change.IsFaulted);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => change);
        Assert.Same(failure, actual);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HudUpdateFailureStopsAllLaterStagesAndAllowsNextUpdate(bool fixedUpdate)
    {
        var events = new List<string>();
        var failure = new InvalidOperationException("HUD update failed");
        var shouldThrow = true;
        var hudRoot = new TestNode { MeasureAction = () => events.Add("hud-layout") };
        var firstHud = new RecordingHud(hudRoot)
        {
            FixedAction = () =>
            {
                events.Add("first-fixed");
                if (shouldThrow && fixedUpdate)
                    throw failure;
            },
            FrameAction = _ =>
            {
                events.Add("first-frame");
                if (shouldThrow && !fixedUpdate)
                    throw failure;
            }
        };
        var laterHud = new RecordingHud(new Panel())
        {
            FixedAction = () => events.Add("later-fixed"),
            FrameAction = _ => events.Add("later-frame")
        };
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"), new HudDefinition(() => firstHud));
        definitions.Register(ResourceKey.Create("test", "later"), new HudDefinition(() => laterHud));
        definitions.Freeze();
        var root = new TestNode { MeasureAction = () => events.Add("scene-layout") };
        var scene = new RecordingScene(root)
        {
            FixedAction = () => events.Add("scene-fixed"),
            FrameAction = _ => events.Add("scene-frame")
        };
        var hudTicker = UIToolkit.CreateTicker(_ => events.Add("hud-ticker"));
        var ticker = UIToolkit.CreateTicker(_ => events.Add("scene-ticker"));
        var manager = new UIManager { IsGameActive = true };
        try
        {
            manager.InitializeHud(definitions);
            manager.Open(scene);
            UIToolkit.Post(() => events.Add("hud-post"));
            UIToolkit.Post(() => events.Add("scene-post"));
            hudTicker.Start();
            ticker.Start();

            var actual = fixedUpdate
                ? Assert.Throws<InvalidOperationException>(manager.Update)
                : Assert.Throws<InvalidOperationException>(() =>
                    manager.UpdateFrame(new Size(100, 100), 0.25, TimeSpan.FromSeconds(10)));

            Assert.Same(failure, actual);
            Assert.Equal(
                fixedUpdate
                    ? new[] { "first-fixed" }
                    : ["hud-post", "scene-post", "hud-ticker", "scene-ticker", "first-frame"], events);
            Assert.False(manager.Hud.Window.IsUpdating);
            Assert.False(scene.IsUpdating);
            Assert.False(hudRoot.IsMeasureValid);
            Assert.False(root.IsMeasureValid);
            Assert.True(hudTicker.IsActive);
            Assert.True(ticker.IsActive);

            shouldThrow = false;
            events.Clear();
            manager.Update();
            Assert.Equal(["first-fixed", "later-fixed", "scene-fixed"], events);
            events.Clear();
            manager.UpdateFrame(new Size(100, 100), 0.5, TimeSpan.FromSeconds(11));
            var expectedEvents = new List<string>();
            if (fixedUpdate)
                expectedEvents.AddRange(["hud-post", "scene-post"]);
            expectedEvents.AddRange([
                "hud-ticker", "scene-ticker", "first-frame", "later-frame", "scene-frame",
                "hud-layout", "scene-layout"
            ]);
            Assert.Equal(expectedEvents, events);
        }
        finally
        {
            hudTicker.Stop();
            ticker.Stop();
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateFailureRestoresGuardsAndAllowsCleanup(bool fixedUpdate)
    {
        var manager = new UIManager();
        var failure = new InvalidOperationException("update failed");
        var scene = new RecordingScene(new TestNode())
        {
            FixedAction = () => throw failure,
            FrameAction = _ => throw failure
        };
        manager.Open(scene);

        var actual = fixedUpdate
            ? Assert.Throws<InvalidOperationException>(manager.Update)
            : Assert.Throws<InvalidOperationException>(() => manager.UpdateFrame(new Size(100, 100), 0));

        Assert.Same(failure, actual);
        Assert.Same(scene, manager.CurrentMenu);
        manager.Destroy();
        Assert.Null(manager.CurrentMenu);
    }

    [Fact]
    public void ManagerRejectsNestedUpdateAndRecordingDuringPost()
    {
        var manager = new UIManager();
        UIToolkit.Post(() =>
        {
            Assert.Throws<InvalidOperationException>(manager.Update);
            Assert.Throws<InvalidOperationException>(manager.Destroy);
            Assert.Throws<InvalidOperationException>(() => manager.UpdateFrame(new Size(10, 10), 0));
            Assert.Throws<InvalidOperationException>(() => manager.AppendDrawCommands(new DrawCommandList()));
        });

        manager.UpdateFrame(new Size(10, 10), 0);
        manager.Destroy();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateCallbacksRejectSynchronousSceneChangesAndDestruction(bool fixedUpdate)
    {
        var manager = new UIManager();
        var root = new TestNode();
        var replacement = new GameMenu();
        var calls = 0;

        void Check()
        {
            calls++;
            Assert.Throws<InvalidOperationException>(() => manager.Open(replacement));
            Assert.Throws<InvalidOperationException>(manager.Close);
            Assert.Throws<InvalidOperationException>(manager.Destroy);
        }

        var scene = new RecordingScene(root)
        {
            FixedAction = Check,
            FrameAction = _ => Check()
        };
        manager.Open(scene);

        if (fixedUpdate)
            manager.Update();
        else
            manager.UpdateFrame(new Size(10, 10), 0);

        Assert.Same(scene, manager.CurrentMenu);
        Assert.Equal(1, calls);
        Assert.False(replacement.IsOpen);
        Assert.True(scene.IsOpen);
        Assert.Equal(!fixedUpdate, root.IsMeasureValid);
        manager.Destroy();
        Assert.Throws<ObjectDisposedException>(manager.Update);
        Assert.Throws<ObjectDisposedException>(() => manager.AppendDrawCommands(new DrawCommandList()));
        manager.Destroy();
    }

    private static void DrawRectangle(DrawingContext context) =>
        context.FillRectangle(new Rect(0, 0, 10, 10), Color.White);

    private static void CaptureNestedOperationErrors(
        UIManager manager,
        ICollection<Exception?> errors)
    {
        errors.Add(Record.Exception(() => manager.Open(new GameMenu(new TestNode()))));
        errors.Add(Record.Exception(manager.Close));
        errors.Add(Record.Exception(manager.Destroy));
        errors.Add(Record.Exception(() => manager.UpdateFrame(new Size(10, 10), 0)));
    }

    private static ResourceKey InitializeHud(UIManager manager, UIElement root)
    {
        var key = ResourceKey.Create("test", "hud");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(key, new HudDefinition(() => new RecordingHud(root)));
        definitions.Freeze();
        manager.InitializeHud(definitions);
        manager.IsGameActive = true;
        return key;
    }

    private sealed class TestNode : UIElement
    {
        internal Size CoreDesiredSize { get; set; }
        internal Size LastMeasureConstraint { get; private set; }
        internal Size LastArrangeSize { get; private set; }
        internal Action? MeasureAction { get; set; }
        internal Action? ArrangeAction { get; set; }
        internal Action<DrawingContext>? DrawAction { get; set; }
        internal int MeasureCalls { get; private set; }
        internal int ArrangeCalls { get; private set; }

        protected override Size MeasureCore(Size availableSize)
        {
            MeasureCalls++;
            LastMeasureConstraint = availableSize;
            MeasureAction?.Invoke();
            return CoreDesiredSize;
        }

        protected override void ArrangeCore(Size finalSize)
        {
            ArrangeCalls++;
            LastArrangeSize = finalSize;
            ArrangeAction?.Invoke();
        }

        protected override void DrawCore(DrawingContext context) => DrawAction?.Invoke(context);
    }

    private sealed class RecordingHud(UIElement root) : Hud(root)
    {
        internal Action? FixedAction { get; init; }
        internal Action<double>? FrameAction { get; set; }

        protected override void OnFixedUpdate() => FixedAction?.Invoke();
        protected override void OnFrameUpdate(double alpha) => FrameAction?.Invoke(alpha);
    }

    private sealed class RecordingScene(UIElement? root = null) : GameMenu(root)
    {
        internal Action? Opening { get; set; }
        internal Action? Opened { get; set; }
        internal Action? Closing { get; set; }
        internal Action? Closed { get; set; }
        internal Action? FixedAction { get; set; }
        internal Action<double>? FrameAction { get; set; }

        protected override void OnOpening() => Opening?.Invoke();
        protected override void OnOpened() => Opened?.Invoke();
        protected override void OnClosing() => Closing?.Invoke();
        protected override void OnClosed() => Closed?.Invoke();
        protected override void OnFixedUpdate() => FixedAction?.Invoke();
        protected override void OnFrameUpdate(double alpha) => FrameAction?.Invoke(alpha);
    }
}
