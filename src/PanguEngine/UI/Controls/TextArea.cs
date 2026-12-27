using PanguEngine.ComponentModel;
using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Input;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>Provides an editable multiline plain text control with a scrollable viewport.</summary>
/// <remarks>Text spacing is controlled by the padding of the text-area-content region.</remarks>
public sealed class TextArea : TextInputBase
{
    /// <summary>Identifies the <see cref="Wrapping"/> property.</summary>
    public static readonly Property<TextWrapping> WrappingProperty = Property.Register<TextArea, TextWrapping>(
        nameof(Wrapping), TextWrapping.Wrap, onChanged: static (node, _, _) => node.OnWrappingChanged());

    private readonly ScrollView _scrollView;
    private readonly TextPresenter _presenter;
    private TextCaretMap? _caretMap;
    private bool _pendingCaretVisibility = true;
    private bool _previousLineSide;
    private double? _verticalTargetX;
    private bool _isDraggingSelection;

    static TextArea()
    {
        CssRegistry.RegisterElement<TextArea>("TextArea");
        CssRegistry.RegisterProperty<TextArea, TextWrapping>("wrapping", WrappingProperty,
            CssValueConverters.ParseTextWrapping);
    }

    /// <summary>Initializes a multiline input with automatic wrapping and scroll bars.</summary>
    public TextArea()
    {
        _presenter = new TextPresenter(this);
        _presenter.Classes.Add("text-area-content");
        _scrollView = new ScrollView
        {
            Focusable = false,
            Content = _presenter,
            Padding = Thickness.Zero,
            BorderThickness = Thickness.Zero,
            Background = null
        };
        Children.Add(_scrollView);
    }

    /// <summary>Gets or sets whether text wraps automatically to the viewport width.</summary>
    public TextWrapping Wrapping
    {
        get => GetValue(WrappingProperty);
        set => SetValue(WrappingProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs eventArgs)
    {
        var property = eventArgs.Property;
        if (ReferenceEquals(property, FontFamilyProperty) || ReferenceEquals(property, FontWeightProperty) ||
            ReferenceEquals(property, FontStyleProperty) || ReferenceEquals(property, FontSizeProperty) ||
            ReferenceEquals(property, LineHeightProperty))
            OnTextLayoutChanged();

        base.OnPropertyChanged(eventArgs);
    }

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        _scrollView.Measure(availableSize, ContentReference);
        return _scrollView.DesiredSize;
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        _scrollView.Arrange(contentBounds);
        if (!_pendingCaretVisibility)
            return;
        EnsureCaretVisible();
        _pendingCaretVisibility = false;
        if (!_scrollView.IsArrangeValid)
            _scrollView.Arrange(contentBounds);
    }

    /// <inheritdoc />
    protected override string FilterInput(string text) => text;

    /// <inheritdoc />
    protected override void OnTextLayoutChanged() => _presenter.InvalidateMeasure();

    /// <inheritdoc />
    protected override void OnSelectionChanged()
    {
        base.OnSelectionChanged();
        _previousLineSide = false;
        _verticalTargetX = null;
        RequestCaretVisibility();
    }

    /// <inheritdoc />
    protected override void OnLostFocus(FocusChangedEventArgs eventArgs)
    {
        _isDraggingSelection = false;
        _verticalTargetX = null;
        base.OnLostFocus(eventArgs);
    }

    private void OnWrappingChanged()
    {
        _scrollView.HorizontalScrollBarVisibility = Wrapping == TextWrapping.Wrap
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        OnTextLayoutChanged();
    }

    private void RequestCaretVisibility()
    {
        _pendingCaretVisibility = true;
        var root = GetStyleRoot();
        if (!root.IsUpdatingStyles)
            root.UpdateStyles();
        if (!root.IsUpdatingStyles && IsArrangeValid && _scrollView.IsArrangeValid && _presenter.IsArrangeValid)
        {
            EnsureCaretVisible();
            _pendingCaretVisibility = false;
        }
        else
            InvalidateArrange();
    }

    private TextCaretMap EnsureCurrentGeometry()
    {
        if (!_presenter.IsMeasureValid)
        {
            var margin = _scrollView.Margin;
            if (Window?.UseLayoutRounding ?? true)
                margin = LayoutHelper.RoundLayoutThickness(margin, Window?.Scale ?? 1);
            var size = _scrollView.Bounds.Size;
            _scrollView.Measure(new Size(size.Width + margin.Left + margin.Right,
                size.Height + margin.Top + margin.Bottom), _scrollView.AdoptedReference);
        }

        return _caretMap!;
    }

    private void EnsureCaretVisible()
    {
        var map = _caretMap!;
        var lineIndex = map.GetLineIndex(CaretIndex, _previousLineSide);
        var line = map.Layout.Lines[lineIndex];
        var bounds = _presenter.ContentBounds;
        var x = bounds.X + map.GetX(lineIndex, CaretIndex);
        var y = bounds.Y + line.Y;
        var offset = new Point(-_presenter.Bounds.X, -_presenter.Bounds.Y);
        var requestedOffset = _scrollView.Offset;
        var viewport = _scrollView.Viewport;
        var offsetX = Wrapping == TextWrapping.NoWrap
            ? GetCaretOffset(x, CaretWidth, bounds.X, offset.X, viewport.Width, requestedOffset.X)
            : requestedOffset.X;
        var offsetY = GetCaretOffset(y, line.Height, bounds.Y, offset.Y, viewport.Height, requestedOffset.Y);
        _scrollView.Offset = new Point(offsetX, offsetY);
    }

    private double GetCaretOffset(double position, double length, double inset, double offset, double viewport,
        double requestedOffset)
    {
        var useLayoutRounding = Window?.UseLayoutRounding ?? true;
        var scale = Window?.Scale ?? 1;
        if (position < offset)
        {
            var target = position <= inset && position + length <= viewport ? 0 : position;
            return useLayoutRounding ? -LayoutHelper.RoundLayoutValueUp(-target, scale) : target;
        }

        if (position + length > offset + viewport)
        {
            var target = position + length - viewport;
            return useLayoutRounding ? LayoutHelper.RoundLayoutValueUp(target, scale) : target;
        }

        return requestedOffset;
    }

    private Rect GetTextViewport() => new(
        _scrollView.Bounds.X + _scrollView.ContentBounds.X,
        _scrollView.Bounds.Y + _scrollView.ContentBounds.Y,
        _scrollView.Viewport);

    private bool IsInsideTextViewport(Point position)
    {
        var viewport = GetTextViewport();
        return position.X >= viewport.X && position.Y >= viewport.Y &&
               position.X < viewport.X + viewport.Width && position.Y < viewport.Y + viewport.Height;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        if (!IsFocused)
            return;

        var modifiers = eventArgs.Modifiers;
        var extend = (modifiers & KeyModifiers.Shift) != 0;
        if ((modifiers & ~KeyModifiers.Shift) == KeyModifiers.None)
        {
            switch (eventArgs.Key)
            {
                case Key.Enter:
                    InsertText("\n");
                    break;
                case Key.Up:
                    MoveVertically(-1, false, extend);
                    break;
                case Key.Down:
                    MoveVertically(1, false, extend);
                    break;
                case Key.PageUp:
                    MoveVertically(-1, true, extend);
                    break;
                case Key.PageDown:
                    MoveVertically(1, true, extend);
                    break;
                default:
                    return;
            }

            eventArgs.Handled = true;
        }
        else if ((modifiers & ~KeyModifiers.Shift) == KeyModifiers.Control &&
                 eventArgs.Key is Key.Home or Key.End)
        {
            MoveCaretTo(eventArgs.Key == Key.Home ? 0 : Text.Length, extend);
            eventArgs.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void MoveToLineBoundary(bool end, bool extend)
    {
        var map = EnsureCurrentGeometry();
        var lineIndex = map.GetLineIndex(CaretIndex, _previousLineSide);
        var stops = map.GetStops(lineIndex);
        MoveToDisplayPosition(end ? stops[^1].Index : stops[0].Index, lineIndex, extend);
    }

    private void MoveVertically(int direction, bool page, bool extend)
    {
        var map = EnsureCurrentGeometry();
        var lineIndex = map.GetLineIndex(CaretIndex, _previousLineSide);
        var x = _verticalTargetX ?? map.GetX(lineIndex, CaretIndex);
        int target;
        if (page)
        {
            var line = map.Layout.Lines[lineIndex];
            target = map.HitTestLine(line.Y + direction * _scrollView.Viewport.Height);
        }
        else
            target = Math.Clamp(lineIndex + direction, 0, map.Layout.Lines.Count - 1);

        MoveToDisplayPosition(map.HitTest(target, x).Index, target, extend);
        _verticalTargetX = x;
    }

    private void MoveToDisplayPosition(int index, int line, bool extend)
    {
        SetCaretPosition(index, extend);
        var map = _caretMap!;
        _previousLineSide = line < map.Layout.Lines.Count - 1 &&
                            index == map.GetStops(line)[^1].Index &&
                            index == map.GetStops(line + 1)[0].Index;
        _verticalTargetX = null;
        base.OnSelectionChanged();
        RequestCaretVisibility();
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerButtonEventArgs eventArgs)
    {
        base.OnPointerPressed(eventArgs);
        if (eventArgs.Button != MouseButton.Left || !IsFocused || !IsArrangeValid)
            return;
        var position = eventArgs.GetPosition(this);
        if (!IsInsideTextViewport(position))
            return;
        var (index, line) = HitTestText(eventArgs.GetPosition(_presenter));
        MoveToDisplayPosition(index, line, (eventArgs.Modifiers & KeyModifiers.Shift) != 0);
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
        {
            var (index, line) = HitTestText(eventArgs.GetPosition(_presenter));
            MoveToDisplayPosition(index, line, true);
        }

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
        if (!eventArgs.Handled && eventArgs.Button == MouseButton.Left &&
            IsInsideTextViewport(eventArgs.GetPosition(this)))
            eventArgs.Handled = true;
    }

    private (int Index, int Line) HitTestText(Point position)
    {
        var map = _caretMap!;
        var bounds = _presenter.ContentBounds;
        var line = map.HitTestLine(position.Y - bounds.Y);
        return (map.HitTest(line, position.X - bounds.X).Index, line);
    }

    private sealed class TextPresenter(TextArea owner) : Region
    {
        private TextLayout? _placeholderLayout;

        protected override Size MeasureContent(Size availableSize)
        {
            var layoutWidth = owner.Wrapping == TextWrapping.Wrap
                ? availableSize.Width
                : double.PositiveInfinity;
            var layout = owner.CreateTextLayout(owner.Text, layoutWidth, owner.Wrapping);
            owner._caretMap = new TextCaretMap(owner.Text, layout);
            _placeholderLayout = owner.Text.Length == 0 && owner.Placeholder.Length != 0
                ? owner.CreateTextLayout(owner.Placeholder, layoutWidth, owner.Wrapping)
                : null;
            var width = owner.Text.Length == 0 ? 0 : layout.Width;
            if (owner.Wrapping == TextWrapping.NoWrap)
                width += owner.CaretWidth;
            return new Size(Math.Max(owner.CaretWidth, width),
                layout.Height);
        }

        protected override void DrawCore(DrawingContext context)
        {
            base.DrawCore(context);
            using var origin = context.PushTranslate(new Point(ContentBounds.X, ContentBounds.Y));
            var map = owner._caretMap!;
            if (owner.IsFocused && owner.SelectionLength != 0)
                DrawSelection(context, map);
            if (owner.Text.Length != 0)
                context.DrawText(Point.Zero, map.Layout, owner.FontSize, owner.Color, owner.TextShadow);
            else if (_placeholderLayout is { } placeholder)
                context.DrawText(Point.Zero, placeholder, owner.FontSize, owner.PlaceholderColor,
                    owner.TextShadow, owner.Color);
            if (owner.IsEnabled && owner.IsFocused && !owner.IsReadOnly &&
                owner.SelectionLength == 0 && owner.IsCaretVisible())
            {
                var lineIndex = map.GetLineIndex(owner.CaretIndex, owner._previousLineSide);
                var line = map.Layout.Lines[lineIndex];
                context.FillRectangle(new Rect(VisibleMarkerX(map.GetX(lineIndex, owner.CaretIndex)), line.Y,
                    owner.CaretWidth, line.Height), owner.CaretColor);
            }
        }

        private void DrawSelection(DrawingContext context, TextCaretMap map)
        {
            var start = owner.SelectionStart;
            var end = start + owner.SelectionLength;
            for (var index = 0; index < map.Layout.Lines.Count; index++)
            {
                var line = map.Layout.Lines[index];
                var lineEnd = line.Start + line.Length;
                if (start < lineEnd && end > line.Start)
                {
                    var x = map.GetX(index, Math.Max(start, line.Start));
                    var right = map.GetX(index, Math.Min(end, lineEnd));
                    context.FillRectangle(new Rect(x, line.Y, right - x, line.Height), owner.SelectionBackgroundColor);
                }

                if (index + 1 < map.Layout.Lines.Count && map.Layout.Lines[index + 1].Start > lineEnd &&
                    start <= lineEnd && end > lineEnd)
                {
                    context.FillRectangle(new Rect(VisibleMarkerX(line.X + line.Width), line.Y,
                        owner.CaretWidth, line.Height), owner.SelectionBackgroundColor);
                }
            }
        }

        private double VisibleMarkerX(double x) => owner.Wrapping == TextWrapping.Wrap
            ? Math.Min(x, owner._scrollView.Viewport.Width - Bounds.X -
                          ContentBounds.X - owner.CaretWidth)
            : x;
    }
}