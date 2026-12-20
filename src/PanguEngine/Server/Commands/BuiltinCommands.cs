using System.Globalization;
using PanguEngine.Chat;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using Silk.NET.Maths;

namespace PanguEngine.Server.Commands;

/// <summary>
/// Provides commands registered by the engine.
/// </summary>
public static class BuiltinCommands
{
    /// <summary>Gets the built-in command that teleports its executing player.</summary>
    public static Command Teleport { get; } = new(ExecuteTeleport);

    internal static void Register(IWritableRegistry<Command> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "tp"), Teleport);
    }

    private static void ExecuteTeleport(ICommandSender sender, string[] arguments)
    {
        if (sender is not Player player)
        {
            sender.SendMessage(BuiltinMessageCategories.Command, "This command can only be executed by a player.");
            return;
        }

        const string usage = "Usage: /tp <x> <y> <z>";
        if (arguments.Length != 3)
        {
            sender.SendMessage(BuiltinMessageCategories.Command, $"Expected exactly 3 coordinates. {usage}");
            return;
        }

        if (!TryParseCoordinate(arguments[0], out var x) ||
            !TryParseCoordinate(arguments[1], out var y) || !TryParseCoordinate(arguments[2], out var z))
        {
            sender.SendMessage(BuiltinMessageCategories.Command, $"Invalid world coordinates. {usage}");
            return;
        }

        var target = new Vector3D<double>(x, y, z);
        player.Entity.SnapPosition(target);
        player.Entity.SetMoveIntent(default);

        var packet = new EntityTeleportPacket(player.Entity.NetworkId, target);
        foreach (var recipient in player.Game.PlayerManager.OnlinePlayers)
            recipient.TrySendPacket(packet);

        sender.SendMessage(BuiltinMessageCategories.Command,
            string.Create(CultureInfo.InvariantCulture, $"Teleported to ({x}, {y}, {z})."));
    }

    private static bool TryParseCoordinate(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        value >= int.MinValue && value < (double)int.MaxValue + 1;
}
