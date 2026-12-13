using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.UI;

public sealed class UIElementParentTests
{
    [Fact]
    public void PublicWritesCannotReplaceOrClearTheParent()
    {
        var node = new Panel();
        var parent = new Panel();
        parent.Children.Add(node);

        Assert.Throws<InvalidOperationException>(() => node.SetValue(UIElement.ParentProperty, new Panel()));
        Assert.Throws<InvalidOperationException>(() => node.ClearValue(UIElement.ParentProperty));
        Assert.Same(parent, node.Parent);
    }

    [Fact]
    public void SubscriptionIgnoresReorderingAndStopsAfterDisposal()
    {
        var parent = new Panel();
        var node = new Panel();
        parent.Children.Add(node);
        parent.Children.Add(new Panel());
        var changes = new List<(Container? OldValue, Container? NewValue)>();
        using var subscription = node.Subscribe(UIElement.ParentProperty, (_, args) =>
        {
            Assert.Same(args.NewValue, node.Parent);
            changes.Add((args.OldValue, args.NewValue));
        });

        Assert.Empty(changes);
        node.MoveToFront();
        node.MoveToBack();
        parent.Children[0] = node;
        Assert.Empty(changes);

        parent.Children.Remove(node);
        Assert.False(parent.Children.Remove(node));
        parent.Children.Add(node);
        Assert.Equal([(parent, null), (null, parent)], changes);

        subscription.Dispose();
        parent.Children.Remove(node);
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public void ReplacementAndClearNotifyAffectedChildren()
    {
        var parent = new Panel();
        var original = new Panel();
        var replacement = new Panel();
        parent.Children.Add(original);
        var originalChanges = new List<(Container? OldValue, Container? NewValue)>();
        var replacementChanges = new List<(Container? OldValue, Container? NewValue)>();
        using var originalSubscription = original.Subscribe(UIElement.ParentProperty,
            (_, args) => originalChanges.Add((args.OldValue, args.NewValue)));
        using var replacementSubscription = replacement.Subscribe(UIElement.ParentProperty,
            (_, args) => replacementChanges.Add((args.OldValue, args.NewValue)));

        parent.Children[0] = replacement;
        parent.Children.Clear();

        Assert.Equal([(parent, null)], originalChanges);
        Assert.Equal([(null, parent), (parent, null)], replacementChanges);
        Assert.Null(original.Parent);
        Assert.Null(replacement.Parent);
    }

    [Fact]
    public void BecomingSceneRootNotifiesParentLossWithoutChangingDescendantParents()
    {
        var parent = new Panel();
        var node = new Panel();
        var descendant = new Panel();
        node.Children.Add(descendant);
        parent.Children.Add(node);
        var scene = new Window(parent);
        var changes = new List<(Container? OldValue, Container? NewValue)>();
        var descendantNotifications = 0;
        using var subscription = node.Subscribe(UIElement.ParentProperty,
            (_, args) => changes.Add((args.OldValue, args.NewValue)));
        using var descendantSubscription = descendant.Subscribe(UIElement.ParentProperty,
            (_, _) => descendantNotifications++);

        scene.Content = node;

        Assert.Equal([(parent, null)], changes);
        Assert.Equal(0, descendantNotifications);
        Assert.Null(node.Parent);
        Assert.Same(node, descendant.Parent);
        Assert.Same(scene, node.Window);
    }

    [Fact]
    public void ParentChangesNotifyAfterTheCurrentValueIsUpdated()
    {
        var node = new Panel();
        var first = new Panel();
        var second = new Panel();
        var changes = new List<(Container? OldValue, Container? NewValue)>();
        node.PropertyChanged += (_, args) =>
        {
            if (args.Property.Name != nameof(UIElement.Parent))
                return;

            var change = Assert.IsType<PropertyChangedEventArgs<Container?>>(args);
            Assert.Same(change.NewValue, node.Parent);
            changes.Add((change.OldValue, change.NewValue));
        };

        first.Children.Add(node);
        second.Children.Add(node);
        second.Children.Remove(node);

        Assert.Equal([(null, first), (first, null), (null, second), (second, null)], changes);
    }

    [Fact]
    public void MovingBetweenParentsTransfersTheSubtreeToTheNewWindow()
    {
        var node = new Panel();
        var child = new Panel();
        node.Children.Add(child);
        var firstParent = new Panel();
        var secondParent = new Panel();
        firstParent.Children.Add(node);
        var first = new Window(firstParent);
        var second = new Window(secondParent);
        Assert.Same(first, child.Window);

        secondParent.Children.Add(node);

        Assert.Empty(firstParent.Children);
        Assert.Same(secondParent, node.Parent);
        Assert.Same(node, child.Parent);
        Assert.Same(second, node.Window);
        Assert.Same(second, child.Window);
    }
}