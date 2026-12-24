using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class PopupTests
{
    [Fact]
    public void PopupPositionOverridesAnchorAndKeepsRequestedGeometryAcrossSurfaceChanges()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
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
        surface.Resize(new Size(100, 80));
        windows.PrepareFrame();
        Assert.Equal(new Rect(50, 50, 50, 30), popup.Bounds);
        surface.Resize(new Size(40, 20));
        windows.PrepareFrame();
        Assert.Equal(new Rect(0, 0, 40, 20), popup.Bounds);
        owner.X = 30;
        owner.Y = 40;
        surface.Resize(new Size(200, 120));
        windows.PrepareFrame();
        Assert.Equal(new Rect(80, 60, 50, 30), popup.Bounds);
        popup.FillSurface = true;
        windows.PrepareFrame();
        Assert.Equal(surface.Bounds, popup.Bounds);
        popup.FillSurface = false;
        windows.PrepareFrame();
        Assert.Equal(new Rect(80, 60, 50, 30), popup.Bounds);
        popup.X = double.NaN;
        popup.ClearValue(Window.YProperty);
        windows.PrepareFrame();
        Assert.Equal(new Rect(33, 44, 50, 30), popup.Bounds);
        popup.Width = double.NaN;
        popup.Height = double.NaN;
        windows.PrepareFrame();
        Assert.Equal(new Rect(33, 44, 16, 12), popup.Bounds);
        popup.Close();
        popup.Show(anchor);
        windows.PrepareFrame();
        Assert.Equal(new Rect(33, 64, 16, 12), popup.Bounds);
    }

    [Fact]
    public void PopupAnchorsAndFlipsOnlyOnTheAxisWithoutAnExplicitCoordinate()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        var owner = new Window { X = 60, Y = 60, Width = 20, Height = 10 };
        owner.Show();
        var content = new WindowLayoutProbe { CoreDesiredSize = new Size(30, 20) };
        var popup = new Popup
        {
            Content = content, X = 0,
            TargetLocation = AnchorLocation.BottomRight, OffsetX = 3, OffsetY = 4
        };
        popup.Show(owner);
        surface.Resize(new Size(100, 80));
        windows.PrepareFrame();
        Assert.Equal(new Size(100, 56), content.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 36, 30, 20), popup.Bounds);

        popup.MinHeight = 70;
        windows.PrepareFrame();
        Assert.Equal(new Size(100, 56), content.LastMeasureConstraint);
        Assert.Equal(new Rect(0, 0, 30, 56), popup.Bounds);
        surface.Resize(new Size(100, 160));
        windows.PrepareFrame();
        Assert.Equal(new Rect(0, 74, 30, 70), popup.Bounds);

        popup.ClearValue(Window.MinHeightProperty);
        popup.ClearValue(Window.XProperty);
        popup.Y = 75;
        popup.OffsetY = double.MaxValue;
        surface.Scale = 2;
        surface.Resize(new Size(200, 160));
        windows.PrepareFrame();
        Assert.Equal(new Size(57, 80), content.LastMeasureConstraint);
        Assert.Equal(new Rect(27, 60, 30, 20), popup.Bounds);
    }

    [Fact]
    public void WindowPlacementUsesTheWindowBoundsAndKeepsTheOwnerElementAssociation()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(200, 100));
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
        var background = new Window(target) { FillSurface = true };
        windows.SetBackgroundWindow(background);
        tool.Show();
        popup.Show(anchor);
        Assert.Same(tool, windows.FocusedWindow);
        Assert.True(popup.Content!.Focus());
        Assert.Same(tool, popup.Owner);
        Assert.Same(anchor, popup.OwnerElement);
        Assert.Same(popup.Content, popup.FocusedElement);
        windows.PrepareFrame();
        Assert.Equal(new Point(25, 25), new Point(popup.Bounds.X, popup.Bounds.Y));
        popup.UseWindowBounds = false;
        windows.PrepareFrame();
        Assert.Equal(new Point(65, 65), new Point(popup.Bounds.X, popup.Bounds.Y));
        Assert.Same(anchor, popup.OwnerElement);

        target.Children.Add(anchor);
        windows.PrepareFrame();
        Assert.False(popup.IsOpen);
        Assert.Null(popup.Owner);
        Assert.Null(popup.OwnerElement);
        Assert.Empty(tool.OwnedWindows);

        popup.Show(anchor);
        Assert.Same(background, popup.Owner);
        Assert.Same(popup, Assert.Single(background.OwnedWindows));
    }

    [Fact]
    public void PopupFollowsScrolledOwnerBeyondTheScrollViewport()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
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
        trigger.Click += (_, _) => popup.Show(trigger);
        windows.SetBackgroundWindow(new Window(page) { FillSurface = true });
        windows.PrepareFrame();
        viewport.ScrollTo(0, 10);
        windows.PrepareFrame();

        windows.ProcessPointerPressed(new Point(10, 15), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(10, 15), MouseButton.Left, KeyModifiers.None);
        Assert.True(popup.IsOpen);
        windows.PrepareFrame();
        viewport.ScrollTo(0, 0);
        windows.PrepareFrame();

        windows.ProcessPointerPressed(new Point(10, 55), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(10, 55), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, selections);
    }

    [Fact]
    public void ClickOnRoundedPopupEdgeDismissesWithoutActivatingPageButton()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        var button = new Button();
        var pageClicks = 0;
        button.Click += (_, _) => pageClicks++;
        var popup = new Popup
        {
            Content = new Button { Width = 20, Height = 20 }, OffsetX = 5.125, OffsetY = 10
        };
        surface.Scale = 2;
        surface.Resize(new Size(100, 100));
        var background = new Window(button) { FillSurface = true };
        windows.SetBackgroundWindow(background);
        popup.Show(background);
        windows.PrepareFrame();

        var position = new Point(50, 30);
        Assert.True(windows.ProcessPointerPressed(position, MouseButton.Left, KeyModifiers.None));
        windows.ProcessPointerReleased(position, MouseButton.Left, KeyModifiers.None);

        Assert.False(popup.IsOpen);
        Assert.Equal(0, pageClicks);

        windows.ProcessPointerPressed(position, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(position, MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, pageClicks);
    }

    [Fact]
    public void PopupScrollViewCanScrollAfterBeingConstrainedByWindowEdge()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Panel { Width = 1, Height = 1 };
        Canvas.SetTop(owner, 49);
        var view = new ScrollView { Width = 40, Content = new Panel { Height = 80 } };
        var popup = new Popup { Content = view };
        windows.SetBackgroundWindow(new Window(new Canvas { Children = { owner } }) { FillSurface = true });
        popup.Show(owner);

        windows.PrepareFrame();
        view.ScrollTo(0, 20);

        Assert.True(view.Offset.Y > 0);
    }

    [Fact]
    public void PopupCommandsInWrappedRowsRemainClickable()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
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
        windows.SetBackgroundWindow(new Window(new Canvas { Children = { owner } }) { FillSurface = true });
        popup.Show(owner);
        windows.PrepareFrame();

        windows.ProcessPointerPressed(new Point(55, 65), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(55, 65), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, activations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PopupStaysAboveAnOverlappingWindowShownAfterItOpens(bool topMost)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new WindowLayoutProbe { DrawAction = DrawRectangle };
        var overlay = new WindowLayoutProbe
        {
            Width = 20,
            Height = 20,
            DrawAction = context => context.FillRectangle(new Rect(0, 0, 10, 10), Color.Black)
        };
        var popup = new Popup { Content = overlay };
        var toolContent = new WindowLayoutProbe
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
        var background = new Window(owner) { FillSurface = true };
        windows.SetBackgroundWindow(background);
        popup.Show(background);
        tool.Show();
        tool.TopMost = !topMost;
        tool.TopMost = topMost;
        windows.PrepareFrame();

        var commands = new DrawCommandList();
        windows.AppendDrawCommands(commands);

        Assert.Collection(commands.OfType<FillRectangleCommand>(),
            page => Assert.Equal(Color.White, page.Color),
            toolFill => Assert.Equal(Color.Red, toolFill.Color),
            popupFill => Assert.Equal(Color.Black, popupFill.Color));

        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["popup press", "popup release"], pointerEvents);
    }

    [Fact]
    public void RemovingPopupOwnerDuringHoverClosesPopupAndLeavesThePageDrawable()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Button { Height = 20, VerticalAlignment = VerticalAlignment.Top };
        var focusTarget = new WindowLayoutProbe { Focusable = true };
        var pageDraws = 0;
        focusTarget.DrawAction = _ => pageDraws++;
        var page = new Panel();
        page.Children.Add(focusTarget);
        page.Children.Add(owner);
        windows.SetBackgroundWindow(new Window(page) { FillSurface = true });
        Assert.True(focusTarget.Focus());
        focusTarget.GotFocus += (_, _) => focusTarget.Width = 30;
        var option = new Button { Width = 25, Height = 25 };
        option.PointerEntered += (_, _) => page.Children.Remove(owner);
        var popup = new Popup { Content = option };
        windows.OpenPopup(popup, owner);
        windows.SynchronizePointerPosition(new Point(5, 25));

        windows.PrepareFrame();
        windows.AppendDrawCommands(new DrawCommandList());

        Assert.False(popup.IsOpen);
        Assert.True(focusTarget.IsFocused);
        Assert.Equal(1, pageDraws);
    }

    [Fact]
    public void OpeningPopupDuringPressStateChangeDoesNotRefocusThePage()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Button();
        var page = new Window(owner) { FillSurface = true };
        windows.SetBackgroundWindow(page);
        windows.PrepareFrame();
        var option = new Button();
        var popup = new Popup { Content = option };
        using var subscription = owner.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (args.NewValue)
            {
                windows.OpenPopup(popup, owner);
                Assert.True(option.Focus());
            }
        });

        windows.ProcessPointerPressed(new Point(10, 10), MouseButton.Left, KeyModifiers.None);

        Assert.True(option.IsFocused);
        Assert.Null(page.FocusedElement);
        Assert.False(owner.IsPressed);
    }

    [Fact]
    public void PopupFocusRequestRechecksItsTargetAfterTheOwnerLosesFocus()
    {
        var owner = new Button();
        var window = new Window(owner);
        window.Show();
        Assert.True(owner.Focus());
        var option = new Button();
        var popup = new Popup { Content = option };
        owner.LostFocus += (_, _) => popup.Content = new Panel();

        popup.Show(owner);
        Assert.True(owner.IsFocused);
        Assert.False(option.Focus());

        Assert.True(popup.IsOpen);
        Assert.Null(option.Window);
        Assert.Same(window, UIToolkit.WindowManager.FocusedWindow);
        Assert.True(owner.IsFocused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingContentClosesThePopupOnlyWhenItsOwnerElementIsRemoved(bool hasOwnerElement)
    {
        var owner = new Button();
        var window = new Window(owner);
        window.Show();
        var popup = new Popup { Content = new Button(), UseWindowBounds = true };
        if (hasOwnerElement)
            popup.Show(owner);
        else
            popup.Show(window);
        var replacement = new Button();
        window.Content = replacement;

        Assert.Equal(!hasOwnerElement, popup.IsOpen);
        Assert.Null(owner.Window);
        Assert.Same(window, replacement.Window);
        Assert.Same(window, UIToolkit.WindowManager.FocusedWindow);
        Assert.True(window.IsOpen);
    }

    [Fact]
    public void PopupReflowsAgainstTheSurfaceWhenItsScaleChanges()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        var popup = new Popup { Content = new Panel { Width = 20, Height = 20 }, OffsetX = 40, OffsetY = 40 };
        surface.Resize(new Size(100, 100));
        var owner = new Window { FillSurface = true, UseLayoutRounding = false };
        owner.Show();
        popup.Show(owner);
        windows.PrepareFrame();
        Assert.Equal(new Rect(40, 40, 20, 20), popup.Bounds);

        surface.Scale = 2;
        windows.PrepareFrame();
        Assert.Same(surface, popup.Surface);
        Assert.Equal(new Rect(0, 0, 50, 50), surface.Bounds);
        Assert.Equal(new Rect(30, 30, 20, 20), popup.Bounds);
        Assert.False(popup.UseLayoutRounding);
        popup.Close();
        Assert.True(popup.UseLayoutRounding);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingFocusedPopupRestoresOwnerFocusBeforeTheNextExplicitRequest(bool removeOriginalFocus)
    {
        var windows = UIToolkit.WindowManager;
        var button = new Button();
        var anchor = new Button();
        var root = new Panel();
        root.Children.Add(button);
        root.Children.Add(anchor);
        var page = new Window(root);
        page.Show();
        Assert.True(button.Focus());
        var firstOption = new Button();
        var first = new Popup { Content = firstOption };
        var nextOption = new Button();
        var next = new Popup { Content = nextOption };
        var focusRestorations = 0;
        button.GotFocus += (_, _) => focusRestorations++;

        windows.OpenPopup(first, anchor);
        Assert.True(firstOption.Focus());
        Assert.Same(firstOption, first.FocusedElement);
        Assert.Null(page.FocusedElement);

        windows.OpenPopup(next, anchor);
        Assert.False(first.IsOpen);
        Assert.True(button.IsFocused);
        Assert.True(nextOption.Focus());
        Assert.Same(nextOption, next.FocusedElement);
        Assert.Equal(1, focusRestorations);

        if (removeOriginalFocus)
            root.Children.Remove(button);

        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.False(next.IsOpen);
        Assert.Same(removeOriginalFocus ? null : button, page.FocusedElement);
        Assert.Equal(removeOriginalFocus ? 1 : 2, focusRestorations);
        Assert.False(anchor.IsFocused);
    }

    [Fact]
    public void NestedPopupReplacementKeepsAncestorsAndEscapeRestoresFocusOneLevelAtATime()
    {
        var windows = UIToolkit.WindowManager;
        var trigger = new Button();
        var window = new Window(trigger);
        window.Show();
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
        Assert.Same(window, root.Owner);
        Assert.Same(child, leaf.Owner);
        Assert.Same(root, child.Owner);
        Assert.Same(window.Surface, leaf.Surface);
        Assert.Throws<InvalidOperationException>(() => new Window().Show(root));
        Assert.Throws<InvalidOperationException>(() => { _ = new Window().ShowModal(root); });
        Assert.Same(leaf, windows.FocusedWindow);

        var replacement = new Popup { Content = new Button() };
        windows.OpenPopup(replacement, item);
        Assert.True(replacement.Content!.Focus());
        Assert.False(leaf.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(replacement, Assert.Single(root.OwnedWindows));
        Assert.True(replacement.Content!.IsFocused);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(replacement.IsOpen);
        Assert.True(item.IsFocused);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(root.IsOpen);
        Assert.True(trigger.IsFocused);
    }

    [Fact]
    public void PopupKeepsRightAlignmentAndUpdatesTheFlippedOffsetFromABinding()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(160, 100));
        var anchor = new Button { Width = 40, Height = 20, FontSize = 4 };
        Canvas.SetLeft(anchor, 100);
        Canvas.SetTop(anchor, 75);
        windows.SetBackgroundWindow(new Window(new Canvas { Children = { anchor } }) { FillSurface = true });
        var popup = new Popup
        {
            Content = new Panel { Width = 70, Height = 30 },
            TargetLocation = AnchorLocation.BottomRight,
            PopupLocation = AnchorLocation.TopRight
        };
        popup.Bind(Popup.OffsetYProperty, anchor, UIElement.FontSizeProperty);
        popup.Show(anchor);

        windows.PrepareFrame();

        Assert.Equal(new Rect(70, 41, 70, 30), popup.Bounds);
        anchor.FontSize = 8;
        windows.PrepareFrame();
        Assert.Equal(new Rect(70, 37, 70, 30), popup.Bounds);
    }

    [Theory]
    [InlineData(10, 50)]
    [InlineData(110, 80)]
    public void SubmenuFlipsAtTheEdgeAndParentReceivesTheFirstClick(int x, int expectedX)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(160, 100));
        var trigger = new Button();
        var background = new Window(trigger) { FillSurface = true };
        windows.SetBackgroundWindow(background);
        var parentItem = new Panel { Width = 40, Height = 30 };
        var parent = new Popup { Content = parentItem, UseWindowBounds = true, OffsetX = x, OffsetY = 10 };
        var child = new Popup
        {
            Content = new Panel { Width = 30, Height = 20 }, TargetLocation = AnchorLocation.TopRight
        };
        parent.Show(trigger);
        child.Show(parentItem);
        var tool = new Window(new Panel()) { Width = 160, Height = 100 };
        tool.Show();
        windows.PrepareFrame();
        Assert.Equal(new Rect(expectedX, 10, 30, 20), child.Bounds);
        var childClicks = 0;
        child.Content!.PointerClicked += (_, _) => childClicks++;
        var childPoint = new Point(expectedX + 5, 15);
        windows.ProcessPointerPressed(childPoint, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(childPoint, MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, childClicks);
        Assert.Same(background, windows.FocusedWindow);

        var clicks = 0;
        var next = new Popup { Content = new Button(), TargetLocation = AnchorLocation.TopRight };
        parentItem.PointerClicked += (_, _) =>
        {
            Assert.False(child.IsOpen);
            clicks++;
            next.Show(parentItem);
        };
        var point = new Point(x + 5, 15);
        Assert.True(windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None));
        windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, clicks);
        Assert.Same(background, windows.FocusedWindow);
        Assert.Same(parent, next.Owner);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OutsideClickPassesThroughWhenNeitherPopupClosesAutomatically(bool rootAutoClose, bool childAutoClose)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(160, 100));
        var trigger = new Button { Width = 40, Height = 30 };
        var outsideButton = new Button { Width = 40, Height = 30 };
        Canvas.SetLeft(outsideButton, 100);
        Canvas.SetTop(outsideButton, 60);
        var page = new Canvas { Children = { trigger, outsideButton } };
        windows.SetBackgroundWindow(new Window(page) { FillSurface = true });
        Assert.True(trigger.Focus());
        var item = new Panel { Width = 40, Height = 30 };
        var root = new Popup { Content = item, UseWindowBounds = true, AutoClose = rootAutoClose };
        var child = new Popup { AutoClose = childAutoClose, Content = new Panel { Width = 20, Height = 20 } };
        root.Show(trigger);
        windows.OpenPopup(child, item);
        windows.PrepareFrame();
        var wheelEvents = 0;
        var clicks = 0;
        outsideButton.PointerWheel += (_, _) => wheelEvents++;
        outsideButton.Click += (_, _) => clicks++;
        var outside = new Point(125, 80);
        Assert.True(windows.ProcessPointerWheel(outside, 0, 1, KeyModifiers.None));
        Assert.Equal(0, wheelEvents);
        windows.ProcessPointerPressed(outside, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(outside, MouseButton.Left, KeyModifiers.None);
        var passesThrough = !rootAutoClose && !childAutoClose;
        Assert.Equal(!rootAutoClose, root.IsOpen);
        Assert.Equal(passesThrough, child.IsOpen);
        Assert.Equal(passesThrough ? 1 : 0, clicks);
        Assert.Equal(passesThrough, outsideButton.IsFocused);
        Assert.Equal(!passesThrough, trigger.IsFocused);
        if (passesThrough)
        {
            Assert.False(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
            Assert.True(child.IsOpen);
            windows.ProcessFocusChanged(false);
            Assert.False(root.IsOpen);
            Assert.False(child.IsOpen);
        }
    }

    [Fact]
    public void ClosingAnUnavailablePopupDoesNotSwallowInputInTheFocusedWindow()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface();
        var anchor = new Button();
        var editor = new Button();
        var page = new Panel { Children = { anchor, editor } };
        windows.SetBackgroundWindow(new Window(page) { FillSurface = true });
        Assert.True(editor.Focus());
        var popup = new Popup();
        popup.Show(anchor);
        anchor.IsEnabled = false;
        Assert.True(popup.IsOpen);
        var keys = new List<Key>();
        editor.KeyDown += (_, args) => keys.Add(args.Key);

        Assert.False(windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));

        Assert.False(popup.IsOpen);
        Assert.True(editor.IsFocused);
        Assert.Equal(Key.A, Assert.Single(keys));
    }

    [Fact]
    public void InvalidatingAnAncestorAnchorClosesItsWholePopupBranch()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(160, 100));
        var trigger = new Button();
        var window = new Window(trigger) { FillSurface = true };
        window.Show();
        var item = new Button();
        var root = new Popup { Content = item };
        var child = new Popup { Content = new Button() };
        var leaf = new Popup { Content = new Button() };
        windows.OpenPopup(root, trigger);
        root.Focus();
        windows.OpenPopup(child, item);
        windows.OpenPopup(leaf, child.Content!);
        item.IsEnabled = false;
        windows.PrepareFrame();
        Assert.False(leaf.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(root, windows.FocusedWindow);
        item.IsEnabled = true;
        windows.OpenPopup(child, item);
        window.Content = new Button();
        Assert.False(root.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Same(window, windows.FocusedWindow);
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("hide")]
    [InlineData("modal")]
    [InlineData("focus-loss")]
    public void DismissingNestedPopupsNeverLeavesAnOrphanedRoot(string operation)
    {
        var windows = UIToolkit.WindowManager;
        var trigger = new Button();
        var owner = new Window(trigger);
        owner.Show();
        var root = new Popup { Content = new Button() };
        var child = new Popup { Content = new Button() };
        windows.OpenPopup(root, trigger);
        windows.OpenPopup(child, root.Content!);
        switch (operation)
        {
            case "replace":
                var next = new Popup();
                windows.OpenPopup(next, trigger);
                Assert.Same(owner, windows.FocusedWindow);
                break;
            case "hide":
                owner.Hide();
                owner.Show();
                Assert.Same(owner, windows.FocusedWindow);
                break;
            case "modal":
                var dialog = new Window();
                _ = dialog.ShowModal(owner);
                Assert.Same(dialog, windows.FocusedWindow);
                break;
            case "focus-loss":
                windows.ProcessFocusChanged(false);
                windows.ProcessFocusChanged(true);
                Assert.Same(owner, windows.FocusedWindow);
                break;
        }

        Assert.False(root.IsOpen);
        Assert.False(child.IsOpen);
        Assert.Null(child.Owner);
        Assert.Empty(root.OwnedWindows);
    }

    [Fact]
    public void ClosingThePopupParentRestoresFocusToTheNextWindow()
    {
        var editor = new Button();
        var fallback = new Window(editor);
        var anchor = new Button();
        var parent = new Window(anchor);
        var popup = new Popup { Content = new Button() };
        fallback.Show();
        Assert.True(editor.Focus());
        parent.Show();
        popup.Show(anchor);

        parent.Close();

        Assert.False(parent.IsOpen);
        Assert.False(popup.IsOpen);
        Assert.Same(fallback, UIToolkit.WindowManager.FocusedWindow);
        Assert.True(editor.IsFocused);
    }

    [Fact]
    public void PopupFromRegularWindowReceivesClicksBeyondItsParentWindow()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(120, 100));
        var trigger = new Button();
        var parent = new Window(trigger) { X = 30, Y = 40, Width = 40, Height = 30 };
        var option = new Button { Width = 30, Height = 20 };
        var popup = new Popup { Content = option, UseWindowBounds = true, OffsetX = 5, OffsetY = 30 };
        parent.Show();
        windows.PrepareFrame();
        Assert.True(trigger.Focus());
        var selections = 0;
        option.Click += (_, _) =>
        {
            selections++;
            popup.Close();
        };
        popup.Show(trigger);
        windows.PrepareFrame();
        Assert.True(trigger.IsFocused);

        windows.ProcessPointerPressed(new Point(45, 80), MouseButton.Left, KeyModifiers.None);
        Assert.True(popup.IsOpen);
        Assert.True(option.IsFocused);
        windows.ProcessPointerReleased(new Point(45, 80), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(1, selections);
        Assert.False(popup.IsOpen);
        Assert.Same(parent, windows.FocusedWindow);
        Assert.True(trigger.IsFocused);
    }

    private static void DrawRectangle(DrawingContext context) =>
        context.FillRectangle(new Rect(0, 0, 10, 10), Color.White);
}
