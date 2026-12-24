using PanguEngine.Client.UI.Scenes.Showcase;
using PanguEngine.UI;
using PanguEngine.UI.Controls;

namespace PanguEngine.Tests.Client.UI.Scenes.Showcase;

public sealed class UiShowcaseGalleryTests
{
    [Fact]
    public void WidthChangesReflowCardsAndRowsUseTheTallestCard()
    {
        var gallery = new UiShowcaseGallery(200, 2);
        var first = new Panel { MinHeight = 40 };
        var second = new Panel { MinHeight = 70 };
        var third = new Panel { MinHeight = 30 };
        gallery.Children.Add(first);
        gallery.Children.Add(second);
        gallery.Children.Add(third);

        Arrange(gallery, 500);
        Assert.Equal(first.Bounds.Y, second.Bounds.Y);
        Assert.Equal(70d, first.Bounds.Height);
        Assert.Equal(70d, second.Bounds.Height);
        Assert.True(second.Bounds.X >= first.Bounds.X + first.Bounds.Width);
        Assert.True(third.Bounds.Y >= second.Bounds.Y + second.Bounds.Height);
        Assert.Equal(116d, gallery.DesiredSize.Height);

        Arrange(gallery, 300);
        Assert.Equal(first.Bounds.X, second.Bounds.X);
        Assert.Equal(40d, first.Bounds.Height);
        Assert.Equal(70d, second.Bounds.Height);
        Assert.Equal(30d, third.Bounds.Height);
        Assert.True(second.Bounds.Y >= first.Bounds.Y + first.Bounds.Height);
        Assert.True(third.Bounds.Y >= second.Bounds.Y + second.Bounds.Height);
        Assert.Equal(172d, gallery.DesiredSize.Height);

        Arrange(gallery, 500);
        Assert.Equal(first.Bounds.Y, second.Bounds.Y);
        Assert.Equal(116d, gallery.DesiredSize.Height);
    }

    [Fact]
    public void CollapsedCardsDoNotReserveSlotsAndEmptyGalleryHasNoHeight()
    {
        var gallery = new UiShowcaseGallery(200, 2);
        var collapsed = new Panel { Height = 100, Visibility = Visibility.Collapsed };
        var visible = new Panel { Height = 30 };
        gallery.Children.Add(collapsed);
        gallery.Children.Add(visible);
        Arrange(gallery, 500);
        Assert.Equal(0d, visible.Bounds.X);
        Assert.Equal(0d, visible.Bounds.Y);
        Assert.Equal(30d, gallery.DesiredSize.Height);

        gallery.Children.Clear();
        Arrange(gallery, 500);
        Assert.Equal(0d, gallery.DesiredSize.Height);
    }

    [Fact]
    public void InfiniteWidthUsesFiniteNaturalSize()
    {
        var gallery = new UiShowcaseGallery();
        gallery.Children.Add(new Panel { Width = 80, Height = 40 });
        gallery.Measure(Size.Infinite);
        Assert.Equal(new Size(80, 40), gallery.DesiredSize);
        gallery.Arrange(new Rect(0, 0, gallery.DesiredSize));
        Assert.Equal(80d, gallery.Children[0].Bounds.Width);
    }

    private static void Arrange(UiShowcaseGallery gallery, double width)
    {
        gallery.Measure(new Size(width, double.PositiveInfinity));
        gallery.Arrange(new Rect(0, 0, width, gallery.DesiredSize.Height));
    }
}
