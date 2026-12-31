using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;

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
    private bool _initialPingRequested;
    private int? _probePacketId;
    private Queue<long>? _pendingPings;
    private long _playStartPacketNumber;
    private long _lastPingAt;
    private TimeSpan? _ping;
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

    internal TimeSpan? Ping
    {
        get
        {
            lock (_gate) return _ping;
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

    internal void RequestInitialPing()
    {
        lock (_gate)
        {
            _initialPingRequested = true;
            _sendSignal.Release();
        }
    }

    internal void AcceptInitialPong(long id)
    {
        lock (_gate)
        {
            if (_initialPingRequested || id != _lastPingAt)
                throw new InvalidDataException("The initial Pong does not match the server's Ping.");
            _ping = Stopwatch.GetElapsedTime(_lastPingAt);
        }
    }

    /// <summary>Enables connection-level probes at the transition from Configuration to Play.</summary>
    internal void BeginPlay(bool isServer)
    {
        lock (_gate)
        {
            if (isServer)
            {
                _probePacketId = BuiltinIdTables.ServerboundPacket.GetId(BuiltinPackets.Pong);
                _pendingPings = [];
                // The queue still includes any frame being written, including PlayStart itself.
                _playStartPacketNumber = _sentPackets + _outgoing.Count;
                _lastPingAt = Stopwatch.GetTimestamp();
                _sendSignal.Release();
            }
            else
                _probePacketId = BuiltinIdTables.ClientboundPacket.GetId(BuiltinPackets.Ping);

            // The reader may already have queued Play frames behind the configuration boundary.
            for (var remaining = _incoming.Count; remaining > 0; remaining--)
            {
                var frame = _incoming.Dequeue();
                if (!TryHandleProbe(frame.Body.Span))
                    _incoming.TryEnqueue(frame);
            }

            if (_incoming.Count == 0)
                _incomingAvailable = null;
        }
    }

    private bool TryHandleProbe(ReadOnlySpan<byte> body)
    {
        var idLength = body.Length - sizeof(long);
        if (_probePacketId is not { } probeId || idLength is < 1 or > 5)
            return false;

        long id;
        try
        {
            var reader = new Reader(body);
            if (reader.ReadVarUInt32() != probeId)
                return false;
            id = _pendingPings is null ? PingPacket.Read(ref reader).Id : PongPacket.Read(ref reader).Id;
            reader.EnsureEnd();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            // Leave malformed frames for the regular decoder, after any earlier disconnect notice.
            return false;
        }

        if (_pendingPings is null)
            TrySend(TcpFraming.Encode(ConnectionPhase.Play, new PongPacket(id)));
        else if (_pendingPings.Contains(id))
        {
            var elapsed = Stopwatch.GetElapsedTime(id);
            if (elapsed < NetworkLimits.FrameTimeout)
                _ping = elapsed;
            while (_pendingPings.TryPeek(out var sent) && sent <= id)
                _pendingPings.Dequeue();
        }

        return true;
    }

    private bool TryStartPing(out TcpFrame frame, out TimeSpan wait)
    {
        frame = default;
        wait = Timeout.InfiniteTimeSpan;
        if (_draining)
            return false;
        if (_initialPingRequested && _outgoing.Count == 0)
        {
            _initialPingRequested = false;
            _lastPingAt = Stopwatch.GetTimestamp();
            frame = TcpFraming.Encode(ConnectionPhase.Configuration, new PingPacket(_lastPingAt));
            return true;
        }

        if (_pendingPings is null || _sentPackets < _playStartPacketNumber)
            return false;

        var now = Stopwatch.GetTimestamp();
        var remaining = NetworkLimits.PingInterval - Stopwatch.GetElapsedTime(_lastPingAt, now);
        if (remaining > TimeSpan.Zero)
        {
            wait = TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds));
            return false;
        }

        // A round trip may span several probe intervals even while traffic keeps the connection alive.
        while (_pendingPings.TryPeek(out var sent) && Stopwatch.GetElapsedTime(sent, now) >= NetworkLimits.FrameTimeout)
            _pendingPings.Dequeue();
        frame = TcpFraming.Encode(ConnectionPhase.Play, new PingPacket(now));
        _lastPingAt = now;
        _pendingPings.Enqueue(now);
        return true;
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

    internal void WaitForFrame(TimeSpan? timeout)
    {
        var start = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            while (_incoming.Count == 0 && !_closed)
            {
                _fault?.Throw();
                var remaining = timeout - Stopwatch.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero || !Monitor.Wait(_gate, remaining ?? Timeout.InfiniteTimeSpan))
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

    internal void CompleteSending(TcpFrame notice, string reason)
    {
        lock (_gate)
        {
            if (!TrySend(notice))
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
                    if (TryHandleProbe(body.Span))
                        continue;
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
            var signaled = false;
            while (!_stop.IsCancellationRequested)
            {
                TcpFrame frame;
                TimeSpan wait;
                bool sendingPing;
                lock (_gate)
                {
                    sendingPing = TryStartPing(out frame, out wait);
                    if (!sendingPing && signaled && !_outgoing.TryPeek(out frame))
                    {
                        if (_draining)
                        {
                            Close(_reason ?? "The connection ended.");
                            return;
                        }

                        signaled = false;
                    }
                }

                if (!sendingPing && !signaled)
                {
                    signaled = await _sendSignal.WaitAsync(wait, _stop.Token).ConfigureAwait(false);
                    continue;
                }

                await TcpFraming.WriteAsync(_stream, frame, _stop.Token).ConfigureAwait(false);
                lock (_gate)
                {
                    _sentPackets++;
                    _sentBytes += frame.Data.Length;
                    // A due probe takes priority without consuming the queued frame's signal.
                    if (!sendingPing)
                    {
                        _outgoing.Dequeue();
                        signaled = false;
                    }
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