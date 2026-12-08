using PanguEngine.Audio;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Server.World;

/// <summary>Stores authoritative block and entity state on the server thread.</summary>
public sealed class ServerWorld : IReadOnlyBlockAccessor
{
    private readonly IReadOnlyCollection<Player> _players;

    internal ServerWorld(IReadOnlyCollection<Player> players)
    {
        _players = players;
        Chunks = new ChunkManager();
        Entities = new EntityManager();
    }

    internal ChunkManager Chunks { get; }
    internal EntityManager Entities { get; }

    /// <summary>Gets the authoritative block state at a world position.</summary>
    public BlockState GetBlock(BlockPos position) => Chunks.GetBlock(position);

    internal void SetBlock(BlockPos position, BlockState state) => Chunks.SetBlock(position, state);

    /// <summary>Requests a spatial sound for online players within the event's broadcast distance.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="position">The world-space sound position.</param>
    /// <param name="volume">The finite, non-negative volume multiplier.</param>
    /// <param name="pitch">The finite, positive pitch multiplier.</param>
    /// <remarks>Call from the server game thread.</remarks>
    public void PlaySoundAt(SoundEvent sound, Vector3D<double> position, float volume = 1, float pitch = 1)
    {
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(position.Z))
            throw new ArgumentOutOfRangeException(nameof(position), "Position components must be finite.");
        if (!float.IsFinite(volume) || volume < 0)
            throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be finite and non-negative.");
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be finite and positive.");

        var packet = new PlaySoundAtPacket(sound, position, volume, pitch, Random.Shared.NextInt64());
        var distance = (double)sound.BroadcastDistance;
        var distanceSquared = distance * distance;
        foreach (var player in _players)
        {
            var offset = player.Entity.Position.Current - position;
            var isInRange = distance == 0
                ? offset.X == 0 && offset.Y == 0 && offset.Z == 0
                : offset.X * offset.X + offset.Y * offset.Y + offset.Z * offset.Z <= distanceSquared;
            if (isInRange)
                player.TrySendPacket(packet);
        }
    }

    internal void Destroy() => Entities.Destroy();
}
