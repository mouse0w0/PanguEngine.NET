using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class MainMenu : GameUIScene
{
    internal MainMenu(ClientEngine engine)
    {
        var singleplayer = new Button { Content = "单人游戏", MinHeight = 30 };
        var connect = new Button { Content = "连接服务器", MinHeight = 30 };
        var showcase = new Button { Content = "UI 展示", MinHeight = 30 };
        var exit = new Button { Content = "退出游戏", MinHeight = 30 };
        singleplayer.Click += (_, _) => engine.BeginGame(null, null);
        connect.Click += (_, _) => engine.Ui.Open(new ConnectionMenu(engine));
        showcase.Click += (_, _) => engine.Ui.Open(UIShowcaseScene.CreateForClient());
        exit.Click += (_, _) => engine.RequestShutdown();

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
            { Content = "PanguEngine", FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(singleplayer);
        panel.Children.Add(connect);
        panel.Children.Add(showcase);
        panel.Children.Add(exit);
        Root = new Panel
        {
            Background = new SolidColorBrush(Color.Black),
            Children = { panel }
        };
    }
}