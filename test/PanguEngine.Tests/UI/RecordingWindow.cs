using PanguEngine.UI;

namespace PanguEngine.Tests.UI;

internal sealed class RecordingWindow(UIElement? content = null) : Window(content)
{
    internal Action? Opening { get; set; }
    internal Action? Opened { get; set; }
    internal Action? Closing { get; set; }
    internal Action? Closed { get; set; }

    protected override void OnOpening() => Opening?.Invoke();
    protected override void OnOpened() => Opened?.Invoke();
    protected override void OnClosing() => Closing?.Invoke();
    protected override void OnClosed() => Closed?.Invoke();
}
