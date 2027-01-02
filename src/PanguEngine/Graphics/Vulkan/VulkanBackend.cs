using PanguEngine.Windowing;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>
/// Vulkan implementation of <see cref="GraphicsBackend"/>.
/// </summary>
internal sealed class VulkanBackend : GraphicsBackend
{
    private readonly IVulkanWindowSystem _windowSystem;
    private readonly VulkanValidationChecks _validationChecks;
    private VulkanGraphicsDevice _device = null!;
    private bool _isDestroyed;

    /// <summary>Loads Vulkan on the render thread. Device selection requires the primary window's surface.</summary>
    internal VulkanBackend(IVulkanWindowSystem windowSystem, VulkanValidationChecks validationChecks)
    {
        VulkanContext.BindRenderThread();
        _windowSystem = windowSystem;
        _validationChecks = validationChecks;
        windowSystem.LoadLibrary();
    }

    /// <inheritdoc/>
    public override GraphicsDevice Device => _device;

    /// <inheritdoc/>
    // ReSharper disable once ConvertToAutoPropertyWithPrivateSetter
    public override bool IsDestroyed => _isDestroyed;

    /// <summary>Creates a presenter, selecting the shared device and queues from the primary surface.</summary>
    internal Presenter CreatePresenter(PlatformWindow window, bool vSync)
    {
        VulkanContext.EnsureRenderThread();
        if (window.IsPrimary)
            VulkanContext.InitializeInstance(_windowSystem.GetInstanceExtensions(), _validationChecks);

        var surface = _windowSystem.CreateSurface(VulkanContext.VkInstance, window);
        if (window.IsPrimary)
        {
            VulkanContext.InitializeDevice(surface);
            VulkanAllocator.Initialize();
            VulkanUploader.Initialize();
            _device = new VulkanGraphicsDevice();
        }

        return new VulkanPresenter(window, _windowSystem, surface, vSync);
    }

    /// <inheritdoc/>
    internal override void PumpUploads() => VulkanUploader.Pump();

    /// <inheritdoc/>
    internal override void CollectDeferredReleases() => VulkanDeletionQueue.Collect();

    /// <inheritdoc/>
    internal override void Destroy()
    {
        VulkanContext.EnsureRenderThread();
        if (_isDestroyed) return;
        _isDestroyed = true;

        VulkanUploader.Destroy();
        VulkanDeletionQueue.Drain();
        VulkanAllocator.Destroy();
        VulkanContext.Destroy();
        _windowSystem.UnloadLibrary();
    }
}