using PanguEngine.Audio;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Server.World;
using PanguEngine.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server;

public sealed class BlockInteractionTests
{
    [Fact]
    public void TransferBatchEditsTheSourceAndOnlyConfirmedInputCanPlaceInTheTarget()
    {
        var (game, player, connection) = CreateGame();
        var source = player.World;
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var hit = new BlockPos(8, 22, 22);
        var placed = new BlockPos(8, 22, 23);
        source.SetBlock(hit, BuiltinBlocks.Stone.DefaultState);
        moon.SetBlock(hit, BuiltinBlocks.Dirt.DefaultState);
        var attack = new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0),
            InteractionAction.Attack);
        Assert.True(connection.TrySend(new ChatInputPacket("/world tp example:moon 8 22 24")));
        Assert.True(connection.TrySend(attack));
        Assert.True(player.Session.TryReceiveBatch(out var requests));
        game.BeginTick();
        game.Apply(player, requests);
        Assert.Same(source, player.World);
        Assert.True(source.GetBlock(hit).IsAir);
        Assert.IsType<ChatMessagePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.True(Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.IsSuccess);
        game.AdvanceTick();
        var (entry, world, _) = MultiplayerGameTests.PublishTransfer(player, connection);
        game.FinishPublication();
        Assert.Same(moon, player.World);
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, world.GetBlock(hit));
        Assert.True(connection.TrySend(attack));
        Assert.True(connection.TrySend(new TeleportConfirmPacket(entry.TeleportId)));
        Assert.True(connection.TrySend(new PlayerInputPacket(Action: InteractionAction.Pick)));
        Assert.True(connection.TrySend(new PlayerInputPacket(Action: InteractionAction.Use)));
        Assert.True(player.Session.TryReceiveBatch(out var confirmed));
        var changes = Update(game, player, confirmed);
        Assert.Equal(InteractionAction.Pick,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Action);
        Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(InteractionAction.Use,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Action);
        Assert.False(connection.TryReceive(out _));
        Assert.Equal(placed, Assert.Single(changes).Position);
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, moon.GetBlock(placed));
        Assert.True(source.GetBlock(placed).IsAir);
        Assert.Equal(0, player.Entity.MoveForward);
        world.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseDispatchesToHeldItemWithOrWithoutABlockHit(bool hit)
    {
        var (game, player, connection) = CreateGame();
        var position = new BlockPos(8, 22, 22);
        if (hit)
            player.World.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        var item = new RecordingItem();
        player.Entity.HeldItem = item;

        var result = game.ApplyInteraction(player, InteractionAction.Use);
        Assert.True(item.Called);
        Assert.Same(player, item.Player);
        Assert.Same(player.World, item.World);
        Assert.Equal(hit, item.Hit.HasValue);
        if (hit)
            Assert.Equal(position, item.Hit!.Value.BlockPosition);
        Assert.True(result.IsSuccess);
        Assert.Equal(hit ? position : (BlockPos?)null, result.Position);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void ItemWorldChangesAreIncludedInTheAuthoritativeUpdate()
    {
        var (game, player, _) = CreateGame();
        var position = new BlockPos(8, 22, 21);
        player.Entity.HeldItem = new RecordingItem(position);

        game.BeginTick();
        var result = game.ApplyInteraction(player, InteractionAction.Use);
        player.Entity.HeldItem = BuiltinItems.Stone;
        game.AdvanceTick();
        var update = game.CreateUpdate(player);

        Assert.True(result.IsSuccess);
        Assert.NotNull(update);
        Assert.Equal(position, Assert.Single(update.Changes).Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, player.World.GetBlock(position));
        game.Destroy();
    }

    [Fact]
    public void ItemCanRequestRegisteredSoundsWithoutChangingBlocks()
    {
        var (game, player, connection) = CreateGame();
        player.Entity.HeldItem = new RecordingItem(playSounds: true);

        var result = game.ApplyInteraction(player, InteractionAction.Use);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Position);
        var first = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var second = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Same(TestRegistryBootstrap.ItemUseSound, first.Sound);
        Assert.Equal(new Vector3D<double>(8.25, 22.5, 23.75), first.Position);
        Assert.Same(BuiltinSoundEvents.BlockBreak, second.Sound);
        Assert.Equal(new Vector3D<double>(9, 23, 24), second.Position);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void WorldCanPlayASoundOutsideAnInteraction()
    {
        var (game, _, connection) = CreateGame();
        var position = new Vector3D<double>(8, 22, 23);

        game.WorldManager.DefaultWorld.PlaySoundAt(TestRegistryBootstrap.ItemUseSound, position);

        var sound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Same(TestRegistryBootstrap.ItemUseSound, sound.Sound);
        Assert.Equal(position, sound.Position);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void DefaultItemHasNoEffectAndDoesNotPlaceAReplacementBlock()
    {
        var (game, player, connection) = CreateGame();
        player.World.SetBlock(new(8, 22, 22), BuiltinBlocks.Stone.DefaultState);
        player.Entity.HeldItem = TestRegistryBootstrap.NonPlaceableItem;

        var changes = Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Use)]);

        Assert.Equal(InteractionStatus.NoEffect,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(changes);
        Assert.True(player.World.GetBlock(new(8, 22, 23)).IsAir);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void PickingChangesHeldItemAndSubsequentPlacement()
    {
        var (game, player, connection) = CreateGame();
        var hit = new BlockPos(8, 22, 22);
        var target = new BlockPos(8, 22, 23);
        player.World.SetBlock(hit, BuiltinBlocks.Dirt.DefaultState);
        Assert.Same(BuiltinItems.Stone, player.Entity.HeldItem);

        var picked = Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Pick)]);

        Assert.True(Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.IsSuccess);
        Assert.Empty(picked);
        Assert.Same(BuiltinItems.Dirt, player.Entity.HeldItem);
        Assert.False(connection.TryReceive(out _));

        Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Use)]);

        Assert.Same(BuiltinSoundEvents.BlockPlace,
            Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero)).Sound);
        Assert.True(Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.IsSuccess);
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, player.World.GetBlock(target));
        game.Destroy();
    }

    [Fact]
    public void PickingStatefulBlockPlacesItsDefaultState()
    {
        var (game, player, connection) = CreateGame();
        var block = TestRegistryBootstrap.StatefulBlock;
        player.World.SetBlock(new(8, 22, 22), block.StateDefinition.States[^1]);

        Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Pick)]);
        connection.WaitForPacket(TimeSpan.Zero);
        Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Use)]);

        Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.True(Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.IsSuccess);
        Assert.Same(block.DefaultState, player.World.GetBlock(new(8, 22, 23)));
        game.Destroy();
    }

    [Fact]
    public void MissingPickAndBlockWithoutItemKeepHeldItem()
    {
        var (game, player, connection) = CreateGame();
        var missing = Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Pick)]);
        Assert.Equal(InteractionStatus.NoHit,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(missing);
        player.World.SetBlock(new(8, 22, 22), TestRegistryBootstrap.PaletteBlock.DefaultState);

        var unmapped = Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Pick)]);

        Assert.Equal(InteractionStatus.NoItem,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(unmapped);
        Assert.Same(BuiltinItems.Stone, player.Entity.HeldItem);
        game.Destroy();
    }

    [Fact]
    public void MissingSelectionIsRejectedWithoutChanges()
    {
        var (game, player, connection) = CreateGame();

        var changes = Update(game, player, [new PlayerInputPacket(Action: InteractionAction.Use)]);

        var result = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result;
        Assert.Equal(InteractionStatus.NoHit, result.Status);
        Assert.Null(result.Position);
        Assert.Empty(changes);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void PlacementUsesAdjacentFaceAndDoesNotReplaceOccupiedTarget()
    {
        var (game, player, connection) = CreateGame();
        var world = player.World;
        var hit = new BlockPos(8, 22, 22);
        var target = new BlockPos(8, 22, 23);
        world.SetBlock(hit, BuiltinBlocks.Grass.DefaultState);
        var request = new PlayerInputPacket(Action: InteractionAction.Use);

        var placed = Update(game, player, [request]);

        var sound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var result = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result;
        Assert.True(result.IsSuccess);
        Assert.Same(BuiltinSoundEvents.BlockPlace, sound.Sound);
        Assert.Equal(new Vector3D<double>(8.5, 22.5, 23.5), sound.Position);
        Assert.Equal(target, Assert.Single(placed).Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(target));
        var occupied = new UnselectableBlock().DefaultState;
        world.SetBlock(target, occupied);

        var refused = Update(game, player, [request]);

        Assert.Equal(InteractionStatus.Occupied,
            Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Empty(refused);
        Assert.Same(occupied, world.GetBlock(target));
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    private static (ServerGame Game, Player Player, InMemoryConnection Connection) CreateGame()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Player");
        player.Entity.Pitch = 0;
        return (game, player, connection);
    }

    private static IReadOnlyList<WorldUpdatePacket.BlockChange> Update(
        ServerGame game, Player player, IReadOnlyList<ServerboundPacket> packets)
    {
        game.BeginTick();
        game.Apply(player, packets);
        game.AdvanceTick();
        return game.CreateUpdate(player)?.Changes ?? [];
    }

    private sealed class RecordingItem(BlockPos? target = null, bool playSounds = false) : Item
    {
        internal bool Called { get; private set; }
        internal Player? Player { get; private set; }
        internal ServerWorld? World { get; private set; }
        internal BlockHit? Hit { get; private set; }

        public override InteractionResult Use(ItemUseContext context)
        {
            Called = true;
            Player = context.Player;
            World = context.World;
            Hit = context.Hit;
            if (target is { } position)
                context.World.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
            if (playSounds)
            {
                context.World.PlaySoundAt(TestRegistryBootstrap.ItemUseSound, new(8.25, 22.5, 23.75));
                context.World.PlaySoundAt(BuiltinSoundEvents.BlockBreak, new(9, 23, 24));
            }

            return new(InteractionStatus.Success, target ?? context.Hit?.BlockPosition);
        }
    }

    private sealed class UnselectableBlock : Block
    {
        public override IBlockShape GetSelectionShape(BlockState state, IReadOnlyBlockAccessor blockAccessor,
            BlockPos position) =>
            BlockShape.Empty;
    }
}