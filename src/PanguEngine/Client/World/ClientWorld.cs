using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Client.World;

/// <summary>
/// Stores an independent display copy of the authoritative world.
/// </summary>
public sealed class ClientWorld : PanguEngine.World.World
{
    private int _previousPlayerCount;

    /// <summary>The latest authoritative simulation tick applied to this display copy.</summary>
    public long Tick { get; private set; }

    /// <summary>The controlled player entity in the client world.</summary>
    public PlayerEntity Player { get; private set; } = null!;

    internal uint PlayerNetworkId => Player.NetworkId;

    internal Vector3D<float> SkyLightColor { get; set; } = new(0.33f, 0.33f, 0.33f);
    internal float SkyLightIntensity { get; set; } = 1;

    /// <summary>Raised after a block state is stored.</summary>
    internal event Action<BlockPos>? BlockChanged;

    /// <summary>Raised after a chunk snapshot has been applied to this world.</summary>
    internal event Action<ChunkPos>? ChunkChanged;

    /// <summary>Raised after a chunk has been removed from this world.</summary>
    internal event Action<ChunkPos>? ChunkRemoved;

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
        foreach (var playerState in initial.Players)
        {
            var player = SpawnPlayer(playerState);
            if (playerState.NetworkId == initial.PlayerNetworkId)
                Player = player;
        }

        _previousPlayerCount = initial.Players.Count;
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
        ApplyPlayerSnapshot(update.Players);
        foreach (var change in update.Changes)
            Chunks.SetBlock(change.Position, change.State);
        foreach (var change in update.Changes)
            BlockChanged?.Invoke(change.Position);
    }

    internal void ApplyTeleport(EntityTeleportPacket packet)
    {
        if (Entities.TryGetEntity(packet.NetworkId, out var entity))
            entity.Teleport(packet.Position);
    }

    private void ApplyPlayerSnapshot(IReadOnlyList<PlayerState> playerStates)
    {
        var retainedPlayerCount = 0;
        foreach (var playerState in playerStates)
        {
            if (!Entities.TryGetEntity(playerState.NetworkId, out var entity))
            {
                SpawnPlayer(playerState);
                continue;
            }

            var player = (PlayerEntity)entity;
            player.PreviousPosition = player.Position;
            ApplyPlayerState(player, playerState);
            retainedPlayerCount++;
        }

        if (retainedPlayerCount < _previousPlayerCount)
            RemoveMissingPlayers(playerStates);
        _previousPlayerCount = playerStates.Count;
    }

    private PlayerEntity SpawnPlayer(PlayerState playerState)
    {
        var player = BuiltinEntityTypes.Player.Create();
        ApplyPlayerState(player, playerState);
        return Entities.Spawn(player, playerState.NetworkId);
    }

    private static void ApplyPlayerState(PlayerEntity player, PlayerState playerState)
    {
        player.Position = playerState.Pose.Position;
        player.Yaw = playerState.Pose.Yaw;
        player.Pitch = playerState.Pose.Pitch;
        player.HeldItem = BuiltinIdTables.Item.Get(playerState.HeldItemId);
    }

    private void RemoveMissingPlayers(IReadOnlyList<PlayerState> playerStates)
    {
        var presentNetworkIds = new HashSet<uint>(playerStates.Count);
        foreach (var playerState in playerStates)
            presentNetworkIds.Add(playerState.NetworkId);

        foreach (var entity in Entities)
        {
            if (entity is PlayerEntity player && !presentNetworkIds.Contains(player.NetworkId))
                Entities.Remove(player);
        }
    }
}