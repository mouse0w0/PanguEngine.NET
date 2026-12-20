using PanguEngine.Chat;
using PanguEngine.Client.Game;
using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.Registries;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Input;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class ChatMenu : GameMenu
{
    private readonly ClientGame _game;
    private readonly StackPanel _filters = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Dictionary<MessageCategory, ToggleButton> _filterButtons = [];
    private readonly StackPanel _messages = new() { Spacing = 2 };
    private readonly ScrollView _scroll;
    private readonly TextBox _editor;
    private readonly Text _error = new() { Wrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private bool _scrollToEnd;

    internal ChatMenu(ClientGame game, string initialText)
    {
        _game = game;
        CloseOnEscape = true;
        _scroll = new ScrollView
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = _messages
        };
        _scroll.Classes.Add("chat-history");
        _scroll.PropertyChanged += (_, args) =>
        {
            if (args.Property == ScrollView.OffsetProperty && !IsAtEnd)
                _scrollToEnd = false;
        };
        var filterBar = new ScrollView
        {
            Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _filters
        };
        filterBar.Classes.Add("chat-filters");
        filterBar.PointerWheel += OnFilterWheel;
        _editor = new TextBox { Text = initialText };
        _editor.Classes.Add("chat-input");
        _editor.KeyDown += OnEditorKeyDown;

        var controls = new DockPanel { Children = { _editor, filterBar } };
        controls.Classes.Add("chat-controls");
        DockPanel.SetDock(_editor, Dock.Bottom);
        var panel = new DockPanel { Children = { controls, _error, _scroll } };
        panel.Classes.Add("chat");
        DockPanel.SetDock(controls, Dock.Bottom);
        DockPanel.SetDock(_error, Dock.Bottom);
        Content = new Panel { Children = { panel } };
    }

    internal void FocusInput()
    {
        _editor.Focus();
        _editor.Select(_editor.Text.Length, 0);
    }

    protected override void OnOpened()
    {
        _game.Chat.BeginInput();
        _game.Chat.Changed += Refresh;
        Refresh();
        _scroll.ScrollTo(0, double.MaxValue);
    }

    protected override void OnClosing() => _game.Chat.Changed -= Refresh;

    protected override void OnFrameUpdate(double alpha)
    {
        if (_scrollToEnd && _scroll.IsArrangeValid)
        {
            _scrollToEnd = false;
            _scroll.ScrollTo(0, double.MaxValue);
        }
    }

    protected override bool OnKeyDown(Key key, KeyModifiers modifiers, bool isRepeat)
    {
        if (key is not (Key.Enter or Key.KeypadEnter))
            return base.OnKeyDown(key, modifiers, isRepeat);

        if (!isRepeat)
            Submit();
        return true;
    }

    private static void OnFilterWheel(object? sender, PointerWheelEventArgs args)
    {
        if (args.DeltaX != 0 || (args.Modifiers & KeyModifiers.Shift) != 0)
            return;

        var bar = (ScrollView)sender!;
        var step = UIToolkit.GetWheelScrollStep(UIToolkit.WheelScrollLines, bar.SmallChange, bar.Viewport.Width);
        var before = bar.Offset;
        bar.ScrollBy(-args.DeltaY * step, 0);
        args.Handled = bar.Offset != before;
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Modifiers != KeyModifiers.None || args.Key is not (Key.Up or Key.Down))
            return;

        var direction = args.Key == Key.Up ? -1 : 1;
        _editor.Text = _game.Chat.BrowseInput(direction, _editor.Text);
        _editor.Select(_editor.Text.Length, 0);
        args.Handled = true;
    }

    private void Submit()
    {
        var text = _editor.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            Close();
            return;
        }

        if (!ChatMessage.IsValidText(text, ChatMessage.MaxInputBytes))
        {
            ShowError($"消息必须是单行文本，且不能超过 {ChatMessage.MaxInputBytes} 字节。");
            return;
        }

        if (_game.TrySubmitChat(text))
            Close();
        else
            ShowError("无法发送消息。");
    }

    private void ShowError(string text)
    {
        _error.Content = text;
        _error.Visibility = Visibility.Visible;
        _editor.Focus();
    }

    private bool IsAtEnd => _scroll.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height;

    private void Refresh()
    {
        _scrollToEnd |= _scroll.Visibility == Visibility.Collapsed || IsAtEnd;
        RefreshFilters();
        _messages.Children.Clear();
        foreach (var message in _game.Chat.VisibleMessages)
            _messages.Children.Add(new Text { Content = message.Text, Wrapping = TextWrapping.Wrap });
        _scroll.Visibility = _messages.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RefreshFilters()
    {
        var index = 0;
        foreach (var entry in BuiltinIdTables.MessageCategory.Entries)
        {
            var category = entry.Value;
            if (!_game.Chat.IsAvailable(category))
                continue;
            if (!_filterButtons.TryGetValue(category, out var button))
            {
                button = new ToggleButton { Content = category.DisplayName };
                button.Classes.Add("chat-filter");
                button.Classes.Add(GetFilterClass(entry.Key));
                button.Click += (_, _) => _game.Chat.SetEnabled(category, button.IsChecked);
                button.KeyDown += (_, args) =>
                {
                    if (args.Key is Key.Enter or Key.KeypadEnter)
                        args.Handled = OnKeyDown(args.Key, args.Modifiers, args.IsRepeat);
                };
                _filterButtons.Add(category, button);
                _filters.Children.Insert(index, button);
            }

            button.IsChecked = _game.Chat.IsEnabled(category);
            index++;
        }
    }

    private static string GetFilterClass(ResourceKey key) =>
        "chat-filter-" + key.ToString().Replace(':', '-').Replace("_", "__").Replace(".", "_d").Replace("/", "_s");
}