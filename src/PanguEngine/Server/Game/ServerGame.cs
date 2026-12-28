using PanguEngine.Audio;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Network.Synchronization;
using PanguEngine.Server.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Interaction;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Server.Game;

/// <summary>Owns the authoritative game state and player request processing.</summary>
public sealed class ServerGame
{
    internal const double StepSeconds = 1d / 20;
    private const int HorizontalInterestRadius = 4;
    private const int VerticalInterestRadius = 4;
    private readonly EntityDeltaCache _sharedDeltas = new();
    private bool _shareDeltas;
    private WorldUpdatePacket.BlockChange[] _tickChanges = [];

    internal ServerGame(ServerEngine? server = null)
    {
        Server = server;
        PlayerManager = new PlayerManager(this);
        World = new ServerWorld(PlayerManager.OnlinePlayers);
        FlatWorldGenerator.Generate(World);
    }

    /// <summary>The authoritative world, accessed only from the server thread.</summary>
    public ServerWorld World { get; }

    /// <summary>The play-phase players belonging to this game, accessed from the server game thread.</summary>
    public PlayerManager PlayerManager { get; }

    internal ServerEngine? Server { get; }
    internal long Tick { get; private set; }

    /// <summary>Whether this round is paused, independent of requests made during the round.</summary>
    internal bool IsRoundPaused { get; private set; }

    /// <summary>Creates a player entity in the authoritative world.</summary>
    internal PlayerEntity SpawnPlayerEntity()
    {
        var entity = BuiltinEntityTypes.Player.Create();
        entity.Position = new(8, 22, 24);
        entity.Yaw = -90;
        entity.Pitch = -20;
        return World.Entities.Spawn(entity);
    }

    internal InitialWorldStatePacket CreateInitial(Player player, Dictionary<uint, FieldSnapshot?[]>? joining = null)
    {
        var remaining = NetworkLimits.MaxFrameBytes;
        return new(Tick, player.Entity.NetworkId, StepSeconds, CaptureSpawns(player, true, ref remaining, joining));
    }

    internal IEnumerable<ChunkDataPacket> CaptureChunks(Player player)
    {
        var positions = new ChunkPos[player.InterestChunks.Count];
        player.InterestChunks.CopyTo(positions);
        Array.Sort(positions, CompareChunkPositions);
        foreach (var position in positions)
        {
            if (World.Chunks.TryGetChunk(position, out var chunk))
                yield return ChunkDataPacket.Capture(chunk);
        }
    }

    internal void InitializeInterest(Player player)
    {
        player.InterestCenter = GetChunkPosition(player.Entity);
        player.InterestChunks.Clear();
        player.InterestChunks.UnionWith(GetInterestChunks(player.InterestCenter));
    }

    internal (IReadOnlyList<ChunkPos> Unloaded, IReadOnlyList<ChunkDataPacket> Loaded) RefreshInterest(Player player)
    {
        var center = GetChunkPosition(player.Entity);
        if (center == player.InterestCenter)
            return ([], []);

        var old = player.InterestChunks;
        var next = GetInterestChunks(center);
        var unloaded = new List<ChunkPos>();
        foreach (var position in old)
        {
            if (!next.Contains(position))
                unloaded.Add(position);
        }

        var loaded = new List<ChunkDataPacket>();
        foreach (var position in next)
        {
            if (!old.Contains(position) && World.Chunks.TryGetChunk(position, out var chunk))
                loaded.Add(ChunkDataPacket.Capture(chunk));
        }

        player.InterestCenter = center;
        old.Clear();
        old.UnionWith(next);
        return (unloaded, loaded);
    }

    internal void BeginPublication() => _shareDeltas = PlayerManager.OnlinePlayers.Count > 1;

    internal WorldUpdatePacket CreateUpdate(Player viewer, FieldCorrections? nextCorrections = null)
    {
        var remaining = NetworkLimits.MaxFrameBytes;
        List<uint>? removed = null;
        List<EntityDelta>? deltas = null;
        PacketBuffer? buffer = null;
        var hasCorrections = !viewer.PendingCorrections.IsEmpty;
        foreach (var id in viewer.KnownEntities)
        {
            if (!World.Entities.TryGetEntity(id, out var entity) || !IsVisible(viewer, entity))
            {
                ReserveMinimumBytes(ref remaining, 1);
                (removed ??= []).Add(id);
                continue;
            }

            ReadOnlySpan<int> pending = hasCorrections ? viewer.PendingCorrections.GetFields(id) : [];
            if (!entity.HasFieldChanges && pending.IsEmpty)
                continue;

            FieldSnapshot?[]? starts = null;
            viewer.JoiningStarts?.TryGetValue(id, out starts);
            var delta = _shareDeltas && starts is null && nextCorrections is not null
                ? _sharedDeltas.Capture(entity, pending, nextCorrections, ref buffer)
                : EntityFieldData.CaptureDelta(entity, buffer ??= new(64), starts, pending, nextCorrections);
            if (delta is not { } change)
                continue;
            ReserveMinimumBytes(ref remaining, PacketData.MinimumDeltaHeaderBytes + change.Fields.Length);
            (deltas ??= []).Add(change);
        }

        IReadOnlyList<EntitySpawn> spawned = removed is null && viewer.KnownEntities.Count == World.Entities.Count
            ? []
            : CaptureSpawns(viewer, false, ref remaining, buffer: buffer);
        List<WorldUpdatePacket.BlockChange>? changes = null;
        foreach (var change in _tickChanges)
        {
            if (!IsInInterestArea(viewer, change.Position.ToChunkPos()))
                continue;
            ReserveMinimumBytes(ref remaining, PacketData.MinimumBlockChangeBytes);
            (changes ??= []).Add(change);
        }

        return new WorldUpdatePacket(Tick, OrEmpty(removed), spawned, OrEmpty(deltas), OrEmpty(changes));
    }

    internal void FinishPublication()
    {
        if (_shareDeltas)
        {
            _sharedDeltas.Clear();
            _shareDeltas = false;
        }

        foreach (var entity in World.Entities)
            entity.ClearSyncChanges();
    }

    internal void RegisterIncrementalChunks(Player player, WorldUpdatePacket update)
    {
        var addedChunks = World.ChunksAddedByBlockChange;
        if (addedChunks.Count == 0)
            return;

        foreach (var change in update.Changes)
        {
            var position = change.Position.ToChunkPos();
            if (addedChunks.Contains(position))
                player.InterestChunks.Add(position);
        }
    }

    internal void BeginTick(bool paused = false)
    {
        IsRoundPaused = paused;
        World.BeginTick();
    }

    internal void Apply(Player player, IReadOnlyList<ServerboundPacket> packets, bool shutdown = false)
    {
        if (IsRoundPaused)
        {
            player.Entity.MoveForward = 0;
            player.Entity.MoveRight = 0;
            if (!shutdown)
                ApplyPausedInput(player, packets);
            return;
        }

        foreach (var packet in packets)
        {
            if (shutdown && !IsFinalInput(packet))
                continue;
            packet.Type.Handle(player, packet);
        }
    }

    internal void AdvanceTick(bool advance = true)
    {
        if (advance)
        {
            World.Entities.TickServer();
            Tick++;
        }

        _tickChanges = World.CaptureBlockChanges();
    }

    private static void ApplyPausedInput(Player player, IReadOnlyList<ServerboundPacket> packets)
    {
        foreach (var packet in packets)
        {
            if (packet is PlayerInputPacket { Look: { } look })
                ApplyLook(player.Entity, look);
            else if (packet is ChatInputPacket chat)
                ServerChat.Handle(player, chat.Text);
        }
    }

    /// <summary>Identifies gameplay input that is still applied during the final server round.</summary>
    internal static bool IsFinalInput(ServerboundPacket packet) => packet is PlayerInputPacket;

    internal void ApplyInput(Player player, PlayerInputPacket input)
    {
        var entity = player.Entity;
        if (input.Move is { } move)
        {
            entity.MoveForward = move.Forward;
            entity.MoveRight = move.Right;
        }
        if (input.Look is { } look)
            ApplyLook(entity, look);
        if (input.Action is { } action)
            player.TrySendPacket(new InteractionResultPacket(action, ApplyInteraction(player, action)));
    }

    private static void ApplyLook(PlayerEntity entity, PlayerLook look)
    {
        entity.Yaw = look.Yaw;
        entity.Pitch = look.Pitch;
    }

    internal InteractionResult ApplyInteraction(Player player, InteractionAction action)
    {
        var entity = player.Entity;
        var ray = new Ray3D<double>(entity.Position, EntityPoseMath.GetForward(entity.Yaw, entity.Pitch));
        var hasHit = BlockRaycaster.TryRaycast(World, ray, 5, out var hit);
        if (action == InteractionAction.Use)
        {
            var context = new ItemUseContext(player, ray, hasHit ? hit : null);
            return entity.HeldItem.Use(context);
        }

        if (!hasHit)
            return new InteractionResult(InteractionStatus.NoHit);

        if (action == InteractionAction.Pick)
        {
            var item = BuiltinItems.FindBlockItem(hit.BlockState.Block);
            if (item is null)
                return new InteractionResult(InteractionStatus.NoItem, hit.BlockPosition);
            entity.HeldItem = item;
            return new InteractionResult(InteractionStatus.Success, hit.BlockPosition);
        }

        World.SetBlock(hit.BlockPosition, BuiltinBlocks.Air.DefaultState);
        var position = hit.BlockPosition;
        World.PlaySoundAt(BuiltinSoundEvents.BlockBreak, new(position.X + 0.5, position.Y + 0.5, position.Z + 0.5));
        return new InteractionResult(InteractionStatus.Success, position);
    }

    internal void Destroy() => World.Destroy();

    private HashSet<ChunkPos> GetInterestChunks(ChunkPos? interestCenter)
    {
        if (interestCenter is not { } center)
            return [];

        var chunks = new HashSet<ChunkPos>(729);
        for (var x = (long)center.X - HorizontalInterestRadius;
             x <= (long)center.X + HorizontalInterestRadius;
             x++)
        for (var y = (long)center.Y - VerticalInterestRadius;
             y <= (long)center.Y + VerticalInterestRadius;
             y++)
        for (var z = (long)center.Z - HorizontalInterestRadius;
             z <= (long)center.Z + HorizontalInterestRadius;
             z++)
        {
            if (x < int.MinValue || x > int.MaxValue ||
                y < int.MinValue || y > int.MaxValue ||
                z < int.MinValue || z > int.MaxValue)
                continue;

            var position = new ChunkPos((int)x, (int)y, (int)z);
            if (World.Chunks.TryGetChunk(position, out _))
                chunks.Add(position);
        }

        return chunks;
    }

    private static bool IsVisible(Player viewer, Entity entity) =>
        ReferenceEquals(viewer.Entity, entity) || IsInInterestArea(viewer, GetChunkPosition(entity));

    private static IReadOnlyList<T> OrEmpty<T>(IReadOnlyList<T>? values) => values ?? [];

    private static void ReserveMinimumBytes(ref int remaining, int bytes)
    {
        remaining -= bytes;
        if (remaining < 0)
            throw new FrameTooLargeException();
    }

    private IReadOnlyList<EntitySpawn> CaptureSpawns(Player viewer, bool initial, ref int remaining,
        Dictionary<uint, FieldSnapshot?[]>? joining = null, PacketBuffer? buffer = null)
    {
        List<EntitySpawn>? spawned = null;
        foreach (var entity in World.Entities)
        {
            if ((!initial && viewer.KnownEntities.Contains(entity.NetworkId)) || !IsVisible(viewer, entity))
                continue;
            var spawn = EntitySpawn.Capture(entity, joining, buffer ??= new());
            ReserveMinimumBytes(ref remaining, PacketData.MinimumSpawnHeaderBytes + spawn.Fields.Length);
            (spawned ??= []).Add(spawn);
        }

        return OrEmpty(spawned);
    }

    private static int CompareChunkPositions(ChunkPos left, ChunkPos right)
    {
        var result = left.X.CompareTo(right.X);
        if (result != 0)
            return result;
        result = left.Y.CompareTo(right.Y);
        return result != 0 ? result : left.Z.CompareTo(right.Z);
    }

    private static ChunkPos? GetChunkPosition(Entity entity)
    {
        var position = entity.Position;
        var x = Math.Floor(position.X / Chunk.SizeX);
        var y = Math.Floor(position.Y / Chunk.SizeY);
        var z = Math.Floor(position.Z / Chunk.SizeZ);
        if (x < int.MinValue || x > int.MaxValue ||
            y < int.MinValue || y > int.MaxValue ||
            z < int.MinValue || z > int.MaxValue)
            return null;

        return new ChunkPos((int)x, (int)y, (int)z);
    }

    private static bool IsInInterestArea(Player viewer, ChunkPos? position) =>
        viewer.InterestCenter is { } center && position is { } chunk &&
        Math.Abs((long)chunk.X - center.X) <= HorizontalInterestRadius &&
        Math.Abs((long)chunk.Y - center.Y) <= VerticalInterestRadius &&
        Math.Abs((long)chunk.Z - center.Z) <= HorizontalInterestRadius;
}
