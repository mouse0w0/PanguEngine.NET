using PanguEngine.Network;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>Represents a player character in a world.</summary>
public sealed partial class PlayerEntity : Entity
{
    private const double MoveDistancePerTick = 0.4d;

    private static readonly SyncedField<PlayerEntity, double> YawField = new(
        static player => player.Yaw,
        PoseFieldCodecs.NetworkSetter<PlayerEntity, double>(static (player, value) => player.Yaw = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    private static readonly SyncedField<PlayerEntity, double> PitchField = new(
        static player => player.Pitch,
        PoseFieldCodecs.NetworkSetter<PlayerEntity, double>(static (player, value) => player.Pitch = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    private static readonly SyncedField<PlayerEntity, Item> HeldItemField = new(
        static player => player.HeldItem, static (player, item) => player.HeldItem = item,
        Item.NetworkCodec, ReferenceEqualityComparer.Instance);

    internal PlayerEntity(EntityType type) : base(type)
    {
    }

    /// <summary>The world-space horizontal viewing angle in degrees, wrapped to [-180, 180).</summary>
    /// <remarks>Synchronization allows up to 1/512 degree of angular error.</remarks>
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
            SetSynced(YawField, ref field, EntityPoseMath.NormalizeYaw(value));
        }
    }

    /// <summary>The world-space vertical viewing angle in degrees.</summary>
    /// <remarks>Synchronization allows up to 1/512 degree of angular error.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The angle is outside [-89, 89].</exception>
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
            if (!IsValidPitch(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid player pitch.");
            SetSynced(PitchField, ref field, value);
        }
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

    /// <summary>The player's current held item, synchronized from the server.</summary>
    [Synced(nameof(HeldItemField))]
    public partial Item HeldItem { get; internal set; } = BuiltinItems.Stone;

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
