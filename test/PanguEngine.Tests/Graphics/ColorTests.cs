using PanguEngine.Graphics;

namespace PanguEngine.Tests.Graphics;

public sealed class ColorTests
{
    [Fact]
    public void FromLinearPreservesOriginalClearComponents()
    {
        var color = Color.FromLinear(0.008f, 0.01f, 0.016f, 0.375f);

        Assert.Equal(0.008f, color.R);
        Assert.Equal(0.01f, color.G);
        Assert.Equal(0.016f, color.B);
        Assert.Equal(0.375f, color.A);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.02f, 0.0015479876f)]
    [InlineData(0.04045f, 0.003130805f)]
    [InlineData(0.5f, 0.21404114f)]
    [InlineData(1f, 1f)]
    public void FromSrgbDecodesRgbAndPreservesAlpha(float encoded, float linear)
    {
        var color = Color.FromSrgb(encoded, encoded, encoded, 0.5f);

        Assert.InRange(color.R, linear - 0.000001f, linear + 0.000001f);
        Assert.Equal(color.R, color.G);
        Assert.Equal(color.R, color.B);
        Assert.Equal(0.5f, color.A);
    }

    [Fact]
    public void FromSrgbBytesDecodesRgbAndOnlyNormalizesAlpha()
    {
        var color = Color.FromSrgbBytes(128, 10, 255, 128);

        Assert.InRange(color.R, 0.2158595f, 0.2158615f);
        Assert.InRange(color.G, 0.0030342f, 0.0030362f);
        Assert.Equal(1f, color.B);
        Assert.Equal(128 / 255f, color.A);
    }

    [Theory]
    [InlineData("#abc", 170, 187, 204, 255)]
    [InlineData("abc", 170, 187, 204, 255)]
    [InlineData("#AbC8", 170, 187, 204, 136)]
    [InlineData("AbC8", 170, 187, 204, 136)]
    [InlineData("#aBcDeF", 171, 205, 239, 255)]
    [InlineData("aBcDeF", 171, 205, 239, 255)]
    [InlineData("#12345678", 18, 52, 86, 120)]
    [InlineData("12345678", 18, 52, 86, 120)]
    [InlineData("#f000", 255, 0, 0, 0)]
    public void TryFromHexParsesChannelsWithAnOptionalPrefix(string text, byte r, byte g, byte b, byte a)
    {
        Assert.True(Color.TryFromHex(text, out var color));
        Assert.Equal(Color.FromSrgbBytes(r, g, b, a), color);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("ggg")]
    [InlineData("ＦＦＦ")]
    [InlineData("##abc")]
    [InlineData("0xabcdef")]
    [InlineData(" abc")]
    [InlineData("abc ")]
    [InlineData("a bc")]
    [InlineData("abc;")]
    public void TryFromHexRejectsMalformedValuesAndClearsTheOutput(string text)
    {
        var color = Color.White;

        Assert.False(Color.TryFromHex(text, out color));
        Assert.Equal(default, color);
    }

    [Theory]
    [InlineData(0, 100, 50, 1, 1, 0, 0, 1)]
    [InlineData(60, 100, 50, .5, 1, 1, 0, .5f)]
    [InlineData(120, 100, 50, 1, 0, 1, 0, 1)]
    [InlineData(180, 100, 50, .5, 0, 1, 1, .5f)]
    [InlineData(240, 100, 50, 1, 0, 0, 1, 1)]
    [InlineData(300, 100, 50, .5, 1, 0, 1, .5f)]
    [InlineData(90, 100, 50, 1, .5f, 1, 0, 1)]
    [InlineData(150, 100, 50, 1, 0, 1, .5f, 1)]
    [InlineData(210, 100, 50, 1, 0, .5f, 1, 1)]
    [InlineData(270, 100, 50, 1, .5f, 0, 1, 1)]
    [InlineData(330, 100, 50, 1, 1, 0, .5f, 1)]
    [InlineData(-60, 100, 50, 1, 1, 0, 1, 1)]
    [InlineData(390, 100, 50, .5, 1, .5f, 0, .5f)]
    [InlineData(720, 100, 50, 1, 1, 0, 0, 1)]
    [InlineData(double.MaxValue, 0, 50, 1, .5f, .5f, .5f, 1)]
    [InlineData(30, 120, -10, 1.5, 0, 0, 0, 1)]
    [InlineData(30, -20, 120, -.5, 1, 1, 1, 0)]
    [InlineData(0, 50, 50, 1, .75f, .25f, .25f, 1)]
    [InlineData(0, 100, 5, 1, .1f, 0, 0, 1)]
    [InlineData(0, 100, .771, 1, .01542f, 0, 0, 1)]
    [InlineData(6, 100, 50, 1, 1, .1f, 0, 1)]
    [InlineData(0, 100, 95, 1, 1, .9f, .9f, 1)]
    [InlineData(66, 100, 50, 1, .9f, 1, 0, 1)]
    [InlineData(186, 100, 50, 1, 0, .9f, 1, 1)]
    public void FromHslUsesDegreesPercentagesAndClampedCoverage(
        double hue, double saturation, double lightness, double alpha, float r, float g, float b, float a)
    {
        Assert.Equal(Color.FromSrgb(r, g, b, a), Color.FromHsl(hue, saturation, lightness, alpha));
    }

    [Fact]
    public void FromHslDefaultsToOpaque()
    {
        Assert.Equal(Color.FromSrgb(1, 0, 0), Color.FromHsl(0, 100, 50));
    }

    [Theory]
    [InlineData(double.NaN, 100, 50, 1, "hueDegrees")]
    [InlineData(0, double.PositiveInfinity, 50, 1, "saturationPercent")]
    [InlineData(0, 100, double.NegativeInfinity, 1, "lightnessPercent")]
    [InlineData(0, 100, 50, double.NaN, "alpha")]
    public void FromHslRejectsNonFiniteArguments(
        double hue, double saturation, double lightness, double alpha, string parameter)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Color.FromHsl(hue, saturation, lightness, alpha));

        Assert.Equal(parameter, error.ParamName);
    }

    [Theory]
    [InlineData("WhItE", 255, 255, 255, 255)]
    [InlineData("black", 0, 0, 0, 255)]
    [InlineData("green", 0, 128, 0, 255)]
    [InlineData("lime", 0, 255, 0, 255)]
    [InlineData("aliceblue", 240, 248, 255, 255)]
    [InlineData("CornflowerBlue", 100, 149, 237, 255)]
    [InlineData("RebeccaPurple", 102, 51, 153, 255)]
    [InlineData("TRANSPARENT", 0, 0, 0, 0)]
    public void FindsStandardNames(string name, byte r, byte g, byte b, byte a)
    {
        Assert.True(Color.TryFromName(name, out var color));
        Assert.Equal(Color.FromSrgbBytes(r, g, b, a), color);
    }

    [Theory]
    [InlineData("aqua", "cyan")]
    [InlineData("fuchsia", "magenta")]
    [InlineData("gray", "grey")]
    [InlineData("darkgray", "darkgrey")]
    [InlineData("darkslategray", "darkslategrey")]
    [InlineData("dimgray", "dimgrey")]
    [InlineData("lightgray", "lightgrey")]
    [InlineData("lightslategray", "lightslategrey")]
    [InlineData("slategray", "slategrey")]
    public void FindsAliases(string name, string alias)
    {
        Assert.True(Color.TryFromName(name, out var color));
        Assert.True(Color.TryFromName(alias, out var alternative));
        Assert.Equal(color, alternative);
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData(" white")]
    [InlineData("white ")]
    [InlineData("\"white\"")]
    [InlineData("white blue")]
    [InlineData("white()")]
    [InlineData("#fff")]
    [InlineData("rgb(255 255 255)")]
    [InlineData("currentColor")]
    [InlineData("CanvasText")]
    public void RejectsValuesThatAreNotCompleteStandardNames(string name)
    {
        Assert.False(Color.TryFromName(name, out var color));
        Assert.Equal(default, color);
    }
}