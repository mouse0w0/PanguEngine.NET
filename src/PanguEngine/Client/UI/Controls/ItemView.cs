using PanguEngine.Client.Rendering;
using PanguEngine.Client.Resources.Items;
using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;
using PanguEngine.World.Items;

namespace PanguEngine.Client.UI.Controls;

/// <summary>Displays a shared icon for an item using the client item icon cache.</summary>
public sealed class ItemView : UIElement
{
    /// <summary>Identifies the displayed item property.</summary>
    public static readonly Property<Item?> ItemProperty = Property.Register<ItemView, Item?>(
        nameof(Item), null, onChanged: static (view, _, _) => view.OnItemChanged());

    private readonly ItemIconCache _iconCache;
    private IDisposable? _windowOpenSubscription;
    private ItemIconCache.Entry? _entry;

    static ItemView() => CssRegistry.RegisterElement<ItemView>("ItemView");

    public ItemView() : this(ClientRenderServices.ItemIcons)
    {
    }

    /// <summary>Creates an item view using the shared cache of its rendering client.</summary>
    /// <param name="renderCache">The item rendering cache shared with the client renderer.</param>
    public ItemView(ItemIconCache renderCache)
    {
        _iconCache = renderCache;
        Subscribe(WindowProperty, OnWindowChanged);
    }

    /// <summary>Gets or sets the item to display, or null to display no icon.</summary>
    public Item? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureCore(Size availableSize) => Item is null ? Size.Zero : new Size(64, 64);

    /// <inheritdoc />
    protected override void DrawCore(DrawingContext context)
    {
        if (_entry is null)
            return;
        var size = Math.Min(LayoutBounds.Width, LayoutBounds.Height);
        var bounds = new Rect((LayoutBounds.Width - size) / 2, (LayoutBounds.Height - size) / 2, size, size);
        using (context.PushClip(new Rect(0, 0, LayoutBounds.Width, LayoutBounds.Height)))
            context.DrawTexture(bounds, _entry, ImageSamplingMode.Nearest);
    }

    private void OnItemChanged()
    {
        SynchronizeReference();
        InvalidateMeasure();
    }

    private void OnWindowChanged(object? sender, PropertyChangedEventArgs<Window?> args)
    {
        _windowOpenSubscription?.Dispose();
        _windowOpenSubscription = args.NewValue?.Subscribe(Window.IsOpenProperty, OnWindowOpenChanged);
        SynchronizeReference();
    }

    private void OnWindowOpenChanged(object? sender, PropertyChangedEventArgs<bool> args) => SynchronizeReference();

    private void SynchronizeReference()
    {
        var item = Window is { IsOpen: true } ? Item : null;
        if (ReferenceEquals(item, _entry?.Item))
            return;
        if (_entry is not null)
        {
            _iconCache.Release(_entry);
            _entry = null;
        }

        if (item is not null)
            _entry = _iconCache.Acquire(item);
    }
}