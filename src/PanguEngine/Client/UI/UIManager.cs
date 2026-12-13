using System.Diagnostics;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Registries;
using PanguEngine.UI;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI;

/// <summary>
/// Manages the persistent HUD and the current game menu.
/// </summary>
/// <remarks>
/// The engine owns this manager and destroys it after UI dispatch has stopped.
/// Access requires the shared host UI thread; thread diagnostics are enabled only in Debug builds.
/// </remarks>
public sealed class UIManager
{
    private readonly Queue<GameMenu?> _pendingMenus = [];
    private bool _isTransitioning;
    private bool _isDestroying;
    private bool _isInitializingHud;
    private bool _isUpdating;
    private bool _destroyed;

    internal UIManager()
    {
        Windows = UIToolkit.WindowManager;
        Surface = Windows.CreateSurface();
        Windows.BackgroundCloseRequested += Close;
        Hud = new HudManager(Surface);
    }

    /// <summary>
    /// Gets the persistent client HUD.
    /// </summary>
    public HudManager Hud { get; }

    /// <summary>Gets the presentation surface shared by the client's UI windows.</summary>
    public Surface Surface { get; }

    /// <summary>Gets the manager of UI windows in the game window.</summary>
    public WindowManager Windows { get; }

    /// <summary>
    /// Gets the current game menu, or null while there is no menu.
    /// </summary>
    public GameMenu? CurrentMenu => Windows.Hosts(Surface) ? Windows.BackgroundWindow as GameMenu : null;

    internal bool IsGameActive { get; set; }

    internal event Action<GameMenu?, GameMenu?>? CurrentMenuChanged;

    internal void InitializeHud(IRegistry<HudDefinition> definitions)
    {
        VerifyAccess();
        VerifyLifecycleOperation();
        VerifyNotUpdating();
        if (!definitions.IsFrozen)
            throw new InvalidOperationException("HUD initialization requires frozen definitions.");

        _isTransitioning = true;
        _isInitializingHud = true;
        try
        {
            Hud.Initialize(definitions);
        }
        finally
        {
            _isInitializingHud = false;
            _isTransitioning = false;
        }
    }

    /// <summary>
    /// Opens a game menu, replacing the current menu when necessary.
    /// </summary>
    /// <remarks>
    /// Reentrant requests execute in order after the current menu change and its notifications complete.
    /// A lifecycle failure propagates immediately and prevents subsequent menu change notifications.
    /// Deferred failures are reported by the outermost Open or Close call, and remaining requests are discarded.
    /// Menu changes from game update callbacks must be posted to UIToolkit. Toolkit callbacks may switch menus directly.
    /// </remarks>
    /// <param name="menu">The menu to open.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="menu"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the menu cannot be opened or the manager is initializing the HUD, shutting down,
    /// updating, updating layout, or generating drawing commands.
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the manager is shut down.</exception>
    public void Open(GameMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        RequestMenuChange(menu);
    }

    /// <summary>
    /// Closes the current menu.
    /// </summary>
    /// <remarks>
    /// Reentrant requests execute after the current menu change and its notifications complete.
    /// A deferred close applies to the menu current when the request executes.
    /// A lifecycle failure propagates immediately and prevents subsequent menu change notifications.
    /// Deferred failures are reported by the outermost Open or Close call, and remaining requests are discarded.
    /// Menu changes from game update callbacks must be posted to UIToolkit. Toolkit callbacks may switch menus directly.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the manager is initializing the HUD, shutting down, updating, updating layout,
    /// or generating drawing commands.
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the manager is shut down.</exception>
    public void Close() => RequestMenuChange(null);

    private void RequestMenuChange(GameMenu? menu)
    {
        VerifyAccess();
        VerifyLifecycleOperation(allowQueuedChange: true);
        VerifyNotUpdating(allowToolkitUpdate: true);
        _pendingMenus.Enqueue(menu);
        if (_isTransitioning)
            return;

        _isTransitioning = true;
        try
        {
            while (_pendingMenus.TryDequeue(out var next))
            {
                var previous = CurrentMenu;
                if (ReferenceEquals(next, previous))
                    continue;

                Windows.SetBackgroundWindow(next);
                CurrentMenuChanged?.Invoke(previous, next);
            }
        }
        finally
        {
            _pendingMenus.Clear();
            _isTransitioning = false;
        }
    }

    internal void Update()
    {
        VerifyAccess();
        VerifyLifecycleOperation();
        VerifyNotUpdating();

        _isUpdating = true;
        try
        {
            if (IsGameActive)
                Hud.Update();
            CurrentMenu?.Update();
        }
        finally
        {
            _isUpdating = false;
        }
    }

    /// <summary>Updates the HUD and current menu and prepares the windows for drawing.</summary>
    /// <remarks>
    /// Runs toolkit actions and tickers before the HUD and menu frame callbacks, then lays out all windows.
    /// </remarks>
    /// <param name="viewportSize">The output viewport size.</param>
    /// <param name="alpha">The interpolation factor between fixed updates.</param>
    internal void UpdateFrame(Size viewportSize, double alpha)
        => UpdateFrame(viewportSize, alpha, Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()));

    /// <summary>Updates the HUD and current menu and prepares the windows for drawing.</summary>
    /// <remarks>
    /// Runs toolkit actions and tickers before the HUD and menu frame callbacks, then lays out all windows.
    /// </remarks>
    /// <param name="viewportSize">The output viewport size.</param>
    /// <param name="alpha">The interpolation factor between fixed updates.</param>
    /// <param name="frameTime">The absolute monotonic time shared by tickers in this frame.</param>
    internal void UpdateFrame(Size viewportSize, double alpha, TimeSpan frameTime)
    {
        VerifyAccess();
        VerifyLifecycleOperation();
        VerifyNotUpdating();

        UIToolkit.UpdateFrame(frameTime);
        _isUpdating = true;
        try
        {
            if (IsGameActive)
                Hud.UpdateFrame(alpha);
            if (CurrentMenu is { IsOpen: true } menu)
                menu.UpdateFrame(alpha);
            Surface.Resize(viewportSize);
            var hud = IsGameActive && Hud.Window.IsOpen ? Hud.Window : null;
            hud?.PrepareLayout();
            Windows.PrepareFrame();
            if (hud?.Content is { IsArrangeValid: false })
                hud.PrepareLayout();
        }
        finally
        {
            _isUpdating = false;
        }
    }

    internal void AppendDrawCommands(DrawCommandList commands)
    {
        VerifyAccess();
        VerifyLifecycleOperation();
        VerifyNotUpdating();
        if (IsGameActive)
            commands.AppendWindow(Hud.Window, Hud.Window.OutputBounds);
        Windows.AppendDrawCommands(commands);
    }

    internal void Destroy()
    {
        if (_destroyed)
            return;

        VerifyAccess();
        VerifyLifecycleOperation();
        VerifyNotUpdating();
        var menu = CurrentMenu;
        _isTransitioning = true;
        _isDestroying = true;
        try
        {
            Windows.DetachSurface();
            _destroyed = true;
            Hud.Close();
            if (menu is not null)
                CurrentMenuChanged?.Invoke(menu, null);
        }
        finally
        {
            _isDestroying = false;
            _isTransitioning = false;
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        UIToolkit.VerifyAccess();
    }

    private void VerifyLifecycleOperation(bool allowQueuedChange = false)
    {
        if (!allowQueuedChange || !_isTransitioning)
            Windows.VerifyCanChange();
        if (_isTransitioning && (!allowQueuedChange || _isDestroying || _isInitializingHud))
            throw new InvalidOperationException("The UI manager is already changing menus.");
        if (Hud.Window.IsUpdatingLayout || Hud.Window.IsDrawing)
        {
            throw new InvalidOperationException(
                "The UI manager cannot change menus while the HUD is updating or drawing.");
        }

        if (CurrentMenu?.IsUpdatingLayout == true)
            throw new InvalidOperationException("The UI manager cannot change menus during layout.");
        if (CurrentMenu?.IsDrawing == true)
        {
            throw new InvalidOperationException(
                "The UI manager cannot change menus while drawing commands are generated.");
        }
    }

    private void VerifyNotUpdating(bool allowToolkitUpdate = false)
    {
        if (_isUpdating || (!allowToolkitUpdate && UIToolkit.IsUpdatingFrame) ||
            Hud.Window.IsUpdating || CurrentMenu?.IsUpdating == true)
            throw new InvalidOperationException("The UI manager cannot perform this operation during an update.");
    }
}