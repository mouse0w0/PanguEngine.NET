namespace PanguEngine.UI;

public partial class Window
{
    private double _scale;
    private bool _hasExplicitScale;
    private bool _useLayoutRounding = true;
    private bool? _hostedRounding;

    /// <summary>
    /// Gets the effective scale or configures the scale of a directly driven window.
    /// </summary>
    /// <remarks>Windows on a shared surface use its scale. Change the scale on the surface itself.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the value is not finite or is not greater than zero.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a different value is assigned during layout or drawing, or in Debug builds when
    /// an open window is accessed from outside the host UI thread.
    /// </exception>
    public double Scale
    {
        get => Surface?.Scale ?? _scale;
        set => SetScale(value);
    }

    /// <summary>
    /// Gets or sets whether layout values snap to the physical pixel grid defined by <see cref="Scale"/>.
    /// </summary>
    /// <remarks>A popup follows its parent's layout rounding policy while open.</remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a different value is assigned during layout or drawing, or in Debug builds when
    /// an open window is accessed from outside the host UI thread.
    /// </exception>
    public bool UseLayoutRounding
    {
        get => _hostedRounding ?? _useLayoutRounding;
        set => SetUseLayoutRounding(value);
    }

    private void SetScale(double value)
    {
        if (Surface is { } surface)
        {
            if (!UIToolkit.WindowManager.IsDirect || Owner is not null)
                throw new InvalidOperationException("Set the scale on the shared UI surface.");
            surface.Scale = value;
            _scale = value;
            _hasExplicitScale = true;
            return;
        }

        UIToolkit.ValidateScale(value, nameof(value));
        if (_scale.Equals(value))
        {
            _hasExplicitScale = true;
            return;
        }

        VerifyScaleChange();
        _scale = value;
        _hasExplicitScale = true;
        InvalidateScale();
    }

    private void VerifyScaleChange()
    {
        if (IsUpdatingLayout || IsDrawing)
            throw new InvalidOperationException("UI scale cannot change during layout or drawing.");
    }

    private void InvalidateScale() => Content?.InvalidateMeasureSubtree();

    private void AttachSurface(Surface surface)
    {
        if (UIToolkit.WindowManager.IsDirect && Owner is null && _hasExplicitScale)
            surface.Scale = _scale;
        var previousScale = Scale;
        Surface = surface;
        surface.ScaleChanging += VerifyScaleChange;
        surface.ScaleChanged += InvalidateScale;
        if (!Scale.Equals(previousScale))
            InvalidateScale();
    }

    private void DetachSurface(Surface surface)
    {
        surface.ScaleChanging -= VerifyScaleChange;
        surface.ScaleChanged -= InvalidateScale;
        if (!_hasExplicitScale)
            _scale = surface.Scale;
        Surface = null;
        SetHostedRounding(null);
        if (!Scale.Equals(surface.Scale))
            InvalidateScale();
    }

    private void SetUseLayoutRounding(bool value)
    {
        if (_useLayoutRounding == value)
            return;
        if (IsOpen || _isClosing)
            VerifyOwnerThreadCore();
        if (IsUpdatingLayout)
            throw new InvalidOperationException("UI layout rounding cannot change during layout.");
        if (IsDrawing)
        {
            throw new InvalidOperationException(
                "UI layout rounding cannot change while drawing commands are generated.");
        }

        _useLayoutRounding = value;
        NeedsPlacement = true;
        Content?.InvalidateMeasureSubtree();
    }

    internal void SetHostedRounding(bool? rounding)
    {
        var useLayoutRounding = UseLayoutRounding;
        _hostedRounding = rounding;
        if (UseLayoutRounding != useLayoutRounding)
            Content?.InvalidateMeasureSubtree();
    }

    private Point ToLogicalPoint(Point outputPoint)
    {
        var scale = Scale;

        return new Point(outputPoint.X / scale, outputPoint.Y / scale);
    }
}