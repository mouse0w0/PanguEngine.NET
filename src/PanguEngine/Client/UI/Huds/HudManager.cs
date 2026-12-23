using System.Diagnostics.CodeAnalysis;
using PanguEngine.Client.Game;
using PanguEngine.Registries;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Client.UI.Huds;

/// <summary>
/// Provides the persistent, non-interactive client HUD and hosts registered HUD components.
/// </summary>
public sealed class HudManager
{
    private readonly Panel _root;
    private readonly Dictionary<ResourceKey, Hud> _hudsByKey = [];
    private readonly List<Hud> _hudsInOrder = [];

    internal HudManager(Surface surface)
    {
        _root = new Panel();
        Window = new HudWindow(this, _root) { FillSurface = true };
        Window.OpenCore(surface);
    }

    /// <summary>
    /// Gets a running HUD component by its registry key.
    /// </summary>
    /// <param name="key">The key of the HUD component.</param>
    /// <returns>The running HUD component.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the HUD window is closed, or in Debug builds when accessed from outside the host UI thread.
    /// </exception>
    /// <exception cref="KeyNotFoundException">Thrown when no component with the key is running.</exception>
    public Hud Get(ResourceKey key)
    {
        Window.VerifyOwnerThread();
        return _hudsByKey[key];
    }

    /// <summary>
    /// Attempts to get a running HUD component by its registry key.
    /// </summary>
    /// <param name="key">The key of the HUD component.</param>
    /// <param name="hud">The running HUD component when found.</param>
    /// <returns>Whether a component with the key is running.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the HUD window is closed, or in Debug builds when accessed from outside the host UI thread.
    /// </exception>
    public bool TryGet(ResourceKey key, [NotNullWhen(true)] out Hud? hud)
    {
        Window.VerifyOwnerThread();
        return _hudsByKey.TryGetValue(key, out hud);
    }

    internal HudWindow Window { get; }

    internal bool IsVisible
    {
        get => _root.Visibility == Visibility.Visible;
        set => _root.Visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    internal void Initialize(IRegistry<HudDefinition> definitions)
    {
        foreach (var entry in definitions.Entries)
            Accept(entry.Key, entry.Value.Create());
    }

    internal void GameStarted(ClientGame game)
    {
        IsVisible = true;
        foreach (var hud in _hudsInOrder)
            hud.GameStarted(game);
    }

    internal void Update() => Window.Update(null);

    internal void UpdateFrame(double alpha) => Window.Update(alpha);

    internal void GameClosing(ClientGame game)
    {
        for (var index = _hudsInOrder.Count - 1; index >= 0; index--)
            _hudsInOrder[index].GameClosing(game);
    }

    internal void Close()
    {
        Window.DeactivateForClose();
        for (var index = _hudsInOrder.Count - 1; index >= 0; index--)
            _hudsInOrder[index].DestroyHud();

        Window.CloseCore(wasFocused: false);
        _hudsByKey.Clear();
        _hudsInOrder.Clear();
    }

    private void Accept(ResourceKey key, Hud hud)
    {
        if (hud is null)
            throw new InvalidOperationException($"HUD factory for '{key}' returned null.");
        if (hud.Root.Parent is not null || hud.Root.Window is not null)
            throw new InvalidOperationException($"HUD factory for '{key}' returned an already mounted root node.");

        _hudsByKey.Add(key, hud);
        _hudsInOrder.Add(hud);
        _root.Children.Add(hud.Root);
    }

    private void DispatchFixedUpdate()
    {
        foreach (var hud in _hudsInOrder)
            hud.UpdateFixed();
    }

    private void DispatchFrameUpdate(double alpha)
    {
        foreach (var hud in _hudsInOrder)
            hud.UpdateFrame(alpha);
    }

    internal sealed class HudWindow(HudManager owner, Panel root) : Window(root)
    {
        internal override void VerifyCanRegister() =>
            throw new InvalidOperationException("The HUD lifetime is controlled by its client.");

        internal override void VerifyCanClose() =>
            throw new InvalidOperationException("The HUD lifetime is controlled by its client.");

        internal void Update(double? alpha)
        {
            BeginUpdate();
            try
            {
                if (alpha is { } frameAlpha)
                    owner.DispatchFrameUpdate(frameAlpha);
                else
                    owner.DispatchFixedUpdate();
            }
            finally
            {
                EndUpdate();
            }
        }
    }
}
