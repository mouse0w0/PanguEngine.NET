using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace PanguEngine.Graphics;

/// <summary>Owns and reuses GPU rendering resources materialized from image sources.</summary>
/// <remarks>Resolve images during each draw preparation on the creating render thread.</remarks>
public sealed class ImageRenderResources
{
    private static readonly Action<ILogger, ulong, Exception?> LogImageUploadFailure = LoggerMessage.Define<ulong>(
        LogLevel.Error,
        new EventId(1, nameof(LogImageUploadFailure)),
        "Image resource {ResourceId} upload failed; subsequent draws will be skipped");

    private readonly GraphicsDevice _device;
    private readonly ILogger _logger = Log.CreateLogger<ImageRenderResources>();
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly Dictionary<ulong, IImageGpuResourceState> _states = [];
    private readonly ConditionalWeakTable<Image, ImageRegistration> _imageRegistrations = new();
    private readonly ConcurrentQueue<ulong> _finalizedIds = new();
    private readonly TextureTable _textureTable;
    private readonly ImageAtlas _imageAtlas;
    private ulong _nextId;
    private int _accepting = 1;
    private int _inFlightEnqueues;
    private bool _destroyed;

    /// <summary>Creates image resources using a borrowed texture table.</summary>
    /// <param name="device">The graphics device used to upload images.</param>
    /// <param name="textureTable">The shared texture bindings, owned by the host.</param>
    public ImageRenderResources(
        GraphicsDevice device,
        TextureTable textureTable)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _textureTable = textureTable;
        _imageAtlas = new ImageAtlas(device, _textureTable);
    }

    /// <summary>Resolves an image into a ready texture binding for this draw preparation.</summary>
    /// <param name="image">The image source retained while its binding is used.</param>
    /// <returns>A binding, or null while the image is pending, unavailable or failed.</returns>
    /// <remarks>Repeated resolutions of the same image reuse its GPU state.</remarks>
    public ImageRenderBinding? Resolve(Image image)
    {
        VerifyOwnerThread();
        ObjectDisposedException.ThrowIf(_destroyed, this);
        ArgumentNullException.ThrowIfNull(image);

        var state = ResolveImageState(image);
        if (state is null)
            return null;
        if (state.TryObserveUploadFailure(out var failure, out var firstObservation))
        {
            if (firstObservation)
                LogImageUploadFailure(_logger, state.ResourceId, failure);
            state.Retire();
            return null;
        }

        if (!state.IsUploadReady)
            return null;
        state.Publish();
        return state.Binding;
    }

    /// <summary>Processes finalized images and advances safe region reuse.</summary>
    /// <param name="frameSlot">The presentation slot whose previous GPU work has ended.</param>
    /// <remarks>The host synchronizes the borrowed texture table afterwards.</remarks>
    public void AdvanceFrame(uint frameSlot)
    {
        VerifyOwnerThread();
        ObjectDisposedException.ThrowIf(_destroyed, this);
        DrainFinalizedResourcesCore();
        _imageAtlas.AdvanceFrame(frameSlot);
    }

    /// <summary>Retires all owned image resources without destroying their texture table.</summary>
    /// <remarks>Continue advancing the table, or close it after all GPU uses have ended.</remarks>
    public void Destroy()
    {
        VerifyOwnerThread();
        if (_destroyed)
            return;

        Interlocked.Exchange(ref _accepting, 0);
        var spinWait = new SpinWait();
        while (Volatile.Read(ref _inFlightEnqueues) != 0)
            spinWait.SpinOnce();

        _destroyed = true;
        _imageRegistrations.Clear();
        foreach (var state in _states.Values)
            state.Retire();
        _states.Clear();
        _imageAtlas.Destroy();
        while (_finalizedIds.TryDequeue(out _))
        {
        }
    }

    internal void EnqueueFinalized(ulong id)
    {
        Interlocked.Increment(ref _inFlightEnqueues);
        try
        {
            if (Volatile.Read(ref _accepting) != 0)
                _finalizedIds.Enqueue(id);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightEnqueues);
        }
    }

    private IImageGpuResourceState? ResolveImageState(Image image)
    {
        if (_imageRegistrations.TryGetValue(image, out var registration))
            return _states[registration.Id];

        IImageGpuResourceState? state;
        if (image.PixelWidth <= ImageAtlas.PageSize && image.PixelHeight <= ImageAtlas.PageSize)
        {
            state = _imageAtlas.TryCreate(image);
        }
        else
        {
            state = TryCreateStandaloneImage(_device, _textureTable, image);
        }

        if (state is null)
            return null;

        try
        {
            var newRegistration = RegisterImage(image, state);
            state.ResourceId = newRegistration.Id;
            return state;
        }
        catch
        {
            state.Retire();
            throw;
        }
    }

    private ImageRegistration RegisterImage(Image image, IImageGpuResourceState state)
    {
        var id = checked(++_nextId);
        var registration = new ImageRegistration(this, id);
        _states.Add(id, state);
        try
        {
            _imageRegistrations.Add(image, registration);
            return registration;
        }
        catch
        {
            _states.Remove(id);
            throw;
        }
    }

    private static StandaloneImageState? TryCreateStandaloneImage(
        GraphicsDevice device,
        TextureTable textureTable,
        Image image)
    {
        if (!textureTable.HasFreeSlot)
            return null;

        Texture? texture = null;
        TextureView? view = null;
        try
        {
            texture = device.CreateTexture(new TextureDescription
            {
                Dimension = TextureDimension.Type2D,
                Format = TextureFormat.R8G8B8A8Srgb,
                Width = checked((uint)image.PixelWidth),
                Height = checked((uint)image.PixelHeight),
                Depth = 1,
                MipLevels = 1,
                ArrayLayers = 1,
                Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
            });
            view = device.CreateTextureView(
                texture,
                new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
            if (!textureTable.TryRegister(view, out var slot))
            {
                view.Destroy();
                texture.Destroy();
                return null;
            }

            UploadHandle? upload = null;
            Exception? uploadFailure = null;
            try
            {
                upload = device.UploadTexture(texture, image.Pixels.Span);
            }
            catch (Exception exception)
            {
                uploadFailure = exception;
            }

            return new StandaloneImageState(
                textureTable,
                texture,
                view,
                slot,
                upload,
                uploadFailure);
        }
        catch
        {
            view?.Destroy();
            texture?.Destroy();
            throw;
        }
    }

    private void DrainFinalizedResourcesCore()
    {
        while (_finalizedIds.TryDequeue(out var id))
        {
            if (!_states.Remove(id, out var state))
                continue;
            state.Retire();
        }
    }

    private void VerifyOwnerThread()
    {
        if (!ReferenceEquals(Thread.CurrentThread, _ownerThread))
            throw new InvalidOperationException("Image rendering resource access must occur on its owner thread.");
    }
}

internal interface IImageGpuResourceState
{
    ulong ResourceId { get; set; }
    bool IsUploadReady { get; }
    ImageRenderBinding Binding { get; }

    bool TryObserveUploadFailure(out Exception? failure, out bool firstObservation);
    void Publish();
    void Retire();
}

internal sealed class StandaloneImageState : IImageGpuResourceState
{
    private readonly TextureTable _textureTable;
    private readonly Texture _texture;
    private readonly TextureView _view;
    private readonly TextureSlot _slot;
    private readonly UploadHandle? _upload;
    private Exception? _uploadFailure;
    private bool _failureObserved;
    private bool _retired;

    internal StandaloneImageState(
        TextureTable textureTable,
        Texture texture,
        TextureView view,
        TextureSlot slot,
        UploadHandle? upload,
        Exception? uploadFailure)
    {
        _textureTable = textureTable;
        _texture = texture;
        _view = view;
        _slot = slot;
        _upload = upload;
        _uploadFailure = uploadFailure;
    }

    public ulong ResourceId { get; set; }
    public bool IsUploadReady => _uploadFailure is null && _upload?.IsReady == true;

    public ImageRenderBinding Binding => new(
        _slot.Index,
        _texture.Width,
        _texture.Height,
        new ImageAtlasRegion(0, 0, _texture.Width, _texture.Height));

    public bool TryObserveUploadFailure(out Exception? failure, out bool firstObservation)
    {
        if (_uploadFailure is null && _upload?.IsFaulted == true)
        {
            _uploadFailure = _upload.Exception ?? new InvalidOperationException(
                "The image upload faulted without reporting an exception.");
        }

        failure = _uploadFailure;
        firstObservation = failure is not null && !_failureObserved;
        if (firstObservation)
            _failureObserved = true;
        return failure is not null;
    }

    public void Publish() => _textureTable.Publish(_slot);

    public void Retire()
    {
        if (_retired)
            return;
        _retired = true;
        _textureTable.Retire(_slot, DestroyBacking);
    }

    private void DestroyBacking()
    {
        _view.Destroy();
        _texture.Destroy();
    }
}

internal sealed class ImageRegistration
{
    private readonly ImageRenderResources _resources;

    internal ImageRegistration(ImageRenderResources resources, ulong id)
    {
        _resources = resources;
        Id = id;
    }

    internal ulong Id { get; }

    ~ImageRegistration()
    {
        _resources.EnqueueFinalized(Id);
    }
}