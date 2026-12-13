using PanguEngine.ComponentModel;

namespace PanguEngine.UI;

/// <summary>Describes the shared output area and coordinate system of UI windows.</summary>
public sealed class Surface : ObservableObject
{
    /// <summary>Identifies the read-only pixel size of the output.</summary>
    public static readonly DirectProperty<Surface, Size> OutputSizeProperty =
        Property.RegisterDirect<Surface, Size>(nameof(OutputSize), static surface => surface.OutputSize);

    /// <summary>Identifies the logical-to-pixel scaling factor.</summary>
    public static readonly DirectProperty<Surface, double> ScaleProperty =
        Property.RegisterDirect<Surface, double>(nameof(Scale), static surface => surface.Scale,
            static (surface, value) => surface.Scale = value);

    /// <summary>Identifies the read-only available rectangle in logical coordinates.</summary>
    public static readonly DirectProperty<Surface, Rect> BoundsProperty =
        Property.RegisterDirect<Surface, Rect>(nameof(Bounds), static surface => surface.Bounds);

    private double _scale = UIToolkit.DefaultScale;
    private bool _hasExplicitScale;

    internal Surface()
    {
    }

    /// <summary>Gets the current output size in pixels.</summary>
    public Size OutputSize { get; private set; }

    /// <summary>Gets the available area in logical coordinates.</summary>
    public Rect Bounds { get; private set; }

    /// <summary>Gets or sets the number of output pixels per logical unit.</summary>
    public double Scale
    {
        get => _scale;
        set
        {
            UIToolkit.VerifyAccess();
            UIToolkit.ValidateScale(value, nameof(value));
            Update(OutputSize, value, explicitScale: true);
        }
    }

    internal event Action? ScaleChanging;
    internal event Action? ScaleChanged;

    internal void Resize(Size size) =>
        Update(size, _hasExplicitScale ? Scale : UIToolkit.DefaultScale, _hasExplicitScale);

    private void Update(Size size, double scale, bool explicitScale)
    {
        var oldSize = OutputSize;
        var oldScale = Scale;
        var oldBounds = Bounds;
        var scaleChanged = !oldScale.Equals(scale);
        var bounds = new Rect(0, 0, size.Width / scale, size.Height / scale);
        if (scaleChanged)
            ScaleChanging?.Invoke();

        _hasExplicitScale = explicitScale;
        _scale = scale;
        OutputSize = size;
        Bounds = bounds;
        if (scaleChanged)
        {
            ScaleChanged?.Invoke();
            RaisePropertyChanged(ScaleProperty, oldScale, scale);
        }

        if (oldSize != size)
            RaisePropertyChanged(OutputSizeProperty, oldSize, size);
        if (oldBounds != bounds)
            RaisePropertyChanged(BoundsProperty, oldBounds, bounds);
    }
}