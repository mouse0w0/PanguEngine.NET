using System.Globalization;
using PanguEngine.Client.Game;
using PanguEngine.Network;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Client.UI.Huds;

/// <summary>Shows online players across all worlds while the player list action is held.</summary>
internal sealed class PlayerListHud : Hud
{
    private ClientGame? _game;
    private IReadOnlyList<PlayerInfo>? _displayed;
    private Text[] _pingLabels = [];
    private IDisposable? _viewportSubscription;

    internal PlayerListHud() : base(new StackPanel { Visibility = Visibility.Collapsed })
    {
        Root.Classes.Add("player-list");
    }

    protected override void OnGameStarted(ClientGame game)
    {
        _game = game;
        var surface = Root.Window!.Surface!;
        ApplyViewportMode(surface.Bounds);
        _viewportSubscription = surface.Subscribe(Surface.BoundsProperty,
            (_, change) => ApplyViewportMode(change.NewValue));
    }

    protected override void OnFrameUpdate(double alpha)
    {
        if (_game is not { IsPlayerListRequested: true } game)
        {
            SetVisibility(Visibility.Collapsed);
            return;
        }

        var players = game.OnlinePlayers;
        if (!ReferenceEquals(players, _displayed))
        {
            Refresh(players);
            _displayed = players;
        }

        SetVisibility(Visibility.Visible);
    }

    protected override void OnGameClosing(ClientGame game)
    {
        _viewportSubscription!.Dispose();
        _viewportSubscription = null;
        SetVisibility(Visibility.Collapsed);
        ((StackPanel)Root).Children.Clear();
        _pingLabels = [];
        _displayed = null;
        _game = null;
    }

    protected override void OnDestroy() => _viewportSubscription?.Dispose();

    private void SetVisibility(Visibility visibility)
    {
        if (Root.Visibility != visibility)
            Root.Visibility = visibility;
    }

    private void ApplyViewportMode(Rect bounds)
    {
        if (bounds.Width < 640 || bounds.Height < 540)
            Root.Classes.Add("player-list-compact");
        else
            Root.Classes.Remove("player-list-compact");
    }

    private void Refresh(IReadOnlyList<PlayerInfo> players)
    {
        if (_displayed is { } previous && SameMembers(previous, players))
        {
            for (var i = 0; i < players.Count; i++)
            {
                if (previous[i].Ping != players[i].Ping)
                    _pingLabels[i].Content = FormatPing(players[i].Ping);
            }

            return;
        }

        RebuildRows(players);
    }

    private static bool SameMembers(IReadOnlyList<PlayerInfo> previous, IReadOnlyList<PlayerInfo> players)
    {
        if (previous.Count != players.Count)
            return false;

        for (var i = 0; i < players.Count; i++)
        {
            if (previous[i].NetworkId != players[i].NetworkId || previous[i].Username != players[i].Username)
                return false;
        }

        return true;
    }

    private void RebuildRows(IReadOnlyList<PlayerInfo> players)
    {
        var rows = ((StackPanel)Root).Children;
        rows.Clear();
        var header = CreateRow($"在线玩家 ({players.Count})", "延迟", out _);
        header.Classes.Add("player-list-header");
        rows.Add(header);
        _pingLabels = new Text[players.Count];
        var order = Enumerable.Range(0, players.Count)
            .OrderBy(i => players[i].Username, StringComparer.OrdinalIgnoreCase);
        foreach (var i in order)
        {
            var player = players[i];
            rows.Add(CreateRow(player.Username, FormatPing(player.Ping), out _pingLabels[i]));
        }
    }

    private static DockPanel CreateRow(string name, string ping, out Text latency)
    {
        latency = new Text { Content = ping };
        latency.Classes.Add("player-ping");
        DockPanel.SetDock(latency, Dock.Right);
        return new DockPanel { Children = { latency, new Text { Content = name } } };
    }

    internal static string FormatPing(TimeSpan? ping) => ping is { } measured
        ? string.Create(CultureInfo.InvariantCulture, $"{measured.TotalMilliseconds:F0} ms")
        : "--";
}