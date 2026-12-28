using PanguEngine.Maths;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Network;

internal static class PoseFieldCodecs
{
    internal static readonly FieldDeltaCodec<Entity, Vector3D<double>> PositionDelta = new PositionCodec();
    internal static readonly FieldDeltaCodec<PlayerEntity, double> AngleDelta = new AngleCodec();

    internal static Action<TEntity, TValue> NetworkSetter<TEntity, TValue>(Action<TEntity, TValue> set) => (entity, value) =>
    {
        try
        {
            set(entity, value);
        }
        catch (ArgumentOutOfRangeException error)
        {
            throw new ConnectionClosedException(error.Message);
        }
    };

    private static double ReadComponent(FixedPointQuantizer quantizer, double start, ref Reader reader) =>
        quantizer.TryApplyDelta(start, reader.ReadVarInt32ZigZag(), out var value)
            ? value
            : throw new InvalidDataException("Invalid quantized delta.");

    private sealed class PositionCodec : FieldDeltaCodec<Entity, Vector3D<double>>
    {
        private static readonly FixedPointQuantizer Quantizer = new(16384);

        internal override DeltaWriteResult WriteDelta(Entity entity, uint tag, Vector3D<double> start,
            Vector3D<double> value, bool unchanged, ref Writer writer)
        {
            var limit = entity.MaxInterpolationDistance;
            if (!double.IsFinite(limit) || limit < 0)
                throw new InvalidOperationException("Invalid interpolation distance.");
            if (VectorMath.ExceedsDistance(start, value, limit))
                return DeltaWriteResult.UseFullValueAndReset;
            if (unchanged)
                return DeltaWriteResult.Omitted;

            if (!Quantizer.TryGetDelta(start.X, value.X, out var x, out var errorX) ||
                !Quantizer.TryGetDelta(start.Y, value.Y, out var y, out var errorY) ||
                !Quantizer.TryGetDelta(start.Z, value.Z, out var z, out var errorZ))
                return DeltaWriteResult.UseFullValue;

            writer.WriteVarUInt32(tag);
            writer.WriteVarInt32ZigZag(x);
            writer.WriteVarInt32ZigZag(y);
            writer.WriteVarInt32ZigZag(z);
            return errorX || errorY || errorZ ? DeltaWriteResult.WrittenWithCorrection : DeltaWriteResult.Written;
        }

        internal override Vector3D<double> ReadDelta(Vector3D<double> start, ref Reader reader) => new(
            ReadComponent(Quantizer, start.X, ref reader),
            ReadComponent(Quantizer, start.Y, ref reader),
            ReadComponent(Quantizer, start.Z, ref reader));
    }

    private sealed class AngleCodec : FieldDeltaCodec<PlayerEntity, double>
    {
        private static readonly FixedPointQuantizer Quantizer = new(256);

        internal override DeltaWriteResult WriteDelta(PlayerEntity entity, uint tag, double start, double value,
            bool unchanged, ref Writer writer)
        {
            if (unchanged)
                return DeltaWriteResult.Omitted;
            if (!Quantizer.TryGetDelta(start, value, out var delta, out _))
                return DeltaWriteResult.UseFullValue;
            writer.WriteVarUInt32(tag);
            writer.WriteVarInt32ZigZag(delta);
            return DeltaWriteResult.Written;
        }

        internal override double ReadDelta(double start, ref Reader reader) =>
            ReadComponent(Quantizer, start, ref reader);
    }
}
