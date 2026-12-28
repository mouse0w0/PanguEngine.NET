using PanguEngine.Maths;
using PanguEngine.Network.Serialization;
using PanguEngine.World.Entities;

namespace PanguEngine.Network;

/// <summary>Absolute player viewing angles, quantized independently of the body rotation.</summary>
internal readonly record struct PlayerLook(int YawUnits, int PitchUnits)
{
    private static readonly FixedPointQuantizer Horizontal = new(1 << 23);
    private static readonly FixedPointQuantizer Vertical = new(1 << 24);
    private static readonly int HalfTurn = 180 * Horizontal.Scale;

    internal double Yaw => (double)YawUnits / Horizontal.Scale;
    internal double Pitch => (double)PitchUnits / Vertical.Scale;

    internal static PlayerLook FromAngles(double yaw, double pitch)
    {
        var units = Horizontal.QuantizeInt32(yaw);
        return new(units == HalfTurn ? -HalfTurn : units, Vertical.QuantizeInt32(pitch));
    }

    internal void Write(ref Writer writer)
    {
        writer.WriteInt32(YawUnits);
        writer.WriteInt32(PitchUnits);
    }

    internal static PlayerLook Read(ref Reader reader)
    {
        var look = new PlayerLook(reader.ReadInt32(), reader.ReadInt32());
        if (look.YawUnits < -HalfTurn || look.YawUnits >= HalfTurn || !PlayerEntity.IsValidPitch(look.Pitch))
            throw new InvalidDataException("Invalid player angles.");
        return look;
    }
}