using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using PanguEngine.World.Chunking;

namespace PanguEngine.Client.Rendering.World;

internal readonly record struct LightBuildTarget(ChunkPos Position, long Version);

internal sealed record LightBuildTask(
    LightWorkRegion Region,
    LightBuildTarget[] Targets,
    int TargetCount);

internal sealed class LightBuildResult : IDisposable
{
    private ushort[]? _values;

    private LightBuildResult(
        LightBuildTask task,
        ushort[]? values,
        LightBoundaryFlags incompleteBoundaries,
        ExceptionDispatchInfo? exception)
    {
        Targets = task.Targets;
        TargetCount = task.TargetCount;
        Region = task.Region;
        _values = values;
        IncompleteBoundaries = incompleteBoundaries;
        Exception = exception;
    }

    internal LightWorkRegion Region { get; }

    internal LightBuildTarget[] Targets { get; }

    internal int TargetCount { get; }

    internal LightBoundaryFlags IncompleteBoundaries { get; }

    internal ExceptionDispatchInfo? Exception { get; }

    internal ReadOnlySpan<ushort> Values => _values ?? throw new ObjectDisposedException(nameof(LightBuildResult));

    internal static LightBuildResult Success(LightBuildTask task, ushort[] values, LightBoundaryFlags boundaries) =>
        new(task, values, boundaries, null);

    internal static LightBuildResult Failure(LightBuildTask task, Exception exception) =>
        new(task, null, LightBoundaryFlags.None, ExceptionDispatchInfo.Capture(exception));

    public void Dispose()
    {
        var values = Interlocked.Exchange(ref _values, null);
        if (values is not null)
            ArrayPool<ushort>.Shared.Return(values);
        Region.Dispose();
    }
}

internal sealed class LightBuildQueue : IDisposable
{
    private readonly Channel<LightBuildTask> _tasks;
    private readonly Channel<LightBuildResult> _results;
    private readonly SemaphoreSlim _taskSlots;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task[] _workers;
    private ExceptionDispatchInfo? _workerFailure;
    private bool _destroyed;

    internal LightBuildQueue(int workerCount, int taskCapacity, int resultCapacity)
    {
        _tasks = Channel.CreateBounded<LightBuildTask>(new BoundedChannelOptions(taskCapacity)
        {
            SingleWriter = true,
            SingleReader = workerCount == 1,
            FullMode = BoundedChannelFullMode.Wait
        });
        _results = Channel.CreateBounded<LightBuildResult>(new BoundedChannelOptions(resultCapacity)
        {
            SingleWriter = workerCount == 1,
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
        _taskSlots = new SemaphoreSlim(taskCapacity, taskCapacity);
        DispatchBudget = taskCapacity;
        _workers = new Task[workerCount];
        for (var index = 0; index < _workers.Length; index++)
            _workers[index] = Task.Run(RunWorkerAsync);
    }

    internal int DispatchBudget { get; }

    internal bool TryReserveTaskSlot() => !_destroyed && _taskSlots.Wait(0);

    internal void ReleaseReservedTaskSlot() => _taskSlots.Release();

    internal bool TryEnqueueReserved(LightBuildTask task)
    {
        if (_destroyed)
            return false;
        if (_tasks.Writer.TryWrite(task))
            return true;
        return false;
    }

    internal bool TryReadResult([NotNullWhen(true)] out LightBuildResult? result) =>
        _results.Reader.TryRead(out result);

    internal void ThrowIfFaulted() => Volatile.Read(ref _workerFailure)?.Throw();

    public void Dispose()
    {
        if (_destroyed)
            return;
        _destroyed = true;
        _tasks.Writer.TryComplete();
        _cancellation.Cancel();
        Task.WhenAll(_workers).GetAwaiter().GetResult();
        _results.Writer.TryComplete();
        while (_tasks.Reader.TryRead(out var task))
        {
            task.Region.Dispose();
        }

        while (_results.Reader.TryRead(out var result))
            result.Dispose();
        _taskSlots.Dispose();
        _cancellation.Dispose();
    }

    private async Task RunWorkerAsync()
    {
        using var propagationQueue = new LightPropagationQueue();
        try
        {
            await foreach (var task in _tasks.Reader.ReadAllAsync(_cancellation.Token))
            {
                _taskSlots.Release();
                LightBuildResult result;
                try
                {
                    var values = LightPropagation.Recompute(task.Region, propagationQueue, out var boundaries,
                        _cancellation.Token);
                    result = LightBuildResult.Success(task, values, boundaries);
                }
                catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
                {
                    task.Region.Dispose();
                    return;
                }
                catch (Exception exception)
                {
                    result = LightBuildResult.Failure(task, exception);
                }

                try
                {
                    await _results.Writer.WriteAsync(result, _cancellation.Token);
                }
                catch
                {
                    result.Dispose();
                    throw;
                }
            }
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref _workerFailure, ExceptionDispatchInfo.Capture(exception), null);
            await _cancellation.CancelAsync();
        }
    }
}