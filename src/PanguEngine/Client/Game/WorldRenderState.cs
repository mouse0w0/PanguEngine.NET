using Silk.NET.Maths;

namespace PanguEngine.Client.Game;

/// <summary>
/// Stores camera data prepared for world rendering.
/// </summary>
internal readonly struct WorldRenderState(
    Vector3D<double> worldOrigin,
    Matrix4X4<double> view,
    Matrix4X4<double> projection)
{
    private readonly Vector4D<float> _projection = new(
        (float)projection.M11, (float)projection.M22, (float)projection.M33, (float)projection.M43);

    internal Vector3D<double> WorldOrigin { get; } = worldOrigin;
    internal Matrix4X4<float> View { get; } = (Matrix4X4<float>)view;
    internal Matrix4X4<float> ViewProjection { get; } = (Matrix4X4<float>)(view * projection);

    /// <summary>
    /// Gets signed focal lengths in pixels followed by the two depth projection coefficients.
    /// </summary>
    internal Vector4D<float> GetScreenProjection(uint width, uint height) =>
        new(width * 0.5f * _projection.X, height * 0.5f * _projection.Y, _projection.Z, _projection.W);

    internal Vector4D<float> ToTranslatedWorldPosition(Vector3D<double> worldPosition)
    {
        return new Vector4D<float>(
            (float)(worldPosition.X - WorldOrigin.X),
            (float)(worldPosition.Y - WorldOrigin.Y),
            (float)(worldPosition.Z - WorldOrigin.Z),
            0);
    }
}
