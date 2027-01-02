using System.Diagnostics.CodeAnalysis;
using PanguEngine.Windowing;
using Silk.NET.Vulkan;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>
/// Vulkan implementation of <see cref="Presenter"/>.
/// </summary>
internal sealed unsafe partial class VulkanPresenter : Presenter
{
    private readonly PlatformWindow _window;
    private readonly IVulkanWindowSystem _windowSystem;
    private readonly VulkanFrameContext[] _frameContexts;
    private VulkanFrame? _currentFrame;
    private uint _frameSlot;
    private ulong _nextFrameNumber;
    private bool _vsync;
    private bool _destroyed;
    private bool _faulted;

    /// <summary>Creates a presenter that owns the supplied surface for the lifetime of the window.</summary>
    internal VulkanPresenter(PlatformWindow window, IVulkanWindowSystem windowSystem,
        SurfaceKHR surface, bool vSync)
    {
        _window = window;
        _windowSystem = windowSystem;
        Surface = surface;
        _vsync = vSync;
        InitializeSwapchain();
        _frameContexts = new VulkanFrameContext[VulkanContext.MaxFramesInFlight];

        var createdCount = 0;
        try
        {
            for (; createdCount < _frameContexts.Length; createdCount++)
                _frameContexts[createdCount] = new VulkanFrameContext();
        }
        catch
        {
            for (var i = 0; i < createdCount; i++)
                _frameContexts[i].Destroy();
            throw;
        }

        window.Resize += OnResize;
        window.FramebufferResize += OnFramebufferResize;
    }

    /// <inheritdoc/>
    // ReSharper disable once ConvertToAutoPropertyWithPrivateSetter
    public override bool IsDestroyed => _destroyed;

    /// <inheritdoc/>
    public override uint Width => Extent.Width;

    /// <inheritdoc/>
    public override uint Height => Extent.Height;

    /// <inheritdoc/>
    public override TextureFormat ColorFormat => VulkanMapping.FromVulkanFormat(ImageFormat);

    /// <inheritdoc/>
    public override uint MaxFramesInFlight => VulkanContext.MaxFramesInFlight;

    /// <inheritdoc/>
    internal override bool VSync
    {
        get => _vsync;
        set
        {
            if (_vsync == value)
                return;

            _vsync = value;
            if (IsDestroyed)
                return;
            VulkanContext.EnsureRenderThread();
            if (_swapchain.Handle != 0)
                RecreateSwapchain();
        }
    }

    private SurfaceKHR Surface { get; }

    /// <inheritdoc/>
    public override Frame BeginFrame()
    {
        if (TryBeginFrame(out var frame))
            return frame;

        throw new InvalidOperationException("Failed to acquire a renderable swapchain image after recreation.");
    }

    /// <inheritdoc/>
    public override bool TryBeginFrame([MaybeNullWhen(false)] out Frame frame)
    {
        VulkanContext.EnsureRenderThread();
        EnsureUsable();
        if (_currentFrame != null)
            throw new InvalidOperationException("A graphics frame is already active.");

        frame = null;
        var context = _frameContexts[_frameSlot];

        try
        {
            context.WaitForReuse();

            var result = AcquireNextImage(context.ImageAvailableSemaphore, out var imageIndex);
            if (result == Result.ErrorOutOfDateKhr)
            {
                if (!_window.IsVisible)
                    return false;
                result = AcquireNextImage(context.ImageAvailableSemaphore, out imageIndex);
            }

            if (result == Result.ErrorOutOfDateKhr)
                return false;

            context.ResetCommands();

            var vulkanFrame = new VulkanFrame(
                _nextFrameNumber++,
                _frameSlot,
                imageIndex,
                Extent.Width,
                Extent.Height,
                ColorOutputs[imageIndex]!,
                context);

            _currentFrame = vulkanFrame;
            frame = vulkanFrame;
            return true;
        }
        catch
        {
            _faulted = true;
            throw;
        }
    }

    /// <inheritdoc/>
    public override void EndFrame(Frame frame) => TryEndFrame(frame);

    /// <inheritdoc/>
    internal override bool TryEndFrame(Frame frame)
    {
        VulkanContext.EnsureRenderThread();
        EnsureUsable();

        var vulkanFrame = frame as VulkanFrame
                          ?? throw new InvalidOperationException(
                              "Graphics frame was not created by the Vulkan backend.");

        if (!ReferenceEquals(vulkanFrame, _currentFrame) || !vulkanFrame.IsValid)
            throw new InvalidOperationException("Graphics frame is not the active frame for this presenter.");

        var context = vulkanFrame.FrameContext;

        try
        {
            vulkanFrame.VulkanCommandList.CompleteForSubmit();

            var renderFinishedSemaphore = GetRenderFinishedSemaphore(vulkanFrame.ImageIndex);
            var timelineValue = VulkanContext.NextGlobalTimelineValue();

            context.ResetFenceForSubmit();
            Submit(context, renderFinishedSemaphore, timelineValue);
            context.MarkSubmitted();
            vulkanFrame.VulkanCommandList.PublishSubmission(timelineValue);
            var presented = TryPresentImage(vulkanFrame.ImageIndex, renderFinishedSemaphore);

            if (!vulkanFrame.VulkanColorOutput.IsDestroyed)
                vulkanFrame.VulkanColorOutput.VulkanTexture.ResetLayout();

            _frameSlot = (_frameSlot + 1) % VulkanContext.MaxFramesInFlight;
            return presented;
        }
        catch
        {
            _faulted = true;
            throw;
        }
        finally
        {
            vulkanFrame.Invalidate();
            _currentFrame = null;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Vulkan considers resources no longer in use when the device wait reports device loss.</remarks>
    internal override void Destroy()
    {
        VulkanContext.EnsureRenderThread();
        if (_destroyed)
            return;

        _window.Resize -= OnResize;
        _window.FramebufferResize -= OnFramebufferResize;
        var waitResult = VulkanContext.Vk.DeviceWaitIdle(VulkanContext.Device);
        if (waitResult is not (Result.Success or Result.ErrorDeviceLost))
            throw new InvalidOperationException(
                $"Failed to wait for the Vulkan device during presenter destruction: {waitResult}.");

        _currentFrame?.Invalidate();
        _currentFrame = null;

        foreach (var context in _frameContexts)
            context.Destroy();

        DestroyRenderFinishedSemaphores();
        DestroyImageViews();
        DestroySwapchain();
        _windowSystem.DestroySurface(VulkanContext.VkInstance, Surface);
        _destroyed = true;
    }

    private void OnResize(PlatformWindow window, ResizeEventArgs args) => _framebufferResized = true;

    private void OnFramebufferResize(PlatformWindow window, FramebufferResizeEventArgs args) =>
        _framebufferResized = true;

    private static void Submit(
        VulkanFrameContext context,
        Semaphore renderFinishedSemaphore,
        ulong timelineValue)
    {
        var commandBuffer = context.CommandBuffer;
        var waitSemaphores = stackalloc[] { context.ImageAvailableSemaphore };
        var waitStages = stackalloc[] { PipelineStageFlags.AllCommandsBit };
        var signalSemaphores = stackalloc[]
            { renderFinishedSemaphore, VulkanContext.GlobalTimelineSemaphore };

        var signalValues = stackalloc[] { 0UL, timelineValue };

        TimelineSemaphoreSubmitInfo timelineSubmitInfo = new()
        {
            SType = StructureType.TimelineSemaphoreSubmitInfo,
            SignalSemaphoreValueCount = 2,
            PSignalSemaphoreValues = signalValues
        };

        SubmitInfo submitInfo = new()
        {
            SType = StructureType.SubmitInfo,
            PNext = &timelineSubmitInfo,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = waitSemaphores,
            PWaitDstStageMask = waitStages,
            CommandBufferCount = 1,
            PCommandBuffers = &commandBuffer,
            SignalSemaphoreCount = 2,
            PSignalSemaphores = signalSemaphores
        };

        if (VulkanContext.Vk.QueueSubmit(VulkanContext.GraphicsQueue, 1, in submitInfo, context.Fence) !=
            Result.Success)
            throw new InvalidOperationException("Failed to submit draw command buffer.");
    }

    /// <summary>
    /// Ensures this presenter can begin or end a frame.
    /// </summary>
    private void EnsureUsable()
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        if (_faulted)
            throw new InvalidOperationException("The graphics presenter is faulted and can no longer submit frames.");
    }
}