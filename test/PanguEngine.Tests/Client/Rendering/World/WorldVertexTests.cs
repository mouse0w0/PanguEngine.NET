using System.Runtime.InteropServices;
using PanguEngine.Client.Rendering.World;
using PanguEngine.Graphics;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class WorldVertexTests
{
    [Fact]
    public void IncludesPackedLightAfterNormal()
    {
        Assert.Equal(36, Marshal.SizeOf<WorldVertex>());
        Assert.Equal(36u, WorldVertex.SizeInBytes);
        Assert.Equal(36u, WorldVertex.VertexInput.Buffers.Single().Stride);
        Assert.Equal(
            new VertexAttributeDescription(3, 0, VertexAttributeFormat.UInt32, 32),
            WorldVertex.VertexInput.Attributes[3]);
    }
}