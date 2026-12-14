namespace PanguEngine.UI;

/// <summary>A window that can return a typed result when shown modally.</summary>
/// <typeparam name="TResult">The result type. Use a nullable type to distinguish cancellation from zero.</typeparam>
/// <param name="content">The initial content of the dialog.</param>
public class Dialog<TResult>(UIElement? content = null) : Window(content)
{
    /// <summary>Shows the dialog and returns its result, or the default value if closed without a result.</summary>
    /// <param name="owner">The window whose input is blocked while this dialog is visible.</param>
    public override Task<TResult> ShowModal(Window owner) => UIToolkit.WindowManager.ShowModal<TResult>(this, owner);

    /// <summary>Closes the current modal dialog with the specified result.</summary>
    /// <param name="result">The value returned to the caller.</param>
    public void Close(TResult result)
    {
        if (ModalSession is not DialogSession<TResult> session)
            throw new InvalidOperationException("The window is not being shown as a dialog.");

        UIToolkit.WindowManager.CloseDialog(this, session, result);
    }
}

internal abstract class DialogSession
{
    internal Exception? Error { get; set; }
    internal abstract void Complete();
}

internal sealed class DialogSession<TResult> : DialogSession
{
    private readonly TaskCompletionSource<TResult>
        _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<TResult> Task => _completion.Task;
    internal TResult Result { get; set; } = default!;

    internal override void Complete()
    {
        if (Error is { } error)
            _completion.SetException(error);
        else
            _completion.SetResult(Result);
    }
}