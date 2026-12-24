using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class DialogTests
{
    [Fact]
    public async Task DialogReturnsOneResultPerLifetimeAfterFocusAndOwnershipAreRestored()
    {
        var button = new Button();
        var owner = new Window(button);
        owner.Show();
        Assert.True(button.Focus());
        var dialog = new Dialog<int?>();
        var changes = new List<bool>();
        using var observe = dialog.Subscribe(Window.IsModalProperty, (_, args) => changes.Add(args.NewValue));

        Window window = dialog;
        var first = Assert.IsAssignableFrom<Task<int?>>(window.ShowModal(owner));
        Assert.True(dialog.IsModal);
        Assert.False(button.IsFocused);
        Assert.Throws<InvalidOperationException>(() => { _ = dialog.ShowModal(owner); });
        using (owner.Subscribe(Window.IsFocusedProperty, (_, args) =>
               {
                   if (args.NewValue)
                   {
                       Assert.False(first.IsCompleted);
                       Assert.Null(dialog.Owner);
                       Assert.False(dialog.IsModal);
                   }
               }))
        {
            dialog.Close(0);
        }

        Assert.True(first.IsCompletedSuccessfully);
        Assert.Equal(0, await first);
        Assert.True(button.IsFocused);

        var second = dialog.ShowModal(owner);
        Assert.NotSame(first, second);
        Assert.False(second.IsCompleted);
        dialog.Close();
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Null(await second);
        Assert.Equal([true, false, true, false], changes);
        dialog.Show(owner);
        Assert.False(dialog.IsModal);
        Assert.Throws<InvalidOperationException>(() => dialog.Close(1));
    }

    [Fact]
    public void BlockedBranchCancelsCaptureAndConsumesPointerEventsWithoutHittingTheBackground()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(200, 100));
        var page = new Panel();
        var background = new Window(page) { FillSurface = true };
        windows.SetBackgroundWindow(background);
        var button = new Button();
        var parent = new Panel { Children = { button } };
        var owner = new Window(parent) { Width = 50, Height = 50 };
        var sibling = new Window(new Panel()) { X = 50, Width = 50, Height = 50 };
        owner.Show(background);
        sibling.Show(owner);
        var dialog = new Window { X = 100, Width = 50, Height = 50 };
        windows.PrepareFrame();
        var point = new Point(10, 10);
        var canceled = 0;
        parent.PointerCanceled += (_, _) => canceled++;
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        var wait = dialog.ShowModal(owner);
        Assert.Equal(1, canceled);
        Assert.False(button.IsPressed);
        Assert.False(button.IsHovered);
        windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);

        dialog.Hide();
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        dialog.Show();
        Assert.Equal(2, canceled);
        Assert.False(button.IsPressed);
        windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        windows.PrepareFrame();

        var events = 0;
        foreach (var element in new UIElement[] { page, button, sibling.Content! })
        {
            element.PointerPressed += (_, _) => events++;
            element.PointerWheel += (_, _) => events++;
        }

        foreach (var target in new[] { point, new Point(60, 10) })
        {
            Assert.True(windows.ProcessPointerMoved(target));
            Assert.True(windows.ProcessPointerWheel(target, 0, 1, KeyModifiers.None));
            Assert.True(windows.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None));
            Assert.True(windows.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None));
        }

        Assert.Equal(0, events);
        Assert.False(button.Focus());
        Assert.Throws<InvalidOperationException>(owner.Focus);
        Assert.Throws<InvalidOperationException>(sibling.Focus);
        Assert.Throws<InvalidOperationException>(() => windows.OpenPopup(new Popup(), button));
        Assert.Same(dialog, windows.FocusedWindow);

        windows.ProcessPointerPressed(new Point(180, 10), MouseButton.Left, KeyModifiers.None);
        Assert.Same(background, windows.FocusedWindow);
        Assert.Equal(1, events);
        dialog.Focus();
        Assert.Same(dialog, windows.FocusedWindow);
        background.Focus();
        dialog.Close();
        Assert.True(wait.IsCompletedSuccessfully);
        Assert.Same(background, windows.FocusedWindow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModalBranchRemainsAboveTheTopMostWindowsItBlocks(bool restoreOwner)
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface().Resize(new Size(100, 100));
        var owner = new Window();
        var pinned = new Window(new Button()) { Width = 60, Height = 40, TopMost = true };
        var button = new Button { Width = 60, Height = 40 };
        var dialog = new Window(button);
        owner.Show();
        if (restoreOwner)
        {
            _ = dialog.ShowModal(owner);
            dialog.Hide();
            pinned.Show(owner);
            owner.Hide();
            dialog.Show();
            owner.Show();
        }
        else
        {
            pinned.Show(owner);
            _ = dialog.ShowModal(owner);
        }

        windows.PrepareFrame();
        Assert.Equal(pinned.Bounds, dialog.Bounds);

        var point = new Point(10, 10);
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        Assert.False(dialog.TopMost);
        dialog.Close();
        windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.Same(pinned, windows.FocusedWindow);
    }

    [Fact]
    public void OpeningFromAKeyHandlerStopsBubblingAndRoutesTextToTheDialog()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface();
        var trigger = new Button();
        var page = new Panel { Children = { trigger } };
        var owner = new Window(page) { FillSurface = true };
        windows.SetBackgroundWindow(owner);
        Assert.True(trigger.Focus());
        var editor = new Panel { Focusable = true };
        var dialog = new Window(editor);
        var events = new List<string>();
        trigger.KeyDown += (_, _) =>
        {
            _ = dialog.ShowModal(owner);
            Assert.True(editor.Focus());
        };
        page.KeyDown += (_, _) => events.Add("page key");
        page.TextInput += (_, _) => events.Add("page text");
        editor.TextInput += (_, _) => events.Add("dialog text");

        Assert.True(windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));
        windows.ProcessTextInput("a");
        dialog.Close();
        Assert.True(trigger.IsFocused);
        windows.ProcessTextInput("b");
        Assert.Equal(["dialog text", "page text"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModalTakesFocusFromBlockedOwnerEvenWithAnIndependentPopup(bool restore)
    {
        var windows = UIToolkit.WindowManager;
        var other = new Window();
        var owner = new Window();
        var editor = new Panel { Focusable = true };
        var dialog = new InitiallyFocusedWindow(editor);
        var popup = new Popup();
        var events = new List<string>();
        editor.KeyDown += (_, _) => events.Add("key down");
        editor.KeyUp += (_, _) => events.Add("key up");
        editor.TextInput += (_, _) => events.Add("text input");
        other.Show();
        owner.Show();
        if (restore)
        {
            _ = dialog.ShowModal(owner);
            dialog.Hide();
        }

        popup.Show(other);
        Assert.Same(owner, windows.FocusedWindow);
        if (restore)
            dialog.Show();
        else
            _ = dialog.ShowModal(owner);

        windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        windows.ProcessKeyUp(Key.A, KeyModifiers.None, false);
        windows.ProcessTextInput("a");
        Assert.Equal(["key down", "key up", "text input"], events);
        Assert.True(popup.IsOpen);
    }

    [Fact]
    public void ModalOpeningAndRestoringPreservesFocusInAnIndependentPopup()
    {
        var windows = UIToolkit.WindowManager;
        var other = new Window();
        var owner = new Window();
        var popup = new Popup();
        var dialog = new Window();
        other.Show();
        owner.Show();
        popup.Show(other);
        popup.Focus();

        _ = dialog.ShowModal(owner);
        Assert.Same(popup, windows.FocusedWindow);
        dialog.Hide();
        dialog.Show();
        Assert.Same(popup, windows.FocusedWindow);
    }

    [Fact]
    public void EscapeUsesTheFocusedWindowsDefaultAction()
    {
        var windows = UIToolkit.WindowManager;
        var owner = new Window();
        owner.Show();
        var outer = new Window();
        var first = outer.ShowModal(owner);
        var anchor = new Button();
        var inner = new Window(anchor);
        var second = inner.ShowModal(outer);
        Assert.True(anchor.Focus());
        var tool = new Window();
        tool.Show();
        windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.False(second.IsCompleted);
        var child = new Window();
        child.Show(inner);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.True(child.IsOpen);
        Assert.False(second.IsCompleted);
        child.Close();
        var popup = new Popup { Content = new Button() };
        popup.Show(anchor);
        Assert.Same(inner, windows.FocusedWindow);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(popup.IsOpen);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.False(first.IsCompleted);
        Assert.Same(outer, windows.FocusedWindow);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, true));
        Assert.False(first.IsCompleted);
        Assert.True(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.True(first.IsCompletedSuccessfully);
        Assert.Same(owner, windows.FocusedWindow);
    }

    [Fact]
    public void WindowHandlesUnhandledKeysAfterBubblingAndWithoutAFocusedElement()
    {
        var owner = new Window();
        owner.Show();
        var editor = new Panel { Focusable = true };
        var root = new Panel { Children = { editor } };
        var dialog = new KeyHandlingWindow { Content = root };
        _ = dialog.ShowModal(owner);
        root.KeyDown += (_, args) => args.Handled = args.Key == Key.Enter;
        Assert.True(editor.Focus());

        dialog.ProcessKeyDown(Key.Enter, KeyModifiers.None);
        Assert.Empty(dialog.Keys);
        dialog.ProcessKeyDown(Key.Escape, KeyModifiers.None);
        Assert.True(dialog.IsOpen);
        dialog.ClearFocus();
        dialog.ProcessKeyDown(Key.A, KeyModifiers.Control, true);
        Assert.Equal([Key.Escape, Key.A], dialog.Keys);
    }

    [Fact]
    public void UnhandledEscapeDoesNotDismissAnUnfocusedPopup()
    {
        var windows = UIToolkit.WindowManager;
        windows.CreateSurface();
        var anchor = new Button();
        windows.SetBackgroundWindow(new Window(anchor) { FillSurface = true });
        Assert.True(anchor.Focus());
        var popup = new Popup { Content = new Button() };
        popup.Show(anchor);
        var keys = new List<Key>();
        anchor.KeyDown += (_, args) => keys.Add(args.Key);

        Assert.False(windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.Equal(Key.Escape, Assert.Single(keys));
        Assert.True(anchor.IsFocused);
        Assert.True(popup.IsOpen);
    }

    [Fact]
    public void EscapeDismissesTheFocusedPopupBeforeAnUnfocusedChildPopup()
    {
        var owner = new Window();
        owner.Show();
        var anchor = new Button();
        var parent = new Popup { Content = anchor };
        parent.Show(owner);
        Assert.True(anchor.Focus());
        var child = new Popup { Content = new Button() };
        child.Show(anchor);

        Assert.True(UIToolkit.WindowManager.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.False(parent.IsOpen);
        Assert.False(child.IsOpen);
    }

    [Fact]
    public void MovingFocusIntoAPopupDoesNotApplyTheSameEscapeToEitherWindow()
    {
        var windows = UIToolkit.WindowManager;
        var owner = new Window();
        owner.Show();
        var anchor = new Panel { Focusable = true };
        var dialog = new Window(anchor);
        _ = dialog.ShowModal(owner);
        Assert.True(anchor.Focus());
        var popupContent = new Button();
        var popup = new Popup { Content = popupContent };
        anchor.KeyDown += (_, _) =>
        {
            popup.Show(anchor);
            Assert.True(popupContent.Focus());
        };

        windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.True(dialog.IsOpen);
        Assert.True(popup.IsOpen);
        Assert.True(popupContent.IsFocused);
        windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.False(popup.IsOpen);
        Assert.True(anchor.IsFocused);
    }

    [Fact]
    public void HiddenDialogResumesItsOwnWaitAndRestoresNestedBlocking()
    {
        var button = new Button();
        var owner = new Window(button);
        owner.Show();
        var outer = new Window();
        var inner = new Window();
        var first = outer.ShowModal(owner);
        var second = inner.ShowModal(outer);
        outer.Hide();
        Assert.True(outer.IsModal);
        Assert.True(inner.IsModal);
        Assert.True(button.Focus());
        var popup = new Popup { Content = new Button() };
        popup.Show(button);
        outer.Show();
        Assert.False(popup.IsOpen);
        Assert.Same(inner, UIToolkit.WindowManager.FocusedWindow);
        owner.Hide();
        owner.Show();
        Assert.Same(inner, UIToolkit.WindowManager.FocusedWindow);
        Assert.Throws<InvalidOperationException>(outer.Focus);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        owner.Close();
        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
    }

    [Fact]
    public void HiddenOwnerCannotRestoreTwoCompetingDialogs()
    {
        var owner = new Window();
        owner.Show();
        var first = new Window();
        var second = new Window();
        var firstWait = first.ShowModal(owner);
        first.Hide();
        var secondWait = second.ShowModal(owner);
        Assert.Throws<InvalidOperationException>(first.Show);
        owner.Hide();
        Assert.Throws<InvalidOperationException>(first.Show);
        owner.Show();
        Assert.False(first.IsVisible);
        Assert.Same(second, UIToolkit.WindowManager.FocusedWindow);
        second.Close();
        first.Show();
        Assert.Same(first, UIToolkit.WindowManager.FocusedWindow);
        Assert.False(firstWait.IsCompleted);
        Assert.True(secondWait.IsCompletedSuccessfully);
    }

    [Fact]
    public void FailingCloseFaultsTheWaitAndReleasesTheOwner()
    {
        var owner = new Window();
        owner.Show();
        var dialog = new FailingDialog();
        var wait = dialog.ShowModal(owner);
        var error = Assert.Throws<InvalidOperationException>(() => dialog.Close(true));
        Assert.True(wait.IsFaulted);
        Assert.Same(error, wait.Exception!.InnerException);
        Assert.False(dialog.IsModal);
        Assert.Empty(owner.OwnedWindows);
        Assert.Same(owner, UIToolkit.WindowManager.FocusedWindow);
    }

    private sealed class InitiallyFocusedWindow(UIElement content) : Window(content)
    {
        protected override void OnOpened() => Content!.Focus();
    }

    private sealed class KeyHandlingWindow : Window
    {
        internal List<Key> Keys { get; } = [];

        protected override bool OnKeyDown(Key key, KeyModifiers modifiers, bool isRepeat)
        {
            Keys.Add(key);
            return true;
        }
    }

    private sealed class FailingDialog : Dialog<bool>
    {
        protected override void OnClosed() => throw new InvalidOperationException("Dialog close failed.");
    }
}
