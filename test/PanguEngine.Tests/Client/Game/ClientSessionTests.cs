using PanguEngine.Client.Game;
using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Game;

public sealed class ClientSessionTests
{
    [Fact]
    public void QueuedUpdatesAndFeedbackAreAppliedBeforeDisconnectReason()
    {
        var connection = new InMemoryConnection();
        var id = 1u;
        var initial = new InitialWorldStatePacket(0, id, 0.05, [new(id, default)], 0);
        var game = ClientGameTests.CreateGame();
        connection.Publish(initial);
        connection.Publish(new InitialWorldCompletePacket());
        ClientGameTests.LoadInitialWorld(game, connection);
        var world = game.World;
        var session = ClientGameTests.CreateSession(game, connection, initial, 0);
        var first = new BlockPos(1, 1, 1);
        var second = new BlockPos(2, 1, 1);
        var notifications = 0;
        world.BlockChanged += _ =>
        {
            var expectedTick = notifications < 2 ? 1L : 2L;
            Assert.Equal(expectedTick, world.Tick);
            Assert.Equal(expectedTick == 2, world.GetBlock(first).IsAir);
            Assert.False(world.GetBlock(second).IsAir);
            notifications++;
        };
        var results = new List<InteractionResult>();
        session.OperationCompleted += result =>
        {
            Assert.Equal(results.Count, world.Tick);
            results.Add(result);
        };
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Place, InteractionStatus.Success, second)));
        connection.Publish(new WorldUpdatePacket(1, [new(id, default)],
            [new(first, BuiltinBlocks.Stone.DefaultState), new(second, BuiltinBlocks.Stone.DefaultState)]));
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Break, InteractionStatus.NoHit, default)));
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Break, InteractionStatus.Success, first)));
        connection.Publish(new WorldUpdatePacket(2, [new(id, default)],
            [new(first, BuiltinBlocks.Air.DefaultState)]));
        var reason = "This session has ended.";
        connection.Publish(new DisconnectPacket(reason));

        var error = Assert.Throws<ConnectionClosedException>(() => game.ReceivePending());

        Assert.Equal(reason, error.Message);
        Assert.Equal(3, notifications);
        Assert.Equal([second, first], results.Select(result => result.Position));
        world.Destroy();
    }

    [Fact]
    public void WorldUpdateResetsInterpolationClock()
    {
        var connection = new InMemoryConnection();
        var id = 1u;
        var initial = new InitialWorldStatePacket(0, id, 0.05, [new(id, default)], 0);
        var world = new ClientWorld();
        world.ApplyInitial(initial);
        var session = new ClientSession(connection, world, initial, 0);
        var position = new Vector3D<double>(1, 0, 0);
        var update = new WorldUpdatePacket(1, [new(id, new PlayerPose(position, 45, 10))], []);

        session.ApplyWorldUpdate(update, 10);

        Assert.Equal(position, world.Player.Position.Current);
        Assert.Equal(0, session.GetInterpolationAlpha(9));
        Assert.Equal(0.5, session.GetInterpolationAlpha(10.025), 8);
        Assert.Equal(1, session.GetInterpolationAlpha(11));
        world.Destroy();
    }
}