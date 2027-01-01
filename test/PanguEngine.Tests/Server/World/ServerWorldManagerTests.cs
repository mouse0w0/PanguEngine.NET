using System.Reflection;
using PanguEngine.Registries;
using PanguEngine.Server.Game;
using PanguEngine.Server.World;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;

namespace PanguEngine.Tests.Server.World;

public sealed class ServerWorldManagerTests
{
    [Fact]
    public void DuplicateKeysPreserveTheWorldAndLeaveTheNextIdAvailable()
    {
        var game = new ServerGame();
        var worlds = game.WorldManager;
        var original = worlds.DefaultWorld;
        Assert.Equal(0, original.Id);
        Assert.Equal(ResourceKey.Parse("pangu:overworld"), original.Key);
        var moon = worlds.Create(ResourceKey.Parse("example:moon"));
        Assert.Throws<InvalidOperationException>(() => worlds.Create(ResourceKey.Create("example", "moon")));
        Assert.Same(moon, worlds.Get(1));
        Assert.Same(moon, worlds.Get(moon.Key));
        Assert.False(worlds.TryGet(2, out _));
        Assert.Equal(2, worlds.Create(ResourceKey.Parse("example:next")).Id);

        Assert.Same(BuiltinBlocks.Stone.DefaultState, moon.GetBlock(default));
        moon.SetBlock(default, BuiltinBlocks.Air.DefaultState);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, original.GetBlock(default));
        game.Destroy();
    }

    [Fact]
    public void LastValidIdentifierIsAllocatedOnceWithoutOverflow()
    {
        var game = new ServerGame();
        var worlds = game.WorldManager;
        typeof(ServerWorldManager).GetField("_nextWorldId", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(worlds, (long)int.MaxValue);
        var last = worlds.Create(ResourceKey.Parse("example:last"));
        Assert.Equal(int.MaxValue, last.Id);
        Assert.True(worlds.TryGet(last.Id, out var found));
        Assert.Same(last, found);
        var key = ResourceKey.Parse("example:overflow");
        Assert.Throws<InvalidOperationException>(() => worlds.Create(key));
        Assert.False(worlds.TryGet(key, out _));
        Assert.Equal(2, worlds.Worlds.Count);
        game.Destroy();
    }

    [Fact]
    public void UnoccupiedWorldsKeepIndependentTimeAcrossMidnightAndFullCycles()
    {
        var game = new ServerGame();
        var main = game.WorldManager.DefaultWorld;
        var key = ResourceKey.Parse("example:fast");
        Assert.Throws<ArgumentOutOfRangeException>(() => game.WorldManager.Create(key, 0));
        var fast = game.WorldManager.Create(key, 7, new TimeOnly(23, 59));
        game.AdvanceTick();
        Assert.Equal(new TimeOnly(8, 0, 3), main.TimeOfDay);
        Assert.Equal(3, fast.TimeOfDay.Hour);

        main.TimeOfDay = new TimeOnly(23, 59, 57);
        Assert.Equal(1, game.Tick);
        game.AdvanceTick(advance: false);
        Assert.Equal(new TimeOnly(23, 59, 57), main.TimeOfDay);
        game.AdvanceTick();
        Assert.Equal(TimeOnly.MinValue, main.TimeOfDay);
        for (var i = 2; i < 7; i++)
            game.AdvanceTick();
        Assert.Equal(new TimeOnly(23, 59), fast.TimeOfDay);
        Assert.Equal(new TimeOnly(0, 0, 15), main.TimeOfDay);
        game.Destroy();
    }

    [Fact]
    public void AllWorldsTickAndRejectCreationUntilSimulationExitsEvenOnFailure()
    {
        var game = new ServerGame();
        var worlds = game.WorldManager;
        var moon = worlds.Create(ResourceKey.Parse("example:moon"));
        var first = worlds.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var second = moon.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        first.ServerTick = () => first.Number++;
        second.ServerTick = () => second.Number++;
        game.BeginTick();
        game.AdvanceTick();
        game.FinishPublication();
        Assert.Equal(1, game.Tick);
        Assert.Equal(43, first.Number);
        Assert.Equal(43, second.Number);
        Assert.False(second.HasFieldChanges);

        var key = ResourceKey.Parse("example:third");
        second.ServerTick = () => worlds.Create(key);
        Assert.Throws<InvalidOperationException>(() => game.AdvanceTick());
        Assert.False(worlds.TryGet(key, out _));
        Assert.Equal(2, worlds.Create(key).Id);
        game.Destroy();
        Assert.False(first.IsInWorld);
        Assert.False(second.IsInWorld);
    }
}