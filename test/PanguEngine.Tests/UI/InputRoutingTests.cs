using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Input;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class InputRoutingTests
{
    [Fact]
    public void InputEventArgsExposeSourceHandledAndRelativePositions()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 10, 20, 30, 40);
        PointerEventArgs? childArgs = null;
        PointerEventArgs? rootArgs = null;
        leaf.PointerMoved += (_, eventArgs) => childArgs = eventArgs;
        root.PointerMoved += (_, eventArgs) => rootArgs = eventArgs;

        window.ProcessPointerMoved(new Point(15, 27));

        Assert.NotNull(childArgs);
        Assert.Same(childArgs, rootArgs);
        Assert.Same(leaf, childArgs.Source);
        Assert.False(childArgs.Handled);
        Assert.Equal(new Point(15, 27), childArgs.WindowPosition);
        Assert.Equal(new Point(5, 7), childArgs.GetPosition(leaf));
        Assert.Equal(new Point(15, 27), childArgs.GetPosition(root));
        Assert.Throws<ArgumentNullException>(() => childArgs.GetPosition(null!));
        Assert.Throws<ArgumentException>(() => childArgs.GetPosition(new TestNode()));
    }

    [Fact]
    public void GetPositionForOffPathNodeUsesEventScenePointAndCurrentTree()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var sibling = Place(root, new TestNode(), 30, 0, 20, 20);
        Point? actual = null;
        PointerEventArgs? captured = null;
        leaf.PointerMoved += (_, eventArgs) =>
        {
            root.Arrange(new Rect(10, 0, 100, 100));
            actual = eventArgs.GetPosition(sibling);
            captured = eventArgs;
        };

        window.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(new Point(-35, 5), actual);
#if DEBUG
        var threadError = RunOnBackgroundThread(() =>
            Record.Exception(() => captured!.GetPosition(sibling)));
        Assert.IsType<InvalidOperationException>(threadError);
#endif
    }

    [Fact]
    public void GetPositionForOffPathNodeRejectsNonFiniteAccumulation()
    {
        var root = new Canvas();
        var sibling = new TestNode();
        root.Children.Add(sibling);
        var window = new Window(root);
        window.Show();
        root.Measure(new Size(1, 1));
        root.Arrange(new Rect(-double.MaxValue, 0, 1, 1));
        sibling.Measure(new Size(1, 1));
        sibling.Arrange(new Rect(0, 0, 1, 1));
        var eventArgs = new PointerEventArgs(
            root,
            new Point(double.MaxValue, 0),
            [new HitPathEntry(root, Point.Zero)]);

        Assert.Throws<ArgumentOutOfRangeException>(() => eventArgs.GetPosition(sibling));
        window.Close();
    }

    [Fact]
    public void InputWithoutWindowsIsIgnoredOnOwnerThreadAndRejectsWrongThread()
    {
        var windows = UIToolkit.WindowManager;
        Assert.False(windows.ProcessPointerMoved(Point.Zero));
        Assert.False(windows.ProcessPointerPressed(Point.Zero, MouseButton.Left, KeyModifiers.None));
        Assert.False(windows.ProcessPointerReleased(Point.Zero, MouseButton.Left, KeyModifiers.None));
        Assert.False(windows.ProcessPointerWheel(Point.Zero, 0, 1, KeyModifiers.None));
        Assert.False(windows.ProcessKeyDown(Key.A, KeyModifiers.Shift, false));
        Assert.False(windows.ProcessKeyUp(Key.A, KeyModifiers.Shift, false));
        windows.ProcessTextInput("text");

#if DEBUG
        var threadError = RunOnBackgroundThread(() =>
            Record.Exception(() => windows.ProcessPointerMoved(Point.Zero)));
        Assert.IsType<InvalidOperationException>(threadError);
#endif
    }

    [Fact]
    public void PointerMoveDiffsHoverThenBubblesMovedFromLeaf()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        root.PointerEntered += (_, _) => events.Add("root-enter");
        root.PointerMoved += (_, _) => events.Add("root-move");
        first.PointerEntered += (_, _) => events.Add("first-enter");
        first.PointerExited += (_, _) => events.Add("first-exit");
        first.PointerMoved += (_, _) => events.Add("first-move");
        second.PointerEntered += (_, _) => events.Add("second-enter");
        second.PointerMoved += (_, _) => events.Add("second-move");

        window.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(
            ["root-enter", "first-enter", "first-move", "root-move"],
            events);
        events.Clear();

        window.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(
            ["first-exit", "second-enter", "second-move", "root-move"],
            events);
    }

    [Fact]
    public void LeftPressedTargetReceivesMovedWhileHoverTracksActualLeaf()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        PointerEventArgs? moved = null;
        first.PointerMoved += (_, args) =>
        {
            moved = args;
            events.Add("first-move");
        };
        first.PointerExited += (_, _) => events.Add("first-exit");
        second.PointerEntered += (_, _) => events.Add("second-enter");
        second.PointerMoved += (_, _) => events.Add("second-move");

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();
        window.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(["first-exit", "second-enter", "first-move"], events);
        var movedArgs = Assert.IsType<PointerEventArgs>(moved);
        Assert.Same(first, movedArgs.Source);
        Assert.Equal(new Point(35, 5), movedArgs.WindowPosition);

        window.ProcessPointerReleased(new Point(35, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();
        window.ProcessPointerMoved(new Point(36, 5));

        Assert.Equal(["second-move"], events);
    }

    [Fact]
    public void RemovingPressedTargetReturnsMovedRoutingToHover()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var firstMoves = 0;
        var secondMoves = 0;
        first.PointerMoved += (_, _) => firstMoves++;
        second.PointerMoved += (_, _) => secondMoves++;
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.True(root.Children.Remove(first));
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(0, firstMoves);
        Assert.Equal(1, secondMoves);
    }

    [Fact]
    public void HandledStopsOnlyTheCurrentBubbleRoute()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerMoved += (_, eventArgs) =>
        {
            events.Add("leaf-move");
            eventArgs.Handled = true;
        };
        root.PointerMoved += (_, _) => events.Add("root-move");
        leaf.PointerWheel += (_, _) => events.Add("leaf-wheel");
        root.PointerWheel += (_, _) => events.Add("root-wheel");

        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerWheel(new Point(5, 5), 1, -2, KeyModifiers.None);

        Assert.Equal(["leaf-move", "leaf-wheel", "root-wheel"], events);
    }

    [Fact]
    public void WheelBubblesFromCurrentHitWithoutChangingFocusOrPressPairing()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var wheels = new List<(UIElement Source, double X, double Y)>();
        leaf.PointerWheel += (_, eventArgs) =>
            wheels.Add((eventArgs.Source, eventArgs.DeltaX, eventArgs.DeltaY));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        window.ProcessPointerWheel(new Point(5, 5), 2.5, -3.5, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(leaf, window.FocusedElement);
        Assert.Equal([(leaf, 2.5, -3.5)], wheels);
    }

    [Fact]
    public void PressFocusesNearestEligibleAncestorButRoutesToDeepestLeaf()
    {
        var (window, root) = OpenWindow();
        var container = Place(root, new Canvas { Focusable = true }, 10, 10, 40, 40);
        var leaf = Place(container, new TestNode(), 5, 5, 10, 10);
        var events = new List<string>();
        leaf.PointerPressed += (_, _) => events.Add("leaf");
        container.PointerPressed += (_, _) => events.Add("container");
        root.PointerPressed += (_, _) => events.Add("root");

        window.ProcessPointerPressed(new Point(16, 16), MouseButton.Left, KeyModifiers.None);

        Assert.Same(container, window.FocusedElement);
        Assert.Equal(["leaf", "container", "root"], events);
    }

    [Fact]
    public void PressWithoutEligibleCandidateClearsFocusBeforePressed()
    {
        var (window, root) = OpenWindow();
        var focused = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var target = Place(root, new TestNode(), 30, 0, 20, 20);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        UIElement? focusDuringPressed = focused;
        target.PointerPressed += (_, _) => focusDuringPressed = window.FocusedElement;

        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Null(focusDuringPressed);
        Assert.Null(window.FocusedElement);
    }

    [Fact]
    public void ButtonEventsUsePressAndReleaseModifierSnapshots()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        KeyModifiers? pressed = null;
        KeyModifiers? released = null;
        KeyModifiers? clicked = null;
        leaf.PointerPressed += (_, eventArgs) => pressed = eventArgs.Modifiers;
        leaf.PointerReleased += (_, eventArgs) => released = eventArgs.Modifiers;
        leaf.PointerClicked += (_, eventArgs) => clicked = eventArgs.Modifiers;

        window.ProcessPointerPressed(
            new Point(5, 5),
            MouseButton.Left,
            KeyModifiers.Control);
        window.ProcessPointerReleased(
            new Point(5, 5),
            MouseButton.Left,
            KeyModifiers.Shift | KeyModifiers.Alt);

        Assert.Equal(KeyModifiers.Control, pressed);
        Assert.Equal(KeyModifiers.Shift | KeyModifiers.Alt, released);
        Assert.Equal(KeyModifiers.Shift | KeyModifiers.Alt, clicked);
    }

    [Fact]
    public void MouseButtonsPairIndependentlyAndRepeatedPressReplacesTarget()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerReleased += (_, eventArgs) => events.Add($"first-{eventArgs.Button}");
        second.PointerReleased += (_, eventArgs) => events.Add($"second-{eventArgs.Button}");

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Button12, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(35, 5), MouseButton.Button12, KeyModifiers.None);

        Assert.Equal(["second-Left", "second-Right", "second-Button12"], events);
    }

    [Fact]
    public void ReleaseRoutesToPressTargetAndClicksOnlyWhenSameLeafIsHit()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerReleased += (_, _) => events.Add("first-release");
        first.PointerClicked += (_, _) => events.Add("first-click");
        second.PointerReleased += (_, _) => events.Add("second-release");
        second.PointerClicked += (_, _) => events.Add("second-click");

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["first-release"], events);
        events.Clear();

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["first-release", "first-click"], events);
    }

    [Fact]
    public void PointerReleasedHandledDoesNotCancelPointerClicked()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerReleased += (_, eventArgs) =>
        {
            events.Add("release");
            eventArgs.Handled = true;
        };
        root.PointerReleased += (_, _) => events.Add("root-release");
        leaf.PointerClicked += (_, _) => events.Add("click");

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["release", "click"], events);
    }

    [Fact]
    public void PointerReleasedExceptionClearsPairAndSuppressesPointerClicked()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var expected = new InvalidOperationException("release failed");
        var clicked = 0;
        EventHandler<PointerButtonEventArgs> throwingHandler = (_, _) => throw expected;
        leaf.PointerReleased += throwingHandler;
        leaf.PointerClicked += (_, _) => clicked++;
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));
        leaf.PointerReleased -= throwingHandler;
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(expected, actual);
        Assert.Equal(0, clicked);
    }

    [Theory]
    [InlineData(MouseButton.Unknown)]
    [InlineData((MouseButton)13)]
    [InlineData((MouseButton)int.MaxValue)]
    public void SceneRejectsInvalidMouseButtonsBeforeRouting(MouseButton button)
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = 0;
        leaf.PointerEntered += (_, _) => events++;
        leaf.PointerPressed += (_, _) => events++;
        leaf.PointerReleased += (_, _) => events++;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.ProcessPointerPressed(new Point(5, 5), button, KeyModifiers.None));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.ProcessPointerReleased(new Point(5, 5), button, KeyModifiers.None));
        Assert.Equal(0, events);
    }

    [Fact]
    public void SceneRejectsNonFiniteWheelDeltasBeforeRouting()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = 0;
        leaf.PointerEntered += (_, _) => events++;
        leaf.PointerWheel += (_, _) => events++;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.ProcessPointerWheel(new Point(5, 5), double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.ProcessPointerWheel(new Point(5, 5), 0, double.PositiveInfinity));
        Assert.Equal(0, events);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    public void SceneInputRejectsWrongOwnerThread()
    {
        var (window, _) = OpenWindow();

        var errors = RunOnBackgroundThread(() =>
            (Pointer: Record.Exception(() => window.ProcessPointerMoved(Point.Zero)),
                Key: Record.Exception(() => window.ProcessKeyDown(Key.A, KeyModifiers.None))));

        Assert.IsType<InvalidOperationException>(errors.Pointer);
        Assert.IsType<InvalidOperationException>(errors.Key);
    }

    [Fact]
    public void FocusLossClearsFocusHoverPressedAndPointerState()
    {
        var (window, root) = OpenWindow();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        control.LostFocus += (_, _) => events.Add("lost");
        control.PointerExited += (_, _) => events.Add("exit");
        control.PointerCanceled += (_, args) =>
        {
            Assert.False(control.IsFocused);
            Assert.False(control.IsHovered);
            Assert.False(control.IsPressed);
            Assert.Null(window.FocusedElement);
            Assert.Same(control, args.Source);
            Assert.Equal(MouseButton.Left, args.Button);
            Assert.Equal(new Point(5, 5), args.WindowPosition);
            events.Add("cancel");
        };
        control.PointerReleased += (_, _) => events.Add("release");
        control.PointerClicked += (_, _) => events.Add("click");
        control.KeyDown += (_, args) => events.Add($"down-{args.Key}");
        control.KeyUp += (_, _) => events.Add("up");
        root.KeyUp += (_, _) => events.Add("root-up");
        var windows = UIToolkit.WindowManager;
        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        Assert.True(control.IsFocused);
        Assert.True(control.IsHovered);
        Assert.True(control.IsPressed);

        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        window.PrepareFrame(new Size(100, 100));

        Assert.False(control.IsFocused);
        Assert.False(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.Null(window.FocusedElement);
        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(["down-Space", "lost", "exit", "cancel"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossCancelsEachButtonAtItsOriginalTargetAndBubblesWithLastPosition(bool closeWindow)
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 10, 10, 20, 20);
        var second = Place(root, new TestNode(), 40, 10, 20, 20);
        var events = new List<string>();
        first.PointerCanceled += (_, args) =>
        {
            Assert.Same(first, args.Source);
            Assert.Equal(new Point(70, 60), args.GetPosition(first));
            events.Add($"first-{args.Button}");
            args.Handled = args.Button == MouseButton.Left;
        };
        second.PointerCanceled += (_, args) =>
        {
            Assert.Same(second, args.Source);
            Assert.Equal(new Point(40, 60), args.GetPosition(second));
            events.Add($"second-{args.Button}");
        };
        root.PointerCanceled += (_, args) =>
        {
            Assert.Equal(new Point(80, 70), args.WindowPosition);
            Assert.Equal(KeyModifiers.None, args.Modifiers);
            events.Add($"root-{args.Button}");
        };
        var windows = UIToolkit.WindowManager;
        window.ProcessPointerPressed(new Point(15, 15), MouseButton.Left, KeyModifiers.Shift);
        window.ProcessPointerPressed(new Point(45, 15), MouseButton.Right, KeyModifiers.Shift);
        window.ProcessPointerPressed(new Point(15, 15), MouseButton.Button12, KeyModifiers.None);
        window.ProcessPointerMoved(new Point(80, 70));

        if (closeWindow)
            window.Close();
        else
            windows.ProcessFocusChanged(false);

        Assert.Equal(
            ["first-Left", "second-Right", "root-Right", "first-Button12", "root-Button12"],
            events);
    }

    [Fact]
    public void PointerCanceledClosesImmediatelyWithoutRepeatingPendingButtonNotifications()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerCanceled += (_, _) =>
        {
            events.Add("first");
            window.Close();
            Assert.False(window.IsOpen);
        };
        second.PointerCanceled += (_, _) => events.Add("second");
        root.PointerCanceled += (_, _) => events.Add("root");
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);

        UIToolkit.WindowManager.ProcessFocusChanged(false);

        Assert.False(window.IsOpen);
        Assert.Equal(["first", "root", "second", "root"], events);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PointerCanceledSkipsLaterTargetMadeUnavailableByEarlierCallback(bool removeTarget, bool closeWindow)
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerCanceled += (_, _) =>
        {
            events.Add("first");
            if (removeTarget)
                root.Children.Remove(second);
            else
                second.IsEnabled = false;
        };
        second.PointerCanceled += (_, _) => events.Add("second");
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);

        if (closeWindow)
            window.Close();
        else
            UIToolkit.WindowManager.ProcessFocusChanged(false);

        Assert.Equal(["first"], events);
        if (removeTarget)
            Assert.Null(second.Window);
        else
            Assert.False(second.IsEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossCancelsPendingButtonWithoutFocusHoverOrPressedControls(bool closeWindow)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var root = new Canvas();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var window = new Window(root) { FillSurface = true };
        window.Show();
        windows.PrepareFrame();
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        windows.ProcessPointerMoved(new Point(150, 150));
        Assert.Null(window.FocusedElement);
        Assert.False(root.IsHovered);
        Assert.False(leaf.IsHovered);
        var events = new List<string>();
        leaf.PointerCanceled += (_, args) =>
        {
            Assert.Equal(MouseButton.Right, args.Button);
            Assert.Equal(new Point(150, 150), args.WindowPosition);
            events.Add("cancel");
        };
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("exit");
        root.PointerExited += (_, _) => events.Add("root-exit");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");

        if (closeWindow)
            window.Close();
        else
            windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        Assert.Equal(["cancel"], events);
    }

    [Fact]
    public void PointerCanceledExceptionPropagatesAndClearsAllPendingButtons()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var expected = new InvalidOperationException("canceled");
        var events = new List<string>();
        EventHandler<PointerButtonEventArgs> throwingHandler = (_, args) =>
        {
            events.Add($"cancel-{args.Button}");
            throw expected;
        };
        leaf.PointerCanceled += throwingHandler;
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");
        var windows = UIToolkit.WindowManager;
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => windows.ProcessFocusChanged(false));
        leaf.PointerCanceled -= throwingHandler;
        windows.ProcessFocusChanged(true);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        Assert.Same(expected, actual);
        Assert.Equal(["cancel-Left"], events);

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["cancel-Left", "release", "click"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseStateLossFailureStopsCancellationAndClosed(bool failOnExit)
    {
        var root = new Canvas();
        var leaf = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        var window = new RecordingWindow(root) { Closed = () => events.Add("closed") };
        var expected = new InvalidOperationException("state loss failed");
        if (failOnExit)
            leaf.PointerExited += (_, _) => throw expected;
        else
            leaf.LostFocus += (_, _) => throw expected;
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(window.Close));

        Assert.Empty(events);
        Assert.Null(window.FocusedElement);
        Assert.False(leaf.IsPressed);
        window.Close();
        Assert.Equal(["closed"], events);
    }

    [Theory]
    [InlineData("hover", false)]
    [InlineData("focus", true)]
    [InlineData("hover-state", false)]
    [InlineData("pressed-state", true)]
    public void InputPreparationCloseStopsBeforePressRouting(string closeDuring, bool expectCancellation)
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();

        void RequestClose()
        {
            events.Add("request");
            window.Close();
        }

        switch (closeDuring)
        {
            case "hover":
                leaf.PointerEntered += (_, _) => RequestClose();
                break;
            case "focus":
                leaf.GotFocus += (_, _) => RequestClose();
                break;
            case "hover-state":
                _ = leaf.Subscribe(UIElement.IsHoveredProperty, (_, args) =>
                {
                    if (args.NewValue)
                        RequestClose();
                });
                break;
            case "pressed-state":
                _ = leaf.Subscribe(Control.IsPressedProperty, (_, args) =>
                {
                    if (args.NewValue)
                        RequestClose();
                });
                break;
        }

        leaf.PointerPressed += (_, _) => events.Add("leaf-press");
        root.PointerPressed += (_, _) => events.Add("root-press");
        leaf.PointerCanceled += (_, _) => events.Add("cancel");

        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        string[] expected = expectCancellation ? ["request", "cancel"] : ["request"];
        Assert.Equal(expected, events);
        Assert.False(window.IsOpen);
        Assert.Null(window.FocusedElement);
        Assert.False(leaf.IsPressed);
        Assert.False(leaf.IsHovered);
        Assert.False(leaf.IsFocused);
    }

    [Fact]
    public void FocusLossThenCloseDoesNotCancelAgain()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var buttons = new List<MouseButton>();
        leaf.PointerCanceled += (_, args) => buttons.Add(args.Button);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        UIToolkit.WindowManager.ProcessFocusChanged(false);
        UIToolkit.WindowManager.Close(window);
        window.Close();

        Assert.Equal([MouseButton.Left, MouseButton.Right], buttons);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseSkipsTargetRemovedBeforeCancellation(bool removeOnClosing)
    {
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var window = new RecordingWindow(root);
        var canceled = 0;
        leaf.PointerCanceled += (_, _) => canceled++;
        if (removeOnClosing)
            window.Closing = () => root.Children.Remove(leaf);
        else
            leaf.LostFocus += (_, _) => root.Children.Remove(leaf);
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        window.Close();

        Assert.Equal(0, canceled);
        Assert.Null(leaf.Window);
    }

    [Fact]
    public void CloseCancellationKeepsRouteSnapshotAndSkipsDetachedAncestors()
    {
        var (window, root) = OpenWindow();
        var branch = Place(root, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerCanceled += (_, _) =>
        {
            events.Add("leaf");
            root.Children.Remove(branch);
        };
        branch.PointerCanceled += (_, _) => events.Add("branch");
        root.PointerCanceled += (_, args) =>
        {
            Assert.Same(leaf, args.Source);
            events.Add("root");
        };
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        window.Close();

        Assert.Equal(["leaf", "root"], events);
    }

    [Fact]
    public void NodeUnavailabilityDoesNotRaisePointerCanceled()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestControl(), 0, 0, 20, 20);
        var canceled = 0;
        leaf.PointerCanceled += (_, _) => canceled++;
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(leaf.IsPressed);

        leaf.IsEnabled = false;
        UIToolkit.WindowManager.ProcessFocusChanged(false);
        window.Close();

        Assert.False(leaf.IsPressed);
        Assert.Equal(0, canceled);
    }

    [Fact]
    public void NormalReleaseAndFocusChangesWithoutPendingPressDoNotRaisePointerCanceled()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");

        var windows = UIToolkit.WindowManager;
        window.ProcessPointerMoved(new Point(5, 5));
        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessFocusChanged(true);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessFocusChanged(false);
        window.Close();

        Assert.Equal(["release", "click"], events);
    }

    [Fact]
    public void FocusLossStopsAtFirstNotificationFailureAfterStateCommit()
    {
        var (window, root) = OpenWindow();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var focusedError = new InvalidOperationException("focused");
        var pressedError = new InvalidOperationException("pressed");
        var hoveredError = new InvalidOperationException("hovered");
        var lostError = new InvalidOperationException("lost");
        var exitError = new InvalidOperationException("exit");
        _ = control.Subscribe(UIElement.IsFocusedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw focusedError;
        });
        _ = control.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw pressedError;
        });
        _ = control.Subscribe(UIElement.IsHoveredProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw hoveredError;
        });
        control.LostFocus += (_, _) => throw lostError;
        control.PointerExited += (_, _) => throw exitError;
        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => UIToolkit.WindowManager.ProcessFocusChanged(false));

        Assert.Same(focusedError, actual);
        Assert.False(control.IsFocused);
        Assert.True(control.IsHovered);
        Assert.True(control.IsPressed);
        Assert.Null(window.FocusedElement);
    }

    [Fact]
    public void FocusRequiresActiveVisibleFocusableNodeWithoutRequiringValidLayout()
    {
        var inactive = new TestNode { Focusable = true };
        Assert.False(inactive.Focus());

        var (window, root) = OpenWindow();
        var eligible = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var hitTestInvisible = Place(
            root,
            new TestNode { Focusable = true, IsHitTestVisible = false },
            30,
            0,
            20,
            20);
        var hidden = Place(
            root,
            new TestNode { Focusable = true, Visibility = Visibility.Hidden },
            60,
            0,
            20,
            20);

        Assert.True(eligible.Focus());
        Assert.Same(eligible, window.FocusedElement);
        Assert.True(hitTestInvisible.Focus());
        Assert.Same(hitTestInvisible, window.FocusedElement);
        Assert.False(hidden.Focus());
        Assert.Same(hitTestInvisible, window.FocusedElement);

        eligible.InvalidateArrange();
        Assert.False(eligible.IsArrangeValid);
        Assert.True(eligible.Focus());
        Assert.Same(eligible, window.FocusedElement);
        window.PrepareFrame(new Size(100, 100));
        Assert.Same(eligible, window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void AttachedNodeCanReceiveFocusAndKeyboardInputBeforeItsFirstLayout()
    {
        var (window, root) = OpenWindow();
        window.PrepareFrame(new Size(100, 100));
        var node = new TestNode { Focusable = true, Width = 20, Height = 20 };
        root.Children.Add(node);
        var gotFocus = 0;
        var keyDown = 0;
        node.GotFocus += (_, _) => gotFocus++;
        node.KeyDown += (_, _) => keyDown++;

        Assert.False(node.IsArrangeValid);
        Assert.True(node.Focus());
        Assert.True(node.IsFocused);
        Assert.Same(node, window.FocusedElement);
        Assert.Equal(1, gotFocus);

        window.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        Assert.Equal(1, keyDown);
        window.PrepareFrame(new Size(100, 100));
        Assert.Same(node, window.FocusedElement);
        Assert.Equal(1, gotFocus);
        window.Close();
    }

    [Fact]
    public void FocusAndClearFocusCommitBeforeDirectNotifications()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        var events = new List<string>();
        first.GotFocus += (_, eventArgs) =>
            events.Add($"first-got:{ReferenceEquals(window.FocusedElement, first)}:{eventArgs.OldFocus is null}");
        first.LostFocus += (_, eventArgs) =>
            events.Add(
                $"first-lost:{ReferenceEquals(window.FocusedElement, second)}:{ReferenceEquals(eventArgs.NewFocus, second)}");
        second.GotFocus += (_, eventArgs) =>
            events.Add(
                $"second-got:{ReferenceEquals(window.FocusedElement, second)}:{ReferenceEquals(eventArgs.OldFocus, first)}");
        second.LostFocus += (_, eventArgs) =>
            events.Add($"second-lost:{window.FocusedElement is null}:{eventArgs.NewFocus is null}");

        Assert.True(first.Focus());
        Assert.True(second.Focus());
        window.ClearFocus();

        Assert.Null(window.FocusedElement);
        Assert.Equal(
            [
                "first-got:True:True",
                "first-lost:True:True",
                "second-got:True:True",
                "second-lost:True:True"
            ],
            events);
    }

    [Fact]
    public void RepeatedFocusIsANoOpAndKeyEventsBubbleFromFocusedNode()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var focusCalls = 0;
        var events = new List<string>();
        leaf.GotFocus += (_, _) => focusCalls++;
        leaf.KeyDown += (_, eventArgs) => events.Add($"leaf-down:{eventArgs.Key}:{eventArgs.Modifiers}");
        root.KeyDown += (_, _) => events.Add("root-down");
        leaf.KeyUp += (_, _) => events.Add("leaf-up");
        root.KeyUp += (_, eventArgs) =>
        {
            events.Add("root-up");
            eventArgs.Handled = true;
        };

        Assert.True(leaf.Focus());
        Assert.True(leaf.Focus());
        window.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
        window.ProcessKeyUp(Key.A, KeyModifiers.Control, false);
        window.ClearFocus();
        window.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Equal(1, focusCalls);
        Assert.Equal(
            ["leaf-down:A:Control", "root-down", "leaf-up", "root-up"],
            events);
    }

    [Fact]
    public void TextInputAndKeyRepeatBubbleFromFocusedNode()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        TextInputEventArgs? leafTextArgs = null;
        TextInputEventArgs? rootTextArgs = null;
        KeyEventArgs? keyArgs = null;
        leaf.TextInput += (_, args) =>
        {
            leafTextArgs = args;
            events.Add($"leaf:{args.Text}");
        };
        root.TextInput += (_, args) =>
        {
            rootTextArgs = args;
            events.Add("root");
        };
        leaf.KeyDown += (_, args) => keyArgs = args;
        Assert.True(leaf.Focus());

        window.ProcessTextInput("A\U0001F600中");
        window.ProcessKeyDown(Key.Left, KeyModifiers.Shift, isRepeat: true);

        Assert.Equal(["leaf:A\U0001F600中", "root"], events);
        var textArgs = Assert.IsType<TextInputEventArgs>(leafTextArgs);
        Assert.Same(textArgs, rootTextArgs);
        Assert.Same(leaf, textArgs.Source);
        Assert.False(textArgs.Handled);
        Assert.Equal("A\U0001F600中", textArgs.Text);
        Assert.True(Assert.IsType<KeyEventArgs>(keyArgs).IsRepeat);
    }

    [Fact]
    public void HandledTextInputStopsAncestorAndNoFocusIsNoOp()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.TextInput += (_, args) =>
        {
            events.Add("leaf");
            args.Handled = true;
        };
        root.TextInput += (_, _) => events.Add("root");

        window.ProcessTextInput("ignored");
        Assert.Empty(events);

        Assert.True(leaf.Focus());
        window.ProcessTextInput("handled");
        window.ClearFocus();
        window.ProcessTextInput("ignored");

        Assert.Equal(["leaf"], events);
    }

    [Fact]
    public void TextInputHandlerExceptionStopsRouteAndPreservesInstance()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var expected = new InvalidOperationException("text input");
        var rootCalls = 0;
        leaf.TextInput += (_, _) => throw expected;
        root.TextInput += (_, _) => rootCalls++;
        Assert.True(leaf.Focus());

        var actual = Assert.Throws<InvalidOperationException>(() => window.ProcessTextInput("text"));

        Assert.Same(expected, actual);
        Assert.Equal(0, rootCalls);
    }

    [Fact]
    public void InvalidFocusIsClearedBeforeKeyboardRouting()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.KeyDown += (_, _) => events.Add("key");
        Assert.True(leaf.Focus());
        leaf.Focusable = false;

        window.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Null(window.FocusedElement);
        Assert.Equal(["lost"], events);
    }

    [Fact]
    public void FocusedNodeRetainsKeyboardFocusWhileLayoutIsInvalid()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.KeyDown += (_, _) => events.Add("key");
        leaf.TextInput += (_, _) => events.Add("text");
        Assert.True(leaf.Focus());
        leaf.InvalidateMeasure();

        window.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        window.ProcessTextInput("a");

        Assert.Same(leaf, window.FocusedElement);
        Assert.Equal(["key", "text"], events);
    }

    [Fact]
    public void FocusNotificationFailureStopsLaterNotifications()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        var lostError = new InvalidOperationException("lost");
        var gotError = new InvalidOperationException("got");
        var gotCalls = 0;
        Assert.True(first.Focus());
        first.LostFocus += (_, _) => throw lostError;
        second.GotFocus += (_, _) =>
        {
            gotCalls++;
            throw gotError;
        };

        var actual = Assert.Throws<InvalidOperationException>(() => second.Focus());

        Assert.Same(second, window.FocusedElement);
        Assert.Same(lostError, actual);
        Assert.Equal(0, gotCalls);
    }

    [Fact]
    public void SingleFocusNotificationErrorKeepsCommittedFocusAndOriginalException()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        var expected = new InvalidOperationException("lost");
        Assert.True(first.Focus());
        first.LostFocus += (_, _) => throw expected;

        var actual = Assert.Throws<InvalidOperationException>(() => second.Focus());

        Assert.Same(expected, actual);
        Assert.Same(second, window.FocusedElement);
    }

    [Fact]
    public void SynchronousFocusReentryFailsAndPostedFocusRunsOnNextUpdate()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        Exception? reentryError = null;
        first.GotFocus += (_, _) =>
        {
            reentryError = Record.Exception(() => { first.Focus(); });
            UIToolkit.Post(() => second.Focus());
        };

        Assert.True(first.Focus());
        Assert.Same(first, window.FocusedElement);
        Assert.IsType<InvalidOperationException>(reentryError);

        UIToolkit.UpdateFrame(TimeSpan.Zero);
        window.PrepareFrame(new Size(100, 100));

        Assert.Same(second, window.FocusedElement);
    }

    [Fact]
    public void SameSceneReparentClearsFocusPressAndHoverDuringRemoval()
    {
        var (window, root) = OpenWindow();
        var oldParent = Place(root, new Canvas(), 0, 0, 40, 40);
        var newParent = Place(root, new Canvas(), 50, 0, 40, 40);
        var leaf = Place(oldParent, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        leaf.PointerEntered += (_, _) => events.Add("leaf-enter");
        leaf.PointerClicked += (_, _) => events.Add("leaf-click");
        window.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        newParent.Children.Add(leaf);

        Assert.Null(window.FocusedElement);
        Assert.Equal(["leaf-exit"], events);

        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerReleased(new Point(55, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-exit", "leaf-enter"], events);
        Assert.Null(window.FocusedElement);
    }

    [Fact]
    public void MovingToAnotherWindowClearsThePreviousWindowInteractionState()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var oldRoot = new Canvas();
        var leaf = Place(oldRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var window = new Window(oldRoot) { FillSurface = true };
        var newWindow = new Window(newRoot) { X = 50, Width = 50, Height = 50 };
        windows.SetBackgroundWindow(window);
        newWindow.Show();
        windows.PrepareFrame();
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("exit");
        leaf.PointerReleased += (_, _) => events.Add("release");
        windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        newRoot.Children.Add(leaf);

        Assert.Equal(["lost", "exit"], events);
        Assert.Null(window.FocusedElement);
        Assert.Same(newWindow, leaf.Window);

        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
        windows.PrepareFrame();
    }

    [Fact]
    public void SubtreeRemovalClearsFocusPressAndExitsOldHoverPathAfterCommit()
    {
        var (window, root) = OpenWindow();
        var branch = Place(root, new Canvas(), 10, 10, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        Point? exitPosition = null;
        Exception? conversionError = null;
        leaf.LostFocus += (_, _) =>
            events.Add($"lost:{leaf.Parent is not null}:{leaf.Window is null}");
        leaf.PointerExited += (_, eventArgs) =>
        {
            events.Add($"leaf-exit:{leaf.Window is null}");
            exitPosition = eventArgs.GetPosition(leaf);
            conversionError = Record.Exception(() =>
                leaf.WindowToLocal(eventArgs.WindowPosition));
        };
        branch.PointerExited += (_, _) =>
            events.Add($"branch-exit:{branch.Window is null}");
        leaf.PointerReleased += (_, _) => events.Add("release");
        window.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());
        window.ProcessPointerPressed(new Point(15, 15), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        Assert.True(root.Children.Remove(branch));

        Assert.Null(window.FocusedElement);
        Assert.Equal(
            ["lost:True:True", "leaf-exit:True", "branch-exit:True"],
            events);
        Assert.Equal(new Point(5, 5), exitPosition);
        Assert.IsType<InvalidOperationException>(conversionError);
        window.ProcessPointerReleased(new Point(15, 15), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
    }

    [Fact]
    public void CleanupFailureStopsLaterNotificationsAndLeavesCommittedState()
    {
        var (window, root) = OpenWindow();
        var branch = Place(root, new Canvas(), 10, 10, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var lostError = new InvalidOperationException("lost");
        var exitError = new InvalidOperationException("exit");
        var notifications = new List<string>();
        leaf.LostFocus += (_, _) =>
        {
            notifications.Add("lost");
            throw lostError;
        };
        leaf.PointerExited += (_, _) =>
        {
            notifications.Add("exit");
            throw exitError;
        };
        branch.PointerExited += (_, _) => notifications.Add("branch-exit");
        window.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());
        notifications.Clear();

        var actual = Assert.Throws<InvalidOperationException>(() => { root.Children.Remove(branch); });

        Assert.Same(lostError, actual);
        Assert.Equal(["lost"], notifications);
        Assert.DoesNotContain(branch, root.Children);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Null(window.FocusedElement);
    }

    [Fact]
    public void ClearAndReplaceMergeRemovedSubtreesIntoOneSceneCleanup()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var replacement = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(replacement, 60);
        Canvas.SetTop(replacement, 0);
        var events = new List<string>();
        first.PointerExited += (_, _) => events.Add("first-exit");
        second.PointerExited += (_, _) => events.Add("second-exit");
        window.ProcessPointerMoved(new Point(5, 5));

        root.Children[0] = replacement;
        root.Children.Clear();

        Assert.Equal(["first-exit"], events);
        Assert.DoesNotContain(first, root.Children);
        Assert.DoesNotContain(second, root.Children);
        Assert.Null(first.Window);
        Assert.Null(second.Window);
    }

    [Fact]
    public void UpdateRefreshesHoverAfterLayoutOrInputPropertyChanges()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerEntered += (_, _) => events.Add("enter");
        leaf.PointerExited += (_, _) => events.Add("exit");
        window.ProcessPointerMoved(new Point(5, 5));
        events.Clear();

        leaf.IsHitTestVisible = false;
        window.PrepareFrame(new Size(100, 100));
        leaf.IsHitTestVisible = true;
        window.PrepareFrame(new Size(100, 100));
        Canvas.SetLeft(leaf, 30);
        window.PrepareFrame(new Size(100, 100));

        Assert.Equal(["exit", "enter", "exit"], events);
    }

    [Fact]
    public void ScaleChangeInHandlerKeepsCurrentEventAndInvalidatesNewHitTests()
    {
        var root = new Canvas();
        var leaf = new TestNode { Width = 10, Height = 10 };
        Canvas.SetLeft(leaf, 10);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var window = new Window(root);
        window.Show();
        window.Scale = 2;
        PointerEventArgs? moved = null;
        PointerWheelEventArgs? wheel = null;
        leaf.PointerMoved += (_, eventArgs) =>
        {
            moved = eventArgs;
            window.Scale = 4;
        };
        leaf.PointerWheel += (_, eventArgs) => wheel = eventArgs;
        window.PrepareFrame(new Size(100, 80));

        window.ProcessPointerMoved(new Point(24, 8));

        Assert.NotNull(moved);
        Assert.Equal(new Point(12, 4), moved.WindowPosition);
        Assert.Equal(new Point(2, 4), moved.GetPosition(leaf));
        Assert.Equal(4, window.Scale);
        Assert.Null(window.HitTest(new Point(12, 4)));
        Assert.False(root.IsArrangeValid);
        Assert.False(leaf.IsArrangeValid);

        window.PrepareFrame(new Size(100, 80));
        window.ProcessPointerWheel(new Point(48, 16), 3, -5, KeyModifiers.None);

        Assert.NotNull(wheel);
        Assert.Equal(new Point(12, 4), wheel.WindowPosition);
        Assert.Equal(3, wheel.DeltaX);
        Assert.Equal(-5, wheel.DeltaY);
        window.Close();
    }

    [Fact]
    public void MeasureCallbackReentrantPointerRoutingFailsAndRecoversAfterFinally()
    {
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(10, 10) };
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(100, 100));

        root.MeasureAction = () => window.ProcessPointerMoved(new Point(1, 1));

        Assert.Throws<InvalidOperationException>(() => window.PrepareFrame(new Size(200, 200)));
        root.MeasureAction = null;

        Assert.Null(Record.Exception(() =>
        {
            window.PrepareFrame(new Size(100, 100));
            window.ProcessPointerMoved(new Point(1, 1));
        }));
        window.Close();
    }

    [Fact]
    public void ArrangeCallbackReentrantPointerRoutingFailsAndRecoversAfterFinally()
    {
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(10, 10) };
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(100, 100));

        root.ArrangeAction = () => window.ProcessPointerMoved(new Point(1, 1));

        Assert.Throws<InvalidOperationException>(() => window.PrepareFrame(new Size(200, 200)));
        root.ArrangeAction = null;

        Assert.Null(Record.Exception(() =>
        {
            window.PrepareFrame(new Size(100, 100));
            window.ProcessPointerMoved(new Point(1, 1));
        }));
        window.Close();
    }

    [Fact]
    public void PendingActionInputUsesCurrentScaleAndSkipsInvalidLayout()
    {
        var root = new Canvas();
        var leaf = new TestNode { Width = 10, Height = 10 };
        Canvas.SetLeft(leaf, 15);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var window = new Window(root);
        var positions = new List<Point>();
        var leafPositions = new List<Point>();
        leaf.PointerMoved += (_, eventArgs) =>
        {
            positions.Add(eventArgs.WindowPosition);
            leafPositions.Add(eventArgs.GetPosition(leaf));
        };
        window.Show();
        window.PrepareFrame(new Size(100, 80));

        UIToolkit.Post(() =>
        {
            window.Scale = 2;
            window.ProcessPointerMoved(new Point(24, 8));
        });
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        window.PrepareFrame(new Size(100, 80));
        window.ProcessPointerMoved(new Point(40, 16));

        Assert.Equal(2, window.Scale);
        Assert.Equal([new Point(20, 8)], positions);
        Assert.Equal([new Point(5, 8)], leafPositions);
        window.Close();
    }

    [Fact]
    public void HandlerLayoutChangesKeepCurrentRouteAndWheelDelta()
    {
        var root = new Canvas();
        var leaf = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(leaf, 20);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var window = new Window(root);
        window.Show();
        window.Scale = 2;
        var events = new List<string>();
        Point? movedPosition = null;
        Point? movedLeafPosition = null;
        leaf.PointerMoved += (_, eventArgs) =>
        {
            events.Add("leaf-move");
            movedPosition = eventArgs.WindowPosition;
            movedLeafPosition = eventArgs.GetPosition(leaf);
            window.Scale = 4;
            window.UseLayoutRounding = false;
        };
        root.PointerMoved += (_, _) => events.Add("root-move");
        double? wheelX = null;
        double? wheelY = null;
        leaf.PointerWheel += (_, eventArgs) =>
        {
            events.Add("leaf-wheel");
            wheelX = eventArgs.DeltaX;
            wheelY = eventArgs.DeltaY;
            window.Scale = 5;
            window.UseLayoutRounding = true;
        };
        root.PointerWheel += (_, _) => events.Add("root-wheel");
        window.PrepareFrame(new Size(100, 100));

        window.ProcessPointerMoved(new Point(44, 8));

        Assert.Equal(["leaf-move", "root-move"], events);
        Assert.Equal(new Point(22, 4), movedPosition);
        Assert.Equal(new Point(2, 4), movedLeafPosition);
        Assert.Equal(4, window.Scale);
        Assert.False(window.UseLayoutRounding);
        Assert.False(leaf.IsArrangeValid);

        events.Clear();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerWheel(new Point(84, 8), 2.5, -1.5, KeyModifiers.None);

        Assert.Equal(["leaf-wheel", "root-wheel"], events);
        Assert.Equal(2.5, wheelX);
        Assert.Equal(-1.5, wheelY);
        Assert.Equal(5, window.Scale);
        Assert.True(window.UseLayoutRounding);
        Assert.False(leaf.IsArrangeValid);
        window.Close();
    }

    [Fact]
    public void ScaleChangeReprojectsStoredOutputPointerWhenHoverRefreshes()
    {
        var root = new Canvas();
        var leaf = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(leaf, 30);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var window = new Window(root);
        var events = new List<string>();
        Point? enteredPosition = null;
        Point? exitedPosition = null;
        Point? movedPosition = null;
        leaf.PointerEntered += (_, eventArgs) =>
        {
            events.Add("enter");
            enteredPosition = eventArgs.WindowPosition;
        };
        leaf.PointerExited += (_, eventArgs) =>
        {
            events.Add("exit");
            exitedPosition = eventArgs.WindowPosition;
        };
        leaf.PointerMoved += (_, eventArgs) => movedPosition = eventArgs.WindowPosition;
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(15, 5));

        window.Scale = 0.5;
        window.ProcessPointerMoved(new Point(15, 5));
        Assert.Empty(events);

        window.PrepareFrame(new Size(100, 100));

        Assert.Equal(["enter"], events);
        Assert.Equal(new Point(30, 10), enteredPosition);

        window.ProcessPointerMoved(new Point(16, 6));
        Assert.Equal(new Point(32, 12), movedPosition);

        window.Scale = 2;
        window.PrepareFrame(new Size(100, 100));

        Assert.Equal(["enter", "exit"], events);
        Assert.Equal(new Point(8, 3), exitedPosition);
        window.Close();
    }

    [Fact]
    public void SceneCloseAndReuseStartsWithEmptyInteractionState()
    {
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var window = new Window(root);
        var events = new List<string>();
        leaf.PointerEntered += (_, _) => events.Add("enter");
        leaf.PointerReleased += (_, _) => events.Add("release");
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        window.Close();
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(new Point(5, 5));

        Assert.Null(window.FocusedElement);
        Assert.Equal(["enter"], events);
        window.Close();
    }

    [Fact]
    public void OpeningCannotFocusAndOpenedCanFocus()
    {
        var root = new TestNode { Focusable = true };
        var window = new RecordingWindow(root);
        bool? openingResult = null;
        bool? openedResult = null;
        window.Opening = () => openingResult = root.Focus();
        window.Opened = () =>
        {
            root.Measure(new Size(20, 20));
            root.Arrange(new Rect(0, 0, 20, 20));
            openedResult = root.Focus();
        };

        window.Show();

        Assert.Equal(false, openingResult);
        Assert.Equal(true, openedResult);
        Assert.Same(root, window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void DetachCallbackCannotReopenSameSceneBeforeCleanupReturns()
    {
        var (window, root) = OpenWindow();
        var branch = Place(root, new Canvas(), 10, 10, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var notifications = new List<string>();
        Exception? reopenError = null;
        leaf.LostFocus += (_, _) =>
        {
            notifications.Add("lost");
            window.Close();
            reopenError = Record.Exception(window.Show);
        };
        leaf.PointerExited += (_, _) => notifications.Add("leaf-exit");
        branch.PointerExited += (_, _) => notifications.Add("branch-exit");
        window.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());

        Assert.True(root.Children.Remove(branch));

        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.Equal(["lost", "leaf-exit", "branch-exit"], notifications);
        Assert.False(window.IsOpen);
        window.Show();
        window.Close();
    }

    [Fact]
    public void WindowRoutesInputWithoutAClientHost()
    {
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var window = new Window(root);
        var events = new List<string>();
        leaf.PointerMoved += (_, _) => events.Add("move");
        leaf.PointerPressed += (_, _) => events.Add("press");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");
        leaf.KeyDown += (_, _) => events.Add("key-down");
        leaf.LostFocus += (_, _) => events.Add("lost-focus");
        leaf.PointerExited += (_, _) => events.Add("exit");

        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessKeyDown(Key.A, KeyModifiers.None);
        Assert.True(root.Children.Remove(leaf));
        window.Close();

        Assert.Equal(
            ["move", "press", "release", "click", "key-down", "lost-focus", "exit"],
            events);
        Assert.Null(window.FocusedElement);
        Assert.Null(leaf.Window);
        Assert.Same(window, window.Content!.Window);
    }

    [Fact]
    public void NestedPhysicalInputRoutingIsRejectedWithoutReplacingOuterRoute()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        Exception? nestedError = null;
        var rootMoves = 0;
        leaf.PointerMoved += (_, _) =>
            nestedError = Record.Exception(() => window.ProcessPointerMoved(new Point(6, 6)));
        root.PointerMoved += (_, _) => rootMoves++;

        window.ProcessPointerMoved(new Point(5, 5));

        Assert.IsType<InvalidOperationException>(nestedError);
        Assert.Equal(1, rootMoves);
    }

    [Fact]
    public void PointerCallbackCannotReopenSameSceneBeforeRoutingCompletes()
    {
        var (window, root) = OpenWindow();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        Exception? reopenError = null;
        leaf.PointerMoved += (_, _) =>
        {
            events.Add("leaf");
            window.Close();
            reopenError = Record.Exception(window.Show);
            Assert.False(window.IsOpen);
        };
        root.PointerMoved += (_, _) => events.Add("root");

        window.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["leaf", "root"], events);
        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.False(window.IsOpen);
        window.Show();
        window.Close();
    }

    [Fact]
    public void FocusCallbackCannotReopenSameSceneBeforeTransitionReturns()
    {
        var (window, root) = OpenWindow();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        Exception? reopenError = null;
        first.LostFocus += (_, _) =>
        {
            window.Close();
            reopenError = Record.Exception(window.Show);
        };
        Assert.True(first.Focus());

        window.ClearFocus();

        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.False(window.IsOpen);
        window.Show();
        window.Close();
    }

    [Fact]
    public void CloseNotifiesInteractionLossWithoutClearingSceneOwnership()
    {
        var root = new Canvas();
        var branch = Place(root, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var window = new Window(root);
        var events = new List<string>();
        leaf.LostFocus += (_, _) =>
        {
            Assert.Same(window, leaf.Window);
            events.Add("lost");
        };
        leaf.PointerExited += (_, _) =>
        {
            Assert.Same(window, leaf.Window);
            events.Add("leaf-exit");
        };
        branch.PointerExited += (_, _) =>
        {
            Assert.Same(window, branch.Window);
            events.Add("branch-exit");
        };
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        window.Close();

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Same(window, root.Window);
        Assert.Same(window, branch.Window);
        Assert.Same(window, leaf.Window);
    }

    [Fact]
    public void CloseNotificationCanReplaceRootAndStillCompletesSnapshot()
    {
        var oldRoot = new Canvas();
        var branch = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var window = new Window(oldRoot);
        var events = new List<string>();
        leaf.LostFocus += (_, _) =>
        {
            events.Add("lost");
            window.Content = newRoot;
        };
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        branch.PointerExited += (_, _) => events.Add("branch-exit");
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        window.Close();

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Null(oldRoot.Window);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Same(newRoot, window.Content);
        Assert.Same(window, newRoot.Window);
    }

    [Fact]
    public void ReplacingRootSynchronouslyCleansOutgoingInteraction()
    {
        var oldRoot = new Canvas();
        var branch = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var window = new Window(oldRoot);
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        branch.PointerExited += (_, _) => events.Add("branch-exit");
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        window.Content = newRoot;

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Null(oldRoot.Window);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Same(window, newRoot.Window);
        Assert.Same(newRoot, window.Content);
        window.Close();
    }

    [Fact]
    public void PromotingDescendantRootClearsItsInteractionState()
    {
        var oldRoot = new Canvas();
        var incoming = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        // Explicit alignment keeps the fixed-size node at the origin after promotion;
        // the default Stretch alignment would center it at (35,35).
        incoming.HorizontalAlignment = HorizontalAlignment.Left;
        incoming.VerticalAlignment = VerticalAlignment.Top;
        var leaf = Place(incoming, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var window = new Window(oldRoot);
        var events = new List<string>();
        incoming.PointerExited += (_, _) => events.Add("incoming-exit");
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        leaf.PointerClicked += (_, _) => events.Add("click");
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerMoved(new Point(5, 5));
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(leaf.Focus());

        window.Content = incoming;

        Assert.Equal(["lost", "leaf-exit", "incoming-exit"], events);
        Assert.Null(window.FocusedElement);
        Assert.False(leaf.IsFocused);
        Assert.False(leaf.IsHovered);
        Assert.False(incoming.IsHovered);
        Assert.Null(oldRoot.Window);
        Assert.Same(window, incoming.Window);
        Assert.Same(window, leaf.Window);

        window.PrepareFrame(new Size(100, 100));
        window.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(["lost", "leaf-exit", "incoming-exit"], events);
        window.Close();
    }

    [Fact]
    public void RootTransferNotificationFailureKeepsCommittedStructure()
    {
        var incoming = new TestNode { Focusable = true };
        var source = new Window(incoming);
        var target = new Window(new Canvas());
        var expected = new InvalidOperationException("lost");
        incoming.LostFocus += (_, _) => throw expected;
        source.Show();
        incoming.Measure(new Size(20, 20));
        incoming.Arrange(new Rect(0, 0, 20, 20));
        Assert.True(incoming.Focus());

        var actual = Assert.Throws<InvalidOperationException>(() => target.Content = incoming);

        Assert.Same(expected, actual);
        Assert.Null(source.Content);
        Assert.Same(incoming, target.Content);
        Assert.Same(target, incoming.Window);
        Assert.Null(source.FocusedElement);
        source.Close();
    }

    [Fact]
    public void RootTransferCommitsSourceFocusBeforeTargetNotification()
    {
        var targetRoot = new Canvas();
        var targetLeaf = Place(targetRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var sourceRoot = new Canvas();
        var sourceLeaf = Place(sourceRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var target = new Window(targetRoot);
        var source = new Window(sourceRoot);
        target.Show();
        source.Show();
        target.PrepareFrame(new Size(100, 100));
        source.PrepareFrame(new Size(100, 100));
        target.ProcessPointerMoved(new Point(5, 5));
        Assert.True(sourceLeaf.Focus());
        UIElement? sourceFocusDuringTargetNotification = source.FocusedElement;
        targetLeaf.PointerExited += (_, _) => sourceFocusDuringTargetNotification = source.FocusedElement;

        target.Content = sourceRoot;

        Assert.Null(sourceFocusDuringTargetNotification);
        Assert.Null(source.FocusedElement);
        Assert.Same(target, sourceLeaf.Window);
        target.Close();
        source.Close();
    }

    [Fact]
    public void RootTransferTargetNotificationFailureStopsSourceNotifications()
    {
        var targetRoot = new Canvas();
        var targetLeaf = Place(targetRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var sourceRoot = new Canvas();
        var sourceLeaf = Place(sourceRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var target = new Window(targetRoot);
        var source = new Window(sourceRoot);
        var targetError = new InvalidOperationException("pointer exited target");
        var sourceError = new InvalidOperationException("source lost focus");
        var sourceNotified = false;
        targetLeaf.PointerExited += (_, _) => throw targetError;
        sourceLeaf.LostFocus += (_, _) =>
        {
            sourceNotified = true;
            throw sourceError;
        };
        target.Show();
        source.Show();
        target.PrepareFrame(new Size(100, 100));
        source.PrepareFrame(new Size(100, 100));
        target.ProcessPointerMoved(new Point(5, 5));
        Assert.True(sourceLeaf.Focus());

        var actual = Assert.Throws<InvalidOperationException>(() => target.Content = sourceRoot);

        Assert.Same(targetError, actual);
        Assert.False(sourceNotified);
        Assert.True(sourceLeaf.IsFocused);
        Assert.Null(source.Content);
        Assert.Same(sourceRoot, target.Content);
        Assert.Null(targetLeaf.Window);
        Assert.Same(target, sourceLeaf.Window);
        Assert.Null(source.FocusedElement);
        target.Close();
        source.Close();

        var targetReopenError = Record.Exception(() =>
        {
            target.Show();
            target.Close();
        });
        var sourceReopenError = Record.Exception(() =>
        {
            source.Show();
            source.Close();
        });
        Assert.Null(targetReopenError);
        Assert.Null(sourceReopenError);
    }

    private static (Window Window, Canvas Root) OpenWindow()
    {
        var root = new Canvas();
        var window = new Window(root);
        window.Show();
        return (window, root);
    }

    private static T Place<T>(Canvas parent, T child, double x, double y, double width, double height)
        where T : UIElement
    {
        child.Width = width;
        child.Height = height;
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        parent.Children.Add(child);
        parent.Window?.PrepareFrame(new Size(100, 100));
        return child;
    }

    private sealed class TestNode : UIElement
    {
    }

    private sealed class TestControl : Control
    {
    }
}
