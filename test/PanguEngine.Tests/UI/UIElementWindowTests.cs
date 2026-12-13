using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.UI;

public sealed class UIElementWindowTests
{
    [Fact]
    public void PublicWritesCannotReplaceOrClearTheOwningWindow()
    {
        var node = new Panel();
        var window = new Window(node);

        Assert.Throws<InvalidOperationException>(() => node.SetValue(UIElement.WindowProperty, new Window()));
        Assert.Throws<InvalidOperationException>(() => node.ClearValue(UIElement.WindowProperty));
        Assert.Same(window, node.Window);
    }

    [Fact]
    public void DescendantSubscriptionFollowsContentTransfersUntilDisposed()
    {
        var root = new Panel();
        var node = new Panel();
        root.Children.Add(node);
        var first = new Window(root);
        var second = new Window();
        var changes = new List<Window?>();
        using var subscription = node.Subscribe(UIElement.WindowProperty, (_, args) => changes.Add(args.NewValue));

        second.Content = root;
        Assert.Same(second, node.Window);
        Assert.Same(second, changes.Last());
        changes.Clear();
        second.Content = root;
        Assert.Empty(changes);

        subscription.Dispose();
        first.Content = root;
        Assert.Empty(changes);
        Assert.Same(first, node.Window);
    }

    [Fact]
    public void OwnershipChangesNotifyAfterTheCurrentNodeIsUpdated()
    {
        var node = new Panel();
        var first = new Window();
        var second = new Window();
        var changes = new List<(Window? OldValue, Window? NewValue)>();
        node.PropertyChanged += (_, args) =>
        {
            if (args.Property.Name != nameof(UIElement.Window))
                return;

            var change = Assert.IsType<PropertyChangedEventArgs<Window?>>(args);
            Assert.Same(change.NewValue, node.Window);
            changes.Add((change.OldValue, change.NewValue));
        };

        first.Content = node;
        second.Content = node;
        second.Content = null;

        Assert.Equal([(null, first), (first, second), (second, null)], changes);
        Assert.Null(first.Content);
        Assert.Null(node.Window);
    }
}