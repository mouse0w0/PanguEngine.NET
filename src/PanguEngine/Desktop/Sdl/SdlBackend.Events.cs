using System.Runtime.InteropServices;
using SDL;

namespace PanguEngine.Desktop.Sdl;

internal sealed unsafe partial class SdlBackend
{
    private readonly Dictionary<SDL_WindowID, WeakReference<SdlWindow>> _eventWindows = [];
    private readonly Lock _wakeLock = new();
    private uint _wakeEventType;
    private bool _quitRequested;

    /// <summary>Routes native events to the attached window without keeping a hidden window alive.</summary>
    internal void RegisterWindow(SdlWindow window) =>
        _eventWindows.Add(window.WindowId, new WeakReference<SdlWindow>(window));

    /// <summary>Stops event delivery before the window releases its native resources.</summary>
    internal void UnregisterWindow(SdlWindow window) => _eventWindows.Remove(window.WindowId);

    /// <inheritdoc/>
    internal override bool PumpEvents()
    {
        EnsureMainThread();
        SDL_Event @event = default;
        while (SDL3.SDL_PollEvent(&@event))
        {
            if (@event.Type == SDL_EventType.SDL_EVENT_QUIT)
            {
                _quitRequested = true;
                continue;
            }

            if (@event.Type is SDL_EventType.SDL_EVENT_DROP_FILE or
                SDL_EventType.SDL_EVENT_DROP_TEXT or
                SDL_EventType.SDL_EVENT_DROP_BEGIN or
                SDL_EventType.SDL_EVENT_DROP_COMPLETE or
                SDL_EventType.SDL_EVENT_DROP_POSITION)
            {
                var path = @event.drop.data is null
                    ? null
                    : Marshal.PtrToStringUTF8((nint)@event.drop.data);

                if (_eventWindows.TryGetValue(@event.drop.windowID, out var dropWindowReference) &&
                    dropWindowReference.TryGetTarget(out var dropWindow))
                    dropWindow.HandleDropEvent(@event.Type, path);
                continue;
            }

            if (TryGetWindowId(@event, out var windowId) &&
                _eventWindows.TryGetValue(windowId, out var windowReference) &&
                windowReference.TryGetTarget(out var window))
            {
                window.HandleEvent(in @event);
            }
        }

        return _quitRequested;
    }

    /// <inheritdoc/>
    internal override void WaitEvents(int timeoutMilliseconds)
    {
        EnsureMainThread();

        // SDL subtracts event pumping time before Windows truncates the remainder to whole milliseconds.
        if (OperatingSystem.IsWindows() && timeoutMilliseconds == 1)
            timeoutMilliseconds = 2;
        SDL3.SDL_WaitEventTimeout(null, timeoutMilliseconds);
    }

    /// <inheritdoc/>
    internal override void Wake()
    {
        lock (_wakeLock)
        {
            if (_wakeEventType == 0)
                return;

            SDL_Event notification = new() { type = _wakeEventType };
            SDL3.SDL_PeepEvents(&notification, 1, SDL_EventAction.SDL_ADDEVENT, 0, 0);
        }
    }

    private static bool TryGetWindowId(in SDL_Event @event, out SDL_WindowID id)
    {
        id = @event.Type switch
        {
            SDL_EventType.SDL_EVENT_WINDOW_SHOWN or
                SDL_EventType.SDL_EVENT_WINDOW_HIDDEN or
                SDL_EventType.SDL_EVENT_WINDOW_EXPOSED or
                SDL_EventType.SDL_EVENT_WINDOW_MOVED or
                SDL_EventType.SDL_EVENT_WINDOW_RESIZED or
                SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_METAL_VIEW_RESIZED or
                SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED or
                SDL_EventType.SDL_EVENT_WINDOW_MAXIMIZED or
                SDL_EventType.SDL_EVENT_WINDOW_RESTORED or
                SDL_EventType.SDL_EVENT_WINDOW_MOUSE_ENTER or
                SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE or
                SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED or
                SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST or
                SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED or
                SDL_EventType.SDL_EVENT_WINDOW_HIT_TEST or
                SDL_EventType.SDL_EVENT_WINDOW_ICCPROF_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_SAFE_AREA_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_OCCLUDED or
                SDL_EventType.SDL_EVENT_WINDOW_ENTER_FULLSCREEN or
                SDL_EventType.SDL_EVENT_WINDOW_LEAVE_FULLSCREEN or
                SDL_EventType.SDL_EVENT_WINDOW_DESTROYED or
                SDL_EventType.SDL_EVENT_WINDOW_HDR_STATE_CHANGED or
                SDL_EventType.SDL_EVENT_WINDOW_SETTINGS_CHANGED => @event.window.windowID,
            SDL_EventType.SDL_EVENT_KEY_DOWN or
                SDL_EventType.SDL_EVENT_KEY_UP => @event.key.windowID,
            SDL_EventType.SDL_EVENT_TEXT_EDITING or
                SDL_EventType.SDL_EVENT_TEXT_INPUT or
                SDL_EventType.SDL_EVENT_TEXT_EDITING_CANDIDATES => @event.text.windowID,
            SDL_EventType.SDL_EVENT_MOUSE_MOTION => @event.motion.windowID,
            SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or
                SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP => @event.button.windowID,
            SDL_EventType.SDL_EVENT_MOUSE_WHEEL => @event.wheel.windowID,
            _ => default
        };

        return id != default;
    }
}
