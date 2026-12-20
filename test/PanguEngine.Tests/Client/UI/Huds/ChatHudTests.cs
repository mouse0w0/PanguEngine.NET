using PanguEngine.Client.UI.Huds;

namespace PanguEngine.Tests.Client.UI.Huds;

public sealed class ChatHudTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 1)]
    [InlineData(5.5, 0.5)]
    [InlineData(6, 0)]
    [InlineData(10, 0)]
    public void MessageOpacityHasFiveSecondDisplayAndOneSecondFade(double ageSeconds, double expected)
    {
        var opacity = ChatHud.GetOpacity(TimeSpan.FromSeconds(ageSeconds));

        Assert.Equal(expected, opacity, precision: 10);
    }
}