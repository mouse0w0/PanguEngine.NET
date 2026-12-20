using System.Diagnostics;
using PanguEngine.Client.Game;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Client.UI.Huds;

internal sealed class ChatHud : Hud
{
    private static readonly TimeSpan MessageLifetime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan MessageFadeStart = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MessageFadeDuration = MessageLifetime - MessageFadeStart;

    private readonly StackPanel _messages = new() { VerticalAlignment = VerticalAlignment.Bottom, Spacing = 2 };
    private readonly List<(Text Text, long ReceivedAt)> _displayedMessages = [];
    private ChatHistory? _history;
    private long? _oldestDisplayedAt;

    internal ChatHud() : base(new Panel { Visibility = Visibility.Collapsed })
    {
        Root.Classes.Add("chat");
        var viewport = new Panel { ClipToBounds = true, Children = { _messages } };
        var history = new Panel { Children = { viewport } };
        history.Classes.Add("chat-history");
        ((Panel)Root).Children.Add(history);
    }

    protected override void OnGameStarted(ClientGame game)
    {
        _history = game.Chat;
        _history.Changed += RefreshMessages;
        RefreshMessages();
    }

    protected override void OnFrameUpdate(double alpha)
    {
        var now = Stopwatch.GetTimestamp();
        if (_oldestDisplayedAt is { } oldestReceivedAt &&
            Stopwatch.GetElapsedTime(oldestReceivedAt, now) >= MessageLifetime)
            RefreshMessages();
        else
        {
            foreach (var (text, receivedAt) in _displayedMessages)
                text.Opacity = GetOpacity(receivedAt, now);
        }

        Root.Visibility = _messages.Children.Count != 0 && ClientEngine.Current.Ui.CurrentMenu is not ChatMenu
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    protected override void OnGameClosing(ClientGame game)
    {
        game.Chat.Changed -= RefreshMessages;
        _history = null;
        RefreshMessages();
    }

    private void RefreshMessages()
    {
        var now = Stopwatch.GetTimestamp();
        _messages.Children.Clear();
        _displayedMessages.Clear();
        _oldestDisplayedAt = null;
        if (_history is not null)
        {
            foreach (var (message, receivedAt) in _history.GetRecentVisibleMessages(MessageLifetime).TakeLast(5))
            {
                _oldestDisplayedAt ??= receivedAt;
                var text = new Text
                {
                    Content = message.Text,
                    Wrapping = TextWrapping.Wrap,
                    Opacity = GetOpacity(receivedAt, now)
                };
                _displayedMessages.Add((text, receivedAt));
                _messages.Children.Add(text);
            }
        }
    }

    private static double GetOpacity(long receivedAt, long now) =>
        GetOpacity(Stopwatch.GetElapsedTime(receivedAt, now));

    /// <summary>
    /// Calculates the opacity for a message at the specified age.
    /// </summary>
    /// <param name="age">The elapsed time since the message was received.</param>
    /// <returns>One during the display period, a linear fade value, or zero after expiration.</returns>
    internal static double GetOpacity(TimeSpan age)
    {
        if (age <= MessageFadeStart)
            return 1;
        if (age >= MessageLifetime)
            return 0;
        return 1 - (age - MessageFadeStart).TotalSeconds / MessageFadeDuration.TotalSeconds;
    }
}