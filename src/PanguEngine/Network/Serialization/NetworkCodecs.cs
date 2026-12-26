using PanguEngine.Registries;
using Silk.NET.Maths;

namespace PanguEngine.Network.Serialization;

/// <summary>Common network representations for complete values.</summary>
public static class NetworkCodecs
{
    /// <summary>A single byte containing zero or one.</summary>
    public static readonly NetworkCodec<bool> Boolean = new(
        static (ref reader) => reader.ReadBoolean(), static (ref writer, value) => writer.WriteBoolean(value));

    /// <summary>An unsigned 8-bit integer.</summary>
    public static readonly NetworkCodec<byte> Byte = new(
        static (ref reader) => reader.ReadByte(), static (ref writer, value) => writer.WriteByte(value));

    /// <summary>A signed 8-bit integer.</summary>
    public static readonly NetworkCodec<sbyte> SByte = new(
        static (ref reader) => reader.ReadSByte(), static (ref writer, value) => writer.WriteSByte(value));

    /// <summary>A signed little-endian 16-bit integer.</summary>
    public static readonly NetworkCodec<short> Int16 = new(
        static (ref reader) => reader.ReadInt16(), static (ref writer, value) => writer.WriteInt16(value));

    /// <summary>An unsigned little-endian 16-bit integer.</summary>
    public static readonly NetworkCodec<ushort> UInt16 = new(
        static (ref reader) => reader.ReadUInt16(), static (ref writer, value) => writer.WriteUInt16(value));

    /// <summary>A signed little-endian 32-bit integer.</summary>
    public static readonly NetworkCodec<int> Int32 = new(
        static (ref reader) => reader.ReadInt32(), static (ref writer, value) => writer.WriteInt32(value));

    /// <summary>An unsigned little-endian 32-bit integer.</summary>
    public static readonly NetworkCodec<uint> UInt32 = new(
        static (ref reader) => reader.ReadUInt32(), static (ref writer, value) => writer.WriteUInt32(value));

    /// <summary>A signed little-endian 64-bit integer.</summary>
    public static readonly NetworkCodec<long> Int64 = new(
        static (ref reader) => reader.ReadInt64(), static (ref writer, value) => writer.WriteInt64(value));

    /// <summary>An unsigned little-endian 64-bit integer.</summary>
    public static readonly NetworkCodec<ulong> UInt64 = new(
        static (ref reader) => reader.ReadUInt64(), static (ref writer, value) => writer.WriteUInt64(value));

    /// <summary>A little-endian single-precision floating-point value.</summary>
    public static readonly NetworkCodec<float> Single = new(
        static (ref reader) => reader.ReadSingle(), static (ref writer, value) => writer.WriteSingle(value));

    /// <summary>A little-endian double-precision floating-point value.</summary>
    public static readonly NetworkCodec<double> Double = new(
        static (ref reader) => reader.ReadDouble(), static (ref writer, value) => writer.WriteDouble(value));

    /// <summary>Three little-endian double-precision components in X, Y, Z order.</summary>
    public static readonly NetworkCodec<Vector3D<double>> Vector3Double = new(
        static (ref reader) => new(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble()),
        static (ref writer, value) =>
        {
            writer.WriteDouble(value.X);
            writer.WriteDouble(value.Y);
            writer.WriteDouble(value.Z);
        });

    /// <summary>An unsigned 32-bit integer encoded as unsigned LEB128.</summary>
    public static readonly NetworkCodec<uint> VarUInt32 = new(
        static (ref reader) => reader.ReadVarUInt32(), static (ref writer, value) => writer.WriteVarUInt32(value));

    /// <summary>An unsigned 64-bit integer encoded as unsigned LEB128.</summary>
    public static readonly NetworkCodec<ulong> VarUInt64 = new(
        static (ref reader) => reader.ReadVarUInt64(), static (ref writer, value) => writer.WriteVarUInt64(value));

    /// <summary>A signed 32-bit integer's two's-complement bits encoded as unsigned LEB128.</summary>
    public static readonly NetworkCodec<int> VarInt32 = new(
        static (ref reader) => reader.ReadVarInt32(), static (ref writer, value) => writer.WriteVarInt32(value));

    /// <summary>A signed 64-bit integer's two's-complement bits encoded as unsigned LEB128.</summary>
    public static readonly NetworkCodec<long> VarInt64 = new(
        static (ref reader) => reader.ReadVarInt64(), static (ref writer, value) => writer.WriteVarInt64(value));

    /// <summary>A signed 32-bit integer encoded using ZigZag and unsigned LEB128.</summary>
    public static readonly NetworkCodec<int> VarInt32ZigZag = new(
        static (ref reader) => reader.ReadVarInt32ZigZag(),
        static (ref writer, value) => writer.WriteVarInt32ZigZag(value));

    /// <summary>A signed 64-bit integer encoded using ZigZag and unsigned LEB128.</summary>
    public static readonly NetworkCodec<long> VarInt64ZigZag = new(
        static (ref reader) => reader.ReadVarInt64ZigZag(),
        static (ref writer, value) => writer.WriteVarInt64ZigZag(value));

    /// <summary>Creates a length-prefixed UTF-8 codec with the same byte limit in both directions.</summary>
    /// <param name="maxByteCount">The maximum number of encoded bytes, excluding the length prefix.</param>
    /// <returns>A codec that rejects oversized values before writing the length or reading the content.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The byte limit is negative.</exception>
    public static NetworkCodec<string> String(int maxByteCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxByteCount);
        return new((ref reader) => reader.ReadString(maxByteCount),
            (ref writer, value) => writer.WriteString(value, maxByteCount));
    }

    /// <summary>Creates a codec for registered definitions using their current session identifiers.</summary>
    /// <typeparam name="T">The registered definition type.</typeparam>
    /// <param name="table">The identifier table, which may be rebound between sessions.</param>
    /// <returns>A codec that resolves each definition or identifier against the current mapping.</returns>
    public static NetworkCodec<T> RegistryEntry<T>(RegistryIdTable<T> table) where T : class => new(
        (ref reader) =>
        {
            var id = reader.ReadCount(int.MaxValue);
            return table.TryGet(id, out var value)
                ? value : throw new InvalidDataException($"Unknown registry identifier {id} in '{table.Key}'.");
        },
        (ref writer, value) => writer.WriteCount(table.GetId(value)));
}
