using PanguEngine.Client.UI;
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
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 10, 20, 30, 40);
        PointerEventArgs? childArgs = null;
        PointerEventArgs? rootArgs = null;
        leaf.PointerMoved += (_, eventArgs) => childArgs = eventArgs;
        root.PointerMoved += (_, eventArgs) => rootArgs = eventArgs;

        manager.Windows.ProcessPointerMoved(new Point(15, 27));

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
        var (manager, _, root) = OpenScene();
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

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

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
        var scene = new GameMenu(root);
        scene.Show();
        root.Measure(new Size(1, 1));
        root.Arrange(new Rect(-double.MaxValue, 0, 1, 1));
        sibling.Measure(new Size(1, 1));
        sibling.Arrange(new Rect(0, 0, 1, 1));
        var eventArgs = new PointerEventArgs(
            root,
            new Point(double.MaxValue, 0),
            [new HitPathEntry(root, Point.Zero)]);

        Assert.Throws<ArgumentOutOfRangeException>(() => eventArgs.GetPosition(sibling));
        scene.Close();
    }

    [Fact]
    public void InputWithoutWindowsIsIgnoredOnOwnerThreadAndRejectsWrongThread()
    {
        var ui = new UIManager();
        var windows = ui.Windows;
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
        ui.Destroy();
    }

    [Fact]
    public void PointerMoveDiffsHoverThenBubblesMovedFromLeaf()
    {
        var (manager, _, root) = OpenScene();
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

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(
            ["root-enter", "first-enter", "first-move", "root-move"],
            events);
        events.Clear();

        manager.Windows.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(
            ["first-exit", "second-enter", "second-move", "root-move"],
            events);
    }

    [Fact]
    public void LeftPressedTargetReceivesMovedWhileHoverTracksActualLeaf()
    {
        var (manager, _, root) = OpenScene();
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

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();
        manager.Windows.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(["first-exit", "second-enter", "first-move"], events);
        var movedArgs = Assert.IsType<PointerEventArgs>(moved);
        Assert.Same(first, movedArgs.Source);
        Assert.Equal(new Point(35, 5), movedArgs.WindowPosition);

        manager.Windows.ProcessPointerReleased(new Point(35, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();
        manager.Windows.ProcessPointerMoved(new Point(36, 5));

        Assert.Equal(["second-move"], events);
    }

    [Fact]
    public void RemovingPressedTargetReturnsMovedRoutingToHover()
    {
        var (manager, _, root) = OpenScene();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var firstMoves = 0;
        var secondMoves = 0;
        first.PointerMoved += (_, _) => firstMoves++;
        second.PointerMoved += (_, _) => secondMoves++;
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.True(root.Children.Remove(first));
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(35, 5));

        Assert.Equal(0, firstMoves);
        Assert.Equal(1, secondMoves);
    }

    [Fact]
    public void HandledStopsOnlyTheCurrentBubbleRoute()
    {
        var (manager, _, root) = OpenScene();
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

        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        manager.Windows.ProcessPointerWheel(new Point(5, 5), 1, -2, KeyModifiers.None);

        Assert.Equal(["leaf-move", "leaf-wheel", "root-wheel"], events);
    }

    [Fact]
    public void WheelBubblesFromCurrentHitWithoutChangingFocusOrPressPairing()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var wheels = new List<(UIElement Source, double X, double Y)>();
        leaf.PointerWheel += (_, eventArgs) =>
            wheels.Add((eventArgs.Source, eventArgs.DeltaX, eventArgs.DeltaY));
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Windows.ProcessPointerWheel(new Point(5, 5), 2.5, -3.5, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(leaf, scene.FocusedElement);
        Assert.Equal([(leaf, 2.5, -3.5)], wheels);
    }

    [Fact]
    public void PressFocusesNearestEligibleAncestorButRoutesToDeepestLeaf()
    {
        var (manager, scene, root) = OpenScene();
        var container = Place(root, new Canvas { Focusable = true }, 10, 10, 40, 40);
        var leaf = Place(container, new TestNode(), 5, 5, 10, 10);
        var events = new List<string>();
        leaf.PointerPressed += (_, _) => events.Add("leaf");
        container.PointerPressed += (_, _) => events.Add("container");
        root.PointerPressed += (_, _) => events.Add("root");

        manager.Windows.ProcessPointerPressed(new Point(16, 16), MouseButton.Left, KeyModifiers.None);

        Assert.Same(container, scene.FocusedElement);
        Assert.Equal(["leaf", "container", "root"], events);
    }

    [Fact]
    public void PressWithoutEligibleCandidateClearsFocusBeforePressed()
    {
        var (manager, scene, root) = OpenScene();
        var focused = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var target = Place(root, new TestNode(), 30, 0, 20, 20);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        UIElement? focusDuringPressed = focused;
        target.PointerPressed += (_, _) => focusDuringPressed = scene.FocusedElement;

        manager.Windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Null(focusDuringPressed);
        Assert.Null(scene.FocusedElement);
    }

    [Fact]
    public void ButtonEventsUsePressAndReleaseModifierSnapshots()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        KeyModifiers? pressed = null;
        KeyModifiers? released = null;
        KeyModifiers? clicked = null;
        leaf.PointerPressed += (_, eventArgs) => pressed = eventArgs.Modifiers;
        leaf.PointerReleased += (_, eventArgs) => released = eventArgs.Modifiers;
        leaf.PointerClicked += (_, eventArgs) => clicked = eventArgs.Modifiers;

        manager.Windows.ProcessPointerPressed(
            new Point(5, 5),
            MouseButton.Left,
            KeyModifiers.Control);
        manager.Windows.ProcessPointerReleased(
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
        var (manager, _, root) = OpenScene();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerReleased += (_, eventArgs) => events.Add($"first-{eventArgs.Button}");
        second.PointerReleased += (_, eventArgs) => events.Add($"second-{eventArgs.Button}");

        var windows = manager.Windows;
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);
        windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Button12, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(35, 5), MouseButton.Button12, KeyModifiers.None);

        Assert.Equal(["second-Left", "second-Right", "second-Button12"], events);
    }

    [Fact]
    public void ReleaseRoutesToPressTargetAndClicksOnlyWhenSameLeafIsHit()
    {
        var (manager, _, root) = OpenScene();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerReleased += (_, _) => events.Add("first-release");
        first.PointerClicked += (_, _) => events.Add("first-click");
        second.PointerReleased += (_, _) => events.Add("second-release");
        second.PointerClicked += (_, _) => events.Add("second-click");

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["first-release"], events);
        events.Clear();

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["first-release", "first-click"], events);
    }

    [Fact]
    public void PointerReleasedHandledDoesNotCancelPointerClicked()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerReleased += (_, eventArgs) =>
        {
            events.Add("release");
            eventArgs.Handled = true;
        };
        root.PointerReleased += (_, _) => events.Add("root-release");
        leaf.PointerClicked += (_, _) => events.Add("click");

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["release", "click"], events);
    }

    [Fact]
    public void PointerReleasedExceptionClearsPairAndSuppressesPointerClicked()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var expected = new InvalidOperationException("release failed");
        var clicked = 0;
        EventHandler<PointerButtonEventArgs> throwingHandler = (_, _) => throw expected;
        leaf.PointerReleased += throwingHandler;
        leaf.PointerClicked += (_, _) => clicked++;
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));
        leaf.PointerReleased -= throwingHandler;
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(expected, actual);
        Assert.Equal(0, clicked);
    }

    [Theory]
    [InlineData(MouseButton.Unknown)]
    [InlineData((MouseButton)13)]
    [InlineData((MouseButton)int.MaxValue)]
    public void SceneRejectsInvalidMouseButtonsBeforeRouting(MouseButton button)
    {
        var (_, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = 0;
        leaf.PointerEntered += (_, _) => events++;
        leaf.PointerPressed += (_, _) => events++;
        leaf.PointerReleased += (_, _) => events++;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            scene.ProcessPointerPressed(new Point(5, 5), button, KeyModifiers.None));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            scene.ProcessPointerReleased(new Point(5, 5), button, KeyModifiers.None));
        Assert.Equal(0, events);
    }

    [Fact]
    public void SceneRejectsNonFiniteWheelDeltasBeforeRouting()
    {
        var (_, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = 0;
        leaf.PointerEntered += (_, _) => events++;
        leaf.PointerWheel += (_, _) => events++;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            scene.ProcessPointerWheel(new Point(5, 5), double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            scene.ProcessPointerWheel(new Point(5, 5), 0, double.PositiveInfinity));
        Assert.Equal(0, events);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    public void SceneInputRejectsWrongOwnerThread()
    {
        var (_, scene, _) = OpenScene();

        var errors = RunOnBackgroundThread(() =>
            (Pointer: Record.Exception(() => scene.ProcessPointerMoved(Point.Zero)),
                Key: Record.Exception(() => scene.ProcessKeyDown(Key.A, KeyModifiers.None))));

        Assert.IsType<InvalidOperationException>(errors.Pointer);
        Assert.IsType<InvalidOperationException>(errors.Key);
    }

    [Fact]
    public void FocusLossClearsFocusHoverPressedAndPointerState()
    {
        var (manager, scene, root) = OpenScene();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        control.LostFocus += (_, _) => events.Add("lost");
        control.PointerExited += (_, _) => events.Add("exit");
        control.PointerCanceled += (_, args) =>
        {
            Assert.False(control.IsFocused);
            Assert.False(control.IsHovered);
            Assert.False(control.IsPressed);
            Assert.Null(scene.FocusedElement);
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
        var windows = manager.Windows;
        windows.ProcessPointerMoved(new Point(5, 5));
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        Assert.True(control.IsFocused);
        Assert.True(control.IsHovered);
        Assert.True(control.IsPressed);

        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.False(control.IsFocused);
        Assert.False(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.Null(scene.FocusedElement);
        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(["down-Space", "lost", "exit", "cancel"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossCancelsEachButtonAtItsOriginalTargetAndBubblesWithLastPosition(bool closeScene)
    {
        var (manager, _, root) = OpenScene();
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
        var windows = manager.Windows;
        windows.ProcessPointerPressed(new Point(15, 15), MouseButton.Left, KeyModifiers.Shift);
        windows.ProcessPointerPressed(new Point(45, 15), MouseButton.Right, KeyModifiers.Shift);
        windows.ProcessPointerPressed(new Point(15, 15), MouseButton.Button12, KeyModifiers.None);
        windows.ProcessPointerMoved(new Point(80, 70));

        if (closeScene)
            manager.Close();
        else
            windows.ProcessFocusChanged(false);

        Assert.Equal(
            ["first-Left", "second-Right", "root-Right", "first-Button12", "root-Button12"],
            events);
    }

    [Fact]
    public void PointerCanceledClosesImmediatelyWithoutRepeatingPendingButtonNotifications()
    {
        var (manager, scene, root) = OpenScene();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var events = new List<string>();
        first.PointerCanceled += (_, _) =>
        {
            events.Add("first");
            manager.Close();
            Assert.False(scene.IsOpen);
        };
        second.PointerCanceled += (_, _) => events.Add("second");
        root.PointerCanceled += (_, _) => events.Add("root");
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);

        manager.Windows.ProcessFocusChanged(false);

        Assert.False(scene.IsOpen);
        Assert.Equal(["first", "root", "second", "root"], events);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PointerCanceledSkipsLaterTargetMadeUnavailableByEarlierCallback(bool removeTarget, bool closeScene)
    {
        var (manager, _, root) = OpenScene();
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
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(35, 5), MouseButton.Right, KeyModifiers.None);

        if (closeScene)
            manager.Close();
        else
            manager.Windows.ProcessFocusChanged(false);

        Assert.Equal(["first"], events);
        if (removeTarget)
            Assert.Null(second.Window);
        else
            Assert.False(second.IsEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossCancelsPendingButtonWithoutFocusHoverOrPressedControls(bool closeScene)
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        windows.ProcessPointerMoved(new Point(150, 150));
        Assert.Null(scene.FocusedElement);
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

        if (closeScene)
            manager.Close();
        else
            windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        Assert.Equal(["cancel"], events);
    }

    [Fact]
    public void PointerCanceledExceptionPropagatesAndClearsAllPendingButtons()
    {
        var (manager, _, root) = OpenScene();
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
        var windows = manager.Windows;
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => windows.ProcessFocusChanged(false));
        leaf.PointerCanceled -= throwingHandler;
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        Assert.Same(expected, actual);
        Assert.Equal(["cancel-Left"], events);

        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["cancel-Left", "release", "click"], events);
    }

    [Fact]
    public void CloseCancelsAfterStateLossBeforeClosedAndRejectsReentrantInput()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        var scene = new RecordingScene(root)
        {
            Closing = () =>
            {
                Assert.True(leaf.IsPressed);
                events.Add("closing");
            },
            Closed = () => events.Add("closed")
        };
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("exit");
        root.PointerExited += (_, _) => events.Add("root-exit");
        leaf.PointerCanceled += (_, args) =>
        {
            Assert.Null(scene.FocusedElement);
            Assert.False(leaf.IsFocused);
            Assert.False(leaf.IsHovered);
            Assert.False(leaf.IsPressed);
            Assert.Same(leaf, args.Source);
            Assert.Equal(new Point(5, 5), args.WindowPosition);
            Assert.Throws<InvalidOperationException>(() =>
                scene.ProcessPointerPressed(Point.Zero, MouseButton.Left, KeyModifiers.None));
            Assert.Throws<InvalidOperationException>(scene.Close);
            manager.Close();
            events.Add("cancel");
        };
        root.PointerCanceled += (_, _) => events.Add("root-cancel");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Close();
        scene.Close();

        Assert.Equal(["closing", "lost", "exit", "root-exit", "cancel", "root-cancel", "closed"], events);
        Assert.False(scene.IsOpen);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
        Assert.DoesNotContain("click", events);
        scene.Closing = null;
        scene.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManagerReplacementAndDestructionCancelPendingPress(bool destroy)
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("changed");
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        if (destroy)
            manager.Destroy();
        else
            manager.Open(new GameMenu());

        Assert.False(scene.IsOpen);
        Assert.Equal(["cancel", "changed"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseStateLossFailureStopsCancellationAndClosed(bool failOnExit)
    {
        var root = new Canvas();
        var leaf = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        var scene = new RecordingScene(root) { Closed = () => events.Add("closed") };
        var expected = new InvalidOperationException("state loss failed");
        if (failOnExit)
            leaf.PointerExited += (_, _) => throw expected;
        else
            leaf.LostFocus += (_, _) => throw expected;
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(scene.Close));

        Assert.Empty(events);
        Assert.Null(scene.FocusedElement);
        Assert.False(leaf.IsPressed);
        scene.Close();
        Assert.Equal(["closed"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PressRouteContinuesAfterImmediateCloseAndCancellation(bool directClose)
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        var scene = new RecordingScene(root)
        {
            Closing = () => events.Add("closing"),
            Closed = () => events.Add("closed")
        };
        leaf.PointerPressed += (_, _) =>
        {
            events.Add("leaf-press");
            if (directClose)
            {
                scene.Close();
                scene.Close();
            }
            else
                manager.Close();

            Assert.False(scene.IsOpen);
            Assert.Equal(["leaf-press", "closing", "leaf-cancel", "root-cancel", "closed"], events);
        };
        root.PointerPressed += (_, _) => events.Add("root-press");
        leaf.PointerCanceled += (_, _) => events.Add("leaf-cancel");
        root.PointerCanceled += (_, _) => events.Add("root-cancel");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-press", "closing", "leaf-cancel", "root-cancel", "closed", "root-press"], events);
        Assert.False(scene.IsOpen);
    }

    [Theory]
    [InlineData("hover", false)]
    [InlineData("focus", true)]
    [InlineData("hover-state", false)]
    [InlineData("pressed-state", true)]
    public void InputPreparationCloseStopsBeforePressRouting(string closeDuring, bool expectCancellation)
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestControl { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();

        void RequestClose()
        {
            events.Add("request");
            manager.Close();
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

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        string[] expected = expectCancellation ? ["request", "cancel"] : ["request"];
        Assert.Equal(expected, events);
        Assert.False(scene.IsOpen);
        Assert.Null(scene.FocusedElement);
        Assert.False(leaf.IsPressed);
        Assert.False(leaf.IsHovered);
        Assert.False(leaf.IsFocused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeyRouteContinuesAfterImmediateClose(bool keyUp)
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();

        void RequestClose(object? sender, KeyEventArgs args)
        {
            events.Add("leaf");
            manager.Close();
        }

        leaf.KeyDown += RequestClose;
        leaf.KeyUp += RequestClose;
        root.KeyDown += (_, _) => events.Add("root");
        root.KeyUp += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");
        Assert.True(leaf.Focus());

        if (keyUp)
            manager.Windows.ProcessKeyUp(Key.A, KeyModifiers.None, false);
        else
            manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Equal(["leaf", "closed", "root"], events);
        Assert.False(scene.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingDuringWheelRoutingPreservesHandledAndRejectsFurtherWindowInput(bool handled)
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerWheel += (_, args) =>
        {
            events.Add("leaf");
            manager.Close();
            Assert.Throws<InvalidOperationException>(() => scene.ProcessPointerMoved(Point.Zero));
            args.Handled = handled;
        };
        root.PointerWheel += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");

        var result = scene.ProcessPointerWheel(new Point(5, 5), 0, 1);

        Assert.Equal(handled, result);
        string[] expected = handled ? ["leaf", "closed"] : ["leaf", "closed", "root"];
        Assert.Equal(expected, events);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void DestructionDuringInputCompletesBeforeRouteContinues()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerPressed += (_, _) =>
        {
            events.Add("leaf");
            manager.Destroy();
            Assert.False(scene.IsOpen);
        };
        root.PointerPressed += (_, _) => events.Add("root");
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("destroyed");

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf", "cancel", "destroyed", "root"], events);
        Assert.Throws<ObjectDisposedException>(manager.Close);
    }

    [Fact]
    public void InputFailureDoesNotUndoCompletedDestruction()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var expected = new InvalidOperationException("input failed");
        EventHandler<PointerEventArgs> handler = (_, _) =>
        {
            manager.Destroy();
            throw expected;
        };
        leaf.PointerMoved += handler;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.False(scene.IsOpen);
        Assert.Throws<ObjectDisposedException>(manager.Close);
    }

    [Fact]
    public void ClosingCallbackSceneChangeCompletesBeforeNextInputHandlerRequest()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        var firstReplacement = new RecordingScene { Opened = () => events.Add("first") };
        var secondReplacement = new RecordingScene { Opened = () => events.Add("second") };
        var scene = new RecordingScene(root) { Closing = () => manager.Open(secondReplacement) };
        leaf.PointerMoved += (_, _) =>
        {
            manager.Close();
            manager.Open(firstReplacement);
        };
        root.PointerMoved += (_, _) => events.Add("root");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["second", "first", "root"], events);
        Assert.Same(firstReplacement, manager.CurrentMenu);
    }

    [Fact]
    public void ReleaseRouteContinuesAfterCloseWithoutClickOrCancellation()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerReleased += (_, _) =>
        {
            events.Add("leaf-release");
            manager.Close();
        };
        root.PointerReleased += (_, _) => events.Add("root-release");
        leaf.PointerClicked += (_, _) => events.Add("leaf-click");
        root.PointerClicked += (_, _) => events.Add("root-click");
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-release", "closed", "root-release"], events);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void InputFailureDoesNotUndoCompletedCloseAndReplacement()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var replacement = new GameMenu();
        var expected = new InvalidOperationException("input failed");
        EventHandler<PointerEventArgs> handler = (_, _) =>
        {
            manager.Close();
            manager.Open(replacement);
            throw expected;
        };
        leaf.PointerMoved += handler;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.Same(replacement, manager.CurrentMenu);
        Assert.False(scene.IsOpen);
        Assert.True(replacement.IsOpen);
        manager.Close();
        Assert.False(replacement.IsOpen);
    }

    [Fact]
    public void CloseFailureInterruptsInputBeforeLaterRequestsAndBubbling()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var expected = new InvalidOperationException("close failed");
        var events = new List<string>();
        var scene = new RecordingScene(root) { Closing = () => throw expected };
        var replacement = new GameMenu();
        leaf.PointerMoved += (_, _) =>
        {
            manager.Close();
            manager.Open(replacement);
        };
        root.PointerMoved += (_, _) => events.Add("root");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.Empty(events);
        Assert.Null(manager.CurrentMenu);
        Assert.False(replacement.IsOpen);
        manager.Open(new GameMenu());
        Assert.False(replacement.IsOpen);
    }

    [Fact]
    public void FocusLossThenCloseDoesNotCancelAgain()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var buttons = new List<MouseButton>();
        leaf.PointerCanceled += (_, args) => buttons.Add(args.Button);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);

        manager.Windows.ProcessFocusChanged(false);
        manager.Close();
        scene.Close();

        Assert.Equal([MouseButton.Left, MouseButton.Right], buttons);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseSkipsTargetRemovedBeforeCancellation(bool removeOnClosing)
    {
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new RecordingScene(root);
        var canceled = 0;
        leaf.PointerCanceled += (_, _) => canceled++;
        if (removeOnClosing)
            scene.Closing = () => root.Children.Remove(leaf);
        else
            leaf.LostFocus += (_, _) => root.Children.Remove(leaf);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        scene.Close();

        Assert.Equal(0, canceled);
        Assert.Null(leaf.Window);
    }

    [Fact]
    public void CloseCancellationKeepsRouteSnapshotAndSkipsDetachedAncestors()
    {
        var (manager, _, root) = OpenScene();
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
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Close();

        Assert.Equal(["leaf", "root"], events);
    }

    [Fact]
    public void CloseCancellationFailurePropagatesAndStopsLaterCallbacksAfterClearingButtons()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestControl(), 0, 0, 20, 20);
        var events = new List<string>();
        var scene = new RecordingScene(root) { Closed = () => events.Add("closed") };
        var expected = new InvalidOperationException("cancel failed");
        leaf.PointerCanceled += (_, args) =>
        {
            Assert.False(leaf.IsPressed);
            events.Add($"cancel-{args.Button}");
            throw expected;
        };
        root.PointerCanceled += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("changed");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        events.Clear();

        var actual = Assert.Throws<InvalidOperationException>(manager.Close);

        Assert.Same(expected, actual);
        Assert.Equal(["cancel-Left"], events);
        Assert.False(scene.IsOpen);
        Assert.Null(manager.CurrentMenu);
        scene.Close();
        Assert.Equal(["cancel-Left", "closed"], events);
    }

    [Fact]
    public void NodeUnavailabilityDoesNotRaisePointerCanceled()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestControl(), 0, 0, 20, 20);
        var canceled = 0;
        leaf.PointerCanceled += (_, _) => canceled++;
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(leaf.IsPressed);

        leaf.IsEnabled = false;
        manager.Windows.ProcessFocusChanged(false);
        manager.Close();

        Assert.False(leaf.IsPressed);
        Assert.Equal(0, canceled);
    }

    [Fact]
    public void NormalReleaseAndFocusChangesWithoutPendingPressDoNotRaisePointerCanceled()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");

        var windows = manager.Windows;
        windows.ProcessPointerMoved(new Point(5, 5));
        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        windows.ProcessFocusChanged(false);
        manager.Close();

        Assert.Equal(["release", "click"], events);
    }

    [Fact]
    public void FocusLossStopsAtFirstNotificationFailureAfterStateCommit()
    {
        var (manager, scene, root) = OpenScene();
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
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Windows.ProcessFocusChanged(false));

        Assert.Same(focusedError, actual);
        Assert.False(control.IsFocused);
        Assert.True(control.IsHovered);
        Assert.True(control.IsPressed);
        Assert.Null(scene.FocusedElement);
    }

    [Fact]
    public void FocusRequiresActiveVisibleFocusableNodeWithoutRequiringValidLayout()
    {
        var inactive = new TestNode { Focusable = true };
        Assert.False(inactive.Focus());

        var (manager, scene, root) = OpenScene();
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
        Assert.Same(eligible, scene.FocusedElement);
        Assert.True(hitTestInvisible.Focus());
        Assert.Same(hitTestInvisible, scene.FocusedElement);
        Assert.False(hidden.Focus());
        Assert.Same(hitTestInvisible, scene.FocusedElement);

        eligible.InvalidateArrange();
        Assert.False(eligible.IsArrangeValid);
        Assert.True(eligible.Focus());
        Assert.Same(eligible, scene.FocusedElement);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Same(eligible, scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void AttachedNodeCanReceiveFocusAndKeyboardInputBeforeItsFirstLayout()
    {
        var (manager, scene, root) = OpenScene();
        var node = new TestNode { Focusable = true, Width = 20, Height = 20 };
        root.Children.Add(node);
        var gotFocus = 0;
        var keyDown = 0;
        node.GotFocus += (_, _) => gotFocus++;
        node.KeyDown += (_, _) => keyDown++;

        Assert.False(node.IsArrangeValid);
        Assert.True(node.Focus());
        Assert.True(node.IsFocused);
        Assert.Same(node, scene.FocusedElement);
        Assert.Equal(1, gotFocus);

        manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        Assert.Equal(1, keyDown);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.Same(node, scene.FocusedElement);
        Assert.Equal(1, gotFocus);
        manager.Close();
    }

    [Fact]
    public void FocusAndClearFocusCommitBeforeDirectNotifications()
    {
        var (_, scene, root) = OpenScene();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        var events = new List<string>();
        first.GotFocus += (_, eventArgs) =>
            events.Add($"first-got:{ReferenceEquals(scene.FocusedElement, first)}:{eventArgs.OldFocus is null}");
        first.LostFocus += (_, eventArgs) =>
            events.Add(
                $"first-lost:{ReferenceEquals(scene.FocusedElement, second)}:{ReferenceEquals(eventArgs.NewFocus, second)}");
        second.GotFocus += (_, eventArgs) =>
            events.Add(
                $"second-got:{ReferenceEquals(scene.FocusedElement, second)}:{ReferenceEquals(eventArgs.OldFocus, first)}");
        second.LostFocus += (_, eventArgs) =>
            events.Add($"second-lost:{scene.FocusedElement is null}:{eventArgs.NewFocus is null}");

        Assert.True(first.Focus());
        Assert.True(second.Focus());
        scene.ClearFocus();

        Assert.Null(scene.FocusedElement);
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
        var (manager, scene, root) = OpenScene();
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
        manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
        manager.Windows.ProcessKeyUp(Key.A, KeyModifiers.Control, false);
        scene.ClearFocus();
        manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Equal(1, focusCalls);
        Assert.Equal(
            ["leaf-down:A:Control", "root-down", "leaf-up", "root-up"],
            events);
    }

    [Fact]
    public void TextInputAndKeyRepeatBubbleFromFocusedNode()
    {
        var (manager, _, root) = OpenScene();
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

        manager.Windows.ProcessTextInput("A\U0001F600中");
        manager.Windows.ProcessKeyDown(Key.Left, KeyModifiers.Shift, isRepeat: true);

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
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.TextInput += (_, args) =>
        {
            events.Add("leaf");
            args.Handled = true;
        };
        root.TextInput += (_, _) => events.Add("root");

        manager.Windows.ProcessTextInput("ignored");
        Assert.Empty(events);

        Assert.True(leaf.Focus());
        manager.Windows.ProcessTextInput("handled");
        scene.ClearFocus();
        manager.Windows.ProcessTextInput("ignored");

        Assert.Equal(["leaf"], events);
    }

    [Fact]
    public void TextInputRouteContinuesAfterReplacingScene()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var replacementRoot = new TestNode();
        var replacement = new GameMenu(replacementRoot);
        var events = new List<string>();
        leaf.TextInput += (_, _) =>
        {
            events.Add("old-leaf");
            manager.Open(replacement);
            Assert.Same(replacement, manager.CurrentMenu);
        };
        root.TextInput += (_, _) => events.Add("old-root");
        replacementRoot.TextInput += (_, _) => events.Add("new-root");
        Assert.True(leaf.Focus());

        manager.Windows.ProcessTextInput("replace");

        Assert.Equal(["old-leaf", "old-root"], events);
        Assert.Same(replacement, manager.CurrentMenu);
    }

    [Fact]
    public void TextInputHandlerExceptionStopsRouteAndPreservesInstance()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var expected = new InvalidOperationException("text input");
        var rootCalls = 0;
        leaf.TextInput += (_, _) => throw expected;
        root.TextInput += (_, _) => rootCalls++;
        Assert.True(leaf.Focus());

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Windows.ProcessTextInput("text"));

        Assert.Same(expected, actual);
        Assert.Equal(0, rootCalls);
    }

    [Fact]
    public void InvalidFocusIsClearedBeforeKeyboardRouting()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.KeyDown += (_, _) => events.Add("key");
        Assert.True(leaf.Focus());
        leaf.Focusable = false;

        manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Null(scene.FocusedElement);
        Assert.Equal(["lost"], events);
    }

    [Fact]
    public void FocusedNodeRetainsKeyboardFocusWhileLayoutIsInvalid()
    {
        var (manager, scene, root) = OpenScene();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.KeyDown += (_, _) => events.Add("key");
        leaf.TextInput += (_, _) => events.Add("text");
        Assert.True(leaf.Focus());
        leaf.InvalidateMeasure();

        manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        manager.Windows.ProcessTextInput("a");

        Assert.Same(leaf, scene.FocusedElement);
        Assert.Equal(["key", "text"], events);
    }

    [Fact]
    public void FocusNotificationFailureStopsLaterNotifications()
    {
        var (_, scene, root) = OpenScene();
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

        Assert.Same(second, scene.FocusedElement);
        Assert.Same(lostError, actual);
        Assert.Equal(0, gotCalls);
    }

    [Fact]
    public void SingleFocusNotificationErrorKeepsCommittedFocusAndOriginalException()
    {
        var (_, scene, root) = OpenScene();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        var expected = new InvalidOperationException("lost");
        Assert.True(first.Focus());
        first.LostFocus += (_, _) => throw expected;

        var actual = Assert.Throws<InvalidOperationException>(() => second.Focus());

        Assert.Same(expected, actual);
        Assert.Same(second, scene.FocusedElement);
    }

    [Fact]
    public void SynchronousFocusReentryFailsAndPostedFocusRunsOnNextUpdate()
    {
        var (manager, scene, root) = OpenScene();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var second = Place(root, new TestNode { Focusable = true }, 30, 0, 20, 20);
        Exception? reentryError = null;
        first.GotFocus += (_, _) =>
        {
            reentryError = Record.Exception(() => { first.Focus(); });
            UIToolkit.Post(() => second.Focus());
        };

        Assert.True(first.Focus());
        Assert.Same(first, scene.FocusedElement);
        Assert.IsType<InvalidOperationException>(reentryError);

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(second, scene.FocusedElement);
    }

    [Fact]
    public void BubbleSnapshotContinuesAfterReplacementAndNeverEntersReplacementScene()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var replacementRoot = new Canvas();
        var replacement = new GameMenu(replacementRoot);
        var events = new List<string>();
        leaf.PointerMoved += (_, _) =>
        {
            events.Add("old-leaf");
            manager.Open(replacement);
            Assert.Same(replacement, manager.CurrentMenu);
        };
        root.PointerMoved += (_, _) => events.Add("old-root");
        replacementRoot.PointerMoved += (_, _) => events.Add("new-root");

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["old-leaf", "old-root"], events);
        Assert.Same(replacement, manager.CurrentMenu);
    }

    [Fact]
    public void SameSceneReparentClearsFocusPressAndHoverDuringRemoval()
    {
        var (manager, scene, root) = OpenScene();
        var oldParent = Place(root, new Canvas(), 0, 0, 40, 40);
        var newParent = Place(root, new Canvas(), 50, 0, 40, 40);
        var leaf = Place(oldParent, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        leaf.PointerEntered += (_, _) => events.Add("leaf-enter");
        leaf.PointerClicked += (_, _) => events.Add("leaf-click");
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        newParent.Children.Add(leaf);

        Assert.Null(scene.FocusedElement);
        Assert.Equal(["leaf-exit"], events);

        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerReleased(new Point(55, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-exit", "leaf-enter"], events);
        Assert.Null(scene.FocusedElement);
    }

    [Fact]
    public void CrossSceneMoveClearsOldSceneInteractionState()
    {
        var (oldManager, oldScene, oldRoot) = OpenScene();
        var leaf = Place(oldRoot, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var newScene = new Window(newRoot) { Position = new Point(50, 0), Size = new Size(50, 50) };
        newScene.Show();
        oldScene.Activate();
        oldManager.UpdateFrame(new Size(100, 100), 0);
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("exit");
        leaf.PointerReleased += (_, _) => events.Add("release");
        oldManager.Windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());
        oldManager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        newRoot.Children.Add(leaf);

        Assert.Equal(["lost", "exit"], events);
        Assert.Null(oldScene.FocusedElement);
        Assert.Same(newScene, leaf.Window);

        oldManager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
        oldManager.UpdateFrame(new Size(100, 100), 0);
        oldManager.Destroy();
    }

    [Fact]
    public void SubtreeRemovalClearsFocusPressAndExitsOldHoverPathAfterCommit()
    {
        var (manager, scene, root) = OpenScene();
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
        manager.Windows.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());
        manager.Windows.ProcessPointerPressed(new Point(15, 15), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        Assert.True(root.Children.Remove(branch));

        Assert.Null(scene.FocusedElement);
        Assert.Equal(
            ["lost:True:True", "leaf-exit:True", "branch-exit:True"],
            events);
        Assert.Equal(new Point(5, 5), exitPosition);
        Assert.IsType<InvalidOperationException>(conversionError);
        manager.Windows.ProcessPointerReleased(new Point(15, 15), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
    }

    [Fact]
    public void CleanupFailureStopsLaterNotificationsAndLeavesCommittedState()
    {
        var (manager, scene, root) = OpenScene();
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
        manager.Windows.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());
        notifications.Clear();

        var actual = Assert.Throws<InvalidOperationException>(() => { root.Children.Remove(branch); });

        Assert.Same(lostError, actual);
        Assert.Equal(["lost"], notifications);
        Assert.DoesNotContain(branch, root.Children);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Null(scene.FocusedElement);
    }

    [Fact]
    public void ClearAndReplaceMergeRemovedSubtreesIntoOneSceneCleanup()
    {
        var (manager, _, root) = OpenScene();
        var first = Place(root, new TestNode(), 0, 0, 20, 20);
        var second = Place(root, new TestNode(), 30, 0, 20, 20);
        var replacement = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(replacement, 60);
        Canvas.SetTop(replacement, 0);
        var events = new List<string>();
        first.PointerExited += (_, _) => events.Add("first-exit");
        second.PointerExited += (_, _) => events.Add("second-exit");
        manager.Windows.ProcessPointerMoved(new Point(5, 5));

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
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var events = new List<string>();
        leaf.PointerEntered += (_, _) => events.Add("enter");
        leaf.PointerExited += (_, _) => events.Add("exit");
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        events.Clear();

        leaf.IsHitTestVisible = false;
        manager.UpdateFrame(new Size(100, 100), 0);
        leaf.IsHitTestVisible = true;
        manager.UpdateFrame(new Size(100, 100), 0);
        Canvas.SetLeft(leaf, 30);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(["exit", "enter", "exit"], events);
    }

    [Fact]
    public void ScaleChangeInHandlerKeepsCurrentEventAndInvalidatesNewHitTests()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = new TestNode { Width = 10, Height = 10 };
        Canvas.SetLeft(leaf, 10);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
        manager.Surface.Scale = 2;
        PointerEventArgs? moved = null;
        PointerWheelEventArgs? wheel = null;
        leaf.PointerMoved += (_, eventArgs) =>
        {
            moved = eventArgs;
            manager.Surface.Scale = 4;
        };
        leaf.PointerWheel += (_, eventArgs) => wheel = eventArgs;
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 80), 0);

        manager.Windows.ProcessPointerMoved(new Point(24, 8));

        Assert.NotNull(moved);
        Assert.Equal(new Point(12, 4), moved.WindowPosition);
        Assert.Equal(new Point(2, 4), moved.GetPosition(leaf));
        Assert.Equal(4, scene.Scale);
        Assert.Null(scene.HitTest(new Point(12, 4)));
        Assert.False(root.IsArrangeValid);
        Assert.False(leaf.IsArrangeValid);

        manager.UpdateFrame(new Size(100, 80), 0);
        manager.Windows.ProcessPointerWheel(new Point(48, 16), 3, -5, KeyModifiers.None);

        Assert.NotNull(wheel);
        Assert.Equal(new Point(12, 4), wheel.WindowPosition);
        Assert.Equal(3, wheel.DeltaX);
        Assert.Equal(-5, wheel.DeltaY);
        manager.Close();
    }

    [Fact]
    public void MeasureCallbackReentrantPointerRoutingFailsAndRecoversAfterFinally()
    {
        var manager = new UIManager();
        var root = new LayoutActionNode();
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        root.MeasureAction = () => manager.Windows.ProcessPointerMoved(new Point(1, 1));

        Assert.Throws<InvalidOperationException>(() => manager.UpdateFrame(new Size(200, 200), 0));
        root.MeasureAction = null;

        Assert.Null(Record.Exception(() =>
        {
            manager.UpdateFrame(new Size(100, 100), 0);
            manager.Windows.ProcessPointerMoved(new Point(1, 1));
        }));
        manager.Close();
    }

    [Fact]
    public void ArrangeCallbackReentrantPointerRoutingFailsAndRecoversAfterFinally()
    {
        var manager = new UIManager();
        var root = new LayoutActionNode();
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        root.ArrangeAction = () => manager.Windows.ProcessPointerMoved(new Point(1, 1));

        Assert.Throws<InvalidOperationException>(() => manager.UpdateFrame(new Size(200, 200), 0));
        root.ArrangeAction = null;

        Assert.Null(Record.Exception(() =>
        {
            manager.UpdateFrame(new Size(100, 100), 0);
            manager.Windows.ProcessPointerMoved(new Point(1, 1));
        }));
        manager.Close();
    }

    [Fact]
    public void PendingActionInputUsesCurrentScaleAndSkipsInvalidLayout()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = new TestNode { Width = 10, Height = 10 };
        Canvas.SetLeft(leaf, 15);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
        var positions = new List<Point>();
        var leafPositions = new List<Point>();
        leaf.PointerMoved += (_, eventArgs) =>
        {
            positions.Add(eventArgs.WindowPosition);
            leafPositions.Add(eventArgs.GetPosition(leaf));
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 80), 0);

        UIToolkit.Post(() =>
        {
            manager.Surface.Scale = 2;
            manager.Windows.ProcessPointerMoved(new Point(24, 8));
        });
        manager.UpdateFrame(new Size(100, 80), 0);
        manager.Windows.ProcessPointerMoved(new Point(40, 16));

        Assert.Equal(2, scene.Scale);
        Assert.Equal([new Point(20, 8)], positions);
        Assert.Equal([new Point(5, 8)], leafPositions);
        manager.Close();
    }

    [Fact]
    public void HandlerLayoutChangesKeepCurrentRouteAndWheelDelta()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(leaf, 20);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
        manager.Surface.Scale = 2;
        var events = new List<string>();
        Point? movedPosition = null;
        Point? movedLeafPosition = null;
        leaf.PointerMoved += (_, eventArgs) =>
        {
            events.Add("leaf-move");
            movedPosition = eventArgs.WindowPosition;
            movedLeafPosition = eventArgs.GetPosition(leaf);
            manager.Surface.Scale = 4;
            scene.UseLayoutRounding = false;
        };
        root.PointerMoved += (_, _) => events.Add("root-move");
        double? wheelX = null;
        double? wheelY = null;
        leaf.PointerWheel += (_, eventArgs) =>
        {
            events.Add("leaf-wheel");
            wheelX = eventArgs.DeltaX;
            wheelY = eventArgs.DeltaY;
            manager.Surface.Scale = 5;
            scene.UseLayoutRounding = true;
        };
        root.PointerWheel += (_, _) => events.Add("root-wheel");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerMoved(new Point(44, 8));

        Assert.Equal(["leaf-move", "root-move"], events);
        Assert.Equal(new Point(22, 4), movedPosition);
        Assert.Equal(new Point(2, 4), movedLeafPosition);
        Assert.Equal(4, scene.Scale);
        Assert.False(scene.UseLayoutRounding);
        Assert.False(leaf.IsArrangeValid);

        events.Clear();
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerWheel(new Point(84, 8), 2.5, -1.5, KeyModifiers.None);

        Assert.Equal(["leaf-wheel", "root-wheel"], events);
        Assert.Equal(2.5, wheelX);
        Assert.Equal(-1.5, wheelY);
        Assert.Equal(5, scene.Scale);
        Assert.True(scene.UseLayoutRounding);
        Assert.False(leaf.IsArrangeValid);
        manager.Close();
    }

    [Fact]
    public void ScaleChangeReprojectsStoredOutputPointerWhenHoverRefreshes()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = new TestNode { Width = 20, Height = 20 };
        Canvas.SetLeft(leaf, 30);
        Canvas.SetTop(leaf, 0);
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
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
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(15, 5));

        manager.Surface.Scale = 0.5;
        manager.Windows.ProcessPointerMoved(new Point(15, 5));
        Assert.Empty(events);

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(["enter"], events);
        Assert.Equal(new Point(30, 10), enteredPosition);

        manager.Windows.ProcessPointerMoved(new Point(16, 6));
        Assert.Equal(new Point(32, 12), movedPosition);

        manager.Surface.Scale = 2;
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(["enter", "exit"], events);
        Assert.Equal(new Point(8, 3), exitedPosition);
        manager.Close();
    }

    [Fact]
    public void SceneCloseAndReuseStartsWithEmptyInteractionState()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new GameMenu(root);
        var events = new List<string>();
        leaf.PointerEntered += (_, _) => events.Add("enter");
        leaf.PointerReleased += (_, _) => events.Add("release");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        events.Clear();

        manager.Close();
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Null(scene.FocusedElement);
        Assert.Equal(["enter"], events);
    }

    [Fact]
    public void OpenedFailurePreservesInputStateAndSceneOwnership()
    {
        var manager = new UIManager();
        var root = new TestNode { Focusable = true };
        var expected = new InvalidOperationException("opened");
        var scene = new RecordingScene(root)
        {
            Opened = () =>
            {
                root.Measure(new Size(20, 20));
                root.Arrange(new Rect(0, 0, 20, 20));
                Assert.True(root.Focus());
                throw expected;
            }
        };

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(scene));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.Same(root, scene.FocusedElement);
        Assert.True(root.IsFocused);
        Assert.True(scene.IsOpen);
        Assert.Throws<InvalidOperationException>(() => manager.Open(scene));
        Assert.Null(manager.CurrentMenu);
        var next = new GameMenu(new Panel());
        manager.Open(next);
        Assert.Same(next, manager.Windows.FocusedWindow);
        scene.Close();
        Assert.Null(scene.Surface);
        Assert.Same(next, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void ReplacementCleanupFailureLeavesCandidateUnopened()
    {
        var manager = new UIManager();
        var oldRoot = new TestNode { Focusable = true };
        var oldScene = new GameMenu(oldRoot);
        var expected = new InvalidOperationException("lost");
        oldRoot.LostFocus += (_, _) => throw expected;
        manager.Open(oldScene);
        oldRoot.Measure(new Size(20, 20));
        oldRoot.Arrange(new Rect(0, 0, 20, 20));
        Assert.True(oldRoot.Focus());
        var candidate = new GameMenu(new TestNode());

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(candidate));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.False(candidate.IsOpen);
        manager.Open(candidate);
        Assert.Same(candidate, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void DestroyStopsBeforeHudAfterInputCleanupFailure()
    {
        var manager = new UIManager();
        var root = new TestNode { Focusable = true };
        var scene = new GameMenu(root);
        var expected = new InvalidOperationException("lost");
        root.LostFocus += (_, _) => throw expected;
        manager.Open(scene);
        root.Measure(new Size(20, 20));
        root.Arrange(new Rect(0, 0, 20, 20));
        Assert.True(root.Focus());

        var actual = Assert.Throws<InvalidOperationException>(manager.Destroy);

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.True(manager.Hud.Window.IsOpen);
    }

    [Fact]
    public void OpeningCannotFocusAndOpenedCanFocus()
    {
        var manager = new UIManager();
        var root = new TestNode { Focusable = true };
        var scene = new RecordingScene(root);
        bool? openingResult = null;
        bool? openedResult = null;
        scene.Opening = () => openingResult = root.Focus();
        scene.Opened = () =>
        {
            root.Measure(new Size(20, 20));
            root.Arrange(new Rect(0, 0, 20, 20));
            openedResult = root.Focus();
        };

        manager.Open(scene);

        Assert.Equal(false, openingResult);
        Assert.Equal(true, openedResult);
        Assert.Same(root, scene.FocusedElement);
    }

    [Fact]
    public void CloseStopsAfterCommittedCleanupFailureWithoutReleasingScene()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var closedCalls = 0;
        var scene = new RecordingScene(root)
        {
            Closed = () => closedCalls++
        };
        var expected = new InvalidOperationException("lost");
        leaf.LostFocus += (_, _) => throw expected;
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.True(leaf.Focus());

        var actual = Assert.Throws<InvalidOperationException>(manager.Close);

        Assert.Same(expected, actual);
        Assert.Equal(0, closedCalls);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.Null(scene.FocusedElement);
        Assert.False(scene.IsOpen);
        Assert.Throws<InvalidOperationException>(() => manager.Open(scene));
        Assert.Null(manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void InputDuringCommittedCloseCleanupUsesHostAndSceneTransitionPolicies()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new GameMenu(root);
        Exception? managerError = null;
        Exception? sceneError = null;
        var routedMoves = 0;
        root.PointerMoved += (_, _) => routedMoves++;
        leaf.LostFocus += (_, _) =>
        {
            managerError = Record.Exception(() => manager.Windows.ProcessPointerMoved(Point.Zero));
            sceneError = Record.Exception(() => scene.ProcessPointerMoved(Point.Zero));
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.True(leaf.Focus());

        manager.Close();

        Assert.Null(managerError);
        Assert.IsType<InvalidOperationException>(sceneError);
        Assert.Equal(0, routedMoves);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
    }

    [Fact]
    public void DetachCallbackCannotReopenSameSceneBeforeCleanupReturns()
    {
        var (manager, scene, root) = OpenScene();
        var branch = Place(root, new Canvas(), 10, 10, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var notifications = new List<string>();
        Exception? reopenError = null;
        leaf.LostFocus += (_, _) =>
        {
            notifications.Add("lost");
            manager.Close();
            reopenError = Record.Exception(() => manager.Open(scene));
        };
        leaf.PointerExited += (_, _) => notifications.Add("leaf-exit");
        branch.PointerExited += (_, _) => notifications.Add("branch-exit");
        manager.Windows.ProcessPointerMoved(new Point(15, 15));
        Assert.True(leaf.Focus());

        Assert.True(root.Children.Remove(branch));

        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.Equal(["lost", "leaf-exit", "branch-exit"], notifications);
        Assert.Null(manager.CurrentMenu);
        manager.Open(scene);
        manager.Close();
    }

    [Fact]
    public void WindowRoutesInputWithoutAClientHost()
    {
        var root = new Canvas();
        var leaf = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new Window(root);
        var events = new List<string>();
        leaf.PointerMoved += (_, _) => events.Add("move");
        leaf.PointerPressed += (_, _) => events.Add("press");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");
        leaf.KeyDown += (_, _) => events.Add("key-down");
        leaf.LostFocus += (_, _) => events.Add("lost-focus");
        leaf.PointerExited += (_, _) => events.Add("exit");

        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessKeyDown(Key.A, KeyModifiers.None);
        Assert.True(root.Children.Remove(leaf));
        scene.Close();

        Assert.Equal(
            ["move", "press", "release", "click", "key-down", "lost-focus", "exit"],
            events);
        Assert.Null(scene.FocusedElement);
        Assert.Null(leaf.Window);
        Assert.Same(scene, scene.Content!.Window);
    }

    [Fact]
    public void NestedPhysicalInputRoutingIsRejectedWithoutReplacingOuterRoute()
    {
        var (manager, _, root) = OpenScene();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        Exception? nestedError = null;
        var rootMoves = 0;
        leaf.PointerMoved += (_, _) =>
            nestedError = Record.Exception(() => manager.Windows.ProcessPointerMoved(new Point(6, 6)));
        root.PointerMoved += (_, _) => rootMoves++;

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.IsType<InvalidOperationException>(nestedError);
        Assert.Equal(1, rootMoves);
    }

    [Fact]
    public void PointerCallbackCannotReopenSameSceneBeforeRoutingCompletes()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var leaf = Place(root, new TestNode(), 0, 0, 20, 20);
        var scene = new GameMenu(root);
        var events = new List<string>();
        Exception? reopenError = null;
        leaf.PointerMoved += (_, _) =>
        {
            events.Add("leaf");
            manager.Close();
            reopenError = Record.Exception(() => manager.Open(scene));
            Assert.Null(manager.CurrentMenu);
            Assert.False(scene.IsOpen);
        };
        root.PointerMoved += (_, _) => events.Add("root");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["leaf", "root"], events);
        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.Null(manager.CurrentMenu);
        manager.Open(scene);
        manager.Close();
    }

    [Fact]
    public void FocusCallbackCannotReopenSameSceneBeforeTransitionReturns()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var first = Place(root, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new GameMenu(root);
        Exception? reopenError = null;
        first.LostFocus += (_, _) =>
        {
            manager.Close();
            reopenError = Record.Exception(() => manager.Open(scene));
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.True(first.Focus());

        scene.ClearFocus();

        Assert.IsType<InvalidOperationException>(reopenError);
        Assert.Null(manager.CurrentMenu);
        manager.Open(scene);
        manager.Close();
    }

    [Fact]
    public void CloseNotifiesInteractionLossWithoutClearingSceneOwnership()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var branch = Place(root, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new GameMenu(root);
        var events = new List<string>();
        leaf.LostFocus += (_, _) =>
        {
            Assert.Same(scene, leaf.Window);
            events.Add("lost");
        };
        leaf.PointerExited += (_, _) =>
        {
            Assert.Same(scene, leaf.Window);
            events.Add("leaf-exit");
        };
        branch.PointerExited += (_, _) =>
        {
            Assert.Same(scene, branch.Window);
            events.Add("branch-exit");
        };
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        manager.Close();

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Same(scene, root.Window);
        Assert.Same(scene, branch.Window);
        Assert.Same(scene, leaf.Window);
    }

    [Fact]
    public void CloseNotificationCanReplaceRootAndStillCompletesSnapshot()
    {
        var manager = new UIManager();
        var oldRoot = new Canvas();
        var branch = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var scene = new GameMenu(oldRoot);
        var events = new List<string>();
        leaf.LostFocus += (_, _) =>
        {
            events.Add("lost");
            scene.Content = newRoot;
        };
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        branch.PointerExited += (_, _) => events.Add("branch-exit");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        manager.Close();

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Null(oldRoot.Window);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Same(newRoot, scene.Content);
        Assert.Same(scene, newRoot.Window);
    }

    [Fact]
    public void ReplacingRootSynchronouslyCleansOutgoingInteraction()
    {
        var manager = new UIManager();
        var oldRoot = new Canvas();
        var branch = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        var leaf = Place(branch, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var newRoot = new Canvas();
        var scene = new GameMenu(oldRoot);
        var events = new List<string>();
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        branch.PointerExited += (_, _) => events.Add("branch-exit");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        Assert.True(leaf.Focus());

        scene.Content = newRoot;

        Assert.Equal(["lost", "leaf-exit", "branch-exit"], events);
        Assert.Null(oldRoot.Window);
        Assert.Null(branch.Window);
        Assert.Null(leaf.Window);
        Assert.Same(scene, newRoot.Window);
        Assert.Same(newRoot, scene.Content);
        manager.Close();
    }

    [Fact]
    public void PromotingDescendantRootClearsItsInteractionState()
    {
        var manager = new UIManager();
        var oldRoot = new Canvas();
        var incoming = Place(oldRoot, new Canvas(), 0, 0, 30, 30);
        // Explicit alignment keeps the fixed-size node at the origin after promotion;
        // the default Stretch alignment would center it at (35,35).
        incoming.HorizontalAlignment = HorizontalAlignment.Left;
        incoming.VerticalAlignment = VerticalAlignment.Top;
        var leaf = Place(incoming, new TestNode { Focusable = true }, 0, 0, 20, 20);
        var scene = new GameMenu(oldRoot);
        var events = new List<string>();
        incoming.PointerExited += (_, _) => events.Add("incoming-exit");
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("leaf-exit");
        leaf.PointerClicked += (_, _) => events.Add("click");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerMoved(new Point(5, 5));
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(leaf.Focus());

        scene.Content = incoming;

        Assert.Equal(["lost", "leaf-exit", "incoming-exit"], events);
        Assert.Null(scene.FocusedElement);
        Assert.False(leaf.IsFocused);
        Assert.False(leaf.IsHovered);
        Assert.False(incoming.IsHovered);
        Assert.Null(oldRoot.Window);
        Assert.Same(scene, incoming.Window);
        Assert.Same(scene, leaf.Window);

        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(["lost", "leaf-exit", "incoming-exit"], events);
        manager.Close();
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

    private static (UIManager Manager, GameMenu Menu, Canvas Root) OpenScene()
    {
        var manager = new UIManager();
        var root = new Canvas();
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        return (manager, scene, root);
    }

    private static T Place<T>(Canvas parent, T child, double x, double y, double width, double height)
        where T : UIElement
    {
        child.Width = width;
        child.Height = height;
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        parent.Children.Add(child);
        if (parent.Window?.IsOpen == true)
        {
            var root = parent;
            while (root.Parent is Canvas ancestor)
                root = ancestor;
            root.Measure(new Size(100, 100));
            root.Arrange(new Rect(0, 0, 100, 100));
        }

        return child;
    }

    private sealed class TestNode : UIElement
    {
    }

    private sealed class TestControl : Control
    {
    }

    private sealed class LayoutActionNode : UIElement
    {
        internal Action? MeasureAction { get; set; }
        internal Action? ArrangeAction { get; set; }

        protected override Size MeasureCore(Size availableSize)
        {
            MeasureAction?.Invoke();
            return new Size(10, 10);
        }

        protected override void ArrangeCore(Size finalSize) =>
            ArrangeAction?.Invoke();
    }

    private sealed class RecordingScene(UIElement? root = null) : GameMenu(root)
    {
        internal Action? Opening { get; set; }
        internal Action? Opened { get; set; }
        internal Action? Closing { get; set; }
        internal Action? Closed { get; set; }

        protected override void OnOpening() => Opening?.Invoke();
        protected override void OnOpened() => Opened?.Invoke();
        protected override void OnClosing() => Closing?.Invoke();
        protected override void OnClosed() => Closed?.Invoke();
    }
}