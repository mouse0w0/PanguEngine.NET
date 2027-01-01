using System.Diagnostics.CodeAnalysis;
using PanguEngine.Registries;
using PanguEngine.Server.Game;

namespace PanguEngine.Server.World;

/// <summary>Owns the resident worlds of one game on the server game thread.</summary>
public sealed class ServerWorldManager
{
    private const int MaxKeyBytes = 2030;

    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly Dictionary<int, ServerWorld> _byId = [];
    private readonly Dictionary<ResourceKey, ServerWorld> _byKey = [];
    private long _nextWorldId;
    private bool _simulating;
    private bool _destroyed;

    internal ServerWorldManager() => DefaultWorld = Create(ResourceKey.Create("pangu", "overworld"));

    /// <summary>The world in which new players start.</summary>
    public ServerWorld DefaultWorld { get; }

    /// <summary>The live collection of resident worlds, in no defined order.</summary>
    public IReadOnlyCollection<ServerWorld> Worlds => _byId.Values;

    /// <summary>Gets the world with the specified identifier.</summary>
    /// <exception cref="KeyNotFoundException">The identifier is unknown.</exception>
    public ServerWorld Get(int worldId) => _byId[worldId];

    /// <summary>Gets the world with the specified logical key.</summary>
    /// <exception cref="KeyNotFoundException">The key is unknown.</exception>
    public ServerWorld Get(ResourceKey key) => _byKey[key];

    /// <summary>Looks up a resident world by identifier.</summary>
    public bool TryGet(int worldId, [NotNullWhen(true)] out ServerWorld? world) =>
        _byId.TryGetValue(worldId, out world);

    /// <summary>Looks up a resident world by logical key.</summary>
    public bool TryGet(ResourceKey key, [NotNullWhen(true)] out ServerWorld? world) =>
        _byKey.TryGetValue(key, out world);

    /// <summary>Generates a new flat world with a unique key and a game-local identifier.</summary>
    /// <param name="key">The logical key, including the namespace and separator, up to 2030 UTF-8 bytes.</param>
    /// <param name="dayLengthTicks">The number of simulation steps in one day, by default 24 minutes of simulation.</param>
    /// <param name="startTime">The initial time of day, or 08:00 when omitted.</param>
    /// <returns>The newly registered world.</returns>
    /// <exception cref="ArgumentException">The key is too long for a world list entry.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The day length is not positive.</exception>
    /// <exception cref="InvalidOperationException">The key is taken, identifiers are exhausted, or creation is not allowed now.</exception>
    public ServerWorld Create(ResourceKey key, int dayLengthTicks = 24 * 60 * ServerGame.TicksPerSecond,
        TimeOnly? startTime = null)
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("World creation requires the server game thread.");
        if (_simulating || _destroyed)
            throw new InvalidOperationException("Cannot create a world during simulation or after shutdown.");
        if (key.Namespace.Length + 1 + key.Path.Length > MaxKeyBytes)
            throw new ArgumentException($"World keys must be at most {MaxKeyBytes} UTF-8 bytes.", nameof(key));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dayLengthTicks);
        if (_byKey.ContainsKey(key))
            throw new InvalidOperationException($"World key already exists: {key}.");
        if (_nextWorldId > int.MaxValue)
            throw new InvalidOperationException("No world identifiers remain.");

        var world = new ServerWorld((int)_nextWorldId, key, dayLengthTicks, startTime ?? new TimeOnly(8, 0));
        FlatWorldGenerator.Generate(world);
        _byId.EnsureCapacity(_byId.Count + 1);
        _byKey.EnsureCapacity(_byKey.Count + 1);
        _byId.Add(world.Id, world);
        _byKey.Add(key, world);
        _nextWorldId++;
        return world;
    }

    internal void BeginSimulation() => _simulating = true;
    internal void EndSimulation() => _simulating = false;

    internal void Destroy()
    {
        _destroyed = true;
        foreach (var world in _byId.Values)
            world.Destroy();
    }
}