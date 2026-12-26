namespace PanguEngine.Network.Packets;

internal readonly record struct EntityDelta(uint NetworkId, bool ResetPosition, ReadOnlyMemory<byte> Fields)
{
    internal uint Header => ((uint)Fields.Length << 1) | (ResetPosition ? 1u : 0u);
}