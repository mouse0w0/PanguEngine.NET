namespace PanguEngine.UI;

public sealed partial class WindowManager
{
    private readonly List<DialogSession> _closedDialogs = [];

    internal Task<TResult> ShowModal<TResult>(Window window, Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var session = new DialogSession<TResult>();
        ShowCore(window, owner, session);
        return session.Task;
    }

    internal void CloseDialog<TResult>(Dialog<TResult> window, DialogSession<TResult> session, TResult result)
    {
        ChangeWindows(() =>
        {
            try
            {
                CloseWindow(window, restoreFocus: true);
            }
            finally
            {
                if (!window.IsOpen)
                    session.Result = result;
            }
        });
    }

    private static Window? VisibleDialog(Window owner) =>
        owner.RequestedDialog is { IsVisible: true, IsOpen: true } dialog ? dialog : null;

    internal static bool IsBlocked(Window window)
    {
        Window? branch = null;
        for (var current = window; current is not null; current = current.Owner)
        {
            if (VisibleDialog(current) is { } dialog && !ReferenceEquals(branch, dialog))
                return true;
            branch = current;
        }

        return false;
    }

    private static Window? FindFocusedDialog(Window? window)
    {
        for (var current = window; current is not null; current = current.Owner)
        {
            if (current.IsModal)
                return current;
        }

        return null;
    }

    private void RestoreBranch(Window window)
    {
        if (!window.IsVisible && window.Owner is { IsVisible: true } owner)
            VerifyOwner(owner);

        window.RequestVisibility(true);
        var restoringDialog = window.IsModal && !window.IsVisible;
        if (restoringDialog)
            BringToFront(window);
        if (window.Owner is { IsVisible: false })
            return;

        ShowBranch(window);
        if (RootPopup is { } popup && IsBlocked(popup))
            CloseWindow(popup, restoreFocus: false);

        var target = window;
        while (VisibleDialog(target) is { } dialog)
            target = dialog;
        if (ActivePopup is null && CanActivate(target))
        {
            if (!restoringDialog)
                BringToFront(window);
            SelectWindow(target, restoreFocus: true);
        }
    }
}