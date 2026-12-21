using PanguEngine.Audio;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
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
    private WorldUpdatePacket.BlockChange[] _tickChanges = [];

    internal ServerGame()
    {
        PlayerManager = new PlayerManager(this);
        World = new ServerWorld(PlayerManager.OnlinePlayers);
        FlatWorldGenerator.Generate(World);
    }

    /// <summary>The authoritative world, accessed only from the server thread.</summary>
    public ServerWorld World { get; }

    /// <summary>The play-phase players belonging to this game, accessed from the server game thread.</summary>
    public PlayerManager PlayerManager { get; }

    internal long Tick { get; private set; }

    /// <summary>Creates a player entity in the authoritative world.</summary>
    internal PlayerEntity SpawnPlayerEntity()
    {
        var entity = BuiltinEntityTypes.Player.Create();
        entity.Position = new(8, 22, 24);
        entity.Yaw = -90;
        entity.Pitch = -20;
        return World.Entities.Spawn(entity);
    }

    internal InitialWorldStatePacket CreateInitial(Player player) =>
        new(Tick, player.Entity.NetworkId, StepSeconds, CapturePlayers(player));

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

    internal WorldUpdatePacket CreateUpdate(Player viewer)
    {
        var players = CapturePlayers(viewer);
        var changes = new WorldUpdatePacket.BlockChange[_tickChanges.Length];
        var changeCount = 0;
        foreach (var change in _tickChanges)
        {
            if (IsInInterestArea(viewer, change.Position.ToChunkPos()))
                changes[changeCount++] = change;
        }

        if (changeCount != changes.Length)
            Array.Resize(ref changes, changeCount);
        return new WorldUpdatePacket(Tick, players, changes);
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

    internal void BeginTick() => World.BeginTick();

    internal void Apply(Player player, IReadOnlyList<ServerboundPacket> packets, bool shutdown = false)
    {
        foreach (var packet in packets)
        {
            if (shutdown && !IsFinalInput(packet))
                continue;
            packet.Type.Handle(player, packet);
        }
    }

    internal WorldUpdatePacket FinishTick(bool advance = true)
    {
        AdvanceTick(advance);
        return new WorldUpdatePacket(Tick, CapturePlayers(), _tickChanges);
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

    internal void ClearInput()
    {
        foreach (var player in PlayerManager.OnlinePlayers)
        {
            player.Entity.MoveForward = 0;
            player.Entity.MoveRight = 0;
        }
    }

    /// <summary>Identifies gameplay input that is still applied during the final server round.</summary>
    internal static bool IsFinalInput(ServerboundPacket packet) => packet is InputStatePacket or InteractionPacket;

    internal static void ApplyInput(PlayerEntity player, InputStatePacket input)
    {
        player.MoveForward = input.Forward;
        player.MoveRight = input.Right;
        player.Yaw = input.Yaw;
        player.Pitch = input.Pitch;
    }

    internal InteractionResult ApplyInteraction(Player player, InteractionPacket packet)
    {
        var entity = player.Entity;
        var ray = new Ray3D<double>(entity.Position, EntityPoseMath.GetForward(packet.Yaw, packet.Pitch));
        var hasHit = BlockRaycaster.TryRaycast(World, ray, 5, out var hit);
        if (packet.Action == InteractionAction.Use)
        {
            var context = new ItemUseContext(player, ray, hasHit ? hit : null);
            return entity.HeldItem.Use(context);
        }

        if (!hasHit)
            return new InteractionResult(InteractionStatus.NoHit);

        if (packet.Action == InteractionAction.Pick)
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

    private PlayerState[] CapturePlayers(Player? viewer = null)
    {
        var players = PlayerManager.OnlinePlayers;
        var states = new PlayerState[players.Count];
        var count = 0;
        foreach (var player in players)
        {
            var entity = player.Entity;
            if (viewer is not null && player != viewer && !IsInInterestArea(viewer, GetChunkPosition(entity)))
                continue;
            var pose = new PlayerPose(entity.Position, entity.Yaw, entity.Pitch);
            states[count++] = new PlayerState(entity.NetworkId, pose, BuiltinIdTables.Item.GetId(entity.HeldItem));
        }

        if (count != states.Length)
            Array.Resize(ref states, count);
        return states;
    }

    private static int CompareChunkPositions(ChunkPos left, ChunkPos right)
    {
        var result = left.X.CompareTo(right.X);
        if (result != 0)
            return result;
        result = left.Y.CompareTo(right.Y);
        return result != 0 ? result : left.Z.CompareTo(right.Z);
    }

    private static ChunkPos? GetChunkPosition(PlayerEntity entity)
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