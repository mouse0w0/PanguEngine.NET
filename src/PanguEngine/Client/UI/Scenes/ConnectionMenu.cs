using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Network;
using PanguEngine.Server;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class ConnectionMenu : GameUIScene
{
    private readonly ClientEngine _engine;
    private readonly TextBox _address;
    private readonly TextBox _username;
    private readonly Text _error = new() { Wrapping = TextWrapping.Wrap };

    internal ConnectionMenu(ClientEngine engine)
    {
        _engine = engine;
        _address = new TextBox { Text = engine.ConnectionAddress, Placeholder = "IP 或域名[:端口]", MinHeight = 30 };
        _username = new TextBox { Text = engine.ConnectionUsername, MinHeight = 30 };
        var connect = new Button { Content = "连接", MinHeight = 30 };
        var back = new Button { Content = "返回", MinHeight = 30 };
        connect.Click += (_, _) => Connect();
        back.Click += (_, _) => Return();
        var buttons = new Grid
        {
            ColumnDefinitions = new(GridLength.Star, GridLength.Star),
            ColumnSpacing = 8,
            Children = { connect, back }
        };
        Grid.SetColumn(back, 1);
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 8,
            Width = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8),
            Padding = new Thickness(16)
        };
        panel.Children.Add(new Text
            { Content = "连接服务器", FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new Text { Content = "服务器地址" });
        panel.Children.Add(_address);
        panel.Children.Add(new Text { Content = "用户名" });
        panel.Children.Add(_username);
        panel.Children.Add(_error);
        panel.Children.Add(buttons);
        Root = new Panel
        {
            Background = new SolidColorBrush(Color.Black),
            Children = { panel }
        };
    }

    internal void Connect()
    {
        NetworkAddress address;
        try
        {
            address = NetworkAddress.Parse(_address.Text);
            PlayerNames.Validate(_username.Text);
        }
        catch (Exception error) when (error is FormatException or InvalidDataException)
        {
            _error.Content = error.Message;
            return;
        }

        _error.Content = string.Empty;
        _engine.BeginGame(_username.Text, address);
    }

    internal void Return() => _engine.Ui.Open(new MainMenu(_engine));

    protected override void OnClosed()
    {
        _engine.ConnectionAddress = _address.Text;
        _engine.ConnectionUsername = _username.Text;
    }
}