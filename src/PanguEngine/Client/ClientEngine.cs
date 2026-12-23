using Microsoft.Extensions.Logging;
using PanguEngine.Audio;
using PanguEngine.Client.Game;
using PanguEngine.Client.Input;
using PanguEngine.Client.Rendering;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Desktop;
using PanguEngine.Desktop.Sdl;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Graphics.Vulkan;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Threading;
using PanguEngine.UI;
using PanguEngine.Windowing;
using SDL;
using Silk.NET.Maths;

namespace PanguEngine.Client;

/// <summary>
/// Client engine.
/// </summary>
public sealed class ClientEngine
{
    private readonly LaunchOptions _launchOptions;
    private EngineWorkQueue _workQueue = null!;
    private bool _shutdownRequested;
    private ClientGame? _runningGame;
    private Task? _gameTask;
    private bool _isRemoteGame;

    private ClientEngine(LaunchOptions launchOptions)
    {
        _launchOptions = launchOptions;
    }

    /// <summary>
    /// The current client engine.
    /// </summary>
    public static ClientEngine Current { get; private set; } = null!;

    /// <summary>
    /// The primary window.
    /// </summary>
    public PlatformWindow PrimaryWindow => GraphicsBackend.PrimaryWindow;

    /// <summary>
    /// The window manager.
    /// </summary>
    public PlatformWindowManager WindowManager => GraphicsBackend.WindowManager;

    /// <summary>
    /// The graphics device.
    /// </summary>
    public GraphicsDevice Device => GraphicsBackend.Device;

    /// <summary>
    /// The client loop.
    /// </summary>
    public ClientLoop Loop { get; private set; } = null!;

    /// <summary>
    /// The client audio system.
    /// </summary>
    public AudioSystem Audio { get; private set; } = null!;

    /// <summary>
    /// Gets the system clipboard for this client.
    /// </summary>
    public Clipboard Clipboard { get; private set; } = null!;

    /// <summary>
    /// Gets the platform file and folder dialog service for this client.
    /// </summary>
    public FileDialogService FileDialogs { get; private set; } = null!;

    /// <summary>
    /// Gets the client main-thread dispatcher.
    /// </summary>
    public EngineDispatcher Dispatcher { get; private set; } = null!;

    /// <summary>
    /// Gets the client UI manager.
    /// </summary>
    public UIManager Ui { get; private set; } = null!;

    /// <summary>
    /// The client input manager.
    /// </summary>
    public InputManager Input { get; private set; } = null!;

    /// <summary>
    /// Gets the current game after its first world and player are ready, or null before that and after closure.
    /// </summary>
    public ClientGame? Game { get; private set; }

    internal ClientRenderer Renderer { get; private set; } = null!;

    internal BlockModelManager BlockModelManager { get; private set; } = null!;

    /// <summary>Gets or sets the server address retained between connection pages.</summary>
    internal string ConnectionAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets the player name retained between connection pages.</summary>
    internal string ConnectionUsername { get; set; } = "Player";

    private GraphicsBackend GraphicsBackend { get; set; } = null!;

    /// <summary>
    /// Starts the client engine.
    /// </summary>
    internal static void Start(LaunchOptions launchOptions)
    {
        if (Current is not null)
            throw new InvalidOperationException("Client engine is already running.");

        Current = new ClientEngine(launchOptions);
        Current.Run();
    }

    /// <summary>Requests the client engine to shut down after outstanding native dialogs close.</summary>
    internal void RequestShutdown()
    {
        _shutdownRequested = true;
        if (_runningGame is { } game)
            RequestGameClose(game);
    }

    /// <summary>Starts a local or remote game.</summary>
    /// <param name="username">The player name, or null to use the launch username or Player.</param>
    /// <param name="address">The server to connect to, or null to start a local game.</param>
    internal void BeginGame(string? username, NetworkAddress? address)
    {
        if (_shutdownRequested || _runningGame is not null)
            return;
        username ??= _launchOptions.Username ?? "Player";
        if (address is null)
        {
            try
            {
                PlayerNames.Validate(username);
            }
            catch (InvalidDataException error)
            {
                Ui.Open(new MessageMenu("无法开始游戏", error.Message, "返回主菜单",
                    () => Ui.Open(new MainMenu(this))));
                return;
            }
        }

        _isRemoteGame = address is not null;
        var mods = Engine.ModManager.LoadedMods.Select(mod =>
            new ModVersionEntry(mod.Info.Id, mod.Info.Version.ToString())).ToArray();
        var game = new ClientGame(this);
        _runningGame = game;
        var loading = new StatusMenu("加载游戏", "正在连接");
        Ui.Open(loading);
        _gameTask = game.RunAsync(username, address, mods, loading);
    }

    internal void PublishGame(ClientGame game, IStatusDisplay? status)
    {
        Game = game;
        Ui.IsGameActive = true;
        Ui.Hud.GameStarted(game);

        if (status is not null && ReferenceEquals(Ui.CurrentMenu, status))
            Ui.Close();
        else
            UpdateGamePauseState();
    }

    /// <summary>Requests the current game to end and return to the main menu after resource closure.</summary>
    internal void EndGame()
    {
        if (_shutdownRequested || Game is not { IsPlaying: true } game)
            return;
        var status = new StatusMenu("关闭游戏", "正在关闭游戏");
        RequestGameClose(game);
        Ui.Open(status);
    }

    private void RequestGameClose(ClientGame game)
    {
        if (Game == game)
            Ui.IsGameActive = false;
        game.RequestClose();
    }

    internal void OnGameClosing(ClientGame game)
    {
        if (Game != game)
            return;

        Ui.IsGameActive = false;
        Ui.Hud.GameClosing(game);
    }

    private void Run()
    {
        var previousContext = SynchronizationContext.Current;
        _workQueue = new EngineWorkQueue();
        Dispatcher = new EngineDispatcher(_workQueue);
        SynchronizationContext.SetSynchronizationContext(new EngineSynchronizationContext(_workQueue));
        try
        {
            OnInit();

            OnRunning();
            OnShutdown();
        }
        finally
        {
            try
            {
                _workQueue.Destroy();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
    }

    private void OnInit()
    {
        Engine.Initialize(_launchOptions);
        InitializeTextServices();

        if (!SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
            throw new InvalidOperationException($"SDL video initialization failed: {SDL3.SDL_GetError()}");

        var windowMode = _launchOptions.WindowMode;
        GraphicsBackend = new VulkanBackend(
            new PlatformWindowOptions
            {
                Size = _launchOptions.WindowSize ?? new Vector2D<int>(800, 600),
                Title = _launchOptions.WindowTitle ?? "PanguEngine",
                WindowState = windowMode switch
                {
                    WindowMode.Maximized => WindowState.Maximized,
                    WindowMode.Fullscreen => WindowState.Fullscreen,
                    _ => WindowState.Normal
                },
                WindowBorder = windowMode == WindowMode.Borderless
                    ? WindowBorder.Hidden
                    : WindowBorder.Resizable
            },
            validationChecks: _launchOptions.VulkanValidation);
        if (windowMode is not (WindowMode.Maximized or WindowMode.Fullscreen))
            PrimaryWindow.CenterOnScreen();
        PrimaryWindow.Show();
        RenderServices.Initialize(
            Device,
            PrimaryWindow.Presenter.MaxFramesInFlight,
            TextServices.FontManager);
        ClientRenderServices.Initialize();
        FileDialogs = new SdlFileDialogService();
        Clipboard = new SdlClipboard();
        var monitor = PrimaryWindow.Monitor ?? throw new InvalidOperationException(
            "UI scale initialization requires a current monitor.");
        UIToolkit.Initialize(
            TextServices.FontManager,
            TextServices.TextLayoutEngine,
            Clipboard,
            Log.CreateLogger("UI"),
            monitor.ContentScale,
            3);
        Ui = new UIManager();
        Ui.InitializeHud(Engine.RegistryManager.Get<HudDefinition>(RegistryKeys.Hud));
        Input = new InputManager(
            PrimaryWindow,
            Ui,
            InputBindingMap.CreateFromRegistries(
                BuiltinRegistries.InputAction,
                BuiltinRegistries.InputContext));

        Audio = new AudioSystem(
            Engine.ResourceManager,
            BuiltinRegistries.SoundCategory,
            BuiltinRegistries.SoundEvent,
            Log.CreateLogger("Audio"));

        Loop = new ClientLoop(
            ShouldContinue,
            PumpClientEvents,
            OnUpdate,
            GraphicsBackend.Render);
        Input.RegisterHandler(BuiltinInputActions.Move, args => Game?.HandleMove(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.Look, args => Game?.HandleLook(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.Attack, args => Game?.HandleAttack(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.Use, args => Game?.HandleUse(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.Pick, args => Game?.HandlePick(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.CapturePointer,
            args => Game?.HandleCapturePointer(args) ?? InputHandling.Pass);
        Input.RegisterHandler(BuiltinInputActions.OpenChat, args => HandleOpenChat(args, string.Empty));
        Input.RegisterHandler(BuiltinInputActions.OpenCommand, args => HandleOpenChat(args, "/"));
        Input.RegisterHandler(BuiltinInputActions.TogglePause, HandleTogglePause);
        Input.RegisterHandler(BuiltinInputActions.ToggleHud, HandleToggleHud);
        Input.RegisterHandler(BuiltinInputActions.ToggleDebugInfo, HandleToggleDebugInfo);
        Ui.CurrentMenuChanged += OnCurrentMenuChanged;
        Engine.ModManager.RunClientSetup();
        BlockModelManager = new BlockModelManager(
            Engine.ResourceManager,
            BuiltinRegistries.Block,
            Device.MaxTextureDimension2D,
            Log.CreateLogger("BlockModels"));
        BlockModelManager.Load();
        Audio.Load();
        Audio.MarkReady();
        Renderer = new ClientRenderer(Device, PrimaryWindow.Presenter, Ui, BlockModelManager);
        Engine.ModManager.RunReady();
        Input.Start();

        var address = _launchOptions.ConnectAddress;
        ConnectionAddress = address?.ToString() ?? string.Empty;
        ConnectionUsername = _launchOptions.Username ?? "Player";
        if (address is not null)
            BeginGame(_launchOptions.Username ?? throw new ArgumentException("--connect requires --username."),
                address);
        else
            Ui.Open(new MainMenu(this));
    }

    private void OnRunning()
    {
        PrimaryWindow.PreRender += (_, alpha) =>
        {
            var worldAlpha = Game is { IsPlaying: true } game ? game.PrepareFrame() : 0;
            var presenter = PrimaryWindow.Presenter;
            Ui.UpdateFrame(new Size(presenter.Width, presenter.Height), alpha);
            Renderer.PrepareFrame(Game is { IsPlaying: true } current ? current : null, worldAlpha);
        };
        PrimaryWindow.Render += (_, _) => Renderer.DrawFrame(Game is { IsPlaying: true } game ? game : null);
        Loop.Run();
    }

    private void OnUpdate()
    {
        Game?.Update();
        Audio.Update();
        Ui.Update();
    }

    private void OnShutdown()
    {
        _workQueue.Destroy();

        FileDialogs.Destroy();
        if (FileDialogs.HasPendingNativeRequests)
            Engine.Logger.LogInformation("Waiting for open native file dialogs to close before shutdown.");
        while (FileDialogs.HasPendingNativeRequests)
        {
            PumpWindowEvents();
            Thread.Sleep(1);
        }

        Ui.CurrentMenuChanged -= OnCurrentMenuChanged;
        Ui.Destroy();
        Input.Destroy();
        Renderer.Destroy();
        ClientRenderServices.Shutdown();
        RenderServices.Shutdown();
        UIToolkit.Shutdown();
        Audio.Destroy();
        TextServices.Shutdown();
        Clipboard.Destroy();
        GraphicsBackend.Destroy();
        SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        SDL3.SDL_Quit();

        Engine.Shutdown();
    }

    private bool ShouldContinue()
    {
        if (WindowManager.VisibleWindows.Count == 0)
            RequestShutdown();
        return (!_shutdownRequested && WindowManager.VisibleWindows.Count > 0) ||
               _runningGame is not null || FileDialogs.HasPendingNativeRequests;
    }

    private void PumpClientEvents()
    {
        PumpWindowEvents();
        if (WindowManager.VisibleWindows.Count == 0)
            RequestShutdown();
        _workQueue.RunPending();
        if (_gameTask is { IsCompleted: true })
            CompleteGame();
    }

    private void PumpWindowEvents()
    {
        Input.BeginEventPump();
        try
        {
            WindowManager.DoEvents();
        }
        finally
        {
            Input.EndEventPump();
        }
    }

    private void CompleteGame()
    {
        _gameTask!.GetAwaiter().GetResult();
        _gameTask = null;
        var game = _runningGame!;
        var wasPublished = Game is not null;
        _runningGame = null;
        Game = null;
        if (_shutdownRequested)
            return;
        var returnToConnection = !wasPublished && _isRemoteGame;

        if (game.FailureReason is { } reason)
        {
            Engine.Logger.LogInformation("Game connection ended: {Reason}", reason);
            Ui.Open(new MessageMenu("连接已结束", reason,
                returnToConnection ? "返回连接界面" : "返回主菜单",
                returnToConnection
                    ? () => Ui.Open(new ConnectionMenu(this))
                    : () => Ui.Open(new MainMenu(this))));
        }
        else if (returnToConnection)
            Ui.Open(new ConnectionMenu(this));
        else
            Ui.Open(new MainMenu(this));
    }

    private void OnCurrentMenuChanged(GameMenu? oldMenu, GameMenu? newMenu) => UpdateGamePauseState();

    private void UpdateGamePauseState()
    {
        if (Game is { IsPlaying: true, IntegratedServer: { } server })
            server.IsPaused = Ui.CurrentMenu?.PausesGame == true;
    }

    private InputHandling HandleOpenChat(InputActionEvent args, string initialText)
    {
        if (args.Phase != InputActionPhase.Started || Game is not { IsPlaying: true } game ||
            Ui.CurrentMenu is not null || Ui.Windows.InputWindow is not null)
            return InputHandling.Pass;

        var menu = new ChatMenu(game, initialText);
        Ui.Open(menu);
        menu.FocusInput();
        return InputHandling.Handled;
    }

    private InputHandling HandleTogglePause(InputActionEvent args)
    {
        if (args.Phase != InputActionPhase.Started)
            return InputHandling.Pass;

        switch (Ui.CurrentMenu)
        {
            case MainMenu:
                return InputHandling.Handled;
            case ConnectionMenu connection:
                connection.Return();
                return InputHandling.Handled;
            case UIShowcaseMenu showcase:
                showcase.Return();
                return InputHandling.Handled;
            case StatusMenu:
                return InputHandling.Handled;
            case MessageMenu message:
                message.InvokeButtonAction();
                return InputHandling.Handled;
        }

        if (Ui.CurrentMenu is null && Game is { IsPlaying: true })
        {
            Ui.Open(new PauseMenu());
            return InputHandling.Handled;
        }

        if (Ui.CurrentMenu?.CloseOnEscape == true)
        {
            Ui.Close();
            return InputHandling.Handled;
        }

        return InputHandling.Pass;
    }

    private InputHandling HandleToggleHud(InputActionEvent args)
    {
        if (args.Phase != InputActionPhase.Started || Game is not { IsPlaying: true } || Ui.CurrentMenu is not null)
            return InputHandling.Pass;

        Ui.Hud.IsVisible = !Ui.Hud.IsVisible;
        return InputHandling.Handled;
    }

    private InputHandling HandleToggleDebugInfo(InputActionEvent args)
    {
        if (args.Phase != InputActionPhase.Started || Game is not { IsPlaying: true } || Ui.CurrentMenu is not null)
            return InputHandling.Pass;

        ((DebugInfoHud)Ui.Hud.Get(ResourceKey.Create("pangu", "debug_info"))).Toggle();
        return InputHandling.Handled;
    }

    private static void InitializeTextServices()
    {
        TextServices.Initialize();
        TextServices.FontManager.RegisterResources(Engine.ResourceManager);
        TextServices.FontManager.DefaultFont = new Font("Source Han Sans CN");
    }
}
