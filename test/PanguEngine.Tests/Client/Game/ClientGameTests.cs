using System.Reflection;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;

namespace PanguEngine.Tests.Client.Game;

public sealed class ClientGameTests
{
    internal static readonly Func<ClientGame, IClientConnection, InitialWorldStatePacket> LoadInitialWorld =
        typeof(ClientGame).GetMethod("LoadInitialWorld", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Func<ClientGame, IClientConnection, InitialWorldStatePacket>>();

    /// <summary>Creates a game for initial packet loading without starting the client engine.</summary>
    /// <remarks>Use only for packet loading and session processing without client resources.</remarks>
    internal static ClientGame CreateGame()
    {
        var constructor = typeof(ClientEngine).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(LaunchOptions)],
            modifiers: null)!;
        var engine = (ClientEngine)constructor.Invoke([LaunchOptions.Empty]);
        return new ClientGame(engine);
    }

    /// <summary>Creates and associates a session with a game whose initial world has loaded.</summary>
    internal static ClientSession CreateSession(ClientGame game, IClientConnection connection,
        InitialWorldStatePacket initial, double now)
    {
        var session = new ClientSession(connection, game.World, initial, now);
        typeof(ClientGame).GetProperty(nameof(ClientGame.Session), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game, session);
        return session;
    }

    [Fact]
    public void PlayHeartbeatsDoNotAdvanceTheInitialWorldSequence()
    {
        var connection = new InMemoryConnection();
        var game = CreateGame();
        var initial = new InitialWorldStatePacket(0, 1, 0.05, [new(1, default)], 0);
        connection.Publish(new ClientboundHeartbeatPacket());
        connection.Publish(initial);
        connection.Publish(new ClientboundHeartbeatPacket());
        connection.Publish(new InitialWorldCompletePacket());
        var update = new WorldUpdatePacket(1, [new(1, default)], []);
        connection.Publish(update);

        Assert.Same(initial, LoadInitialWorld(game, connection));
        Assert.True(connection.TryReceive(out var pending));
        Assert.Same(update, pending);
        game.World.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisconnectPreservesReasonBeforeOrAfterInitialMetadata(bool receivedMetadata)
    {
        var connection = new InMemoryConnection();
        var game = CreateGame();
        if (receivedMetadata)
        {
            var playerNetworkId = 1u;
            connection.Publish(
                new InitialWorldStatePacket(0, playerNetworkId, 0.05, [new(playerNetworkId, default)], 1));
        }

        var reason = "Initial world loading was stopped.";
        connection.Publish(new DisconnectPacket(reason));

        var error = Assert.Throws<ConnectionClosedException>(() => LoadInitialWorld(game, connection));

        Assert.Equal(reason, error.Message);
        if (receivedMetadata)
            game.World.Destroy();
    }
}