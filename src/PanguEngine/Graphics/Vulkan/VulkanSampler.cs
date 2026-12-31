using VKSampler = Silk.NET.Vulkan.Sampler;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>
/// Vulkan implementation of <see cref="Sampler"/>.
/// </summary>
internal sealed unsafe class VulkanSampler : Sampler
{
    private readonly SamplerValueType _valueType;
    private readonly bool _requiresLinearFiltering;

    /// <summary>
    /// The Vulkan sampler handle.
    /// </summary>
    internal VKSampler Handle { get; }

    internal VulkanSampler(VKSampler sampler, in SamplerDescription description)
    {
        Handle = sampler;
        _valueType = description.ValueType;
        _requiresLinearFiltering = description.RequiresLinearFiltering;
        Lifetime = new VulkanResourceLifetime(
            this,
            () => VulkanContext.Vk.DestroySampler(VulkanContext.Device, sampler, null),
            VulkanDeletionQueue.Enqueue);
    }

    internal VulkanResourceLifetime Lifetime { get; }

    internal void ValidateTexture(TextureFormat format, TextureFormatFeatures features)
    {
        var integer = TextureFormatInfo.Get(format).ValueType != TextureValueType.Float;
        if (integer != (_valueType == SamplerValueType.Integer))
            throw new InvalidOperationException($"A {_valueType} sampler cannot be used with '{format}'.");
        if (_requiresLinearFiltering && (features & TextureFormatFeatures.LinearFiltering) == 0)
            throw new InvalidOperationException($"Texture format '{format}' does not support linear filtering.");
    }

    /// <summary>
    /// Destroys the sampler resource.
    /// </summary>
    public override void Destroy()
    {
        VulkanContext.EnsureRenderThread();
        if (IsDestroyed) return;
        MarkDestroyed();
        Lifetime.RequestDestroy();
    }
}