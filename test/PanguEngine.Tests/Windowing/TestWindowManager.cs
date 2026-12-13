using PanguEngine.Windowing;

namespace PanguEngine.Tests.Windowing;

internal sealed class TestWindowManager : PlatformWindowManager
{
    private readonly Func<PlatformWindowOptions, PlatformWindow> _createWindow;
    private readonly Action? _pumpEvents;

    internal TestWindowManager(
        PlatformWindow primaryWindow,
        Func<PlatformWindowOptions, PlatformWindow> createWindow)
        : this(primaryWindow, createWindow, static () => 0, null)
    {
    }

    internal TestWindowManager(
        PlatformWindow primaryWindow,
        Func<PlatformWindowOptions, PlatformWindow> createWindow,
        Func<double> getTime)
        : this(primaryWindow, createWindow, getTime, null)
    {
    }

    internal TestWindowManager(
        PlatformWindow primaryWindow,
        Func<PlatformWindowOptions, PlatformWindow> createWindow,
        Func<double> getTime,
        Action? pumpEvents)
        : base(getTime)
    {
        if (!primaryWindow.IsPrimary)
            throw new InvalidOperationException("Window is not a primary window.");

        _createWindow = createWindow;
        _pumpEvents = pumpEvents;
        AddWindow(primaryWindow);
    }

    protected override PlatformWindow CreateWindowCore(PlatformWindowOptions options) => _createWindow(options);

    protected override void PumpEventsCore() => _pumpEvents?.Invoke();

    protected override void DestroyCore()
    {
    }
}