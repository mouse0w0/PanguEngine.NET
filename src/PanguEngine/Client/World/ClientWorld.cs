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
    private readonly Dictionary<BlockPos, BlockState?> _previousBlocks = [];
    private readonly double _daySeconds;
    private TimeOnly _serverTime;
    private double _timeReceivedAt;
    private double _timeErrorTicks;
    private bool _timePaused;

    /// <summary>Creates a display world with the server's world identifier.</summary>
    public ClientWorld(int id) : base(id)
    {
    }

    internal ClientWorld(InitialWorldStatePacket initial, PlayerEntity player, double now) : this(initial.WorldId)
    {
        Player = Entities.Spawn(player, initial.Player.NetworkId);
        Tick = initial.Tick;
        _daySeconds = initial.DayLengthTicks * initial.StepSeconds;
        _serverTime = TimeOfDay = initial.TimeOfDay;
        _timeReceivedAt = now;
        _timePaused = initial.IsPaused;
    }

    /// <summary>The latest authoritative simulation tick applied to this display copy.</summary>
    /// <remarks>This value can skip ticks when there are no updates for this client.</remarks>
    public long Tick { get; private set; }

    /// <summary>The time of day displayed in this world, updated each frame between server samples.</summary>
    public TimeOnly TimeOfDay { get; private set; }

    /// <summary>The controlled player entity in the client world.</summary>
    public PlayerEntity Player { get; } = null!;

    internal Vector3D<float> SkyLightColor { get; set; } = new(0.33f, 0.33f, 0.33f);
    internal float SkyLightIntensity { get; set; } = 1;

    /// <summary>Raised after a block state is stored.</summary>
    internal event Action<BlockPos, BlockState?>? BlockChanged;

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
        if (TryStoreBlock(position, state, out var previous))
            BlockChanged?.Invoke(position, previous);
    }

    private bool TryStoreBlock(BlockPos position, BlockState state, out BlockState? previous)
    {
        if (!Chunks.TryGetChunk(position.ToChunkPos(), out var chunk))
        {
            previous = null;
            Chunks.SetBlock(position, state);
            return true;
        }

        previous = chunk.GetBlock(position);
        if (previous == state)
            return false;

        chunk.SetBlock(position, state);
        return true;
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

    /// <summary>Decodes an unattached player before the current world is destroyed.</summary>
    internal static PlayerEntity DecodeInitialPlayer(InitialWorldStatePacket initial) =>
        (PlayerEntity)DecodeReplica(initial.Player);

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

    internal void ApplyTime(WorldTimePacket packet, double now)
    {
        if (packet.Action == WorldTimeAction.Synchronize)
        {
            UpdateTime(now);
            _timeErrorTicks = Math.IEEERemainder(TimeOfDay.Ticks - packet.TimeOfDay.Ticks, TimeSpan.TicksPerDay);
        }
        else
        {
            TimeOfDay = packet.TimeOfDay;
            _timeErrorTicks = 0;
            if (packet.Action is WorldTimeAction.Pause or WorldTimeAction.Resume)
                _timePaused = packet.Action == WorldTimeAction.Pause;
        }

        _serverTime = packet.TimeOfDay;
        _timeReceivedAt = now;
    }

    internal void UpdateTime(double now)
    {
        if (_timePaused)
            return;

        var elapsed = now - _timeReceivedAt;
        var ticks = elapsed % _daySeconds / _daySeconds * TimeSpan.TicksPerDay;
        var correction = _timeErrorTicks * Math.Max(0, 1 - elapsed);
        TimeOfDay = _serverTime.Add(TimeSpan.FromTicks((long)Math.Round(ticks + correction)));
    }

    internal void Apply(WorldUpdatePacket update)
    {
        Tick = update.Tick;
        foreach (var id in update.Removed)
        {
            if (id == Player.NetworkId)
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
            Entities.Spawn(DecodeReplica(spawn), spawn.NetworkId);
        }

        foreach (var delta in update.Deltas)
        {
            if (!Entities.TryGetEntity(delta.NetworkId, out var entity))
                throw new ConnectionClosedException("The server updated an unknown entity.");
            SyncedData.ApplyDelta(entity, delta.Fields.Span,
                delta.ResetPosition ? (Entity.PositionField, static e => e.CaptureInterpolationStart()) : null);
        }

        if (update.Changes.Count == 0)
            return;

        foreach (var change in update.Changes)
        {
            if (TryStoreBlock(change.Position, change.State, out var previous))
                _previousBlocks.TryAdd(change.Position, previous);
        }

        foreach (var (position, previous) in _previousBlocks)
        {
            if (previous != GetBlock(position))
                BlockChanged?.Invoke(position, previous);
        }

        _previousBlocks.Clear();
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

    private static Entity DecodeReplica(EntitySpawn spawn)
    {
        var entity = spawn.Type.Create();
        SyncedData.ApplyFull(entity, spawn.Fields.Span);
        return entity;
    }
}