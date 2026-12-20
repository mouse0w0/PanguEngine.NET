using PanguEngine.Server.World;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Represents an object that can enter a single world once.</summary>
/// <remarks>Access an attached entity only on its world's owner thread.</remarks>
public abstract class Entity
{
    private World? _world;
    private bool _destroyStarted;

    /// <summary>Creates an entity outside any world.</summary>
    /// <param name="type">The type supplied to the factory.</param>
    /// <exception cref="ArgumentException">The entity is incompatible with the type's implementation class.</exception>
    protected Entity(EntityType type)
    {
        if (!type.EntityClass.IsInstanceOfType(this))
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
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public Vector3D<double> Position
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            EnsureThread();
            if (!EntityPoseMath.IsFinitePosition(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Position components must be finite.");
            field = value;
        }
    }

    /// <summary>The position before the last simulation step or authoritative display update.</summary>
    public Vector3D<double> PreviousPosition
    {
        get
        {
            EnsureThread();
            return field;
        }
        internal set;
    }

    /// <summary>The horizontal angle in degrees.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The angle is not finite.</exception>
    public double Yaw
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            EnsureThread();
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Yaw must be finite.");
            field = value;
        }
    }

    /// <summary>The vertical angle in degrees.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The angle is not finite or a player's angle is outside [-89, 89].</exception>
    public double Pitch
    {
        get
        {
            EnsureThread();
            return field;
        }
        set
        {
            EnsureThread();
            var valid = this is PlayerEntity ? PlayerEntity.IsValidPitch(value) : double.IsFinite(value);
            if (!valid)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid pitch for this entity.");
            field = value;
        }
    }

    internal int Index { get; set; }

    /// <summary>Moves immediately without interpolating from the previous position.</summary>
    /// <param name="position">The destination in world coordinates.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    /// <remarks>An authoritative world also notifies its clients of the jump.</remarks>
    public void Teleport(Vector3D<double> position)
    {
        Position = position;
        PreviousPosition = position;
        if (_world is ServerWorld server)
            server.NotifyTeleport(this);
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
    protected void EnsureThread() => _world?.Entities.EnsureThread();

    internal void EnsureCanSpawn()
    {
        if (_world is not null || _destroyStarted)
            throw new InvalidOperationException("An entity can only be spawned once.");
    }

    internal void EnterWorld(World world, uint networkId)
    {
        NetworkId = networkId;
        PreviousPosition = Position;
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
    }
}