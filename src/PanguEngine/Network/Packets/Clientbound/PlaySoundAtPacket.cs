using PanguEngine.Audio;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;
using Silk.NET.Maths;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Requests a spatial sound on the receiving client.</summary>
/// <param name="Sound">The registered sound event.</param>
/// <param name="Position">The world-space sound position.</param>
/// <param name="Volume">The non-negative volume multiplier.</param>
/// <param name="Pitch">The positive pitch multiplier.</param>
/// <param name="Seed">The playback seed interpreted using local sound resources.</param>
internal sealed record PlaySoundAtPacket(
    SoundEvent Sound,
    Vector3D<double> Position,
    float Volume,
    float Pitch,
    long Seed) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.PlaySoundAt;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(BuiltinIdTables.SoundEvent.GetId(Sound));
        writer.WriteDouble(Position.X);
        writer.WriteDouble(Position.Y);
        writer.WriteDouble(Position.Z);
        writer.WriteSingle(Volume);
        writer.WriteSingle(Pitch);
        writer.WriteInt64(Seed);
    }

    internal static PlaySoundAtPacket Read(ref Reader reader)
    {
        var soundId = reader.ReadVarUInt32();
        if (soundId >= (uint)BuiltinIdTables.SoundEvent.Count)
            throw new InvalidDataException("Unknown sound event identifier.");
        var position = new Vector3D<double>(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(position.Z))
            throw new InvalidDataException("Invalid sound position.");
        var volume = reader.ReadSingle();
        if (!float.IsFinite(volume) || volume < 0)
            throw new InvalidDataException("Invalid sound volume.");
        var pitch = reader.ReadSingle();
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new InvalidDataException("Invalid sound pitch.");
        var seed = reader.ReadInt64();
        return new(BuiltinIdTables.SoundEvent.Get((int)soundId), position, volume, pitch, seed);
    }
}
