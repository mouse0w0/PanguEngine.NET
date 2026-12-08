using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class StatusMenu : GameUIScene, IStatusDisplay
{
    private readonly Text _status = new()
    {
        Wrapping = TextWrapping.Wrap,
        Alignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center
    };

    internal StatusMenu(string title, string text)
    {
        _status.Content = text;
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 16,
            Width = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8),
            Padding = new Thickness(16)
        };
        panel.Children.Add(
            new Text { Content = title, FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(_status);
        Root = new Panel
        {
            Background = new SolidColorBrush(Color.Black),
            Children = { panel }
        };
    }

    /// <inheritdoc/>
    public string Text
    {
        get => _status.Content;
        set => _status.Content = value;
    }
}