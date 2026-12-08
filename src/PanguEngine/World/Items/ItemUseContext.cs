using PanguEngine.Server;
using PanguEngine.Server.World;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.World.Items;

/// <summary>Provides authoritative world access and targeting information for one item use.</summary>
/// <remarks>Access this context only during the server's call to the item.</remarks>
public sealed class ItemUseContext
{
    /// <summary>Creates the context for one authoritative item use.</summary>
    internal ItemUseContext(Player player, Ray3D<double> ray, BlockHit? hit)
    {
        Player = player;
        Ray = ray;
        Hit = hit;
    }

    /// <summary>Gets the server world in which the item is being used.</summary>
    public ServerWorld World => Player.Game.World;

    /// <summary>Gets the player using the item.</summary>
    public Player Player { get; }

    /// <summary>Gets the player's aiming ray for this use.</summary>
    public Ray3D<double> Ray { get; }

    /// <summary>Gets the selected block, or null when the player is using the item in air.</summary>
    public BlockHit? Hit { get; }
}