using System.Buffers;
using PanguEngine.Client.Resources.Models;
using PanguEngine.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

internal sealed class ChunkMeshBuilder
{
    private readonly BlockModelManager _models;

    internal ChunkMeshBuilder(BlockModelManager models)
    {
        _models = models;
    }

    public ChunkMesh Build(ChunkMeshSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        using var writer = new ChunkMeshWriter(snapshot);
        for (var y = 0; y < Chunk.SizeY; y++)
        {
            for (var z = 0; z < Chunk.SizeZ; z++)
            {
                for (var x = 0; x < Chunk.SizeX; x++)
                {
                    var localPosition = new BlockPos(x, y, z);
                    var state = snapshot.GetBlock(localPosition);
                    if (state.IsAir)
                        continue;

                    var worldPosition = ToWorldPosition(snapshot.Position, localPosition);
                    var cullMask = GetCullMask(snapshot, localPosition, state);
                    writer.RenderType = _models.GetRenderType(state);
                    writer.BlockPosition = localPosition;
                    _models.Get(state, worldPosition).Emit(
                        new Vector3D<float>(x, y, z),
                        cullMask,
                        writer);
                }
            }
        }

        return writer.Complete();
    }

    private static BlockPos ToWorldPosition(ChunkPos chunkPosition, BlockPos localPosition)
    {
        return new BlockPos(
            chunkPosition.X * Chunk.SizeX + localPosition.X,
            chunkPosition.Y * Chunk.SizeY + localPosition.Y,
            chunkPosition.Z * Chunk.SizeZ + localPosition.Z);
    }

    private static DirectionFlags GetCullMask(
        ChunkMeshSnapshot snapshot,
        BlockPos position,
        BlockState state)
    {
        var result = DirectionFlags.None;
        foreach (var direction in Direction.Values)
        {
            var neighbor = snapshot.GetBlock(position.Offset(direction));
            if (neighbor.CanOccludeFace(state, direction.Opposite()))
                result |= direction.ToFlag();
        }

        return result;
    }

    private sealed class ChunkMeshWriter : IBlockMeshWriter, IDisposable
    {
        private readonly ChunkMeshSnapshot _snapshot;
        private WorldVertex[] _vertices = [];
        private uint[] _indices = [];
        private uint[] _translucentIndices = [];
        private int _vertexCount;
        private int _indexCount;
        private int _translucentIndexCount;

        internal ChunkMeshWriter(ChunkMeshSnapshot snapshot)
        {
            _snapshot = snapshot;
        }

        internal BlockRenderType RenderType { get; set; }

        internal BlockPos BlockPosition { get; set; }

        public uint VertexCount => checked((uint)_vertexCount);

        public void WriteVertex(
            Vector3D<float> position,
            Vector2D<float> texCoord,
            Vector3D<float> normal)
        {
            if (_vertexCount == _vertices.Length)
            {
                var vertices = ArrayPool<WorldVertex>.Shared.Rent(Math.Max(16, checked(_vertices.Length * 2)));
                _vertices.AsSpan(0, _vertexCount).CopyTo(vertices);
                if (_vertices.Length > 0)
                    ArrayPool<WorldVertex>.Shared.Return(_vertices);
                _vertices = vertices;
            }

            var light = SampleLight(position, normal);
            _vertices[_vertexCount++] = new WorldVertex(
                position.X,
                position.Y,
                position.Z,
                texCoord.X,
                texCoord.Y,
                normal.X,
                normal.Y,
                normal.Z,
                light);
        }

        private uint SampleLight(Vector3D<float> position, Vector3D<float> normal)
        {
            var normalX = MathF.Abs(normal.X);
            var normalY = MathF.Abs(normal.Y);
            var normalZ = MathF.Abs(normal.Z);
            var x = new BlockPos(position.X - BlockPosition.X <= 0.5f ? -1 : 1, 0, 0);
            var y = new BlockPos(0, position.Y - BlockPosition.Y <= 0.5f ? -1 : 1, 0);
            var z = new BlockPos(0, 0, position.Z - BlockPosition.Z <= 0.5f ? -1 : 1);
            if (normalX >= normalY && normalX >= normalZ)
                return SampleFaceLight(normal.X > 0 ? BlockPosition.East() : BlockPosition.West(), y, z);
            if (normalY >= normalZ)
                return SampleFaceLight(normal.Y > 0 ? BlockPosition.Up() : BlockPosition.Down(), x, z);
            return SampleFaceLight(normal.Z > 0 ? BlockPosition.South() : BlockPosition.North(), x, y);
        }

        private uint SampleFaceLight(BlockPos center, BlockPos offsetU, BlockPos offsetV)
        {
            var sky = 0;
            var red = 0;
            var green = 0;
            var blue = 0;
            var skySamples = 0;
            var redSamples = 0;
            var greenSamples = 0;
            var blueSamples = 0;

            Accumulate(center);
            var sideU = Accumulate(center + offsetU);
            var sideV = Accumulate(center + offsetV);
            var skyOpen = sideU.AllowsSkyLight || sideV.AllowsSkyLight;
            var blockOpen = sideU.AllowsBlockLight || sideV.AllowsBlockLight;
            if (skyOpen || blockOpen)
                Accumulate(center + offsetU + offsetV, skyOpen, blockOpen);

            return (Encode(sky, skySamples) << 24) | (Encode(red, redSamples) << 16)
                   | (Encode(green, greenSamples) << 8) | Encode(blue, blueSamples);

            BlockLightProperties Accumulate(BlockPos position, bool sampleSky = true, bool sampleBlock = true)
            {
                var properties = _snapshot.GetBlock(position).GetLightProperties();
                var value = _snapshot.GetLight(position);
                if (sampleSky && properties.AllowsSkyLight)
                {
                    sky += ChunkLightStorage.Sky(value);
                    skySamples++;
                }

                if (sampleBlock && (properties.AllowsBlockLight || properties.EmissionRed > 0))
                {
                    red += ChunkLightStorage.Red(value);
                    redSamples++;
                }

                if (sampleBlock && (properties.AllowsBlockLight || properties.EmissionGreen > 0))
                {
                    green += ChunkLightStorage.Green(value);
                    greenSamples++;
                }

                if (sampleBlock && (properties.AllowsBlockLight || properties.EmissionBlue > 0))
                {
                    blue += ChunkLightStorage.Blue(value);
                    blueSamples++;
                }

                return properties;
            }

            static uint Encode(int sum, int count) =>
                count == 0 ? 0u : (uint)((sum * (byte.MaxValue / 15) + count / 2) / count);
        }

        public void WriteIndex(uint index)
        {
            if (RenderType == BlockRenderType.Translucent)
                WriteIndex(ref _translucentIndices, ref _translucentIndexCount, index);
            else
                WriteIndex(ref _indices, ref _indexCount, index);
        }

        private static void WriteIndex(ref uint[] buffer, ref int count, uint index)
        {
            if (count == buffer.Length)
            {
                var indices = ArrayPool<uint>.Shared.Rent(Math.Max(16, checked(buffer.Length * 2)));
                buffer.AsSpan(0, count).CopyTo(indices);
                if (buffer.Length > 0)
                    ArrayPool<uint>.Shared.Return(buffer);
                buffer = indices;
            }

            buffer[count++] = index;
        }

        internal ChunkMesh Complete()
        {
            var totalIndexCount = checked(_indexCount + _translucentIndexCount);
            if (totalIndexCount > _indices.Length)
            {
                var indices = ArrayPool<uint>.Shared.Rent(totalIndexCount);
                _indices.AsSpan(0, _indexCount).CopyTo(indices);
                if (_indices.Length > 0)
                    ArrayPool<uint>.Shared.Return(_indices);
                _indices = indices;
            }

            _translucentIndices.AsSpan(0, _translucentIndexCount).CopyTo(_indices.AsSpan(_indexCount));
            var mesh = new ChunkMesh(_vertices, _vertexCount, _indices, totalIndexCount, _indexCount);
            _vertices = [];
            _indices = [];
            return mesh;
        }

        public void Dispose()
        {
            if (_vertices.Length > 0)
                ArrayPool<WorldVertex>.Shared.Return(_vertices);
            if (_indices.Length > 0)
                ArrayPool<uint>.Shared.Return(_indices);
            if (_translucentIndices.Length > 0)
                ArrayPool<uint>.Shared.Return(_translucentIndices);
        }
    }
}
