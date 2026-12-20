using System.Diagnostics;
using PanguEngine.Chat;

namespace PanguEngine.Client.Game;

internal sealed class ChatHistory
{
    private const int Capacity = 200;
    private readonly List<(ChatMessage Message, long ReceivedAt)> _messages = [];
    private readonly List<string> _inputs = [];
    private readonly HashSet<MessageCategory> _disabled = [];
    private readonly HashSet<MessageCategory> _receivedCategories = [];
    private int _inputIndex;
    private string _draft = string.Empty;

    internal IEnumerable<ChatMessage> VisibleMessages =>
        _messages.Where(entry => IsEnabled(entry.Message.Category)).Select(entry => entry.Message);

    internal IEnumerable<(ChatMessage Message, long ReceivedAt)> GetRecentVisibleMessages(TimeSpan lifetime)
    {
        var now = Stopwatch.GetTimestamp();
        return _messages.Where(entry => IsEnabled(entry.Message.Category) &&
                                        Stopwatch.GetElapsedTime(entry.ReceivedAt, now) < lifetime);
    }

    internal event Action? Changed;

    internal bool IsAvailable(MessageCategory category) =>
        category.AlwaysVisible || _receivedCategories.Contains(category);

    internal bool IsEnabled(MessageCategory category) => !_disabled.Contains(category);

    internal void SetEnabled(MessageCategory category, bool enabled)
    {
        var changed = enabled ? _disabled.Remove(category) : _disabled.Add(category);
        if (changed)
            Changed?.Invoke();
    }

    internal void Add(ChatMessage message)
    {
        _receivedCategories.Add(message.Category);
        if (_messages.Count == Capacity)
            _messages.RemoveAt(0);
        _messages.Add((message, Stopwatch.GetTimestamp()));
        Changed?.Invoke();
    }

    internal void RecordInput(string input)
    {
        if (_inputs.Count == Capacity)
            _inputs.RemoveAt(0);
        _inputs.Add(input);
        BeginInput();
    }

    internal void BeginInput()
    {
        _inputIndex = _inputs.Count;
        _draft = string.Empty;
    }

    internal string BrowseInput(int direction, string current)
    {
        var next = Math.Clamp(_inputIndex + direction, 0, _inputs.Count);
        if (next == _inputIndex)
            return current;

        if (_inputIndex == _inputs.Count)
            _draft = current;
        _inputIndex = next;
        return next == _inputs.Count ? _draft : _inputs[next];
    }
}
