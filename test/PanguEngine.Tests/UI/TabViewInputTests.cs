using System.Runtime.CompilerServices;
using PanguEngine.Client.UI;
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
        var (manager, scene, view, items) = OpenScene(3);
        Assert.True(items[0].Focus());

        var windows = manager.Windows;
        windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);

        Assert.Same(items[1], scene.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);

        windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[2], scene.FocusedElement);

        windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[2], scene.FocusedElement);

        windows.ProcessKeyDown(Key.Left, KeyModifiers.None, false);
        Assert.Same(items[1], scene.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);
        manager.Close();
    }

    [Fact]
    public void HomeAndEndFocusTheFirstAndLastAvailableItem()
    {
        var (manager, scene, _, items) = OpenScene(3);
        Assert.True(items[1].Focus());

        manager.Windows.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Same(items[2], scene.FocusedElement);

        manager.Windows.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        Assert.Same(items[0], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void EnterAndSpaceActivateTheFocusedTab()
    {
        var (manager, scene, view, items) = OpenScene(3);
        Assert.True(items[1].Focus());

        manager.Windows.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Same(items[1], scene.FocusedElement);

        view.Selection.SelectedItem = items[0];
        Assert.True(items[2].Focus());

        manager.Windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        Assert.Same(items[2], view.Selection.SelectedItem);
        manager.Close();
    }

    [Fact]
    public void ControlTabCyclesSelectionAndFocus()
    {
        var (manager, scene, view, items) = OpenScene(3);
        Assert.True(items[0].Focus());

        manager.Windows.ProcessKeyDown(Key.Tab, KeyModifiers.Control, false);

        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Same(items[1], scene.FocusedElement);

        manager.Windows.ProcessKeyDown(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, false);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.Same(items[0], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void ControlF4RequestsCloseOfTheSelectedClosableTabOnce()
    {
        var (manager, _, view, items) = OpenScene(2, closable: true);
        view.Selection.SelectedItem = items[1];
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(items[1].Focus());
        var requested = new List<TabItem>();
        view.TabCloseRequested += (_, args) => requested.Add(args.Item);

        manager.Windows.ProcessKeyDown(Key.F4, KeyModifiers.Control, false);

        Assert.Same(items[1], Assert.Single(requested));

        manager.Windows.ProcessKeyDown(Key.F4, KeyModifiers.Control, isRepeat: true);

        Assert.Single(requested);
        manager.Close();
    }

    [Fact]
    public void ControlF4IsIgnoredWhenTheSelectedTabIsNotClosable()
    {
        var (manager, _, view, items) = OpenScene(2);
        Assert.True(items[0].Focus());
        var count = 0;
        view.TabCloseRequested += (_, _) => count++;

        manager.Windows.ProcessKeyDown(Key.F4, KeyModifiers.Control, false);

        Assert.Equal(0, count);
        manager.Close();
    }

    [Fact]
    public void VerticalPlacementUsesUpAndDownKeys()
    {
        var (manager, scene, _, items) = OpenScene(3, placement: TabStripPlacement.Left, width: 400, height: 300);
        Assert.True(items[0].Focus());

        var windows = manager.Windows;
        windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Same(items[0], scene.FocusedElement);

        windows.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        Assert.Same(items[1], scene.FocusedElement);

        windows.ProcessKeyDown(Key.Up, KeyModifiers.None, false);
        Assert.Same(items[0], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void HandledChildKeyStopsViewShortcuts()
    {
        var (manager, scene, _, items) = OpenScene(3);
        Assert.True(items[0].Focus());
        items[0].KeyDown += (_, args) => args.Handled = true;

        manager.Windows.ProcessKeyDown(Key.Right, KeyModifiers.None, false);

        Assert.Same(items[0], scene.FocusedElement);
        manager.Close();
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
        var manager = new UIManager();
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(600, 300), 0);
        Assert.True(other.Focus());
        var selected = view.Selection.SelectedItem;

        manager.Windows.ProcessKeyDown(Key.Tab, KeyModifiers.Control, false);

        Assert.Same(selected, view.Selection.SelectedItem);
        Assert.Same(other, scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void RemovingTheFocusedSelectedItemMovesFocusToTheNextSelection()
    {
        var (manager, scene, view, items) = OpenScene(3);
        view.Selection.SelectedItem = items[1];
        Assert.True(items[1].Focus());

        view.Items.Remove(items[1]);
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void PointerClickSelectsTabWhenReorderingIsDisabled()
    {
        var (manager, _, view, items) = OpenScene(3);
        var target = ItemCenter(items[1]);

        manager.Windows.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[1], view.Selection.SelectedItem);
        manager.Close();
    }

    [Fact]
    public void CloseButtonClickRequestsCloseWithoutSelecting()
    {
        var (manager, _, view, items) = OpenScene(2, closable: true);
        view.Selection.SelectedItem = items[1];
        manager.UpdateFrame(new Size(600, 100), 0);
        var close = Assert.Single(items[0].Children.OfType<TabCloseButton>());
        var target = CloseCenter(close);
        Assert.Same(close, manager.CurrentMenu!.HitTest(target));
        TabItem? requested = null;
        view.TabCloseRequested += (_, args) => requested = args.Item;

        manager.Windows.ProcessPointerPressed(target, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(target, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], requested);
        Assert.Same(items[1], view.Selection.SelectedItem);
        Assert.Equal(2, view.Items.Count);
        manager.Close();
    }

    [Fact]
    public void DragCommitsReorderingOnReleaseInsideTheStrip()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var reordered = new List<TabReorderedEventArgs>();
        view.TabReordered += (_, args) => reordered.Add(args);
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);

        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(end);
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(items[0].IsDragging);
        Assert.True(items[0].HasPseudoClass(PseudoClass.Dragging));
        windows.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);

        Assert.False(items[0].IsDragging);
        Assert.False(items[0].HasPseudoClass(PseudoClass.Dragging));
        Assert.Same(items[1], view.Items[0]);
        Assert.Same(items[2], view.Items[1]);
        Assert.Same(items[0], view.Items[2]);
        var args = Assert.Single(reordered);
        Assert.Same(items[0], args.Item);
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(2, args.NewIndex);
        manager.Close();
    }

    [Fact]
    public void EscapeCancelsAnActiveDragWithoutReordering()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        Assert.Equal(0, reorderCount);
        manager.Close();
    }

    [Fact]
    public void ReleaseOutsideTheStripCancelsTheDrag()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(end);

        windows.ProcessPointerReleased(new Point(start.X + 400, 200), MouseButton.Left, KeyModifiers.None);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        Assert.Equal(0, reorderCount);
        manager.Close();
    }

    [Fact]
    public void FocusLossCommitsTheDragWithoutClickOrDuplicateReorder()
    {
        var (manager, scene, view, items) = OpenScene(3, canReorder: true);
        var reorderCount = 0;
        var clickCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        view.PointerClicked += (_, _) => clickCount++;
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        windows.ProcessFocusChanged(false);

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[2]);
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
        Assert.Null(scene.FocusedElement);

        windows.ProcessFocusChanged(true);
        windows.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
        Assert.Null(scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void ClosingMenuCommitsDragWithoutClickOrDuplicateReorder()
    {
        var (manager, scene, view, items) = OpenScene(6, canReorder: true, width: 300);
        var reorderCount = 0;
        var clickCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        view.PointerClicked += (_, _) => clickCount++;
        var start = ItemCenter(items[0]);
        manager.Windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        var end = items[^1].LocalToWindow(new Point(items[^1].LayoutBounds.Width, 0));
        manager.Windows.ProcessPointerMoved(new Point(end.X + 10, start.Y));
        Assert.True(items[0].IsDragging);
        manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.Zero);

        manager.Close();

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[^1]);
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);

        manager.Open(scene);
        manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(2));
        Assert.False(items[0].IsDragging);
        Assert.Equal(1, reorderCount);
        manager.Close();
        Assert.Equal(1, reorderCount);
        Assert.Equal(0, clickCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputLossClearsReplacementFocusWithoutRestoringItAfterLayout(bool closeScene)
    {
        var (manager, scene, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };
        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, scene.FocusedElement);

        if (closeScene)
        {
            manager.Close();
            manager.Open(scene);
        }
        else
        {
            manager.Windows.ProcessFocusChanged(false);
            manager.Windows.ProcessFocusChanged(true);
        }

        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(replacement, view.Selection.SelectedItem);
        Assert.Null(scene.FocusedElement);
        manager.Close();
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
        var (manager, scene, view, items) = OpenScene(6, canReorder: true, width: 300);
        var viewport = Assert.IsType<TabStripPanel>(view.Children[0]).Viewport;
        using var subscription = items[0].Subscribe(TabItem.IsDraggingProperty, (_, _) =>
        {
            if (!items[0].IsDragging)
                return;
            switch (cause)
            {
                case "close": manager.Close(); break;
                case "disable": view.IsEnabled = false; break;
                case "detach": scene.Content = null; break;
            }
        });
        var start = ItemCenter(items[0]);
        manager.Windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerMoved(new Point(295, start.Y));
        Assert.False(items[0].IsDragging);
        if (!scene.IsOpen)
            manager.Open(scene);
        view.IsEnabled = true;
        scene.Content = view;
        try
        {
            manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.Zero);
            var offset = viewport.ScrollOffset;
            manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(1));
            Assert.Equal(offset, viewport.ScrollOffset);
            Assert.False(items[0].IsDragging);
        }
        finally
        {
            manager.Close();
        }

        return new WeakReference<TabView>(view);
    }

    [Fact]
    public void DisablingReorderingCancelsTheDrag()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);
        manager.Windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerMoved(end);
        Assert.True(items[0].IsDragging);

        view.CanReorderTabs = false;

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        manager.Close();
    }

    [Fact]
    public void ClickAfterAnUnchangedDragIsSuppressed()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        view.Selection.SelectedItem = items[0];
        var reorderCount = 0;
        view.TabReordered += (_, _) => reorderCount++;
        var start = ItemCenter(items[1]);
        var moved = new Point(start.X + 20, start.Y);

        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(moved);
        Assert.True(items[1].IsDragging);
        windows.ProcessPointerReleased(moved, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.Same(items[1], view.Items[1]);
        Assert.Equal(0, reorderCount);
        manager.Close();
    }

    [Fact]
    public void FocusTransfersToTheNewItemWhenTheOldContentWasFocused()
    {
        var (manager, scene, view, items) = OpenScene(2);
        var content = new Panel();
        var child = new TestControl { Focusable = true, Width = 20, Height = 20 };
        content.Children.Add(child);
        items[0].Content = content;
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(child.Focus());
        Assert.Same(child, scene.FocusedElement);

        view.Selection.SelectedItem = items[1];

        Assert.Same(items[1], scene.FocusedElement);
        manager.Close();
    }

    [Theory]
    [InlineData("release")]
    [InlineData("scene")]
    public void AutoScrollStopsAfterCancellation(string finish)
    {
        var (manager, scene, view, items) = OpenScene(4, canReorder: true, width: 300, height: 100);
        var strip = Assert.IsType<TabStripPanel>(view.Children[0]);
        var viewport = strip.Viewport;
        var start = ItemCenter(items[0]);
        var edge = viewport.LocalToWindow(new Point(viewport.LayoutBounds.Width - 2, viewport.LayoutBounds.Height / 2));
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(edge);
        var before = viewport.ScrollOffset;
        manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(1));
        Assert.Equal(before, viewport.ScrollOffset, 3);

        for (var frame = 1; frame <= 3; frame++)
        {
            manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(1 + frame * 0.03));
        }

        var scrolled = viewport.ScrollOffset;
        if (finish == "scene")
        {
            manager.Close();
            Assert.False(items[0].IsDragging);
            manager.Open(scene);
            manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(2));
        }
        else
        {
            windows.ProcessPointerReleased(new Point(260, 200), MouseButton.Left, KeyModifiers.None);
        }

        var settled = viewport.ScrollOffset;
        manager.UpdateFrame(new Size(300, 100), 0, TimeSpan.FromSeconds(3));

        Assert.True(viewport.HasOverflow);
        Assert.Equal(before + TabView.AutoScrollSpeed * 0.09, scrolled, 3);
        Assert.Equal(settled, viewport.ScrollOffset, 3);
        manager.Destroy();
    }

    [Fact]
    public void DragReorderedNotificationRejectsCollectionReentrancy()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        Exception? error = null;
        view.TabReordered += (_, _) => error = Record.Exception(() => view.Items.Clear());
        var start = ItemCenter(items[0]);
        var end = new Point(start.X + 400, start.Y);

        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerMoved(end);
        manager.UpdateFrame(new Size(600, 100), 0);
        windows.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(3, view.Items.Count);
        manager.Close();
    }

    [Fact]
    public void FocusLossCancelsDragCandidateBeforeThreshold()
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[0]);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessFocusChanged(false);
        windows.ProcessFocusChanged(true);
        windows.ProcessPointerMoved(new Point(start.X + 100, start.Y));

        Assert.False(items[0].IsDragging);
        Assert.Same(items[0], view.Items[0]);
        manager.Close();
    }

    [Fact]
    public void InteractiveHeaderDoesNotActivateItsTabWithoutHandlingClick()
    {
        var (manager, scene, view, items) = OpenScene(2, canReorder: true);
        var header = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[1].Header = header;
        manager.UpdateFrame(new Size(600, 100), 0);
        var point = header.LocalToWindow(new Point(10, 10));

        manager.Windows.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);

        Assert.Same(header, scene.FocusedElement);
        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.False(items[1].IsDragging);
        manager.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapeDuringDragSuppressesTheFollowingClick(bool crossDragThreshold)
    {
        var (manager, _, view, items) = OpenScene(3, canReorder: true);
        var start = ItemCenter(items[1]);
        var moved = new Point(start.X + 10, start.Y);
        var windows = manager.Windows;
        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        if (crossDragThreshold)
            windows.ProcessPointerMoved(moved);
        windows.ProcessKeyDown(Key.Escape, KeyModifiers.None, false);
        manager.UpdateFrame(new Size(600, 100), 0);
        windows.ProcessPointerReleased(start, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[0], view.Selection.SelectedItem);
        Assert.False(items[1].IsDragging);

        windows.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        windows.ProcessPointerReleased(start, MouseButton.Left, KeyModifiers.None);

        Assert.Same(items[1], view.Selection.SelectedItem);
        manager.Close();
    }

    [Fact]
    public void BringIntoViewUsesContentCoordinatesAfterScrolling()
    {
        var (manager, _, view, items) = OpenScene(6, width: 300);
        var viewport = Assert.IsType<TabStripPanel>(view.Children[0]).Viewport;
        view.Selection.SelectedItem = items[^1];
        manager.UpdateFrame(new Size(300, 100), 0);
        Assert.True(viewport.ScrollOffset > 0);

        view.Selection.SelectedItem = items[1];
        manager.UpdateFrame(new Size(300, 100), 0);

        Assert.True(items[1].LayoutBounds.X >= 0);
        Assert.True(items[1].LayoutBounds.X + items[1].LayoutBounds.Width <= viewport.ViewportLength);
        manager.Close();
    }

    [Fact]
    public void ReplacingItemWithFocusedContentTransfersFocusToTheNewSelection()
    {
        var (manager, scene, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };

        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, scene.FocusedElement);
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(replacement, view.Selection.SelectedItem);
        Assert.Same(replacement, scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void ReplacementFocusDoesNotOverrideLaterFocusWhenLayoutCompletes()
    {
        var (manager, scene, view, items) = OpenScene(2);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[0].Content = content;
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(content.Focus());
        var replacement = new TabItem { Header = new Panel { Width = 40, Height = 20 } };

        view.Items[0] = replacement;
        Assert.False(replacement.IsArrangeValid);
        Assert.Same(replacement, scene.FocusedElement);
        Assert.True(items[1].Focus());
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(items[1], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void RemovingItemWithFocusedContentMovesFocusToTheNextSelection()
    {
        var (manager, scene, view, items) = OpenScene(3);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        items[1].Content = content;
        view.Selection.SelectedItem = items[1];
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(content.Focus());
        Assert.Same(content, scene.FocusedElement);

        view.Items.Remove(items[1]);
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], scene.FocusedElement);
        manager.Close();
    }

    [Fact]
    public void MigratingItemWithFocusedContentMovesFocusToTheNextSelection()
    {
        var (manager, scene, view, items) = OpenScene(3);
        var content = new TestControl { Focusable = true, Width = 40, Height = 20 };
        var destination = new Panel();
        items[1].Content = content;
        view.Selection.SelectedItem = items[1];
        manager.UpdateFrame(new Size(600, 100), 0);
        Assert.True(content.Focus());
        Assert.Same(content, scene.FocusedElement);

        destination.Children.Add(items[1]);
        manager.UpdateFrame(new Size(600, 100), 0);

        Assert.Same(items[2], view.Selection.SelectedItem);
        Assert.Same(items[2], scene.FocusedElement);
        manager.Close();
    }

    private static (UIManager Manager, GameMenu Menu, TabView View, List<TabItem> Items) OpenScene(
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

        var manager = new UIManager();
        var scene = new GameMenu(view);
        manager.Open(scene);
        manager.UpdateFrame(new Size(width, height), 0);
        return (manager, scene, view, items);
    }

    private static Point ItemCenter(TabItem item)
    {
        var bounds = item.LayoutBounds;
        return item.LocalToWindow(new Point(bounds.Width / 2, bounds.Height / 2));
    }

    private static Point CloseCenter(TabCloseButton close)
    {
        var bounds = close.LayoutBounds;
        return close.LocalToWindow(new Point(bounds.Width / 2, bounds.Height / 2));
    }

    private sealed class TestControl : Control
    {
    }
}