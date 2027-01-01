using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

/// <summary>Describes the full sun in the sky and the light from its portion above the horizon.</summary>
internal readonly record struct Daylight(
    Vector3D<double> SunDirection,
    Vector3D<double> SunRight,
    Vector3D<double> SunUp,
    Vector3D<float> SunColor,
    Vector3D<double> LightDirection,
    Vector3D<float> DirectLight,
    Vector3D<float> SkyLight,
    Vector3D<float> Zenith,
    Vector3D<float> Horizon)
{
    private static readonly Vector3D<double> NoonDirection = new(0, Math.Sqrt(0.75), 0.5);

    /// <summary>The upward normal of the plane traced by the sun's center.</summary>
    internal static readonly Vector3D<double> OrbitNormal = Vector3D.Cross(NoonDirection, Vector3D<double>.UnitX);

    /// <summary>Half the side length of the square at unit distance from the viewer.</summary>
    internal static readonly double SunHalfSize = Math.Tan(double.DegreesToRadians(4));

    internal static Daylight Calculate(TimeOnly time)
    {
        var (height, east) = double.SinCosPi(2d * time.Ticks / TimeSpan.TicksPerDay - 0.5);
        var direction = Vector3D<double>.UnitX * east + NoonDirection * height;
        var right = EntityPoseMath.GetRight(direction);
        var up = Vector3D.Cross(right, direction);
        var visible = Math.Clamp(0.5 + direction.Y / (2 * SunHalfSize * up.Y), 0, 1);
        var lightDirection = visible is > 0 and < 1
            ? Vector3D.Normalize(direction + up * (SunHalfSize * (1 - visible)))
            : direction;

        var elevation = (float)direction.Y;
        var daylight = SmoothStep(-0.18f, 0.32f, elevation);
        var twilight = 1 - SmoothStep(0, 0.30f, Math.Abs(elevation));
        var warm = east > 0 ? new Vector3D<float>(1f, 0.61f, 0.28f) : new Vector3D<float>(1f, 0.29f, 0.10f);
        var neutral = SmoothStep(0, 0.55f, elevation);
        var sunColor = Mix(new(1f, 0.82f, 0.36f), new(1f, 1f, 0.95f), neutral);
        var directLight = Mix(warm, new(0.8f, 0.8f, 0.8f), neutral) * (float)(visible * (2 - visible));
        var sky = Mix(new(0.012f, 0.020f, 0.045f), new(0.33f, 0.33f, 0.33f), daylight);
        var zenith = Mix(new(0.002f, 0.004f, 0.014f), new(0.065f, 0.29f, 0.76f), daylight);
        var horizon = Mix(new(0.012f, 0.020f, 0.045f), new(0.56f, 0.78f, 1f), daylight);
        return new(direction, right, up, sunColor, lightDirection, directLight, sky,
            zenith, Mix(horizon, warm, twilight));
    }

    private static Vector3D<float> Mix(Vector3D<float> start, Vector3D<float> end, float amount) =>
        start + (end - start) * amount;

    private static float SmoothStep(float start, float end, float value)
    {
        var t = Math.Clamp((value - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }
}