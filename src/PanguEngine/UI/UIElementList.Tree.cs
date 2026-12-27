using PanguEngine.UI.Styling;

namespace PanguEngine.UI;

public sealed partial class UIElementList
{
    private void VerifyTreeAccess() => _owner.Window?.VerifyTreeMutationAccess();

    private void ReplaceChildren(int index, int count, IReadOnlyList<UIElement> newItems, Action updateStorage)
    {
        VerifyTreeAccess();
        var oldItems = this.Skip(index).Take(count).ToArray();
        var replacements = new HashSet<UIElement>(oldItems, ReferenceEqualityComparer.Instance);
        var additions = new HashSet<UIElement>(ReferenceEqualityComparer.Instance);
        foreach (var child in newItems)
        {
            ArgumentNullException.ThrowIfNull(child);
            if (!additions.Add(child) || (ReferenceEquals(child.Parent, _owner) && !replacements.Contains(child)))
                throw new InvalidOperationException("The UI node is already a child of this parent.");
        }

        var incoming = newItems.Where(child => !ReferenceEquals(child.Parent, _owner)).ToArray();
        var outgoing = oldItems.Where(child => !additions.Contains(child)).ToArray();
        foreach (var child in incoming)
        {
            VerifyIncomingChild(child);
        }

        var hasSource = incoming.Any(child => child.Parent is not null);
        if (hasSource)
        {
            foreach (var child in incoming)
                child.Parent?.Children.Remove(child);
            foreach (var child in incoming)
            {
                if (child.Parent is not null)
                    throw new InvalidOperationException("The UI node was reparented during removal notification.");
                VerifyIncomingChild(child);
            }

            VerifyTreeAccess();
        }

        UpdateChildren(incoming, outgoing, updateStorage);
    }

    private void VerifyIncomingChild(UIElement child)
    {
        child.Window?.VerifyTreeMutationAccess();
        for (UIElement? ancestor = _owner; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ReferenceEquals(ancestor, child))
                throw new InvalidOperationException("Adding the UI node would create a parent cycle.");
        }

        if (child.Parent is null && child.Window is not null)
            throw new InvalidOperationException("A window's content must be cleared before it can become a child.");
    }

    private void UpdateChildren(UIElement[] incoming, UIElement[] outgoing, Action updateStorage)
    {
        var changedNodes = outgoing.Concat(incoming)
            .Select(child => (Child: child, OldWindow: child.Window)).ToArray();
        var affectedWindows = new List<Window>();
        AddAffectedWindow(affectedWindows, _owner.Window);
        foreach (var (_, oldWindow) in changedNodes)
            AddAffectedWindow(affectedWindows, oldWindow);
        var activeWindows = BeginRuntimeOperations(affectedWindows);
        try
        {
            updateStorage();

            var notifications = new UIElement.ReferenceNotifications(defer: true);
            foreach (var (child, _) in changedNodes)
                child.ResetLayoutSubtree(ref notifications);
            try
            {
                foreach (var child in outgoing)
                    child.SetParent(null);
                foreach (var child in incoming)
                    child.SetParent(_owner);
            }
            catch
            {
                foreach (var child in outgoing)
                    child.RecoverParentChange(null);
                foreach (var child in incoming)
                    child.RecoverParentChange(_owner);
                _owner.InvalidateTreeStructure();
                _owner.InvalidateStyle(includeSubtree: true);
                foreach (var window in activeWindows)
                    window.CommitInputStateAfterTreeChange();
                throw;
            }

            foreach (var child in outgoing)
                child.SetWindowRecursive(null);
            foreach (var child in incoming)
                child.SetWindowRecursive(_owner.Window);

            _owner.InvalidateTreeStructure();
            _owner.InvalidateStyle();

            var styleEntries = new List<UIElement>();
            UIElement.AddRelationshipRefreshEntry(styleEntries, _owner,
                _owner.Window?.StyleResolver ?? StyleResolver.Default);
            foreach (var (child, oldWindow) in changedNodes)
            {
                UIElement.AddSubtreeRefreshEntry(styleEntries, child,
                    oldWindow?.StyleResolver ?? StyleResolver.Default,
                    child.Window?.StyleResolver ?? StyleResolver.Default,
                    windowChanged: !ReferenceEquals(oldWindow, child.Window));
            }

            CommitAndNotifyWithStyle(activeWindows, styleEntries);
            notifications.Flush();
        }
        finally
        {
            EndRuntimeOperations(activeWindows);
        }
    }

    private void ReorderChildren(Action updateStorage)
    {
        var resolver = _owner.Window?.StyleResolver ?? StyleResolver.Default;
        var refreshStyles = resolver.HasSiblingRelationships || resolver.HasChildIndexedPseudoClasses;
        var affectedWindows = new List<Window>();
        if (refreshStyles)
            AddAffectedWindow(affectedWindows, _owner.Window);
        var activeWindows = BeginRuntimeOperations(affectedWindows);
        try
        {
            updateStorage();
            _owner.InvalidateTreeStructure();
            if (refreshStyles)
                CommitAndNotifyWithStyle(activeWindows, [_owner]);
        }
        finally
        {
            EndRuntimeOperations(activeWindows);
        }
    }

    private static void AddAffectedWindow(List<Window> windows, Window? window)
    {
        if (window is not null && !windows.Contains(window))
            windows.Add(window);
    }

    private static List<Window> BeginRuntimeOperations(List<Window> windows)
    {
        var activeWindows = new List<Window>(windows.Count);
        try
        {
            foreach (var window in windows)
            {
                if (window.BeginRuntimeOperationIfOpen())
                    activeWindows.Add(window);
            }
        }
        catch
        {
            EndRuntimeOperations(activeWindows);
            throw;
        }

        return activeWindows;
    }

    private static void EndRuntimeOperations(List<Window> windows)
    {
        for (var index = windows.Count - 1; index >= 0; index--)
            windows[index].EndRuntimeOperation();
    }

    private static void CommitAndNotifyWithStyle(
        List<Window> windows,
        IReadOnlyList<UIElement> styleEntries)
    {
        var snapshots = new List<(Window Window, Window.InputStateCleanupSnapshot Snapshot)>();
        foreach (var window in windows)
        {
            if (window.CommitInputStateAfterTreeChange() is { } snapshot)
                snapshots.Add((window, snapshot));
        }

        UIElement.InvalidateStyleSubtreeBatch(styleEntries);
        foreach (var (window, snapshot) in snapshots)
            window.NotifyInputStateLoss(snapshot);
    }
}