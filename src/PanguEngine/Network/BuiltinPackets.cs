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

    internal static readonly ServerboundPacketType Interaction = ServerboundPacketType.Create(
        InteractionPacket.Read, Packet.Write,
        static (player, packet) => player.TrySendPacket(
            new InteractionResultPacket(packet.Action, player.Game.ApplyInteraction(player, packet))));

    internal static readonly ServerboundPacketType ChatInput = ServerboundPacketType.Create(
        ChatInputPacket.Read, Packet.Write, static (player, packet) => ServerChat.Handle(player, packet.Text));

    internal static readonly ServerboundPacketType ServerboundHeartbeat = ServerboundPacketType.Create(
        static (ref _) => new ServerboundHeartbeatPacket(), static (_, ref _) => { }, static (_, _) => { });

    internal static readonly ClientboundPacketType Disconnect = ClientboundPacketType.Create(
        DisconnectPacket.Read, Packet.Write, static (_, packet) => throw new ConnectionClosedException(packet.Reason));

    internal static readonly ClientboundPacketType InitialWorldState = ClientboundPacketType.Create(
        InitialWorldStatePacket.Read, Packet.Write, static (game, packet) => game.EnterWorld(packet));

    internal static readonly ClientboundPacketType ChunkData = ClientboundPacketType.Create(
        ChunkDataPacket.Read, Packet.Write, static (game, packet) => game.World.ApplyChunk(packet));

    internal static readonly ClientboundPacketType ChunkUnload = ClientboundPacketType.Create(
        ChunkUnloadPacket.Read, Packet.Write, static (game, packet) => game.World.ApplyChunkUnload(packet));

    internal static readonly ClientboundPacketType WorldUpdate = ClientboundPacketType.Create(
        WorldUpdatePacket.Read, Packet.Write,
        static (game, packet) => game.ApplyWorldUpdate(packet, game.DisplayTimeSeconds));

    internal static readonly ClientboundPacketType EntityTeleport = ClientboundPacketType.Create(
        EntityTeleportPacket.Read, Packet.Write, static (game, packet) => game.World.ApplyTeleport(packet));

    internal static readonly ClientboundPacketType InteractionResult = ClientboundPacketType.Create(
        InteractionResultPacket.Read, Packet.Write,
        static (_, _) => { });

    internal static readonly ClientboundPacketType ChatMessage = ClientboundPacketType.Create(
        ChatMessagePacket.Read, Packet.Write, static (game, packet) => game.Chat.Add(packet.Message));

    internal static readonly ClientboundPacketType ClientboundHeartbeat = ClientboundPacketType.Create(
        static (ref _) => new ClientboundHeartbeatPacket(), static (_, ref _) => { }, static (_, _) => { });

    internal static readonly ClientboundPacketType PlaySound = ClientboundPacketType.Create(
        PlaySoundPacket.Read, Packet.Write,
        static (game, packet) => game.PlaySound(packet.Sound, packet.Volume, packet.Pitch, packet.Seed));

    internal static readonly ClientboundPacketType PlaySoundAt = ClientboundPacketType.Create(
        PlaySoundAtPacket.Read, Packet.Write,
        static (game, packet) =>
            game.PlaySoundAt(packet.Sound, packet.Position, packet.Volume, packet.Pitch, packet.Seed));

    internal static void Register(IWritableRegistry<ServerboundPacketType> serverbound,
        IWritableRegistry<ClientboundPacketType> clientbound)
    {
        serverbound.Register(Key("input_state"), InputState);
        serverbound.Register(Key("interaction"), Interaction);
        serverbound.Register(Key("chat_input"), ChatInput);
        serverbound.Register(Key("heartbeat"), ServerboundHeartbeat);

        clientbound.Register(Key("disconnect"), Disconnect);
        clientbound.Register(Key("initial_world_state"), InitialWorldState);
        clientbound.Register(Key("chunk_data"), ChunkData);
        clientbound.Register(Key("chunk_unload"), ChunkUnload);
        clientbound.Register(Key("world_update"), WorldUpdate);
        clientbound.Register(Key("entity_teleport"), EntityTeleport);
        clientbound.Register(Key("interaction_result"), InteractionResult);
        clientbound.Register(Key("chat_message"), ChatMessage);
        clientbound.Register(Key("heartbeat"), ClientboundHeartbeat);
        clientbound.Register(Key("play_sound"), PlaySound);
        clientbound.Register(Key("play_sound_at"), PlaySoundAt);
    }

    private static ResourceKey Key(string name) => ResourceKey.Create("pangu", name);
}
