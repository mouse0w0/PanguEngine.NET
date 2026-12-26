using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;

namespace PanguEngine.Network;

/// <summary>Shares a pair of packet queues between the client and integrated server.</summary>
internal sealed class InMemoryConnection : IClientConnection, IServerConnection
{
    private readonly object _gate;
    private readonly Queue<ServerboundPacket> _serverboundPackets = [];
    private readonly Queue<ClientboundPacket> _clientboundPackets = [];
    private bool _completed;
    private bool _acceptingRequests = true;
    private ExceptionDispatchInfo? _fault;
    private TaskCompletionSource? _incomingAvailable;

    internal InMemoryConnection(object? synchronization = null)
    {
        _gate = synchronization ?? new object();
    }

    public bool TrySend(ServerboundPacket packet)
    {
        lock (_gate)
        {
            _fault?.Throw();
            if (_completed || !_acceptingRequests)
                return false;
            _serverboundPackets.Enqueue(packet);
            return true;
        }
    }

    public bool IsClosed
    {
        get
        {
            lock (_gate) return _completed;
        }
    }

    public int IncomingCount
    {
        get
        {
            lock (_gate) return _serverboundPackets.Count;
        }
    }

    bool IServerConnection.TryReceive([NotNullWhen(true)] out ServerboundPacket? packet)
    {
        lock (_gate)
            return _serverboundPackets.TryDequeue(out packet);
    }

    /// <summary>Stops accepting new requests and optionally discards queued requests.</summary>
    /// <remarks>The server stops acceptance while holding the shared synchronization gate.</remarks>
    internal void StopAcceptingRequests(bool clearPending)
    {
        _acceptingRequests = false;
        if (clearPending)
            _serverboundPackets.Clear();
    }

    internal bool Publish(ClientboundPacket packet)
    {
        lock (_gate)
        {
            if (_completed)
                return false;
            _clientboundPackets.Enqueue(packet);
            _incomingAvailable?.TrySetResult();
            Monitor.PulseAll(_gate);
            return true;
        }
    }

    bool IServerConnection.TrySend(ClientboundPacket packet)
    {
        if ((packet is InitialWorldStatePacket or WorldUpdatePacket) &&
            PacketData.GetWorldFrameSize(packet) > NetworkLimits.MaxFrameBytes)
            throw new FrameTooLargeException();
        return Publish(packet);
    }

    void IServerConnection.Disconnect(string reason)
    {
        lock (_gate)
        {
            if (_completed)
                return;
            _clientboundPackets.Enqueue(DisconnectPacket.FromReason(reason));
            Complete();
        }
    }

    public bool TryReceive([NotNullWhen(true)] out ClientboundPacket? packet)
    {
        lock (_gate)
        {
            _fault?.Throw();
            if (_clientboundPackets.TryDequeue(out packet))
            {
                if (_clientboundPackets.Count == 0)
                    _incomingAvailable = null;
                return true;
            }

            if (_completed)
                throw new ConnectionClosedException("The local server has stopped.");
            return false;
        }
    }

    public ClientboundPacket WaitForPacket(TimeSpan? timeout = null)
    {
        var start = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            while (_clientboundPackets.Count == 0 && !_completed)
            {
                if (timeout is { } limit)
                {
                    var remaining = limit - Stopwatch.GetElapsedTime(start);
                    if (remaining <= TimeSpan.Zero || !Monitor.Wait(_gate, remaining))
                        throw new ConnectionClosedException("Timed out waiting for the local server.");
                }
                else
                    Monitor.Wait(_gate);
            }

            _fault?.Throw();
            if (_clientboundPackets.TryDequeue(out var packet))
            {
                if (_clientboundPackets.Count == 0)
                    _incomingAvailable = null;
                return packet;
            }

            throw new ConnectionClosedException("The local server has stopped.");
        }
    }

    public async ValueTask<ClientboundPacket> WaitForPacketAsync(TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task available;
            lock (_gate)
            {
                _fault?.Throw();
                if (_clientboundPackets.TryDequeue(out var packet))
                {
                    if (_clientboundPackets.Count == 0)
                        _incomingAvailable = null;
                    return packet;
                }

                if (_completed)
                    throw new ConnectionClosedException("The local server has stopped.");
                _incomingAvailable ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                available = _incomingAvailable.Task;
            }

            try
            {
                if (timeout is { } limit)
                {
                    var remaining = limit - Stopwatch.GetElapsedTime(started);
                    if (remaining <= TimeSpan.Zero)
                        throw new ConnectionClosedException("Timed out waiting for the local server.");
                    await available.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);
                }
                else
                    await available.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new ConnectionClosedException("Timed out waiting for the local server.");
            }
        }
    }

    internal void Complete(Exception? error = null)
    {
        lock (_gate)
        {
            if (error is not null)
                _fault = ExceptionDispatchInfo.Capture(error);
            _completed = true;
            _incomingAvailable?.TrySetResult();
            Monitor.PulseAll(_gate);
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            _serverboundPackets.Clear();
            _completed = true;
            _incomingAvailable?.TrySetResult();
            Monitor.PulseAll(_gate);
        }
    }

    public void ThrowIfFaulted()
    {
        lock (_gate)
            _fault?.Throw();
    }
}