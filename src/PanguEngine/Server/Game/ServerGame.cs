using PanguEngine.Audio;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Entities.Components;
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
    private readonly PlayerFreeFlightUpdater _movement = new();
    private readonly Dictionary<uint, PlayerEntity> _players = [];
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
        var position = new Vector3D<double>(8, 22, 24);
        var entity = World.Entities.Spawn(BuiltinEntityTypes.Player, new EntitySpawnBuilder()
            .Add(BuiltinEntityComponents.Position, new PositionComponent(position, position))
            .Add(BuiltinEntityComponents.Rotation, new RotationComponent(-90, -20))
            .Add(BuiltinEntityComponents.MoveIntent, default));
        _players.Add(entity.NetworkId, entity);
        return entity;
    }

    /// <summary>Removes a player entity from the authoritative world.</summary>
    internal void RemovePlayerEntity(PlayerEntity entity)
    {
        World.Entities.Destroy(entity.Handle);
        _players.Remove(entity.NetworkId);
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
        if (advance)
            Advance();
        CaptureTickChanges();
        return new WorldUpdatePacket(Tick, CaptureAllPlayers(), _tickChanges);
    }

    internal void AdvanceTick(bool advance = true)
    {
        if (advance)
            Advance();
        CaptureTickChanges();
    }

    internal void ClearInput()
    {
        foreach (var player in _players.Values)
            player.SetMoveIntent(default);
    }

    /// <summary>Identifies gameplay input that is still applied during the final server round.</summary>
    internal static bool IsFinalInput(ServerboundPacket packet) => packet is InputStatePacket or InteractionPacket;

    internal static void ApplyInput(PlayerEntity player, InputStatePacket input)
    {
        player.SetMoveIntent(new MoveIntentComponent(input.Forward, input.Right));
        player.SetRotation(new RotationComponent(input.Yaw, input.Pitch));
    }

    internal InteractionResult ApplyInteraction(Player player, InteractionPacket packet)
    {
        var entity = player.Entity;
        var ray = new Ray3D<double>(entity.Position.Current, EntityPoseMath.GetForward(packet.Yaw, packet.Pitch));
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

    private void Advance()
    {
        _movement.Update(World.Entities);
        Tick++;
    }

    private HashSet<ChunkPos> GetInterestChunks(ChunkPos center)
    {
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

    private PlayerState[] CapturePlayers(Player viewer)
    {
        var states = new PlayerState[_players.Count];
        var count = 0;
        foreach (var entry in _players)
        {
            if (IsInInterestArea(viewer, GetChunkPosition(entry.Value)))
                states[count++] = CreatePlayerState(entry.Key, entry.Value);
        }

        if (count != states.Length)
            Array.Resize(ref states, count);
        return states;
    }

    private PlayerState[] CaptureAllPlayers()
    {
        var states = new PlayerState[_players.Count];
        var index = 0;
        foreach (var entry in _players)
            states[index++] = CreatePlayerState(entry.Key, entry.Value);
        return states;
    }

    private void CaptureTickChanges() => _tickChanges = World.CaptureBlockChanges();

    private static PlayerState CreatePlayerState(uint networkId, PlayerEntity player) =>
        new(networkId, GetPose(player), BuiltinIdTables.Item.GetId(player.HeldItem));

    private static int CompareChunkPositions(ChunkPos left, ChunkPos right)
    {
        var result = left.X.CompareTo(right.X);
        if (result != 0)
            return result;
        result = left.Y.CompareTo(right.Y);
        return result != 0 ? result : left.Z.CompareTo(right.Z);
    }

    private static ChunkPos GetChunkPosition(PlayerEntity entity)
    {
        var position = entity.Position.Current;
        return new ChunkPos(
            checked((int)Math.Floor(position.X / Chunk.SizeX)),
            checked((int)Math.Floor(position.Y / Chunk.SizeY)),
            checked((int)Math.Floor(position.Z / Chunk.SizeZ)));
    }

    private static bool IsInInterestArea(Player viewer, ChunkPos position) =>
        Math.Abs((long)position.X - viewer.InterestCenter.X) <= HorizontalInterestRadius &&
        Math.Abs((long)position.Y - viewer.InterestCenter.Y) <= VerticalInterestRadius &&
        Math.Abs((long)position.Z - viewer.InterestCenter.Z) <= HorizontalInterestRadius;

    private static PlayerPose GetPose(PlayerEntity player)
    {
        var rotation = player.Rotation;
        return new PlayerPose(player.Position.Current, rotation.Yaw, rotation.Pitch);
    }
}