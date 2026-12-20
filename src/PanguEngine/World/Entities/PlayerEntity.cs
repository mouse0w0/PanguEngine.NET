using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Represents a player character in a world.</summary>
public sealed class PlayerEntity : Entity
{
    private const double MoveDistancePerTick = 0.4d;

    internal PlayerEntity(EntityType type) : base(type)
    {
    }

    /// <summary>The signed forward movement input.</summary>
    public double MoveForward
    {
        get
        {
            EnsureThread();
            return field;
        }
        internal set;
    }

    /// <summary>The signed rightward movement input.</summary>
    public double MoveRight
    {
        get
        {
            EnsureThread();
            return field;
        }
        internal set;
    }

    /// <summary>The player's current held item.</summary>
    public Item HeldItem { get; internal set; } = BuiltinItems.Stone;

    internal static bool IsValidPitch(double pitch) => pitch is >= -89 and <= 89;

    /// <inheritdoc/>
    protected internal override void OnServerTick()
    {
        var forward = EntityPoseMath.GetForward(Yaw, Pitch);
        var movement = forward * MoveForward + EntityPoseMath.GetRight(forward) * MoveRight;
        var lengthSquared = Vector3D.Dot(movement, movement);
        if (lengthSquared > 0)
            Position += movement / Math.Sqrt(lengthSquared) * MoveDistancePerTick;
    }
}