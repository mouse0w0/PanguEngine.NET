using PanguEngine.Chat;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;

namespace PanguEngine.Server.Game;

internal static class ServerChat
{
    internal static void Handle(Player player, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        var isCommand = text[0] == '/';
        if (!ChatMessage.IsValidText(text, ChatMessage.MaxInputBytes))
        {
            Reply(player, isCommand ? BuiltinMessageCategories.Command : BuiltinMessageCategories.System,
                "Invalid message text.");
            return;
        }

        if (isCommand)
            ExecuteCommand(player, text[1..]);
        else
            Broadcast(player.Game,
                new ChatMessagePacket(new(BuiltinMessageCategories.Public, $"{player.Username}: {text}")));
    }

    private static void ExecuteCommand(Player player, string command)
    {
        var arguments = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = arguments.FirstOrDefault();
        if (name is not null && !name.Contains(':'))
            name = $"pangu:{name}";

        if (!ResourceKey.TryParse(name, out var key) || !BuiltinRegistries.Command.TryGet(key, out var registeredCommand))
        {
            Reply(player, BuiltinMessageCategories.Command, "Unknown command.");
            return;
        }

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
