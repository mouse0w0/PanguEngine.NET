using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Audio;
using PanguEngine.Audio.Backend;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Input;
using PanguEngine.Modding;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Resources;
using PanguEngine.Server;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.Client.Input;
using PanguEngine.Tests.UI;
using PanguEngine.Tests.Windowing;
using PanguEngine.Tests.World.Entities;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.Client;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest(loadFont: true)]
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
        try
        {
            ui.Open(new MainMenu(engine));
            var main = Assert.IsType<MainMenu>(ui.CurrentMenu);
            ActivateButton(ui, main, "连接服务器");
            var connection = Assert.IsType<ConnectionMenu>(ui.CurrentMenu);
            var inputs = MenuElements(connection.Content!).OfType<TextBox>().ToArray();
            Assert.Single(inputs, input => input.Text == "localhost:20202").Text = "[::1]:25000";
            Assert.Single(inputs, input => input.Text == "Alice").Text = "Bob";
            ActivateButton(ui, connection, "返回");
            var nextMain = Assert.IsType<MainMenu>(ui.CurrentMenu);
            Assert.NotSame(main, nextMain);
            Assert.Equal("[::1]:25000", engine.ConnectionAddress);
            Assert.Equal("Bob", engine.ConnectionUsername);

            ActivateButton(ui, nextMain, "连接服务器");
            var nextConnection = Assert.IsType<ConnectionMenu>(ui.CurrentMenu);
            Assert.NotSame(connection, nextConnection);
            var nextInputs = MenuElements(nextConnection.Content!).OfType<TextBox>().ToArray();
            Assert.Contains(nextInputs, input => input.Text == "[::1]:25000");
            Assert.Contains(nextInputs, input => input.Text == "Bob");
        }
        finally
        {
            ui.Destroy();
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void PublishedGameFollowsMenuPausePolicyUntilCloseIsRequested(bool replaceLoading, bool shutdown,
        bool remote)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var engine = ClientGameTests.CreateEngine();
        var ui = new UIManager();
        var input = new InputManager(new TestWindow(), ui, InputBindingMapTests.CreateMap());
        using var resources = new ResourceManager([]);
        var audio = new AudioSystem(resources, BuiltinRegistries.SoundCategory, BuiltinRegistries.SoundEvent,
            NullLogger.Instance, new NullAudioBackend());
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Audio))!.SetValue(engine, audio);
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Input))!.SetValue(engine, input);
        var update = typeof(ClientEngine).GetMethod("OnUpdate", flags)!;
        var menuChanged = typeof(ClientEngine).GetMethod("OnCurrentMenuChanged", flags)!;
        ui.CurrentMenuChanged += (previous, current) => menuChanged.Invoke(engine, [previous, current]);
        var game = new ClientGame(engine, "Player");
        var loading = new StatusMenu("加载游戏", string.Empty);
        ui.Open(loading);
        game.InitializeWorld(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(0)), loading);
        var ticks = 0;
        var replica = game.World.Entities.Spawn(EntityManagerTests.ProbeType.Create(), 1);
        replica.ClientTick = () => ticks++;
        var server = remote ? null : new ServerEngine(false) { IsPaused = !replaceLoading };
        typeof(ClientGame).GetProperty(nameof(ClientGame.IntegratedServer), flags)!.SetValue(game, server);
        typeof(ClientEngine).GetField("_runningGame", flags)!.SetValue(engine, game);
        game.ActivateWorldInput(0);
        try
        {
            if (replaceLoading)
                ui.Open(new PauseMenu());

            engine.PublishGame(game);

            Assert.True(ui.IsGameActive);
            if (server is not null)
                Assert.Equal(replaceLoading, server.IsPaused);
            if (!replaceLoading)
                Assert.Same(loading, ui.CurrentMenu);
            game.ApplyWorldUpdate(new WorldUpdatePacket(0, [], [], [], []), 0);
            game.OnEntryFrameEnded(loading, presented: true);
            if (replaceLoading)
                Assert.IsType<PauseMenu>(ui.CurrentMenu);
            else
            {
                Assert.Null(ui.CurrentMenu);
                ui.Open(new PauseMenu());
                if (server is not null)
                    Assert.True(server.IsPaused);
            }

            update.Invoke(engine, null);
            Assert.Equal(remote ? 1 : 0, ticks);
            ui.Open(new ChatMenu(game, string.Empty));
            if (server is not null)
                Assert.False(server.IsPaused);
            update.Invoke(engine, null);
            Assert.Equal(remote ? 2 : 1, ticks);
            ui.Open(new PauseMenu());

            if (shutdown)
                engine.RequestShutdown();
            else
                engine.EndGame();

            Assert.False(ui.IsGameActive);
            Assert.False(game.IsPlaying);
            Assert.Same(game, engine.Game);
            if (!shutdown)
                Assert.IsType<StatusMenu>(ui.CurrentMenu);
            ui.Close();
            if (server is not null)
                Assert.True(server.IsPaused);
            update.Invoke(engine, null);
            Assert.Equal(remote ? 2 : 1, ticks);
        }
        finally
        {
            game.DeactivateWorldInput();
            game.World.Destroy();
            ui.Destroy();
            input.Destroy();
            audio.Destroy();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnteringAnotherWorldResumesHostPauseAndOnlyTheLatestEntryCanRestoreInput(bool close)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var engine = ClientGameTests.CreateEngine();
        var ui = new UIManager();
        var input = new InputManager(new TestWindow(), ui, InputBindingMapTests.CreateMap());
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, ui);
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Input))!.SetValue(engine, input);
        var menuChanged = typeof(ClientEngine).GetMethod("OnCurrentMenuChanged", flags)!;
        ui.CurrentMenuChanged += (previous, current) => menuChanged.Invoke(engine, [previous, current]);
        var game = new ClientGame(engine, "Player");
        var server = new ServerEngine(false);
        typeof(ClientGame).GetProperty(nameof(ClientGame.IntegratedServer), flags)!.SetValue(game, server);
        ClientGameTests.AttachConnection(game, new InMemoryConnection());
        game.InitializeWorld(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
        game.ActivateWorldInput(0);
        engine.PublishGame(game);
        try
        {
            ui.Open(new PauseMenu());
            Assert.True(server.IsPaused);
            game.InitializeWorld(new InitialWorldStatePacket(1, 1, 0.05, 1, TestEntities.Player(1)));
            game.ActivateWorldInput(1);
            Assert.False(server.IsPaused);
            var prior = Assert.IsType<StatusMenu>(ui.CurrentMenu);
            game.ApplyWorldUpdate(new WorldUpdatePacket(1, [], [], [], []), 0);
            Assert.True(game.HasEntryData);
            game.InitializeWorld(new InitialWorldStatePacket(0, 2, 0.05, 2, TestEntities.Player(1)));
            game.ActivateWorldInput(2);
            var current = Assert.IsType<StatusMenu>(ui.CurrentMenu);
            game.OnEntryFrameEnded(prior, presented: true);
            Assert.Same(current, ui.CurrentMenu);
            Assert.False(game.HasEntryData);
            Assert.False(game.TrySubmitFullInput());
            if (close)
                engine.EndGame();
            else
            {
                game.ApplyWorldUpdate(new WorldUpdatePacket(2, [], [], [], []), 0);
                game.OnEntryFrameEnded(current, presented: true);
            }

            Assert.False(game.IsEnteringWorld);
            Assert.Equal(!close, game.TrySubmitFullInput());
        }
        finally
        {
            game.DeactivateWorldInput();
            game.World.Destroy();
            ui.Destroy();
            input.Destroy();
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
        var game = new ClientGame(engine, "Player");
        ClientGameTests.AttachConnection(game, new InMemoryConnection());
        if (published)
        {
            game.InitializeWorld(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
            engine.PublishGame(game);
            engine.OnGameClosing(game);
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
        ui.CurrentMenuChanged += (_, scene) =>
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
            var returnToConnection = !published && remote;
            if (failed)
            {
                Assert.Equal(0, connectionOpens);
                Assert.Equal(0, mainMenuOpens);
                var message = Assert.IsType<MessageMenu>(ui.CurrentMenu);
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
                    ActivateButton(ui, message, returnToConnection ? "返回连接界面" : "返回主菜单");
                }
            }

            Assert.Equal(returnToConnection ? 1 : 0, connectionOpens);
            Assert.Equal(returnToConnection ? 0 : 1, mainMenuOpens);
            if (returnToConnection)
            {
                var connection = Assert.IsType<ConnectionMenu>(ui.CurrentMenu);
                var inputs = MenuElements(connection.Content!).OfType<TextBox>().ToArray();
                Assert.Contains(inputs, input => input.Text == "localhost:25000");
                Assert.Contains(inputs, input => input.Text == "Alice");
            }
            else
                Assert.IsType<MainMenu>(ui.CurrentMenu);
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
                        var loading = Assert.IsType<StatusMenu>(ui.CurrentMenu);
                        var escape = new InputActionEvent(BuiltinInputActions.TogglePause, BuiltinInputContexts.Ui,
                            InputActionPhase.Started, default, null);
                        Assert.Equal(InputHandling.Handled,
                            Assert.IsType<InputHandling>(togglePause.Invoke(engine, [escape])));
                        Assert.Same(loading, ui.CurrentMenu);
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
                        var scene = ui.CurrentMenu;
                        complete.Invoke(engine, null);
                        if (attempt == 1)
                            Assert.Same(scene, ui.CurrentMenu);
                    }

                    Assert.Null(engine.Game);
                    Assert.Null(runningGame.GetValue(engine));
                    Assert.Null(gameTask.GetValue(engine));
                    Assert.Null(ServerEngine.Current);
                    Assert.Throws<InvalidOperationException>(() => game.World);
                    if (attempt == 0)
                        Assert.IsType<MainMenu>(ui.CurrentMenu);
                    else
                    {
                        var scene = ui.CurrentMenu;
                        foreach (var username in new[] { "Player", "bad name" })
                        {
                            engine.BeginGame(username, null);
                            Assert.Null(runningGame.GetValue(engine));
                            Assert.Same(scene, ui.CurrentMenu);
                        }

                        engine.BeginGame("Alice", new NetworkAddress("localhost", 20202));
                        Assert.Null(runningGame.GetValue(engine));
                        Assert.Same(scene, ui.CurrentMenu);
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

    private static void ActivateButton(UIManager ui, GameMenu menu, string label)
    {
        var button = MenuElements(menu.Content!).OfType<Button>().Single(item => Equals(item.Content, label));
        Assert.True(button.Focus());
        ui.Windows.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        ui.Windows.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
    }

    private static IEnumerable<UIElement> MenuElements(UIElement element)
    {
        yield return element;
        if (element is Container container)
            foreach (var child in container.ReadOnlyChildren)
            foreach (var descendant in MenuElements(child))
                yield return descendant;
    }
}