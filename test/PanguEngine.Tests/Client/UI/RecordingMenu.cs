using PanguEngine.Client.UI;
using PanguEngine.UI;

namespace PanguEngine.Tests.Client.UI;

internal sealed class RecordingMenu(UIElement? root = null) : GameMenu(root)
{
    internal Action? Opening { get; set; }
    internal Action? Opened { get; set; }
    internal Action? Closing { get; set; }
    internal Action? Closed { get; set; }
    internal Action? FixedAction { get; set; }
    internal Action<double>? FrameAction { get; set; }

    protected override void OnOpening() => Opening?.Invoke();
    protected override void OnOpened() => Opened?.Invoke();
    protected override void OnClosing() => Closing?.Invoke();
    protected override void OnClosed() => Closed?.Invoke();
    protected override void OnFixedUpdate() => FixedAction?.Invoke();
    protected override void OnFrameUpdate(double alpha) => FrameAction?.Invoke(alpha);
}
