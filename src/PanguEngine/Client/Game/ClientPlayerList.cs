using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;

namespace PanguEngine.Client.Game;

/// <summary>Tracks server-wide membership for one client session across world changes.</summary>
internal sealed class ClientPlayerList(string username)
{
    private readonly Dictionary<uint, PlayerInfo> _byId = [];
    private uint _localNetworkId;

    internal IReadOnlyList<PlayerInfo> Players { get; private set; } = [];
    internal PlayerInfo? LocalPlayer => _byId.Count == 0 ? null : _byId[_localNetworkId];

    internal void Add(IReadOnlyList<PlayerInfo> players)
    {
        if (_byId.Count + players.Count > NetworkLimits.MaxConnections)
            throw new ConnectionClosedException("Too many online players.");

        if (_byId.Count == 0)
            _localNetworkId = FindLocalNetworkId(players);
        else
        {
            foreach (var player in players)
            {
                if (_byId.ContainsKey(player.NetworkId) ||
                    Players.Any(p => string.Equals(p.Username, player.Username, StringComparison.OrdinalIgnoreCase)))
                    throw new ConnectionClosedException("The player is already online.");
            }
        }

        foreach (var player in players)
            _byId.Add(player.NetworkId, player);
        Players = _byId.Values.ToArray();
    }

    private uint FindLocalNetworkId(IReadOnlyList<PlayerInfo> players)
    {
        foreach (var player in players)
        {
            if (string.Equals(player.Username, username, StringComparison.OrdinalIgnoreCase))
                return player.NetworkId;
        }

        throw new ConnectionClosedException("The online player list does not include the local player.");
    }

    internal void Remove(IReadOnlyList<uint> networkIds)
    {
        foreach (var id in networkIds)
        {
            if (id == _localNetworkId || !_byId.ContainsKey(id))
                throw new ConnectionClosedException("Cannot remove the local player or an unknown player.");
        }

        foreach (var id in networkIds)
            _byId.Remove(id);
        Players = _byId.Values.ToArray();
    }

    internal void UpdatePings(IReadOnlyList<PlayerPing> pings)
    {
        if (!MatchesRoster(pings))
            throw new ConnectionClosedException("The ping update does not match the online player list.");

        var changed = false;
        for (var i = 0; i < pings.Count; i++)
        {
            var ping = pings[i];
            var player = _byId[ping.NetworkId];
            if (player.Ping == ping.Ping)
                continue;

            _byId[ping.NetworkId] = player with { Ping = ping.Ping };
            changed = true;
        }

        if (changed)
            Players = _byId.Values.ToArray();
    }

    private bool MatchesRoster(IReadOnlyList<PlayerPing> pings)
    {
        if (pings.Count != _byId.Count)
            return false;

        for (var i = 0; i < pings.Count; i++)
        {
            if (!_byId.ContainsKey(pings[i].NetworkId))
                return false;
        }

        return true;
    }
}