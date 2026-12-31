using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.UI;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Tests.Client.UI.Huds;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class HudRegistrationTests
{
    [Fact]
    public void EmptyRegistryInitializesWithEmptyHudRoot()
    {
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        try
        {
            manager.Initialize(definitions);

            Assert.Empty(HudRoot(manager).Children);
            var missing = ResourceKey.Create("pangu", "missing");
            Assert.Throws<KeyNotFoundException>(() => manager.Get(missing));
            Assert.False(manager.TryGet(missing, out var hud));
            Assert.Null(hud);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void FactoryCannotReenterManagerLifecycleOperations()
    {
        var manager = new UIManager();
        var scene = new GameMenu(new Panel());
        manager.Open(scene);
        var key = ResourceKey.Create("test", "hud");
        var calls = 0;
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(key, new HudDefinition(() =>
        {
            calls++;
            Assert.Throws<InvalidOperationException>(() => manager.InitializeHud(definitions));
            Assert.Throws<InvalidOperationException>(() => manager.Open(new GameMenu()));
            Assert.Throws<InvalidOperationException>(manager.Close);
            Assert.Throws<InvalidOperationException>(manager.Destroy);
            Assert.Throws<InvalidOperationException>(manager.Update);
            Assert.Throws<InvalidOperationException>(() => manager.UpdateFrame(new Size(10, 10), 0));
            Assert.Throws<InvalidOperationException>(() => manager.AppendDrawCommands(new DrawCommandList()));
            return new RecordingHud();
        }));
        definitions.Freeze();

        try
        {
            manager.InitializeHud(definitions);

            Assert.Equal(1, calls);
            Assert.Same(scene, manager.CurrentMenu);
            Assert.IsType<RecordingHud>(manager.Hud.Get(key));
            manager.Update();
            manager.UpdateFrame(new Size(10, 10), 0);
            Assert.True(scene.Content!.IsArrangeValid);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    public void QueriesAfterCloseThrowInvalidOperation()
    {
        var key = ResourceKey.Create("test", "hud");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(key, new HudDefinition(static () => new RecordingHud()));
        definitions.Freeze();
        var manager = new HudManager(new Surface());
        manager.Initialize(definitions);

        manager.Close();

        Assert.Throws<InvalidOperationException>(() => manager.Get(key));
        Assert.Throws<InvalidOperationException>(() => manager.TryGet(key, out _));
    }

    [Fact]
    public void UnfrozenRegistryIsRejectedWithoutBreakingInitialization()
    {
        var key = ResourceKey.Create("test", "hud");
        var component = new RecordingHud();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(key, new HudDefinition(() => component));
        var manager = new UIManager();

        try
        {
            Assert.Throws<InvalidOperationException>(() => manager.InitializeHud(definitions));
            Assert.Empty(HudRoot(manager.Hud).Children);

            definitions.Freeze();
            manager.InitializeHud(definitions);

            Assert.Same(component, manager.Hud.Get(key));
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    public void EachInitializationCreatesIndependentInstances()
    {
        var calls = 0;
        var key = ResourceKey.Create("test", "hud");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(key, new HudDefinition(() =>
        {
            calls++;
            return new RecordingHud();
        }));
        definitions.Freeze();
        var first = new HudManager(new Surface());
        first.Initialize(definitions);
        var firstHud = first.Get(key);
        Assert.True(first.TryGet(key, out var found));
        Assert.Same(firstHud, found);
        Assert.Same(firstHud.Root, Assert.Single(HudRoot(first).Children));
        Assert.Same(first.Window, firstHud.Root.Window);
        first.Close();

        var second = new HudManager(new Surface());
        try
        {
            second.Initialize(definitions);

            Assert.Equal(2, calls);
            var secondHud = second.Get(key);
            Assert.NotSame(firstHud, secondHud);
            Assert.NotSame(firstHud.Root, secondHud.Root);
            Assert.Same(secondHud.Root, Assert.Single(HudRoot(second).Children));
            Assert.Same(second.Window, secondHud.Root.Window);
        }
        finally
        {
            second.Close();
        }
    }

    [Fact]
    public void NullFactoryResultFailsInitializationWithEntryKey()
    {
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "null"), new HudDefinition(() => null!));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        var error = Assert.Throws<InvalidOperationException>(() => manager.Initialize(definitions));

        Assert.Contains("test:null", error.Message);
        Assert.Empty(HudRoot(manager).Children);
        manager.Close();
    }

    [Fact]
    public void DuplicateFactoryInstanceFailsInitialization()
    {
        var shared = new RecordingHud();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"), new HudDefinition(() => shared));
        definitions.Register(ResourceKey.Create("test", "second"), new HudDefinition(() => shared));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        Assert.Throws<InvalidOperationException>(() => manager.Initialize(definitions));

        Assert.Equal(0, shared.DestroyCalls);
        Assert.Same(shared.Root, Assert.Single(HudRoot(manager).Children));
        manager.Close();
    }

    [Fact]
    public void AlreadyMountedRootIsRejectedWithoutStealingIt()
    {
        var parent = new Panel();
        var mounted = new Panel();
        parent.Children.Add(mounted);
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(
            ResourceKey.Create("test", "mounted"),
            new HudDefinition(() => new RecordingHud(root: mounted)));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        Assert.Throws<InvalidOperationException>(() => manager.Initialize(definitions));

        Assert.Same(parent, mounted.Parent);
        Assert.Same(mounted, Assert.Single(parent.Children));
        Assert.Empty(HudRoot(manager).Children);
        manager.Close();
    }

    [Fact]
    public void FailedInitializationPropagatesWithoutRollbackOrCallingLaterFactories()
    {
        var events = new List<string>();
        var expected = new InvalidOperationException("factory failure");
        var first = new RecordingHud(events: events, name: "first");
        var second = new RecordingHud(events: events, name: "second");
        var laterFactoryCalled = false;
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"), new HudDefinition(() => first));
        definitions.Register(ResourceKey.Create("test", "second"), new HudDefinition(() => second));
        definitions.Register(ResourceKey.Create("test", "third"), new HudDefinition(() => throw expected));
        definitions.Register(ResourceKey.Create("test", "fourth"), new HudDefinition(() =>
        {
            laterFactoryCalled = true;
            return new RecordingHud();
        }));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Initialize(definitions));

        Assert.Same(expected, actual);
        Assert.False(laterFactoryCalled);
        Assert.Empty(events);
        Assert.Equal(0, first.DestroyCalls);
        Assert.Equal(0, second.DestroyCalls);
        Assert.Equal([first.Root, second.Root], HudRoot(manager).Children);
        manager.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GameCallbacksBracketPublishedGamesRatherThanIndividualWorlds(bool corruptTransfer)
    {
        var events = new List<string>();
        var manager = new UIManager();
        var engine = ClientGameTests.CreateEngine();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(engine, manager);
        var replacement = new GameMenu();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"),
            new HudDefinition(() => new RecordingHud(events: events, name: "first")
            {
                StartedAction = game =>
                {
                    Assert.Same(game, engine.Game);
                    Assert.True(manager.IsGameActive);
                    manager.Open(replacement);
                },
                ClosingAction = game => Assert.True(game.World.Player.IsInWorld)
            }));
        definitions.Register(ResourceKey.Create("test", "second"),
            new HudDefinition(() => new RecordingHud(events: events, name: "second")));
        definitions.Freeze();
        try
        {
            manager.InitializeHud(definitions);
            ClientGameTests.RunOnClientThread(async () =>
            {
                var cancelled = new ClientGame(engine, "Alice");
                cancelled.RequestClose();
                await cancelled.RunAsync(null, []);
                Assert.Empty(events);

                var loading = new StatusMenu("加载游戏", string.Empty);
                manager.Open(loading);
                var game = new ClientGame(engine, "Player");
                var connection = new InMemoryConnection();
                connection.Publish(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
                await ClientGameTests.LoadInitialWorldAsync(game, connection);
                engine.PublishGame(game);
                Assert.Same(replacement, manager.CurrentMenu);

                connection.Publish(new InitialWorldStatePacket(1, 0, 0.05, 1, TestEntities.Player(2)));
                game.InitializeWorld(await game.ReceivePlayPacketsAsync(default));
                Assert.True(manager.IsGameActive);
                Assert.Equal(["first:start:1", "second:start:1"], events);

                var lastPlayer = game.World.Player;
                if (corruptTransfer)
                {
                    var broken = TestEntities.Player(3) with { Fields = default };
                    connection.Publish(new InitialWorldStatePacket(2, 0, 0.05, 2, broken));
                    var entry = await game.ReceivePlayPacketsAsync(default);
                    Assert.Throws<ConnectionClosedException>(() => game.EnterWorld(entry));
                    Assert.Same(lastPlayer, game.World.Player);
                }
                else
                {
                    connection.Publish(new DisconnectPacket("finished"));
                    await Assert.ThrowsAsync<ConnectionClosedException>(() => game.ReceivePlayPacketsAsync(default));
                }

                await ClientGameTests.CloseGameAsync(game);
                Assert.True(connection.IsClosed);
                Assert.False(lastPlayer.IsInWorld);
                Assert.False(manager.IsGameActive);
                Assert.Same(game, engine.Game);
            });

            Assert.Equal(["first:start:1", "second:start:1", "second:closing:2", "first:closing:2"], events);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GameNotificationsStopAtFirstComponentFailure(bool closing)
    {
        var events = new List<string>();
        var expected = new InvalidOperationException("game callback failure");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"),
            new HudDefinition(() => new RecordingHud(events: events, name: "first")));
        definitions.Register(ResourceKey.Create("test", "second"),
            new HudDefinition(() => new RecordingHud(events: events, name: "second")
            {
                StartedAction = closing ? null : _ => throw expected,
                ClosingAction = closing ? _ => throw expected : null
            }));
        definitions.Register(ResourceKey.Create("test", "third"),
            new HudDefinition(() => new RecordingHud(events: events, name: "third")));
        definitions.Freeze();
        var manager = new HudManager(new Surface());
        var game = ClientGameTests.CreateGame();
        try
        {
            manager.Initialize(definitions);
            game.InitializeWorld(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
            if (closing)
            {
                manager.GameStarted(game);
                events.Clear();
                Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => manager.GameClosing(game)));
                Assert.Equal(["third:closing:1", "second:closing:1"], events);
            }
            else
            {
                Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => manager.GameStarted(game)));
                Assert.Equal(["first:start:1", "second:start:1"], events);
            }
        }
        finally
        {
            ClientGameTests.GetWorld(game)?.Destroy();
            manager.Close();
        }
    }

    [Fact]
    public void HudUpdatesStopOutsideGamesAndResumeOnTheSameInstance()
    {
        var events = new List<string>();
        var component = new RecordingHud(events: events);
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "hud"), new HudDefinition(() => component));
        definitions.Freeze();
        var manager = new UIManager();
        manager.InitializeHud(definitions);
        try
        {
            manager.Update();
            manager.UpdateFrame(new Size(100, 100), 0);
            Assert.Empty(events);
            manager.IsGameActive = true;
            manager.Update();
            manager.UpdateFrame(new Size(100, 100), 0);
            Assert.Equal(["hud:fixed", "hud:frame:0"], events);
            events.Clear();
            manager.IsGameActive = false;
            manager.Update();
            manager.UpdateFrame(new Size(100, 100), 0);
            Assert.Empty(events);
            manager.IsGameActive = true;
            manager.Update();
            Assert.Equal(["hud:fixed"], events);
            manager.IsGameActive = false;
        }
        finally
        {
            manager.Destroy();
        }

        Assert.Equal(1, component.DestroyCalls);
    }

    [Fact]
    public void HiddenHudKeepsUpdatingAndReappearsInTheNextGame()
    {
        var updates = new List<string>();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "hud"), new HudDefinition(() =>
            new RecordingHud(new Crosshair())
            {
                FixedAction = () => updates.Add("fixed"),
                FrameAction = _ => updates.Add("frame")
            }));
        definitions.Freeze();
        var manager = new UIManager { IsGameActive = true };
        try
        {
            manager.InitializeHud(definitions);
            var game = ClientGameTests.CreateGame();
            manager.Hud.GameStarted(game);
            manager.Hud.IsVisible = false;
            manager.Update();
            manager.UpdateFrame(new Size(200, 100), 0);
            var commands = new DrawCommandList();
            manager.AppendDrawCommands(commands);
            Assert.Equal(["fixed", "frame"], updates);
            Assert.Empty(commands.OfType<FillRectangleCommand>());

            manager.Hud.GameClosing(game);
            manager.Hud.GameStarted(ClientGameTests.CreateGame());
            commands.Clear();
            manager.UpdateFrame(new Size(200, 100), 0);
            manager.AppendDrawCommands(commands);
            Assert.NotEmpty(commands.OfType<FillRectangleCommand>());
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    public void ComponentsUpdateInRegistrationOrder()
    {
        var events = new List<string>();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"),
            new HudDefinition(() => new RecordingHud(events: events, name: "first")));
        definitions.Register(ResourceKey.Create("test", "second"),
            new HudDefinition(() => new RecordingHud(events: events, name: "second")));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        try
        {
            manager.Initialize(definitions);

            manager.Update();
            manager.UpdateFrame(0.5);

            Assert.Equal(
                ["first:fixed", "second:fixed", "first:frame:0.5", "second:frame:0.5"],
                events);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void HiddenAndDetachedRootsStillReceiveUpdates()
    {
        var events = new List<string>();
        var key = ResourceKey.Create("test", "hud");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        var component = new RecordingHud(events: events);
        definitions.Register(key, new HudDefinition(() => component));
        definitions.Freeze();
        var manager = new HudManager(new Surface());

        try
        {
            manager.Initialize(definitions);
            component.Root.Visibility = Visibility.Hidden;

            manager.Update();
            manager.UpdateFrame(0);

            Assert.Contains("hud:fixed", events);
            Assert.Contains("hud:frame:0", events);

            var container = new Panel();
            container.Children.Add(component.Root);
            container.Children.Clear();
            events.Clear();

            manager.Update();
            manager.UpdateFrame(0);

            Assert.Contains("hud:fixed", events);
            Assert.Contains("hud:frame:0", events);
            Assert.Same(component, manager.Get(key));
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void DestroyInvokesComponentsInReverseOrderOnce()
    {
        var events = new List<string>();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"),
            new HudDefinition(() => new RecordingHud(events: events, name: "first")));
        definitions.Register(ResourceKey.Create("test", "second"),
            new HudDefinition(() => new RecordingHud(events: events, name: "second")));
        definitions.Register(ResourceKey.Create("test", "third"),
            new HudDefinition(() => new RecordingHud(events: events, name: "third")));
        definitions.Freeze();
        var manager = new UIManager();
        manager.InitializeHud(definitions);

        manager.Destroy();
        manager.Destroy();

        Assert.Equal(["third:destroy", "second:destroy", "first:destroy"], events);
    }

    [Fact]
    public void DestroyStopsAtFirstComponentFailure()
    {
        var events = new List<string>();
        var expected = new InvalidOperationException("destroy failure");
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"),
            new HudDefinition(() => new RecordingHud(events: events, name: "first")));
        definitions.Register(ResourceKey.Create("test", "second"), new HudDefinition(() =>
            new RecordingHud(events: events, name: "second")
            {
                DestroyAction = () => throw expected
            }));
        definitions.Register(ResourceKey.Create("test", "third"),
            new HudDefinition(() => new RecordingHud(events: events, name: "third")));
        definitions.Freeze();
        var manager = new UIManager();
        manager.InitializeHud(definitions);

        var actual = Assert.Throws<InvalidOperationException>(manager.Destroy);

        Assert.Same(expected, actual);
        Assert.Equal(["third:destroy", "second:destroy"], events);
        Assert.False(manager.Hud.Window.IsOpen);
        Assert.Equal(3, HudRoot(manager.Hud).Children.Count);
        Assert.Null(Record.Exception(() => UIToolkit.Post(static () => { })));

        var replacement = new UIManager();
        replacement.Open(new GameMenu());
        manager.Destroy();
        Assert.Throws<ObjectDisposedException>(() => manager.Open(new GameMenu()));
        Assert.Same(replacement.Surface, UIToolkit.WindowManager.Surface);
        Assert.NotNull(replacement.CurrentMenu);
        replacement.Destroy();
    }

    [Fact]
    public void ClosingKeepsGlobalPostsIncludingThoseFromDestroyCallbacks()
    {
        var events = new List<string>();
        var postError = default(Exception?);
        var backgroundError = default(Exception?);
        var manager = new UIManager();
        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "hud"), new HudDefinition(() =>
            new RecordingHud(events: events, name: "hud")
            {
                DestroyAction = () =>
                {
                    postError = Record.Exception(() => UIToolkit.Post(() => events.Add("posted")));
                    var thread = new Thread(() =>
                        backgroundError = Record.Exception(() => UIToolkit.Post(static () => { })));
                    thread.Start();
                    thread.Join();
                }
            }));
        definitions.Freeze();

        try
        {
            manager.InitializeHud(definitions);
            var posted = false;
            UIToolkit.Post(() => posted = true);

            manager.Destroy();

            Assert.False(posted);
            Assert.Null(postError);
            Assert.Null(backgroundError);
            Assert.DoesNotContain("posted", events);
            UIToolkit.Post(() => events.Add("after-destroy"));
            UIToolkit.UpdateFrame(TimeSpan.Zero);
            Assert.True(posted);
            Assert.Contains("posted", events);
            Assert.Contains("after-destroy", events);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ComponentUpdatesRejectSynchronousSceneChangesAndDestruction(bool fixedUpdate)
    {
        var events = new List<string>();
        var manager = new UIManager { IsGameActive = true };
        var scene = new GameMenu(new Panel());

        void Check()
        {
            Assert.Throws<InvalidOperationException>(() => manager.Open(new GameMenu()));
            Assert.Throws<InvalidOperationException>(manager.Close);
            Assert.Throws<InvalidOperationException>(manager.Destroy);
        }

        var definitions = new Registry<HudDefinition>(RegistryKeys.Hud);
        definitions.Register(ResourceKey.Create("test", "first"), new HudDefinition(() =>
            new RecordingHud(events: events, name: "first")
            {
                FixedAction = Check,
                FrameAction = _ => Check()
            }));
        definitions.Register(ResourceKey.Create("test", "second"),
            new HudDefinition(() => new RecordingHud(events: events, name: "second")));
        definitions.Freeze();

        try
        {
            manager.InitializeHud(definitions);
            manager.Open(scene);

            if (fixedUpdate)
                manager.Update();
            else
                manager.UpdateFrame(new Size(100, 100), 0);

            Assert.Same(scene, manager.CurrentMenu);
            string[] expected = fixedUpdate
                ? ["first:fixed", "second:fixed"]
                : ["first:frame:0", "second:frame:0"];
            Assert.Equal(expected, events);
        }
        finally
        {
            manager.Destroy();
        }
    }

    private static Panel HudRoot(HudManager manager) =>
        Assert.IsType<Panel>(manager.Window.Content);

    private sealed class RecordingHud(UIElement? root = null, List<string>? events = null, string name = "hud")
        : Hud(root ?? new Panel())
    {
        internal string Name { get; } = name;

        internal int DestroyCalls { get; private set; }

        internal Action? DestroyAction { get; init; }

        internal Action<ClientGame>? StartedAction { get; init; }

        internal Action<ClientGame>? ClosingAction { get; init; }

        internal Action? FixedAction { get; init; }

        internal Action<double>? FrameAction { get; init; }

        protected override void OnGameStarted(ClientGame game)
        {
            events?.Add($"{Name}:start:{game.World.Player.NetworkId}");
            StartedAction?.Invoke(game);
        }

        protected override void OnFixedUpdate()
        {
            events?.Add($"{Name}:fixed");
            FixedAction?.Invoke();
        }

        protected override void OnFrameUpdate(double alpha)
        {
            events?.Add(FormattableString.Invariant($"{Name}:frame:{alpha}"));
            FrameAction?.Invoke(alpha);
        }

        protected override void OnGameClosing(ClientGame game)
        {
            events?.Add($"{Name}:closing:{game.World.Player.NetworkId}");
            ClosingAction?.Invoke(game);
        }

        protected override void OnDestroy()
        {
            DestroyCalls++;
            events?.Add($"{Name}:destroy");
            DestroyAction?.Invoke();
        }
    }
}