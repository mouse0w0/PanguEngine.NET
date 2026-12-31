using System.Diagnostics;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Server;
using PanguEngine.Server.Game;

namespace PanguEngine.Tests.Server;

public sealed class PlayerManagerTests
{
    [Fact]
    public void OnlineViewAndQueriesTrackTheSamePlayers()
    {
        var game = new ServerGame();
        try
        {
            var manager = game.PlayerManager;
            var names = new PlayerNames();
            var online = manager.OnlinePlayers;
            Assert.Empty(online);
            var alice = manager.Add("Alice", game.SpawnPlayerEntity(), CreateSession(names, "Alice"));
            Assert.Equal(0u, alice.NetworkId);
            Assert.Same(alice, Assert.Single(online));
            Assert.Equal("Alice", alice.Username);
            Assert.Same(alice, Assert.Single(game.WorldManager.DefaultWorld.OnlinePlayers));
            Assert.True(alice.World.Entities.TryGetEntity(alice.Entity.NetworkId, out var entity));
            Assert.Same(alice.Entity, entity);
            Assert.Throws<InvalidOperationException>(alice.Entity.Destroy);
            Assert.True(alice.Entity.IsInWorld);
            Assert.True(manager.TryGetPlayer(alice.Id, out var byId));
            Assert.Same(alice, byId);
            Assert.True(manager.TryGetPlayer(alice.NetworkId, out var byNetworkId));
            Assert.Same(alice, byNetworkId);
            Assert.True(manager.TryGetPlayer("ALICE", out var byName));
            Assert.Same(alice, byName);

            var bob = manager.Add("Bob", game.SpawnPlayerEntity(), CreateSession(names, "Bob"));
            Assert.True(manager.TryGetPlayer("BOB", out var byOtherName));
            Assert.Same(bob, byOtherName);
            manager.Remove(alice);
            Assert.Same(bob, Assert.Single(online));
            Assert.False(manager.TryGetPlayer(alice.Id, out var missingId));
            Assert.Null(missingId);
            Assert.False(manager.TryGetPlayer(alice.NetworkId, out var missingNetworkId));
            Assert.Null(missingNetworkId);
            Assert.False(manager.TryGetPlayer("alice", out var missingName));
            Assert.Null(missingName);
            alice.Session.Disconnect("The test client stopped.");
            alice.Session.ReleaseNameIfClosed();
            var reconnected = manager.Add("ALICE", game.SpawnPlayerEntity(), CreateSession(names, "ALICE"));
            Assert.NotSame(alice, reconnected);
            Assert.Equal(alice.Id, reconnected.Id);
            Assert.NotEqual(alice.NetworkId, reconnected.NetworkId);
            Assert.NotEqual(bob.NetworkId, reconnected.NetworkId);
            Assert.True(manager.TryGetPlayer("alice", out var byReconnectedName));
            Assert.Same(reconnected, byReconnectedName);
            Assert.True(manager.TryGetPlayer(alice.Id, out var byReconnectedId));
            Assert.Same(reconnected, byReconnectedId);
            Assert.True(manager.TryGetPlayer(reconnected.NetworkId, out var byReconnectedNetworkId));
            Assert.Same(reconnected, byReconnectedNetworkId);
            Assert.False(manager.TryGetPlayer(alice.NetworkId, out _));
            manager.Remove(reconnected);
            Assert.Same(bob, Assert.Single(online));
            Assert.True(manager.TryGetPlayer("BOB", out var retainedBob));
            Assert.Same(bob, retainedBob);
            manager.Remove(bob);
            Assert.Empty(online);
            Assert.Empty(game.WorldManager.DefaultWorld.OnlinePlayers);
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public void EmptyPeriodsDoNotMoveTheNextPingPublication()
    {
        var game = new ServerGame();
        try
        {
            var manager = game.PlayerManager;
            var names = new PlayerNames();
            var alice = manager.Add("Alice", game.SpawnPlayerEntity(), CreateSession(names, "Alice"));
            manager.PublishPlayerListIfDue(0);
            manager.Remove(alice);
            manager.PublishPlayerListIfDue(10 * Stopwatch.Frequency);

            var connection = new InMemoryConnection();
            names.Reserve("Bob");
            var bob = manager.Add("Bob", game.SpawnPlayerEntity(), new RemoteSession(connection, "Bob", names));
            manager.PublishPlayerListIfDue(25 * Stopwatch.Frequency);
            Assert.IsType<PlayerListAddPacket>(connection.WaitForPacket(TimeSpan.Zero));
            Assert.False(connection.TryReceive(out _));

            manager.PublishPlayerListIfDue(30 * Stopwatch.Frequency);
            var update = Assert.IsType<PlayerListPingPacket>(connection.WaitForPacket(TimeSpan.Zero));
            Assert.Equal(bob.NetworkId, Assert.Single(update.Pings).NetworkId);
            manager.PublishPlayerListIfDue(31 * Stopwatch.Frequency);
            Assert.False(connection.TryReceive(out _));
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public void OfflineIdsUseTheFixedNamespaceAndIgnoreUsernameCase()
    {
        var firstGame = new ServerGame();
        var secondGame = new ServerGame();
        try
        {
            var first = firstGame.PlayerManager;
            var second = secondGame.PlayerManager;
            var firstNames = new PlayerNames();
            var secondNames = new PlayerNames();
            var alice = first.Add("Alice", firstGame.SpawnPlayerEntity(), CreateSession(firstNames, "Alice"));
            var otherAlice = second.Add("alice", secondGame.SpawnPlayerEntity(), CreateSession(secondNames, "alice"));
            var bob = first.Add("Bob", firstGame.SpawnPlayerEntity(), CreateSession(firstNames, "Bob"));

            Assert.Same(firstGame, alice.Game);
            Assert.Same(secondGame, otherAlice.Game);
            Assert.Equal(Guid.Parse("f4ac5135-0979-5da5-8c52-f333569305ba"), alice.Id);
            Assert.Equal(alice.Id, otherAlice.Id);
            Assert.NotSame(alice.Entity, otherAlice.Entity);
            Assert.Equal("alice", otherAlice.Username);
            Assert.NotEqual(alice.Id, bob.Id);
        }
        finally
        {
            secondGame.Destroy();
            firstGame.Destroy();
        }
    }

    private static RemoteSession CreateSession(PlayerNames names, string username)
    {
        names.Reserve(username);
        return new RemoteSession(new InMemoryConnection(), username, names);
    }
}