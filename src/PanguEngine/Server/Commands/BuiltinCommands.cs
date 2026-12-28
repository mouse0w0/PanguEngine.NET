using System.Globalization;
using PanguEngine.Chat;
using PanguEngine.Registries;
using PanguEngine.World.Entities;

namespace PanguEngine.Server.Commands;

/// <summary>
/// Provides commands registered by the engine.
/// </summary>
public static class BuiltinCommands
{
    /// <summary>Gets the command that teleports the executing player and optionally sets their viewing direction.</summary>
    public static Command Teleport { get; } = new(ExecuteTeleport);

    /// <summary>Gets the command that toggles simulation pause or reports the current server state.</summary>
    public static Command Pause { get; } = new(ExecutePause);

    internal static void Register(IWritableRegistry<Command> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "tp"), Teleport);
        registry.Register(ResourceKey.Create("pangu", "pause"), Pause);
    }

    private static void ExecuteTeleport(ICommandSender sender, string[] arguments)
    {
        if (sender is not Player player)
        {
            sender.SendMessage(BuiltinMessageCategories.Command, "This command can only be executed by a player.");
            return;
        }

        const string usage = "Usage: /tp <x> <y> <z> or /tp <x> <y> <z> <yaw> <pitch>";
        if (arguments.Length is not (3 or 5))
        {
            sender.SendMessage(BuiltinMessageCategories.Command, $"Expected 3 or 5 arguments. {usage}");
            return;
        }

        if (!TryParseCoordinate(arguments[0], out var x) ||
            !TryParseCoordinate(arguments[1], out var y) || !TryParseCoordinate(arguments[2], out var z))
        {
            sender.SendMessage(BuiltinMessageCategories.Command, $"Invalid world coordinates. {usage}");
            return;
        }

        if (arguments.Length == 3)
            player.Entity.Teleport(new(x, y, z));
        else
        {
            if (!TryParseNumber(arguments[3], out var yaw) || !double.IsFinite(yaw))
            {
                sender.SendMessage(BuiltinMessageCategories.Command, $"Yaw must be a finite number. {usage}");
                return;
            }

            if (!TryParseNumber(arguments[4], out var pitch) || !PlayerEntity.IsValidPitch(pitch))
            {
                sender.SendMessage(BuiltinMessageCategories.Command, $"Pitch must be between -89 and 89. {usage}");
                return;
            }

            player.Entity.Teleport(new(x, y, z), yaw, pitch);
        }

        player.Entity.MoveForward = 0;
        player.Entity.MoveRight = 0;

        sender.SendMessage(BuiltinMessageCategories.Command,
            string.Create(CultureInfo.InvariantCulture, $"Teleported to ({x}, {y}, {z})."));
    }

    private static bool TryParseCoordinate(string text, out double value) =>
        TryParseNumber(text, out value) && value >= int.MinValue && value < (double)int.MaxValue + 1;

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static void ExecutePause(ICommandSender sender, string[] arguments)
    {
        if (sender is not Player player || player.Game.Server is not { } server)
        {
            sender.SendMessage(BuiltinMessageCategories.Command, "This command requires a player on a running server.");
            return;
        }

        if (arguments.Length == 0)
        {
            var paused = server.ToggleCommandPause();
            var message = paused ? "Pause requested for the next round. Use /pause to resume."
                : server.IsPaused ? "Command pause cleared. The host still requests a pause for the next round."
                : "Resume requested for the next round.";
            sender.SendMessage(BuiltinMessageCategories.Command, message);
        }
        else if (arguments is ["status"])
        {
            var state = player.Game.IsRoundPaused ? "paused" : "running";
            var entity = player.Entity;
            sender.SendMessage(BuiltinMessageCategories.Command, string.Create(CultureInfo.InvariantCulture,
                $"Server: {state}, Tick: {player.Game.Tick}, Yaw: {entity.Yaw:F2}, Pitch: {entity.Pitch:F2}."));
        }
        else
            sender.SendMessage(BuiltinMessageCategories.Command, "Usage: /pause [status]");
    }
}