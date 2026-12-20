using System.Buffers;
using PanguEngine.World.Chunking;

namespace PanguEngine.Client.Rendering.World;

/// <summary>Owns an immutable copy of one chunk's derived light.</summary>
internal sealed class ChunkLightSnapshot(
    ushort[] values,
    long version,
    LightBoundaryFlags incompleteBoundaries) : IDisposable
{
    private ushort[]? _values = values;

    internal long Version { get; } = version;

    internal LightBoundaryFlags IncompleteBoundaries { get; } = incompleteBoundaries;

    internal ushort Get(BlockPos localPosition)
    {
        var values = _values ?? throw new ObjectDisposedException(nameof(ChunkLightSnapshot));
        var index = localPosition.X
                    | (localPosition.Z << Chunk.BitsX)
                    | (localPosition.Y << (Chunk.BitsX + Chunk.BitsZ));
        return values[index];
    }

    public void Dispose()
    {
        var values = Interlocked.Exchange(ref _values, null);
        if (values is not null)
            ArrayPool<ushort>.Shared.Return(values);
    }
}