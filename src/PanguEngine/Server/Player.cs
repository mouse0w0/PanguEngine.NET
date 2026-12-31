using System.Security.Cryptography;
using System.Text;
using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Maths;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Synchronization;
using PanguEngine.Registries;
using PanguEngine.Server.Commands;
using PanguEngine.Server.Game;
using PanguEngine.Server.World;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Server;

/// <summary>Represents a server player that has entered the play phase.</summary>
/// <remarks>Access the associated game and entity from the server game thread.</remarks>
public sealed class Player : ICommandSender
{
    private static readonly Guid OfflineNamespace = new("4f1384dc-d72c-53df-b82b-4347779fc205");
    private uint _lastTeleportId;

    internal Player(ServerGame game, uint networkId, string username, PlayerEntity entity, RemoteSession session)
    {
        Game = game;
        Id = CreateOfflineId(username);
        NetworkId = networkId;
        Username = username;
        Entity = entity;
        Session = session;
    }

    /// <summary>The stable identifier derived from the unauthenticated username.</summary>
    public Guid Id { get; }

    /// <summary>The server-wide identifier for this login, retained across world transfers.</summary>
    public uint NetworkId { get; }

    /// <summary>The accepted username with its original casing.</summary>
    public string Username { get; }

    /// <summary>The latest measured round-trip time, or null before measurement or for local play.</summary>
    public TimeSpan? Ping => Session.Ping;

    /// <summary>The server game this player belongs to.</summary>
    public ServerGame Game { get; }

    /// <summary>The player's character in the authoritative world.</summary>
    public PlayerEntity Entity { get; }

    /// <summary>The authoritative world currently containing the player's character.</summary>
    public ServerWorld World => (ServerWorld)Entity.World;

    /// <summary>The server session through which this player entered Play.</summary>
    /// <remarks>This reference does not indicate whether the player is still online.</remarks>
    internal RemoteSession Session { get; }

    internal sealed record WorldTransfer(ServerWorld Target, Vector3D<double> Position, double Yaw, double Pitch);

    internal WorldTransfer? PendingTransfer { get; set; }
    internal bool IsEnteringWorld { get; private set; }

    internal ChunkPos? InterestCenter { get; set; }

    internal HashSet<ChunkPos> InterestChunks { get; } = [];

    internal HashSet<uint> KnownEntities { get; } = [];

    internal Dictionary<uint, FieldSnapshot?[]>? JoiningStarts { get; set; }
    internal FieldCorrections PendingCorrections { get; private set; } = new();
    internal FieldCorrections NextCorrections { get; private set; } = new();
    internal bool IsAwaitingTeleport { get; private set; }
    internal uint NextTeleportId => _lastTeleportId == uint.MaxValue ? 1u : _lastTeleportId + 1;

    internal void BeginWorldEntry()
    {
        PendingTransfer = null;
        Entity.MoveForward = 0;
        Entity.MoveRight = 0;
        InterestCenter = null;
        InterestChunks.Clear();
        ClearKnownEntities();
        IsEnteringWorld = true;
    }

    internal bool TryPublishWorldEntry(InitialWorldStatePacket initial, Dictionary<uint, FieldSnapshot?[]> starts)
    {
        if (!Session.TryPublish(initial))
            return false;

        KnownEntities.Add(initial.Player.NetworkId);
        JoiningStarts = starts.Count == 0 ? null : starts;
        if (initial.TeleportId != 0)
            AwaitTeleport(initial.TeleportId);
        IsEnteringWorld = false;
        return true;
    }

    internal bool TryPublishTeleport(EntityTeleportPacket packet)
    {
        if (packet.Look is null || packet.NetworkId != Entity.NetworkId)
            return Session.TryPublish(packet);

        var id = NextTeleportId;
        if (!Session.TryPublish(packet with { TeleportId = id }))
            return false;

        AwaitTeleport(id);
        return true;
    }

    private void AwaitTeleport(uint id)
    {
        _lastTeleportId = id;
        IsAwaitingTeleport = true;
    }

    internal void ConfirmTeleport(uint teleportId)
    {
        if (teleportId == _lastTeleportId)
            IsAwaitingTeleport = false;
    }

    internal void CommitUpdate(WorldUpdatePacket? update)
    {
        JoiningStarts = null;
        if (update is null)
            return;

        foreach (var id in update.Removed)
            KnownEntities.Remove(id);
        foreach (var spawn in update.Spawned)
            KnownEntities.Add(spawn.NetworkId);
        (PendingCorrections, NextCorrections) = (NextCorrections, PendingCorrections);
        NextCorrections.Clear();
    }

    internal void ClearKnownEntities()
    {
        KnownEntities.Clear();
        JoiningStarts = null;
        PendingCorrections.Clear();
        NextCorrections.Clear();
    }

    /// <summary>Queues a registered custom Play packet for this player.</summary>
    /// <param name="packet">The packet to send. Do not modify it or its payload after queueing it.</param>
    /// <returns>Whether the packet was queued, not whether the player received it.</returns>
    /// <remarks>Call from the server game thread.</remarks>
    public bool TrySendPacket(ClientboundPacket packet) =>
        PacketCodec.HasPlayId(packet) && Session.TrySendCustom(packet);

    /// <summary>Sends a categorized message to this player.</summary>
    /// <param name="category">The registered category of the message.</param>
    /// <param name="text">The complete single-line message text.</param>
    /// <exception cref="ArgumentException">The text or category is invalid or unbound.</exception>
    public void SendMessage(MessageCategory category, string text)
    {
        if (!ChatMessage.IsValidText(text, ChatMessage.MaxTextBytes))
            throw new ArgumentException(
                $"Message must be valid single-line text and no longer than {ChatMessage.MaxTextBytes} UTF-8 bytes.",
                nameof(text));
        if (!BuiltinIdTables.MessageCategory.TryGetId(category, out _))
            throw new ArgumentException("Message category is not bound.", nameof(category));

        TrySendPacket(new ChatMessagePacket(new(category, text)));
    }

    /// <summary>Requests a non-spatial sound on this player's client.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="volume">The finite, non-negative volume multiplier.</param>
    /// <param name="pitch">The finite, positive pitch multiplier.</param>
    /// <remarks>Call from the server game thread.</remarks>
    public void PlaySound(SoundEvent sound, float volume = 1, float pitch = 1)
    {
        if (!float.IsFinite(volume) || volume < 0)
            throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be finite and non-negative.");
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be finite and positive.");
        TrySendPacket(new PlaySoundPacket(sound, volume, pitch, Random.Shared.NextInt64()));
    }

    /// <summary>Requests a spatial sound on this player's client.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="position">The world-space sound position.</param>
    /// <param name="volume">The finite, non-negative volume multiplier.</param>
    /// <param name="pitch">The finite, positive pitch multiplier.</param>
    /// <remarks>Call from the server game thread.</remarks>
    public void PlaySoundAt(SoundEvent sound, Vector3D<double> position, float volume = 1, float pitch = 1)
    {
        if (!VectorMath.IsFinite(position))
            throw new ArgumentOutOfRangeException(nameof(position), "Position components must be finite.");
        if (!float.IsFinite(volume) || volume < 0)
            throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be finite and non-negative.");
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be finite and positive.");
        if (!IsEnteringWorld)
            TrySendPacket(new PlaySoundAtPacket(sound, position, volume, pitch, Random.Shared.NextInt64()));
    }

    private static Guid CreateOfflineId(string username)
    {
        var nameBytes = Encoding.UTF8.GetBytes(username.ToLowerInvariant());
        var input = new byte[16 + nameBytes.Length];
        OfflineNamespace.TryWriteBytes(input, bigEndian: true, out _);
        nameBytes.CopyTo(input, 16);
        var hash = SHA1.HashData(input);
        hash[6] = (byte)((hash[6] & 0x0f) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}