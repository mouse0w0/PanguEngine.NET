using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class TextAreaTests
{
    [Theory]
    [InlineData(TextWrapping.NoWrap, 1d, false)]
    [InlineData(TextWrapping.Wrap, 1.25d, true)]
    [UIThreadTest(loadFont: true)]
    public void ScrollBarsTouchTheInnerBorderWhileTextRetainsPadding(
        TextWrapping wrapping, double scale, bool useLayoutRounding)
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat(new string('W', 80), 30)),
            Wrapping = wrapping, Width = 240, Height = 120,
            BorderThickness = new Thickness(1.25)
        };
        var scene = OpenArea(area);
        scene.Scale = scale;
        scene.UseLayoutRounding = useLayoutRounding;
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        var vertical = scroll.Children.OfType<ScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Vertical);
        var horizontal = scroll.Children.OfType<ScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Horizontal);

        var padding = new Thickness(8.25, 6.25, 10.25, 7.25);
        scene.SetStyleSheets([StyleSheet.Parse(".text-area-content { padding: 6.25px 10.25px 7.25px 8.25px; }")]);
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400 * scale, 300 * scale));
        var border = useLayoutRounding
            ? LayoutHelper.RoundLayoutThickness(area.BorderThickness, scale)
            : area.BorderThickness;
        var textPadding = useLayoutRounding ? LayoutHelper.RoundLayoutThickness(padding, scale) : padding;
        Assert.Equal(border.Left, scroll.Bounds.X, 6);
        Assert.Equal(border.Top, scroll.Bounds.Y, 6);
        Assert.Equal(area.Bounds.Width - border.Right,
            scroll.Bounds.X + scroll.Bounds.Width, 6);
        Assert.Equal(area.Bounds.Height - border.Bottom,
            scroll.Bounds.Y + scroll.Bounds.Height, 6);
        Assert.True(vertical.IsHitTestVisible);
        Assert.Equal(scroll.Bounds.Width, vertical.Bounds.X + vertical.Bounds.Width, 6);
        if (wrapping == TextWrapping.NoWrap)
        {
            Assert.True(horizontal.IsHitTestVisible);
            Assert.Equal(scroll.Bounds.Height, horizontal.Bounds.Y + horizontal.Bounds.Height, 6);
        }
        else
            Assert.False(horizontal.IsHitTestVisible);

        var drawnOrigin = GetTextOrigin(scene);
        var origin = area.WindowToLocal(new Point(drawnOrigin.X / scale, drawnOrigin.Y / scale));
        Assert.Equal(border.Left + textPadding.Left, origin.X, 6);
        Assert.Equal(border.Top + textPadding.Top, origin.Y, 6);
        var clip = scene.CreateDrawCommandList().TakeWhile(command => command is not DrawTextCommand)
            .OfType<PushClipCommand>().Last().Clip;
        Assert.Equal(scroll.Viewport.Width, clip.Width, 6);
        Assert.Equal(scroll.Viewport.Height, clip.Height, 6);
        scene.Close();
    }

    [Theory]
    [InlineData("Sample")]
    [InlineData("")]
    [UIThreadTest(loadFont: true)]
    public void TextAndPlaceholderFollowTextAreaTypographyWhenScrollViewOverridesInheritance(string text)
    {
        var area = new TextArea
        {
            Text = text, Placeholder = "Sample", FontSize = 16, LineHeight = 1, TextShadow = [new TextShadow(2, 1)],
            Wrapping = TextWrapping.NoWrap,
            Width = 240, Height = 120
        };
        var scene = OpenArea(area);
        var size = new Size(400, 300);
        scene.SetStyleSheets([StyleSheet.Parse(
            "ScrollView { font-size: 14px; line-height: 1.5; color: #ff0000; text-shadow: none; }")]);
        scene.PrepareFrame(size);
        var initial = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
        Assert.Equal(16d, initial.FontSize);
        Assert.Equal(text.Length == 0 ? area.PlaceholderColor : area.Color, initial.Color);
        Assert.Equal(area.Color, initial.ShadowColor);
        Assert.Equal(new TextShadow(2, 1), Assert.Single(initial.Shadows));

        area.FontSize = 24;
        scene.PrepareFrame(size);
        var enlarged = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
        Assert.Equal(24d, enlarged.FontSize);
        Assert.True(enlarged.Layout.Width > initial.Layout.Width);

        area.LineHeight = 2;
        scene.PrepareFrame(size);
        var spaced = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
        Assert.Equal(enlarged.Layout.Height * 2, spaced.Layout.Height, 6);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ContentPaddingAndManualScrollingSurviveLayoutUntilCaretNavigation()
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat(new string('M', 40), 30)),
            Width = 240, Height = 120, MinWidth = 0, Wrapping = TextWrapping.NoWrap
        };
        var scene = OpenArea(area);
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        var content = Assert.IsAssignableFrom<Region>(scroll.Content);
        content.Padding = new Thickness(24, 30, 40, 42);
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        Assert.Equal(layout.Height + 72, scroll.Extent.Height, 6);
        var before = GetTextOrigin(scene);

        scroll.ScrollTo(12, 18);
        scene.PrepareFrame(new Size(400, 300));

        Assert.Equal(12, scroll.Offset.X);
        Assert.Equal(18, scroll.Offset.Y);
        var after = GetTextOrigin(scene);
        Assert.Equal(before.X - scroll.Offset.X, after.X, 6);
        Assert.Equal(before.Y - scroll.Offset.Y, after.Y, 6);
        area.Width -= 1;
        scene.PrepareFrame(new Size(400, 300));
        Assert.Equal(after, GetTextOrigin(scene));
        Assert.True(area.Focus());
        scene.ProcessKeyDown(Key.End, KeyModifiers.Control, false);
        scene.PrepareFrame(new Size(400, 300));
        var origin = GetTextOrigin(scene);
        var top = scroll.LocalToWindow(new Point(scroll.ContentBounds.X, scroll.ContentBounds.Y)).Y;
        var line = layout.Lines[^1];
        var left = scroll.LocalToWindow(new Point(scroll.ContentBounds.X, scroll.ContentBounds.Y)).X;
        Assert.True(origin.X + line.Width + 1 <= left + scroll.Viewport.Width + 0.000001);
        Assert.True(origin.Y + line.Y >= top);
        Assert.True(origin.Y + line.Y + line.Height <= top + scroll.Viewport.Height + 0.000001);
        scene.ProcessKeyDown(Key.Home, KeyModifiers.Control, false);
        scene.PrepareFrame(new Size(400, 300));
        origin = GetTextOrigin(scene);
        Assert.Equal(Point.Zero, scroll.Offset);
        Assert.Equal(top + content.ContentBounds.Y, origin.Y, 6);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PendingCssChangesKeepTheCaretVisibilityRequestUntilLayout()
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat("line", 30)),
            Width = 240, Height = 120, MinWidth = 0
        };
        var scene = OpenArea(area);
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));

        scene.SetStyleSheets([StyleSheet.Parse(".text-area-content { padding: 90px 8px 6px; }")]);
        area.Select(area.Text.Length, 0);
        scene.PrepareFrame(new Size(400, 300));

        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        var origin = GetTextOrigin(scene);
        var top = scroll.LocalToWindow(Point.Zero).Y;
        var last = layout.Lines[^1];
        Assert.True(origin.Y + last.Y >= top - 0.000001);
        Assert.True(origin.Y + last.Y + last.Height <= top + scroll.Viewport.Height + 0.000001);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void StyleNotificationsCanUpdateSelectionWithoutReenteringStyles()
    {
        var area = new TextArea { Text = "original", Width = 240, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        using var subscription = area.Subscribe(Region.PaddingProperty, (_, _) => area.Select(0, 0));
        scene.SetStyleSheets([StyleSheet.Parse("TextArea { padding: 4px; }")]);

        scene.PrepareFrame(new Size(400, 300));

        Assert.Equal(0, area.CaretIndex);
        Assert.True(area.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void DraggingAnUnfocusedScrolledAreaUsesVisibleTextAndPreservesFractionalOffset()
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat("abcdefghij", 30)),
            Width = 240, Height = 120, MinWidth = 0
        };
        var scene = OpenArea(area);
        scene.UseLayoutRounding = true;
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        scroll.ScrollTo(0, 18.25);
        scene.PrepareFrame(new Size(400, 300));
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        var origin = GetTextOrigin(scene);
        var start = new Point(origin.X + 1, origin.Y + layout.Lines[2].Y + layout.Lines[2].Height / 2);
        var end = new Point(origin.X + layout.Lines[3].Width - 1,
            origin.Y + layout.Lines[3].Y + layout.Lines[3].Height / 2);

        scene.ProcessPointerPressed(start, MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerMoved(end);
        scene.ProcessPointerReleased(end, MouseButton.Left, KeyModifiers.None);

        Assert.True(area.IsFocused);
        Assert.Equal(layout.Lines[2].Start, area.SelectionStart);
        Assert.Equal(layout.Lines[3].Start + layout.Lines[3].Length, area.CaretIndex);
        Assert.Equal(18.25, scroll.Offset.Y);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ReturningToTheStartWithLargePaddingKeepsTheCaretVisible()
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat(new string('M', 40), 30)),
            Width = 100, Height = 60, MinWidth = 0, Wrapping = TextWrapping.NoWrap
        };
        var scene = OpenArea(area);
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        Assert.IsAssignableFrom<Region>(scroll.Content).Padding = new Thickness(150, 80, 8, 6);
        scene.PrepareFrame(new Size(400, 300));
        Assert.True(area.Focus());
        scene.ProcessKeyDown(Key.End, KeyModifiers.Control, false);
        scene.PrepareFrame(new Size(400, 300));

        scene.ProcessKeyDown(Key.Home, KeyModifiers.Control, false);
        scene.PrepareFrame(new Size(400, 300));

        var origin = GetTextOrigin(scene);
        var start = scroll.LocalToWindow(Point.Zero);
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        Assert.True(origin.X >= start.X && origin.X + 1 <= start.X + scroll.Viewport.Width);
        Assert.True(origin.Y >= start.Y && origin.Y + layout.Lines[0].Height <= start.Y + scroll.Viewport.Height);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void WrappedNewlineMarkerRemainsVisibleWhenPaddingExceedsTheViewport()
    {
        var area = new TextArea { Text = "汉\n", Width = 20, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        scene.PrepareFrame(new Size(400, 300));
        var content = Assert.IsAssignableFrom<Region>(scroll.Content);
        Assert.True(scroll.Viewport.Width > 0 && scroll.Viewport.Width < content.ContentBounds.X);
        Assert.True(area.Focus());
        area.Select(1, 1);
        scene.PrepareFrame(new Size(400, 300));
        var marker = scene.CreateDrawCommandList().OfType<FillRectangleCommand>()
            .Last(command => command.Color == area.SelectionBackgroundColor);
        var textOrigin = GetTextOrigin(scene);
        var left = scroll.LocalToWindow(Point.Zero).X;
        Assert.True(textOrigin.X + marker.Bounds.X >= left - 0.000001);
        Assert.True(textOrigin.X + marker.Bounds.X + marker.Bounds.Width <= left + scroll.Viewport.Width + 0.000001);
        scene.Close();
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(1.25d)]
    [UIThreadTest(loadFont: true)]
    public void RoundedScrollingKeepsTheWholeCaretInsideTheViewport(double scale)
    {
        var area = new TextArea
        {
            Text = string.Concat(Enumerable.Repeat("Wi", 100)),
            Width = 100, Height = 80, MinWidth = 0, Wrapping = TextWrapping.NoWrap
        };
        var scene = OpenArea(area);
        scene.Scale = scale;
        scene.UseLayoutRounding = true;
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400 * scale, 300 * scale));
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        var content = Assert.IsAssignableFrom<Region>(scroll.Content);
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        var glyph = layout.Lines[0].GlyphRuns.SelectMany(run => run.Glyphs).First(glyph =>
        {
            var x = (content.ContentBounds.X + glyph.X) * scale;
            var fraction = x - Math.Floor(x);
            return glyph.X > scroll.Viewport.Width && fraction > 0.05 && fraction < 0.45;
        });
        Assert.True(area.Focus());

        area.Select(glyph.Cluster, 0);
        scene.PrepareFrame(new Size(400 * scale, 300 * scale));

        var caret = scene.CreateDrawCommandList().OfType<FillRectangleCommand>()
            .Last(command => command.Color == area.CaretColor);
        var origin = GetTextOrigin(scene);
        var left = scroll.LocalToWindow(Point.Zero).X * scale;
        Assert.True(origin.X + caret.Bounds.X * scale >= left - 0.000001);
        Assert.True(origin.X + (caret.Bounds.X + caret.Bounds.Width) * scale <=
                    left + scroll.Viewport.Width * scale + 0.000001);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void EnterAndTypingShareTheExistingUndoGroup()
    {
        var area = new TextArea { Text = "first" };
        var scene = OpenForKeyboard(area);

        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        scene.ProcessTextInput("next");

        Assert.Equal("first\nnext", area.Text);
        area.Undo();
        Assert.Equal("first", area.Text);
        area.Redo();
        Assert.Equal("first\nnext", area.Text);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void VerticalNavigationKeepsItsHorizontalTargetAcrossShortLines()
    {
        var area = new TextArea { Text = "MMMM\nM\nMMMM", Width = 240, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        Assert.True(area.Focus());
        area.Select(3, 0);

        scene.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        Assert.Equal(6, area.CaretIndex);
        scene.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        Assert.Equal(10, area.CaretIndex);
        scene.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Up, KeyModifiers.None, false);
        Assert.Equal(5, area.CaretIndex);
        area.Select(10, 0);
        scene.ProcessKeyDown(Key.Home, KeyModifiers.Shift, false);
        Assert.Equal("MMM", area.SelectedText);
        scene.ProcessKeyDown(Key.Home, KeyModifiers.Control, false);
        Assert.Equal(0, area.CaretIndex);
        scene.ProcessKeyDown(Key.End, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal(area.Text, area.SelectedText);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void CrLfAndTrailingEmptyLinesHaveEditableBoundaries()
    {
        var area = new TextArea { Text = "a\r\n\n", Width = 240, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        Assert.True(area.Focus());
        Assert.Throws<ArgumentOutOfRangeException>(() => area.Select(2, 0));
        area.Select(1, 0);

        scene.ProcessKeyDown(Key.Right, KeyModifiers.Shift, false);
        Assert.Equal("\r\n", area.SelectedText);
        scene.ProcessKeyDown(Key.Delete, KeyModifiers.None, false);
        Assert.Equal("a\n", area.Text);
        area.Undo();
        scene.PrepareFrame(new Size(400, 300));

        Assert.Equal(3, Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout.Lines.Count);
        scene.ProcessKeyDown(Key.End, KeyModifiers.Control, false);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.Shift, false);
        Assert.Equal("a\r\n\n\n", area.Text);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void TabCharactersBecomeSingleSpacesAndTabKeysPassThrough()
    {
        var area = new TextArea();
        var scene = OpenForKeyboard(area);

        Assert.False(scene.ProcessKeyDown(Key.Tab, KeyModifiers.None, false));
        Assert.False(scene.ProcessKeyDown(Key.Tab, KeyModifiers.Shift, false));
        Assert.Equal(string.Empty, area.Text);
        area.Text = "replace";
        area.SelectAll();
        scene.ProcessTextInput("\t");
        Assert.Equal(" ", area.Text);
        Assert.Equal(0, area.SelectionLength);
        area.Undo();
        Assert.Equal("replace", area.Text);
        area.Redo();
        Assert.Equal(" ", area.Text);
        UIToolkit.Clipboard.SetText("a\tb");
        area.SelectAll();
        area.Paste();
        Assert.Equal("a b", area.Text);
        area.Undo();
        Assert.Equal(" ", area.Text);
        area.Redo();
        Assert.Equal("a b", area.Text);
        area.Text = "\t\t";
        Assert.Equal("  ", area.Text);
        Assert.Equal(2, area.CaretIndex);
        area.SetValue(TextInputBase.TextProperty, "a\tb");
        Assert.Equal("a b", area.Text);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void BoundTextNormalizesTabsBeforeNotifyingAndEqualWritesKeepHistory()
    {
        var input = new TextArea();
        var source = new Text { Content = "a\tb" };
        input.Bind(TextInputBase.TextProperty, source, Text.ContentProperty);
        Assert.Equal("a b", input.Text);
        Assert.Equal("a\tb", source.Content);
        var scene = OpenForKeyboard(input);
        scene.ProcessTextInput("c");
        Assert.Equal("a bc", input.Text);
        Assert.True(input.CanUndo);
        input.SetValue(TextInputBase.TextProperty, "a\tbc");
        Assert.True(input.CanUndo);
        string? published = null;
        using var subscription = input.Subscribe(TextInputBase.TextProperty, (_, args) =>
        {
            published = args.NewValue;
            Assert.DoesNotContain('\t', args.NewValue);
            Assert.Equal(args.NewValue.Length, input.CaretIndex);
        });
        source.Content = "x\t\ty";
        Assert.Equal("x  y", input.Text);
        Assert.Equal("x  y", published);
        Assert.False(input.CanUndo);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ReentrantTextWritesDoNotApplyThePendingUndoTwice()
    {
        var area = new TextArea();
        var scene = OpenForKeyboard(area);
        scene.ProcessTextInput("\t");
        Assert.Equal(" ", area.Text);
        Assert.True(area.CanUndo);
        var reentered = false;
        using var subscription = area.Subscribe(TextInputBase.TextProperty, (_, _) =>
        {
            if (reentered)
                return;
            reentered = true;
            area.Text = "\t";
            area.ClearValue(TextInputBase.TextProperty);
        });

        area.Undo();

        Assert.True(reentered);
        Assert.Equal(string.Empty, area.Text);
        Assert.Equal(0, area.CaretIndex);
        Assert.False(area.CanUndo);
        Assert.False(area.CanRedo);
        scene.Close();
    }

    [Fact]
    public void TwoWayBindingPublishesNormalizedText()
    {
        var input = new TextArea();
        var source = new Text { Content = "a\tb" };
        input.BindTwoWay(TextInputBase.TextProperty, source, Text.ContentProperty);
        Assert.Equal("a b", input.Text);
        Assert.Equal("a b", source.Content);
        source.Content = "x\ty";

        Assert.Equal("x y", input.Text);
        Assert.Equal("x y", source.Content);
        Assert.Equal(3, input.CaretIndex);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void NavigationImmediatelyAfterInputUsesTheNewLines()
    {
        var area = new TextArea { Width = 240, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        Assert.True(area.Focus());
        scene.ProcessTextInput("aaa\nbbb\nccc");

        scene.ProcessKeyDown(Key.Home, KeyModifiers.Control, false);
        scene.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        Assert.Equal(4, area.CaretIndex);
        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Equal(7, area.CaretIndex);
        scene.Close();
    }

    [Theory]
    [InlineData(1d, false)]
    [InlineData(1.25d, true)]
    [UIThreadTest(loadFont: true)]
    public void NavigationAfterInputDoesNotSubtractTheScrollViewMarginTwice(double scale, bool rounding)
    {
        var area = new TextArea { Width = 130, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        scene.Scale = scale;
        scene.UseLayoutRounding = rounding;
        scene.SetStyleSheets([StyleSheet.Parse("TextArea > ScrollView { margin: 0px 8.25px; }")]);
        scene.PrepareFrame(new Size(400 * scale, 300 * scale));
        Assert.True(area.Focus());

        scene.ProcessTextInput(new string('汉', 7));
        scene.ProcessKeyDown(Key.Home, KeyModifiers.Control, false);
        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        var index = area.CaretIndex;
        scene.PrepareFrame(new Size(400 * scale, 300 * scale));

        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        Assert.True(layout.Lines.Count > 1);
        Assert.Equal(layout.Lines[0].Start + layout.Lines[0].Length, index);
        scene.Close();
    }

    [Theory]
    [InlineData(TextWrapping.Wrap)]
    [InlineData(TextWrapping.NoWrap)]
    [UIThreadTest(loadFont: true)]
    public void WrappingChangesPreserveScrollingUntilTheNextCaretOperation(TextWrapping wrapping)
    {
        var area = new TextArea
        {
            Text = string.Join("\n", Enumerable.Repeat(new string('M', 40), 15)),
            Width = 240, Height = 120, MinWidth = 0, Wrapping = wrapping
        };
        var scene = OpenArea(area);
        Assert.True(area.Focus());
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        scroll.ScrollTo(48, 40);
        scene.PrepareFrame(new Size(400, 300));
        Assert.Equal(40, scroll.Offset.Y);

        area.Wrapping = wrapping == TextWrapping.Wrap ? TextWrapping.NoWrap : TextWrapping.Wrap;
        scene.PrepareFrame(new Size(400, 300));

        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        Assert.Equal(area.Wrapping == TextWrapping.Wrap, layout.Lines.Count > 15);
        Assert.Equal(new Point(0, 40), scroll.Offset);
        Assert.Equal(0, area.CaretIndex);
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));
        Assert.Equal(Point.Zero, scroll.Offset);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void SoftLineEndAndStartAtTheSameIndexHaveDifferentNavigation()
    {
        var area = new TextArea { Text = new string('M', 30), Width = 100, Height = 120, MinWidth = 0 };
        var scene = OpenArea(area);
        Assert.True(area.Focus());
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        var boundary = layout.Lines[1].Start;
        area.Select(0, 0);

        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Equal(boundary, area.CaretIndex);
        scene.ProcessKeyDown(Key.Home, KeyModifiers.None, false);
        Assert.Equal(0, area.CaretIndex);

        area.Select(boundary, 0);
        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Equal(layout.Lines[1].Start + layout.Lines[1].Length, area.CaretIndex);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void EndingTheLastVisibleSoftLineDoesNotScrollToTheFollowingLine()
    {
        var space = UIToolkit.TextLayoutEngine.Layout(new TextLayoutRequest(" ", UIToolkit.FontManager.DefaultFont,
            16, double.PositiveInfinity, 1, TextWrapping.NoWrap, TextAlignment.Left));
        var area = new TextArea
        {
            Text = new string(' ', 300), Width = 100,
            Height = space.Height * 2, MinWidth = 0, Padding = Thickness.Zero, BorderThickness = Thickness.Zero
        };
        var scene = OpenArea(area);
        var scroll = Assert.Single(area.Children.OfType<ScrollView>());
        Assert.IsAssignableFrom<Region>(scroll.Content).Padding = Thickness.Zero;
        scene.PrepareFrame(new Size(400, 300));
        Assert.True(area.Focus());
        area.Select(0, 0);
        scene.PrepareFrame(new Size(400, 300));
        var origin = GetTextOrigin(scene);
        var layout = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>()).Layout;
        scene.ProcessKeyDown(Key.Down, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        scene.PrepareFrame(new Size(400, 300));

        Assert.Equal(origin.Y, GetTextOrigin(scene).Y, 6);
        Assert.Equal(layout.Lines[1].Start + layout.Lines[1].Length, area.CaretIndex);
        scene.Close();
    }

    private static Point GetTextOrigin(Window scene)
    {
        var state = (X: 0d, Y: 0d, Scale: 1d);
        var stack = new Stack<(double X, double Y, double Scale)>();
        foreach (var command in scene.CreateDrawCommandList())
        {
            switch (command)
            {
                case PushTransformCommand transform:
                    stack.Push(state);
                    state = (state.X + transform.Translation.X * state.Scale,
                        state.Y + transform.Translation.Y * state.Scale, state.Scale * transform.Scale);
                    break;
                case PushClipCommand:
                case PushOpacityCommand:
                    stack.Push(state);
                    break;
                case PopCommand:
                    state = stack.Pop();
                    break;
                case DrawTextCommand text:
                    return new Point(state.X + text.Origin.X * state.Scale, state.Y + text.Origin.Y * state.Scale);
            }
        }

        throw new InvalidOperationException("The scene did not draw text.");
    }

    private static Window OpenForKeyboard(TextArea area)
    {
        var window = new Window(area);
        window.Show();
        Assert.True(area.Focus());
        return window;
    }

    private static Window OpenArea(TextArea area)
    {
        var root = new Canvas();
        root.Children.Add(area);
        var scene = new Window(root) { UseLayoutRounding = false };
        scene.Show();
        scene.PrepareFrame(new Size(400, 300));
        return scene;
    }
}
