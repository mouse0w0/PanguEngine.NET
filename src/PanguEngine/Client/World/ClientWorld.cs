using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Entities.Components;
using Silk.NET.Maths;

namespace PanguEngine.Client.World;

/// <summary>
/// Stores an independent display copy of the authoritative world.
/// </summary>
public sealed class ClientWorld : IReadOnlyBlockAccessor
{
    private readonly Dictionary<uint, PlayerEntity> _players = [];

    /// <summary>The chunks that store this world's block state.</summary>
    public ChunkManager Chunks { get; } = new();

    /// <summary>The latest authoritative simulation tick applied to this display copy.</summary>
    public long Tick { get; private set; }

    /// <summary>The controlled player entity in the client world.</summary>
    public PlayerEntity Player { get; private set; } = null!;

    internal IReadOnlyDictionary<uint, PlayerEntity> Players => _players;
    internal EntityManager Entities { get; } = new();
    internal uint PlayerNetworkId { get; private set; }

    internal Vector3D<float> SkyLightColor { get; set; } = new(1, 1, 1);
    internal float SkyLightIntensity { get; set; } = 1;

    /// <summary>Raised after a block state is stored.</summary>
    internal event Action<BlockPos>? BlockChanged;

    /// <summary>Raised after a chunk snapshot has been applied to this world.</summary>
    internal event Action<ChunkPos>? ChunkChanged;

    /// <summary>Raised after a chunk has been removed from this world.</summary>
    internal event Action<ChunkPos>? ChunkRemoved;

    /// <summary>
    /// Gets a block state by world block position.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <returns>The stored block state, or air when no chunk exists.</returns>
    public BlockState GetBlock(BlockPos position)
    {
        return Chunks.GetBlock(position);
    }

    /// <summary>
    /// Sets a block state by world block position.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <param name="state">The block state to store.</param>
    internal void SetBlock(BlockPos position, BlockState state)
    {
        Chunks.SetBlock(position, state);
        BlockChanged?.Invoke(position);
    }

    /// <summary>
    /// Gets whether the block at the specified position is air.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <returns>Whether the block state at the position is air.</returns>
    public bool IsAir(BlockPos position)
    {
        return GetBlock(position).IsAir;
    }

    /// <summary>
    /// Destroys client entities and releases the display world's change subscriptions.
    /// </summary>
    public void Destroy()
    {
        Entities.Destroy();
        BlockChanged = null;
        ChunkChanged = null;
        ChunkRemoved = null;
    }

    internal void ApplyInitial(InitialWorldStatePacket initial)
    {
        Tick = initial.Tick;
        PlayerNetworkId = initial.PlayerNetworkId;
        ApplyPlayers(initial.Players);
        Player = _players[PlayerNetworkId];
    }

    internal void ApplyChunk(ChunkDataPacket snapshot)
    {
        Chunks.ApplyChunk(snapshot.Position, snapshot.Blocks);
        ChunkChanged?.Invoke(snapshot.Position);
    }

    internal void ApplyChunkUnload(ChunkUnloadPacket packet)
    {
        foreach (var position in packet.Positions)
        {
            if (Chunks.RemoveChunk(position))
                ChunkRemoved?.Invoke(position);
        }
    }

    internal void Apply(WorldUpdatePacket update)
    {
        Tick = update.Tick;
        ApplyPlayers(update.Players);
        foreach (var change in update.Changes)
            Chunks.SetBlock(change.Position, change.State);
        foreach (var change in update.Changes)
            BlockChanged?.Invoke(change.Position);
    }

    internal void ApplyTeleport(EntityTeleportPacket packet)
    {
        if (_players.TryGetValue(packet.NetworkId, out var player))
            player.SnapPosition(packet.Position);
    }

    private void ApplyPlayers(IReadOnlyList<PlayerState> players)
    {
        var present = new HashSet<uint>();
        foreach (var state in players)
        {
            present.Add(state.NetworkId);
            var pose = state.Pose;
            if (_players.TryGetValue(state.NetworkId, out var player))
            {
                Entities.SetComponent(player.Handle, BuiltinEntityComponents.Position,
                    new PositionComponent(player.Position.Current, pose.Position));
                player.SetRotation(new RotationComponent(pose.Yaw, pose.Pitch));
            }
            else
            {
                player = Entities.Spawn(BuiltinEntityTypes.Player, new EntitySpawnBuilder()
                    .Add(BuiltinEntityComponents.Position, new PositionComponent(pose.Position, pose.Position))
                    .Add(BuiltinEntityComponents.Rotation, new RotationComponent(pose.Yaw, pose.Pitch))
                    .Add(BuiltinEntityComponents.MoveIntent, default), state.NetworkId);
                _players.Add(state.NetworkId, player);
            }

            player.HeldItem = BuiltinIdTables.Item.Get(state.HeldItemId);
        }

        foreach (var id in _players.Keys.Where(id => !present.Contains(id)).ToArray())
        {
            Entities.Destroy(_players[id].Handle);
            _players.Remove(id);
        }
    }
}
