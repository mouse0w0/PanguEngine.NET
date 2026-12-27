using PanguEngine.Collections;

namespace PanguEngine.UI.Controls;

/// <summary>
/// Hosts the single content element of a scroll view inside a clipped viewport.
/// </summary>
/// <remarks>
/// The owner supplies the content constraint during measurement and the visible area during arrangement.
/// Drawing and hit testing share the same scroll offset and viewport clip.
/// Content migration is detected through the observable child collection, so an element moved to another
/// parent clears the owning scroll view's content reference without a parent-level hook.
/// </remarks>
internal sealed class ScrollViewport : Container
{
    private UIElement? _content;

    internal ScrollViewport()
    {
        ClipToBounds = true;
        Children.Changed += OnChildrenChanged;
    }

    /// <summary>
    /// Gets or sets the owning scroll view notified when content leaves this viewport.
    /// </summary>
    internal ScrollView? Owner { get; init; }

    /// <summary>
    /// Gets or sets the effective content offset used when arranging the content element.
    /// </summary>
    internal Point Offset { get; set; }

    /// <summary>
    /// Replaces the content element, moving elements through the validated parent operations.
    /// </summary>
    /// <param name="content">The new content element, or null to clear the content.</param>
    internal void SetContent(UIElement? content)
    {
        if (ReferenceEquals(_content, content))
            return;

        if (_content is not null && ReferenceEquals(_content.Parent, this))
            Children.Remove(_content);

        _content = content;
        if (content is not null && !ReferenceEquals(content.Parent, this))
            Children.Add(content);
    }

    /// <inheritdoc />
    protected override Size MeasureCore(Size availableSize)
    {
        var content = _content;
        if (content is null)
            return Size.Zero;

        content.Measure(availableSize, ContentReference);
        return content.DesiredSize;
    }

    /// <inheritdoc />
    protected override void ArrangeCore(Size finalSize)
    {
        var content = _content;
        if (content is null)
            return;

        var extent = content.DesiredSize;
        var slotWidth = Math.Max(finalSize.Width, extent.Width);
        var slotHeight = Math.Max(finalSize.Height, extent.Height);
        content.ArrangeMeasured(new Rect(-Offset.X, -Offset.Y, slotWidth, slotHeight));
    }

    private void OnChildrenChanged(object? sender, ListChangedEventArgs<UIElement> change)
    {
        foreach (var child in change.OldItems)
        {
            if (ReferenceEquals(child, _content) && !ReferenceEquals(child.Parent, this))
            {
                _content = null;
                Owner?.OnViewportContentRemoved(child);
            }
        }
    }
}