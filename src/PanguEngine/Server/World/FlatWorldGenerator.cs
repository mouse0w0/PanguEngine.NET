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
}