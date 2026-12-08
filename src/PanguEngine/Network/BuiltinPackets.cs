using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server.Game;

namespace PanguEngine.Network;

/// <summary>Registers the standard Play packet definitions in the engine registries.</summary>
internal static class BuiltinPackets
{
    internal static readonly ServerboundPacketType InputState = ServerboundPacketType.Create(
        InputStatePacket.Read, Packet.Write,
        static (player, packet) => ServerGame.ApplyInput(player.Entity, packet));

    internal static readonly ServerboundPacketType BlockInteraction = ServerboundPacketType.Create(
        BlockInteractionPacket.Read, Packet.Write,
        static (player, packet) => player.TrySendPacket(
            new BlockInteractionResultPacket(player.Game.ApplyInteraction(player.Entity, packet))));

    internal static readonly ServerboundPacketType ServerboundHeartbeat = ServerboundPacketType.Create(
        static (ref _) => new ServerboundHeartbeatPacket(), static (_, ref _) => { }, static (_, _) => { });

    internal static readonly ClientboundPacketType Disconnect = ClientboundPacketType.Create(
        DisconnectPacket.Read, Packet.Write, static (_, packet) => throw new ConnectionClosedException(packet.Reason));

    internal static readonly ClientboundPacketType InitialWorldState = ClientboundPacketType.Create(
        InitialWorldStatePacket.Read, Packet.Write, static (game, packet) => game.EnterWorld(packet));

    internal static readonly ClientboundPacketType ChunkData = ClientboundPacketType.Create(
        ChunkDataPacket.Read, Packet.Write, static (game, packet) => game.World.ApplyChunk(packet));

    internal static readonly ClientboundPacketType WorldUpdate = ClientboundPacketType.Create(
        WorldUpdatePacket.Read, Packet.Write,
        static (game, packet) => game.ApplyWorldUpdate(packet, game.DisplayTimeSeconds));

    internal static readonly ClientboundPacketType BlockInteractionResult = ClientboundPacketType.Create(
        BlockInteractionResultPacket.Read, Packet.Write,
        static (_, _) => { });

    internal static readonly ClientboundPacketType ClientboundHeartbeat = ClientboundPacketType.Create(
        static (ref _) => new ClientboundHeartbeatPacket(), static (_, ref _) => { }, static (_, _) => { });

    internal static readonly ClientboundPacketType PlaySound = ClientboundPacketType.Create(
        PlaySoundPacket.Read, Packet.Write,
        static (game, packet) => game.PlaySound(packet.Sound, packet.Volume, packet.Pitch, packet.Seed));

    internal static readonly ClientboundPacketType PlaySoundAt = ClientboundPacketType.Create(
        PlaySoundAtPacket.Read, Packet.Write,
        static (game, packet) => game.PlaySoundAt(packet.Sound, packet.Position, packet.Volume, packet.Pitch, packet.Seed));

    internal static void Register(IWritableRegistry<ServerboundPacketType> serverbound,
        IWritableRegistry<ClientboundPacketType> clientbound)
    {
        serverbound.Register(Key("input_state"), InputState);
        serverbound.Register(Key("block_interaction"), BlockInteraction);
        serverbound.Register(Key("heartbeat"), ServerboundHeartbeat);

        clientbound.Register(Key("disconnect"), Disconnect);
        clientbound.Register(Key("initial_world_state"), InitialWorldState);
        clientbound.Register(Key("chunk_data"), ChunkData);
        clientbound.Register(Key("world_update"), WorldUpdate);
        clientbound.Register(Key("block_interaction_result"), BlockInteractionResult);
        clientbound.Register(Key("heartbeat"), ClientboundHeartbeat);
        clientbound.Register(Key("play_sound"), PlaySound);
        clientbound.Register(Key("play_sound_at"), PlaySoundAt);
    }

    private static ResourceKey Key(string name) => ResourceKey.Create("pangu", name);
}
