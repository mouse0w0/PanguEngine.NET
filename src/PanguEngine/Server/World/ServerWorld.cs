using PanguEngine.Audio;
using PanguEngine.Maths;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Synchronization;
using PanguEngine.Registries;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Server.World;

using static WorldUpdatePacket;

/// <summary>Stores authoritative block and entity state on the server thread.</summary>
public sealed class ServerWorld : PanguEngine.World.World
{
    private readonly HashSet<Player> _players = [];
    private readonly List<BlockChange> _changes = [];
    private readonly HashSet<ChunkPos> _addedChunks = [];
    private EntityDeltaCache? _deltaCache;
    private TimeOnly _startTime;
    private int _elapsedTicks;

    internal ServerWorld(int id, ResourceKey key, int dayLengthTicks, TimeOnly startTime) : base(id)
    {
        Key = key;
        DayLengthTicks = dayLengthTicks;
        _startTime = startTime;
        Chunks.ChunkAddedByBlockChange += position => _addedChunks.Add(position);
    }

    /// <summary>The unique logical key of this world within its game.</summary>
    public ResourceKey Key { get; }

    /// <summary>The number of simulation steps in one full day.</summary>
    public int DayLengthTicks { get; }

    /// <summary>Gets or sets this world's time of day on the server game thread without changing the simulation tick.</summary>
    public TimeOnly TimeOfDay
    {
        get
        {
            var elapsed = (long)((Int128)_elapsedTicks * TimeSpan.TicksPerDay / DayLengthTicks);
            return new TimeOnly((_startTime.Ticks + elapsed) % TimeSpan.TicksPerDay);
        }
        set
        {
            _startTime = value;
            _elapsedTicks = 0;
            PublishTime(WorldTimeAction.Set);
        }
    }

    /// <summary>The live collection of online players currently in this world.</summary>
    public IReadOnlyCollection<Player> OnlinePlayers => _players;

    internal void AddPlayer(Player player) => _players.Add(player);
    internal void RemovePlayer(Player player) => _players.Remove(player);

    /// <summary>Sets a block state in the authoritative world and records it for player updates.</summary>
    /// <param name="position">The position to change.</param>
    /// <param name="state">The block state to set.</param>
    public void SetBlock(BlockPos position, BlockState state)
    {
        Chunks.SetBlockByChange(position, state);
        _changes.Add(new BlockChange(position, state));
    }

    /// <summary>Starts collecting block changes for the next server tick.</summary>
    internal void BeginTick()
    {
        _changes.Clear();
        _addedChunks.Clear();
    }

    internal void AdvanceTime()
    {
        if (++_elapsedTicks == DayLengthTicks)
            _elapsedTicks = 0;
    }

    internal void PublishTime(WorldTimeAction action)
    {
        if (_players.Count == 0)
            return;

        var packet = new WorldTimePacket(TimeOfDay, action);
        foreach (var player in _players)
        {
            if (!player.IsEnteringWorld && !player.Session.IsClosing)
                player.Session.TryPublish(packet);
        }
    }

    internal IReadOnlySet<ChunkPos> ChunksAddedByBlockChange => _addedChunks;
    internal BlockChange[] TickChanges { get; private set; } = [];
    internal EntityDeltaCache? SharedDeltas { get; private set; }

    /// <summary>Captures the current tick's block changes in write order.</summary>
    internal void CaptureBlockChanges() => TickChanges = _changes.ToArray();

    internal void BeginPublication()
    {
        if (_players.Count > 1)
            SharedDeltas = _deltaCache ??= new EntityDeltaCache();
    }

    internal void FinishPublication()
    {
        SharedDeltas?.Clear();
        SharedDeltas = null;
        foreach (var entity in Entities)
            entity.ClearSyncChanges();
    }

    internal bool IsOnlinePlayer(PlayerEntity entity)
    {
        foreach (var player in _players)
        {
            if (ReferenceEquals(player.Entity, entity))
                return true;
        }

        return false;
    }

    internal bool IsEntityKnown(uint networkId)
    {
        foreach (var player in _players)
        {
            if (player.KnownEntities.Contains(networkId))
                return true;
        }

        return false;
    }

    internal void NotifyTeleport(Entity entity, PlayerLook? look = null)
    {
        var packet = new EntityTeleportPacket(entity.NetworkId, entity.Position, look);
        ReadOnlySpan<SyncedField> fields = look.HasValue
            ? [Entity.PositionField, PlayerEntity.YawField, PlayerEntity.PitchField]
            : [Entity.PositionField];
        foreach (var player in _players)
        {
            if (player.IsEnteringWorld || !player.KnownEntities.Contains(entity.NetworkId) ||
                player.Session.IsClosing ||
                !player.TryPublishTeleport(packet))
                continue;

            FieldSnapshot?[]? starts = null;
            player.JoiningStarts?.TryGetValue(entity.NetworkId, out starts);
            foreach (var field in fields)
            {
                player.PendingCorrections.Remove(entity.NetworkId, field.Index);
                player.NextCorrections.Remove(entity.NetworkId, field.Index);
                starts?[field.Index] = null;
            }
        }

        foreach (var field in fields)
            entity.ClearSyncChange(field);
    }

    /// <summary>Requests a spatial sound for online players within the event's broadcast distance.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="position">The world-space sound position.</param>
    /// <param name="volume">The finite, non-negative volume multiplier.</param>
    /// <param name="pitch">The finite, positive pitch multiplier.</param>
    /// <remarks>Call from the server game thread.</remarks>
    public void PlaySoundAt(SoundEvent sound, Vector3D<double> position, float volume = 1, float pitch = 1)
    {
        if (!VectorMath.IsFinite(position))
            throw new ArgumentOutOfRangeException(nameof(position), "Position components must be finite.");
        if (!float.IsFinite(volume) || volume < 0)
            throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be finite and non-negative.");
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be finite and positive.");

        var packet = new PlaySoundAtPacket(sound, position, volume, pitch, Random.Shared.NextInt64());
        var distance = (double)sound.BroadcastDistance;
        var distanceSquared = distance * distance;
        foreach (var player in _players)
        {
            if (player.IsEnteringWorld)
                continue;
            var offset = player.Entity.Position - position;
            var isInRange = distance == 0
                ? offset.X == 0 && offset.Y == 0 && offset.Z == 0
                : offset.X * offset.X + offset.Y * offset.Y + offset.Z * offset.Z <= distanceSquared;
            if (isInRange)
                player.TrySendPacket(packet);
        }
    }

    internal void Destroy() => Entities.Destroy();
}