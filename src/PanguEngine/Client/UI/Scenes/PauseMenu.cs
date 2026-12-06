using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Client.UI.Scenes;

internal sealed class PauseMenu : GameUIScene
{
    internal PauseMenu()
        : base(CreateRoot())
    {
        PausesGame = true;
        CloseOnEscape = true;
    }

    private static UIElement CreateRoot()
    {
        var title = new Text
        {
            Content = "游戏已暂停",
            FontSize = 24,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var resumeButton = new Button { Content = "回到游戏", MinWidth = 220, MinHeight = 42 };
        var mainMenuButton = new Button { Content = "返回主菜单", MinWidth = 220, MinHeight = 42 };
        var exitButton = new Button
        {
            Content = "退出游戏",
            MinWidth = 220,
            MinHeight = 42
        };
        exitButton.Classes.Add("danger");
        resumeButton.Click += (_, _) => ClientEngine.Current.Ui.Close();
        mainMenuButton.Click += (_, _) => ClientEngine.Current.EndGame();
        exitButton.Click += (_, _) => ClientEngine.Current.RequestShutdown();

        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 12,
            Width = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(24)
        };
        panel.Children.Add(title);
        panel.Children.Add(resumeButton);
        panel.Children.Add(mainMenuButton);
        panel.Children.Add(exitButton);

        var mask = new Panel
        {
            Background = new SolidColorBrush(0, 0, 0, 128),
            Children = { panel }
        };
        return mask;
    }
}
