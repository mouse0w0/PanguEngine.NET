using Silk.NET.Maths;

namespace PanguEngine.Network.Serialization;

/// <summary>Encodes a unit rotation by omitting its largest-magnitude component.</summary>
internal static class RotationCodec
{
    private static readonly double Scale = short.MaxValue * Math.Sqrt(2d);
    internal static readonly NetworkCodec<Quaternion<double>> Instance = new(Read, Write);

    private static void Write(ref Writer writer, Quaternion<double> value)
    {
        if (value.X == 0 && value.Y == 0 && value.Z == 0)
        {
            writer.WriteByte(0);
            return;
        }

        ReadOnlySpan<double> components = [value.X, value.Y, value.Z, value.W];
        var largest = 0;
        for (var i = 1; i < components.Length; i++)
        {
            if (Math.Abs(components[i]) > Math.Abs(components[largest]))
                largest = i;
        }

        writer.WriteByte((byte)(largest + 1));
        var scale = components[largest] < 0 ? -Scale : Scale;
        for (var i = 0; i < components.Length; i++)
        {
            if (i != largest)
                writer.WriteInt16((short)Math.Round(components[i] * scale));
        }
    }

    private static Quaternion<double> Read(ref Reader reader)
    {
        var tag = reader.ReadByte();
        if (tag == 0)
            return Quaternion<double>.Identity;
        if (tag > 4)
            throw new InvalidDataException("Invalid rotation component index.");

        var largest = tag - 1;
        Span<double> components = stackalloc double[4];
        var sum = 0d;
        var minimumSum = 0d;
        var maximum = 0d;
        for (var i = 0; i < components.Length; i++)
        {
            if (i == largest)
                continue;
            var units = reader.ReadInt16();
            if (units == short.MinValue)
                throw new InvalidDataException("Invalid rotation component.");
            var component = units / Scale;
            components[i] = component;
            sum += component * component;

            // Quantization can make a retained component slightly larger than the reconstructed one.
            var minimum = Math.Max(0, Math.Abs(units) - 0.5) / Scale;
            minimumSum += minimum * minimum;
            maximum = Math.Max(maximum, minimum);
        }

        if (minimumSum + maximum * maximum > 1)
            throw new InvalidDataException("Invalid compressed rotation.");
        components[largest] = Math.Sqrt(1 - sum);
        return new(components[0], components[1], components[2], components[3]);
    }
}
