using PanguEngine.Audio;
using PanguEngine.Desktop;
using PanguEngine.Desktop.Sdl;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Vulkan;
using PanguEngine.Graphics.Vulkan.Sdl;
using PanguEngine.Registries;
using PanguEngine.Windowing;
using Silk.NET.Maths;

namespace PanguEngine.Client.Tests;

/// <summary>
/// Runs a backend-independent graphics test scene.
/// </summary>
public sealed class ClientTestApp
{
    private readonly IClientTestScene _scene;
    private readonly VulkanValidationChecks _validationChecks;
    private DesktopBackend _desktop = null!;
    private GraphicsBackend _graphics = null!;
    private AudioSystem? _audio;

    private ClientTestApp(IClientTestScene scene, VulkanValidationChecks validationChecks)
    {
        _scene = scene;
        _validationChecks = validationChecks;
    }

    /// <summary>
    /// Gets the current running test application.
    /// </summary>
    public static ClientTestApp Current { get; private set; } = null!;

    /// <summary>
    /// Gets the manager for the scene's native windows.
    /// </summary>
    public PlatformWindowManager Windows { get; private set; } = null!;

    /// <summary>
    /// Gets the primary window.
    /// </summary>
    public PlatformWindow Window { get; private set; } = null!;

    /// <summary>
    /// Gets the graphics device.
    /// </summary>
    public GraphicsDevice Device => _graphics.Device;

    /// <summary>Gets the desktop clipboard shared with the running scene.</summary>
    public Clipboard Clipboard => _desktop.Clipboard;

    /// <summary>
    /// Gets the audio system when the scene requires audio.
    /// </summary>
    public AudioSystem Audio => _audio!;

    /// <summary>
    /// Initializes, runs, and shuts down the test application with the given scene.
    /// </summary>
    /// <param name="scene">The scene to run.</param>
    /// <param name="validationChecks">The Vulkan validation checks enabled for the scene.</param>
    public static void Run(IClientTestScene scene,
        VulkanValidationChecks validationChecks = VulkanValidationChecks.Core)
    {
        Current = new ClientTestApp(scene, validationChecks);
        Current.RunInternal();
    }

    private void RunInternal()
    {
        Initialize();
        try
        {
            RunLoop();
        }
        finally
        {
            Shutdown();
        }
    }

    private void Initialize()
    {
        _scene.ConfigureBeforeEngineInitialize();
        Engine.Initialize();

        var options = new PlatformWindowOptions
        {
            Size = new Vector2D<int>(800, 600),
            Title = _scene.Name
        };
        var desktop = new SdlBackend(SdlVulkanWindowSystem.WindowFlags);
        var graphics = new VulkanBackend(new SdlVulkanWindowSystem(), _validationChecks);
        var windows = new PlatformWindowManager(options, desktop.CreateWindow, graphics.CreatePresenter, desktop.Wake);
        _desktop = desktop;
        Windows = windows;
        _graphics = graphics;

        Window = Windows.PrimaryWindow;
        Window.CenterOnScreen();
        Window.Show();
        if (_scene.RequiresAudio)
        {
            _audio = new AudioSystem(
                Engine.ResourceManager,
                BuiltinRegistries.SoundCategory,
                BuiltinRegistries.SoundEvent,
                Log.CreateLogger("AudioTests"));
            _audio.Load();
            _audio.MarkReady();
        }

        _scene.Initialize(Window);
    }

    private void RunLoop()
    {
        var updates = new ClientEngine.FixedUpdateTiming(ClientEngine.GetTimeMilliseconds());
        while (Windows.VisibleWindows.Count > 0)
        {
            if (_desktop.PumpEvents())
                Windows.HideAll();
            if (updates.TryAdvance(ClientEngine.GetTimeMilliseconds()))
                _audio?.Update();

            ClientEngine.RenderFrame(Windows, _graphics, updates);
            if (Windows.VisibleWindows.Count == 0)
                break;

            ClientEngine.WaitForEvents(_desktop, Windows, updates.NextTime);
        }
    }

    private void Shutdown()
    {
        _desktop.FileDialogs.Destroy();
        Device.WaitIdle();
        _scene.Destroy();
        _audio?.Destroy();
        Windows.Destroy();
        _graphics.Destroy();
        _desktop.Destroy();

        Engine.Shutdown();
    }
}