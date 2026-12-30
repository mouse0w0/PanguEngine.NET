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

    internal static readonly SyncedField<PlayerEntity, double> YawField = new(
        static player => player.Yaw,
        PoseFieldCodecs.NetworkSetter<PlayerEntity, double>(static (player, value) => player.Yaw = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    internal static readonly SyncedField<PlayerEntity, double> PitchField = new(
        static player => player.Pitch,
        PoseFieldCodecs.NetworkSetter<PlayerEntity, double>(static (player, value) => player.Pitch = value),
        NetworkCodecs.Double, delta: PoseFieldCodecs.AngleDelta);

    private static readonly SyncedField<PlayerEntity, Item> HeldItemField = new(
        static player => player.HeldItem, static (player, item) => player.HeldItem = item,
        Item.NetworkCodec, ReferenceEqualityComparer.Instance);

    private double _yaw;
    private double _pitch;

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
            return _yaw;
        }
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Yaw must be finite.");
            SetSynced(YawField, ref _yaw, EntityPoseMath.NormalizeYaw(value));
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
            return _pitch;
        }
        set
        {
            if (!IsValidPitch(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid player pitch.");
            SetSynced(PitchField, ref _pitch, value);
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

    /// <summary>Moves immediately and sets the viewing direction without changing the body rotation.</summary>
    /// <param name="position">The destination in world coordinates.</param>
    /// <param name="yaw">The horizontal angle in degrees, wrapped to [-180, 180).</param>
    /// <param name="pitch">The vertical angle in degrees, in [-89, 89].</param>
    /// <remarks>
    /// The angles use the same precision as player input. On the server, the controlling player's
    /// camera turns to this direction when the teleport arrives.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or angle is not finite, or pitch is out of range.</exception>
    public void Teleport(Vector3D<double> position, double yaw, double pitch)
    {
        if (!double.IsFinite(yaw))
            throw new ArgumentOutOfRangeException(nameof(yaw), yaw, "Yaw must be finite.");
        if (!IsValidPitch(pitch))
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Invalid player pitch.");
        Teleport(position, PlayerLook.FromAngles(EntityPoseMath.NormalizeYaw(yaw), pitch));
    }

    internal void Teleport(Vector3D<double> position, PlayerLook look)
    {
        SetTeleportPosition(position);
        SetTeleportLook(look.Yaw, look.Pitch);
        AuthoritativeWorld?.NotifyTeleport(this, look);
    }

    internal void SetTeleportLook(double yaw, double pitch)
    {
        _yaw = yaw;
        _pitch = pitch;
    }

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