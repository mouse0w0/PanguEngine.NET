using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics;

public sealed class TextureTableTests
{
    [Theory]
    [InlineData(0u)]
    [InlineData(9u)]
    [InlineData(64u)]
    public void UnsupportedFrameCountIsRejectedBeforeCreatingResources(uint frameSlotCount)
    {
        var device = new GraphicsTestDevice();

        Assert.Throws<ArgumentOutOfRangeException>(() => new TextureTable(device, frameSlotCount));

        Assert.Empty(device.Textures);
        Assert.Empty(device.TextureViews);
        Assert.Empty(device.Samplers);
        Assert.Empty(device.DescriptorSets);
    }

    [Fact]
    public void IntegerViewsCannotOccupyFloatSamplerSlots()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);
        var ids = device.CreateSampledView(format: TextureFormat.R32UInt);

        Assert.Throws<ArgumentException>(() => table.TryRegister(ids, out _));
        Assert.True(table.TryRegister(device.CreateSampledView(), out var slot));
        Assert.Equal(0u, slot.Index);
        table.Destroy();
    }

    [Fact]
    public void IdleSynchronizationReclaimsAFullTablesRetiredSlotBeforeAnotherFrame()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 2);
        var view = device.CreateSampledView();
        Assert.True(table.TryRegister(view, out var retiring));
        table.Publish(retiring);
        for (var index = 1; index < TextureTable.SlotCount; index++)
            Assert.True(table.TryRegister(view, out _));
        table.SynchronizeFrame(0);
        table.SynchronizeFrame(1);
        var released = false;
        table.Retire(retiring, () =>
        {
            Assert.All(device.DescriptorSets, descriptor =>
                Assert.Same(device.TextureViews[0], descriptor.Bindings[(0, retiring.Index)].TextureView));
            released = true;
        });
        Assert.False(table.TryRegister(view, out _));

        table.SynchronizeIdle();

        Assert.True(released);
        Assert.True(table.TryRegister(view, out var replacement));
        Assert.Equal(retiring, replacement);
        table.Destroy();
    }

    [Fact]
    public void ConstructorFailurePreservesExceptionWithoutDestroyingCreatedResources()
    {
        var expected = new InvalidOperationException("fallback upload failed");
        var device = new GraphicsTestDevice { UploadException = expected };

        var actual = Assert.Throws<InvalidOperationException>(() =>
            new TextureTable(device, 1));

        Assert.Same(expected, actual);
        Assert.False(Assert.Single(device.Textures).IsDestroyed);
        Assert.False(Assert.Single(device.TextureViews).IsDestroyed);
        Assert.Empty(device.Samplers);
        Assert.Empty(device.DescriptorSets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleaseFailureStopsLaterRetirementsAndResourceDestruction(bool destroy)
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);
        Assert.True(table.TryRegister(device.CreateSampledView(), out var first));
        Assert.True(table.TryRegister(device.CreateSampledView(), out var second));
        var expected = new InvalidOperationException("release failed");
        var laterCalls = 0;
        table.Retire(first, () => throw expected);
        table.Retire(second, () => laterCalls++);

        var actual = Assert.Throws<InvalidOperationException>(() =>
        {
            if (destroy)
                table.Destroy();
            else
                table.SynchronizeFrame(0);
        });

        Assert.Same(expected, actual);
        Assert.Equal(0, laterCalls);
        Assert.All(device.Samplers, sampler => Assert.False(sampler.IsDestroyed));
        Assert.False(device.TextureViews[0].IsDestroyed);
        Assert.False(device.Textures[0].IsDestroyed);
    }

    [Fact]
    public void ConstructorFullyInitializesEveryFrameDescriptorSet()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 2);

        Assert.Equal(2, device.DescriptorSets.Count);
        Assert.All(device.DescriptorSets, descriptorSet =>
        {
            Assert.Equal(259, descriptorSet.Description.Bindings.Length);
            var images = descriptorSet.Description.Bindings
                .Where(binding => binding.Type == DescriptorType.SampledImage)
                .ToArray();
            Assert.Equal(256, images.Length);
            Assert.Equal(Enumerable.Range(0, 256).Select(index => (uint)index),
                images.Select(binding => binding.ArrayElement));
            Assert.Single(images.Select(binding => binding.TextureView).Distinct());
            Assert.Equal(3,
                descriptorSet.Description.Bindings.Count(binding => binding.Type == DescriptorType.Sampler));
        });

        table.Destroy();
    }

    [Fact]
    public void RegisteredSlotKeepsFallbackUntilPublishedOnCurrentFrame()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 2);
        var view = device.CreateSampledView();

        Assert.True(table.TryRegister(view, out var slot));
        Assert.Equal(0u, slot.Index);
        Assert.Empty(device.DescriptorSets[0].Updates);
        Assert.Empty(device.DescriptorSets[1].Updates);

        table.SynchronizeFrame(0);

        Assert.Empty(device.DescriptorSets[0].Updates);
        Assert.Same(
            device.TextureViews[0],
            device.DescriptorSets[0].Bindings[(0, slot.Index)].TextureView);
        table.Publish(slot);
        table.SynchronizeFrame(0);

        var update = Assert.Single(Assert.Single(device.DescriptorSets[0].Updates));
        Assert.Equal((0u, 0u), (update.Binding, update.ArrayElement));
        Assert.Same(view, update.TextureView);
        Assert.Empty(device.DescriptorSets[1].Updates);
        table.Destroy();
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(3u)]
    [InlineData(8u)]
    public void RetiringSlotReturnsToPoolAfterEveryFrameUsesFallback(uint frameSlotCount)
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, frameSlotCount);
        Assert.True(table.TryRegister(device.CreateSampledView(), out var retiring));
        table.Publish(retiring);
        for (uint frameSlot = 0; frameSlot < frameSlotCount; frameSlot++)
            table.SynchronizeFrame(frameSlot);
        var releaseCount = 0;

        table.Retire(retiring, () => releaseCount++);
        for (uint frameSlot = 1; frameSlot < frameSlotCount; frameSlot++)
        {
            table.SynchronizeFrame(frameSlot);
            table.SynchronizeFrame(frameSlot);
            Assert.Equal(0, releaseCount);
        }

        Assert.Equal(0, releaseCount);
        Assert.True(table.TryRegister(device.CreateSampledView(), out var whileRetiring));
        Assert.Equal(1u, whileRetiring.Index);

        table.SynchronizeFrame(0);
        Assert.Equal(1, releaseCount);
        table.SynchronizeFrame(0);
        Assert.Equal(1, releaseCount);
        Assert.True(table.TryRegister(device.CreateSampledView(), out var reused));
        Assert.Equal(0u, reused.Index);
        table.Destroy();
    }

    [Fact]
    public void DescriptorUpdateFailureDoesNotAdvanceAppliedGeneration()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);
        Assert.True(table.TryRegister(device.CreateSampledView(), out var slot));
        table.Publish(slot);
        var expected = new InvalidOperationException("update");
        device.DescriptorUpdateException = expected;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => table.SynchronizeFrame(0)));
        device.DescriptorUpdateException = null;
        table.SynchronizeFrame(0);

        Assert.Single(device.DescriptorSets[0].Updates);
        table.Destroy();
    }

    [Fact]
    public void ResourceCapacityIncludesSlotsZeroThrough255()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 1);

        for (var index = 0; index < 256; index++)
        {
            Assert.True(table.TryRegister(device.TextureViews[0], out var slot));
            Assert.Equal((uint)index, slot.Index);
        }

        Assert.False(table.TryRegister(device.TextureViews[0], out _));
        table.Destroy();
    }

    [Fact]
    public void DescriptorDestructionStopsAtFirstFailure()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 2);
        var expected = new InvalidOperationException("descriptor destroy failed");
        device.DescriptorSets[1].DestroyException = expected;

        var actual = Assert.Throws<InvalidOperationException>(table.Destroy);

        Assert.Same(expected, actual);
        Assert.False(device.DescriptorSets[0].IsDestroyed);
        Assert.False(device.DescriptorSets[1].IsDestroyed);
        Assert.All(device.Samplers, sampler => Assert.False(sampler.IsDestroyed));
    }

    [Fact]
    public void DestroyIsIdempotentAndReleasesOwnedResources()
    {
        var device = new GraphicsTestDevice();
        var table = new TextureTable(device, 2);

        table.Destroy();
        table.Destroy();

        Assert.All(device.DescriptorSets, descriptorSet => Assert.True(descriptorSet.IsDestroyed));
        Assert.All(device.Samplers, sampler => Assert.True(sampler.IsDestroyed));
        Assert.True(device.TextureViews[0].IsDestroyed);
        Assert.True(device.Textures[0].IsDestroyed);
    }
}