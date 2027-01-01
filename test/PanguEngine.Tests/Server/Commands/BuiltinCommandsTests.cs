using PanguEngine.Chat;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Server.Commands;
using PanguEngine.Server.Game;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server.Commands;

public sealed class BuiltinCommandsTests
{
    [Fact]
    public void TimeCommandSetsTheCurrentWorldAndReportsItsClockToTheSender()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        var (_, other) = MultiplayerGameTests.CreatePlayer(game, "Bob");
        ServerChat.Handle(player, "/time set 23:59");
        Assert.Equal(new TimeOnly(23, 59), player.World.TimeOfDay);
        var change = new WorldTimePacket(new TimeOnly(23, 59), WorldTimeAction.Set);
        Assert.Equal(change, connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(change, other.WaitForPacket(TimeSpan.Zero));
        Assert.Equal("Time set to 23:59.", Reply(connection));
        for (var i = 0; i < 20; i++)
            game.AdvanceTick();
        ServerChat.Handle(player, "/pangu:time");
        Assert.Equal("Time: 00:00.", Reply(connection));

        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        game.RequestPlayerTransfer(player, moon, new(800, 22, 24), 0, 0);
        game.AdvanceTick();
        var entry = MultiplayerGameTests.PublishTransfer(player, connection);
        game.FinishPublication();
        ServerChat.Handle(player, "/time set sunset");
        Assert.Equal(new TimeOnly(18, 0), moon.TimeOfDay);
        Assert.Equal(new WorldTimePacket(moon.TimeOfDay, WorldTimeAction.Set), connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal("Time set to 18:00.", Reply(connection));
        ServerChat.Handle(player, "/time");
        Assert.Equal("Time: 18:00.", Reply(connection));
        Assert.Equal(new TimeOnly(0, 0, 3), game.WorldManager.DefaultWorld.TimeOfDay);
        Assert.False(other.TryReceive(out _));
        entry.World.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData("/time set 8:30")]
    [InlineData("/time set 24:00")]
    [InlineData("/time set 12:60")]
    [InlineData("/time set noon extra")]
    public void InvalidTimeCommandsLeaveTheClockAlone(string command)
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        ServerChat.Handle(player, command);
        Assert.Contains("/time", Reply(connection));
        Assert.Equal(new TimeOnly(8, 0), player.World.TimeOfDay);
        game.Destroy();
    }

    [Fact]
    public void WorldCreationAndListingReportStableIdsInSeparatePrivateMessages()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        var (_, other) = MultiplayerGameTests.CreatePlayer(game, "Bob");
        ServerChat.Handle(player, "/world create example:z");
        Assert.Equal("Created world example:z with ID 1.", Reply(connection));
        ServerChat.Handle(player, "/world create example:z");
        Assert.Equal("World key already exists: example:z.", Reply(connection));
        ServerChat.Handle(player, "/world create example:a");
        Assert.Equal("Created world example:a with ID 2.", Reply(connection));
        ServerChat.Handle(player, "/world list");
        Assert.Equal("World 0: pangu:overworld", Reply(connection));
        Assert.Equal("World 1: example:z", Reply(connection));
        Assert.Equal("World 2: example:a", Reply(connection));
        Assert.False(connection.TryReceive(out _));
        Assert.False(other.TryReceive(out _));
        game.BeginTick(paused: true);
        Assert.IsType<WorldTimePacket>(connection.WaitForPacket(TimeSpan.Zero));
        ServerChat.Handle(player, "/world list");
        ServerChat.Handle(player, "/world create example:b");
        ServerChat.Handle(player, "/world tp example:a 0 1 2");
        Assert.False(connection.TryReceive(out _));
        Assert.False(game.WorldManager.TryGet(ResourceKey.Parse("example:b"), out _));
        Assert.Null(player.PendingTransfer);
        game.Destroy();
    }

    [Theory]
    [InlineData("/world", "Usage: /world <list|create|tp>.")]
    [InlineData("/world unknown", "Usage: /world <list|create|tp>.")]
    [InlineData("/world list extra", "Usage: /world list")]
    [InlineData("/world create", "Usage: /world create <namespace:path>")]
    [InlineData("/world create example:moon extra", "Usage: /world create <namespace:path>")]
    [InlineData("/world create moon", "Invalid world key.")]
    [InlineData("/world tp moon 1 2 3", "Invalid world key.")]
    [InlineData("/world tp example:missing 1 2 3", "Unknown world: example:missing.")]
    [InlineData("/world tp pangu:overworld 1 2 3", "You are already in world pangu:overworld.")]
    [InlineData("/world tp example:moon -2147483649 2 3", "Invalid world coordinates.")]
    [InlineData("/world tp example:moon 1 2147483648 3", "Invalid world coordinates.")]
    [InlineData("/world tp example:moon 1 2 NaN", "Invalid world coordinates.")]
    [InlineData("/world tp example:moon 1 2 3 Infinity 0", "Invalid world rotation.")]
    [InlineData("/world tp example:moon 1 2 3 90 -89.000000001", "Invalid world rotation.")]
    [InlineData("/world tp example:moon 1 2 3 90 NaN", "Invalid world rotation.")]
    public void InvalidWorldCommandsLeavePlayerAndWorldsAlone(string command, string expected)
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        ServerChat.Handle(player, command);
        Assert.Equal(expected, Reply(connection));
        Assert.False(connection.TryReceive(out _));
        Assert.Equal(2, game.WorldManager.Worlds.Count);
        Assert.Same(game.WorldManager.DefaultWorld, player.World);
        Assert.Null(player.PendingTransfer);
        game.Destroy();
    }

    [Theory]
    [InlineData("/world tp")]
    [InlineData("/world tp example:moon 1 2")]
    [InlineData("/world tp example:moon 1 2 3 4")]
    [InlineData("/world tp example:moon 1 2 3 4 5 6")]
    public void TeleportUsageListsBothCompleteForms(string command)
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        ServerChat.Handle(player, command);
        Assert.Equal("Usage: /world tp <namespace:path> <x> <y> <z>", Reply(connection));
        Assert.Equal("Usage: /world tp <namespace:path> <x> <y> <z> <yaw> <pitch>", Reply(connection));
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorldTeleportCapturesTheRequestedPoseUntilCommit(bool explicitLook)
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var entity = player.Entity;
        entity.Rotation = new(1, 2, 3, 4);
        var rotation = entity.Rotation;
        entity.Yaw = 37.123456789;
        entity.Pitch = -15.123456789;
        var expected = (entity.Yaw, entity.Pitch);
        if (explicitLook)
        {
            var look = PlayerLook.FromAngles(-80, -20.1);
            expected = (look.Yaw, look.Pitch);
        }

        var command = "/world tp example:moon 12.5 28 31" + (explicitLook ? " 1e10 -20.1" : "");
        game.BeginTick();
        ServerChat.Handle(player, command);
        Assert.Equal("Teleporting to world example:moon.", Reply(connection));
        Assert.Same(game.WorldManager.DefaultWorld, player.World);
        Assert.False(player.IsAwaitingTeleport);
        entity.Yaw = 0;
        entity.Pitch = 0;
        ServerChat.Handle(player, "/world tp example:moon 0 0 0 0 0");
        Assert.Equal("You already have a pending world transfer.", Reply(connection));
        game.AdvanceTick();
        Assert.Same(moon, player.World);
        Assert.Equal(new Vector3D<double>(12.5, 28, 31), entity.Position);
        Assert.Equal(expected, (entity.Yaw, entity.Pitch));
        Assert.Equal(rotation, entity.Rotation);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void WorldKeyLimitAllowsCompleteListEntriesAndRejectsOversizedKeysWithoutConsumingIds()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        var key = ResourceKey.Create("example", new string('a', 2030 - "example:".Length));
        var oversized = ResourceKey.Create(key.Namespace, key.Path + "a");

        Assert.Throws<ArgumentException>(() => game.WorldManager.Create(oversized));
        Assert.False(game.WorldManager.TryGet(oversized, out _));
        Assert.Equal(1, game.WorldManager.Create(key).Id);
        ServerChat.Handle(player, "/world list");
        Assert.Equal("World 0: pangu:overworld", Reply(connection));
        Assert.Equal($"World 1: {key}", Reply(connection));
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void WorldAndTimeCommandsRequireAPlayer()
    {
        var sender = new Sender();
        BuiltinCommands.World.Execute(sender, ["list"]);
        BuiltinCommands.World.Execute(sender, ["create", "example:moon"]);
        BuiltinCommands.World.Execute(sender, ["tp", "example:moon", "0", "0", "0"]);
        BuiltinCommands.Time.Execute(sender, ["set", "noon"]);
        Assert.Equal(4, sender.Messages.Count);
        Assert.All(sender.Messages, message => Assert.Equal("This command can only be executed by a player.", message));
    }

    private static string Reply(InMemoryConnection connection)
    {
        var message = Assert.IsType<ChatMessagePacket>(connection.WaitForPacket(TimeSpan.Zero)).Message;
        Assert.Same(BuiltinMessageCategories.Command, message.Category);
        return message.Text;
    }

    private sealed class Sender : ICommandSender
    {
        internal List<string> Messages { get; } = [];

        public void SendMessage(MessageCategory category, string text)
        {
            Assert.Same(BuiltinMessageCategories.Command, category);
            Messages.Add(text);
        }
    }
}