using PanguEngine.Audio;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;

namespace PanguEngine.Tests.Server;

public sealed class BlockInteractionTests
{
    [Fact]
    public void MissingSelectionIsRejectedWithoutChanges()
    {
        var (game, player, connection) = CreateGame();

        var update = Update(game, player, [new BlockInteractionPacket(BlockOperation.Place, -90, 0)]);

        Assert.Equal(InteractionStatus.NoHit,
            Assert.IsType<BlockInteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(update.Changes);
        game.Destroy();
    }

    [Fact]
    public void PlacementUsesAdjacentFaceAndDoesNotReplaceOccupiedTarget()
    {
        var (game, player, connection) = CreateGame();
        var world = game.World;
        var hit = new BlockPos(8, 22, 22);
        var target = new BlockPos(8, 22, 23);
        world.SetBlock(hit, BuiltinBlocks.Grass.DefaultState);
        var request = new BlockInteractionPacket(BlockOperation.Place, -90, 0);

        var placed = Update(game, player, [request]);

        Assert.Same(BuiltinSoundEvents.BlockPlace,
            Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero)).Sound);
        Assert.True(Assert.IsType<BlockInteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result
            .IsSuccess);
        Assert.Equal(target, Assert.Single(placed.Changes).Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(target));
        var occupied = new UnselectableBlock().DefaultState;
        world.SetBlock(target, occupied);

        var refused = Update(game, player, [request]);

        Assert.Equal(InteractionStatus.Occupied,
            Assert.IsType<BlockInteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(refused.Changes);
        Assert.Same(occupied, world.GetBlock(target));
        game.Destroy();
    }

    private static (ServerGame Game, Player Player, InMemoryConnection Connection) CreateGame()
    {
        var game = new ServerGame();
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        session.EnableCustomPackets();
        return (game, game.PlayerManager.Add("Player", game.SpawnPlayerEntity(), session), connection);
    }

    private static WorldUpdatePacket Update(
        ServerGame game, Player player, IReadOnlyList<ServerboundPacket> packets)
    {
        game.BeginTick();
        game.Apply(player, packets);
        return game.FinishTick();
    }

    private sealed class UnselectableBlock : Block
    {
        public override IBlockShape GetSelectionShape(BlockState state, IReadOnlyBlockAccessor blockAccessor,
            BlockPos position) =>
            BlockShape.Empty;
    }
}
