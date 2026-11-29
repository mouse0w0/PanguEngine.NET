using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;

namespace PanguEngine.Tests.Server;

public sealed class MultiplayerGameTests
{
    [Fact]
    public void SeparatePlayersMoveWithinOneWorldStepAndLeaveIndependently()
    {
        var game = new ServerGame();
        var (first, _) = CreatePlayer(game, "Alice");
        var (second, _) = CreatePlayer(game, "Bob");
        var before = game.CreateInitial(first.Entity.NetworkId).Player.Position;
        game.BeginTick();
        game.Apply(first, [new InputStatePacket(1, 0, -90, 0)]);
        game.Apply(second, [new InputStatePacket(-1, 0, -90, 0)]);
        var update = game.FinishTick();
        Assert.Equal(1L, update.Tick);
        Assert.Equal(before.Z - 0.4, update.Players.Single(p => p.NetworkId == first.Entity.NetworkId).Pose.Position.Z,
            8);
        Assert.Equal(before.Z + 0.4, update.Players.Single(p => p.NetworkId == second.Entity.NetworkId).Pose.Position.Z,
            8);
        game.RemovePlayerEntity(first.Entity);
        Assert.False(game.World.Entities.IsAlive(first.Entity.Handle));
        Assert.Equal(second.Entity.NetworkId, Assert.Single(game.FinishTick(false).Players).NetworkId);
        game.Destroy();
    }

    [Fact]
    public void ExtremeFiniteYawDoesNotPoisonMovementOrInteraction()
    {
        var game = new ServerGame();
        var (player, _) = CreatePlayer(game, "Alice");
        game.BeginTick();
        game.Apply(player,
        [
            new InputStatePacket(1, 0, 1e308, 0),
            new BlockInteractionPacket(BlockOperation.Break, 1e308, 0)
        ]);
        var position = Assert.Single(game.FinishTick().Players).Pose.Position;
        Assert.True(double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z));
        game.Destroy();
    }

    [Fact]
    public void PlayersShareOrderedEditsButKeepTheirOwnOperationResults()
    {
        var game = new ServerGame();
        var (first, firstConnection) = CreatePlayer(game, "Alice");
        var (second, secondConnection) = CreatePlayer(game, "Bob");
        var target = new BlockPos(8, 22, 22);
        game.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        game.BeginTick();
        game.Apply(first, [new BlockInteractionPacket(BlockOperation.Break, -90, 0)]);
        game.Apply(second, [new BlockInteractionPacket(BlockOperation.Break, -90, 0)]);
        Assert.Equal(InteractionStatus.Success,
            Assert.IsType<BlockInteractionResultPacket>(firstConnection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Equal(InteractionStatus.NoHit,
            Assert.IsType<BlockInteractionResultPacket>(secondConnection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.False(firstConnection.TryReceive(out _));
        Assert.False(secondConnection.TryReceive(out _));
        var update = game.FinishTick();
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        var third = game.SpawnPlayerEntity().NetworkId;
        var chunk = game.CaptureChunks().Single(c => c.Position == new ChunkPos(0, 1, 1));
        var index = 8 | (6 << Chunk.BitsX) | (6 << (Chunk.BitsX + Chunk.BitsZ));
        Assert.True(chunk.GetBlock(index).IsAir);
        Assert.Equal(3, game.CreateInitial(third).Players.Count);
        game.Destroy();
    }

    private static (Player Player, InMemoryConnection Connection) CreatePlayer(ServerGame game, string username)
    {
        var names = new PlayerNames();
        names.Reserve(username);
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, username, names);
        Assert.True(session.FinishInitialWorld());
        Assert.IsType<InitialWorldCompletePacket>(connection.WaitForPacket(TimeSpan.Zero));
        return (new Player(game, username, game.SpawnPlayerEntity(), session), connection);
    }
}