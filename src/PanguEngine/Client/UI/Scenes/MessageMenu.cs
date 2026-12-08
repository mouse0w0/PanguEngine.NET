using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class MessageMenu : GameUIScene
{
    private readonly Action _buttonAction;

    internal MessageMenu(string title, string message, string buttonText, Action buttonAction)
    {
        _buttonAction = buttonAction;
        var button = new Button
        {
            Content = buttonText,
            MinHeight = 30
        };
        button.Click += (_, _) => InvokeButtonAction();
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
        panel.Children.Add(new Text
        {
            Content = message,
            Wrapping = TextWrapping.Wrap,
            Alignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(button);
        Root = new Panel
        {
            Background = new SolidColorBrush(Color.Black),
            Children = { panel }
        };
    }

    internal void InvokeButtonAction() => _buttonAction();
}