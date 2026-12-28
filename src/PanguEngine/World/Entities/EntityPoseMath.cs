using Silk.NET.Maths;

namespace PanguEngine.World.Entities;

/// <summary>
/// Provides shared rotation and viewing direction calculations.
/// </summary>
public static class EntityPoseMath
{
    private const double DirectionComponentEpsilon = 0.000001d;

    internal static Quaternion<double> NormalizeRotation(Quaternion<double> value)
    {
        var scale = Math.Max(Math.Max(Math.Abs(value.X), Math.Abs(value.Y)),
            Math.Max(Math.Abs(value.Z), Math.Abs(value.W)));
        if (scale == 0 || !double.IsFinite(scale))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Rotation must be finite and nonzero.");

        return Quaternion<double>.Normalize(new(value.X / scale, value.Y / scale, value.Z / scale, value.W / scale));
    }

    internal static double NormalizeYaw(double yaw)
    {
        var angle = yaw % 360d;
        return angle >= 180d ? angle - 360d : angle < -180d ? angle + 360d : angle;
    }

    /// <summary>
    /// Gets the normalized forward direction for yaw and pitch angles.
    /// </summary>
    /// <param name="yaw">The horizontal angle in degrees.</param>
    /// <param name="pitch">The vertical angle in degrees.</param>
    /// <returns>The normalized forward direction.</returns>
    public static Vector3D<double> GetForward(double yaw, double pitch)
    {
        var yawRadians = double.DegreesToRadians(yaw % 360d);
        var pitchRadians = double.DegreesToRadians(pitch);
        var direction = Vector3D.Normalize(new Vector3D<double>(
            Math.Cos(pitchRadians) * Math.Cos(yawRadians),
            Math.Sin(pitchRadians),
            Math.Cos(pitchRadians) * Math.Sin(yawRadians)));
        return Vector3D.Normalize(new Vector3D<double>(
            SnapDirectionComponent(direction.X),
            SnapDirectionComponent(direction.Y),
            SnapDirectionComponent(direction.Z)));
    }

    /// <summary>
    /// Gets the normalized horizontal right direction for a forward direction.
    /// </summary>
    /// <param name="forward">The normalized forward direction.</param>
    /// <returns>The normalized horizontal right direction.</returns>
    public static Vector3D<double> GetRight(Vector3D<double> forward) =>
        Vector3D.Normalize(Vector3D.Cross(forward, Vector3D<double>.UnitY));

    private static double SnapDirectionComponent(double value) =>
        Math.Abs(value) < DirectionComponentEpsilon ? 0 : value;
}
