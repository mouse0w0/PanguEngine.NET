using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server.Game;

namespace PanguEngine.Network;

/// <summary>Registers the standard Play packet definitions in the engine registries.</summary>
internal static class BuiltinPackets
{
    internal static readonly ServerboundPacketType PlayerInput = ServerboundPacketType.Create(
        PlayerInputPacket.Read, Packet.Write, static (player, packet) => player.Game.ApplyInput(player, packet));

    internal static readonly ServerboundPacketType TeleportConfirm = ServerboundPacketType.Create(
        TeleportConfirmPacket.Read, Packet.Write, static (player, packet) => player.ConfirmTeleport(packet.TeleportId));

    internal static readonly ServerboundPacketType ChatInput = ServerboundPacketType.Create(
        ChatInputPacket.Read, Packet.Write, static (player, packet) => ServerChat.Handle(player, packet.Text));

    internal static readonly ServerboundPacketType Pong = ServerboundPacketType.Create(
        PongPacket.Read, Packet.Write, static (_, _) => { });

    internal static readonly ClientboundPacketType Disconnect = ClientboundPacketType.Create(
        DisconnectPacket.Read, Packet.Write, static (_, packet) => throw new ConnectionClosedException(packet.Reason));

    internal static readonly ClientboundPacketType InitialWorldState = ClientboundPacketType.Create(
        InitialWorldStatePacket.Read, Packet.Write, static (game, packet) => game.EnterWorld(packet));

    internal static readonly ClientboundPacketType PlayerListAdd = ClientboundPacketType.Create(
        PlayerListAddPacket.Read, Packet.Write, static (game, packet) => game.PlayerList.Add(packet.Players));

    internal static readonly ClientboundPacketType PlayerListRemove = ClientboundPacketType.Create(
        PlayerListRemovePacket.Read, Packet.Write, static (game, packet) => game.PlayerList.Remove(packet.NetworkIds));

    internal static readonly ClientboundPacketType PlayerListPing = ClientboundPacketType.Create(
        PlayerListPingPacket.Read, Packet.Write, static (game, packet) => game.PlayerList.UpdatePings(packet.Pings));

    internal static readonly ClientboundPacketType ChunkData = ClientboundPacketType.Create(
        ChunkDataPacket.Read, Packet.Write, static (game, packet) => game.ApplyChunk(packet));

    internal static readonly ClientboundPacketType ChunkUnload = ClientboundPacketType.Create(
        ChunkUnloadPacket.Read, Packet.Write, static (game, packet) => game.World.ApplyChunkUnload(packet));

    internal static readonly ClientboundPacketType WorldUpdate = ClientboundPacketType.Create(
        WorldUpdatePacket.Read, Packet.Write,
        static (game, packet) => game.ApplyWorldUpdate(packet, game.DisplayTimeSeconds));

    internal static readonly ClientboundPacketType WorldTime = ClientboundPacketType.Create(
        WorldTimePacket.Read, Packet.Write,
        static (game, packet) => game.World.ApplyTime(packet, game.DisplayTimeSeconds));

    internal static readonly ClientboundPacketType EntityTeleport = ClientboundPacketType.Create(
        EntityTeleportPacket.Read, Packet.Write, static (game, packet) => game.ApplyTeleport(packet));

    internal static readonly ClientboundPacketType InteractionResult = ClientboundPacketType.Create(
        InteractionResultPacket.Read, Packet.Write,
        static (_, _) => { });

    internal static readonly ClientboundPacketType ChatMessage = ClientboundPacketType.Create(
        ChatMessagePacket.Read, Packet.Write, static (game, packet) => game.Chat.Add(packet.Message));

    internal static readonly ClientboundPacketType Ping = ClientboundPacketType.Create(
        PingPacket.Read, Packet.Write, static (_, _) => { });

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
        serverbound.Register(Key("player_input"), PlayerInput);
        serverbound.Register(Key("teleport_confirm"), TeleportConfirm);
        serverbound.Register(Key("chat_input"), ChatInput);
        serverbound.Register(Key("pong"), Pong);

        clientbound.Register(Key("disconnect"), Disconnect);
        clientbound.Register(Key("initial_world_state"), InitialWorldState);
        clientbound.Register(Key("player_list_add"), PlayerListAdd);
        clientbound.Register(Key("player_list_remove"), PlayerListRemove);
        clientbound.Register(Key("player_list_ping"), PlayerListPing);
        clientbound.Register(Key("chunk_data"), ChunkData);
        clientbound.Register(Key("chunk_unload"), ChunkUnload);
        clientbound.Register(Key("world_update"), WorldUpdate);
        clientbound.Register(Key("world_time"), WorldTime);
        clientbound.Register(Key("entity_teleport"), EntityTeleport);
        clientbound.Register(Key("interaction_result"), InteractionResult);
        clientbound.Register(Key("chat_message"), ChatMessage);
        clientbound.Register(Key("ping"), Ping);
        clientbound.Register(Key("play_sound"), PlaySound);
        clientbound.Register(Key("play_sound_at"), PlaySoundAt);
    }

    private static ResourceKey Key(string name) => ResourceKey.Create("pangu", name);
}