using PanguEngine.Chat;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Server.Commands;

namespace PanguEngine.Server.Game;

internal static class ServerChat
{
    internal static void Handle(Player player, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        var paused = player.Game.IsRoundPaused;
        var isCommand = text[0] == '/';
        if (!ChatMessage.IsValidText(text, ChatMessage.MaxInputBytes))
        {
            if (!paused)
                Reply(player, isCommand ? BuiltinMessageCategories.Command : BuiltinMessageCategories.System,
                    "Invalid message text.");
            return;
        }

        if (isCommand)
            ExecuteCommand(player, text[1..], paused);
        else if (!paused)
            Broadcast(player.Game,
                new ChatMessagePacket(new(BuiltinMessageCategories.Public, $"{player.Username}: {text}")));
    }

    private static void ExecuteCommand(Player player, string command, bool paused)
    {
        var arguments = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = arguments.FirstOrDefault();
        if (name is not null && !name.Contains(':'))
            name = $"pangu:{name}";

        if (!ResourceKey.TryParse(name, out var key) || !BuiltinRegistries.Command.TryGet(key, out var registeredCommand))
        {
            if (!paused)
                Reply(player, BuiltinMessageCategories.Command, "Unknown command.");
            return;
        }

        if (!paused || registeredCommand == BuiltinCommands.Pause)
            registeredCommand.Execute(player, arguments[1..]);
    }

    private static void Reply(Player player, MessageCategory category, string text) =>
        player.SendMessage(category, text);

    private static void Broadcast(ServerGame game, ClientboundPacket packet)
    {
        foreach (var player in game.PlayerManager.OnlinePlayers)
            player.TrySendPacket(packet);
    }
}
