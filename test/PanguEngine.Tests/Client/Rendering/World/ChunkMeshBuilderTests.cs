using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Client.Rendering.World;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.World;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Resources;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class ChunkMeshBuilderTests
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private static readonly BlockProperty<bool> Powered = BlockProperty.CreateBoolean("powered");

    [Fact]
    public void RepeatedWritesAndNeighborMaterialChangesDoNotStarveTheEntryMesh()
    {
        var world = new ClientWorld(0);
        var meshes = new WorldChunkMeshes(new TestGraphicsDevice(16), world, CreateModels(), []);
        var target = new BlockPos(8, 8, 24);
        var neighbor = new BlockPos(24, 8, 24);
        var stone = BuiltinBlocks.Stone.DefaultState;
        long tick = 0;
        try
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                var glass = ++tick % 2 == 0 ? BuiltinBlocks.RedGlass : BuiltinBlocks.GreenGlass;
                world.Apply(new WorldUpdatePacket(tick, [], [], [],
                    [new(target, stone), new(neighbor, glass.DefaultState)]));
                meshes.Update(new(8, 22, 24));
                return meshes.IsReady(target.ToChunkPos());
            }, TimeSpan.FromSeconds(5)));

            world.SetBlock(neighbor, stone);
            meshes.Update(new(8, 22, 24));
            Assert.False(meshes.IsReady(target.ToChunkPos()));
        }
        finally
        {
            meshes.Destroy();
            world.Destroy();
        }
    }

    [Fact]
    public void UploadPreparationFailureDoesNotCountAsAnEmptyEntryMesh()
    {
        var failure = new InvalidOperationException("Vertex upload failed.");
        var device = new TestGraphicsDevice(16) { BufferUploadException = failure };
        var world = new ClientWorld(0);
        world.SetBlock(default, BuiltinBlocks.Stone.DefaultState);
        var meshes = new WorldChunkMeshes(device, world, CreateModels(), []);
        try
        {
            var thrown = Assert.Throws<InvalidOperationException>(() =>
            {
                SpinWait.SpinUntil(() =>
                {
                    meshes.Update(default);
                    return meshes.IsReady(default);
                }, TimeSpan.FromSeconds(5));
            });
            Assert.Same(failure, thrown);
            Assert.False(meshes.IsReady(default));
        }
        finally
        {
            meshes.Destroy();
            world.Destroy();
        }
    }

    [Fact]
    public void EntryMeshNeedsItsOwnUploadsButNotTheRestOfTheWorldOrHostCompletion()
    {
        var world = new ClientWorld(0);
        var device = new TestGraphicsDevice(16);
        var meshes = new WorldChunkMeshes(device, world, CreateModels(), []);
        try
        {
            var first = new BlockPos(8, 8, 8);
            var distant = new BlockPos(72, 8, 8);
            var pending = new Tests.UI.TestUploadHandle();
            device.BufferUpload = pending;
            world.SetBlock(first, BuiltinBlocks.Stone.DefaultState);
            WaitForMesh(first);
            Assert.False(meshes.IsReady(first.ToChunkPos()));

            device.BufferUpload = new Tests.UI.TestUploadHandle();
            world.SetBlock(distant, BuiltinBlocks.Stone.DefaultState);
            WaitForMesh(distant);
            pending.SetReady();
            Assert.False(pending.IsCompleted);
            Assert.True(meshes.AreUploadsReady(true, out _));
            Assert.True(meshes.IsReady(first.ToChunkPos()));
            Assert.False(meshes.IsReady(distant.ToChunkPos()));
            var error = new InvalidOperationException();
            pending.SetFaulted(error);
            Assert.False(meshes.AreUploadsReady(true, out var failure));
            Assert.Same(error, failure!.InnerException);
            Assert.False(meshes.IsReady(first.ToChunkPos()));
        }
        finally
        {
            meshes.Destroy();
            world.Destroy();
        }

        void WaitForMesh(BlockPos block) => Assert.True(SpinWait.SpinUntil(() =>
        {
            meshes.Update(default);
            return meshes.Meshes.ContainsKey(block.ToChunkPos());
        }, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void BuildSingleSolidBlockEmitsIndexedSixFaces()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 32, 32);
        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        var models = CreateModels();

        using var mesh = BuildMesh(models, world, position.ToChunkPos());

        Assert.False(mesh.IsEmpty);
        Assert.Equal(24, mesh.VertexCount);
        Assert.Equal(36, mesh.IndexCount);
        Assert.Equal(
            Enumerable.Range(0, 6)
                .SelectMany(face => new uint[]
                {
                    (uint)(face * 4),
                    (uint)(face * 4 + 1),
                    (uint)(face * 4 + 2),
                    (uint)(face * 4),
                    (uint)(face * 4 + 2),
                    (uint)(face * 4 + 3)
                }),
            mesh.Indices.ToArray());
        var vertices = mesh.Vertices.ToArray();
        Assert.Equal(0f, vertices.Min(vertex => vertex.X));
        Assert.Equal(1f, vertices.Max(vertex => vertex.X));
        Assert.Equal(0f, vertices.Min(vertex => vertex.Y));
        Assert.Equal(1f, vertices.Max(vertex => vertex.Y));
        Assert.Equal(0f, vertices.Min(vertex => vertex.Z));
        Assert.Equal(1f, vertices.Max(vertex => vertex.Z));
    }

    [Fact]
    public void BuildAdjacentBlocksCullsTouchingFaces()
    {
        var world = new ClientWorld(0);
        var first = new BlockPos(32, 32, 32);
        var second = new BlockPos(33, 32, 32);
        world.SetBlock(first, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(second, BuiltinBlocks.Stone.DefaultState);
        var models = CreateModels();

        using var mesh = BuildMesh(models, world, first.ToChunkPos());

        Assert.Equal(40, mesh.VertexCount);
        Assert.Equal(60, mesh.IndexCount);
    }

    [Fact]
    public void BuildUsesOutwardNormalsAndChunkLocalPosition()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 32, 32);
        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        var models = CreateModels();

        using var mesh = BuildMesh(models, world, position.ToChunkPos());

        Assert.Equal(new[]
            {
                (0f, -1f, 0f), (0f, 1f, 0f), (0f, 0f, -1f),
                (0f, 0f, 1f), (-1f, 0f, 0f), (1f, 0f, 0f)
            },
            mesh.Vertices.ToArray().Chunk(4).Select(group =>
                (group[0].NX, group[0].NY, group[0].NZ)).ToArray());
        Assert.All(mesh.Vertices.ToArray(), vertex =>
        {
            Assert.InRange(vertex.X, 0f, 1f);
            Assert.InRange(vertex.Y, 0f, 1f);
            Assert.InRange(vertex.Z, 0f, 1f);
        });
    }

    [Fact]
    public void BuildUsesWorldNeighborsAcrossChunkBoundaries()
    {
        var world = new ClientWorld(0);
        var boundary = new BlockPos(47, 32, 32);
        var neighbor = new BlockPos(48, 32, 32);
        world.SetBlock(boundary, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(neighbor, BuiltinBlocks.Stone.DefaultState);
        var models = CreateModels();

        using var mesh = BuildMesh(models, world, boundary.ToChunkPos());

        Assert.Equal(20, mesh.VertexCount);
        Assert.Equal(30, mesh.IndexCount);
    }

    [Fact]
    public void BuildUsesWorldNeighborsAcrossNegativeChunkBoundaries()
    {
        var world = new ClientWorld(0);
        var boundary = new BlockPos(32, 32, 32);
        var neighbor = new BlockPos(31, 32, 32);
        world.SetBlock(boundary, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(neighbor, BuiltinBlocks.Stone.DefaultState);
        var models = CreateModels();

        using var mesh = BuildMesh(models, world, boundary.ToChunkPos());

        Assert.Equal(20, mesh.VertexCount);
        Assert.Equal(30, mesh.IndexCount);
    }

    [Fact]
    public void CoplanarFacesShareFractionalLightAtAChunkCorner()
    {
        var world = new ClientWorld(0);
        var corner = new BlockPos(0, Chunk.SizeY, 0);
        BlockPos[] roof = [corner, corner.West(), corner.North(), corner.West().North()];
        var lights = new Dictionary<ChunkPos, ChunkLightStorage>();
        foreach (var block in roof)
        {
            world.SetBlock(block, BuiltinBlocks.Stone.DefaultState);
            var below = block.Down();
            world.SetBlock(below, BuiltinBlocks.Air.DefaultState);
            var storage = new ChunkLightStorage();
            storage.Set(below.ToChunkLocalPos(), block == corner
                ? ChunkLightStorage.Pack(11, 3, 6, 9)
                : ChunkLightStorage.Pack(12, 4, 7, 10));
            lights.Add(below.ToChunkPos(), storage);
        }

        var builder = new ChunkMeshBuilder(CreateModels());
        using var batch = new ChunkMeshSnapshotBatch();
        foreach (var block in roof)
        {
            using var mesh = builder.Build(batch.Capture(world, block.ToChunkPos(), lights));
            var local = block.ToChunkLocalPos() + (corner - block);
            var vertex = Assert.Single(mesh.Vertices.ToArray(), v => v.NY == -1 && v.X == local.X && v.Z == local.Z);
            Assert.Equal(0xC8_40_73_A6u, vertex.Light);
        }
    }

    [Theory]
    [InlineData(true, 0x77_F7_33_11u)]
    [InlineData(false, 0x66_EE_44_22u)]
    public void DiagonalLightRequiresAnOpenSideForEachLightType(bool skyOnly, uint expected)
    {
        var world = new ClientWorld(0);
        var center = new BlockPos(Chunk.SizeX, 7, 7);
        world.SetBlock(center.West(), BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(center.Up(), new LightFilterBlock(skyOnly).DefaultState);
        world.SetBlock(center.South(), BuiltinBlocks.RedLight.DefaultState);
        var storage = new ChunkLightStorage();
        storage.Set(center.ToChunkLocalPos(), ChunkLightStorage.Pack(6, 14, 3, 1));
        storage.Set(center.Up().ToChunkLocalPos(), skyOnly
            ? ChunkLightStorage.Pack(7, 0, 0, 0)
            : ChunkLightStorage.Pack(0, 13, 4, 2));
        storage.Set(center.South().ToChunkLocalPos(), ChunkLightStorage.Pack(0, 15, 0, 0));
        storage.Set(center.Up().South().ToChunkLocalPos(), ChunkLightStorage.Pack(8, 14, 5, 3));
        var lights = new Dictionary<ChunkPos, ChunkLightStorage> { [center.ToChunkPos()] = storage };
        using var batch = new ChunkMeshSnapshotBatch();

        using var mesh = new ChunkMeshBuilder(CreateModels()).Build(batch.Capture(world, default, lights));

        var vertex = Assert.Single(mesh.Vertices.ToArray(), v => v.NX == 1 && v.Y == 8 && v.Z == 8);
        Assert.Equal(expected, vertex.Light);
    }

    [Fact]
    public void BuildUsesCapturedStateAfterWorldChanges()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 32, 32);
        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        using var batch = new ChunkMeshSnapshotBatch();
        var snapshot = batch.Capture(world, position.ToChunkPos());
        world.SetBlock(position, BuiltinBlocks.Air.DefaultState);

        using var mesh = new ChunkMeshBuilder(CreateModels()).Build(snapshot);

        Assert.Equal(24, mesh.VertexCount);
        Assert.Equal(36, mesh.IndexCount);
    }

    [Fact]
    public void BuildSelectsAppearanceFromWorldPosition()
    {
        using var directory = TestDirectory.Create();
        TestDirectory.WriteResource(directory, "pangu/appearances/block/stone.json", """
            {
              "variants": {
                "": [
                  { "model": "pangu:block/one_face" },
                  { "model": "pangu:block/two_faces" }
                ]
              }
            }
            """);
        WriteModel(directory, "one_face", "\"up\": { \"texture\": \"pangu:block/test\" }");
        WriteModel(
            directory,
            "two_faces",
            "\"up\": { \"texture\": \"pangu:block/test\" }, \"down\": { \"texture\": \"pangu:block/test\" }");
        TestDirectory.WriteResource(
            directory,
            "pangu/textures/block/test.png",
            OnePixelPng);
        using var resources = new ResourceManager([new DirectoryResourceSource(directory.Path)]);
        var registry = new Registry<Block>(RegistryKeys.Block);
        registry.Register(ResourceKey.Create("pangu", "stone"), BuiltinBlocks.Stone);
        var models = new BlockModelManager(resources, registry, 4096u, NullLogger.Instance);
        models.Load();
        var world = new ClientWorld(0);
        var firstPosition = new BlockPos(32, 0, 32);
        var secondPosition = new BlockPos(48, 0, 32);
        world.SetBlock(firstPosition, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(secondPosition, BuiltinBlocks.Stone.DefaultState);

        using var firstMesh = BuildMesh(models, world, firstPosition.ToChunkPos());
        using var secondMesh = BuildMesh(models, world, secondPosition.ToChunkPos());

        Assert.Equal(4, firstMesh.VertexCount);
        Assert.Equal(8, secondMesh.VertexCount);
    }

    [Fact]
    public void BuildSelectsAppearanceFromCanonicalBlockState()
    {
        using var directory = TestDirectory.Create();
        TestDirectory.WriteResource(directory, "pangu/appearances/block/machine.json", """
            {
              "variants": {
                "powered=false": [
                  { "model": "pangu:block/one_face" }
                ],
                "powered=true": [
                  { "model": "pangu:block/two_faces" }
                ]
              }
            }
            """);
        WriteModel(directory, "one_face", "\"up\": { \"texture\": \"pangu:block/test\" }");
        WriteModel(
            directory,
            "two_faces",
            "\"up\": { \"texture\": \"pangu:block/test\" }, \"down\": { \"texture\": \"pangu:block/test\" }");
        TestDirectory.WriteResource(
            directory,
            "pangu/textures/block/test.png",
            OnePixelPng);
        using var resources = new ResourceManager([new DirectoryResourceSource(directory.Path)]);
        var block = new Block(Powered);
        var registry = new Registry<Block>(RegistryKeys.Block);
        registry.Register(ResourceKey.Create("pangu", "machine"), block);
        var models = new BlockModelManager(resources, registry, 4096u, NullLogger.Instance);
        models.Load();
        var world = new ClientWorld(0);
        var offPosition = new BlockPos(32, 0, 32);
        var onPosition = new BlockPos(48, 0, 32);
        world.SetBlock(offPosition, block.DefaultState);
        world.SetBlock(onPosition, block.DefaultState.With(Powered, true));

        using var offMesh = BuildMesh(models, world, offPosition.ToChunkPos());
        using var onMesh = BuildMesh(models, world, onPosition.ToChunkPos());

        Assert.Equal(4, offMesh.VertexCount);
        Assert.Equal(8, onMesh.VertexCount);
    }

    [Fact]
    public void BuildingAnotherMeshPreservesUnconsumedMeshData()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 32, 32);
        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        var builder = new ChunkMeshBuilder(CreateModels());
        using var firstBatch = new ChunkMeshSnapshotBatch();
        using var firstMesh = builder.Build(firstBatch.Capture(world, position.ToChunkPos()));
        var firstVertices = firstMesh.Vertices.ToArray();
        var firstIndices = firstMesh.Indices.ToArray();
        world.SetBlock(new BlockPos(33, 32, 32), BuiltinBlocks.Stone.DefaultState);

        using var secondBatch = new ChunkMeshSnapshotBatch();
        using var secondMesh = builder.Build(secondBatch.Capture(world, position.ToChunkPos()));

        Assert.Equal(40, secondMesh.VertexCount);
        Assert.Equal(firstVertices, firstMesh.Vertices.ToArray());
        Assert.Equal(firstIndices, firstMesh.Indices.ToArray());
    }

    [Theory]
    [InlineData(false, true, 60)]
    [InlineData(true, true, 72)]
    [InlineData(false, false, 66)]
    public void BuildGlassNeighborsPreservesRequiredSurfaces(bool differentColor, bool glassNeighbor, int indexCount)
    {
        var world = new ClientWorld(0);
        var first = new BlockPos(32, 32, 32);
        world.SetBlock(first, BuiltinBlocks.RedGlass.DefaultState);
        var neighbor = glassNeighbor
            ? differentColor ? BuiltinBlocks.GreenGlass : BuiltinBlocks.RedGlass
            : BuiltinBlocks.Stone;
        world.SetBlock(new BlockPos(33, 32, 32), neighbor.DefaultState);

        using var mesh = BuildMesh(CreateModels(), world, first.ToChunkPos());

        Assert.Equal(indexCount, mesh.IndexCount);
        Assert.Equal(glassNeighbor ? 0 : 36, mesh.OpaqueIndexCount);
        Assert.Equal(indexCount - mesh.OpaqueIndexCount, mesh.TranslucentIndexCount);
    }

    [Fact]
    public void BuildInterleavedLayersPutsOpaqueIndicesBeforeTranslucentIndices()
    {
        var world = new ClientWorld(0);
        world.SetBlock(new BlockPos(32, 32, 32), BuiltinBlocks.RedGlass.DefaultState);
        world.SetBlock(new BlockPos(34, 32, 32), BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(new BlockPos(36, 32, 32), BuiltinBlocks.GreenGlass.DefaultState);

        using var mesh = BuildMesh(CreateModels(), world, new ChunkPos(2, 2, 2));

        Assert.Equal(36, mesh.OpaqueIndexCount);
        Assert.Equal(72, mesh.TranslucentIndexCount);
        var vertices = mesh.Vertices.ToArray();
        Assert.All(mesh.Indices[..mesh.OpaqueIndexCount].ToArray(), index =>
            Assert.InRange(vertices[index].X, 2f, 3f));
        Assert.All(mesh.Indices[mesh.OpaqueIndexCount..].ToArray(), index =>
            Assert.True(vertices[index].X <= 1f || vertices[index].X >= 4f));
    }

    private static BlockModelManager CreateModels()
    {
        using var directory = TestDirectory.Create();
        TestDirectory.WriteResource(directory, "pangu/appearances/block/stone.json", """
            {
              "variants": {
                "": [
                  { "model": "pangu:block/stone" }
                ]
              }
            }
            """);
        WriteModel(
            directory,
            "stone",
            "\"down\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"down\"] }, " +
            "\"up\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"up\"] }, " +
            "\"north\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"north\"] }, " +
            "\"south\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"south\"] }, " +
            "\"west\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"west\"] }, " +
            "\"east\": { \"texture\": \"pangu:block/stone\", \"cull\": [\"east\"] }");
        TestDirectory.WriteResource(
            directory,
            "pangu/textures/block/stone.png",
            OnePixelPng);
        using var resources = new ResourceManager([new DirectoryResourceSource(directory.Path)]);
        var registry = new Registry<Block>(RegistryKeys.Block);
        registry.Register(ResourceKey.Create("pangu", "stone"), BuiltinBlocks.Stone);
        foreach (var (name, block) in new[]
                 {
                     ("red_glass", BuiltinBlocks.RedGlass),
                     ("green_glass", BuiltinBlocks.GreenGlass)
                 })
        {
            registry.Register(ResourceKey.Create("pangu", name), block);
            TestDirectory.WriteResource(directory, $"pangu/appearances/block/{name}.json", """
                { "render_type": "translucent", "variants": { "": { "model": "pangu:block/stone" } } }
                """);
        }

        var models = new BlockModelManager(resources, registry, 4096u, NullLogger.Instance);
        models.Load();
        return models;
    }

    private static ChunkMesh BuildMesh(
        BlockModelManager models,
        ClientWorld world,
        ChunkPos position)
    {
        using var batch = new ChunkMeshSnapshotBatch();
        var snapshot = batch.Capture(world, position);
        return new ChunkMeshBuilder(models).Build(snapshot);
    }

    private static void WriteModel(
        TestDirectory directory,
        string name,
        string faces)
    {
        TestDirectory.WriteResource(
            directory,
            $"pangu/models/block/{name}.json",
            $$"""
              {
                "elements": [
                  {
                    "from": [0, 0, 0],
                    "to": [16, 16, 16],
                    "faces": { {{faces}} }
                  }
                ]
              }
              """);
    }

    private sealed class LightFilterBlock(bool skyOnly) : Block
    {
        public override BlockLightProperties GetLightProperties(BlockState state) => new(skyOnly, !skyOnly, 0, 0, 0);
    }
}
