namespace PanguEngine.Network;

internal sealed class FrameQueue
{
    private readonly Queue<TcpFrame> _frames = [];
    private int _bytes;

    internal int Count => _frames.Count;

    internal bool TryEnqueue(TcpFrame frame)
    {
        if (_frames.Count >= NetworkLimits.MaxQueuedFrames || frame.BodyLength > NetworkLimits.MaxQueuedBytes - _bytes)
            return false;
        _frames.Enqueue(frame);
        _bytes += frame.BodyLength;
        return true;
    }

    internal bool TryPeek(out TcpFrame frame) => _frames.TryPeek(out frame);

    internal TcpFrame Dequeue()
    {
        var frame = _frames.Dequeue();
        _bytes -= frame.BodyLength;
        return frame;
    }
}