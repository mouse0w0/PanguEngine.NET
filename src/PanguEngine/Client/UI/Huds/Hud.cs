using PanguEngine.Client.Game;
using PanguEngine.UI;

namespace PanguEngine.Client.UI.Huds;

/// <summary>
/// Represents a business component hosted by the persistent client HUD.
/// </summary>
/// <remarks>
/// Factories must create a new component instance for each host. The host mounts its root element,
/// drives the update callbacks, and invokes
/// <see cref="OnDestroy"/> at most once after accepting the component.
/// </remarks>
public abstract class Hud
{
    private bool _destroyed;

    /// <summary>
    /// Initializes a HUD component with its UI root element.
    /// </summary>
    /// <param name="root">The non-null root element owned by this component.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="root"/> is null.</exception>
    protected Hud(UIElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Root = root;
    }

    /// <summary>
    /// Gets the UI root element owned by this component.
    /// </summary>
    public UIElement Root { get; }

    /// <summary>
    /// Invoked in registration order when the first world of a game is ready for play.
    /// </summary>
    /// <param name="game">The newly published game.</param>
    /// <remarks>Changing worlds within the same game does not repeat this callback.</remarks>
    protected virtual void OnGameStarted(ClientGame game)
    {
    }

    /// <summary>
    /// Invoked on each client fixed update.
    /// </summary>
    protected virtual void OnFixedUpdate()
    {
    }

    /// <summary>
    /// Invoked before layout on each prepared window frame.
    /// </summary>
    /// <param name="alpha">The fixed-update interpolation factor.</param>
    protected virtual void OnFrameUpdate(double alpha)
    {
    }

    /// <summary>
    /// Invoked in reverse registration order before a published game's final world is destroyed.
    /// </summary>
    /// <param name="game">The game that is closing.</param>
    /// <remarks>The component remains available for subsequent games.</remarks>
    protected virtual void OnGameClosing(ClientGame game)
    {
    }

    /// <summary>
    /// Invoked once when the hosting HUD closes and cleans up this accepted component.
    /// </summary>
    protected virtual void OnDestroy()
    {
    }

    internal void GameStarted(ClientGame game) => OnGameStarted(game);

    internal void UpdateFixed() => OnFixedUpdate();

    internal void UpdateFrame(double alpha) => OnFrameUpdate(alpha);

    internal void GameClosing(ClientGame game) => OnGameClosing(game);

    internal void DestroyHud()
    {
        if (_destroyed)
            return;

        _destroyed = true;
        OnDestroy();
    }
}
