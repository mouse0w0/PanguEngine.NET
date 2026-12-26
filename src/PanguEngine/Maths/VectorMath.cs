using Silk.NET.Maths;

namespace PanguEngine.Maths;

/// <summary>Provides reusable calculations for three-dimensional double-precision vectors.</summary>
public static class VectorMath
{
    /// <summary>Determines whether every component of a vector is finite.</summary>
    /// <param name="value">The vector to inspect.</param>
    /// <returns><see langword="true"/> when all components are finite.</returns>
    public static bool IsFinite(Vector3D<double> value) =>
        double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z);

    /// <summary>Determines whether the straight-line distance between two points is strictly greater than a limit.</summary>
    /// <param name="start">The first point.</param>
    /// <param name="end">The second point.</param>
    /// <param name="distance">The finite, non-negative distance limit.</param>
    /// <returns><see langword="true"/> when the three-dimensional distance is strictly greater than the limit.</returns>
    public static bool ExceedsDistance(Vector3D<double> start, Vector3D<double> end, double distance)
    {
        var delta = end - start;
        if (Math.Abs(delta.X) >= distance)
            return Math.Abs(delta.X) > distance || delta.Y != 0 || delta.Z != 0;
        if (Math.Abs(delta.Y) >= distance)
            return Math.Abs(delta.Y) > distance || delta.X != 0 || delta.Z != 0;
        if (Math.Abs(delta.Z) >= distance)
            return Math.Abs(delta.Z) > distance || delta.X != 0 || delta.Y != 0;

        var squaredDistance = distance * distance;
        if (double.IsNormal(squaredDistance))
            return Vector3D.Dot(delta, delta) > squaredDistance;

        var shift = -Math.ILogB(distance);
        var scaled = new Vector3D<double>(
            Math.ScaleB(delta.X, shift), Math.ScaleB(delta.Y, shift), Math.ScaleB(delta.Z, shift));
        var scaledDistance = Math.ScaleB(distance, shift);
        return Vector3D.Dot(scaled, scaled) > scaledDistance * scaledDistance;
    }
}
