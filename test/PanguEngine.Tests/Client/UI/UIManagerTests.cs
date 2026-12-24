using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.Registries;
using PanguEngine.Tests.UI;
using PanguEngine.Threading;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using static PanguEngine.Tests.UI.TestThread;
using CursorShape = PanguEngine.Windowing.CursorShape;

namespace PanguEngine.Tests.Client.UI;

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
            var candidate = new RecordingMenu(new Panel())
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
    public async Task MenuSwitchAndHostDetachCompleteOnlyTheirOwnDialogs()
    {
        var manager = new UIManager();
        var menu = new GameMenu();
        manager.Open(menu);
        var dialog = new Dialog<bool>();
        var first = dialog.ShowModal(menu);
        var tool = new Window();
        tool.Show();
        var other = new Dialog<int?>();
        var second = other.ShowModal(tool);
        manager.Windows.ProcessFocusChanged(false);
        manager.Windows.ProcessFocusChanged(true);
        Assert.Same(other, manager.Windows.FocusedWindow);

        manager.Open(new GameMenu());

        Assert.True(first.IsCompletedSuccessfully);
        Assert.False(await first);
        Assert.False(second.IsCompleted);
        other.Hide();
        manager.Destroy();
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Null(await second);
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
    public void HoverScaleChangeRelayoutsTheHudBeforeDrawing()
    {
        var manager = new UIManager();
        var draws = 0;
        var hud = new WindowLayoutProbe { DrawAction = _ => draws++ };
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
        var hudRoot = new WindowLayoutProbe { DrawAction = _ => draws.Add("hud") };
        var key = InitializeHud(manager, hudRoot);
        var scene = new GameMenu(new WindowLayoutProbe { DrawAction = _ => draws.Add("menu") });
        var tool = new Window(new WindowLayoutProbe { DrawAction = _ => draws.Add("tool") })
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
        var hudRoot = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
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
        var root = new Panel();
        GameMenu? openingCurrent = null;
        GameMenu? openedCurrent = null;
        var scene = new RecordingMenu(root);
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
        var root = new Panel();
        GameMenu? closingCurrent = null;
        GameMenu? closedCurrent = null;
        var scene = new RecordingMenu(root);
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
        var oldRoot = new Panel();
        var newRoot = new Panel();
        var events = new List<string>();
        var oldScene = new RecordingMenu(oldRoot);
        var newScene = new RecordingMenu(newRoot);
        oldScene.Closing = () => events.Add("old-closing");
        oldScene.Closed = () => events.Add("old-closed");
        newScene.Opening = () => events.Add("new-opening");
        newScene.Opened = () => events.Add("new-opened");
        manager.Open(oldScene);

        manager.Open(newScene);

        Assert.Equal(["old-closing", "old-closed", "new-opening", "new-opened"], events);
        Assert.Same(oldScene, oldRoot.Window);
        Assert.Same(newScene, newRoot.Window);
        Assert.Same(newScene, manager.CurrentMenu);
    }

    [Fact]
    public void OpeningCurrentSceneIsANoOp()
    {
        var manager = new UIManager();
        var openedCalls = 0;
        var closingCalls = 0;
        var scene = new RecordingMenu();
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
        var current = new GameMenu();
        manager.Open(current);
        var unavailable = new GameMenu();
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
        var scene = new GameMenu();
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
        var scene = new RecordingMenu();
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
        var first = new RecordingMenu();
        var second = new GameMenu();
        var third = new GameMenu();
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
        var first = new GameMenu();
        var second = new GameMenu();
        var third = new GameMenu();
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
        var scene = new RecordingMenu();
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
        var second = new RecordingMenu();
        var secondOpened = 0;
        second.Opened = () => secondOpened++;
        var first = new RecordingMenu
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
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu()));
    }

    [Fact]
    public void NotificationFailureDropsQueuedRequests()
    {
        var manager = new UIManager();
        var expected = new InvalidOperationException("changed");
        var first = new GameMenu();
        var second = new RecordingMenu();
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
        var first = new RecordingMenu();
        var middle = new GameMenu();
        var closingCalls = 0;
        first.Closing = () => closingCalls++;
        var occupied = new GameMenu();
        var tail = new RecordingMenu();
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
        var oldScene = new RecordingMenu
        {
            Closing = () => throw closeError
        };
        var next = new RecordingMenu();
        var tail = new RecordingMenu();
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
        var scene = new RecordingMenu();
        scene.Closing = Capture;
        scene.Closed = Capture;
        manager.Open(scene);

        manager.Destroy();

        Assert.Equal(8, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu()));

        void Capture() => CaptureNestedOperationErrors(manager, errors);
    }

    [Fact]
    public void LayoutCallbacksRejectNestedManagerOperations()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var root = new WindowLayoutProbe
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
        var node = new WindowLayoutProbe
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
    public void DrawingRejectsManagerLifecycleOperationsBeforeManagerStateChanges()
    {
        var manager = new UIManager();
        var errors = new List<Exception?>();
        var root = new WindowLayoutProbe
        {
            DrawAction = _ =>
            {
                errors.Add(Record.Exception(() => manager.Open(new GameMenu())));
                errors.Add(Record.Exception(manager.Close));
                errors.Add(Record.Exception(manager.Destroy));
            }
        };
        var menu = new GameMenu(root);
        manager.Open(menu);
        manager.UpdateFrame(new Size(10, 10), 0);

        _ = menu.CreateDrawCommandList();

        Assert.Equal(3, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Same(menu, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void ToolkitPostRunsBeforeManagerLayout()
    {
        var manager = new UIManager();
        var events = new List<string>();
        var root = new WindowLayoutProbe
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
    public void GlobalPostCanReopenAWindowForLayoutInTheSameFrame()
    {
        var manager = new UIManager();
        var window = new Window { FillSurface = true };
        window.Show();
        var root = new WindowLayoutProbe();
        UIToolkit.Post(() =>
        {
            window.Close();
            window.Content = root;
            window.Show();
        });

        manager.UpdateFrame(new Size(40, 30), 0);

        Assert.True(window.IsOpen);
        Assert.Equal(new Size(40, 30), root.LastArrangeSize);
        manager.Destroy();
    }

    [Fact]
    public void PostedLayoutRoundingChangeAppliesDuringTheSameUpdate()
    {
        var manager = new UIManager();
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(10.25, 10.25) };
        var scene = new GameMenu(root);
        manager.Open(scene);
        UIToolkit.Post(() => scene.UseLayoutRounding = false);

        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Equal(new Size(10.25, 10.25), root.DesiredSize);
        manager.Close();
    }

    [Fact]
    public void SurfaceScaleChangeNotifiesBoundsOnceAcrossMenuSwitches()
    {
        var manager = new UIManager();
        manager.Open(new GameMenu());
        manager.UpdateFrame(new Size(1200, 900), 0);
        var bounds = new List<Rect>();
        using var subscription =
            manager.Surface.Subscribe(Surface.BoundsProperty, (_, args) => bounds.Add(args.NewValue));
        manager.Surface.Scale = 1.5;
        manager.Open(new GameMenu());
        manager.UpdateFrame(new Size(1200, 900), 0);

        Assert.Equal(1.5, manager.Surface.Scale);
        Assert.Equal(new Rect(0, 0, 800, 600), Assert.Single(bounds));
        Assert.Equal(manager.Surface.Bounds, manager.CurrentMenu!.Bounds);
        manager.Destroy();
    }

    [Fact]
    public void MenuSwitchesKeepTheSharedSurfaceScale()
    {
        var manager = new UIManager();
        var firstRoot = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
        var secondRoot = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToolkitCallbacksSwitchScenesAndPrepareTheReplacement(bool fromTicker)
    {
        var manager = new UIManager();
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
        var scene = new GameMenu(root);
        var events = new List<string>();
        var replacementRoot = new WindowLayoutProbe { MeasureAction = () => events.Add("layout") };
        var replacement = new RecordingMenu(replacementRoot) { FrameAction = _ => events.Add("frame") };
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
        var oldScene = new RecordingMenu(new WindowLayoutProbe
        {
            CoreDesiredSize = new Size(10, 10),
            DrawAction = DrawRectangle
        });
        var replacement = new RecordingMenu(new WindowLayoutProbe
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
    public void InvalidViewportRejectsLayoutAfterTheIndependentToolkitUpdate()
    {
        var manager = new UIManager();
        var calls = 0;
        var scene = new GameMenu(new Panel());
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
        var scene = new GameMenu();
        manager.Open(scene);

        var errors = RunOnBackgroundThread(() =>
            (Open: Record.Exception(() => manager.Open(new GameMenu())),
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
        var first = new GameMenu();
        var second = new GameMenu();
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
        var oldScene = new RecordingMenu
        {
            Closing = () => throw expected
        };
        var replacement = new GameMenu();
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
        var scene = new RecordingMenu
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
        var scene = new GameMenu(new Panel());
        manager.Open(scene);

        manager.Destroy();
        manager.Destroy();

        Assert.Null(manager.CurrentMenu);
        Assert.False(manager.Windows.Hosts(manager.Surface));
        Assert.Same(scene, scene.Content!.Window);
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu()));
        Assert.Throws<ObjectDisposedException>(manager.Close);
        Assert.Throws<ObjectDisposedException>(() => manager.UpdateFrame(new Size(20, 20), 0));
    }

    [Fact]
    public void DestroyDuringToolkitPostIsRejectedAndLayoutContinues()
    {
        var manager = new UIManager();
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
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
        var leaf = new WindowLayoutProbe { Width = 20, Height = 20, DrawAction = DrawRectangle };
        root.Children.Add(leaf);
        var scene = new GameMenu(root);
        var replacement = new GameMenu(new WindowLayoutProbe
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
    public void TickerRunsAfterPostsAndBeforeGameFrameAndAllLayoutRetries()
    {
        var events = new List<string>();
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(40, 30) };
        root.MeasureAction = () =>
        {
            events.Add("measure");
            if (root.MeasureCalls < 3)
                root.InvalidateMeasure();
        };
        var menu = new RecordingMenu(root) { FrameAction = _ => events.Add("frame") };
        var ticker = UIToolkit.CreateTicker(_ =>
        {
            events.Add("tick");
            root.Width = 40;
        });
        var manager = new UIManager();
        manager.Open(menu);
        try
        {
            UIToolkit.Post(() => events.Add("post"));
            ticker.Start();

            manager.UpdateFrame(new Size(100, 100), 0, TimeSpan.FromSeconds(10));

            Assert.Equal(["post", "tick", "frame", "measure", "measure", "measure"], events);
            Assert.Equal(40, root.Bounds.Width);
            Assert.True(root.IsArrangeValid);
        }
        finally
        {
            ticker.Stop();
            manager.Destroy();
        }
    }

    [Fact]
    public void ToolkitPrecedesAllGameFrameCallbacksAndLayout()
    {
        var events = new List<string>();
        var manager = new UIManager { IsGameActive = true };
        var hud = new RecordingHud(new WindowLayoutProbe { MeasureAction = () => events.Add("hud-layout") })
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
        var scene = new RecordingMenu(new WindowLayoutProbe { MeasureAction = () => events.Add("scene-layout") })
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
        var hud = new RecordingHud(new Panel());
        var scene = new RecordingMenu(new WindowLayoutProbe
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
        var scene = new RecordingMenu(new Panel())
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
        var replacement = new RecordingMenu
        {
            Opening = () => throw failure
        };
        Task change = Task.CompletedTask;
        var scene = new RecordingMenu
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
        var hudRoot = new WindowLayoutProbe { MeasureAction = () => events.Add("hud-layout") };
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
        var root = new WindowLayoutProbe { MeasureAction = () => events.Add("scene-layout") };
        var scene = new RecordingMenu(root)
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
        var scene = new RecordingMenu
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
        var root = new Panel();
        var replacement = new GameMenu();
        var calls = 0;

        void Check()
        {
            calls++;
            Assert.Throws<InvalidOperationException>(() => manager.Open(replacement));
            Assert.Throws<InvalidOperationException>(manager.Close);
            Assert.Throws<InvalidOperationException>(manager.Destroy);
        }

        var scene = new RecordingMenu(root)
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
        errors.Add(Record.Exception(() => manager.Open(new GameMenu())));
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

    private sealed class RecordingHud(UIElement root) : Hud(root)
    {
        internal Action? FixedAction { get; init; }
        internal Action<double>? FrameAction { get; set; }

        protected override void OnFixedUpdate() => FixedAction?.Invoke();
        protected override void OnFrameUpdate(double alpha) => FrameAction?.Invoke(alpha);
    }
}
