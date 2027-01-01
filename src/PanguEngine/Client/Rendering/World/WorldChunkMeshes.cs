using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.World;
using PanguEngine.Graphics;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

/// <summary>Owns the light, mesh builds and geometry of one display world.</summary>
internal sealed class WorldChunkMeshes
{
    private readonly ChunkMeshBuildQueue _meshBuildQueue;
    private readonly LightBuildQueue _lightBuildQueue;
    private readonly ChunkMeshUpdateState _meshUpdateState;
    private readonly ChunkMeshBuildTicket[] _dispatchTickets;
    private readonly Dictionary<ChunkPos, ChunkLightStorage> _lights = [];
    private readonly Dictionary<ChunkPos, long> _lightVersions = [];
    private readonly HashSet<ChunkPos> _changedLightInputs = [];
    private readonly HashSet<ChunkPos> _lightDirty = [];
    private readonly HashSet<ChunkPos> _lightInFlight = [];
    private readonly ChunkPos[] _lightDispatchCandidates;
    private readonly double[] _lightDispatchDistances;
    private readonly ChunkMeshArena _arena;
    private readonly ChunkInstanceSlotPool _instanceSlots = new();
    private readonly IReadOnlyList<UploadHandle> _sharedUploads;
    private readonly List<UploadHandle> _pendingUploads;
    private long _lightRevision;

    internal WorldChunkMeshes(GraphicsDevice device, ClientWorld world, BlockModelManager models,
        IReadOnlyList<UploadHandle> sharedUploads)
    {
        World = world;
        _sharedUploads = sharedUploads;
        _pendingUploads = [.. sharedUploads];
        _arena = new ChunkMeshArena(device);
        _meshUpdateState = new ChunkMeshUpdateState(CanDispatchMesh);
        _meshBuildQueue = new ChunkMeshBuildQueue(models);
        var lightWorkers = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);
        _lightBuildQueue = new LightBuildQueue(lightWorkers, lightWorkers * 2, lightWorkers * 2);
        _lightDispatchCandidates = new ChunkPos[_lightBuildQueue.DispatchBudget];
        _lightDispatchDistances = new double[_lightBuildQueue.DispatchBudget];
        _dispatchTickets = new ChunkMeshBuildTicket[_meshBuildQueue.DispatchBudget];
        foreach (var chunk in world.Chunks.EnumerateChunks())
            OnChunkChanged(chunk.Position);

        world.BlockChanged += OnBlockChanged;
        world.ChunkChanged += OnChunkChanged;
        world.ChunkRemoved += OnChunkRemoved;
    }

    internal ClientWorld World { get; }
    internal Dictionary<ChunkPos, ChunkMeshRecord> Meshes { get; } = [];

    internal bool IsReady(ChunkPos position) => _meshUpdateState.IsReady(position) &&
                                                (!Meshes.TryGetValue(position, out var mesh) || mesh.IsUploaded);

    internal bool AreUploadsReady(bool enteringWorld, out InvalidOperationException? failure)
    {
        failure = null;
        foreach (var upload in _pendingUploads)
        {
            if (enteringWorld && !upload.IsFaulted)
                continue;

            try
            {
                upload.ThrowIfNotReady();
            }
            catch (Exception exception)
            {
                failure = new InvalidOperationException("World resource upload is not ready.", exception);
                return false;
            }
        }

        return !enteringWorld || _sharedUploads.All(static upload => upload.IsReady);
    }

    internal bool TryGetLight(BlockPos position, out ushort light)
    {
        var chunkPosition = position.ToChunkPos();
        if (!_lights.TryGetValue(chunkPosition, out var storage))
        {
            if (ChunkLightStorage.IsSkyWhenMissing(chunkPosition.Y) && !World.Chunks.TryGetChunk(chunkPosition, out _))
            {
                light = ChunkLightStorage.Pack(15, 0, 0, 0);
                return true;
            }

            light = 0;
            return false;
        }

        light = storage.Get(position.ToChunkLocalPos());
        return true;
    }

    internal void Update(Vector3D<double> cameraPosition)
    {
        _pendingUploads.RemoveAll(static handle => handle.IsSucceeded);
        foreach (var position in _changedLightInputs)
            MarkLightDirty(position);
        _changedLightInputs.Clear();
        ApplyLightResults();
        _meshBuildQueue.ThrowIfFaulted();
        _lightBuildQueue.ThrowIfFaulted();
        while (_meshBuildQueue.TryReadResult(out var result))
            ApplyBuildResult(result);
        DispatchLightTasks(cameraPosition);
        DispatchBuildTasks(cameraPosition);
    }

    internal void Destroy()
    {
        World.BlockChanged -= OnBlockChanged;
        World.ChunkChanged -= OnChunkChanged;
        World.ChunkRemoved -= OnChunkRemoved;
        _lightBuildQueue.Dispose();
        _meshBuildQueue.Dispose();
        _arena.Destroy();
    }

    private void ApplyBuildResult(ChunkMeshBuildResult result)
    {
        using var mesh = result.Mesh;
        if (!_meshUpdateState.Complete(result.Position, result.Version))
            return;

        try
        {
            result.Exception?.Throw();
            if (CanDispatchMesh(result.Position))
                ApplyMesh(result.Position, mesh!);
            else
                _meshUpdateState.Invalidate(result.Position);
        }
        catch
        {
            _meshUpdateState.Invalidate(result.Position);
            throw;
        }
    }

    private void ApplyMesh(ChunkPos position, ChunkMesh mesh)
    {
        Meshes.TryGetValue(position, out var existingMesh);
        var transition = ChunkMeshRecordTransitionPlanner.Plan(existingMesh, mesh);
        ChunkMeshArenaAllocation allocation;
        switch (transition.Kind)
        {
            case ChunkMeshRecordTransitionKind.None:
                return;
            case ChunkMeshRecordTransitionKind.Remove:
                Meshes.Remove(position);
                _arena.Release(existingMesh!.Allocation);
                _instanceSlots.Release(transition.InstanceSlot!.Value);
                return;
            case ChunkMeshRecordTransitionKind.UploadInPlace:
                _arena.UploadInPlace(existingMesh!.Allocation, mesh);
                allocation = existingMesh.Allocation;
                break;
            case ChunkMeshRecordTransitionKind.Replace:
                allocation = _arena.Allocate(mesh);
                Meshes[position] = new ChunkMeshRecord(allocation, transition.InstanceSlot!.Value);
                _arena.Release(existingMesh!.Allocation);
                break;
            case ChunkMeshRecordTransitionKind.Allocate:
                allocation = _arena.Allocate(mesh);
                Meshes.Add(position, new ChunkMeshRecord(allocation, _instanceSlots.Acquire()));
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        _pendingUploads.Add(allocation.VertexUpload);
        _pendingUploads.Add(allocation.IndexUpload);
    }

    private void DispatchBuildTasks(Vector3D<double> cameraPosition)
    {
        var ticketCount = _meshUpdateState.CollectNearest(cameraPosition, _dispatchTickets);
        if (ticketCount == 0)
            return;
        using var batch = new ChunkMeshSnapshotBatch();
        for (var index = 0; index < ticketCount; index++)
        {
            var ticket = _dispatchTickets[index];
            if (!_meshBuildQueue.TryReserveTaskSlot())
                return;

            var enqueued = false;
            try
            {
                var snapshot = batch.Capture(World, ticket.Position, _lights);
                enqueued = _meshBuildQueue.TryEnqueueReserved(
                    new ChunkMeshBuildTask(snapshot, ticket.Version));
                if (!enqueued)
                    return;
                _meshUpdateState.MarkDispatched(ticket);
            }
            finally
            {
                if (!enqueued)
                    _meshBuildQueue.ReleaseReservedTaskSlot();
            }
        }
    }

    private void OnBlockChanged(BlockPos position, BlockState? previous)
    {
        if (previous is null)
        {
            OnChunkChanged(position.ToChunkPos());
            return;
        }

        _meshUpdateState.MarkBlockChanged(position);
        if (previous.GetLightProperties() != World.GetBlock(position).GetLightProperties())
            _changedLightInputs.Add(position.ToChunkPos());
    }

    private void DispatchLightTasks(Vector3D<double> cameraPosition)
    {
        if (_lightDirty.Count == 0)
            return;

        var candidateCount = 0;
        foreach (var position in _lightDirty)
        {
            if (_lightInFlight.Contains(position))
                continue;
            var distance = position.CenterDistanceSquared(cameraPosition);
            var insertionIndex = candidateCount;
            if (candidateCount < _lightDispatchCandidates.Length)
                candidateCount++;
            else if (distance >= _lightDispatchDistances[^1])
                continue;
            else
                insertionIndex = _lightDispatchCandidates.Length - 1;
            while (insertionIndex > 0 && distance < _lightDispatchDistances[insertionIndex - 1])
            {
                _lightDispatchDistances[insertionIndex] = _lightDispatchDistances[insertionIndex - 1];
                _lightDispatchCandidates[insertionIndex] = _lightDispatchCandidates[insertionIndex - 1];
                insertionIndex--;
            }

            _lightDispatchDistances[insertionIndex] = distance;
            _lightDispatchCandidates[insertionIndex] = position;
        }

        for (var candidateIndex = 0; candidateIndex < candidateCount; candidateIndex++)
        {
            var position = _lightDispatchCandidates[candidateIndex];
            if (!_lightDirty.Contains(position))
                continue;
            if (!_lightBuildQueue.TryReserveTaskSlot())
                return;
            LightWorkRegion? region = null;
            var enqueued = false;
            try
            {
                var targets = new LightBuildTarget[27];
                var targetCount = 0;
                for (var y = -1; y <= 1; y++)
                for (var z = -1; z <= 1; z++)
                for (var x = -1; x <= 1; x++)
                {
                    var target = position.Offset(x, y, z);
                    if (!_lightDirty.Contains(target) || _lightInFlight.Contains(target))
                        continue;
                    targets[targetCount++] = new LightBuildTarget(target, _lightVersions[target]);
                }

                region = LightWorkRegion.Capture(World.Chunks, targets.AsSpan(0, targetCount));
                enqueued = _lightBuildQueue.TryEnqueueReserved(new LightBuildTask(region, targets, targetCount));
                if (!enqueued)
                    return;
                for (var targetIndex = 0; targetIndex < targetCount; targetIndex++)
                {
                    _lightDirty.Remove(targets[targetIndex].Position);
                    _lightInFlight.Add(targets[targetIndex].Position);
                }
            }
            finally
            {
                if (!enqueued)
                {
                    region?.Dispose();
                    _lightBuildQueue.ReleaseReservedTaskSlot();
                }
            }
        }
    }

    private bool CanDispatchMesh(ChunkPos position)
    {
        if (!_lights.ContainsKey(position) || _lightDirty.Contains(position) || _lightInFlight.Contains(position))
            return false;
        for (var y = -1; y <= 1; y++)
        for (var z = -1; z <= 1; z++)
        for (var x = -1; x <= 1; x++)
        {
            var dependency = position.Offset(x, y, z);
            if (dependency == position || !World.Chunks.TryGetChunk(dependency, out _))
                continue;
            if (!_lights.ContainsKey(dependency)
                || _lightDirty.Contains(dependency)
                || _lightInFlight.Contains(dependency))
                return false;
        }

        return true;
    }

    private void ApplyLightResults()
    {
        while (_lightBuildQueue.TryReadResult(out var result))
        {
            using (result)
            {
                for (var i = 0; i < result.TargetCount; i++)
                    _lightInFlight.Remove(result.Targets[i].Position);
                result.Exception?.Throw();

                for (var targetIndex = 0; targetIndex < result.TargetCount; targetIndex++)
                {
                    var target = result.Targets[targetIndex];
                    if (!_lightVersions.TryGetValue(target.Position, out var version) || target.Version != version)
                        continue;

                    var storage = _lights.GetValueOrDefault(target.Position) ?? new ChunkLightStorage();
                    var lightChanged = storage.ReplaceRegion(
                        result.Region, result.Values, target.Position, result.IncompleteBoundaries);
                    _lights[target.Position] = storage;
                    if (lightChanged)
                        _meshUpdateState.InvalidateNeighborhood(target.Position);
                }
            }
        }
    }

    private void OnChunkChanged(ChunkPos position)
    {
        _meshUpdateState.MarkChunkChanged(position);
        _changedLightInputs.Add(position);
    }

    private void MarkLightDirty(ChunkPos position)
    {
        var revision = ++_lightRevision;
        // Only downward sky light can cross more than one chunk from a changed block.
        for (var y = 1;; y--)
        {
            var hasChunks = false;
            for (var z = -1; z <= 1; z++)
            for (var x = -1; x <= 1; x++)
            {
                var neighbor = position.Offset(x, y, z);
                if (!World.Chunks.TryGetChunk(neighbor, out _))
                    continue;

                hasChunks = true;
                _lightVersions[neighbor] = revision;
                _lightDirty.Add(neighbor);
            }

            if (y < 0 && !hasChunks)
                break;
        }
    }

    private void OnChunkRemoved(ChunkPos position)
    {
        if (Meshes.Remove(position, out var mesh))
        {
            _arena.Release(mesh.Allocation);
            _instanceSlots.Release(mesh.InstanceSlot);
        }

        _meshUpdateState.Remove(position);
        _lights.Remove(position);
        _lightDirty.Remove(position);
        _lightVersions.Remove(position);
        _changedLightInputs.Add(position);
        _meshUpdateState.InvalidateNeighborhood(position);
    }
}
