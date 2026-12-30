using System.Collections;
using System.Diagnostics.CodeAnalysis;
using PanguEngine.Client.World;
using PanguEngine.Maths;
using PanguEngine.Registries;
using PanguEngine.Server.World;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Manages the entities of one world on its owner thread.</summary>
/// <remarks>Enumeration includes only current members and has no defined order.</remarks>
public sealed class EntityManager : IReadOnlyCollection<Entity>
{
    private readonly World _world;
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly List<Entity> _entities = [];
    private readonly Dictionary<uint, Entity> _byNetworkId = [];
    private uint _nextNetworkId;
    private bool _isUpdating;
    private bool _isDestroyed;

    internal EntityManager(World world)
    {
        if (!BuiltinRegistries.EntityType.IsFrozen)
            throw new InvalidOperationException("Entity types must be frozen before creating a world.");
        _world = world;
    }

    /// <summary>The number of entities currently in the world.</summary>
    public int Count
    {
        get
        {
            EnsureThread();
            return _byNetworkId.Count;
        }
    }

    /// <summary>Spawns an initialized entity in the authoritative world.</summary>
    /// <typeparam name="TEntity">The entity class.</typeparam>
    /// <param name="entity">An entity that has never belonged to a world.</param>
    /// <returns>The supplied instance after its spawn callback.</returns>
    public TEntity Spawn<TEntity>(TEntity entity) where TEntity : Entity
    {
        if (_world is not ServerWorld server)
            throw new InvalidOperationException("Clients cannot spawn local entities.");
        ValidateSpawn(entity);
        return Add(entity, ReserveNetworkId(server, entity));
    }

    internal TEntity Spawn<TEntity>(TEntity entity, uint networkId) where TEntity : Entity
    {
        if (_world is not ClientWorld)
            throw new InvalidOperationException("Only client replicas accept explicit network identifiers.");
        ValidateSpawn(entity);
        if (!_byNetworkId.TryAdd(networkId, entity))
            throw new InvalidOperationException("The entity network identifier is already in use.");
        return Add(entity, networkId);
    }

    /// <summary>Looks up a current member by its network identifier.</summary>
    /// <param name="networkId">The identifier in this world.</param>
    /// <param name="entity">The matching entity, if present.</param>
    /// <returns>Whether the entity is present.</returns>
    public bool TryGetEntity(uint networkId, [NotNullWhen(true)] out Entity? entity)
    {
        EnsureThread();
        return _byNetworkId.TryGetValue(networkId, out entity);
    }

    /// <summary>Enumerates the current members, excluding entities pending list cleanup.</summary>
    /// <returns>An enumerator over the live membership.</returns>
    public Dictionary<uint, Entity>.ValueCollection.Enumerator GetEnumerator()
    {
        EnsureThread();
        return _byNetworkId.Values.GetEnumerator();
    }

    IEnumerator<Entity> IEnumerable<Entity>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal void TickServer() => Tick(server: true);

    internal void TickClient() => Tick(server: false);

    /// <summary>Transfers membership before the game commits player state and notifies the entity.</summary>
    internal void Transfer(Entity entity, EntityManager target, Vector3D<double> position)
    {
        EnsureAvailable();
        target.EnsureAvailable();
        if (_world is not ServerWorld || target._world is not ServerWorld destination || target == this)
            throw new InvalidOperationException("Transfers require two different server worlds.");
        if (_isUpdating || target._isUpdating)
            throw new InvalidOperationException("Cannot transfer an entity during an entity update.");
        entity.EnsureCanTransfer(_world);
        if (!VectorMath.IsFinite(position))
            throw new ArgumentOutOfRangeException(nameof(position), "Position components must be finite.");

        var id = target.ReserveNetworkId(destination, entity);
        _byNetworkId.Remove(entity.NetworkId);
        RemoveAtSwapBack(entity.Index);
        target.Append(entity);
        entity.ChangeWorld(destination, id, position);
    }

    internal void Remove(Entity entity)
    {
        if (!ReferenceEquals(entity.World, _world))
            throw new InvalidOperationException("The entity belongs to another world.");

        var id = entity.NetworkId;
        entity.LeaveWorld();
        _byNetworkId.Remove(id);
        if (!_isUpdating)
            RemoveAtSwapBack(entity.Index);
    }

    internal void Destroy()
    {
        EnsureThread();
        if (_isDestroyed)
            return;
        if (_isUpdating)
            throw new InvalidOperationException("Cannot close a world during an entity update.");

        _isDestroyed = true;
        while (_entities.Count != 0)
            Remove(_entities[^1]);
    }

    internal void EnsureThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("Entities must be accessed from the world's owner thread.");
    }

    private void EnsureAvailable()
    {
        EnsureThread();
        if (_isDestroyed)
            throw new InvalidOperationException("The entity manager has been destroyed.");
    }

    private void ValidateSpawn(Entity entity)
    {
        EnsureAvailable();
        entity.EnsureCanSpawn();
        if (!BuiltinRegistries.EntityType.TryGetKey(entity.Type, out _))
            throw new InvalidOperationException("The entity type is not registered.");
    }

    private uint ReserveNetworkId(ServerWorld world, Entity entity)
    {
        var id = _nextNetworkId;
        do
        {
            if (!world.IsEntityKnown(id) && _byNetworkId.TryAdd(id, entity))
            {
                _nextNetworkId = unchecked(id + 1);
                return id;
            }

            id = unchecked(id + 1);
        } while (id != _nextNetworkId);

        throw new InvalidOperationException("No entity network identifiers remain in the world.");
    }

    private void Append(Entity entity)
    {
        entity.Index = _entities.Count;
        _entities.Add(entity);
    }

    private TEntity Add<TEntity>(TEntity entity, uint networkId) where TEntity : Entity
    {
        Append(entity);
        entity.EnterWorld(_world, networkId);
        return entity;
    }

    private void Tick(bool server)
    {
        EnsureAvailable();
        if (_isUpdating)
            throw new InvalidOperationException("Nested entity updates are not supported.");

        _isUpdating = true;
        try
        {
            var count = _entities.Count;
            if (server)
            {
                // Another entity's callback can move us before our own turn.
                for (var i = 0; i < count; i++)
                    _entities[i].CaptureInterpolationStart();
            }

            for (var i = 0; i < count; i++)
            {
                var entity = _entities[i];
                if (!entity.IsInWorld)
                    continue;
                if (server)
                    entity.OnServerTick();
                else
                    entity.OnClientTick();
            }
        }
        finally
        {
            _isUpdating = false;
            if (_entities.Count != _byNetworkId.Count)
            {
                for (var i = _entities.Count - 1; i >= 0; i--)
                {
                    if (!_entities[i].IsInWorld)
                        RemoveAtSwapBack(i);
                }
            }
        }
    }

    private void RemoveAtSwapBack(int index)
    {
        var last = _entities.Count - 1;
        if (index != last)
        {
            var moved = _entities[last];
            moved.Index = index;
            _entities[index] = moved;
        }

        _entities.RemoveAt(last);
    }
}