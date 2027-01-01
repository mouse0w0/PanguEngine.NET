using PanguEngine.Audio;
using PanguEngine.Maths;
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

internal sealed class PlayerTransferRejectedException(string message) : InvalidOperationException(message);

/// <summary>Owns the authoritative game state and player request processing.</summary>
public sealed class ServerGame
{
    internal const int TicksPerSecond = 20;
    internal const double StepSeconds = 1d / TicksPerSecond;
    private const int HorizontalInterestRadius = 4;
    private const int VerticalInterestRadius = 4;

    internal ServerGame(ServerEngine? server = null)
    {
        Server = server;
        PlayerManager = new PlayerManager(this);
        WorldManager = new ServerWorldManager();
    }

    /// <summary>The resident worlds, accessed only from the server game thread.</summary>
    public ServerWorldManager WorldManager { get; }

    /// <summary>The play-phase players belonging to this game, accessed from the server game thread.</summary>
    public PlayerManager PlayerManager { get; }

    internal ServerEngine? Server { get; }
    internal long Tick { get; private set; }

    /// <summary>Whether this round is paused, independent of requests made during the round.</summary>
    internal bool IsRoundPaused { get; private set; }

    /// <summary>Creates a player entity in the default world.</summary>
    internal PlayerEntity SpawnPlayerEntity()
    {
        var entity = BuiltinEntityTypes.Player.Create();
        entity.Position = new(8, 22, 24);
        entity.Yaw = -90;
        entity.Pitch = -20;
        return WorldManager.DefaultWorld.Entities.Spawn(entity);
    }

    internal InitialWorldStatePacket CreateInitial(Player player,
        Dictionary<uint, FieldSnapshot?[]>? joining = null) =>
        new(player.World.Id, Tick, StepSeconds, player.World.DayLengthTicks, player.World.TimeOfDay, IsRoundPaused,
            player.IsEnteringWorld ? player.NextTeleportId : 0, EntitySpawn.Capture(player.Entity, joining));

    internal IEnumerable<ChunkDataPacket> CaptureChunks(Player player)
    {
        var chunks = player.World.Chunks;
        var positions = new ChunkPos[player.InterestChunks.Count];
        player.InterestChunks.CopyTo(positions);
        var origin = player.Entity.Position;
        Array.Sort(positions, (left, right) => ChunkPos.CompareDistance(left, right, origin));
        foreach (var position in positions)
        {
            if (chunks.TryGetChunk(position, out var chunk))
                yield return ChunkDataPacket.Capture(chunk);
        }
    }

    internal void InitializeInterest(Player player)
    {
        player.InterestCenter = GetChunkPosition(player.Entity);
        player.InterestChunks.Clear();
        player.InterestChunks.UnionWith(GetInterestChunks(player.World, player.InterestCenter));
    }

    internal (IReadOnlyList<ChunkPos> Unloaded, IReadOnlyList<ChunkDataPacket> Loaded) RefreshInterest(Player player)
    {
        var center = GetChunkPosition(player.Entity);
        if (center == player.InterestCenter)
            return ([], []);

        var old = player.InterestChunks;
        var world = player.World;
        var next = GetInterestChunks(world, center);
        var unloaded = new List<ChunkPos>();
        foreach (var position in old)
        {
            if (!next.Contains(position))
                unloaded.Add(position);
        }

        var loaded = new List<ChunkDataPacket>();
        foreach (var position in next)
        {
            if (!old.Contains(position) && world.Chunks.TryGetChunk(position, out var chunk))
                loaded.Add(ChunkDataPacket.Capture(chunk));
        }

        if (loaded.Count > 1)
        {
            var origin = player.Entity.Position;
            loaded.Sort((left, right) => ChunkPos.CompareDistance(left.Position, right.Position, origin));
        }

        player.InterestCenter = center;
        old.Clear();
        old.UnionWith(next);
        return (unloaded, loaded);
    }

    internal void BeginPublication()
    {
        foreach (var world in WorldManager.Worlds)
            world.BeginPublication();
    }

    internal WorldUpdatePacket? CreateUpdate(Player viewer, FieldCorrections? nextCorrections = null,
        bool enteredThisPublication = false)
    {
        var world = viewer.World;
        var remaining = NetworkLimits.MaxFrameBytes;
        List<uint>? removed = null;
        List<EntityDelta>? deltas = null;
        PacketBuffer? buffer = null;
        var hasCorrections = !viewer.PendingCorrections.IsEmpty;
        foreach (var id in viewer.KnownEntities)
        {
            if (enteredThisPublication && id == viewer.Entity.NetworkId)
                continue;
            if (!world.Entities.TryGetEntity(id, out var entity) || !IsVisible(viewer, entity))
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
            var delta = world.SharedDeltas is { } shared && starts is null && nextCorrections is not null
                ? shared.Capture(entity, pending, nextCorrections, ref buffer)
                : EntityFieldData.CaptureDelta(entity, buffer ??= new(64), starts, pending, nextCorrections);
            if (delta is not { } change)
                continue;
            ReserveMinimumBytes(ref remaining, PacketData.MinimumDeltaHeaderBytes + change.Fields.Length);
            (deltas ??= []).Add(change);
        }

        var spawned = removed is null && viewer.KnownEntities.Count == world.Entities.Count
            ? null
            : CaptureSpawns(viewer, ref remaining, buffer);
        List<WorldUpdatePacket.BlockChange>? changes = null;
        foreach (var change in world.TickChanges)
        {
            var chunk = change.Position.ToChunkPos();
            if (!IsInInterestArea(viewer, chunk) || enteredThisPublication && viewer.InterestChunks.Contains(chunk))
                continue;
            ReserveMinimumBytes(ref remaining, PacketData.MinimumBlockChangeBytes);
            (changes ??= []).Add(change);
        }

        if (removed is null && spawned is null && deltas is null && changes is null)
            return null;
        return new WorldUpdatePacket(Tick, OrEmpty(removed), OrEmpty(spawned), OrEmpty(deltas), OrEmpty(changes));
    }

    internal void FinishPublication()
    {
        foreach (var world in WorldManager.Worlds)
            world.FinishPublication();
    }

    internal void RegisterIncrementalChunks(Player player, WorldUpdatePacket update)
    {
        var addedChunks = player.World.ChunksAddedByBlockChange;
        if (addedChunks.Count == 0)
            return;

        foreach (var change in update.Changes)
        {
            var position = change.Position.ToChunkPos();
            if (addedChunks.Contains(position))
                player.InterestChunks.Add(position);
        }
    }

    internal void SetRoundPaused(bool paused)
    {
        if (IsRoundPaused == paused)
            return;

        IsRoundPaused = paused;
        foreach (var world in WorldManager.Worlds)
            world.PublishTime(paused ? WorldTimeAction.Pause : WorldTimeAction.Resume);
    }

    internal void BeginTick(bool paused = false, bool shutdown = false)
    {
        if (shutdown)
            IsRoundPaused = paused;
        else
            SetRoundPaused(paused);

        foreach (var world in WorldManager.Worlds)
            world.BeginTick();
    }

    internal void Apply(Player player, IReadOnlyList<ServerboundPacket> packets, bool shutdown = false)
    {
        if (shutdown)
            player.PendingTransfer = null;
        if (IsRoundPaused)
        {
            player.Entity.MoveForward = 0;
            player.Entity.MoveRight = 0;
            if (shutdown)
                return;
        }

        foreach (var packet in packets)
        {
            if (IsRoundPaused && packet is not (PlayerInputPacket or TeleportConfirmPacket or ChatInputPacket))
                continue;
            if (shutdown && !IsFinalInput(packet) && packet is not TeleportConfirmPacket)
                continue;
            packet.Type.Handle(player, packet);
        }
    }

    internal void RequestPlayerTransfer(Player player, ServerWorld targetWorld, Vector3D<double> position,
        double yaw, double pitch)
    {
        if (player.Game != this || !PlayerManager.TryGetPlayer(player.Id, out var online) || online != player)
            throw new InvalidOperationException("The player is not online in this game.");
        if (!WorldManager.TryGet(targetWorld.Id, out var registered) || registered != targetWorld)
            throw new InvalidOperationException("The target world does not belong to this game.");
        if (player.World == targetWorld)
            throw new PlayerTransferRejectedException($"You are already in world {targetWorld.Key}.");
        if (player.PendingTransfer is not null)
            throw new PlayerTransferRejectedException("You already have a pending world transfer.");
        if (!VectorMath.IsFinite(position))
            throw new ArgumentOutOfRangeException(nameof(position), "Position components must be finite.");
        if (!double.IsFinite(yaw))
            throw new ArgumentOutOfRangeException(nameof(yaw), yaw, "Yaw must be finite.");
        if (!PlayerEntity.IsValidPitch(pitch))
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Invalid player pitch.");

        player.PendingTransfer = new(targetWorld, position, EntityPoseMath.NormalizeYaw(yaw), pitch);
    }

    internal void CommitPendingTransfers()
    {
        foreach (var player in PlayerManager.OnlinePlayers)
        {
            if (player.PendingTransfer is not { } transfer)
                continue;
            if (player.Session.IsClosing)
            {
                player.PendingTransfer = null;
                continue;
            }

            var source = player.World;
            var target = transfer.Target;
            if (!WorldManager.TryGet(target.Id, out var registered) || registered != target)
                throw new InvalidOperationException("The transfer target is no longer registered.");
            var entity = player.Entity;
            source.Entities.Transfer(entity, target.Entities, transfer.Position);
            entity.SetTeleportLook(transfer.Yaw, transfer.Pitch);
            source.RemovePlayer(player);
            target.AddPlayer(player);
            player.BeginWorldEntry();
            entity.NotifyWorldChanged(source);
        }
    }

    internal void AdvanceTick(bool advance = true)
    {
        if (advance)
        {
            CommitPendingTransfers();
            WorldManager.BeginSimulation();
            try
            {
                foreach (var world in WorldManager.Worlds)
                    world.Entities.TickServer();
            }
            finally
            {
                WorldManager.EndSimulation();
            }

            Tick++;
        }

        var synchronizeTime = advance && Tick % (5 * TicksPerSecond) == 0;
        foreach (var world in WorldManager.Worlds)
        {
            if (advance)
                world.AdvanceTime();
            if (synchronizeTime)
                world.PublishTime(WorldTimeAction.Synchronize);
            world.CaptureBlockChanges();
        }
    }

    /// <summary>Identifies gameplay input that is still applied during the final server round.</summary>
    internal static bool IsFinalInput(ServerboundPacket packet) => packet is PlayerInputPacket;

    internal void ApplyInput(Player player, PlayerInputPacket input)
    {
        if (player.IsAwaitingTeleport || player.Session.IsClosing)
            return;

        var entity = player.Entity;
        if (!IsRoundPaused && input.Move is { } move)
        {
            entity.MoveForward = move.Forward;
            entity.MoveRight = move.Right;
        }

        if (input.Look is { } look)
        {
            entity.Yaw = look.Yaw;
            entity.Pitch = look.Pitch;
        }

        if (!IsRoundPaused && input.Action is { } action)
            player.TrySendPacket(new InteractionResultPacket(action, ApplyInteraction(player, action)));
    }

    internal InteractionResult ApplyInteraction(Player player, InteractionAction action)
    {
        var entity = player.Entity;
        var ray = new Ray3D<double>(entity.Position, EntityPoseMath.GetForward(entity.Yaw, entity.Pitch));
        var world = player.World;
        var hasHit = BlockRaycaster.TryRaycast(world, ray, 5, out var hit);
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

        world.SetBlock(hit.BlockPosition, BuiltinBlocks.Air.DefaultState);
        var position = hit.BlockPosition;
        world.PlaySoundAt(BuiltinSoundEvents.BlockBreak, new(position.X + 0.5, position.Y + 0.5, position.Z + 0.5));
        return new InteractionResult(InteractionStatus.Success, position);
    }

    internal void Destroy()
    {
        foreach (var player in PlayerManager.OnlinePlayers.ToArray())
            PlayerManager.Remove(player);
        WorldManager.Destroy();
    }

    private static HashSet<ChunkPos> GetInterestChunks(ServerWorld world, ChunkPos? interestCenter)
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
            if (world.Chunks.TryGetChunk(position, out _))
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

    private static List<EntitySpawn>? CaptureSpawns(Player viewer, ref int remaining, PacketBuffer? buffer)
    {
        List<EntitySpawn>? spawned = null;
        foreach (var entity in viewer.World.Entities)
        {
            if (viewer.KnownEntities.Contains(entity.NetworkId) || !IsVisible(viewer, entity))
                continue;
            var spawn = EntitySpawn.Capture(entity, buffer: buffer ??= new());
            ReserveMinimumBytes(ref remaining, PacketData.MinimumSpawnHeaderBytes + spawn.Fields.Length);
            (spawned ??= []).Add(spawn);
        }

        return spawned;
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