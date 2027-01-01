using System.Globalization;
using PanguEngine.Chat;
using PanguEngine.Network;
using PanguEngine.Registries;
using PanguEngine.Server.Game;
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

    /// <summary>Gets the command for listing, creating, and traveling between worlds.</summary>
    public static Command World { get; } = new(ExecuteWorld);

    /// <summary>Gets the command for querying or setting the current world's time of day.</summary>
    public static Command Time { get; } = new(ExecuteTime);

    internal static void Register(IWritableRegistry<Command> registry)
    {
        registry.Register(ResourceKey.Create("pangu", "tp"), Teleport);
        registry.Register(ResourceKey.Create("pangu", "pause"), Pause);
        registry.Register(ResourceKey.Create("pangu", "world"), World);
        registry.Register(ResourceKey.Create("pangu", "time"), Time);
    }

    private static void ExecuteTime(ICommandSender sender, string[] arguments)
    {
        var category = BuiltinMessageCategories.Command;
        if (sender is not Player player)
        {
            sender.SendMessage(category, "This command can only be executed by a player.");
            return;
        }

        if (arguments.Length == 0)
        {
            player.SendMessage(category,
                string.Create(CultureInfo.InvariantCulture, $"Time: {player.World.TimeOfDay:HH:mm}."));
            return;
        }

        if (arguments is ["set", var value])
        {
            var text = value switch
            {
                "sunrise" => "06:00",
                "noon" => "12:00",
                "sunset" => "18:00",
                "midnight" => "00:00",
                _ => value
            };
            if (TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                player.World.TimeOfDay = time;
                player.SendMessage(category, $"Time set to {text}.");
                return;
            }
        }

        player.SendMessage(category, "Usage: /time [set <HH:mm|sunrise|noon|sunset|midnight>]");
    }

    private static void ExecuteWorld(ICommandSender sender, string[] arguments)
    {
        var category = BuiltinMessageCategories.Command;
        if (sender is not Player player)
        {
            sender.SendMessage(category, "This command can only be executed by a player.");
            return;
        }

        var worlds = player.Game.WorldManager;
        switch (arguments)
        {
            case ["list"]:
                foreach (var world in worlds.Worlds.OrderBy(static world => world.Id))
                    player.SendMessage(category, $"World {world.Id}: {world.Key}");
                return;
            case ["list", ..]:
                player.SendMessage(category, "Usage: /world list");
                return;
            case ["create", ..] when arguments.Length != 2:
                player.SendMessage(category, "Usage: /world create <namespace:path>");
                return;
            case ["tp", ..] when arguments.Length is not (5 or 7):
                player.SendMessage(category, "Usage: /world tp <namespace:path> <x> <y> <z>");
                player.SendMessage(category, "Usage: /world tp <namespace:path> <x> <y> <z> <yaw> <pitch>");
                return;
            case ["create" or "tp", ..]:
                break;
            default:
                player.SendMessage(category, "Usage: /world <list|create|tp>.");
                return;
        }

        if (!ResourceKey.TryParse(arguments[1], out var key))
        {
            player.SendMessage(category, "Invalid world key.");
            return;
        }

        if (arguments[0] == "create")
        {
            if (worlds.TryGet(key, out _))
            {
                player.SendMessage(category, $"World key already exists: {key}.");
                return;
            }

            var created = worlds.Create(key);
            player.SendMessage(category, $"Created world {created.Key} with ID {created.Id}.");
            return;
        }

        if (!worlds.TryGet(key, out var target))
        {
            player.SendMessage(category, $"Unknown world: {key}.");
            return;
        }

        if (!TryParseCoordinate(arguments[2], out var x) || !TryParseCoordinate(arguments[3], out var y) ||
            !TryParseCoordinate(arguments[4], out var z))
        {
            player.SendMessage(category, "Invalid world coordinates.");
            return;
        }

        var yaw = player.Entity.Yaw;
        var pitch = player.Entity.Pitch;
        if (arguments.Length == 7)
        {
            if (!TryParseNumber(arguments[5], out yaw) || !double.IsFinite(yaw) ||
                !TryParseNumber(arguments[6], out pitch) || !PlayerEntity.IsValidPitch(pitch))
            {
                player.SendMessage(category, "Invalid world rotation.");
                return;
            }

            var look = PlayerLook.FromAngles(EntityPoseMath.NormalizeYaw(yaw), pitch);
            (yaw, pitch) = (look.Yaw, look.Pitch);
        }

        try
        {
            player.Game.RequestPlayerTransfer(player, target, new(x, y, z), yaw, pitch);
        }
        catch (PlayerTransferRejectedException error)
        {
            player.SendMessage(category, error.Message);
            return;
        }

        player.SendMessage(category, $"Teleporting to world {key}.");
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