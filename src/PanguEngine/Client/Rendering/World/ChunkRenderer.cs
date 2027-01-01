using System.Runtime.InteropServices;
using PanguEngine.Client.Game;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.World;
using PanguEngine.Graphics;
using PanguEngine.Maths;
using PanguEngine.Registries;
using PanguEngine.World.Chunking;
using Silk.NET.Maths;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.Client.Rendering.World;

internal sealed class ChunkRenderer
{
    private const uint ChunkPositionSizeInBytes = 16;

    private readonly GraphicsDevice _device;
    private readonly BlockModelManager _models;
    private ChunkDrawCandidates _candidates = new();
    private ChunkIndirectDrawBuilder _drawBuilder = new();
    private readonly List<IndexedIndirectDrawArguments> _commands = [];
    private readonly ChunkFrameResource[] _frameResources;
    private readonly GraphicsPipeline _prepassPipeline;
    private readonly GraphicsPipeline _pipeline;
    private readonly TextureTable _textureTable;
    private readonly DescriptorSetLayout _chunkLayout;
    private readonly Sampler _atlasSampler;
    private readonly Texture _atlasTexture;
    private readonly TextureView _atlasView;
    private readonly TextureSlot _atlasSlot;
    private readonly IReadOnlyList<UploadHandle> _sharedUploads;

    internal ChunkRenderer(
        GraphicsDevice device,
        TextureFormat colorFormat,
        TextureFormat depthStencilFormat,
        uint maxFramesInFlight,
        TextureTable textureTable,
        DescriptorSetLayout cameraLayout,
        GtaoRenderer gtao,
        ClientWorld world,
        BlockModelManager models)
    {
        _device = device;
        _models = models;
        _textureTable = textureTable;

        _chunkLayout = _device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.StorageBuffer, ShaderStageFlags.Vertex),
            new DescriptorSetLayoutBinding(1, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)
        ]));
        _atlasSampler = _device.CreateSampler(new SamplerDescription(
            FilterMode.Nearest,
            FilterMode.Nearest,
            MipmapMode.Linear,
            WrapMode.ClampToEdge,
            WrapMode.ClampToEdge,
            WrapMode.ClampToEdge,
            1,
            0,
            models.Atlas.MipLevels - 1,
            0));
        var atlas = CreateAtlasResources(models.Atlas);
        _atlasTexture = atlas.Texture;
        _atlasView = atlas.View;
        _atlasSlot = atlas.Slot;
        _sharedUploads = [.. atlas.Uploads, gtao.BlueNoiseUpload];

        _frameResources = new ChunkFrameResource[checked((int)maxFramesInFlight)];
        Shader? vertexShader = null;
        Shader? normalsShader = null;
        Shader? fragmentShader = null;
        try
        {
            Shadows = new ShadowRenderer(device, _chunkLayout, maxFramesInFlight);
            vertexShader = WorldRenderer.CreateShader(device, ShaderStage.Vertex, "world_textured.vert");
            normalsShader = WorldRenderer.CreateShader(device, ShaderStage.Fragment, "world_normals.frag");
            fragmentShader = WorldRenderer.CreateShader(device, ShaderStage.Fragment, "world_textured.frag",
                "world_lighting.glsl");
            var geometry = new GraphicsPipelineDescription
            {
                Shaders = [vertexShader, normalsShader],
                VertexInput = WorldVertex.VertexInput,
                ColorAttachmentFormats = [GtaoRenderer.NormalFormat],
                DescriptorSetLayouts = [cameraLayout, _chunkLayout],
                PushConstantRanges = [new PushConstantRangeDescription(ShaderStageFlags.Fragment, 0, 64)],
                Rasterizer = new RasterizerDescription
                {
                    CullMode = CullMode.Back,
                    FrontFace = FrontFace.CounterClockwise
                },
                DepthStencil = new DepthStencilDescription(true, true, CompareOperation.LessOrEqual,
                    false, default, default),
                DepthStencilAttachmentFormat = depthStencilFormat
            };
            _prepassPipeline = device.CreateGraphicsPipeline(geometry);
            DescriptorSetLayout[] litLayouts = [cameraLayout, _chunkLayout, Shadows.SamplingLayout];
            _pipeline = device.CreateGraphicsPipeline(geometry with
            {
                Shaders = [vertexShader, fragmentShader],
                ColorAttachmentFormats = [colorFormat],
                DescriptorSetLayouts = [.. litLayouts, gtao.VisibilityLayout],
                PushConstantRanges = [],
                DepthStencil = new DepthStencilDescription(true, false, CompareOperation.Equal,
                    false, default, default)
            });
            Transparency = new OitRenderer(device, colorFormat, depthStencilFormat, vertexShader, litLayouts,
                maxFramesInFlight);
            for (var frameIndex = 0; frameIndex < _frameResources.Length; frameIndex++)
                _frameResources[frameIndex] = CreateFrameResource();
        }
        catch
        {
            DestroyDrawResources();
            throw;
        }
        finally
        {
            fragmentShader?.Destroy();
            normalsShader?.Destroy();
            vertexShader?.Destroy();
        }

        Chunks = new WorldChunkMeshes(_device, world, _models, _sharedUploads);
    }

    internal WorldChunkMeshes Chunks { get; private set; }

    internal ShadowRenderer Shadows { get; }

    internal OitRenderer Transparency { get; }

    internal void ChangeWorld(ClientWorld world)
    {
        Chunks.Destroy();
        Shadows.ResetHistory();
        _candidates = new ChunkDrawCandidates();
        _drawBuilder = new ChunkIndirectDrawBuilder();
        foreach (var frame in _frameResources)
        {
            foreach (var draws in frame.ShadowDraws)
                draws.Ranges.Clear();
            frame.OpaqueDraws.Ranges.Clear();
            frame.TranslucentDraws.Ranges.Clear();
        }

        Chunks = new WorldChunkMeshes(_device, world, _models, _sharedUploads);
    }

    internal void PrepareDraw(uint frameSlot, Camera camera, WorldRenderState worldRenderState,
        Vector3D<double> lightDirection)
    {
        _textureTable.Publish(_atlasSlot);
        var frame = _frameResources[checked((int)frameSlot)];

        var requiredStorageCapacity = 1u;
        var casterMax = double.NegativeInfinity;
        var sunwardCorner = new Vector3D<double>(
            lightDirection.X > 0 ? Chunk.SizeX : 0,
            lightDirection.Y > 0 ? Chunk.SizeY : 0,
            lightDirection.Z > 0 ? Chunk.SizeZ : 0);
        foreach (var (position, mesh) in Chunks.Meshes)
        {
            requiredStorageCapacity = Math.Max(requiredStorageCapacity, checked(mesh.InstanceSlot + 1));
            if (mesh.Allocation.OpaqueIndexCount > 0 && mesh.IsUploaded)
            {
                var corner = ChunkOrigin(position) - worldRenderState.WorldOrigin + sunwardCorner;
                casterMax = Math.Max(casterMax, Vector3D.Dot(corner, lightDirection));
            }
        }

        EnsureStorageCapacity(frame, requiredStorageCapacity);

        var cascades = Shadows.Prepare(frameSlot, camera, lightDirection, casterMax);
        _candidates.Begin(worldRenderState.ViewProjection, cascades);
        foreach (var (chunkPosition, mesh) in Chunks.Meshes)
        {
            if (!mesh.IsUploaded)
                continue;
            var translatedWorldPosition = worldRenderState.ToTranslatedWorldPosition(ChunkOrigin(chunkPosition));
            frame.StorageBuffer.Write(
                translatedWorldPosition,
                checked((ulong)mesh.InstanceSlot * ChunkPositionSizeInBytes));
            var bounds = new Box3D<float>(
                translatedWorldPosition.X,
                translatedWorldPosition.Y,
                translatedWorldPosition.Z,
                translatedWorldPosition.X + Chunk.SizeX,
                translatedWorldPosition.Y + Chunk.SizeY,
                translatedWorldPosition.Z + Chunk.SizeZ);
            _candidates.Add(bounds, mesh);
        }

        for (var index = 0; index < ShadowCascade.Count; index++)
            PrepareIndirectDraws(frame.ShadowDraws[index], _candidates.Shadows[index]);
        PrepareIndirectDraws(frame.OpaqueDraws, _candidates.Opaque);
        PrepareIndirectDraws(frame.TranslucentDraws, _candidates.Translucent);
    }

    private static Vector3D<double> ChunkOrigin(ChunkPos position) => new(
        (double)position.X * Chunk.SizeX, (double)position.Y * Chunk.SizeY, (double)position.Z * Chunk.SizeZ);

    private void PrepareIndirectDraws(ChunkFrameDrawList draws, List<ChunkDrawCandidate> candidates)
    {
        _drawBuilder.Build(candidates, _commands, draws.Ranges);
        if (_commands.Count == 0)
            return;
        EnsureIndirectCapacity(draws, checked((uint)_commands.Count));
        draws.IndirectBuffer.Write(CollectionsMarshal.AsSpan(_commands));
    }

    internal void DrawShadow(CommandList commandList, uint frameSlot, int cascade)
    {
        var frame = _frameResources[frameSlot];
        Shadows.BindDepth(commandList, frameSlot, cascade, frame.ChunkDescriptorSet);
        DrawRanges(commandList, frame.ShadowDraws[cascade]);
    }

    internal void DrawDepthNormals(
        CommandList commandList,
        DescriptorSet cameraDescriptorSet,
        uint frameSlot,
        in Matrix4X4<float> view)
    {
        var frame = _frameResources[frameSlot];
        commandList.SetGraphicsPipeline(_prepassPipeline);
        commandList.SetDescriptorSet(0, cameraDescriptorSet);
        commandList.SetDescriptorSet(1, frame.ChunkDescriptorSet);
        commandList.SetPushConstants(ShaderStageFlags.Fragment, 0, view);
        DrawRanges(commandList, frame.OpaqueDraws);
    }

    internal void Draw(
        CommandList commandList,
        DescriptorSet cameraDescriptorSet,
        uint frameSlot,
        DescriptorSet visibility)
    {
        var frame = _frameResources[checked((int)frameSlot)];
        commandList.SetGraphicsPipeline(_pipeline);
        BindChunkData(commandList, cameraDescriptorSet, frameSlot);
        commandList.SetDescriptorSet(3, visibility);
        DrawRanges(commandList, frame.OpaqueDraws);
    }

    internal void DrawTranslucent(
        CommandList commandList,
        DescriptorSet cameraDescriptorSet,
        uint frameSlot)
    {
        var frame = _frameResources[checked((int)frameSlot)];
        commandList.SetGraphicsPipeline(Transparency.CollectionPipeline);
        BindChunkData(commandList, cameraDescriptorSet, frameSlot);
        DrawRanges(commandList, frame.TranslucentDraws);
    }

    private void BindChunkData(CommandList commandList, DescriptorSet cameraDescriptorSet, uint frameSlot)
    {
        commandList.SetDescriptorSet(0, cameraDescriptorSet);
        commandList.SetDescriptorSet(1, _frameResources[frameSlot].ChunkDescriptorSet);
        commandList.SetDescriptorSet(2, Shadows.GetSamplingSet(frameSlot));
    }

    private static void DrawRanges(CommandList commandList, ChunkFrameDrawList draws)
    {
        foreach (var range in draws.Ranges)
        {
            commandList.SetVertexBuffer(0, range.Page.VertexBuffer);
            commandList.SetIndexBuffer(range.Page.IndexBuffer, IndexFormat.UInt32);
            commandList.DrawIndexedIndirect(draws.IndirectBuffer, range.DrawCount, range.Offset);
        }
    }

    internal void Destroy()
    {
        Chunks.Destroy();
        DestroyDrawResources();
    }

    private void DestroyDrawResources()
    {
        foreach (var frame in _frameResources)
            frame?.Destroy();
        Transparency?.Destroy();
        _pipeline?.Destroy();
        _prepassPipeline?.Destroy();
        Shadows?.Destroy();
        _chunkLayout.Destroy();
        _textureTable.Retire(_atlasSlot, DestroyAtlasResources);
        _atlasSampler.Destroy();
    }

    private AtlasResources CreateAtlasResources(TextureAtlas<ResourceKey> atlas)
    {
        var texture = _device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8B8A8Srgb,
            Width = checked((uint)atlas.Width),
            Height = checked((uint)atlas.Height),
            Depth = 1,
            MipLevels = checked((uint)atlas.MipLevels),
            ArrayLayers = 1,
            Usage = TextureUsage.TransferDestination | TextureUsage.Sampled
        });
        var view = _device.CreateTextureView(texture, new TextureViewDescription(
            TextureViewDimension.Type2D,
            0,
            checked((uint)atlas.MipLevels),
            0,
            1));
        if (!_textureTable.TryRegister(view, out var slot))
            throw new InvalidOperationException("The texture table has no slot for the world atlas.");

        var uploads = new UploadHandle[atlas.MipLevels];
        for (var level = 0; level < atlas.MipLevels; level++)
        {
            var width = checked((uint)(atlas.Width >> level));
            var height = checked((uint)(atlas.Height >> level));
            uploads[level] = _device.UploadTexture(
                texture,
                atlas.GetMipPixels(level).Span,
                TextureUploadRegion.Mip2D(width, height, checked((uint)level)));
        }

        return new AtlasResources(texture, view, slot, uploads);
    }

    private void DestroyAtlasResources()
    {
        _atlasView.Destroy();
        _atlasTexture.Destroy();
    }

    private DescriptorSet CreateChunkDescriptorSet(GraphicsBuffer storageBuffer) =>
        _device.CreateDescriptorSet(new DescriptorSetDescription(_chunkLayout,
        [
            DescriptorSetBinding.StorageBuffer(0, storageBuffer, 0, storageBuffer.Size),
            DescriptorSetBinding.CombinedImageSampler(1, _atlasView, _atlasSampler)
        ]));

    private ChunkFrameResource CreateFrameResource()
    {
        var shadowDraws = new ChunkFrameDrawList[ShadowCascade.Count];
        var storageBuffer = _device.CreateBuffer(new BufferDescription(
            ChunkPositionSizeInBytes,
            BufferUsage.Storage,
            MemoryUsage.CpuToGpu));
        DescriptorSet? chunkDescriptorSet = null;
        ChunkFrameDrawList? opaqueDraws = null;
        try
        {
            chunkDescriptorSet = CreateChunkDescriptorSet(storageBuffer);
            for (var index = 0; index < shadowDraws.Length; index++)
                shadowDraws[index] = CreateDrawList();
            opaqueDraws = CreateDrawList();
            return new ChunkFrameResource(storageBuffer, chunkDescriptorSet, shadowDraws, opaqueDraws,
                CreateDrawList());
        }
        catch
        {
            opaqueDraws?.IndirectBuffer.Destroy();
            foreach (var draws in shadowDraws)
                draws?.IndirectBuffer.Destroy();
            chunkDescriptorSet?.Destroy();
            storageBuffer.Destroy();
            throw;
        }

        ChunkFrameDrawList CreateDrawList() => new(_device.CreateBuffer(new BufferDescription(
            IndexedIndirectDrawArguments.SizeInBytes, BufferUsage.Indirect, MemoryUsage.CpuToGpu)));
    }

    private void EnsureStorageCapacity(ChunkFrameResource frame, uint requiredCapacity)
    {
        if (frame.StorageCapacity >= requiredCapacity)
            return;

        var newCapacity = GrowCapacity(frame.StorageCapacity, requiredCapacity);
        var newBuffer = _device.CreateBuffer(new BufferDescription(
            checked((ulong)newCapacity * ChunkPositionSizeInBytes),
            BufferUsage.Storage,
            MemoryUsage.CpuToGpu));
        DescriptorSet? newDescriptorSet = null;
        try
        {
            newDescriptorSet = CreateChunkDescriptorSet(newBuffer);
        }
        catch
        {
            newBuffer.Destroy();
            throw;
        }

        var oldDescriptorSet = frame.ChunkDescriptorSet;
        var oldBuffer = frame.StorageBuffer;
        frame.ChunkDescriptorSet = newDescriptorSet!;
        frame.StorageBuffer = newBuffer;
        frame.StorageCapacity = newCapacity;
        oldDescriptorSet.Destroy();
        oldBuffer.Destroy();
    }

    private void EnsureIndirectCapacity(ChunkFrameDrawList draws, uint requiredCapacity)
    {
        if (draws.IndirectCapacity >= requiredCapacity)
            return;

        var newCapacity = GrowCapacity(draws.IndirectCapacity, requiredCapacity);
        var newBuffer = _device.CreateBuffer(new BufferDescription(
            checked((ulong)newCapacity * IndexedIndirectDrawArguments.SizeInBytes),
            BufferUsage.Indirect,
            MemoryUsage.CpuToGpu));
        var oldBuffer = draws.IndirectBuffer;
        draws.IndirectBuffer = newBuffer;
        draws.IndirectCapacity = newCapacity;
        oldBuffer.Destroy();
    }

    private static uint GrowCapacity(uint currentCapacity, uint requiredCapacity)
    {
        var capacity = currentCapacity;
        while (capacity < requiredCapacity)
            capacity = checked(capacity * 2);
        return capacity;
    }

    private sealed class ChunkFrameResource
    {
        internal ChunkFrameResource(
            GraphicsBuffer storageBuffer,
            DescriptorSet chunkDescriptorSet,
            ChunkFrameDrawList[] shadowDraws,
            ChunkFrameDrawList opaqueDraws,
            ChunkFrameDrawList translucentDraws)
        {
            StorageBuffer = storageBuffer;
            ChunkDescriptorSet = chunkDescriptorSet;
            ShadowDraws = shadowDraws;
            OpaqueDraws = opaqueDraws;
            TranslucentDraws = translucentDraws;
        }

        internal GraphicsBuffer StorageBuffer { get; set; }

        internal DescriptorSet ChunkDescriptorSet { get; set; }

        internal uint StorageCapacity { get; set; } = 1;

        internal ChunkFrameDrawList[] ShadowDraws { get; }

        internal ChunkFrameDrawList OpaqueDraws { get; }

        internal ChunkFrameDrawList TranslucentDraws { get; }

        internal void Destroy()
        {
            ChunkDescriptorSet.Destroy();
            StorageBuffer.Destroy();
            foreach (var draws in ShadowDraws)
                draws.IndirectBuffer.Destroy();
            OpaqueDraws.IndirectBuffer.Destroy();
            TranslucentDraws.IndirectBuffer.Destroy();
        }
    }

    private sealed class ChunkFrameDrawList(GraphicsBuffer indirectBuffer)
    {
        internal GraphicsBuffer IndirectBuffer { get; set; } = indirectBuffer;

        internal uint IndirectCapacity { get; set; } = 1;

        internal List<ChunkPageDrawRange> Ranges { get; } = [];
    }

    private sealed record AtlasResources(
        Texture Texture,
        TextureView View,
        TextureSlot Slot,
        IReadOnlyList<UploadHandle> Uploads);
}

internal sealed class ChunkInstanceSlotPool
{
    private readonly SortedSet<uint> _free = [];
    private uint _next;

    internal uint Acquire()
    {
        if (_free.Count == 0)
        {
            var nextSlot = _next;
            _next = checked(_next + 1);
            return nextSlot;
        }

        var slot = _free.Min;
        _free.Remove(slot);
        return slot;
    }

    internal void Release(uint slot)
    {
        _free.Add(slot);
    }
}

internal readonly record struct ChunkDrawCandidate(
    ChunkMeshArenaPage Page,
    uint IndexCount,
    uint FirstIndex,
    int VertexOffset,
    uint InstanceSlot);

internal sealed class ChunkDrawCandidates
{
    private Frustum<float> _cameraFrustum;
    private readonly Frustum<float>[] _shadowFrustums = new Frustum<float>[ShadowCascade.Count];

    internal ChunkDrawCandidates()
    {
        for (var index = 0; index < Shadows.Length; index++)
            Shadows[index] = [];
    }

    internal List<ChunkDrawCandidate>[] Shadows { get; } = new List<ChunkDrawCandidate>[ShadowCascade.Count];
    internal List<ChunkDrawCandidate> Opaque { get; } = [];
    internal List<ChunkDrawCandidate> Translucent { get; } = [];

    internal void Begin(Matrix4X4<float> viewProjection, ReadOnlySpan<ShadowCascade> cascades)
    {
        _cameraFrustum = Frustum<float>.CreateFromZeroToOne(viewProjection);
        Opaque.Clear();
        Translucent.Clear();
        for (var index = 0; index < Shadows.Length; index++)
        {
            _shadowFrustums[index] = Frustum<float>.CreateFromZeroToOne(cascades[index].ViewProjection);
            Shadows[index].Clear();
        }
    }

    internal void Add(Box3D<float> bounds, ChunkMeshRecord mesh)
    {
        var allocation = mesh.Allocation;
        var visible = _cameraFrustum.Intersects(bounds);
        var offset = checked((int)allocation.VertexOffset);
        if (allocation.OpaqueIndexCount > 0)
        {
            var opaque = new ChunkDrawCandidate(allocation.Page, allocation.OpaqueIndexCount,
                allocation.FirstIndex, offset, mesh.InstanceSlot);
            for (var index = 0; index < Shadows.Length; index++)
                if (_shadowFrustums[index].Intersects(bounds))
                    Shadows[index].Add(opaque);
            if (visible)
                Opaque.Add(opaque);
        }

        if (visible && allocation.TranslucentIndexCount > 0)
            Translucent.Add(new ChunkDrawCandidate(allocation.Page, allocation.TranslucentIndexCount,
                checked(allocation.FirstIndex + allocation.OpaqueIndexCount), offset, mesh.InstanceSlot));
    }
}

internal readonly record struct ChunkPageDrawRange(
    ChunkMeshArenaPage Page,
    ulong Offset,
    uint DrawCount);

internal sealed record ChunkMeshRecord(
    ChunkMeshArenaAllocation Allocation,
    uint InstanceSlot)
{
    internal bool IsUploaded => Allocation.VertexUpload.IsReady && Allocation.IndexUpload.IsReady;
}

internal enum ChunkMeshRecordTransitionKind
{
    None,
    Remove,
    UploadInPlace,
    Replace,
    Allocate
}

internal readonly record struct ChunkMeshRecordTransition(
    ChunkMeshRecordTransitionKind Kind,
    uint? InstanceSlot);

internal static class ChunkMeshRecordTransitionPlanner
{
    internal static ChunkMeshRecordTransition Plan(ChunkMeshRecord? existing, ChunkMesh mesh)
    {
        if (mesh.IsEmpty)
            return existing is null
                ? new ChunkMeshRecordTransition(ChunkMeshRecordTransitionKind.None, null)
                : new ChunkMeshRecordTransition(ChunkMeshRecordTransitionKind.Remove, existing.InstanceSlot);
        if (existing is null)
            return new ChunkMeshRecordTransition(ChunkMeshRecordTransitionKind.Allocate, null);
        return existing.Allocation.CanFit(mesh)
            ? new ChunkMeshRecordTransition(ChunkMeshRecordTransitionKind.UploadInPlace, existing.InstanceSlot)
            : new ChunkMeshRecordTransition(ChunkMeshRecordTransitionKind.Replace, existing.InstanceSlot);
    }
}

internal sealed class ChunkIndirectDrawBuilder
{
    private readonly Dictionary<ChunkMeshArenaPage, int> _groupIndices = [];
    private readonly List<ChunkCandidateGroup> _groups = [];

    internal void Build(
        IReadOnlyList<ChunkDrawCandidate> candidates,
        List<IndexedIndirectDrawArguments> commands,
        List<ChunkPageDrawRange> ranges)
    {
        commands.Clear();
        ranges.Clear();
        _groupIndices.Clear();
        var groupCount = 0;
        foreach (var candidate in candidates)
        {
            if (!_groupIndices.TryGetValue(candidate.Page, out var groupIndex))
            {
                groupIndex = groupCount++;
                if (groupIndex == _groups.Count)
                    _groups.Add(new ChunkCandidateGroup());
                _groups[groupIndex].Reset(candidate.Page);
                _groupIndices.Add(candidate.Page, groupIndex);
            }

            _groups[groupIndex].Candidates.Add(candidate);
        }

        for (var groupIndex = 0; groupIndex < groupCount; groupIndex++)
        {
            var group = _groups[groupIndex];
            var offset = checked((ulong)commands.Count * IndexedIndirectDrawArguments.SizeInBytes);
            foreach (var candidate in group.Candidates)
            {
                commands.Add(new IndexedIndirectDrawArguments(
                    candidate.IndexCount,
                    1,
                    candidate.FirstIndex,
                    candidate.VertexOffset,
                    candidate.InstanceSlot));
            }

            ranges.Add(new ChunkPageDrawRange(group.Page, offset, checked((uint)group.Candidates.Count)));
        }
    }

    private sealed class ChunkCandidateGroup
    {
        internal ChunkMeshArenaPage Page { get; private set; } = null!;

        internal List<ChunkDrawCandidate> Candidates { get; } = [];

        internal void Reset(ChunkMeshArenaPage page)
        {
            Page = page;
            Candidates.Clear();
        }
    }
}

internal readonly record struct ChunkMeshBuildTicket(ChunkPos Position, long Version);

internal sealed class ChunkMeshUpdateState(Func<ChunkPos, bool>? canDispatch = null)
{
    private readonly Dictionary<ChunkPos, long> _versions = [];
    private readonly HashSet<ChunkPos> _dirty = [];
    private readonly HashSet<ChunkPos> _inFlight = [];
    private readonly HashSet<ChunkPos> _removed = [];

    internal int DirtyCount => _dirty.Count;

    internal bool IsReady(ChunkPos position) =>
        _versions.GetValueOrDefault(position) != 0 && !_dirty.Contains(position) && !_inFlight.Contains(position) &&
        (canDispatch is null || canDispatch(position));

    internal void Register(ChunkPos position)
    {
        _removed.Remove(position);
        _versions.TryAdd(position, 0);
    }

    internal void MarkChunkChanged(ChunkPos position)
    {
        Register(position);
        InvalidateNeighborhood(position);
    }

    internal void InvalidateNeighborhood(ChunkPos position)
    {
        for (var y = -1; y <= 1; y++)
        for (var z = -1; z <= 1; z++)
        for (var x = -1; x <= 1; x++)
            Invalidate(position.Offset(x, y, z));
    }

    internal void MarkBlockChanged(BlockPos position)
    {
        var chunk = position.ToChunkPos();
        Register(chunk);
        var local = position.ToChunkLocalPos();
        for (var y = local.Y == 0 ? -1 : 0; y <= (local.Y == Chunk.MaskY ? 1 : 0); y++)
        for (var z = local.Z == 0 ? -1 : 0; z <= (local.Z == Chunk.MaskZ ? 1 : 0); z++)
        for (var x = local.X == 0 ? -1 : 0; x <= (local.X == Chunk.MaskX ? 1 : 0); x++)
            Invalidate(chunk.Offset(x, y, z));
    }

    internal void Invalidate(ChunkPos position)
    {
        if (!_versions.TryGetValue(position, out var version) || _removed.Contains(position))
            return;

        _versions[position] = version + 1;
        _dirty.Add(position);
    }

    internal int CollectNearest(
        Vector3D<double> cameraPosition,
        Span<ChunkMeshBuildTicket> tickets)
    {
        if (tickets.IsEmpty)
            return 0;

        Span<double> distances = stackalloc double[tickets.Length];
        var count = 0;
        foreach (var position in _dirty)
        {
            if (_inFlight.Contains(position))
                continue;

            var distance = position.CenterDistanceSquared(cameraPosition);
            if (count == tickets.Length && distance >= distances[count - 1])
                continue;
            if (canDispatch is not null && !canDispatch(position))
                continue;

            if (count < tickets.Length)
                count++;
            var insertionIndex = count - 1;

            while (insertionIndex > 0 && distance < distances[insertionIndex - 1])
            {
                distances[insertionIndex] = distances[insertionIndex - 1];
                tickets[insertionIndex] = tickets[insertionIndex - 1];
                insertionIndex--;
            }

            distances[insertionIndex] = distance;
            tickets[insertionIndex] = new ChunkMeshBuildTicket(position, _versions[position]);
        }

        return count;
    }

    internal void MarkDispatched(ChunkMeshBuildTicket ticket)
    {
        _dirty.Remove(ticket.Position);
        _inFlight.Add(ticket.Position);
    }

    internal bool Complete(ChunkPos position, long version)
    {
        _inFlight.Remove(position);
        if (!_versions.TryGetValue(position, out var current))
            return false;
        if (current == version)
            return true;
        if (_removed.Remove(position))
            _versions.Remove(position);
        return false;
    }

    internal void Remove(ChunkPos position)
    {
        if (!_versions.TryGetValue(position, out var version))
            return;

        _dirty.Remove(position);
        if (!_inFlight.Contains(position))
        {
            _versions.Remove(position);
            return;
        }

        _versions[position] = checked(version + 1);
        _removed.Add(position);
    }

    internal bool IsDirty(ChunkPos position) => _dirty.Contains(position);

    internal bool IsInFlight(ChunkPos position) => _inFlight.Contains(position);
}