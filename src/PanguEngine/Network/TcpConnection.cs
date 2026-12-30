using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;

namespace PanguEngine.Network;

internal sealed class TcpConnection
{
    private readonly TcpClient _client;
    private readonly object _gate = new();
    private readonly FrameQueue _incoming = new();
    private readonly FrameQueue _outgoing = new();
    private readonly Task _receiveTask;
    private readonly SemaphoreSlim _sendSignal = new(0);
    private readonly Task _sendTask;
    private readonly CancellationTokenSource _stop = new();
    private readonly NetworkStream _stream;
    private long _sentPackets;
    private long _sentBytes;
    private long _receivedPackets;
    private long _receivedBytes;
    private bool _closed;
    private bool _draining;
    private ExceptionDispatchInfo? _fault;
    private TcpFrame _heartbeatFrame;
    private TaskCompletionSource? _incomingAvailable;
    private string? _reason;

    internal TcpConnection(TcpClient client)
    {
        _client = client;
        _client.NoDelay = true;
        _stream = client.GetStream();
        _receiveTask = ReceiveAsync();
        _sendTask = SendAsync();
    }

    internal long ConnectedAt { get; } = Stopwatch.GetTimestamp();

    internal bool IsClosed
    {
        get
        {
            lock (_gate) return _closed;
        }
    }

    internal ConnectionStatistics Statistics
    {
        get
        {
            lock (_gate) return new(_sentPackets, _sentBytes, _receivedPackets, _receivedBytes);
        }
    }

    internal int IncomingCount
    {
        get
        {
            lock (_gate) return _incoming.Count;
        }
    }

    internal string CloseReason
    {
        get
        {
            lock (_gate) return _reason ?? "The connection ended.";
        }
    }

    /// <summary>Enables idle sends of the heartbeat frame encoded for this connection.</summary>
    internal void EnableHeartbeat(TcpFrame frame)
    {
        lock (_gate)
            _heartbeatFrame = frame;
    }

    internal bool TrySend(TcpFrame frame)
    {
        lock (_gate)
        {
            _fault?.Throw();
            if (_closed || _draining)
                return false;
            if (!_outgoing.TryEnqueue(frame))
            {
                Close("The outgoing queue limit was exceeded.");
                return false;
            }

            _sendSignal.Release();
            return true;
        }
    }

    internal bool TryPeek(out ReadOnlyMemory<byte> frame)
    {
        lock (_gate)
        {
            _fault?.Throw();
            if (_incoming.TryPeek(out var incoming))
            {
                frame = incoming.Body;
                return true;
            }

            if (_closed)
                throw new ConnectionClosedException(_reason ?? "The connection ended.");
            frame = default;
            return false;
        }
    }

    internal void Consume()
    {
        lock (_gate)
        {
            _incoming.Dequeue();
            if (_incoming.Count == 0)
                _incomingAvailable = null;
        }
    }

    internal async Task WaitForFrameAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Task available;
        lock (_gate)
        {
            _fault?.Throw();
            if (_incoming.Count > 0)
                return;
            if (_closed)
                throw new ConnectionClosedException(_reason ?? "The connection ended.");
            _incomingAvailable ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            available = _incomingAvailable.Task;
        }

        try
        {
            await available.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new ConnectionClosedException("Timed out waiting for remote data.");
        }

        lock (_gate)
        {
            _fault?.Throw();
            if (_incoming.Count == 0 && _closed)
                throw new ConnectionClosedException(_reason ?? "The connection ended.");
        }
    }

    internal void WaitForFrame(TimeSpan timeout)
    {
        var start = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            while (_incoming.Count == 0 && !_closed)
            {
                _fault?.Throw();
                var remaining = timeout - Stopwatch.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero || !Monitor.Wait(_gate, remaining))
                    throw new ConnectionClosedException("Timed out waiting for server data.");
            }

            _fault?.Throw();
        }
    }

    internal void ThrowIfFaulted()
    {
        lock (_gate)
            _fault?.Throw();
    }

    internal void CompleteSending(string reason)
    {
        lock (_gate)
        {
            if (_closed || _draining)
                return;
            _draining = true;
            _reason ??= reason;
            _stop.CancelAfter(NetworkLimits.FrameTimeout);
            _sendSignal.Release();
        }
    }

    internal void Close(string reason)
    {
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
            _reason ??= reason;
            _stop.Cancel();
            _client.Dispose();
            _incomingAvailable?.TrySetResult();
            Monitor.PulseAll(_gate);
        }
    }

    internal void Destroy() => DestroyAsync().GetAwaiter().GetResult();

    internal async Task DestroyAsync()
    {
        Close("The connection was closed locally.");
        await Task.WhenAll(_receiveTask, _sendTask).ConfigureAwait(false);
        _sendSignal.Dispose();
        _stop.Dispose();
        ThrowIfFaulted();
    }

    private async Task ReceiveAsync()
    {
        try
        {
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            while (!_stop.IsCancellationRequested)
            {
                var frame = await TcpFraming.ReadAsync(_stream, prefix, _stop.Token).ConfigureAwait(false);
                if (frame is null)
                {
                    Close("The remote endpoint closed the connection.");
                    return;
                }

                var (body, prefixLength) = frame.Value;
                lock (_gate)
                {
                    _receivedPackets++;
                    _receivedBytes += prefixLength + body.Length;
                    if (_closed)
                        return;
                    if (!_incoming.TryEnqueue(new TcpFrame(body, body.Length)))
                        throw new InvalidDataException("The incoming queue limit was exceeded.");
                    _incomingAvailable?.TrySetResult();
                    Monitor.PulseAll(_gate);
                }
            }
        }
        catch (Exception error)
        {
            HandleFailure(error);
        }
    }

    private async Task SendAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var signaled = await _sendSignal.WaitAsync(NetworkLimits.HeartbeatInterval, _stop.Token)
                    .ConfigureAwait(false);
                TcpFrame frame;
                bool queued;
                lock (_gate)
                {
                    queued = _outgoing.TryPeek(out frame);
                    if (!queued)
                    {
                        if (_draining)
                        {
                            Close(_reason ?? "The connection ended.");
                            return;
                        }

                        if (signaled || _heartbeatFrame.Data.IsEmpty)
                            continue;
                        frame = _heartbeatFrame;
                    }
                }

                await TcpFraming.WriteAsync(_stream, frame, _stop.Token).ConfigureAwait(false);
                lock (_gate)
                {
                    _sentPackets++;
                    _sentBytes += frame.Data.Length;
                    if (queued)
                        _outgoing.Dequeue();
                }
            }
        }
        catch (Exception error)
        {
            HandleFailure(error);
        }
    }

    private void HandleFailure(Exception error)
    {
        lock (_gate)
        {
            if (error is not (IOException or SocketException or InvalidDataException or OperationCanceledException) &&
                !(error is ObjectDisposedException && _closed))
                _fault ??= ExceptionDispatchInfo.Capture(error);
        }

        Close(error is OperationCanceledException ? "Network I/O timed out or was canceled." : error.Message);
    }
}