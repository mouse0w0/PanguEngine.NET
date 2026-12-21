using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Input;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>Provides an editable single-line plain text control.</summary>
public sealed class TextBox : TextInputBase
{
    private TextLayout? _layout;
    private TextCaretMap? _caretMap;
    private double _horizontalOffset;
    private double _textY;
    private bool _isDraggingSelection;
    private bool _drawLayout;
    private bool _layoutIsPlaceholder;

    static TextBox() => CssRegistry.RegisterElement<TextBox>("TextBox");

    /// <summary>Initializes a single-line text input control.</summary>
    public TextBox()
    {
    }

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        _layoutIsPlaceholder = Text.Length == 0 && Placeholder.Length != 0;
        _drawLayout = Text.Length != 0 || Placeholder.Length != 0;
        _layout = CreateTextLayout(_layoutIsPlaceholder ? Placeholder : Text, availableSize.Width, TextWrapping.NoWrap);
        _caretMap = Text.Length == 0 ? null : new TextCaretMap(Text, _layout);
        return new Size(Math.Min(CaretWidth, availableSize.Width), _layout.Height);
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        _textY = contentBounds.Y + (contentBounds.Height - _layout!.Height) / 2;
        EnsureCaretVisible(contentBounds);
    }

    /// <inheritdoc />
    protected override void DrawCore(DrawingContext context)
    {
        base.DrawCore(context);
        var layout = _layout!;
        var bounds = ContentBounds;
        using (context.PushClip(bounds))
        {
            if (IsFocused && SelectionLength != 0)
            {
                var start = GetCaretX(SelectionStart);
                var end = GetCaretX(SelectionStart + SelectionLength);
                context.FillRectangle(new Rect(bounds.X + start - _horizontalOffset, _textY,
                    end - start, layout.Height), SelectionBackgroundColor);
            }

            if (_drawLayout)
                context.DrawText(new Point(bounds.X - (_layoutIsPlaceholder ? 0 : _horizontalOffset), _textY),
                    layout, FontSize, _layoutIsPlaceholder ? PlaceholderColor : Color, TextShadow, Color);
            if (IsEnabled && IsFocused && !IsReadOnly && SelectionLength == 0 && IsCaretVisible())
                context.FillRectangle(new Rect(bounds.X + GetCaretX(CaretIndex) - _horizontalOffset,
                    _textY, CaretWidth, layout.Height), CaretColor);
        }
    }

    /// <inheritdoc />
    protected override string FilterInput(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is '\r' or '\n' or '\u2028' or '\u2029')
                return text[..index];
        }

        return text;
    }

    /// <inheritdoc />
    protected override string GetDisplayText(string text) => string.Create(text.Length, text,
        static (destination, source) =>
        {
            for (var index = 0; index < source.Length; index++)
                destination[index] =
                    source[index] is '\t' or '\r' or '\n' or '\u2028' or '\u2029' ? ' ' : source[index];
        });

    /// <inheritdoc />
    protected override void OnSelectionChanged()
    {
        base.OnSelectionChanged();
        if (IsArrangeValid)
            EnsureCaretVisible(ContentBounds);
    }

    /// <inheritdoc />
    protected override void OnGotFocus(FocusChangedEventArgs eventArgs)
    {
        if (IsArrangeValid)
            EnsureCaretVisible(ContentBounds);
        base.OnGotFocus(eventArgs);
    }

    /// <inheritdoc />
    protected override void OnLostFocus(FocusChangedEventArgs eventArgs)
    {
        _isDraggingSelection = false;
        base.OnLostFocus(eventArgs);
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerButtonEventArgs eventArgs)
    {
        base.OnPointerPressed(eventArgs);
        if (eventArgs.Button != MouseButton.Left || !IsFocused || !IsArrangeValid)
            return;
        var caret = HitTestCaret(eventArgs.GetPosition(this).X);
        if ((eventArgs.Modifiers & KeyModifiers.Shift) != 0)
            MoveCaretTo(caret, true);
        else
            Select(caret, 0);
        _isDraggingSelection = true;
        eventArgs.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs eventArgs)
    {
        base.OnPointerMoved(eventArgs);
        if (!_isDraggingSelection || !IsPressed)
        {
            _isDraggingSelection = false;
            return;
        }

        if (IsArrangeValid)
            MoveCaretTo(HitTestCaret(eventArgs.GetPosition(this).X), true);
        eventArgs.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerButtonEventArgs eventArgs)
    {
        base.OnPointerReleased(eventArgs);
        if (eventArgs.Button != MouseButton.Left || !_isDraggingSelection)
            return;
        _isDraggingSelection = false;
        eventArgs.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerCanceled(PointerButtonEventArgs eventArgs)
    {
        _isDraggingSelection = false;
        base.OnPointerCanceled(eventArgs);
    }

    /// <inheritdoc />
    protected override void OnPointerClicked(PointerButtonEventArgs eventArgs)
    {
        base.OnPointerClicked(eventArgs);
        if (!eventArgs.Handled && eventArgs.Button == MouseButton.Left)
            eventArgs.Handled = true;
    }

    private void EnsureCaretVisible(Rect bounds)
    {
        var width = Text.Length == 0 ? 0 : _layout!.Width;
        var maximum = Math.Max(0, width + CaretWidth - bounds.Width);
        var caretX = GetCaretX(CaretIndex);
        _horizontalOffset = Math.Clamp(_horizontalOffset, 0, maximum);
        if (caretX < _horizontalOffset)
            _horizontalOffset = caretX;
        else if (caretX + CaretWidth > _horizontalOffset + bounds.Width)
            _horizontalOffset = caretX + CaretWidth - bounds.Width;
        _horizontalOffset = Math.Clamp(_horizontalOffset, 0, maximum);
    }

    private int HitTestCaret(double localX)
    {
        if (_caretMap is null)
            return 0;
        var bounds = ContentBounds;
        if (localX <= bounds.X)
            return 0;
        if (localX >= bounds.X + bounds.Width)
            return Text.Length;
        return _caretMap.HitTest(0, localX - bounds.X + _horizontalOffset).Index;
    }

    private double GetCaretX(int index) => _caretMap?.GetX(0, index) ?? 0;
}
