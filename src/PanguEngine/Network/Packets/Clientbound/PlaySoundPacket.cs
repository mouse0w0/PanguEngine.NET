using PanguEngine.Audio;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Requests a non-spatial sound on the receiving client.</summary>
/// <param name="Sound">The registered sound event.</param>
/// <param name="Volume">The non-negative volume multiplier.</param>
/// <param name="Pitch">The positive pitch multiplier.</param>
/// <param name="Seed">The playback seed interpreted using local sound resources.</param>
internal sealed record PlaySoundPacket(SoundEvent Sound, float Volume, float Pitch, long Seed) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.PlaySound;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(BuiltinIdTables.SoundEvent.GetId(Sound));
        writer.WriteSingle(Volume);
        writer.WriteSingle(Pitch);
        writer.WriteInt64(Seed);
    }

    internal static PlaySoundPacket Read(ref Reader reader)
    {
        var soundId = reader.ReadVarUInt32();
        if (soundId >= (uint)BuiltinIdTables.SoundEvent.Count)
            throw new InvalidDataException("Unknown sound event identifier.");
        var volume = reader.ReadSingle();
        if (!float.IsFinite(volume) || volume < 0)
            throw new InvalidDataException("Invalid sound volume.");
        var pitch = reader.ReadSingle();
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new InvalidDataException("Invalid sound pitch.");
        var seed = reader.ReadInt64();
        return new(BuiltinIdTables.SoundEvent.Get((int)soundId), volume, pitch, seed);
    }
}
