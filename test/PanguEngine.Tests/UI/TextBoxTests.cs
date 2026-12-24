using System.ComponentModel;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PropertyChangedEventArgs = System.ComponentModel.PropertyChangedEventArgs;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class TextBoxTests
{
    [Fact]
    [UIThreadTest(loadFont: true)]
    public void InheritedLineHeightResizesTextAndSelectionTogether()
    {
        var root = new Panel();
        var textBox = new TextBox { Text = "Hello" };
        root.Children.Add(textBox);
        var scene = new Window(root) { UseLayoutRounding = false };
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        Assert.True(textBox.Focus());
        textBox.Select(0, 1);
        var initial = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());

        root.LineHeight = 1.5;

        Assert.False(textBox.IsMeasureValid);
        scene.PrepareFrame(new Size(400, 200));
        var commands = scene.CreateDrawCommandList();
        var text = Assert.Single(commands.OfType<DrawTextCommand>());
        var selection = Assert.Single(commands.OfType<FillRectangleCommand>()
            .Where(command => command.Color == textBox.SelectionBackgroundColor));
        Assert.NotSame(initial.Layout, text.Layout);
        Assert.Equal(initial.Layout.Height * 1.5, text.Layout.Height, 6);
        Assert.Equal(text.Layout.Height, selection.Bounds.Height);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void DesiredWidthDoesNotDependOnTextOrPlaceholderLength()
    {
        var textBox = new TextBox();
        textBox.GetStyleRoot().UpdateStyles();

        textBox.Measure(Size.Infinite);
        var expectedWidth = textBox.DesiredSize.Width;
        textBox.Text = "A long value that exceeds the default text box width";
        textBox.Measure(Size.Infinite);

        Assert.Equal(expectedWidth, textBox.DesiredSize.Width);

        textBox.Text = string.Empty;
        textBox.Placeholder = "A long placeholder that exceeds the default text box width";
        textBox.Measure(Size.Infinite);

        Assert.Equal(expectedWidth, textBox.DesiredSize.Width);
    }

    [Fact]
    public void SelectionApiUsesTextElementBoundaries()
    {
        var textBox = new TextBox { Text = "A\U0001F600e\u0301Z" };

        textBox.Select(1, 4);

        Assert.Equal(5, textBox.CaretIndex);
        Assert.Equal(1, textBox.SelectionStart);
        Assert.Equal(4, textBox.SelectionLength);
        Assert.Equal("\U0001F600e\u0301", textBox.SelectedText);
        Assert.Throws<ArgumentOutOfRangeException>(() => textBox.Select(2, 0));
        textBox.ClearSelection();
        Assert.Equal(5, textBox.SelectionStart);
        Assert.Equal(0, textBox.SelectionLength);
        textBox.SelectAll();
        Assert.Equal(textBox.Text.Length, textBox.SelectionLength);
    }

    [Fact]
    [UIThreadTest]
    public void TextInputFiltersToOneLineAndReadOnlyStillHandlesInput()
    {
        var textBox = new TextBox();
        var scene = OpenForKeyboard(textBox);
        var handled = new List<bool>();
        textBox.TextInput += (_, args) => handled.Add(args.Handled);

        scene.ProcessTextInput("ab\tcd\r\nlater");
        textBox.IsReadOnly = true;
        scene.ProcessTextInput("ignored");

        Assert.Equal("ab cd", textBox.Text);
        Assert.Equal([false, false], handled);
        Assert.Equal(5, textBox.CaretIndex);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void KeyboardCommandsEditNavigateAndLeaveEnterUnhandled()
    {
        var textBox = new TextBox { Text = "one two" };
        var scene = OpenForKeyboard(textBox);
        var rootKeys = new List<Key>();
        scene.Content!.KeyDown += (_, args) => rootKeys.Add(args.Key);

        scene.ProcessKeyDown(Key.Home, KeyModifiers.Shift, false);
        Assert.Equal(0, textBox.CaretIndex);
        Assert.Equal(7, textBox.SelectionLength);
        scene.ProcessKeyDown(Key.End, KeyModifiers.None, false);
        Assert.Equal(7, textBox.CaretIndex);
        Assert.Equal(0, textBox.SelectionLength);
        scene.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
        Assert.Equal(7, textBox.SelectionLength);
        scene.ProcessKeyDown(Key.Left, KeyModifiers.None, false);
        Assert.Equal(0, textBox.CaretIndex);
        scene.ProcessKeyDown(Key.Right, KeyModifiers.Control, false);
        Assert.Equal(4, textBox.CaretIndex);
        scene.ProcessKeyDown(Key.End, KeyModifiers.Shift, false);
        Assert.Equal("two", textBox.SelectedText);
        scene.ProcessKeyDown(Key.Backspace, KeyModifiers.None, isRepeat: true);
        Assert.Equal("one ", textBox.Text);
        scene.ProcessKeyDown(Key.Z, KeyModifiers.Control, false);
        Assert.Equal("one two", textBox.Text);
        scene.ProcessKeyDown(Key.Y, KeyModifiers.Control, false);
        Assert.Equal("one ", textBox.Text);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Tab, KeyModifiers.None, false);

        Assert.Equal([Key.Enter, Key.Tab], rootKeys);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void TextBoxBuiltInBindingRunsAfterItsKeyDownHandlerMarksHandled()
    {
        var textBox = new TextBox { Text = "value" };
        var scene = OpenForKeyboard(textBox);
        textBox.Select(textBox.Text.Length, 0);
        var rootKeys = new List<Key>();
        textBox.KeyDown += (_, args) => args.Handled = true;
        scene.Content!.KeyDown += (_, args) => rootKeys.Add(args.Key);

        scene.ProcessKeyDown(Key.Home, KeyModifiers.None, false);

        Assert.Equal(0, textBox.CaretIndex);
        Assert.Empty(rootKeys);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ExtendedKeyboardBindingsNavigateDeleteAndRedo()
    {
        var textBox = new TextBox { Text = "one two" };
        var scene = OpenForKeyboard(textBox);
        var rootKeys = new List<Key>();
        scene.Content!.KeyDown += (_, args) => rootKeys.Add(args.Key);

        scene.ProcessKeyDown(Key.Backspace, KeyModifiers.Shift, false);
        Assert.Equal("one two", textBox.Text);
        Assert.Equal([Key.Backspace], rootKeys);

        scene.ProcessKeyDown(Key.Left, KeyModifiers.Shift, false);
        Assert.Equal("o", textBox.SelectedText);
        scene.ProcessKeyDown(Key.Right, KeyModifiers.Shift, false);
        Assert.Equal(0, textBox.SelectionLength);
        scene.ProcessKeyDown(Key.Left, KeyModifiers.Control, false);
        Assert.Equal(4, textBox.CaretIndex);
        scene.ProcessKeyDown(Key.Left, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal("one ", textBox.SelectedText);
        scene.ProcessKeyDown(Key.Right, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal(0, textBox.SelectionLength);
        scene.ProcessKeyDown(Key.Right, KeyModifiers.None, false);
        Assert.Equal(5, textBox.CaretIndex);

        textBox.Select(0, 0);
        scene.ProcessKeyDown(Key.Delete, KeyModifiers.None, false);
        Assert.Equal("ne two", textBox.Text);
        textBox.Undo();
        Assert.Equal("one two", textBox.Text);

        textBox.Select(textBox.Text.Length, 0);
        scene.ProcessKeyDown(Key.Backspace, KeyModifiers.Control, false);
        Assert.Equal("one ", textBox.Text);
        textBox.Undo();
        textBox.Select(0, 0);
        scene.ProcessKeyDown(Key.Delete, KeyModifiers.Control, false);
        Assert.Equal("two", textBox.Text);
        scene.ProcessKeyDown(Key.Z, KeyModifiers.Control, false);
        Assert.Equal("one two", textBox.Text);
        scene.ProcessKeyDown(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, false);
        Assert.Equal("two", textBox.Text);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void AltAndSuperDoNotInvokeEditingShortcuts()
    {
        var textBox = new TextBox { Text = "value" };
        var scene = OpenForKeyboard(textBox);
        var rootKeys = new List<Key>();
        scene.Content!.KeyDown += (_, args) => rootKeys.Add(args.Key);

        scene.ProcessKeyDown(Key.A, KeyModifiers.Control | KeyModifiers.Alt, false);
        scene.ProcessKeyDown(Key.A, KeyModifiers.Control | KeyModifiers.Super, false);
        scene.ProcessKeyDown(Key.Backspace, KeyModifiers.Alt, false);

        Assert.Equal("value", textBox.Text);
        Assert.Equal(0, textBox.SelectionLength);
        Assert.Equal([Key.A, Key.A, Key.Backspace], rootKeys);
        scene.Close();
    }

    [Fact]
    public void ClipboardCommandsPreserveOriginalProgrammaticLineBreaks()
    {
        var textBox = new TextBox { Text = "a\r\nb\tc" };
        var clipboard = new MemoryClipboard();
        textBox.Select(1, 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => textBox.Select(2, 0));

        textBox.Copy(clipboard);
        Assert.True(clipboard.TryGetText(out var copied));
        Assert.Equal("\r\nb", copied);
        textBox.Cut(clipboard);
        Assert.Equal("a c", textBox.Text);
        textBox.Undo();
        Assert.Equal("a\r\nb c", textBox.Text);
        clipboard.SetText("X\tY\nignored");
        textBox.SelectAll();
        textBox.Paste(clipboard);

        Assert.Equal("X Y", textBox.Text);
    }

    [Fact]
    public void ClipboardFailureDoesNotCommitCut()
    {
        var textBox = new TextBox { Text = "value" };
        var writeError = new InvalidOperationException("clipboard");
        var readError = new InvalidOperationException("clipboard read");
        var clipboard = new FailingClipboard(writeError, readError);
        textBox.SelectAll();

        var actual = Assert.Throws<InvalidOperationException>(() => textBox.Cut(clipboard));

        Assert.Same(writeError, actual);
        Assert.Equal("value", textBox.Text);
        Assert.Equal(5, textBox.SelectionLength);
        Assert.False(textBox.CanUndo);

        actual = Assert.Throws<InvalidOperationException>(() => textBox.Paste(clipboard));

        Assert.Same(readError, actual);
        Assert.Equal("value", textBox.Text);
        Assert.Equal(5, textBox.SelectionLength);
        Assert.False(textBox.CanUndo);
    }

    [Fact]
    public void ClipboardCommandsRespectReadOnlyState()
    {
        var textBox = new TextBox { Text = "value" };
        var clipboard = new MemoryClipboard();
        textBox.SelectAll();
        textBox.Copy(clipboard);
        Assert.True(clipboard.TryGetText(out var copied));
        Assert.Equal("value", copied);
        textBox.IsReadOnly = true;
        textBox.Cut(clipboard);
        clipboard.SetText("replacement");
        textBox.Paste(clipboard);

        Assert.Equal("value", textBox.Text);
    }

    [Fact]
    [UIThreadTest]
    public void EqualTextAssignmentPreservesUndoHistory()
    {
        var textBox = new TextBox { Text = "a" };
        var scene = OpenForKeyboard(textBox);
        scene.ProcessTextInput("b");
        Assert.True(textBox.CanUndo);

        textBox.Text = textBox.Text;

        Assert.Equal("ab", textBox.Text);
        Assert.True(textBox.CanUndo);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OneWayBindingAllowsEditingWithoutChangingSource()
    {
        var source = new Text { Content = "bound" };
        var textBox = new TextBox();
        textBox.Bind(TextBox.TextProperty, source, Text.ContentProperty);
        var scene = OpenForKeyboard(textBox);

        scene.ProcessTextInput("x");

        Assert.Equal("boundx", textBox.Text);
        Assert.Equal("bound", source.Content);
        Assert.Equal(6, textBox.CaretIndex);
        Assert.True(textBox.CanUndo);
        Assert.True(textBox.IsBound(TextBox.TextProperty));
        source.Content = "updated";
        Assert.Equal("updated", textBox.Text);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void PropertyNotificationFailureKeepsCommittedEditingState()
    {
        var textBox = new TextBox { Text = "a" };
        var scene = OpenForKeyboard(textBox);
        var expected = new InvalidOperationException("notification");
        textBox.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, TextBox.TextProperty))
                throw expected;
        };

        var actual = Assert.Throws<InvalidOperationException>(() => scene.ProcessTextInput("b"));

        Assert.Same(expected, actual);
        Assert.Equal("ab", textBox.Text);
        Assert.Equal(2, textBox.CaretIndex);
        Assert.True(textBox.CanUndo);
        scene.Close();
    }

    [Fact]
    public void ExternalTextIsSynchronizedBeforePropertyNotification()
    {
        var textBox = new TextBox { Text = "before" };
        textBox.Select(0, 2);
        var observed = (Caret: -1, Length: -1, CanUndo: true);
        textBox.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, TextBox.TextProperty))
                observed = (textBox.CaretIndex, textBox.SelectionLength, textBox.CanUndo);
        };

        textBox.Text = "after";

        Assert.Equal((5, 0, false), observed);
    }

    [Fact]
    [UIThreadTest]
    public void TwoWaySourceFailureKeepsCommittedEditingState()
    {
        var expected = new InvalidOperationException("source");
        var source = new ThrowingTextSource("a", expected);
        var textBox = new TextBox();
        textBox.BindTwoWay(TextBox.TextProperty, source, value => value.Value);
        var scene = OpenForKeyboard(textBox);
        source.ThrowOnSet = true;

        var actual = Assert.Throws<InvalidOperationException>(() => scene.ProcessTextInput("b"));

        Assert.Same(expected, actual);
        Assert.Equal("ab", textBox.Text);
        Assert.Equal(2, textBox.CaretIndex);
        Assert.True(textBox.CanUndo);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void MeasureAndDrawKeepProgrammaticTextOnOneLine()
    {
        var textBox = new TextBox { Text = "a\r\nb\tc" };
        var scene = OpenTextBox(textBox);
        Assert.True(textBox.Focus());
        textBox.Select(0, 1);

        var commands = scene.CreateDrawCommandList();
        var text = Assert.Single(commands.OfType<DrawTextCommand>());
        var selection = Assert.Single(commands
            .OfType<FillRectangleCommand>()
            .Where(command => command.Color == textBox.SelectionBackgroundColor));

        var clip = Assert.Single(commands.OfType<PushClipCommand>()).Clip;
        Assert.Single(text.Layout.Lines);
        Assert.Equal(textBox.ContentBounds, clip);
        Assert.InRange(selection.Bounds.X, clip.X, clip.X + clip.Width);
        Assert.InRange(selection.Bounds.Y, clip.Y, clip.Y + clip.Height);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PointerClickAndDragRespectTextElementStopsAndFocus()
    {
        var textBox = new TextBox { Text = "A\U0001F600B" };
        var scene = OpenTextBox(textBox);
        var text = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());

        scene.ProcessPointerPressed(text.Origin, MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerMoved(new Point(text.Origin.X + text.Layout.Width + 20, text.Origin.Y));
        scene.ProcessPointerReleased(new Point(text.Origin.X + text.Layout.Width + 20, text.Origin.Y),
            MouseButton.Left, KeyModifiers.None);

        Assert.Equal(0, textBox.SelectionStart);
        Assert.Equal(textBox.Text.Length, textBox.SelectionLength);

        textBox.Focusable = false;
        scene.ClearFocus();
        textBox.ClearSelection();
        scene.ProcessPointerPressed(text.Origin, MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerMoved(new Point(text.Origin.X + text.Layout.Width, text.Origin.Y));
        scene.ProcessPointerReleased(new Point(text.Origin.X + text.Layout.Width, text.Origin.Y), MouseButton.Left,
            KeyModifiers.None);
        Assert.Equal(0, textBox.SelectionLength);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ShiftClickAcrossProjectedCrLfUsesSourceTextElementStops()
    {
        var textBox = new TextBox { Text = "a\r\nb" };
        var scene = OpenTextBox(textBox);
        var innerClicks = 0;
        var ancestorClicks = 0;
        textBox.PointerClicked += (_, _) => innerClicks++;
        scene.Content!.PointerClicked += (_, _) => ancestorClicks++;
        Assert.True(textBox.Focus());
        textBox.Select(1, 0);
        var text = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
        var secondProjectedSpace = text.Layout.Lines
            .SelectMany(line => line.GlyphRuns)
            .SelectMany(run => run.Glyphs)
            .Single(glyph => glyph.Cluster == 2);
        var pointer = new Point(
            text.Origin.X + secondProjectedSpace.X + secondProjectedSpace.XAdvance / 2,
            text.Origin.Y + text.Layout.Height / 2);

        scene.ProcessPointerPressed(pointer, MouseButton.Left, KeyModifiers.Shift);
        scene.ProcessPointerReleased(pointer, MouseButton.Left, KeyModifiers.Shift);

        Assert.Equal(1, textBox.SelectionStart);
        Assert.Equal(3, textBox.CaretIndex);
        Assert.Equal("\r\n", textBox.SelectedText);
        Assert.Equal(1, innerClicks);
        Assert.Equal(0, ancestorClicks);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PointerMoveDuringInvalidLayoutDoesNotUseStaleCaretStops()
    {
        var textBox = new TextBox { Text = "ab" };
        var scene = OpenTextBox(textBox);
        var pointer = new Point(
            textBox.ContentBounds.X,
            textBox.ContentBounds.Y + textBox.ContentBounds.Height / 2);
        scene.ProcessPointerPressed(pointer, MouseButton.Left, KeyModifiers.None);
        textBox.Select(1, 0);

        scene.ProcessTextInput("\U0001F600");
        scene.ProcessPointerMoved(new Point(pointer.X + 20, pointer.Y));

        Assert.False(textBox.IsArrangeValid);
        Assert.Equal("a\U0001F600b", textBox.Text);
        Assert.Equal(3, textBox.CaretIndex);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void LongTextScrollsCaretIntoTheContentClip()
    {
        var textBox = new TextBox { Text = "A long value that exceeds the viewport" };
        var scene = OpenTextBox(textBox);
        textBox.Width = 80;
        scene.PrepareFrame(new Size(240, 80));
        Assert.True(textBox.Focus());

        var commands = scene.CreateDrawCommandList();
        var text = Assert.Single(commands.OfType<DrawTextCommand>());
        var caret = Assert.Single(commands
            .OfType<FillRectangleCommand>()
            .Where(command => command.Color == textBox.CaretColor));

        Assert.True(text.Origin.X < textBox.ContentBounds.X);
        Assert.InRange(caret.Bounds.X, textBox.ContentBounds.X, textBox.ContentBounds.X + textBox.ContentBounds.Width);
        Assert.True(caret.Bounds.X + caret.Bounds.Width <= textBox.ContentBounds.X + textBox.ContentBounds.Width);
        Assert.Equal(textBox.ContentBounds, Assert.Single(commands.OfType<PushClipCommand>()).Clip);

        var leftOfContent = new Point(
            textBox.ContentBounds.X - 1,
            textBox.ContentBounds.Y + textBox.ContentBounds.Height / 2);
        scene.ProcessPointerPressed(leftOfContent, MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerReleased(leftOfContent, MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, textBox.CaretIndex);
        text = Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
        Assert.Equal(textBox.ContentBounds.X, text.Origin.X, 12);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void EmptyTextBoxDrawsTheCaretOverThePlaceholder()
    {
        var textBox = new TextBox();
        var scene = OpenTextBox(textBox);
        textBox.Placeholder = "hint";
        textBox.TextShadow = [new TextShadow(1, 2)];
        scene.PrepareFrame(new Size(240, 80));
        Assert.True(textBox.Focus());
        scene.Content!.UpdateStyles();

        var commands = scene.CreateDrawCommandList().ToArray();
        var placeholderIndex = Array.FindIndex(commands, command =>
            command is DrawTextCommand text && text.Color == textBox.PlaceholderColor);
        var caretIndex = Array.FindIndex(commands, command =>
            command is FillRectangleCommand fill && fill.Color == textBox.CaretColor);

        Assert.True(placeholderIndex >= 0);
        var placeholder = Assert.IsType<DrawTextCommand>(commands[placeholderIndex]);
        Assert.Equal(textBox.Color, placeholder.ShadowColor);
        Assert.Equal(new TextShadow(1, 2), Assert.Single(placeholder.Shadows));
        Assert.True(caretIndex > placeholderIndex);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void LostFocusEndsTypingGroupAndHidesTheSelection()
    {
        var textBox = new TextBox();
        var scene = OpenTextBox(textBox);
        Assert.True(textBox.Focus());
        scene.ProcessTextInput("a");
        scene.ClearFocus();
        scene.PrepareFrame(new Size(240, 80));
        Assert.True(textBox.Focus());
        scene.ProcessTextInput("b");

        textBox.Undo();

        Assert.Equal("a", textBox.Text);
        scene.PrepareFrame(new Size(240, 80));
        textBox.SelectAll();
        Assert.Contains(
            scene.CreateDrawCommandList().OfType<FillRectangleCommand>(),
            command => command.Color == textBox.SelectionBackgroundColor);
        scene.ClearFocus();
        Assert.DoesNotContain(
            scene.CreateDrawCommandList().OfType<FillRectangleCommand>(),
            command => command.Color == textBox.SelectionBackgroundColor);
        scene.Close();
    }

    private static Window OpenForKeyboard(TextBox textBox)
    {
        var window = new Window(new Canvas { Children = { textBox } });
        window.Show();
        Assert.True(textBox.Focus());
        return window;
    }

    private static Window OpenTextBox(TextBox textBox)
    {
        textBox.Width = 200;
        textBox.Height = 40;
        var root = new Canvas();
        root.Children.Add(textBox);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(240, 80));
        return scene;
    }

    private sealed class FailingClipboard(Exception writeError, Exception readError) : MemoryClipboard
    {
        protected override void SetTextCore(string text) => throw writeError;
        protected override bool TryGetTextCore(out string text) => throw readError;
    }

    private sealed class ThrowingTextSource(string value, Exception setException) : INotifyPropertyChanged
    {
        private string _value = value;

        internal bool ThrowOnSet { get; set; }

        public string Value
        {
            get => _value;
            set
            {
                if (ThrowOnSet)
                    throw setException;
                if (_value == value)
                    return;
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
