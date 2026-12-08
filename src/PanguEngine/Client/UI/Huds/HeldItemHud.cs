using PanguEngine.Client.UI.Controls;
using PanguEngine.UI;

namespace PanguEngine.Client.UI.Huds;

/// <summary>Displays the controlled player's current held item at the bottom center of the HUD.</summary>
public sealed class HeldItemHud : Hud
{
    /// <summary>Creates the held item display using the current client's icon cache.</summary>
    public HeldItemHud() : base(new ItemView()
    {
        Width = 64,
        Height = 64,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 16)
    })
    {
    }

    /// <inheritdoc />
    protected override void OnFrameUpdate(double alpha) =>
        ((ItemView)Root).Item = ClientEngine.Current.Game is { IsPlaying: true } game
            ? game.World.Player.HeldItem
            : null;
}