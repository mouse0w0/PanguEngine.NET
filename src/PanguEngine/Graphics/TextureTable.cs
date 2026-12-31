namespace PanguEngine.Graphics;

/// <summary>Identifies the texture table index of an active registration.</summary>
/// <param name="Index">The texture index used by shaders.</param>
public readonly record struct TextureSlot(uint Index);

/// <summary>Maintains indexed texture bindings shared by graphics renderers.</summary>
/// <remarks>
/// All operations must remain on the creating render thread. Binding 0 contains
/// images sampled as floating-point values; bindings 1 and 2 provide base-level linear and nearest sampling.
/// Binding 3 provides nearest texture filtering with linear mip filtering.
/// </remarks>
public sealed class TextureTable
{
    /// <summary>The number of available texture slots.</summary>
    public const uint SlotCount = 256;

    private readonly Texture _fallbackTexture;
    private readonly TextureView _fallbackView;
    private readonly Sampler _linearSampler;
    private readonly Sampler _nearestSampler;
    private readonly Sampler _mipSampler;
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly FrameState[] _frames;
    private readonly SlotState[] _slots;
    private readonly SortedSet<uint> _freeSlots = [];
    private readonly List<DescriptorSetBinding> _pendingUpdates = [];
    private readonly List<int> _changedSlots = [];
    private bool _destroyed;

    /// <summary>Creates a texture table for one presentation frame cycle.</summary>
    /// <param name="graphicsDevice">The graphics device.</param>
    /// <param name="frameSlotCount">The number of presentation frame slots, from one through eight.</param>
    /// <exception cref="ArgumentOutOfRangeException">The frame slot count is outside the supported range.</exception>
    public TextureTable(GraphicsDevice graphicsDevice, uint frameSlotCount)
    {
        ArgumentOutOfRangeException.ThrowIfZero(frameSlotCount);
        if (frameSlotCount > Presenter.MaxFrameSlotCount)
            throw new ArgumentOutOfRangeException(nameof(frameSlotCount), "At most eight frame slots are supported.");
        AllFramesMask = (byte)((1 << (int)frameSlotCount) - 1);
        DescriptorSetLayout = graphicsDevice.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.SampledImage, ShaderStageFlags.Fragment, SlotCount),
            new DescriptorSetLayoutBinding(1, DescriptorType.Sampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(2, DescriptorType.Sampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(3, DescriptorType.Sampler, ShaderStageFlags.Fragment)
        ]));
        _fallbackTexture = graphicsDevice.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8B8A8Srgb,
            Width = 1,
            Height = 1,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
        });
        _fallbackView = graphicsDevice.CreateTextureView(
            _fallbackTexture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        _ = graphicsDevice.UploadTexture(_fallbackTexture, [255, 255, 255, 255]);
        _linearSampler = graphicsDevice.CreateSampler(CreateSamplerDescription(FilterMode.Linear));
        _nearestSampler = graphicsDevice.CreateSampler(CreateSamplerDescription(FilterMode.Nearest));
        _mipSampler = graphicsDevice.CreateSampler(new SamplerDescription(
            FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Linear,
            WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge,
            1, 0, float.MaxValue, 0));

        _frames = new FrameState[checked((int)frameSlotCount)];
        for (var frameIndex = 0; frameIndex < _frames.Length; frameIndex++)
        {
            _frames[frameIndex] = new FrameState(graphicsDevice.CreateDescriptorSet(new DescriptorSetDescription(
                DescriptorSetLayout,
                CreateInitialBindings(_fallbackView, _linearSampler, _nearestSampler, _mipSampler))));
        }

        _slots = new SlotState[checked((int)SlotCount)];
        for (var index = 0; index < _slots.Length; index++)
            _slots[index] = new SlotState(_fallbackView);
        for (uint index = 0; index < SlotCount; index++)
            _freeSlots.Add(index);
    }

    /// <summary>Gets the layout used by this table's descriptor sets.</summary>
    /// <remarks>The layout is borrowed and must not be destroyed by a renderer.</remarks>
    public DescriptorSetLayout DescriptorSetLayout { get; }

    /// <summary>Gets whether another texture view can be registered.</summary>
    public bool HasFreeSlot => _freeSlots.Count != 0;

    /// <summary>Gets the number of frame slots tracked by this table.</summary>
    public int FrameSlotCount => _frames.Length;

    internal byte AllFramesMask { get; }

    /// <summary>Registers a view without publishing it or taking ownership.</summary>
    /// <param name="view">A view compatible with floating-point sampling, retained until retirement completes.</param>
    /// <param name="slot">The allocated slot when registration succeeds.</param>
    /// <returns>Whether a free slot was available.</returns>
    public bool TryRegister(TextureView view, out TextureSlot slot)
    {
        VerifyOwnerThread();
        if (TextureFormatInfo.Get(view.Format).ValueType != TextureValueType.Float)
            throw new ArgumentException("Texture table samplers cannot read integer textures.", nameof(view));
        if (_freeSlots.Count == 0)
        {
            slot = default;
            return false;
        }

        var index = _freeSlots.Min;
        _freeSlots.Remove(index);
        var state = _slots[index];
        state.Status = SlotStatus.Active;
        state.RegisteredView = view;
        slot = new TextureSlot(index);
        return true;
    }

    /// <summary>Publishes a registered view whose uploads are ready for drawing.</summary>
    /// <param name="slot">The active slot returned by registration.</param>
    public void Publish(TextureSlot slot)
    {
        VerifyOwnerThread();
        var state = _slots[slot.Index];
        if (state.Status != SlotStatus.Active)
            throw new InvalidOperationException("Texture slot being published is not active.");
        Publish(state);
    }

    /// <summary>Retires an owned registration and releases it after safe frame reuse.</summary>
    /// <param name="slot">The active slot returned by registration.</param>
    /// <param name="release">The action that releases the view and its owned resources.</param>
    /// <remarks>
    /// Atlas region owners retire their region through its atlas instead. A pending
    /// release also runs when the table is destroyed after all GPU work has ended.
    /// </remarks>
    public void Retire(TextureSlot slot, Action release)
    {
        VerifyOwnerThread();
        var state = _slots[slot.Index];
        if (state.Status != SlotStatus.Active)
            throw new InvalidOperationException("Texture slot being retired is not active.");

        state.Status = SlotStatus.Retiring;
        state.RegisteredView = _fallbackView;
        if (!ReferenceEquals(state.View, _fallbackView))
        {
            state.View = _fallbackView;
            state.DescriptorGeneration++;
        }

        state.PendingFrames = AllFramesMask;
        state.Release = release;
    }

    /// <summary>Synchronizes a safely reused frame slot before recording its draws.</summary>
    /// <param name="frameSlot">The frame slot whose previous GPU work has finished.</param>
    /// <remarks>No recorded or pending command may still use this frame's descriptor set.</remarks>
    public void SynchronizeFrame(uint frameSlot)
    {
        VerifyOwnerThread();
        var frameIndex = checked((int)frameSlot);
        var frame = _frames[frameIndex];
        _pendingUpdates.Clear();
        _changedSlots.Clear();
        for (var slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
        {
            var slot = _slots[slotIndex];
            if (frame.AppliedDescriptorGenerations[slotIndex] == slot.DescriptorGeneration)
                continue;

            _pendingUpdates.Add(DescriptorSetBinding.SampledImage(0, (uint)slotIndex, slot.View));
            _changedSlots.Add(slotIndex);
        }

        if (_pendingUpdates.Count != 0)
        {
            frame.DescriptorSet.Update([.. _pendingUpdates]);
            foreach (var slotIndex in _changedSlots)
                frame.AppliedDescriptorGenerations[slotIndex] = _slots[slotIndex].DescriptorGeneration;
        }

        var remainingFramesMask = (byte)(byte.MaxValue ^ (1 << frameIndex));
        foreach (var slot in _slots)
        {
            if (slot.Status == SlotStatus.Retiring)
                slot.PendingFrames &= remainingFramesMask;
        }

        CompleteRetirements();
    }

    /// <summary>Synchronizes all frame slots after the host has waited for the GPU to become idle.</summary>
    /// <remarks>No recorded or pending command may still use any frame's descriptor set.</remarks>
    internal void SynchronizeIdle()
    {
        for (uint frameSlot = 0; frameSlot < _frames.Length; frameSlot++)
            SynchronizeFrame(frameSlot);
    }

    /// <summary>Gets a borrowed descriptor set for binding during this frame.</summary>
    /// <param name="frameSlot">The presentation frame slot.</param>
    /// <returns>The shared descriptor set.</returns>
    /// <remarks>Do not update or destroy this set directly.</remarks>
    public DescriptorSet GetDescriptorSet(uint frameSlot)
    {
        VerifyOwnerThread();
        return _frames[checked((int)frameSlot)].DescriptorSet;
    }

    /// <summary>Destroys an independently owned table after its GPU work has ended.</summary>
    /// <remarks>Shared service instances are destroyed by their host.</remarks>
    public void Destroy()
    {
        VerifyOwnerThread();
        if (_destroyed)
            return;
        _destroyed = true;

        for (var index = _frames.Length - 1; index >= 0; index--)
            _frames[index].DescriptorSet.Destroy();

        foreach (var slot in _slots)
        {
            if (slot.Status != SlotStatus.Retiring || slot.Release is null)
                continue;
            slot.Release();
            slot.Release = null;
        }

        _mipSampler.Destroy();
        _nearestSampler.Destroy();
        _linearSampler.Destroy();
        _fallbackView.Destroy();
        _fallbackTexture.Destroy();
        DescriptorSetLayout.Destroy();
        _freeSlots.Clear();
    }

    private void VerifyOwnerThread()
    {
        if (!ReferenceEquals(Thread.CurrentThread, _ownerThread))
            throw new InvalidOperationException("Texture table access must remain on its owner thread.");
    }

    private void CompleteRetirements()
    {
        for (uint slotIndex = 0; slotIndex < SlotCount; slotIndex++)
        {
            var slot = _slots[slotIndex];
            if (slot.Status != SlotStatus.Retiring || slot.PendingFrames != 0)
                continue;

            var release = slot.Release!;
            slot.Release = null;
            release();
            slot.Status = SlotStatus.Free;
            _freeSlots.Add(slotIndex);
        }
    }

    private static void Publish(SlotState state)
    {
        if (ReferenceEquals(state.View, state.RegisteredView))
            return;
        state.View = state.RegisteredView;
        state.DescriptorGeneration++;
    }

    private static DescriptorSetBinding[] CreateInitialBindings(
        TextureView fallbackView,
        Sampler linearSampler,
        Sampler nearestSampler,
        Sampler mipSampler)
    {
        var bindings = new DescriptorSetBinding[checked((int)SlotCount + 3)];
        for (uint index = 0; index < SlotCount; index++)
            bindings[index] = DescriptorSetBinding.SampledImage(0, index, fallbackView);
        bindings[SlotCount] = DescriptorSetBinding.SamplerDescriptor(1, linearSampler);
        bindings[SlotCount + 1] = DescriptorSetBinding.SamplerDescriptor(2, nearestSampler);
        bindings[SlotCount + 2] = DescriptorSetBinding.SamplerDescriptor(3, mipSampler);
        return bindings;
    }

    private static SamplerDescription CreateSamplerDescription(FilterMode filter) =>
        new(
            filter,
            filter,
            MipmapMode.Nearest,
            WrapMode.ClampToEdge,
            WrapMode.ClampToEdge,
            WrapMode.ClampToEdge,
            1,
            0,
            0,
            0);

    private enum SlotStatus
    {
        Free,
        Active,
        Retiring
    }

    private sealed class SlotState(TextureView view)
    {
        internal TextureView View { get; set; } = view;
        internal TextureView RegisteredView { get; set; } = view;
        internal ulong DescriptorGeneration { get; set; }
        internal SlotStatus Status { get; set; }
        internal byte PendingFrames { get; set; }
        internal Action? Release { get; set; }
    }

    private sealed class FrameState(DescriptorSet descriptorSet)
    {
        internal DescriptorSet DescriptorSet { get; } = descriptorSet;
        internal ulong[] AppliedDescriptorGenerations { get; } = new ulong[checked((int)SlotCount)];
    }
}