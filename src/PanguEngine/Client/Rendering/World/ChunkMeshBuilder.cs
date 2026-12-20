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
            var localX = position.X - BlockPosition.X;
            var localY = position.Y - BlockPosition.Y;
            var localZ = position.Z - BlockPosition.Z;
            var sky = 0;
            var red = 0;
            var green = 0;
            var blue = 0;
            var skySamples = 0;
            var redSamples = 0;
            var greenSamples = 0;
            var blueSamples = 0;

            if (normalX >= normalY && normalX >= normalZ)
            {
                var sample = BlockPosition.Offset(normal.X > 0 ? Direction.East : Direction.West);
                AccumulateLight(sample, ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(0, localY <= 0.5f ? -1 : 1, 0), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(0, 0, localZ <= 0.5f ? -1 : 1), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
            }
            else if (normalY >= normalZ)
            {
                var sample = BlockPosition.Offset(normal.Y > 0 ? Direction.Up : Direction.Down);
                AccumulateLight(sample, ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(localX <= 0.5f ? -1 : 1, 0, 0), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(0, 0, localZ <= 0.5f ? -1 : 1), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
            }
            else
            {
                var sample = BlockPosition.Offset(normal.Z > 0 ? Direction.South : Direction.North);
                AccumulateLight(sample, ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(localX <= 0.5f ? -1 : 1, 0, 0), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
                AccumulateLight(sample.Offset(0, localY <= 0.5f ? -1 : 1, 0), ref sky, ref red, ref green, ref blue,
                    ref skySamples, ref redSamples, ref greenSamples, ref blueSamples);
            }

            return ChunkLightStorage.Pack(
                skySamples == 0 ? (byte)0 : (byte)(sky / skySamples),
                redSamples == 0 ? (byte)0 : (byte)(red / redSamples),
                greenSamples == 0 ? (byte)0 : (byte)(green / greenSamples),
                blueSamples == 0 ? (byte)0 : (byte)(blue / blueSamples));
        }

        private void AccumulateLight(
            BlockPos position,
            ref int sky,
            ref int red,
            ref int green,
            ref int blue,
            ref int skySamples,
            ref int redSamples,
            ref int greenSamples,
            ref int blueSamples)
        {
            var value = _snapshot.GetLight(position);
            var properties = _snapshot.GetBlock(position).GetLightProperties();
            if (properties.AllowsSkyLight)
            {
                sky += ChunkLightStorage.Sky(value);
                skySamples++;
            }

            if (properties.AllowsBlockLight || properties.EmissionRed > 0)
            {
                red += ChunkLightStorage.Red(value);
                redSamples++;
            }

            if (properties.AllowsBlockLight || properties.EmissionGreen > 0)
            {
                green += ChunkLightStorage.Green(value);
                greenSamples++;
            }

            if (properties.AllowsBlockLight || properties.EmissionBlue > 0)
            {
                blue += ChunkLightStorage.Blue(value);
                blueSamples++;
            }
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