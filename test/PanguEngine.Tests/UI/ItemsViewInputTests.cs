using PanguEngine.Collections;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Selection;
using PanguEngine.UI.Styling;
using PanguEngine.UI.Templates;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class ItemsViewInputTests
{
    [Fact]
    [UIThreadTest(loadFont: true)]
    public void KeyboardNavigationKeepsControlMovementSeparateFromRangeSelection()
    {
        var view = CreateList();
        var window = Open(view);
        Assert.True(view.Focus());
        window.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.Down, KeyModifiers.Control, false);
        Assert.Equal(new[] { 0 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(Key.Down, KeyModifiers.Shift, false);
        Assert.Equal(new[] { 0, 1, 2 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, true);
        Assert.Equal(new[] { 0, 1 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(Key.End, KeyModifiers.Control, false);
        window.PrepareFrame(new Size(240, 160));
        Assert.Equal(new[] { 0, 1 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        Assert.True(view.Selection.IsSelected(99));
        window.ProcessKeyDown(Key.Up, KeyModifiers.Control, false);
        window.ProcessKeyDown(Key.Up, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal(Enumerable.Range(0, 98).Append(99), view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void NoneModeKeepsPointerAndKeyboardNavigationWithoutSelecting()
    {
        var roots = new Dictionary<int, UIElement>();
        var view = CreateList();
        view.SelectionMode = SelectionMode.None;
        view.ItemTemplate = new FuncDataTemplate<int>(index =>
        {
            var root = new Panel();
            roots[index] = root;
            return root;
        });
        var window = Open(view);
        Click(window, Center(roots[2]), KeyModifiers.None);
        window.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
        Assert.Empty(view.Selection.SelectedIndices);
        view.SelectionMode = SelectionMode.Single;
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        Assert.Equal(new[] { 3 }, view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void SourceEditsRemapRealizedContentSelectionAndNavigationWithoutJumpingTheOffset()
    {
        var view = CreateList();
        var source = (ObservableList<int>)view.ItemsSource!;
        var template = new RecyclingInputTemplate();
        view.ItemTemplate = template;
        var window = Open(view);
        Assert.True(view.Focus());
        window.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.Up, KeyModifiers.Control, false);
        window.PrepareFrame(new Size(240, 160));
        var currentRoot = template.Active[98];
        var bar = Descendants(view).OfType<ScrollBar>().Single();
        var offset = bar.Value;

        source.Insert(0, -1);
        window.PrepareFrame(new Size(240, 160));
        Assert.Equal(offset, bar.Value);
        Assert.Equal(new[] { 100 }, view.Selection.SelectedIndices);
        Assert.Equal(new[] { 99 }, view.Selection.SelectedItems);
        var current = Descendants(view).OfType<ItemContainer>().Single(item => item.Index == 99);
        Assert.Same(currentRoot, current.ContentRoot);
        Assert.True(current.HasPseudoClass(PseudoClass.Current));

        source.Move(100, 98);
        window.PrepareFrame(new Size(240, 160));
        Assert.Equal(offset, bar.Value);
        Assert.Equal(new[] { 98 }, view.Selection.SelectedIndices);
        Assert.Equal(new[] { 99 }, view.Selection.SelectedItems);
        current = Descendants(view).OfType<ItemContainer>().Single(item => item.Index == 100);
        Assert.Same(currentRoot, current.ContentRoot);
        Assert.True(current.HasPseudoClass(PseudoClass.Current));
        window.ProcessKeyDown(Key.Up, KeyModifiers.Shift, false);
        Assert.Equal(new[] { 98, 99 }, view.Selection.SelectedIndices);

        source.RemoveRange(0, 90);
        window.PrepareFrame(new Size(240, 160));
        Assert.True(bar.Value < offset);
        Assert.Equal(new[] { 8, 9 }, view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void SingleModeShiftNavigationSelectsTheTargetInsteadOfTogglingItOff()
    {
        var view = CreateList();
        view.SelectionMode = SelectionMode.Single;
        var window = Open(view);
        Assert.True(view.Focus());
        window.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        window.ProcessKeyDown(Key.Home, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal(new[] { 0 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(Key.Down, KeyModifiers.Control, false);
        Assert.Equal(new[] { 0 }, view.Selection.SelectedIndices);
        window.Close();
    }

    [Theory]
    [InlineData(Orientation.Horizontal, Key.Right, Key.Down)]
    [InlineData(Orientation.Vertical, Key.Down, Key.Right)]
    [UIThreadTest(loadFont: true)]
    public void GridNavigationRespectsVisualEdgesAndPartialLastLines(Orientation flow, Key crossKey, Key mainKey)
    {
        var view = new GridView<int>
        {
            ItemsSource = new ObservableList<int>(Enumerable.Range(0, 5)),
            Flow = flow,
            ItemWidth = 100,
            ItemHeight = 100,
            Width = 240,
            Height = 240
        };
        var window = new Window(view);
        window.Show();
        window.PrepareFrame(new Size(240, 240));
        Assert.True(view.Focus());
        window.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        window.ProcessKeyDown(crossKey, KeyModifiers.None, false);
        window.ProcessKeyDown(crossKey, KeyModifiers.None, false);
        Assert.Equal(new[] { 1 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(mainKey, KeyModifiers.None, false);
        Assert.Equal(new[] { 3 }, view.Selection.SelectedIndices);
        window.ProcessKeyDown(mainKey, KeyModifiers.None, false);
        Assert.Equal(new[] { 4 }, view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PointerModifiersSelectLinearRangesButChildButtonsKeepTheirClicks()
    {
        var roots = new Dictionary<int, UIElement>();
        var clicks = 0;
        var view = CreateList();
        view.ItemTemplate = new FuncDataTemplate<int>(index =>
        {
            UIElement root = index == 3 ? new Button { Content = "action" } : new Panel();
            if (root is Button button)
                button.Click += (_, _) => clicks++;
            roots[index] = root;
            return root;
        });
        var window = Open(view);
        Click(window, Center(roots[0]), KeyModifiers.None);
        window.PrepareFrame(new Size(240, 160));
        Click(window, Center(roots[2]), KeyModifiers.Control);
        window.PrepareFrame(new Size(240, 160));
        Click(window, Center(roots[1]), KeyModifiers.Shift);
        Assert.Equal(new[] { 1, 2 }, view.Selection.SelectedIndices);
        window.PrepareFrame(new Size(240, 160));
        Click(window, Center(roots[3]), KeyModifiers.None);
        window.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        Assert.Equal(1, clicks);
        Assert.Equal(new[] { 1, 2 }, view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ListClickHandlersCanConsumeTheClickOrRemoveTheRowBeforeDefaultSelection()
    {
        var first = new Panel();
        var second = new Panel();
        var source = new ObservableList<Panel>([first, second]);
        var view = new ListView<Panel> { ItemsSource = source, ItemExtent = 32, Width = 240, Height = 160 };
        var window = Open(view);
        view.PointerClicked += (_, args) =>
        {
            if (ReferenceEquals(args.Source, second))
                args.Handled = true;
            else
                source.RemoveAt(0);
        };

        Click(window, Center(second), KeyModifiers.None);
        Assert.Empty(view.Selection.SelectedIndices);
        Click(window, Center(first), KeyModifiers.None);
        Assert.Same(second, Assert.Single(source));
        Assert.Empty(view.Selection.SelectedIndices);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void RecyclingAPressedRootDoesNotDeliverOldReleaseOrClickToItsNewItem()
    {
        var template = new RecyclingInputTemplate();
        var view = CreateList();
        view.ItemsSource = new ObservableList<int>([0, 1]);
        view.ItemTemplate = template;
        view.Spacing = 400;
        var window = Open(view);
        var original = template.Active[0];
        window.ProcessPointerPressed(Center(original), MouseButton.Left, KeyModifiers.None);
        view.ScrollIntoView(1);
        window.PrepareFrame(new Size(240, 160));
        Assert.DoesNotContain(0, template.Active.Keys);
        Assert.Same(original, template.Active[1]);
        window.ProcessPointerReleased(Center(template.Active[1]), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, template.Releases);
        Assert.Equal(0, template.Clicks);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void WheelScrollingRecyclesOffscreenFocusedContentAndClearsFocus()
    {
        var roots = new Dictionary<int, Button>();
        var view = CreateList();
        view.ItemTemplate = new FuncDataTemplate<int>(index =>
        {
            var root = new Button();
            roots[index] = root;
            return root;
        });
        var window = Open(view);
        var original = roots[0];
        Assert.True(original.Focus());
        Assert.True(window.ProcessPointerWheel(new Point(60, 60), 0, -50, KeyModifiers.None));
        window.PrepareFrame(new Size(240, 160));
        Assert.Contains(roots.Keys, index => index > 20);
        Assert.Null(original.Parent);
        Assert.Null(window.FocusedElement);
        window.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void AxisChangesReconnectBarValuesAndShiftWheelScrolling(bool grid)
    {
        var roots = new Dictionary<int, UIElement>();
        var source = new ObservableList<int>(Enumerable.Range(0, 1000));
        var template = new FuncDataTemplate<int>(index =>
        {
            var root = new Panel();
            roots[index] = root;
            return root;
        });
        Control view = grid
            ? new GridView<int>
            {
                ItemsSource = source, ItemTemplate = template,
                ItemWidth = 32, ItemHeight = 32
            }
            : new ListView<int>
            {
                ItemsSource = source, ItemTemplate = template, ItemExtent = 32
            };
        view.Width = 240;
        view.Height = 160;
        view.Padding = Thickness.Zero;
        view.BorderThickness = Thickness.Zero;
        var window = Open(view);
        var verticalBar = Descendants(view).OfType<ScrollBar>()
            .Single(bar => bar.IsHitTestVisible && bar.Orientation == Orientation.Vertical);
        var before = Center(roots[0]);
        verticalBar.Value = 64;
        window.PrepareFrame(new Size(240, 160));
        Assert.Equal(before.Y - 64, Center(roots[0]).Y, 8);
        if (view is GridView<int> tiles)
            tiles.Flow = Orientation.Vertical;
        else
            ((ListView<int>)view).Orientation = Orientation.Horizontal;
        window.PrepareFrame(new Size(240, 160));
        var horizontalBar = Descendants(view).OfType<ScrollBar>()
            .Single(bar => bar.IsHitTestVisible && bar.Orientation == Orientation.Horizontal);
        Assert.Equal(0, horizontalBar.Value);
        var horizontal = Center(roots[0]);
        horizontalBar.Value = 32;
        window.PrepareFrame(new Size(240, 160));
        Assert.Equal(horizontal.X - 32, Center(roots[0]).X, 8);
        var afterBar = Center(roots[0]);
        Assert.True(window.ProcessPointerWheel(new Point(60, 60), 0, -1, KeyModifiers.Shift));
        window.PrepareFrame(new Size(240, 160));
        Assert.True(Center(roots[0]).X < afterBar.X);
        Assert.Equal(afterBar.Y, Center(roots[0]).Y, 8);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void WheelMovesTheOuterScrollViewAfterTheItemViewReachesItsBoundary()
    {
        var inner = new ListView<int>
        {
            ItemsSource = new ObservableList<int>(Enumerable.Range(0, 1000)),
            ItemTemplate = new FuncDataTemplate<int>(_ => new Panel()),
            ItemExtent = 32, Width = 200, Height = 160,
            Padding = Thickness.Zero, BorderThickness = Thickness.Zero
        };
        var content = new Canvas { Width = 240, Height = 1000 };
        content.Children.Add(inner);
        var outer = new ScrollView
        {
            Content = content, Width = 240, Height = 200,
            Padding = Thickness.Zero, BorderThickness = Thickness.Zero
        };
        var window = new Window(outer);
        window.Show();
        window.PrepareFrame(new Size(240, 200));
        var point = new Point(60, 60);
        Assert.True(window.ProcessPointerWheel(point, 0, -1, KeyModifiers.None));
        Assert.Equal(0, outer.Offset.Y);
        window.PrepareFrame(new Size(240, 200));
        inner.ScrollIntoView(999);
        window.PrepareFrame(new Size(240, 200));
        Assert.True(window.ProcessPointerWheel(point, 0, -1, KeyModifiers.None));
        Assert.True(outer.Offset.Y > 0);
        window.Close();
    }

    private sealed class RecyclingInputTemplate : IRecyclingDataTemplate
    {
        internal Dictionary<int, UIElement> Active { get; } = [];
        internal int Releases { get; private set; }
        internal int Clicks { get; private set; }

        public UIElement Build(object data)
        {
            var root = new Panel();
            root.PointerReleased += (_, args) =>
            {
                Releases++;
                args.Handled = true;
            };
            root.PointerClicked += (_, _) => Clicks++;
            Active.Add((int)data, root);
            return root;
        }

        public UIElement Update(object data, UIElement root)
        {
            Active.Add((int)data, root);
            return root;
        }

        public void Clear(object data, UIElement root) => Active.Remove((int)data);
    }

    private static IEnumerable<UIElement> Descendants(UIElement root)
    {
        if (root is not Container parent)
            yield break;
        foreach (var child in parent.ReadOnlyChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static ListView<int> CreateList() => new()
    {
        ItemsSource = new ObservableList<int>(Enumerable.Range(0, 100)),
        SelectionMode = SelectionMode.Multiple,
        Width = 240,
        Height = 160,
        ItemExtent = 32
    };

    private static Window Open(UIElement root)
    {
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(240, 160));
        return window;
    }

    private static void Click(Window window, Point point, KeyModifiers modifiers)
    {
        window.ProcessPointerPressed(point, MouseButton.Left, modifiers);
        window.ProcessPointerReleased(point, MouseButton.Left, modifiers);
    }

    private static Point Center(UIElement root) =>
        root.LocalToWindow(new Point(root.Bounds.Width / 2, root.Bounds.Height / 2));
}
