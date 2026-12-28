using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Synchronization;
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
        foreach (var spawn in initial.Entities)
        {
            var entity = Spawn(spawn);
            if (spawn.NetworkId == initial.PlayerNetworkId)
                Player = (PlayerEntity)entity;
        }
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
        foreach (var id in update.Removed)
        {
            if (id == PlayerNetworkId)
                throw new ConnectionClosedException("The server removed the controlled player.");
            if (!Entities.TryGetEntity(id, out var removed))
                throw new ConnectionClosedException("The server removed an unknown entity.");
            Entities.Remove(removed);
        }

        // A stationary entity also needs to finish its last interpolation when a new step starts.
        foreach (var entity in Entities)
            entity.CaptureInterpolationStart();
        foreach (var spawn in update.Spawned)
        {
            if (Entities.TryGetEntity(spawn.NetworkId, out _))
                throw new ConnectionClosedException("The server created an existing entity.");
            Spawn(spawn);
        }

        foreach (var delta in update.Deltas)
        {
            if (!Entities.TryGetEntity(delta.NetworkId, out var entity))
                throw new ConnectionClosedException("The server updated an unknown entity.");
            SyncedData.ApplyDelta(entity, delta.Fields.Span,
                delta.ResetPosition ? (Entity.PositionField, static e => e.CaptureInterpolationStart()) : null);
        }

        foreach (var change in update.Changes)
            Chunks.SetBlock(change.Position, change.State);
        foreach (var change in update.Changes)
            BlockChanged?.Invoke(change.Position);
    }

    internal Entity? ApplyTeleport(EntityTeleportPacket packet)
    {
        if (!Entities.TryGetEntity(packet.NetworkId, out var entity))
            return null;

        if (packet.Look is { } look)
        {
            if (entity is not PlayerEntity player)
                throw new ConnectionClosedException("A non-player teleport cannot include a viewing direction.");
            player.Teleport(packet.Position, look);
            PlayerEntity.YawField.Remember(player, look.Yaw);
            PlayerEntity.PitchField.Remember(player, look.Pitch);
        }
        else
            entity.Teleport(packet.Position);

        Entity.PositionField.Remember(entity, packet.Position);
        return entity;
    }

    private Entity Spawn(EntitySpawn spawn)
    {
        var entity = spawn.Type.Create();
        SyncedData.ApplyFull(entity, spawn.Fields.Span);
        return Entities.Spawn(entity, spawn.NetworkId);
    }
}