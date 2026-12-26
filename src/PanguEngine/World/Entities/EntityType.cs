using PanguEngine.Network.Serialization;
using PanguEngine.Registries;

namespace PanguEngine.World.Entities;

/// <summary>Identifies a registered kind of entity and creates its instances.</summary>
public abstract class EntityType
{
    private protected EntityType(Type entityClass)
    {
        EntityClass = entityClass;
    }

    /// <summary>Encodes and decodes entity type references using the current session's type identifiers.</summary>
    public static NetworkCodec<EntityType> NetworkCodec { get; } =
        NetworkCodecs.RegistryEntry(BuiltinIdTables.EntityType);

    /// <summary>The implementation class of this entity type.</summary>
    public Type EntityClass { get; }

    /// <summary>Creates an independent entity with this type's defaults, outside any world.</summary>
    /// <returns>A new entity ready for initialization.</returns>
    public abstract Entity Create();
}

/// <summary>Defines a factory for a specific entity class.</summary>
/// <typeparam name="TEntity">The exact class constructed by the factory.</typeparam>
/// <remarks>Types using the same implementation class share its synchronized field layout.</remarks>
public sealed class EntityType<TEntity> : EntityType where TEntity : Entity
{
    private readonly Func<EntityType<TEntity>, TEntity> _factory;

    /// <summary>Defines an entity type with its own creation defaults.</summary>
    /// <param name="factory">Creates a fresh entity using the supplied type.</param>
    public EntityType(Func<EntityType<TEntity>, TEntity> factory) : base(typeof(TEntity))
    {
        _factory = factory;
    }

    /// <inheritdoc/>
    public override TEntity Create()
    {
        var entity = _factory(this);
        if (!ReferenceEquals(entity.Type, this))
            throw new InvalidOperationException("The entity factory returned an entity of another type.");
        return entity;
    }
}