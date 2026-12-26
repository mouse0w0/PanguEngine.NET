using PanguEngine.Maths;
using PanguEngine.Network;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Server.World;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Represents an object that can enter a single world once.</summary>
/// <remarks>
/// Access an attached entity only on its world's owner thread. The server supplies the pose and
/// synchronized fields. Local replica writes are not sent back and persist until overwritten.
/// </remarks>
public abstract partial class Entity : SyncedObject
{
    internal static readonly SyncedField<Entity, Vector3D<double>> PositionField = new(
        static e => e.Position,
        PoseFieldCodecs.NetworkSetter<Vector3D<double>>(static (e, value) => e.Position = value),
        NetworkCodecs.Vector3Double, delta: PoseFieldCodecs.PositionDelta);

    private static readonly SyncedField<Entity, double> YawField = new(
        static e => e.Yaw, PoseFieldCodecs.NetworkSetter<double>(static (e, value) => e.Yaw = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    private static readonly SyncedField<Entity, double> PitchField = new(
        static e => e.Pitch, PoseFieldCodecs.NetworkSetter<double>(static (e, value) => e.Pitch = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    private World? _world;
    private bool _destroyStarted;

    /// <summary>Creates an entity outside any world.</summary>
    /// <param name="type">The type supplied to the factory.</param>
    /// <exception cref="ArgumentException">The entity is incompatible with the type's implementation class.</exception>
    protected Entity(EntityType type)
    {
        if (type.EntityClass != GetType())
            throw new ArgumentException("The entity is incompatible with the supplied entity type.", nameof(type));
        Type = type;
    }

    /// <summary>The registered entity type.</summary>
    public EntityType Type { get; }

    /// <summary>The world that currently owns this entity.</summary>
    /// <exception cref="InvalidOperationException">The entity is not in a world.</exception>
    public World World
    {
        get
        {
            var world = _world ?? throw new InvalidOperationException("The entity does not belong to a world.");
            world.Entities.EnsureThread();
            return world;
        }
    }

    /// <summary>The network identifier, meaningful only while the entity is in a world. Zero is valid.</summary>
    public uint NetworkId { get; private set; }

    /// <summary>Whether the entity currently belongs to a world, including during its removal callback.</summary>
    public bool IsInWorld
    {
        get
        {
            EnsureThread();
            return _world is not null;
        }
    }

    /// <summary>The current position in world coordinates.</summary>
    /// <remarks>
    /// A moving replica can differ from the authoritative position by up to 1/32768 block per axis.
    /// The server sends the exact position on the first stationary update if needed.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    [Synced(nameof(PositionField))]
    public Vector3D<double> Position
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            if (!VectorMath.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Position components must be finite.");
            SetSynced(PositionField, ref field, value);
        }
    }

    /// <summary>The largest distance in blocks over which a replica interpolates a position update.</summary>
    /// <remarks>
    /// The server compares the displacement between published positions against this finite, nonnegative
    /// limit. The default is 32 blocks. Zero disables position interpolation for all movement.
    /// </remarks>
    public virtual double MaxInterpolationDistance => 32d;

    /// <summary>The position before the last simulation step or authoritative display update.</summary>
    public Vector3D<double> PreviousPosition
    {
        get
        {
            EnsureThread();
            return field;
        }
        private set;
    }

    internal void CaptureInterpolationStart() => PreviousPosition = Position;

    /// <summary>The horizontal angle in degrees.</summary>
    /// <remarks>Synchronization preserves whole turns and allows up to 1/512 degree of rounding error.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The angle is not finite.</exception>
    [Synced(nameof(YawField))]
    public double Yaw
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Yaw must be finite.");
            SetSynced(YawField, ref field, value);
        }
    }

    /// <summary>The vertical angle in degrees.</summary>
    /// <remarks>Synchronization allows up to 1/512 degree of rounding error.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The angle is not finite or a player's angle is outside [-89, 89].</exception>
    [Synced(nameof(PitchField))]
    public double Pitch
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            var valid = this is PlayerEntity ? PlayerEntity.IsValidPitch(value) : double.IsFinite(value);
            if (!valid)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid pitch for this entity.");
            SetSynced(PitchField, ref field, value);
        }
    }

    internal int Index { get; set; }

    /// <summary>Whether this entity belongs to the authoritative world.</summary>
    protected sealed override bool IsAuthoritative => _world is ServerWorld;

    /// <summary>Moves immediately without interpolating from the previous position.</summary>
    /// <param name="position">The destination in world coordinates.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    /// <remarks>The server immediately notifies clients that already know this entity.</remarks>
    public void Teleport(Vector3D<double> position)
    {
        Position = position;
        PreviousPosition = position;
        if (_world is ServerWorld server)
        {
            server.NotifyTeleport(this);
            ClearSyncChange(PositionField);
        }
    }

    /// <summary>Permanently removes this entity from its world while retaining its state.</summary>
    /// <exception cref="InvalidOperationException">Removal is not allowed for this entity or its current state.</exception>
    public void Destroy()
    {
        var world = World;
        if (world is not ServerWorld server || this is PlayerEntity player && server.IsOnlinePlayer(player))
            throw new InvalidOperationException("This entity can only be removed by the engine.");
        world.Entities.Remove(this);
    }

    /// <summary>Called after the entity is discoverable in its world.</summary>
    protected virtual void OnSpawn()
    {
    }

    /// <summary>Runs one authoritative simulation step.</summary>
    protected internal virtual void OnServerTick()
    {
    }

    /// <summary>Runs one client update independently of server packets and rendering.</summary>
    protected internal virtual void OnClientTick()
    {
    }

    /// <summary>Called before leaving the world, including during world shutdown.</summary>
    protected virtual void OnDestroy()
    {
    }

    /// <summary>Requires the owner thread when the entity is in a world.</summary>
    protected sealed override void EnsureThread() => _world?.Entities.EnsureThread();

    internal void EnsureCanSpawn()
    {
        if (_world is not null || _destroyStarted)
            throw new InvalidOperationException("An entity can only be spawned once.");
    }

    internal void EnterWorld(World world, uint networkId)
    {
        NetworkId = networkId;
        CaptureInterpolationStart();
        _world = world;
        OnSpawn();
    }

    internal void LeaveWorld()
    {
        if (_destroyStarted)
            throw new InvalidOperationException("Entity destruction has already started.");
        _destroyStarted = true;
        OnDestroy();
        _world = null;
        ReleaseSyncState();
    }
}