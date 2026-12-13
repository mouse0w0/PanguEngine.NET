using PanguEngine.Input;
using PanguEngine.UI;

namespace PanguEngine.Client.UI;

/// <summary>
/// Provides game policies and update callbacks when opened as the current menu by <see cref="UIManager"/>.
/// </summary>
public class GameMenu : Window
{
    /// <summary>
    /// Initializes a game menu that fills its surface by default.
    /// </summary>
    /// <param name="root">The initial root element, or null to create an empty menu.</param>
    public GameMenu(UIElement? root = null) : base(root)
    {
        FillSurface = true;
    }

    /// <summary>
    /// Gets the input context used while this menu receives input.
    /// </summary>
    public InputContext InputContext { get; init; } = BuiltinInputContexts.Ui;

    /// <summary>
    /// Gets whether the game host pauses the game while this menu is current.
    /// </summary>
    public bool PausesGame { get; init; }

    /// <summary>
    /// Gets whether the game host closes this menu when Escape is pressed.
    /// </summary>
    public bool CloseOnEscape { get; init; }

    /// <summary>Updates the menu at the client's fixed update frequency.</summary>
    protected virtual void OnFixedUpdate()
    {
    }

    /// <summary>Updates the menu before layout for a client frame.</summary>
    /// <param name="alpha">The interpolation factor between fixed updates.</param>
    protected virtual void OnFrameUpdate(double alpha)
    {
    }

    internal void Update()
    {
        VerifyOwnerThread();
        BeginUpdate();
        try
        {
            if (IsWindowActive())
                OnFixedUpdate();
        }
        finally
        {
            EndUpdate();
        }
    }

    internal void UpdateFrame(double alpha)
    {
        VerifyOwnerThread();
        BeginUpdate();
        try
        {
            if (IsWindowActive())
                OnFrameUpdate(alpha);
        }
        finally
        {
            EndUpdate();
        }
    }
}