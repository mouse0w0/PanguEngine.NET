using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Input;
using PanguEngine.Modding;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Server;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.Client;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ClientEngineTests
{
    [Fact]
    public void MenuNavigationCreatesNewPagesAndKeepsConnectionInput()
    {
        var engine = ClientGameTests.CreateEngine();
        var ui = new UIManager();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
        engine.ConnectionAddress = "localhost:20202";
        engine.ConnectionUsername = "Alice";
        var click = typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        try
        {
            ui.Open(new MainMenu(engine));
            var main = Assert.IsType<MainMenu>(ui.CurrentScene);
            var mainPanel = Assert.Single(Assert.IsType<Panel>(main.Root).Children.OfType<StackPanel>());
            var connect = mainPanel.Children.OfType<Button>().Single(button => Equals(button.Content, "连接服务器"));
            click.Invoke(connect, null);
            var connection = Assert.IsType<ConnectionMenu>(ui.CurrentScene);
            var panel = Assert.Single(Assert.IsType<Panel>(connection.Root).Children.OfType<StackPanel>());
            var inputs = panel.Children.OfType<TextBox>().ToArray();
            Assert.Equal("localhost:20202", inputs[0].Text);
            Assert.Equal("Alice", inputs[1].Text);
            inputs[0].Text = "[::1]:25000";
            inputs[1].Text = "Bob";
            var buttons = Assert.Single(panel.Children.OfType<Grid>());
            var back = buttons.Children.OfType<Button>().Single(button => Equals(button.Content, "返回"));
            click.Invoke(back, null);
            var nextMain = Assert.IsType<MainMenu>(ui.CurrentScene);
            Assert.NotSame(main, nextMain);
            Assert.Equal("[::1]:25000", engine.ConnectionAddress);
            Assert.Equal("Bob", engine.ConnectionUsername);

            var nextPanel = Assert.Single(Assert.IsType<Panel>(nextMain.Root).Children.OfType<StackPanel>());
            click.Invoke(nextPanel.Children.OfType<Button>().Single(button => Equals(button.Content, "连接服务器")), null);
            var nextConnection = Assert.IsType<ConnectionMenu>(ui.CurrentScene);
            Assert.NotSame(connection, nextConnection);
            var nextConnectionPanel =
                Assert.Single(Assert.IsType<Panel>(nextConnection.Root).Children.OfType<StackPanel>());
            var nextInputs = nextConnectionPanel.Children.OfType<TextBox>().ToArray();
            Assert.Equal("[::1]:25000", nextInputs[0].Text);
            Assert.Equal("Bob", nextInputs[1].Text);
        }
        finally
        {
            ui.Destroy();
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void CompletedGameNavigatesByPublicationAndConnectionType(bool published, bool failed, bool remote)
    {
        var previousLogger = Engine.Logger;
        var loggerProperty = typeof(Engine).GetProperty(nameof(Engine.Logger))!;
        loggerProperty.SetValue(null, NullLogger.Instance);
        var engine = ClientGameTests.CreateEngine();
        var ui = new UIManager();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
        var game = new ClientGame(engine);
        ClientGameTests.AttachConnection(game, new InMemoryConnection());
        if (published)
        {
            game.InitializeWorld(new InitialWorldStatePacket(0, 1, 0.05, [new(1, default, 0)]));
            engine.PublishGame(game);
        }

        if (failed)
            typeof(ClientGame).GetProperty(nameof(ClientGame.FailureReason),
                BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game, "connection ended");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ClientEngine).GetField("_runningGame", flags)!.SetValue(engine, game);
        typeof(ClientEngine).GetField("_gameTask", flags)!.SetValue(engine, Task.CompletedTask);
        typeof(ClientEngine).GetField("_isRemoteGame", flags)!.SetValue(engine, remote);
        engine.ConnectionAddress = "localhost:25000";
        engine.ConnectionUsername = "Alice";
        var connectionOpens = 0;
        var mainMenuOpens = 0;
        ui.CurrentSceneChanged += (_, scene) =>
        {
            if (scene is ConnectionMenu)
            {
                Assert.Null(engine.Game);
                connectionOpens++;
            }

            if (scene is MainMenu)
            {
                Assert.Null(engine.Game);
                mainMenuOpens++;
            }
        };
        try
        {
            typeof(ClientEngine).GetMethod("CompleteGame", flags)!.Invoke(engine, null);
            Assert.Null(engine.Game);
            Assert.Null(typeof(ClientEngine).GetField("_runningGame", flags)!.GetValue(engine));
            Assert.Null(typeof(ClientEngine).GetField("_gameTask", flags)!.GetValue(engine));
            var returnToConnection = !published && remote;
            if (failed)
            {
                Assert.Equal(0, connectionOpens);
                Assert.Equal(0, mainMenuOpens);
                var message = Assert.IsType<MessageMenu>(ui.CurrentScene);
                var panel = Assert.Single(Assert.IsType<Panel>(message.Root).Children.OfType<StackPanel>());
                var back = Assert.Single(panel.Children.OfType<Button>());
                if (published)
                {
                    var escape = new InputActionEvent(BuiltinInputActions.TogglePause, BuiltinInputContexts.Ui,
                        InputActionPhase.Started, default, null);
                    var togglePause = typeof(ClientEngine).GetMethod("HandleTogglePause", flags)!;
                    Assert.Equal(InputHandling.Handled,
                        Assert.IsType<InputHandling>(togglePause.Invoke(engine, [escape])));
                }
                else
                {
                    var click = typeof(Button).GetMethod("OnClick", flags)!;
                    click.Invoke(back, null);
                }
            }

            Assert.Equal(returnToConnection ? 1 : 0, connectionOpens);
            Assert.Equal(returnToConnection ? 0 : 1, mainMenuOpens);
            if (returnToConnection)
            {
                var connection = Assert.IsType<ConnectionMenu>(ui.CurrentScene);
                var panel = Assert.Single(Assert.IsType<Panel>(connection.Root).Children.OfType<StackPanel>());
                var inputs = panel.Children.OfType<TextBox>().ToArray();
                Assert.Equal("localhost:25000", inputs[0].Text);
                Assert.Equal("Alice", inputs[1].Text);
            }
            else
                Assert.IsType<MainMenu>(ui.CurrentScene);
        }
        finally
        {
            ClientGameTests.GetWorld(game)?.Destroy();
            ui.Destroy();
            loggerProperty.SetValue(null, previousLogger);
        }
    }

    [Fact]
    public void UnpublishedGameIgnoresEscapeAndCanBeStoppedWithTheEngine()
    {
        var previousMods = Engine.ModManager;
        var managerProperty = typeof(Engine).GetProperty(nameof(Engine.ModManager))!;
        managerProperty.SetValue(null, new ModManager("unused", NullLogger.Instance));
        var ui = new UIManager();
        try
        {
            ClientGameTests.RunOnClientThread(async () =>
            {
                var engine = ClientGameTests.CreateEngine();
                typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
                var complete = typeof(ClientEngine).GetMethod("CompleteGame",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var gameTask = typeof(ClientEngine).GetField("_gameTask",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var runningGame = typeof(ClientEngine).GetField("_runningGame",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var togglePause = typeof(ClientEngine).GetMethod("HandleTogglePause",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                ClientGame? previousGame = null;
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    engine.BeginGame(null, null);
                    var game = Assert.IsType<ClientGame>(runningGame.GetValue(engine));
                    var running = Assert.IsAssignableFrom<Task>(gameTask.GetValue(engine));
                    try
                    {
                        Assert.NotSame(previousGame, game);
                        Assert.Same(Assert.IsType<ServerEngine>(game.IntegratedServer), ServerEngine.Current);
                        Assert.Null(engine.Game);
                        Assert.Throws<InvalidOperationException>(() => game.World);
                        Assert.NotNull(ClientGameTests.GetConnection(game));
                        var loading = Assert.IsType<StatusMenu>(ui.CurrentScene);
                        var escape = new InputActionEvent(BuiltinInputActions.TogglePause, BuiltinInputContexts.Ui,
                            InputActionPhase.Started, default, null);
                        Assert.Equal(InputHandling.Handled,
                            Assert.IsType<InputHandling>(togglePause.Invoke(engine, [escape])));
                        Assert.Same(loading, ui.CurrentScene);
                        Assert.False(running.IsCompleted);
                        Assert.False(game.IsPlaying);
                        engine.BeginGame("Alice", new NetworkAddress("localhost", 20202));
                        Assert.Same(game, runningGame.GetValue(engine));
                        Assert.Null(engine.Game);
                        if (attempt == 0)
                            game.RequestClose();
                        else
                            engine.RequestShutdown();
                        engine.BeginGame(null, null);
                        Assert.Same(game, runningGame.GetValue(engine));
                        Assert.Null(engine.Game);
                        await running.WaitAsync(TimeSpan.FromSeconds(3));
                    }
                    finally
                    {
                        game.RequestClose();
                        await running;
                        var scene = ui.CurrentScene;
                        complete.Invoke(engine, null);
                        if (attempt == 1)
                            Assert.Same(scene, ui.CurrentScene);
                    }

                    Assert.Null(engine.Game);
                    Assert.Null(runningGame.GetValue(engine));
                    Assert.Null(gameTask.GetValue(engine));
                    Assert.Null(ServerEngine.Current);
                    Assert.Throws<InvalidOperationException>(() => game.World);
                    if (attempt == 0)
                        Assert.IsType<MainMenu>(ui.CurrentScene);
                    else
                    {
                        var scene = ui.CurrentScene;
                        foreach (var username in new[] { "Player", "bad name" })
                        {
                            engine.BeginGame(username, null);
                            Assert.Null(runningGame.GetValue(engine));
                            Assert.Same(scene, ui.CurrentScene);
                        }

                        engine.BeginGame("Alice", new NetworkAddress("localhost", 20202));
                        Assert.Null(runningGame.GetValue(engine));
                        Assert.Same(scene, ui.CurrentScene);
                    }

                    previousGame = game;
                }
            });
        }
        finally
        {
            ui.Destroy();
            managerProperty.SetValue(null, previousMods);
        }
    }
}