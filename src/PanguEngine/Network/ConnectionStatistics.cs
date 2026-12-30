namespace PanguEngine.Network;

/// <summary>Cumulative traffic at one endpoint, with byte counts only for serialized connections.</summary>
internal readonly record struct ConnectionStatistics(
    long SentPackets,
    long? SentBytes,
    long ReceivedPackets,
    long? ReceivedBytes);