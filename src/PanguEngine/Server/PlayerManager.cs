using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Server.Game;
using PanguEngine.World.Entities;

namespace PanguEngine.Server;

/// <summary>Tracks the players in a server game's play phase.</summary>
/// <remarks>Access play-phase players and enumerate the live collection from the server game thread.</remarks>
public sealed class PlayerManager
{
    private readonly ServerGame _game;
    private readonly Dictionary<Guid, Player> _players = [];
    private readonly Dictionary<uint, Player> _playersByNetworkId = [];
    private readonly Dictionary<string, Player> _playersByUsername = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Player> _joining = [];
    private List<uint>? _removed;
    private uint _nextNetworkId;
    private long? _firstPublicationAt;
    private long _pingPeriod;

    /// <summary>Creates the player manager for a server game.</summary>
    /// <param name="game">The game that owns the players.</param>
    internal PlayerManager(ServerGame game) => _game = game;

    /// <summary>The live, read-only collection of players in the play phase.</summary>
    public IReadOnlyCollection<Player> OnlinePlayers => _players.Values;

    /// <summary>Attempts to find a player by identifier.</summary>
    /// <param name="id">The player identifier.</param>
    /// <param name="player">The player when found, or null.</param>
    /// <returns>Whether the player is in the play phase.</returns>
    public bool TryGetPlayer(Guid id, [NotNullWhen(true)] out Player? player) => _players.TryGetValue(id, out player);

    public bool TryGetPlayer(uint networkId, [NotNullWhen(true)] out Player? player) =>
        _playersByNetworkId.TryGetValue(networkId, out player);

    /// <summary>Attempts to find a player by username without regard to case.</summary>
    /// <param name="username">The username to find.</param>
    /// <param name="player">The player when found, or null.</param>
    /// <returns>Whether the player is in the play phase.</returns>
    public bool TryGetPlayer(string username, [NotNullWhen(true)] out Player? player) =>
        _playersByUsername.TryGetValue(username, out player);

    internal Player Add(string username, PlayerEntity entity, RemoteSession session)
    {
        var player = new Player(_game, AllocateNetworkId(), username, entity, session);
        _players.Add(player.Id, player);
        _playersByNetworkId.Add(player.NetworkId, player);
        _playersByUsername.Add(player.Username, player);
        player.World.AddPlayer(player);
        _joining.Add(player);
        return player;
    }

    private uint AllocateNetworkId()
    {
        uint id;
        do
        {
            id = _nextNetworkId;
            _nextNetworkId = unchecked(id + 1);
        } while (_playersByNetworkId.ContainsKey(id) || _removed?.Contains(id) == true);

        return id;
    }

    internal void Remove(Player player)
    {
        player.PendingTransfer = null;
        var world = player.World;
        world.RemovePlayer(player);
        world.Entities.Remove(player.Entity);
        player.ClearKnownEntities();
        _players.Remove(player.Id);
        _playersByNetworkId.Remove(player.NetworkId);
        _playersByUsername.Remove(player.Username);
        if (!_joining.Remove(player))
            (_removed ??= []).Add(player.NetworkId);
    }

    /// <summary>Publishes membership changes and the independent periodic ping update after admission.</summary>
    /// <param name="timestamp">The server's monotonic timestamp at the publication boundary.</param>
    internal void PublishPlayerListIfDue(long timestamp)
    {
        if (_players.Count == 0)
        {
            _removed = null;
            return;
        }

        _firstPublicationAt ??= timestamp;
        var elapsed = Stopwatch.GetElapsedTime(_firstPublicationAt.Value, timestamp);
        var period = elapsed.Ticks / NetworkLimits.PlayerListPingInterval.Ticks;
        var pingDue = period != _pingPeriod;
        if (_joining.Count == 0 && _removed is null && !pingDue)
            return;
        _pingPeriod = period;

        var hasExisting = _players.Count > _joining.Count;
        var initial = _joining.Count > 0 ? new PlayerInfo[_players.Count] : null;
        var added = initial is not null && hasExisting ? new PlayerInfo[_joining.Count] : null;
        var pings = pingDue && hasExisting ? new PlayerPing[_players.Count] : null;
        if (initial is not null || pings is not null)
        {
            var index = 0;
            var addedIndex = 0;
            foreach (var player in _players.Values)
            {
                var ping = player.Ping;
                if (initial is not null)
                {
                    var info = new PlayerInfo(player.NetworkId, player.Username, ping);
                    initial[index] = info;
                    if (added is not null && _joining.Contains(player))
                        added[addedIndex++] = info;
                }

                if (pings is not null)
                    pings[index] = new PlayerPing(player.NetworkId, ping);
                index++;
            }
        }

        var welcome = initial is null ? null : new PlayerListAddPacket(initial);
        var remove = _removed is null || !hasExisting ? null : new PlayerListRemovePacket(_removed);
        var add = added is null ? null : new PlayerListAddPacket(added);
        var update = pings is null ? null : new PlayerListPingPacket(pings);
        foreach (var player in _players.Values)
        {
            var session = player.Session;
            if (welcome is not null && _joining.Contains(player))
            {
                session.TryPublish(welcome);
                continue;
            }

            if (remove is not null && !session.TryPublish(remove))
                continue;
            if (add is not null && !session.TryPublish(add))
                continue;
            if (update is not null)
                session.TryPublish(update);
        }

        _joining.Clear();
        _removed = null;
    }
}