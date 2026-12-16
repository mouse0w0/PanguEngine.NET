using PanguEngine.Client.UI;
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
        var ui = new UIManager();
        var button = new Button();
        var owner = new Window(button);
        ui.Windows.Show(owner);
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
        ui.Destroy();
    }

    [Fact]
    public void BlockedBranchCancelsCaptureAndConsumesPointerEventsWithoutHittingTheMenu()
    {
        var ui = new UIManager();
        var page = new Panel();
        var menu = new GameMenu(page);
        ui.Open(menu);
        var button = new Button();
        var parent = new Panel { Children = { button } };
        var owner = new Window(parent) { Width = 50, Height = 50 };
        var sibling = new Window(new Panel()) { X = 50, Width = 50, Height = 50 };
        owner.Show(menu);
        sibling.Show(owner);
        var dialog = new Window { X = 100, Width = 50, Height = 50 };
        ui.UpdateFrame(new Size(200, 100), 0);
        var point = new Point(10, 10);
        var canceled = 0;
        parent.PointerCanceled += (_, _) => canceled++;
        ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        var wait = dialog.ShowModal(owner);
        Assert.Equal(1, canceled);
        Assert.False(button.IsPressed);
        Assert.False(button.IsHovered);
        ui.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);

        dialog.Hide();
        ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        dialog.Show();
        Assert.Equal(2, canceled);
        Assert.False(button.IsPressed);
        ui.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        ui.UpdateFrame(new Size(200, 100), 0);

        var events = 0;
        foreach (var element in new UIElement[] { page, button, sibling.Content! })
        {
            element.PointerPressed += (_, _) => events++;
            element.PointerWheel += (_, _) => events++;
        }

        foreach (var target in new[] { point, new Point(60, 10) })
        {
            Assert.True(ui.Windows.ProcessPointerMoved(target));
            Assert.True(ui.Windows.ProcessPointerWheel(target, 0, 1, KeyModifiers.None));
            Assert.True(ui.Windows.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None));
            Assert.True(ui.Windows.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None));
        }

        Assert.Equal(0, events);
        Assert.False(button.Focus());
        Assert.Throws<InvalidOperationException>(owner.Focus);
        Assert.Throws<InvalidOperationException>(sibling.Focus);
        Assert.Throws<InvalidOperationException>(() => ui.Windows.OpenPopup(new Popup(), button));
        Assert.Same(dialog, ui.Windows.FocusedWindow);

        ui.Windows.ProcessPointerPressed(new Point(180, 10), MouseButton.Left, KeyModifiers.None);
        Assert.Same(menu, ui.Windows.FocusedWindow);
        Assert.Equal(1, events);
        dialog.Focus();
        Assert.Same(dialog, ui.Windows.FocusedWindow);
        menu.Focus();
        dialog.Close();
        Assert.True(wait.IsCompletedSuccessfully);
        Assert.Same(menu, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModalBranchRemainsAboveTheTopMostWindowsItBlocks(bool restoreOwner)
    {
        var ui = new UIManager();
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

        ui.UpdateFrame(new Size(100, 100), 0);
        Assert.Equal(pinned.Bounds, dialog.Bounds);

        var point = new Point(10, 10);
        ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        ui.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);
        Assert.False(dialog.TopMost);
        dialog.Close();
        ui.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        Assert.Same(pinned, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Fact]
    public void OpeningFromAKeyHandlerStopsBubblingAndRoutesTextToTheDialog()
    {
        var ui = new UIManager();
        var trigger = new Button();
        var page = new Panel { Children = { trigger } };
        var menu = new GameMenu(page);
        ui.Open(menu);
        Assert.True(trigger.Focus());
        var editor = new Panel { Focusable = true };
        var dialog = new Window(editor);
        var events = new List<string>();
        trigger.KeyDown += (_, _) =>
        {
            _ = dialog.ShowModal(menu);
            Assert.True(editor.Focus());
        };
        page.KeyDown += (_, _) => events.Add("menu key");
        page.TextInput += (_, _) => events.Add("menu text");
        editor.TextInput += (_, _) => events.Add("dialog text");

        Assert.True(ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false));
        ui.Windows.ProcessTextInput("a");
        dialog.Close();
        Assert.True(trigger.IsFocused);
        ui.Windows.ProcessTextInput("b");
        Assert.Equal(["dialog text", "menu text"], events);
        ui.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModalTakesFocusFromBlockedOwnerEvenWithAnIndependentPopup(bool restore)
    {
        var ui = new UIManager();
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
        Assert.Same(owner, ui.Windows.FocusedWindow);
        if (restore)
            dialog.Show();
        else
            _ = dialog.ShowModal(owner);

        ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        ui.Windows.ProcessKeyUp(Key.A, KeyModifiers.None, false);
        ui.Windows.ProcessTextInput("a");
        Assert.Equal(["key down", "key up", "text input"], events);
        Assert.True(popup.IsOpen);
        ui.Destroy();
    }

    [Fact]
    public void ModalOpeningAndRestoringPreservesFocusInAnIndependentPopup()
    {
        var ui = new UIManager();
        var other = new Window();
        var owner = new Window();
        var popup = new Popup();
        var dialog = new Window();
        other.Show();
        owner.Show();
        popup.Show(other);
        popup.Focus();

        _ = dialog.ShowModal(owner);
        Assert.Same(popup, ui.Windows.FocusedWindow);
        dialog.Hide();
        dialog.Show();
        Assert.Same(popup, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Fact]
    public void EscapeUsesTheFocusedWindowsDefaultAction()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        ui.Open(menu);
        var outer = new Window();
        var first = outer.ShowModal(menu);
        var anchor = new Button();
        var inner = new Window(anchor);
        var second = inner.ShowModal(outer);
        Assert.True(anchor.Focus());
        var tool = new Window();
        ui.Windows.Show(tool);
        ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.False(second.IsCompleted);
        var child = new Window();
        child.Show(inner);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.True(child.IsOpen);
        Assert.False(second.IsCompleted);
        child.Close();
        var popup = new Popup { Content = new Button() };
        popup.Show(anchor);
        Assert.Same(inner, ui.Windows.FocusedWindow);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.False(popup.IsOpen);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.False(first.IsCompleted);
        Assert.Same(outer, ui.Windows.FocusedWindow);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, true));
        Assert.False(first.IsCompleted);
        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.True(first.IsCompletedSuccessfully);
        Assert.Same(menu, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Fact]
    public void WindowHandlesUnhandledKeysAfterBubblingAndWithoutAFocusedElement()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        ui.Open(menu);
        var editor = new Panel { Focusable = true };
        var root = new Panel { Children = { editor } };
        var dialog = new KeyHandlingWindow { Content = root };
        _ = dialog.ShowModal(menu);
        root.KeyDown += (_, args) => args.Handled = args.Key == Key.Enter;
        Assert.True(editor.Focus());

        ui.Windows.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        Assert.Empty(dialog.Keys);
        ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.True(dialog.IsOpen);
        dialog.ClearFocus();
        ui.Windows.ProcessKeyDown(Key.A, KeyModifiers.Control, true);
        Assert.Equal([Key.Escape, Key.A], dialog.Keys);
        ui.Destroy();
    }

    [Fact]
    public void UnhandledEscapeDoesNotDismissAnUnfocusedPopup()
    {
        var ui = new UIManager();
        var anchor = new Button();
        var menu = new GameMenu(anchor);
        ui.Open(menu);
        Assert.True(anchor.Focus());
        var popup = new Popup { Content = new Button() };
        popup.Show(anchor);
        var keys = new List<Key>();
        anchor.KeyDown += (_, args) => keys.Add(args.Key);

        Assert.False(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.Equal(Key.Escape, Assert.Single(keys));
        Assert.True(anchor.IsFocused);
        Assert.True(popup.IsOpen);
        ui.Destroy();
    }

    [Fact]
    public void EscapeDismissesTheFocusedPopupBeforeAnUnfocusedChildPopup()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        ui.Open(menu);
        var anchor = new Button();
        var parent = new Popup { Content = anchor };
        parent.Show(menu);
        Assert.True(anchor.Focus());
        var child = new Popup { Content = new Button() };
        child.Show(anchor);

        Assert.True(ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));

        Assert.False(parent.IsOpen);
        Assert.False(child.IsOpen);
        ui.Destroy();
    }

    [Fact]
    public void MovingFocusIntoAPopupDoesNotApplyTheSameEscapeToEitherWindow()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        ui.Open(menu);
        var anchor = new Panel { Focusable = true };
        var dialog = new Window(anchor);
        _ = dialog.ShowModal(menu);
        Assert.True(anchor.Focus());
        var popupContent = new Button();
        var popup = new Popup { Content = popupContent };
        anchor.KeyDown += (_, _) =>
        {
            popup.Show(anchor);
            Assert.True(popupContent.Focus());
        };

        ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.True(dialog.IsOpen);
        Assert.True(popup.IsOpen);
        Assert.True(popupContent.IsFocused);
        ui.Windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        Assert.False(popup.IsOpen);
        Assert.True(anchor.IsFocused);
        ui.Destroy();
    }

    [Fact]
    public void HiddenDialogResumesItsOwnWaitAndRestoresNestedBlocking()
    {
        var ui = new UIManager();
        var button = new Button();
        var owner = new Window(button);
        ui.Windows.Show(owner);
        var outer = new Window();
        var inner = new Window();
        var first = outer.ShowModal(owner);
        var second = inner.ShowModal(outer);
        outer.Hide();
        Assert.True(outer.IsModal);
        Assert.True(inner.IsModal);
        Assert.True(button.Focus());
        var popup = new Popup { Content = new Button() };
        ui.Windows.OpenPopup(popup, button);
        outer.Show();
        Assert.False(popup.IsOpen);
        Assert.Same(inner, ui.Windows.FocusedWindow);
        owner.Hide();
        owner.Show();
        Assert.Same(inner, ui.Windows.FocusedWindow);
        Assert.Throws<InvalidOperationException>(outer.Focus);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        owner.Close();
        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
        ui.Destroy();
    }

    [Fact]
    public void HiddenOwnerCannotRestoreTwoCompetingDialogs()
    {
        var ui = new UIManager();
        var owner = new Window();
        ui.Windows.Show(owner);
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
        Assert.Same(second, ui.Windows.FocusedWindow);
        second.Close();
        first.Show();
        Assert.Same(first, ui.Windows.FocusedWindow);
        Assert.False(firstWait.IsCompleted);
        Assert.True(secondWait.IsCompletedSuccessfully);
        ui.Destroy();
    }

    [Fact]
    public void FailingCloseFaultsTheWaitAndReleasesTheOwner()
    {
        var ui = new UIManager();
        var owner = new Window();
        ui.Windows.Show(owner);
        var dialog = new FailingDialog();
        var wait = dialog.ShowModal(owner);
        var error = Assert.Throws<InvalidOperationException>(() => dialog.Close(true));
        Assert.True(wait.IsFaulted);
        Assert.Same(error, wait.Exception!.InnerException);
        Assert.False(dialog.IsModal);
        Assert.Empty(owner.OwnedWindows);
        Assert.Same(owner, ui.Windows.FocusedWindow);
        ui.Destroy();
    }

    [Fact]
    public async Task MenuSwitchAndHostDetachCompleteOnlyTheirOwnDialogs()
    {
        var ui = new UIManager();
        var menu = new GameMenu();
        ui.Open(menu);
        var dialog = new Dialog<bool>();
        var first = dialog.ShowModal(menu);
        var tool = new Window();
        ui.Windows.Show(tool);
        var other = new Dialog<int?>();
        var second = other.ShowModal(tool);
        ui.Windows.ProcessFocusChanged(false);
        ui.Windows.ProcessFocusChanged(true);
        Assert.Same(other, ui.Windows.FocusedWindow);
        ui.Open(new GameMenu());
        Assert.True(first.IsCompletedSuccessfully);
        Assert.False(await first);
        Assert.False(second.IsCompleted);
        other.Hide();
        ui.Destroy();
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Null(await second);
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
