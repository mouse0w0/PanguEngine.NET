using PanguEngine.Audio;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;

namespace PanguEngine.Tests.Server;

public sealed class ServerGameTests
{
    [Fact]
    public void DirectWorldEditsAreIncludedInTheCurrentTickOnly()
    {
        var game = new ServerGame();
        var position = new BlockPos(8, 22, 22);
        Assert.Empty(game.FinishTick(advance: false).Changes);

        game.BeginTick();
        game.World.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(position, BuiltinBlocks.Air.DefaultState);

        var changes = game.FinishTick(advance: false).Changes;
        Assert.Equal(2, changes.Count);
        Assert.Equal(position, changes[0].Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, changes[0].State);
        Assert.Equal(position, changes[1].Position);
        Assert.Same(BuiltinBlocks.Air.DefaultState, changes[1].State);

        game.World.SetBlock(position, BuiltinBlocks.Dirt.DefaultState);
        var laterChanges = game.FinishTick(advance: false).Changes;
        Assert.Equal(3, laterChanges.Count);
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, laterChanges[2].State);
        Assert.Equal(2, changes.Count);

        game.BeginTick();
        Assert.Empty(game.FinishTick(advance: false).Changes);
        Assert.Equal(2, changes.Count);
        Assert.Equal(3, laterChanges.Count);
        game.Destroy();
    }

    [Fact]
    public void LatestInputAdvancesMovementOnlyOnce()
    {
        var (game, player, initial, connection) = CreateGame();
        var input = new InputStatePacket(1, 0, -90, 0);

        var update = Update(game, player, [input, input with { Forward = -1 }]);

        Assert.Equal(initial.Tick + 1, update.Tick);
        Assert.Equal(0.4, update.Players[0].Pose.Position.Z - initial.Player.Position.Z, 8);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void RepeatedClicksUseCapturedDirectionAndSeePriorEdits()
    {
        var (game, player, _, connection) = CreateGame();
        var world = game.World;
        var first = new BlockPos(8, 22, 22);
        var second = new BlockPos(8, 22, 21);
        world.SetBlock(first, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(second, BuiltinBlocks.Stone.DefaultState);
        var click = new InteractionPacket(InteractionAction.Attack, -90, 0);

        var update = Update(game, player, [
            click,
            click,
            new InputStatePacket(0, 0, 0, 0)
        ]);

        var results = new[]
        {
            ReadResult(connection, BuiltinSoundEvents.BlockBreak),
            ReadResult(connection, BuiltinSoundEvents.BlockBreak)
        };
        Assert.Equal([first, second], results.Select(result => result.Result.Position));
        Assert.All(results, result => Assert.True(result.Result.IsSuccess));
        Assert.False(connection.TryReceive(out _));
        Assert.Equal([first, second], update.Changes.Select(change => change.Position));
        Assert.True(world.GetBlock(first).IsAir);
        Assert.True(world.GetBlock(second).IsAir);
        game.Destroy();
    }

    [Fact]
    public void MixedInteractionsPreserveOrderAndIntermediateChanges()
    {
        var (game, player, _, connection) = CreateGame();
        var world = game.World;
        world.SetBlock(new BlockPos(8, 22, 22), BuiltinBlocks.Stone.DefaultState);

        var update = Update(game, player, [
            new InteractionPacket(InteractionAction.Use, -90, 0),
            new InteractionPacket(InteractionAction.Attack, -90, 0)
        ]);

        var placeSound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var placed = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var breakSound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var broken = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(InteractionAction.Use, placed.Action);
        Assert.Equal(InteractionAction.Attack, broken.Action);
        Assert.True(placed.Result.IsSuccess);
        Assert.True(broken.Result.IsSuccess);
        Assert.Same(BuiltinSoundEvents.BlockPlace, placeSound.Sound);
        Assert.Same(BuiltinSoundEvents.BlockBreak, breakSound.Sound);
        Assert.Equal(placeSound.Position, breakSound.Position);
        Assert.False(connection.TryReceive(out _));
        Assert.Equal(2, update.Changes.Count);
        Assert.Equal(update.Changes[0].Position, update.Changes[1].Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, update.Changes[0].State);
        Assert.True(update.Changes[1].State.IsAir);
        game.Destroy();
    }

    [Fact]
    public void InteractionUsesPositionBeforeThisRoundsMovement()
    {
        var (game, player, _, connection) = CreateGame();
        var world = game.World;
        var target = new BlockPos(8, 22, 18);
        world.SetBlock(target, BuiltinBlocks.Stone.DefaultState);

        var update = Update(game, player, [
            new InputStatePacket(-1, 0, -90, 0),
            new InteractionPacket(InteractionAction.Attack, -90, 0)
        ]);

        Assert.True(ReadResult(connection, BuiltinSoundEvents.BlockBreak).Result.IsSuccess);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        Assert.Equal(24.4, update.Players[0].Pose.Position.Z, 8);
        game.Destroy();
    }

    [Fact]
    public void InitialSnapshotMatchesCurrentWorldWhenPlayerJoinsLater()
    {
        var game = new ServerGame();
        Assert.Equal(0, game.World.Entities.Count);
        game.BeginTick();
        Assert.Empty(game.FinishTick().Players);
        var playerNetworkId = game.SpawnPlayerEntity().NetworkId;
        var initial = game.CreateInitial(playerNetworkId);

        Assert.Equal(1L, initial.Tick);
        Assert.Equal(game.FinishTick(advance: false).Players[0].Pose, initial.Player);
        game.Destroy();
    }

    private static (ServerGame Game, Player Player, InitialWorldStatePacket Initial, InMemoryConnection Connection)
        CreateGame()
    {
        var game = new ServerGame();
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        session.EnableCustomPackets();
        var player = game.PlayerManager.Add("Player", game.SpawnPlayerEntity(), session);
        return (game, player, game.CreateInitial(player.Entity.NetworkId), connection);
    }

    private static WorldUpdatePacket Update(ServerGame game, Player player, IReadOnlyList<ServerboundPacket> packets)
    {
        game.BeginTick();
        game.Apply(player, packets);
        return game.FinishTick();
    }

    private static InteractionResultPacket ReadResult(InMemoryConnection connection, SoundEvent sound)
    {
        Assert.Same(sound, Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero)).Sound);
        return Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
    }
}