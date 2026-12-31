using PanguEngine.Network.Serialization;

namespace PanguEngine.Network;

internal static class NetworkLimits
{
    internal const int MaxConnections = 16;
    internal const int MaxFrameBytes = 1024 * 1024;

    /// <summary>Received frame lengths may use the full VarUInt32 width, including non-shortest encodings.</summary>
    internal const int MaxPrefixBytes = 5;

    /// <summary>Space reserved for the shortest length prefix of the largest outgoing frame.</summary>
    internal static readonly int SendPrefixBytes = Writer.VarUIntBytes(MaxFrameBytes);

    internal const int MaxQueuedFrames = 1024;
    internal const int MaxQueuedBytes = 8 * 1024 * 1024;
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan PlayerListPingInterval = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan InitialTimeout = TimeSpan.FromSeconds(60);
}