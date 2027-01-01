using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Server.World;

internal static class FlatWorldGenerator
{
    private const int MinChunkCoordinate = -4;
    private const int MaxChunkCoordinate = 4;
    private const int StoneLayerTop = 11;
    private const int DirtLayerTop = 14;

    internal static void Generate(ServerWorld world)
    {
        for (var chunkZ = MinChunkCoordinate; chunkZ <= MaxChunkCoordinate; chunkZ++)
        {
            for (var chunkX = MinChunkCoordinate; chunkX <= MaxChunkCoordinate; chunkX++)
            {
                var originX = chunkX * Chunk.SizeX;
                var originZ = chunkZ * Chunk.SizeZ;
                for (var localZ = 0; localZ < Chunk.SizeZ; localZ++)
                {
                    for (var localX = 0; localX < Chunk.SizeX; localX++)
                    {
                        for (var y = 0; y < Chunk.SizeY; y++)
                        {
                            var state = y switch
                            {
                                <= StoneLayerTop => BuiltinBlocks.Stone.DefaultState,
                                <= DirtLayerTop => BuiltinBlocks.Dirt.DefaultState,
                                _ => BuiltinBlocks.Grass.DefaultState
                            };
                            world.Chunks.SetBlock(new BlockPos(originX + localX, y, originZ + localZ), state);
                        }
                    }
                }
            }
        }

        GenerateGlassDisplay(world);
        GenerateLightDisplay(world);
        GenerateAmbientOcclusionDisplay(world);
    }

    private static void GenerateGlassDisplay(ServerWorld world)
    {
        Block[] colors =
            [BuiltinBlocks.RedGlass, BuiltinBlocks.GreenGlass, BuiltinBlocks.BlueGlass, BuiltinBlocks.YellowGlass];
        for (var color = 0; color < colors.Length; color++)
        {
            for (var x = 0; x < 3; x++)
            {
                for (var y = 16; y < 20; y++)
                    world.Chunks.SetBlock(new BlockPos(2 + color * 3 + x, y, 15), colors[color].DefaultState);
            }
        }

        for (var x = 14; x <= 17; x++)
        for (var y = 16; y < 19; y++)
            world.Chunks.SetBlock(new BlockPos(x, y, 12), BuiltinBlocks.RedGlass.DefaultState);

        for (var layer = 0; layer < colors.Length; layer++)
        for (var x = 6; x <= 10; x++)
        for (var y = 16; y < 20; y++)
            world.Chunks.SetBlock(new BlockPos(x, y, 10 - layer * 2), colors[layer].DefaultState);

        for (var x = 2; x <= 17; x++)
        for (var y = 16; y < 20; y++)
            world.Chunks.SetBlock(new BlockPos(x, y, 1), BuiltinBlocks.Stone.DefaultState);
    }

    private static void GenerateLightDisplay(ServerWorld world)
    {
        Block[] lights =
        [
            BuiltinBlocks.RedLight, BuiltinBlocks.GreenLight, BuiltinBlocks.BlueLight, BuiltinBlocks.WhiteLight,
            BuiltinBlocks.CyanLight, BuiltinBlocks.MagentaLight, BuiltinBlocks.YellowLight
        ];
        const int minX = 21;
        const int spacing = 6;
        var maxX = minX + lights.Length * spacing;
        const int minZ = -22;
        const int maxZ = 10;

        for (var x = minX; x <= maxX; x++)
        for (var z = minZ; z <= maxZ; z++)
            world.Chunks.SetBlock(new BlockPos(x, 20, z), BuiltinBlocks.Stone.DefaultState);

        for (var y = 16; y < 20; y++)
        {
            for (var x = minX; x <= maxX; x++)
                world.Chunks.SetBlock(new BlockPos(x, y, minZ), BuiltinBlocks.Stone.DefaultState);

            for (var x = minX; x <= maxX; x += spacing)
            for (var z = minZ + 1; z <= maxZ; z++)
                world.Chunks.SetBlock(new BlockPos(x, y, z), BuiltinBlocks.Stone.DefaultState);
        }

        for (var i = 0; i < lights.Length; i++)
        {
            var x = minX + i * spacing + spacing / 2;
            world.Chunks.SetBlock(new BlockPos(x, 16, minZ + 1), lights[i].DefaultState);
        }
    }

    private static void GenerateAmbientOcclusionDisplay(ServerWorld world)
    {
        const int bayWidth = 8;
        const int wallHeight = 4;
        var lightGray = BuiltinBlocks.LightGray.DefaultState;
        var shaded = new BlockPos(-16, 16, 1);
        var sunlit = shaded.East(bayWidth);

        BuildBay(shaded);
        BuildBay(sunlit);
        Fill(shaded.Up(wallHeight), bayWidth + 1, 1, 11);

        void BuildBay(BlockPos corner)
        {
            Fill(corner.Down(), bayWidth, 1, 12);
            Fill(corner, bayWidth, wallHeight, 1);
            Fill(corner.South(), 1, wallHeight, 4);

            for (var step = 0; step < 3; step++)
                Fill(corner.Offset(4, 0, 3 - step), 2, step + 1, 1);

            world.Chunks.SetBlock(corner.Offset(1, 0, 7), lightGray);
            world.Chunks.SetBlock(corner.Offset(3, 1, 7), lightGray);
            world.Chunks.SetBlock(corner.Offset(5, 0, 7), BuiltinBlocks.BlueGlass.DefaultState);
        }

        void Fill(BlockPos origin, int width, int height, int depth)
        {
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
            for (var z = 0; z < depth; z++)
                world.Chunks.SetBlock(origin.Offset(x, y, z), lightGray);
        }
    }
}
