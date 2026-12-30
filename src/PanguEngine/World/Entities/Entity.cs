using PanguEngine.Maths;
using PanguEngine.Network;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Server.World;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Represents an object that can change worlds between its spawn and final destruction.</summary>
/// <remarks>
/// Access an attached entity only on its world's owner thread. The server supplies the pose and
/// synchronized fields. Local replica writes are not sent back and persist until overwritten.
/// </remarks>
public abstract partial class Entity : SyncedObject
{
    internal static readonly SyncedField<Entity, Vector3D<double>> PositionField = new(
        static e => e.Position,
        PoseFieldCodecs.NetworkSetter<Entity, Vector3D<double>>(static (e, value) => e.Position = value),
        NetworkCodecs.Vector3Double, delta: PoseFieldCodecs.PositionDelta);

    private static readonly SyncedField<Entity, Quaternion<double>> RotationField = new(
        static e => e.Rotation, static (e, value) => e.Rotation = value, RotationCodec.Instance);

    private World? _world;
    private Vector3D<double> _position;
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
            return _position;
        }
        set
        {
            if (!VectorMath.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Position components must be finite.");
            SetSynced(PositionField, ref _position, value);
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

    /// <summary>The entity's world-space body rotation, independent of its viewing direction.</summary>
    /// <remarks>Assignments are normalized. Replicas retain the compressed rotation.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The quaternion is zero or has a non-finite component.</exception>
    [Synced(nameof(RotationField))]
    public Quaternion<double> Rotation
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            // Re-normalizing the stored rotation can change its last bits.
            var opposite = -field;
            if (value != field && value != opposite)
                value = EntityPoseMath.NormalizeRotation(value);
            SetSynced(RotationField, ref field, value == opposite ? field : value);
        }
    } = Quaternion<double>.Identity;

    internal int Index { get; set; }

    private protected ServerWorld? AuthoritativeWorld => _world as ServerWorld;

    /// <summary>Whether this entity belongs to the authoritative world.</summary>
    protected sealed override bool IsAuthoritative => AuthoritativeWorld is not null;

    /// <summary>Moves immediately without changing the body rotation or viewing direction.</summary>
    /// <param name="position">The destination in world coordinates.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    /// <remarks>The server immediately notifies clients that already know this entity.</remarks>
    public void Teleport(Vector3D<double> position)
    {
        SetTeleportPosition(position);
        AuthoritativeWorld?.NotifyTeleport(this);
    }

    private protected void SetTeleportPosition(Vector3D<double> position)
    {
        Position = position;
        PreviousPosition = position;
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

    /// <summary>Called after a server-side transfer has established the entity in its new world.</summary>
    /// <param name="previousWorld">The world the entity left.</param>
    /// <param name="currentWorld">The world that now contains the entity.</param>
    protected virtual void OnWorldChanged(World previousWorld, World currentWorld)
    {
    }

    /// <summary>Called before final removal, including during world shutdown.</summary>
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

    internal void EnsureCanTransfer(World source)
    {
        if (_world != source || _destroyStarted)
            throw new InvalidOperationException("Only a live member of the source world can be transferred.");
    }

    internal void ChangeWorld(ServerWorld target, uint networkId, Vector3D<double> position)
    {
        _world = target;
        NetworkId = networkId;
        _position = position;
        PreviousPosition = position;
        ClearSyncChanges();
    }

    internal void NotifyWorldChanged(World previousWorld) => OnWorldChanged(previousWorld, World);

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