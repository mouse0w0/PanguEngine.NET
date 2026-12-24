using System.Runtime.CompilerServices;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class TabViewInputTests
{
    [Fact]
    public void ArrowKeysMoveFocusWithoutChangingSelection()
    {
        var (window, view, items) = OpenScene(3);
        Assert.True(items[0].Focus());

        window.ProcessKeyDown(Key.Right, KeyModifiers.None, false);

        Assert.Same(items[1], window.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);

        window.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[2], window.FocusedElement);

        window.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[2], window.FocusedElement);

        window.ProcessKeyDown(Key.Left, KeyModifiers.None, false);
        Assert.Same(items[1], window.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);
        window.Close();
    }

    [Fact]
    public void HomeAndEndFocusTheFirstAndLastAvailableItem()
    {
        var (window, _, items) = OpenScene(3);
        Assert.True(items[1].Focus());

        window.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Same(items[2], window.FocusedElement);

        window.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        Assert.Same(items[0], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void EnterAndSpaceActivateTheFocusedTab()
    {
        var (window, view, items) = OpenScene(3);
        Assert.True(items[1].Focus());

        window.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Same(items[1], window.FocusedElement);

        view.Selection.SelectedItem = items[0];
        Assert.True(items[2].Focus());

        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        Assert.Same(items[2], view.Selection.SelectedItem);
        window.Close();
    }

    [Fact]
    public void ControlTabCyclesSelectionAndFocus()
    {
        var (window, view, items) = OpenScene(3);
        Assert.True(items[0].Focus());

        window.ProcessKeyDown(Key.Tab, KeyModifiers.Control, false);

        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Same(items[1], window.FocusedElement);

        window.ProcessKeyDown(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, false);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.Same(items[0], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void ControlF4RequestsCloseOfTheSelectedClosableTabOnce()
    {
        var (window, view, items) = OpenScene(2, closable: true);
        view.Selection.SelectedItem = items[1];
        window.PrepareFrame(new Size(600, 100));
        Assert.True(items[1].Focus());
        var requested = new List<TabItem>();
        view.TabCloseRequested += (_, args) => requested.Add(args.Item);

        window.ProcessKeyDown(Key.F4, KeyModifiers.Control, false);

        Assert.Same(items[1], Assert.Single(requested));

        window.ProcessKeyDown(Key.F4, KeyModifiers.Control, isRepeat: true);

        Assert.Single(requested);
        window.Close();
    }

    [Fact]
    public void ControlF4IsIgnoredWhenTheSelectedTabIsNotClosable()
    {
        var (window, view, items) = OpenScene(2);
        Assert.True(items[0].Focus());
        var count = 0;
        view.TabCloseRequested += (_, _) => count++;

        window.ProcessKeyDown(Key.F4, KeyModifiers.Control, false);

        Assert.Equal(0, count);
        window.Close();
    }

    [Fact]
    public void VerticalPlacementUsesUpAndDownKeys()
    {
        var (window, _, items) = OpenScene(3, placement: TabStripPlacement.Left, width: 400, height: 300);
        Assert.True(items[0].Focus());

        window.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[0], window.FocusedElement);

        window.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        Assert.Same(items[1], window.FocusedElement);

        window.ProcessKeyDown(Key.Up, KeyModifiers.None, false);
        Assert.Same(items[0], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void HandledChildKeyStopsViewShortcuts()
    {
        var (window, _, items) = OpenScene(3);
        Assert.True(items[0].Focus());
        items[0].KeyDown += (_, args) => args.Handled = true;

        window.ProcessKeyDown(Key.Right, KeyModifiers.None, false);

        Assert.Same(items[0], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void ShortcutsRequireFocusWithinTheView()
    {
        var root = new Canvas();
        var view = new TabView { Width = 600, Height = 100 };
        Canvas.SetLeft(view, 0);
        Canvas.SetTop(view, 0);
        root.Children.Add(view);
        var first = new TabItem { Header = new Panel { Width = 40, Height = 20 } };
        var second = new TabItem { Header = new Panel { Width = 40, Height = 20 } };
        view.Items.Add(first);
        view.Items.Add(second);
        var other = new TestControl { Focusable = true, Width = 20, Height = 20 };
        Canvas.SetLeft(other, 0);
        Canvas.SetTop(other, 200);
        root.Children.Add(other);
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(600, 300));
        Assert.True(other.Focus());
        var selected = view.Selection.SelectedItem;

        window.ProcessKeyDown(Key.Tab, KeyModifiers.Control, false);

        Assert.Same(selected, view.Selection.SelectedItem);
        Assert.Same(other, window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void RemovingTheFocusedSelectedItemMovesFocusToTheNextSelection()
    {
        var (window, view, items) = OpenScene(3);
        view.Selection.SelectedItem = items[1];
        Assert.True(items[1].Focus());

        view.Items.Remove(items[1]);
        window.PrepareFrame(new Size(600, 100));

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void PointerClickSelectsTabWhenReorderingIsDisabled()
    {
        var (window, view, items) = OpenScene(3);
        var target = ItemCenter(items[1]);

        window.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[1], view.Selection.SelectedItem);
        window.Close();
    }

    [Fact]
    public void CloseButtonClickRequestsCloseWithoutSelecting()
    {
        var (window, view, items) = OpenScene(2, closable: true);
        view.Selection.SelectedItem = items[1];
        window.PrepareFrame(new Size(600, 100));
        var close = Assert.Single(items[0].Children.OfType<TabCloseButton>());
        var target = CloseCenter(close);
        Assert.Same(close, window.HitTest(target));
        TabItem? requested = null;
        view.TabCloseRequested += (_, args) => requested = args.Item;

        window.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], requested);
        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Equal(2, view.Items.Count);
        window.Close();
    }

    [Fact]
    public void DragCommitsReorderingOnReleaseInsideTheStrip()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var reordered = new List<TabReorderedEventArgs>();
        view.TabReordered += (_, args) => reordered.Add(args);
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);

        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);
        window.PrepareFrame(new Size(600, 100));
        Assert.True(items[0].IsDragging);
        Assert.True(items[0].HasPseudoClass(PseudoClass.Dragging));
        window.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);

        Assert.False(items[0].IsDragging);
        Assert.False(items[0].HasPseudoClass(PseudoClass.Dragging));
        Assert.Same(items[1], view.Items[0]);
        Assert.Same(items[2], view.Items[1]);
        Assert.Same(items[0], view.Items[2]);
        var args = Assert.Single(reordered);
        Assert.Same(items[0], args.Item);
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(2, args.NewIndex);
        window.Close();
    }

    [Fact]
    public void EscapeCancelsAnActiveDragWithoutReordering()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        window.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        Assert.Equal(0, reorderCount);
        window.Close();
    }

    [Fact]
    public void ReleaseOutsideTheStripCancelsTheDrag()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);

        window.ProcessPointerReleased(new Point(start.X + 400, 200), MouseButton.Left, KeyModifiers.None);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        Assert.Equal(0, reorderCount);
        window.Close();
    }

    [Fact]
    public void FocusLossCommitsTheDragWithoutClickOrDuplicateReorder()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        var clickCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        view.PointerClicked += (_, _) => clickCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        UIToolkit.WindowManager.ProcessFocusChanged(false);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[2]);
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
        Assert.Null(window.FocusedElement);

        UIToolkit.WindowManager.ProcessFocusChanged(true);
        window.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);
        window.PrepareFrame(new Size(600, 100));

        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
        Assert.Null(window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void ClosingMenuCommitsDragWithoutClickOrDuplicateReorder()
    {
        var (window, view, items) = OpenScene(6, canReorder: true, width: 300);
        var reorderCount = 0;
        var clickCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        view.PointerClicked += (_, _) => clickCount++;
        var start = ItemCenter(items[0]);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        var end = items[^1].LocalToWindow(new Point(items[^1].Bounds.Width, 0));
        window.ProcessPointerMoved(new Point(end.X + 10, start.Y));
        Assert.True(items[0].IsDragging);
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        window.PrepareFrame(new Size(300, 100));

        window.Close();

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[^1]);
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);

        window.Show();
        UIToolkit.UpdateFrame(TimeSpan.FromSeconds(2));
        window.PrepareFrame(new Size(300, 100));
        Assert.False(items[0].IsDragging);
        Assert.Equal(1, reorderCount);
        window.Close();
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossClearsReplacementFocusWithoutRestoringItAfterLayout(bool closeScene)
    {
        var (window, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        window.PrepareFrame(new Size(600, 100));
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };
        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, window.FocusedElement);

        if (closeScene)
        {
            window.Close();
            window.Show();
        }
        else
        {
            UIToolkit.WindowManager.ProcessFocusChanged(false);
            UIToolkit.WindowManager.ProcessFocusChanged(true);
        }

        window.PrepareFrame(new Size(600, 100));

        Assert.Same(replacement, view.Selection.SelectedItem);
        Assert.Null(window.FocusedElement);
        window.Close();
    }

    [Theory]
    [InlineData("close")]
    [InlineData("disable")]
    [InlineData("detach")]
    public void DraggingNotificationCancellationDoesNotRestartAutoScroll(string cause)
    {
        var weakView = CreateCanceledDragStartup(cause);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weakView.TryGetTarget(out _));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<TabView> CreateCanceledDragStartup(string cause)
    {
        var (window, view, items) = OpenScene(6, canReorder: true, width: 300);
        var viewport = Assert.IsType<TabStripPanel>(view.Children[0]).Viewport;
        using var subscription = items[0].Subscribe(TabItem.IsDraggingProperty, (_, _) =>
        {
            if (!items[0].IsDragging)
                return;
            switch (cause)
            {
                case "close": window.Close(); break;
                case "disable": view.IsEnabled = false; break;
                case "detach": window.Content = null; break;
            }
        });
        var start = ItemCenter(items[0]);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(new Point(295, start.Y));
        Assert.False(items[0].IsDragging);
        if (!window.IsOpen)
            window.Show();
        view.IsEnabled = true;
        window.Content = view;
        try
        {
            UIToolkit.UpdateFrame(TimeSpan.Zero);
            window.PrepareFrame(new Size(300, 100));
            var offset = viewport.ScrollOffset;
            UIToolkit.UpdateFrame(TimeSpan.FromSeconds(1));
            window.PrepareFrame(new Size(300, 100));
            Assert.Equal(offset, viewport.ScrollOffset);
            Assert.False(items[0].IsDragging);
        }
        finally
        {
            window.Close();
        }

        return new WeakReference<TabView>(view);
    }

    [Fact]
    public void DisablingReorderingCancelsTheDrag()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        view.CanReorderTabs = false;

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        window.Close();
    }

    [Fact]
    public void ClickAfterAnUnchangedDragIsSuppressed()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        view.Selection.SelectedItem = items[0];
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[1]);
        var moved = new Point(start.X + 20, start.Y);

        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(moved);
        Assert.True(items[1].IsDragging);
        window.ProcessPointerReleased(moved, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.Same(items[1], view.Items[1]);
        Assert.Equal(0, reorderCount);
        window.Close();
    }

    [Fact]
    public void FocusTransfersToTheNewItemWhenTheOldContentWasFocused()
    {
        var (window, view, items) = OpenScene(2);
        var content = new Panel();
        var child = new TestControl { Focusable = true, Width = 20, Height = 20 };
        content.Children.Add(child);
        items[0].Content = content;
        window.PrepareFrame(new Size(600, 100));
        Assert.True(child.Focus());
        Assert.Same(child, window.FocusedElement);

        view.Selection.SelectedItem = items[1];

        Assert.Same(items[1], window.FocusedElement);
        window.Close();
    }

    [Theory]
    [InlineData("release")]
    [InlineData("scene")]
    public void AutoScrollStopsAfterCancellation(string finish)
    {
        var (window, view, items) = OpenScene(4, canReorder: true, width: 300, height: 100);
        var strip = Assert.IsType<TabStripPanel>(view.Children[0]);
        var viewport = strip.Viewport;
        var start = ItemCenter(items[0]);
        var edge = viewport.LocalToWindow(new Point(viewport.Bounds.Width - 2, viewport.Bounds.Height / 2));
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(edge);
        var before = viewport.ScrollOffset;
        UIToolkit.UpdateFrame(TimeSpan.FromSeconds(1));
        window.PrepareFrame(new Size(300, 100));
        Assert.Equal(before, viewport.ScrollOffset, 3);

        for (var frame = 1; frame <= 3; frame++)
        {
            UIToolkit.UpdateFrame(TimeSpan.FromSeconds(1 + frame * 0.03));
            window.PrepareFrame(new Size(300, 100));
        }

        var scrolled = viewport.ScrollOffset;
        if (finish == "scene")
        {
            window.Close();
            Assert.False(items[0].IsDragging);
            window.Show();
            UIToolkit.UpdateFrame(TimeSpan.FromSeconds(2));
            window.PrepareFrame(new Size(300, 100));
        }
        else
        {
            window.ProcessPointerReleased(new Point(260, 200), MouseButton.Left, KeyModifiers.None);
        }

        var settled = viewport.ScrollOffset;
        UIToolkit.UpdateFrame(TimeSpan.FromSeconds(3));
        window.PrepareFrame(new Size(300, 100));

        Assert.True(viewport.HasOverflow);
        Assert.Equal(before + TabView.AutoScrollSpeed * 0.09, scrolled, 3);
        Assert.Equal(settled, viewport.ScrollOffset, 3);
        window.Close();
    }

    [Fact]
    public void DragReorderedNotificationRejectsCollectionReentrancy()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        Exception? error = null;
        view.TabReordered += (_, _) => error = Record.Exception(() => view.Items.Clear());
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);

        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerMoved(end);
        window.PrepareFrame(new Size(600, 100));
        window.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(3, view.Items.Count);
        window.Close();
    }

    [Fact]
    public void FocusLossCancelsDragCandidateBeforeThreshold()
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[0]);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        UIToolkit.WindowManager.ProcessFocusChanged(false);
        UIToolkit.WindowManager.ProcessFocusChanged(true);
        window.ProcessPointerMoved(new Point(start.X + 100, start.Y));

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        window.Close();
    }

    [Fact]
    public void InteractiveHeaderDoesNotActivateItsTabWithoutHandlingClick()
    {
        var (window, view, items) = OpenScene(2, canReorder: true);
        var header = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[1].Header = header;
        window.PrepareFrame(new Size(600, 100));
        var point = header.LocalToWindow(new Point(10, 10));

        window.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);

        Assert.Same(header, window.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.False(items[1].IsDragging);
        window.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapeDuringDragSuppressesTheFollowingClick(bool crossDragThreshold)
    {
        var (window, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[1]);
        var moved = new Point(start.X + 10, start.Y);
        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        if (crossDragThreshold)
            window.ProcessPointerMoved(moved);
        window.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        window.PrepareFrame(new Size(600, 100));
        window.ProcessPointerReleased(start, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.False(items[1].IsDragging);

        window.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(start, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[1], view.Selection.SelectedItem);
        window.Close();
    }

    [Fact]
    public void BringIntoViewUsesContentCoordinatesAfterScrolling()
    {
        var (window, view, items) = OpenScene(6, width: 300);
        var viewport = Assert.IsType<TabStripPanel>(view.Children[0]).Viewport;
        view.Selection.SelectedItem = items[^1];
        window.PrepareFrame(new Size(300, 100));
        Assert.True(viewport.ScrollOffset > 0);

        view.Selection.SelectedItem = items[1];
        window.PrepareFrame(new Size(300, 100));

        Assert.True(items[1].Bounds.X >= 0);
        Assert.True(items[1].Bounds.X + items[1].Bounds.Width <= viewport.ViewportLength);
        window.Close();
    }

    [Fact]
    public void ReplacingItemWithFocusedContentTransfersFocusToTheNewSelection()
    {
        var (window, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        window.PrepareFrame(new Size(600, 100));
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };

        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, window.FocusedElement);
        window.PrepareFrame(new Size(600, 100));

        Assert.Same(replacement, view.Selection.SelectedItem);
        Assert.Same(replacement, window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void ReplacementFocusDoesNotOverrideLaterFocusWhenLayoutCompletes()
    {
        var (window, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        window.PrepareFrame(new Size(600, 100));
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };

        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, window.FocusedElement);
        Assert.True(items[1].Focus());
        window.PrepareFrame(new Size(600, 100));

        Assert.Same(items[1], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void RemovingItemWithFocusedContentMovesFocusToTheNextSelection()
    {
        var (window, view, items) = OpenScene(3);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[1].Content = content;
        view.Selection.SelectedItem = items[1];
        window.PrepareFrame(new Size(600, 100));
        Assert.True(content.Focus());
        Assert.Same(content, window.FocusedElement);

        view.Items.Remove(items[1]);
        window.PrepareFrame(new Size(600, 100));

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], window.FocusedElement);
        window.Close();
    }

    [Fact]
    public void MigratingItemWithFocusedContentMovesFocusToTheNextSelection()
    {
        var (window, view, items) = OpenScene(3);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        var destination = new Panel();
        items[1].Content = content;
        view.Selection.SelectedItem = items[1];
        window.PrepareFrame(new Size(600, 100));
        Assert.True(content.Focus());
        Assert.Same(content, window.FocusedElement);

        destination.Children.Add(items[1]);
        window.PrepareFrame(new Size(600, 100));

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], window.FocusedElement);
        window.Close();
    }

    private static (Window Window, TabView View, List<TabItem> Items) OpenScene(
        int itemCount,
        bool closable = false,
        bool canReorder = false,
        TabStripPlacement placement = TabStripPlacement.Top,
        double width = 600,
        double height = 100)
    {
        var view = new TabView
        {
            TabStripPlacement = placement,
            CanReorderTabs = canReorder
        };
        var items = new List<TabItem>();
        for (var index = 0; index < itemCount; index++)
        {
            var item = new TabItem
            {
                Header = new Panel { Width = 40, Height = 20 },
                IsClosable = closable
            };
            view.Items.Add(item);
            items.Add(item);
        }

        var window = new Window(view);
        window.Show();
        window.PrepareFrame(new Size(width, height));
        return (window, view, items);
    }

    private static Point ItemCenter(TabItem item)
    {
        var bounds = item.Bounds;
        return item.LocalToWindow(new Point(bounds.Width / 2, bounds.Height / 2));
    }

    private static Point CloseCenter(TabCloseButton close)
    {
        var bounds = close.Bounds;
        return close.LocalToWindow(new Point(bounds.Width / 2, bounds.Height / 2));
    }

    private sealed class TestControl : Control
    {
    }
}
