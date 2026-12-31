using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.UI;
using PanguEngine.Tests.Windowing;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.Windowing;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;
using KeyEventArgs = PanguEngine.Windowing.KeyEventArgs;
using UiKeyEventArgs = PanguEngine.UI.Input.KeyEventArgs;

namespace PanguEngine.Tests.Client.Input;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest(loadFont: true)]
public sealed class InputManagerTests
{
    [Fact]
    public void UIShutdownClearsTheWindowBeforeInputShutdown()
    {
        var (input, window, ui) = CreateManager();
        OpenScene(ui, new GameMenu(new TestNode { Cursor = CursorShape.Hand }));
        input.Start();
        Assert.Equal(CursorShape.Hand, window.CursorShape);

        ui.Destroy();

        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        input.Destroy();
    }

    [Fact]
    public void RebindingTheSharedManagerDoesNotRouteInputFromThePreviousHost()
    {
        var windows = UIToolkit.WindowManager;
        var oldWindow = new TestWindow();
        var oldUI = new UIManager();
        var oldSurface = oldUI.Surface;
        var oldInput = new InputManager(oldWindow, oldUI, InputBindingMapTests.CreateMap());
        UIManager? ui = null;
        InputManager? input = null;

        try
        {
            oldInput.Start();
            var tool = new Window(new Button());
            windows.Show(tool);
            Assert.Throws<InvalidOperationException>(() => new UIManager());
            oldUI.Destroy();
            Assert.False(tool.IsOpen);
            Assert.Null(tool.Surface);

            var window = new TestWindow();
            ui = new UIManager();
            input = new InputManager(window, ui, InputBindingMapTests.CreateMap());
            var editor = new TestNode { Focusable = true };
            OpenScene(ui, new GameMenu(editor));
            input.Start();
            Assert.True(editor.Focus());
            var received = new List<string>();
            editor.TextInput += (_, args) => received.Add(args.Text);

            oldWindow.RaiseTextInput("old host");
            window.RaiseTextInput("current host");

            Assert.NotSame(oldSurface, ui.Surface);
            Assert.Null(oldUI.CurrentMenu);
            Assert.Equal(["current host"], received);
        }
        finally
        {
            input?.Destroy();
            ui?.Destroy();
            oldInput.Destroy();
            oldUI.Destroy();
        }
    }

    [Fact]
    public void DestroyedInputIgnoresAnInFlightUICursorNotification()
    {
        var (input, window, ui) = CreateManager();
        var root = new TestNode { Cursor = CursorShape.Hand };
        OpenScene(ui, new GameMenu(root));
        ui.Windows.PointerCursorChanged += (_, _) =>
        {
            if (ui.Windows.PointerCursor == CursorShape.Wait)
            {
                input.Destroy();
                window.CursorShape = CursorShape.HResize;
            }
        };
        input.Start();

        root.Cursor = CursorShape.Wait;

        Assert.Equal(CursorShape.HResize, window.CursorShape);
        ui.Destroy();
    }

    [Fact]
    public void CursorFollowsSceneChangesWithoutRequiringMouseMovement()
    {
        var (input, window, ui) = CreateManager();
        var sceneContext = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Preserve);
        window.SetMousePosition(new Vector2D<float>(5, 5));
        var first = new TestNode { Cursor = CursorShape.Hand };
        var firstScene = new GameMenu(first) { InputContext = sceneContext };
        OpenScene(ui, firstScene);
        var moves = 0;
        first.PointerMoved += (_, _) => moves++;
        input.Start();
        Assert.Equal(CursorShape.Hand, window.CursorShape);
        Assert.Equal(0, moves);

        var second = new TestNode { Cursor = CursorShape.Crosshair };
        ui.Open(new GameMenu(second) { InputContext = sceneContext });
        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        ui.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);
        first.Cursor = CursorShape.Wait;
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);

        window.RaiseFocusChanged(false);
        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        window.RaiseFocusChanged(true);
        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        window.RaiseMouseMove(new MouseMoveEventArgs(5, 5));
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);
        ui.Close();
        Assert.Equal(CursorShape.Arrow, window.CursorShape);

        OpenScene(ui, firstScene);
        Assert.Equal(CursorShape.Wait, window.CursorShape);
        input.Destroy();
        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        window.CursorShape = CursorShape.HResize;
        first.Cursor = CursorShape.Hand;
        Assert.Equal(CursorShape.HResize, window.CursorShape);
        ui.Destroy();
    }

    [Fact]
    public void ClosingTheHoveredMenuResetsTheCursorWhileAToolKeepsFocus()
    {
        var (input, window, ui) = CreateManager();
        input.Start();
        OpenScene(ui, new GameMenu(new Panel { Cursor = CursorShape.Hand }));
        var tool = new Window { X = 50, Y = 50, Width = 30, Height = 30 };
        tool.Show();
        ui.UpdateFrame(new Size(100, 100), 0);
        window.RaiseMouseMove(new MouseMoveEventArgs(5, 5));
        Assert.Equal(CursorShape.Hand, window.CursorShape);

        ui.Close();

        Assert.Same(tool, ui.Windows.FocusedWindow);
        Assert.Equal(CursorShape.Arrow, window.CursorShape);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void ReleasingCaptureInsideKeyRoutingSynchronizesTheAbsolutePointerPosition()
    {
        var (input, window, ui) = CreateManager();
        var root = new Canvas();
        var first = new Panel { Width = 20, Height = 20, Focusable = true, Cursor = CursorShape.Hand };
        var second = new Panel { Width = 20, Height = 20, Cursor = CursorShape.Crosshair };
        Canvas.SetLeft(second, 30);
        root.Children.Add(first);
        root.Children.Add(second);
        OpenScene(ui, new GameMenu(root)
        {
            InputContext = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Preserve)
        });
        window.SetMousePosition(new Vector2D<float>(5, 5));
        input.Start();
        Assert.True(first.Focus());
        Assert.True(input.TryCapturePointer());
        first.KeyDown += (_, _) => input.ReleasePointer();
        window.SetMousePosition(new Vector2D<float>(35, 5));

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.False(input.IsPointerCaptured);
        Assert.Equal(CursorState.Normal, window.CursorState);
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);
        ui.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void CursorShapeUpdatesDoNotReleaseRelativePointerCapture()
    {
        var (input, window, ui) = CreateManager();
        var leaf = new TestNode { Cursor = CursorShape.Hand };
        OpenScene(ui, new GameMenu(leaf)
        {
            InputContext = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Preserve)
        });
        input.Start();
        Assert.True(input.TryCapturePointer());

        leaf.Cursor = CursorShape.Wait;

        Assert.Equal(CursorShape.Wait, window.CursorShape);
        Assert.Equal(CursorState.Disabled, window.CursorState);
        Assert.True(input.IsPointerCaptured);
        input.ReleasePointer();
        Assert.Equal(CursorShape.Wait, window.CursorShape);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void ReentrantCursorNotificationCannotRestoreThePreviousScenesShape()
    {
        var (input, window, ui) = CreateManager();
        var first = new TestNode { Cursor = CursorShape.Hand };
        var firstScene = new GameMenu(first);
        var secondScene = new GameMenu(new TestNode { Cursor = CursorShape.Crosshair });
        firstScene.PointerCursorChanged += (_, _) =>
        {
            if (firstScene.PointerCursor == CursorShape.Wait)
                ui.Open(secondScene);
        };
        OpenScene(ui, firstScene);
        input.Start();

        first.Cursor = CursorShape.Wait;
        ui.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(secondScene, ui.CurrentMenu);
        Assert.Equal(CursorShape.Crosshair, window.CursorShape);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void EscapeDismissesOnlyTheFocusedPopupBeforeStartingThePauseAction()
    {
        var pause = BuiltinInputActions.TogglePause;
        var (input, window, ui) = CreateManager(("pangu:toggle_pause", pause));
        var owner = new Button();
        OpenScene(ui, new GameMenu(owner));
        var pauseStarts = 0;
        input.RegisterHandler(pause, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                pauseStarts++;
            return InputHandling.Handled;
        });
        input.Start();
        var option = new Button();
        var popup = new Popup { Content = option };
        ui.Windows.OpenPopup(popup, owner);

        window.RaiseKeyDown(new KeyEventArgs(Key.Escape, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.Escape, KeyAction.Release, KeyModifiers.None));

        Assert.True(popup.IsOpen);
        Assert.Equal(1, pauseStarts);

        Assert.True(option.Focus());
        window.RaiseKeyDown(new KeyEventArgs(Key.Escape, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.Escape, KeyAction.Release, KeyModifiers.None));

        Assert.False(popup.IsOpen);
        Assert.Equal(1, pauseStarts);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void WindowFocusLossClosesPopupWithoutRestoringPageFocus()
    {
        var (input, window, ui) = CreateManager();
        var editor = new Button();
        var page = new GameMenu(editor);
        OpenScene(ui, page);
        input.Start();
        Assert.True(editor.Focus());
        var popup = new Popup { Content = new Button() };
        ui.Windows.OpenPopup(popup, editor);
        popup.Focus();
        var restored = false;
        editor.GotFocus += (_, _) => restored = true;

        window.RaiseFocusChanged(false);

        Assert.False(popup.IsOpen);
        Assert.Null(page.FocusedElement);
        Assert.False(restored);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegularWindowReceivesInputWithoutAMainWindow(bool useMenuType)
    {
        var gameContext = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button, [InputBinding.Button("default", gameContext, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var gamePresses = 0;
        input.RegisterHandler(action, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                gamePresses++;
            return InputHandling.Handled;
        });
        using var context = input.ActivateContext(gameContext);
        input.Start();
        Assert.True(input.TryCapturePointer());
        var editor = new TestNode { Focusable = true };
        var tool = useMenuType
            ? new GameMenu(editor)
            {
                FillSurface = false,
                InputContext = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Preserve)
            }
            : new Window(editor);
        tool.X = 15;
        tool.Y = 20;
        tool.Width = 45;
        tool.Height = 30;
        var receivedText = string.Empty;
        editor.TextInput += (_, args) => receivedText += args.Text;
        ui.Windows.Show(tool);
        Assert.False(input.IsPointerCaptured);
        ui.UpdateFrame(new Size(100, 100), 0);
        Assert.True(editor.Focus());

        window.RaiseTextInput("test");
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None));

        Assert.Equal("test", receivedText);
        Assert.Equal(0, gamePresses);

        ui.Windows.Close(tool);
        Assert.True(input.IsPointerCaptured);
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None));

        Assert.Equal(1, gamePresses);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void RelativeGameInputCannotHoverOrReactivateAnUnfocusedTool()
    {
        var (input, window, ui) = CreateManager();
        input.Start();
        Assert.True(input.TryCapturePointer());
        var button = new Button();
        var tool = new Window(button) { Width = 40, Height = 30 };
        tool.Show();
        ui.UpdateFrame(new Size(100, 100), 0);
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 80, 80));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 80, 80));
        Assert.True(input.IsPointerCaptured);

        window.RaiseMouseMove(new MouseMoveEventArgs(10, 10));
        Assert.False(button.IsHovered);
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 10, 10));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 10, 10));
        Assert.Null(ui.Windows.FocusedWindow);
        Assert.True(input.IsPointerCaptured);

        input.ReleasePointer();
        Assert.True(button.IsHovered);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void StartControlsWindowSubscriptionsAndDestroyIsIdempotent()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var contextToken = input.ActivateContext(game);
        var calls = 0;
        input.RegisterHandler(action, _ =>
        {
            calls++;
            return InputHandling.Handled;
        });

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None));
        Assert.Throws<InvalidOperationException>(input.Start);
        input.Destroy();
        input.Destroy();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(2, calls);
        ui.Destroy();
    }

    [Fact]
    public void StartFreezesHandlerRegistrationAfterContextsAreActivated()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var contextToken = input.ActivateContext(game);
        var calls = 0;
        input.RegisterHandler(action, _ =>
        {
            calls++;
            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(1, calls);
        Assert.Throws<InvalidOperationException>(() =>
            input.RegisterHandler(action, _ => InputHandling.Pass));

        input.Destroy();
        Assert.Throws<ObjectDisposedException>(() =>
            input.RegisterHandler(action, _ => InputHandling.Pass));
        ui.Destroy();
    }

    [Fact]
    public void DestroyCompletesManagerCleanupWhenStoppedHandlerThrows()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var contextToken = input.ActivateContext(game);
        input.RegisterHandler(action, args =>
        {
            if (args.Phase == InputActionPhase.Stopped)
                throw new InvalidOperationException("stop failed");
            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Throws<InvalidOperationException>(input.Destroy);
        Assert.Throws<ObjectDisposedException>(() => input.GetValue(action));
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void HandledUiKeyDoesNotReachGameAction()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        leaf.KeyDown += (_, args) => args.Handled = true;
        using var contextToken = input.ActivateContext(game);
        var calls = 0;
        input.RegisterHandler(action, _ =>
        {
            calls++;
            return InputHandling.Handled;
        });
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(0, calls);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void HandledUiKeyUpStillReleasesActiveAction()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        leaf.KeyUp += (_, args) => args.Handled = true;
        using var contextToken = input.ActivateContext(game);
        var phases = new List<InputActionPhase>();
        input.RegisterHandler(action, args =>
        {
            phases.Add(args.Phase);
            return InputHandling.Handled;
        });
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None));

        Assert.Equal([InputActionPhase.Started, InputActionPhase.Stopped], phases);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void PointerCoordinatesUseFramebufferScale()
    {
        var (input, window, ui) = CreateManager();
        window.Size = new Vector2D<int>(100, 50);
        window.SetFramebufferSize(new Vector2D<int>(200, 150));
        var leaf = new TestNode();
        OpenScene(ui, new GameMenu(leaf), new Size(200, 150));
        Point? position = null;
        leaf.PointerMoved += (_, args) => position = args.WindowPosition;
        input.Start();

        window.RaiseMouseMove(new MouseMoveEventArgs(25, 10));

        Assert.Equal(new Point(50, 30), position);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void TextInputAndKeyRepeatPreserveUiAndActionContracts()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.Left)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var contextToken = input.ActivateContext(game);
        var actionCalls = 0;
        input.RegisterHandler(action, _ =>
        {
            actionCalls++;
            return InputHandling.Handled;
        });
        var firstLeaf = new TestNode { Focusable = true };
        var first = new GameMenu(firstLeaf)
        {
            InputContext = new InputContext(InputScope.Ui)
        };
        OpenScene(ui, first);
        Assert.True(firstLeaf.Focus());
        UiKeyEventArgs? keyDown = null;
        UiKeyEventArgs? keyUp = null;
        var texts = new List<string>();
        firstLeaf.KeyDown += (_, args) => keyDown = args;
        firstLeaf.KeyUp += (_, args) => keyUp = args;
        firstLeaf.TextInput += (_, args) => texts.Add(args.Text);
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(Key.Left, KeyAction.Press, KeyModifiers.Control)
        {
            IsRepeat = true
        });
        window.RaiseKeyUp(new KeyEventArgs(Key.Left, KeyAction.Release, KeyModifiers.Control)
        {
            IsRepeat = true
        });
        window.RaiseTextInput("A\U0001F600中");

        Assert.True(Assert.IsType<UiKeyEventArgs>(keyDown).IsRepeat);
        Assert.True(Assert.IsType<UiKeyEventArgs>(keyUp).IsRepeat);
        Assert.Equal(0, actionCalls);
        Assert.Equal(["A\U0001F600中"], texts);
        input.Destroy();
        window.RaiseTextInput("ignored");
        Assert.Equal(["A\U0001F600中"], texts);
        ui.Destroy();
    }

    [Fact]
    public void OpeningInputSuppressesHeldTriggerTextButAllowsNextKeyText()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.Slash)]);
        var (input, window, ui) = CreateManager(("test:open", action));
        using var contextToken = input.ActivateContext(game);
        var editor = new TextBox { Text = "/" };
        input.RegisterHandler(action, args =>
        {
            if (args.Phase != InputActionPhase.Started)
                return InputHandling.Pass;

            ui.Open(new GameMenu(editor));
            editor.Focus();
            return InputHandling.Handled;
        });
        input.Start();

        input.BeginEventPump();
        window.RaiseKeyDown(new KeyEventArgs(Key.Slash, KeyAction.Press, KeyModifiers.None));
        window.RaiseTextInput("/");
        input.EndEventPump();
        Assert.Equal("/", editor.Text);

        input.BeginEventPump();
        window.RaiseKeyDown(new KeyEventArgs(Key.Slash, KeyAction.Press, KeyModifiers.None)
        {
            IsRepeat = true
        });
        window.RaiseTextInput("/");
        input.EndEventPump();
        Assert.Equal("/", editor.Text);

        window.RaiseKeyDown(new KeyEventArgs(Key.A, KeyAction.Press, KeyModifiers.None));
        window.RaiseTextInput("a");
        Assert.Equal("/a", editor.Text);

        window.RaiseKeyUp(new KeyEventArgs(Key.Slash, KeyAction.Release, KeyModifiers.None));
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void CapturedPointerUsesFirstPositionAsBaseline()
    {
        var game = new InputContext(InputScope.Game);
        var look = new InputAction(InputValueType.Axis2D,
        [
            InputBinding.Axis2D(
                "default",
                game,
                InputSource.MouseMove,
                new Vector2D<double>(1, 1))
        ]);
        var (input, window, ui) = CreateManager(("test:look", look));
        using var contextToken = input.ActivateContext(game);
        var deltas = new List<Vector2D<double>>();
        input.RegisterHandler(look, args =>
        {
            deltas.Add(args.Value.Axis2D);
            return InputHandling.Handled;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());

        window.RaiseMouseMove(new MouseMoveEventArgs(10, 20));
        window.RaiseMouseMove(new MouseMoveEventArgs(14, 18));

        Assert.Equal([new Vector2D<double>(4, -2)], deltas);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void HandledUiModifierChangeStillStopsMismatchedExactContribution()
    {
        var game = new InputContext(InputScope.Game);
        var move = new InputAction(InputValueType.Axis1D,
            [InputBinding.Axis1D("shift", game, Key.W, 1, KeyModifiers.Shift)]);
        var control = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.ControlLeft)]);
        var (input, window, ui) = CreateManager(
            ("test:move", move),
            ("test:control", control));
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        leaf.KeyDown += (_, args) =>
        {
            if (args.Key == Key.ControlLeft)
                args.Handled = true;
        };
        using var contextToken = input.ActivateContext(game);
        var movePhases = new List<InputActionPhase>();
        var controlCalls = 0;
        input.RegisterHandler(move, args =>
        {
            movePhases.Add(args.Phase);
            return InputHandling.Handled;
        });
        input.RegisterHandler(control, _ =>
        {
            controlCalls++;
            return InputHandling.Handled;
        });
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(
            Key.ShiftLeft,
            KeyAction.Press,
            KeyModifiers.Shift));
        window.RaiseKeyDown(new KeyEventArgs(
            Key.W,
            KeyAction.Press,
            KeyModifiers.Shift));
        window.RaiseKeyDown(new KeyEventArgs(
            Key.ControlLeft,
            KeyAction.Press,
            KeyModifiers.Shift | KeyModifiers.Control));

        Assert.Equal([InputActionPhase.Started, InputActionPhase.Stopped], movePhases);
        Assert.Equal(0, controlCalls);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedSuspendRestoresOnlyAfterFinalTokenEnds(bool sameContext)
    {
        var first = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var second = sameContext
            ? first
            : new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var (input, _, ui) = CreateManager();
        input.Start();
        Assert.True(input.TryCapturePointer());

        var firstToken = input.ActivateContext(first);
        var secondToken = input.ActivateContext(second);
        Assert.False(input.IsPointerCaptured);
        firstToken.Dispose();
        Assert.False(input.IsPointerCaptured);
        secondToken.Dispose();

        Assert.True(input.IsPointerCaptured);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void FocusLossCancelsSuspendRestoreAndUiState()
    {
        var game = new InputContext(InputScope.Game);
        var suspend = new InputContext(InputScope.Ui, pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var control = new TestControl { Focusable = true };
        OpenScene(ui, new GameMenu(control) { InputContext = new InputContext(InputScope.Ui) });
        using var gameToken = input.ActivateContext(game);
        var phases = new List<InputActionPhase>();
        input.RegisterHandler(action, args =>
        {
            phases.Add(args.Phase);
            return InputHandling.Handled;
        });
        input.Start();
        window.RaiseMouseMove(new MouseMoveEventArgs(5, 5));
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 5, 5));
        Assert.True(input.TryCapturePointer());
        var token = input.ActivateContext(suspend);
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        window.RaiseFocusChanged(false);
        token.Dispose();
        window.RaiseFocusChanged(true);

        Assert.False(input.IsPointerCaptured);
        Assert.False(control.IsFocused);
        Assert.False(control.IsPressed);
        Assert.False(control.IsHovered);
        Assert.Equal([InputActionPhase.Started, InputActionPhase.Stopped], phases);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void BuiltinBindingsMoveCaptureThenBreak()
    {
        var actions = new Registry<InputAction>(RegistryKeys.InputAction);
        var contexts = new Registry<InputContext>(RegistryKeys.InputContext);
        BuiltinInputActions.Register(actions);
        BuiltinInputContexts.Register(contexts);
        actions.Freeze();
        contexts.Freeze();
        var map = InputBindingMap.CreateFromRegistries(actions, contexts);
        var window = new TestWindow
        {
            Size = new Vector2D<int>(100, 100),
            CursorState = CursorState.Normal
        };
        var ui = new UIManager();
        var input = new InputManager(window, ui, map);
        using var game = input.ActivateContext(BuiltinInputContexts.Game);
        var breaks = 0;
        input.RegisterHandler(BuiltinInputActions.CapturePointer, args =>
        {
            if (args.Phase != InputActionPhase.Started || input.IsPointerCaptured)
                return InputHandling.Pass;
            return input.TryCapturePointer() ? InputHandling.Handled : InputHandling.Pass;
        });
        input.RegisterHandler(BuiltinInputActions.Attack, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                breaks++;
            return InputHandling.Handled;
        });
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(new Vector2D<double>(0, 1), input.GetValue(BuiltinInputActions.Move).Axis2D);
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 10, 20));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 10, 20));
        Assert.True(input.IsPointerCaptured);
        Assert.Equal(0, breaks);
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 10, 20));

        Assert.Equal(1, breaks);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void OpeningSceneUsesDefaultUiContext()
    {
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", BuiltinInputContexts.Ui, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        OpenScene(ui, new GameMenu());
        var calls = 0;
        input.RegisterHandler(action, _ =>
        {
            calls++;
            return InputHandling.Handled;
        });
        input.Start();

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(1, calls);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneContextUsesItsOwnActionsAndPointerPolicy(bool externalOwner)
    {
        var context = new InputContext(
            InputScope.Ui,
            pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", context, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var calls = 0;
        InputContext? receivedContext = null;
        input.RegisterHandler(action, args =>
        {
            calls++;
            receivedContext = args.Context;
            return InputHandling.Handled;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());
        using var externalToken = externalOwner ? input.ActivateContext(context) : null;
        OpenScene(ui, new GameMenu { InputContext = context });
        Assert.False(input.IsPointerCaptured);

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(1, calls);
        Assert.Same(context, receivedContext);
        ui.Close();
        Assert.Equal(!externalOwner, input.IsPointerCaptured);
        externalToken?.Dispose();
        Assert.True(input.IsPointerCaptured);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void PauseMenuKeepsGameInputSuspendedWhenClickedBeforeItsFirstLayout()
    {
        var (input, window, ui) = CreateManager(("test:move", BuiltinInputActions.Move));
        using var gameToken = input.ActivateContext(BuiltinInputContexts.Game);
        var calls = 0;
        input.RegisterHandler(BuiltinInputActions.Move, _ =>
        {
            calls++;
            return InputHandling.Handled;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());
        ui.UpdateFrame(new Size(100, 100), 0);
        ui.Open(new PauseMenu());

        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 5, 5));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 5, 5));
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));

        Assert.False(input.IsPointerCaptured);
        Assert.Same(ui.CurrentMenu, ui.Windows.FocusedWindow);
        Assert.Equal(0, calls);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneActivationFollowsQueuedSceneNotifications(bool closeCurrent)
    {
        var firstContext = new InputContext(InputScope.Ui);
        var secondContext = new InputContext(InputScope.Ui);
        var thirdContext = new InputContext(InputScope.Ui);
        var firstAction = new InputAction(InputValueType.Button,
            [InputBinding.Button("first", firstContext, Key.E)]);
        var secondAction = new InputAction(InputValueType.Button,
            [InputBinding.Button("second", secondContext, Key.F)]);
        var thirdAction = new InputAction(InputValueType.Button,
            [InputBinding.Button("third", thirdContext, Key.F)]);
        var (input, window, ui) = CreateManager(
            ("test:first", firstAction),
            ("test:second", secondAction),
            ("test:third", thirdAction));
        var routes = new List<string>();
        var replacement = new GameMenu { InputContext = thirdContext };
        var replaced = false;
        input.RegisterHandler(firstAction, args =>
        {
            if (args.Phase == InputActionPhase.Stopped && !replaced)
            {
                replaced = true;
                ui.Open(replacement);
            }

            return InputHandling.Pass;
        });
        input.RegisterHandler(secondAction, _ =>
        {
            routes.Add("second");
            return InputHandling.Handled;
        });
        input.RegisterHandler(thirdAction, _ =>
        {
            routes.Add("third");
            return InputHandling.Handled;
        });
        input.Start();
        var observedContexts = new List<InputContext?>();
        ui.CurrentMenuChanged += (_, current) =>
        {
            Assert.Same(current, ui.CurrentMenu);
            observedContexts.Add(current?.InputContext);
        };
        OpenScene(ui, new GameMenu { InputContext = firstContext });
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        if (closeCurrent)
            ui.Close();
        else
            ui.Open(new GameMenu { InputContext = secondContext });
        window.RaiseKeyDown(new KeyEventArgs(Key.F, KeyAction.Press, KeyModifiers.None));

        InputContext?[] expectedContexts = closeCurrent
            ? [firstContext, null, thirdContext]
            : [firstContext, secondContext, thirdContext];
        Assert.Equal(expectedContexts, observedContexts);
        Assert.Equal(["third"], routes);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void SceneTransitionFailureStillAllowsManagerCleanup()
    {
        var firstContext = new InputContext(InputScope.Ui);
        var secondContext = new InputContext(InputScope.Ui,
            pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var firstAction = new InputAction(InputValueType.Button,
            [InputBinding.Button("first", firstContext, Key.E)]);
        var (input, window, ui) = CreateManager(("test:first", firstAction));
        var expected = new InvalidOperationException("stop failed");
        input.RegisterHandler(firstAction, args =>
        {
            if (args.Phase == InputActionPhase.Stopped)
                throw expected;
            return InputHandling.Pass;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());
        OpenScene(ui, new GameMenu { InputContext = firstContext });
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            ui.Open(new GameMenu { InputContext = secondContext })));

        input.Destroy();
        Assert.Equal(CursorState.Normal, window.CursorState);
        Assert.Throws<ObjectDisposedException>(() => input.GetValue(firstAction));
        ui.Destroy();
    }

    [Fact]
    public void FocusLossStopsBeforePointerAndUiCleanupWhenStoppedHandlerThrows()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var control = new TestControl { Focusable = true };
        OpenScene(ui, new GameMenu(control) { InputContext = new InputContext(InputScope.Ui) });
        var expected = new InvalidOperationException("stop failed");
        var starts = 0;
        input.RegisterHandler(action, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                starts++;
            if (args.Phase == InputActionPhase.Stopped)
                throw expected;
            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseMouseMove(new MouseMoveEventArgs(5, 5));
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 5, 5));
        Assert.True(control.IsFocused);
        Assert.True(control.IsPressed);
        Assert.True(control.IsHovered);
        Assert.True(input.TryCapturePointer());
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => window.RaiseFocusChanged(false)));

        Assert.True(input.IsPointerCaptured);
        Assert.Equal(CursorState.Disabled, window.CursorState);
        Assert.True(control.IsFocused);
        Assert.True(control.IsPressed);
        Assert.True(control.IsHovered);
        Assert.Equal(InputActionValue.Zero, input.GetValue(action));
        Assert.Equal(1, starts);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void ContextReleaseFailureStillRestoresPointer()
    {
        var modal = new InputContext(InputScope.Ui,
            captureMask: InputCaptureMask.All,
            pointerCapturePolicy: PointerCapturePolicy.Suspend);
        var modalAction = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", modal, Key.E)]);
        var (input, window, ui) = CreateManager(("test:modal", modalAction));
        var expected = new InvalidOperationException("stop failed");
        input.RegisterHandler(modalAction, args =>
        {
            if (args.Phase == InputActionPhase.Stopped)
                throw expected;
            return InputHandling.Pass;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());
        var token = input.ActivateContext(modal);
        Assert.False(input.IsPointerCaptured);
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(token.Dispose));

        Assert.True(input.IsPointerCaptured);
        Assert.Equal(InputActionValue.Zero, input.GetValue(modalAction));
        input.Destroy();
        Assert.Equal(CursorState.Normal, window.CursorState);
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NonCapturingSceneChangeKeepsMovementAndStopsCurrentPropagation(bool externalOwner)
    {
        var game = new InputContext(InputScope.Game);
        var sceneContext = new InputContext(InputScope.Ui);
        var move = new InputAction(InputValueType.Axis1D, [InputBinding.Axis1D("default", game, Key.W, 1)]);
        var open = new InputAction(InputValueType.Button, [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:move", move), ("test:open", open));
        using var gameToken = input.ActivateContext(game);
        using var externalToken = externalOwner ? input.ActivateContext(sceneContext) : null;
        var secondHandlerCalls = 0;
        input.RegisterHandler(open, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                ui.Open(new GameMenu { InputContext = sceneContext });
            return InputHandling.Pass;
        }, priority: 1);
        input.RegisterHandler(open, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                secondHandlerCalls++;
            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(1, input.GetValue(move).Axis1D);

        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Equal(0, secondHandlerCalls);
        Assert.Equal(1, input.GetValue(move).Axis1D);
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(1, input.GetValue(move).Axis1D);
        ui.Close();
        Assert.Equal(1, input.GetValue(move).Axis1D);
        window.RaiseKeyUp(new KeyEventArgs(Key.W, KeyAction.Release, KeyModifiers.None));
        Assert.Equal(InputActionValue.Zero, input.GetValue(move));
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(1, input.GetValue(move).Axis1D);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void LookIsImmediateLocallyAndCoalescedUntilAnUpdateOrClick()
    {
        var (input, window, ui) = CreateManager(("test:look", BuiltinInputActions.Look),
            ("test:attack", BuiltinInputActions.Attack), ("test:use", BuiltinInputActions.Use));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.RegisterHandler(BuiltinInputActions.Attack, game.HandleAttack);
        input.RegisterHandler(BuiltinInputActions.Use, game.HandleUse);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(0.0000001f, 0));
        Assert.True(game.Camera.Yaw > 0);
        game.Update();
        Assert.Empty(ReceiveRequests(connection));
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(50, 25));
        Assert.Equal((4d, -2d), (game.Camera.Yaw, game.Camera.Pitch));
        Assert.Empty(ReceiveRequests(connection));
        game.Update();
        Assert.Equal(new PlayerInputPacket(Look: PlayerLook.FromAngles(4, -2)),
            Assert.Single(ReceiveRequests(connection)));

        window.RaiseMouseMove(new MouseMoveEventArgs(75, 25));
        Click(MouseButton.Right);
        window.RaiseMouseMove(new MouseMoveEventArgs(100, 25));
        Click(MouseButton.Left);
        Click(MouseButton.Left);
        var attack = new PlayerInputPacket(Look: PlayerLook.FromAngles(8, -2), Action: InteractionAction.Attack);
        Assert.Equal<ServerboundPacket>([
            new PlayerInputPacket(Look: PlayerLook.FromAngles(6, -2), Action: InteractionAction.Use),
            attack, attack
        ], ReceiveRequests(connection));
        game.Update();
        Assert.Empty(ReceiveRequests(connection));
        DestroyPlayingGame(game, input, ui);

        void Click(MouseButton button)
        {
            window.RaiseMouseDown(new MouseClickEventArgs(button, 0, 0));
            window.RaiseMouseUp(new MouseClickEventArgs(button, 0, 0));
        }
    }

    [Fact]
    public void TeleportConfirmsBeforeResubmittingHeldMovementWithTheNewLook()
    {
        var (input, window, ui) = CreateManager(("test:move", BuiltinInputActions.Move),
            ("test:look", BuiltinInputActions.Look));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(BuiltinInputActions.Move, game.HandleMove);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Single(ReceiveRequests(connection));
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));

        var positionOnly = new EntityTeleportPacket(1, new(1, 2, 3));
        positionOnly.Type.Handle(game, positionOnly);
        Assert.Equal(2, game.Camera.Yaw);
        Assert.Empty(ReceiveRequests(connection));

        var look = PlayerLook.FromAngles(90.1, -30);
        var packet = new EntityTeleportPacket(1, new(4, 5, 6), look, 7);
        packet.Type.Handle(game, packet);
        Assert.Equal((look.Yaw, look.Pitch), (game.Camera.Yaw, game.Camera.Pitch));
        window.RaiseKeyUp(new KeyEventArgs(Key.W, KeyAction.Release, KeyModifiers.None));
        Assert.Equal<ServerboundPacket>([
            new TeleportConfirmPacket(7),
            new PlayerInputPacket(PlayerMove.FromAxes(1, 0), look),
            new PlayerInputPacket(new PlayerMove())
        ], ReceiveRequests(connection));
        game.Update();
        Assert.Empty(ReceiveRequests(connection));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void RejectedTeleportConfirmationUpdatesTheCameraWithoutResubmittingInput()
    {
        var (input, _, ui) = CreateManager(("test:move", BuiltinInputActions.Move));
        var connection = new RejectingTeleportConfirmConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.Start();
        var look = PlayerLook.FromAngles(90, -30);
        var packet = new EntityTeleportPacket(1, new(4, 5, 6), look, 7);

        packet.Type.Handle(game, packet);

        Assert.Equal((look.Yaw, look.Pitch), (game.Camera.Yaw, game.Camera.Pitch));
        Assert.Equal(new TeleportConfirmPacket(7), Assert.Single(connection.Attempts));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void MovementFlushesPendingLookAndFullInputCanResubmitAnUnchangedState()
    {
        var (input, window, ui) = CreateManager(("test:move", BuiltinInputActions.Move),
            ("test:look", BuiltinInputActions.Look));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(BuiltinInputActions.Move, game.HandleMove);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        window.RaiseMouseMove(new MouseMoveEventArgs(50, 0));
        window.RaiseKeyUp(new KeyEventArgs(Key.W, KeyAction.Release, KeyModifiers.None));
        Assert.Equal<ServerboundPacket>([
            new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(2, 0)),
            new PlayerInputPacket(new PlayerMove(), PlayerLook.FromAngles(4, 0))
        ], ReceiveRequests(connection));
        game.Update();
        Assert.Empty(ReceiveRequests(connection));
        Assert.True(game.TrySubmitFullInput());
        Assert.Equal(new PlayerInputPacket(new PlayerMove(), PlayerLook.FromAngles(4, 0)),
            Assert.Single(ReceiveRequests(connection)));
        DestroyPlayingGame(game, input, ui);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingWorldDoesNotSubmitOldMovementOnTheFirstClick(bool sharedContext)
    {
        var (input, window, ui) = CreateManager(("test:move", BuiltinInputActions.Move),
            ("test:look", BuiltinInputActions.Look), ("test:use", BuiltinInputActions.Use),
            ("test:capture", BuiltinInputActions.CapturePointer));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        using var other = sharedContext ? input.ActivateContext(BuiltinInputContexts.Game) : null;
        input.RegisterHandler(BuiltinInputActions.Move, game.HandleMove);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.RegisterHandler(BuiltinInputActions.Use, game.HandleUse);
        input.RegisterHandler(BuiltinInputActions.CapturePointer, game.HandleCapturePointer);
        input.Start();
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 0, 0));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 0, 0));
        Assert.True(input.IsPointerCaptured);
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Single(ReceiveRequests(connection));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));

        var next = new InitialWorldStatePacket(1, 1, 0.05, 13, TestEntities.Player(2, yaw: 90));
        game.InitializeWorld(next);
        Assert.False(input.IsPointerCaptured);
        game.ActivateWorldInput(next.TeleportId);
        var status = Assert.IsType<StatusMenu>(ui.CurrentMenu);
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Right, 0, 0));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Right, 0, 0));
        Assert.False(game.TrySubmitFullInput());
        game.Update();
        Assert.Equal(new TeleportConfirmPacket(13), Assert.Single(ReceiveRequests(connection)));
        game.ApplyWorldUpdate(new WorldUpdatePacket(1, [], [], [], []), 0);
        game.OnEntryFrameEnded(status, presented: false);
        Assert.Same(status, ui.CurrentMenu);
        Assert.True(game.HasEntryData);
        Assert.False(game.TrySubmitFullInput());
        game.OnEntryFrameEnded(status, presented: true);
        Assert.Null(ui.CurrentMenu);
        Assert.Empty(ReceiveRequests(connection));
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Right, 0, 0));
        window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Right, 0, 0));
        var look = PlayerLook.FromAngles(90, 0);
        Assert.Equal(new PlayerInputPacket(Look: look, Action: InteractionAction.Use),
            Assert.Single(ReceiveRequests(connection)));
        window.RaiseKeyDown(new KeyEventArgs(Key.D, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(new PlayerInputPacket(PlayerMove.FromAxes(0, 1), look),
            Assert.Single(ReceiveRequests(connection)));

        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 10, 20));
        Assert.True(input.IsPointerCaptured);
        window.RaiseMouseMove(new MouseMoveEventArgs(35, 45));
        game.Update();
        Assert.Equal(new PlayerInputPacket(Look: PlayerLook.FromAngles(92, -2)),
            Assert.Single(ReceiveRequests(connection)));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void PendingViewPrecedesChatAndNormalShutdown()
    {
        var (input, window, ui) = CreateManager(("test:look", BuiltinInputActions.Look));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));
        Assert.True(game.TrySubmitChat("/tp 0 0 0"));
        window.RaiseMouseMove(new MouseMoveEventArgs(50, 0));
        game.RequestClose();
        Assert.Equal<ServerboundPacket>([
            new PlayerInputPacket(Look: PlayerLook.FromAngles(2, 0)),
            new ChatInputPacket("/tp 0 0 0"),
            new PlayerInputPacket(Look: PlayerLook.FromAngles(4, 0))
        ], ReceiveRequests(connection));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void PausedIntegratedServerAcceptsLookUntilAMenuTakesThePointer()
    {
        var (input, window, ui) = CreateManager(("test:look", BuiltinInputActions.Look));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        var server = new ServerEngine(false) { IsPaused = true };
        var serverProperty = typeof(ClientGame).GetProperty(nameof(ClientGame.IntegratedServer),
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        serverProperty.SetValue(game, server);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 25));
        Assert.Equal((2d, -2d), (game.Camera.Yaw, game.Camera.Pitch));
        Assert.Empty(ReceiveRequests(connection));
        game.Update();
        Assert.Equal(new PlayerInputPacket(Look: PlayerLook.FromAngles(2, -2)),
            Assert.Single(ReceiveRequests(connection)));

        ui.Open(new PauseMenu());
        Assert.False(input.IsPointerCaptured);
        window.RaiseMouseMove(new MouseMoveEventArgs(50, 0));
        game.Update();
        Assert.Equal((2d, -2d), (game.Camera.Yaw, game.Camera.Pitch));
        Assert.Empty(ReceiveRequests(connection));

        ui.Close();
        server.IsPaused = false;
        game.Update();
        Assert.Empty(ReceiveRequests(connection));

        serverProperty.SetValue(game, null);
        DestroyPlayingGame(game, input, ui);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GameUsesMovementRemainingAfterInputInvalidation(bool loseFocus)
    {
        var action = BuiltinInputActions.Move;
        var (input, window, ui) = CreateManager(("test:move", action), ("test:look", BuiltinInputActions.Look));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(action, game.HandleMove);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(new PlayerInputPacket(PlayerMove.FromAxes(1, 0), new PlayerLook()),
            Assert.Single(ReceiveRequests(connection)));
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));

        if (loseFocus)
            window.RaiseFocusChanged(false);
        else
            ui.Open(new GameMenu { PausesGame = false, InputContext = new InputContext(InputScope.Ui) });

        var expected = new PlayerInputPacket(loseFocus ? new PlayerMove() : null, PlayerLook.FromAngles(2, 0));
        Assert.Equal(expected, Assert.Single(ReceiveRequests(connection)));
        game.Update();
        Assert.Empty(ReceiveRequests(connection));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void OpeningPauseMenuSubmitsStopAndClosingDoesNotReplayHeldInput()
    {
        var action = BuiltinInputActions.Move;
        var (input, window, ui) = CreateManager(("test:move", action));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection, 42, 12);
        input.RegisterHandler(action, game.HandleMove);
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        var forward = new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(42, 12));
        Assert.Equal(forward, Assert.Single(ReceiveRequests(connection)));

        ui.Open(new PauseMenu());
        Assert.Equal(new PlayerInputPacket(new PlayerMove()), Assert.Single(ReceiveRequests(connection)));
        ui.Close();
        Assert.Equal(0d, input.GetValue(action).Axis2D.Y);
        Assert.Empty(ReceiveRequests(connection));

        window.RaiseKeyUp(new KeyEventArgs(Key.W, KeyAction.Release, KeyModifiers.None));
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(forward, Assert.Single(ReceiveRequests(connection)));
        DestroyPlayingGame(game, input, ui);
    }

    [Fact]
    public void InstantMovementSampleDoesNotSubmitMovementOrFlushPendingLook()
    {
        var action = BuiltinInputActions.Move;
        var (input, window, ui) = CreateManager(("test:move", action), ("test:look", BuiltinInputActions.Look));
        input.Bindings.SetBinding(ResourceKey.Parse("test:move/forward"), InputSource.MouseWheel, KeyModifiers.None);
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection);
        input.RegisterHandler(action, game.HandleMove);
        input.RegisterHandler(BuiltinInputActions.Look, game.HandleLook);
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseMouseMove(new MouseMoveEventArgs(0, 0));
        window.RaiseMouseMove(new MouseMoveEventArgs(25, 0));

        window.RaiseScroll(new ScrollEventArgs(0, 1));

        Assert.Empty(ReceiveRequests(connection));
        game.Update();
        Assert.Equal(new PlayerInputPacket(Look: PlayerLook.FromAngles(2, 0)),
            Assert.Single(ReceiveRequests(connection)));
        DestroyPlayingGame(game, input, ui);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingGameOrConnectionStopsInputInvalidationSubmissions(bool closeConnection)
    {
        var action = BuiltinInputActions.Move;
        var (input, window, ui) = CreateManager(("test:move", action));
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection, 42, 12);
        input.RegisterHandler(action, game.HandleMove);
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        Assert.NotEmpty(ReceiveRequests(connection));

        if (closeConnection)
            connection.Complete(new InvalidOperationException("Input must not be sent after the connection closes."));
        else
            game.RequestClose();
        ui.Open(new StatusMenu("关闭游戏", "正在关闭游戏"));
        window.RaiseFocusChanged(false);

        Assert.Empty(ReceiveRequests(connection));
        if (!closeConnection)
            Assert.False(game.IsPlaying);
        DestroyPlayingGame(game, input, ui);
    }

    private static ClientGame CreatePlayingGame(InputManager input, UIManager ui, IClientConnection connection,
        double yaw = 0, double pitch = 0, ClientEngine? engine = null)
    {
        engine ??= ClientGameTests.CreateEngine();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Input))!.SetValue(engine, input);
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
        var game = new ClientGame(engine, "Player");
        ClientGameTests.AttachConnection(game, connection);
        game.InitializeWorld(new InitialWorldStatePacket(0, 0, 0.05, 0,
            TestEntities.Player(1, yaw: yaw, pitch: pitch)));
        game.ActivateWorldInput(0);
        return game;
    }

    private static void DestroyPlayingGame(ClientGame game, InputManager input, UIManager ui)
    {
        game.DeactivateWorldInput();
        game.World.Destroy();
        input.Destroy();
        ui.Destroy();
    }

    private static List<ServerboundPacket> ReceiveRequests(IServerConnection connection)
    {
        List<ServerboundPacket> packets = [];
        while (connection.TryReceive(out var packet))
            packets.Add(packet);
        return packets;
    }

    private sealed class RejectingTeleportConfirmConnection : IClientConnection
    {
        internal List<ServerboundPacket> Attempts { get; } = [];
        public bool IsClosed => false;
        public ConnectionStatistics Statistics => throw new NotSupportedException();

        public bool TrySend(ServerboundPacket packet)
        {
            Attempts.Add(packet);
            return packet is not TeleportConfirmPacket;
        }

        public bool TryReceive([NotNullWhen(true)] out ClientboundPacket? packet) => throw new NotSupportedException();
        public ClientboundPacket WaitForPacket(TimeSpan? timeout = null) => throw new NotSupportedException();

        public ValueTask<ClientboundPacket> WaitForPacketAsync(TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Close() => throw new NotSupportedException();
    }

    [Fact]
    public void ReplacingSceneWithSameContextCancelsOnlySceneState()
    {
        var game = new InputContext(InputScope.Game);
        var sceneContext = new InputContext(InputScope.Ui);
        var move = new InputAction(InputValueType.Axis1D,
            [InputBinding.Axis1D("default", game, Key.W, 1)]);
        var select = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", sceneContext, Key.E)]);
        var (input, window, ui) = CreateManager(("test:move", move), ("test:select", select));
        using var gameToken = input.ActivateContext(game);
        using var externalToken = input.ActivateContext(sceneContext);
        var events = new List<InputActionEvent>();
        input.RegisterHandler(select, args =>
        {
            events.Add(args);
            return InputHandling.Pass;
        });
        input.Start();
        ui.Open(new GameMenu { InputContext = sceneContext });
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        ui.Open(new GameMenu { InputContext = sceneContext });

        Assert.Equal(1, input.GetValue(move).Axis1D);
        Assert.Equal(InputActionValue.Zero, input.GetValue(select));
        Assert.Equal([InputActionPhase.Started, InputActionPhase.Stopped], events.Select(args => args.Phase));
        Assert.Null(events[^1].Source);
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        Assert.Equal(InputActionValue.Zero, input.GetValue(select));
        window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None));
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        Assert.True(input.GetValue(select).Button);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void ModalSceneCancellationFailureStillAllowsCleanup()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
        [
            InputBinding.Button("first", game, Key.E),
            InputBinding.Button("second", game, Key.F)
        ]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var expected = new InvalidOperationException("stop failed");
        var starts = 0;
        input.RegisterHandler(action, args =>
        {
            if (args.Phase == InputActionPhase.Started)
                starts++;
            if (args.Phase == InputActionPhase.Stopped)
                throw expected;
            return InputHandling.Pass;
        });
        input.Start();
        Assert.True(input.TryCapturePointer());
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        var scene = new GameMenu();

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => ui.Open(scene)));

        Assert.Same(scene, ui.CurrentMenu);
        Assert.False(input.IsPointerCaptured);
        Assert.Equal(1, starts);
        Assert.Equal(InputActionValue.Zero, input.GetValue(action));
        input.Destroy();
        Assert.Equal(CursorState.Normal, window.CursorState);
        ui.Destroy();
    }

    [Fact]
    public void ThrowingUiKeyUpStopsBeforeGameActionRelease()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button, [InputBinding.Button("default", game, Key.E)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        var expected = new InvalidOperationException("UI release failed");
        leaf.KeyUp += (_, _) => throw expected;
        var phases = new List<InputActionPhase>();
        input.RegisterHandler(action, args =>
        {
            phases.Add(args.Phase);
            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None))));

        Assert.True(input.GetValue(action).Button);
        Assert.Equal([InputActionPhase.Started], phases);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThrowingUiMouseReleaseStopsBeforeGameActionRelease(bool clicked)
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, MouseButton.Left)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var leaf = new TestNode();
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        var expected = new InvalidOperationException("UI release failed");
        if (clicked)
            leaf.PointerClicked += (_, _) => throw expected;
        else
            leaf.PointerReleased += (_, _) => throw expected;
        input.Start();
        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 5, 5));
        Assert.True(input.GetValue(action).Button);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            window.RaiseMouseUp(new MouseClickEventArgs(MouseButton.Left, 5, 5))));

        Assert.True(input.GetValue(action).Button);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void ThrowingUiModifierPressStopsBeforeWithdrawingExactContribution()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.W, KeyModifiers.Shift)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        var expected = new InvalidOperationException("UI modifier failed");
        leaf.KeyDown += (_, args) =>
        {
            if (args.Key == Key.ControlLeft)
                throw expected;
        };
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.Shift));
        Assert.True(input.GetValue(action).Button);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            window.RaiseKeyDown(new KeyEventArgs(Key.ControlLeft, KeyAction.Press,
                KeyModifiers.Control | KeyModifiers.Shift))));

        Assert.True(input.GetValue(action).Button);
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UiMovementUsesCurrentBaselineAfterHandledSample(bool captured)
    {
        var context = new InputContext(InputScope.Ui,
            pointerCapturePolicy: captured ? PointerCapturePolicy.Preserve : PointerCapturePolicy.Suspend);
        var action = new InputAction(InputValueType.Axis2D,
            [InputBinding.Axis2D("default", context, InputSource.MouseMove, new Vector2D<double>(1, 1))]);
        var (input, window, ui) = CreateManager(("test:action", action));
        var leaf = new TestNode();
        OpenScene(ui, new GameMenu(leaf) { InputContext = context });
        leaf.PointerMoved += (_, args) => args.Handled = args.WindowPosition.X == 14;
        var deltas = new List<Vector2D<double>>();
        input.RegisterHandler(action, args =>
        {
            deltas.Add(args.Value.Axis2D);
            return InputHandling.Handled;
        });
        input.Start();
        if (captured)
            Assert.True(input.TryCapturePointer());
        else
            Assert.False(input.TryCapturePointer());

        window.RaiseMouseMove(new MouseMoveEventArgs(10, 20));
        window.RaiseMouseMove(new MouseMoveEventArgs(14, 18));
        window.RaiseMouseMove(new MouseMoveEventArgs(17, 19));

        Assert.Equal([new Vector2D<double>(3, 1)], deltas);
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void FirstUncapturedMouseSampleStillMaintainsModifiers()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, Key.W, KeyModifiers.Shift)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        OpenScene(ui, new GameMenu
        {
            InputContext = new InputContext(InputScope.Ui,
                pointerCapturePolicy: PointerCapturePolicy.Suspend)
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.Shift));
        Assert.True(input.GetValue(action).Button);
        window.SetKeyModifiers(KeyModifiers.Control | KeyModifiers.Shift);

        window.RaiseMouseMove(new MouseMoveEventArgs(5, 5));

        Assert.False(input.IsPointerCaptured);
        Assert.Equal(InputActionValue.Zero, input.GetValue(action));
        input.Destroy();
        ui.Destroy();
    }

    [Fact]
    public void HandledUiMousePressDoesNotReachGameAction()
    {
        var game = new InputContext(InputScope.Game);
        var action = new InputAction(InputValueType.Button,
            [InputBinding.Button("default", game, MouseButton.Left)]);
        var (input, window, ui) = CreateManager(("test:action", action));
        using var gameToken = input.ActivateContext(game);
        var leaf = new TestNode();
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        leaf.PointerPressed += (_, args) => args.Handled = true;
        input.Start();

        window.RaiseMouseDown(new MouseClickEventArgs(MouseButton.Left, 5, 5));

        Assert.Equal(InputActionValue.Zero, input.GetValue(action));
        input.Destroy();
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UiFailureStopsBeforeMaintenanceAndCompletion(bool failCompletion)
    {
        var game = new InputContext(InputScope.Game);
        var first = new InputAction(InputValueType.Button, [InputBinding.Button("default", game, Key.E)]);
        var second = new InputAction(InputValueType.Button, [InputBinding.Button("default", game, Key.F)]);
        var (input, window, ui) = CreateManager(("test:first", first), ("test:second", second));
        using var gameToken = input.ActivateContext(game);
        var leaf = new TestNode { Focusable = true };
        OpenScene(ui, new GameMenu(leaf) { InputContext = new InputContext(InputScope.Ui) });
        Assert.True(leaf.Focus());
        var uiError = new InvalidOperationException("UI release failed");
        var actionError = new InvalidOperationException("action stop failed");
        var completionError = new InvalidOperationException("completion failed");
        leaf.KeyUp += (_, _) => throw uiError;
        IDisposable? modalToken = null;
        var dispatching = true;
        var stoppedActions = new List<InputAction>();
        input.RegisterHandler(first, args =>
        {
            if (args.Phase == InputActionPhase.Stopped && dispatching)
            {
                stoppedActions.Add(first);
                modalToken = input.ActivateContext(BuiltinInputContexts.Ui);
                throw actionError;
            }

            return InputHandling.Pass;
        });
        input.RegisterHandler(second, args =>
        {
            if (args.Phase == InputActionPhase.Stopped && dispatching)
            {
                stoppedActions.Add(second);
                if (failCompletion)
                    throw completionError;
            }

            return InputHandling.Pass;
        });
        input.Start();
        window.RaiseKeyDown(new KeyEventArgs(Key.E, KeyAction.Press, KeyModifiers.None));
        window.RaiseKeyDown(new KeyEventArgs(Key.F, KeyAction.Press, KeyModifiers.None));

        var error = Assert.Throws<InvalidOperationException>(() =>
            window.RaiseKeyUp(new KeyEventArgs(Key.E, KeyAction.Release, KeyModifiers.None)));

        Assert.Same(uiError, error);
        Assert.Empty(stoppedActions);
        Assert.True(input.GetValue(first).Button);
        Assert.True(input.GetValue(second).Button);
        Assert.Null(modalToken);
        dispatching = false;
        input.Destroy();
        ui.Destroy();
    }

    private static Hud InitializePlayerListHud(UIManager ui)
    {
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        var key = ResourceKey.Parse("pangu:player_list");
        definitions.Register(key, BuiltinHuds.PlayerList);
        definitions.Freeze();
        ui.InitializeHud(definitions);
        return ui.Hud.Get(key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayerListTracksHeldTabOnlyInMultiplayer(bool singleplayer)
    {
        var (input, window, ui) = CreateManager(("pangu:show_player_list", BuiltinInputActions.ShowPlayerList),
            ("pangu:move", BuiltinInputActions.Move));
        var hud = InitializePlayerListHud(ui);
        var engine = ClientGameTests.CreateEngine();
        var connection = new InMemoryConnection();
        var game = CreatePlayingGame(input, ui, connection, engine: engine);
        if (singleplayer)
            typeof(ClientGame).GetProperty(nameof(ClientGame.IntegratedServer),
                BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game, new ServerEngine(false));
        game.PlayerList.Add([new(1, "Player", null)]);
        engine.PublishGame(game);
        input.RegisterHandler(BuiltinInputActions.Move, game.HandleMove);
        input.Start();

        bool IsVisible()
        {
            ui.UpdateFrame(new Size(800, 600), 0);
            return hud.Root.IsEffectivelyVisible;
        }

        void PressTab() => window.RaiseKeyDown(new KeyEventArgs(Key.Tab, KeyAction.Press, KeyModifiers.None));
        void ReleaseTab() => window.RaiseKeyUp(new KeyEventArgs(Key.Tab, KeyAction.Release, KeyModifiers.None));

        try
        {
            Assert.True(input.TryCapturePointer());
            PressTab();
            Assert.Equal(!singleplayer, IsVisible());
            Assert.Equal(Assert.Single(game.OnlinePlayers), game.LocalPlayer);
            Assert.True(input.IsPointerCaptured);
            Assert.Empty(ReceiveRequests(connection));
            window.RaiseKeyDown(new KeyEventArgs(Key.W, KeyAction.Press, KeyModifiers.None));
            Assert.IsType<PlayerInputPacket>(Assert.Single(ReceiveRequests(connection)));
            Assert.Equal(!singleplayer, IsVisible());
            ui.Hud.IsVisible = false;
            Assert.False(IsVisible());
            ReleaseTab();
            ui.Hud.IsVisible = true;
            Assert.False(IsVisible());

            PressTab();
            Assert.Equal(!singleplayer, IsVisible());
            ui.Open(new ChatMenu(game, string.Empty));
            Assert.False(IsVisible());
            ui.Close();
            Assert.False(IsVisible());
            ReleaseTab();

            PressTab();
            Assert.Equal(!singleplayer, IsVisible());
            window.RaiseFocusChanged(false);
            Assert.False(IsVisible());
            window.RaiseFocusChanged(true);
            Assert.False(IsVisible());
            ReleaseTab();
            PressTab();
            Assert.Equal(!singleplayer, IsVisible());

            for (var i = 0; i < 100; i++)
                hud.UpdateFrame(0);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
                hud.UpdateFrame(0);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);

            engine.OnGameClosing(game);
            Assert.False(IsVisible());
        }
        finally
        {
            DestroyPlayingGame(game, input, ui);
        }
    }

    [Fact]
    public void PlayerListReusesSortedRowsForPingChangesAndRefreshesMembersWhenReopened()
    {
        var (input, window, ui) = CreateManager(("pangu:show_player_list", BuiltinInputActions.ShowPlayerList));
        var hud = InitializePlayerListHud(ui);
        var engine = ClientGameTests.CreateEngine();
        var game = CreatePlayingGame(input, ui, new InMemoryConnection(), engine: engine);
        game.PlayerList.Add([new(0, "Player", null), new(1, "Alice", TimeSpan.Zero)]);
        engine.PublishGame(game);
        input.Start();

        (Panel Row, Text Ping) PlayerAt(int index, string username)
        {
            var row = (Panel)((Panel)hud.Root).Children[index + 1];
            var labels = row.Children.OfType<Text>();
            Assert.Contains(labels, label => label.Content == username);
            return (row, Assert.Single(labels, label => label.Content != username));
        }

        try
        {
            window.RaiseKeyDown(new KeyEventArgs(Key.Tab, KeyAction.Press, KeyModifiers.None));
            ui.UpdateFrame(new Size(800, 600), 0);
            var alice = PlayerAt(0, "Alice");
            var local = PlayerAt(1, "Player");
            var measured = TimeSpan.FromMilliseconds(28);
            game.PlayerList.UpdatePings([new(1, TimeSpan.Zero), new(0, measured)]);
            ui.UpdateFrame(new Size(800, 600), 0);
            Assert.Same(alice.Row, PlayerAt(0, "Alice").Row);
            Assert.Same(local.Ping, PlayerAt(1, "Player").Ping);
            Assert.Equal(PlayerListHud.FormatPing(measured), local.Ping.Content);
            Assert.Equal(PlayerListHud.FormatPing(TimeSpan.Zero), alice.Ping.Content);

            window.RaiseKeyUp(new KeyEventArgs(Key.Tab, KeyAction.Release, KeyModifiers.None));
            ui.UpdateFrame(new Size(800, 600), 0);
            game.PlayerList.Remove([1]);
            game.PlayerList.Add([new(2, "Zoe", null)]);
            window.RaiseKeyDown(new KeyEventArgs(Key.Tab, KeyAction.Press, KeyModifiers.None));
            ui.UpdateFrame(new Size(800, 600), 0);
            Assert.Equal(PlayerListHud.FormatPing(measured), PlayerAt(0, "Player").Ping.Content);
            Assert.Equal(PlayerListHud.FormatPing(null), PlayerAt(1, "Zoe").Ping.Content);
        }
        finally
        {
            engine.OnGameClosing(game);
            DestroyPlayingGame(game, input, ui);
        }
    }

    [Fact]
    public void HudAndDebugInfoToggleIndependentlyAndIgnoreRepeatAndMenus()
    {
        var (input, window, ui) = CreateManager(
            ("pangu:toggle_hud", BuiltinInputActions.ToggleHud),
            ("pangu:toggle_debug_info", BuiltinInputActions.ToggleDebugInfo));
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        var debugKey = ResourceKey.Create("pangu", "debug_info");
        definitions.Register(debugKey, BuiltinHuds.DebugInfo);
        definitions.Freeze();
        ui.InitializeHud(definitions);
        var debugInfo = ui.Hud.Get(debugKey);
        var engine = ClientGameTests.CreateEngine();
        var game = CreatePlayingGame(input, ui, new InMemoryConnection(), engine: engine);
        engine.PublishGame(game);
        input.RegisterHandler(BuiltinInputActions.ToggleHud, Handler("HandleToggleHud"));
        input.RegisterHandler(BuiltinInputActions.ToggleDebugInfo, Handler("HandleToggleDebugInfo"));
        input.Start();
        try
        {
            window.RaiseKeyDown(new KeyEventArgs(Key.F1, KeyAction.Press, KeyModifiers.None));
            Assert.False(ui.Hud.IsVisible);
            PressAndRelease(Key.F1, isRepeat: true);
            Assert.False(ui.Hud.IsVisible);

            window.RaiseKeyDown(new KeyEventArgs(Key.F3, KeyAction.Press, KeyModifiers.None));
            Assert.Equal(Visibility.Visible, debugInfo.Root.Visibility);
            PressAndRelease(Key.F3, isRepeat: true);
            Assert.Equal(Visibility.Visible, debugInfo.Root.Visibility);
            Assert.False(debugInfo.Root.IsEffectivelyVisible);

            ui.Open(new GameMenu(new Panel()));
            PressAndRelease(Key.F1);
            PressAndRelease(Key.F3);
            Assert.False(ui.Hud.IsVisible);
            Assert.Equal(Visibility.Visible, debugInfo.Root.Visibility);

            ui.Close();
            PressAndRelease(Key.F1);
            Assert.True(debugInfo.Root.IsEffectivelyVisible);
            PressAndRelease(Key.F3);
            Assert.Equal(Visibility.Collapsed, debugInfo.Root.Visibility);
        }
        finally
        {
            DestroyPlayingGame(game, input, ui);
        }

        Func<InputActionEvent, InputHandling> Handler(string name) =>
            typeof(ClientEngine).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Func<InputActionEvent, InputHandling>>(engine);

        void PressAndRelease(Key key, bool isRepeat = false)
        {
            window.RaiseKeyDown(new KeyEventArgs(key, KeyAction.Press, KeyModifiers.None) { IsRepeat = isRepeat });
            window.RaiseKeyUp(new KeyEventArgs(key, KeyAction.Release, KeyModifiers.None));
        }
    }

    private static (InputManager Input, TestWindow Window, UIManager Ui) CreateManager(
        params (string Key, InputAction Action)[] definitions)
    {
        var map = InputBindingMapTests.CreateMap(definitions);
        var window = new TestWindow
        {
            Size = new Vector2D<int>(100, 100),
            CursorState = CursorState.Normal
        };
        var ui = new UIManager();
        var input = new InputManager(window, ui, map);
        return (input, window, ui);
    }

    private static void OpenScene(UIManager manager, GameMenu scene, Size? size = null)
    {
        manager.Open(scene);
        manager.UpdateFrame(size ?? new Size(100, 100), 0);
    }

    private sealed class TestNode : UIElement
    {
    }

    private sealed class TestControl : Control
    {
    }
}