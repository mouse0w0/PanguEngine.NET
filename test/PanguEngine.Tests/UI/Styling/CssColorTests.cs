using System.Globalization;
using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI.Styling;

public sealed class CssColorTests
{
    [Theory]
    [InlineData("#AbC8", 170 / 255f, 187 / 255f, 204 / 255f, 136 / 255f)]
    [InlineData("rgb(255, 128, 0)", 1, 128 / 255f, 0, 1)]
    [InlineData("rgb(100%, 50%, 0%, 50%)", 1, .5f, 0, .5f)]
    [InlineData("rgba(255, 128, 0)", 1, 128 / 255f, 0, 1)]
    [InlineData("rgba(255, 128, 0, .5)", 1, 128 / 255f, 0, .5f)]
    [InlineData("RGB( +255 50% 0 / 5E-1 )", 1, .5f, 0, .5f)]
    [InlineData("rgba(2.55e2 127.5 0/50%)", 1, .5f, 0, .5f)]
    [InlineData("rgba(255 128 0)", 1, 128 / 255f, 0, 1)]
    [InlineData("rgb(1\t2\n3\r/\f.5)", 1 / 255f, 2 / 255f, 3 / 255f, .5f)]
    [InlineData("rgb(300 -10 0 / 1.5)", 1, 0, 0, 1)]
    [InlineData("rgb(120% -20% 0% / -20%)", 1, 0, 0, 0)]
    [InlineData("rgb(1e308 0 0 / 1e308%)", 1, 0, 0, 1)]
    [InlineData("rgb(.49 .5 .51 / .5)", (float)(.49 / 255), (float)(.5 / 255), (float)(.51 / 255), .5f)]
    public void ParsesHexAndRgbChannels(string text, float r, float g, float b, float a)
    {
        Assert.Equal(Color.FromSrgb(r, g, b, a), CssValueConverters.ParseColor(text));
    }

    [Theory]
    [InlineData("hsl(0 100% 50%)", 1, 0, 0, 1)]
    [InlineData("hsl(60, 100%, 50%, 50%)", 1, 1, 0, .5f)]
    [InlineData("hsla(120, 100%, 50%)", 0, 1, 0, 1)]
    [InlineData("hsla(180, 100%, 50%, .5)", 0, 1, 1, .5f)]
    [InlineData("hsla(300 100% 50% / 50%)", 1, 0, 1, .5f)]
    [InlineData("hsla(180 100% 50%)", 0, 1, 1, 1)]
    [InlineData("HSL(390DEG 100% 50% / 50%)", 1, .5f, 0, .5f)]
    [InlineData("hsl(186deg 100% 50%)", 0, .9f, 1, 1)]
    [InlineData("hsl(200grad 100% 50%)", 0, 1, 1, 1)]
    [InlineData("hsl(3.141592653589793rad 100% 50%)", 0, 1, 1, 1)]
    [InlineData("hsl(.5turn 100% 50%)", 0, 1, 1, 1)]
    [InlineData("hsl(1e308turn 100% 50%)", 1, 0, 0, 1)]
    [InlineData("hsl(-1e308grad 0% 50%)", .5f, .5f, .5f, 1)]
    [InlineData("hsl(30 120% -10%)", 0, 0, 0, 1)]
    [InlineData("hsl(30 -20% 120% / 120%)", 1, 1, 1, 1)]
    public void ParsesHslSyntaxAndUnits(string text, float r, float g, float b, float a)
    {
        Assert.Equal(Color.FromSrgb(r, g, b, a), CssValueConverters.ParseColor(text));
    }

    [Fact]
    public void NamedVariablesProduceColorsAndSolidBrushes()
    {
        var panel = new Panel();
        Apply(panel, """
                     Panel {
                         --accent: CornflowerBlue;
                         color: ReBeCcApUrPlE;
                         background: var(--accent);
                         border-color: darkslategrey;
                     }
                     """);

        Assert.Equal(Color.RebeccaPurple, panel.Color);
        Assert.Equal(new SolidColorBrush(Color.CornflowerBlue), Assert.IsType<SolidColorBrush>(panel.Background));
        Assert.Equal(new SolidColorBrush(Color.DarkSlateGray), Assert.IsType<SolidColorBrush>(panel.BorderBrush));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#ggg")]
    [InlineData("abc")]
    [InlineData("rgb (1 2 3)")]
    [InlineData("rgb()")]
    [InlineData("rgb(1 2)")]
    [InlineData("rgb(1, 2 3)")]
    [InlineData("rgb(1 2, 3)")]
    [InlineData("rgb(1,,2,3)")]
    [InlineData("rgb(1,2,3,)")]
    [InlineData("rgb(1,2,3/.5)")]
    [InlineData("rgb(1 2 3 .5)")]
    [InlineData("rgb(1 2 3/)")]
    [InlineData("rgb(1 2 3/.5/.5)")]
    [InlineData("rgb(1,2,3,.5,0)")]
    [InlineData("rgb(1,20%,3)")]
    [InlineData("rgb(1 2 3)extra")]
    [InlineData("rgb(1 2 3))")]
    [InlineData("rgb(1 2 3")]
    [InlineData("rgb(1. 2 3)")]
    [InlineData("rgb(. 2 3)")]
    [InlineData("rgb(+ 2 3)")]
    [InlineData("rgb(1e 2 3)")]
    [InlineData("rgb(1e+ 2 3)")]
    [InlineData("rgb(1.2.3 2 3)")]
    [InlineData("rgb(0x10 2 3)")]
    [InlineData("rgb(1e999 0 0)")]
    [InlineData("rgb(NaN 0 0)")]
    [InlineData("rgb(Infinity 0 0)")]
    [InlineData("rgb(1px 2 3)")]
    [InlineData("rgb(1 % 2 3)")]
    [InlineData("rgb(1 2 3/.5deg)")]
    [InlineData("rgb(1\v2 3)")]
    [InlineData("rgb(1\u00a02 3)")]
    [InlineData("hsl(30 100 50)")]
    [InlineData("hsl(30% 100% 50%)")]
    [InlineData("hsl(30px 100% 50%)")]
    [InlineData("hsl(30 deg 100% 50%)")]
    [InlineData("hsl(30 100% 50% extra)")]
    [InlineData("rgb(none 0 0)")]
    [InlineData("rgb(calc(100 + 20) 0 0)")]
    [InlineData("hsl(from #fff h s l)")]
    [InlineData("currentColor")]
    [InlineData("unknown")]
    [InlineData("white blue")]
    [InlineData("\"white\"")]
    [InlineData("white()")]
    [InlineData("CanvasText")]
    public void RejectsMalformedOrUnsupportedColors(string text)
    {
        Assert.Throws<FormatException>(() => CssValueConverters.ParseColor(text));
    }

    [Fact]
    public void ColorNumbersUseInvariantCultureWithoutChangingOtherConverters()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            Assert.Equal(Color.FromSrgb(.5f, 0, 0, .5f), CssValueConverters.ParseColor("rgb(1.275e2 0 0 / .5)"));
            Assert.Throws<FormatException>(() => CssValueConverters.ParseNumber("1e2"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void VariablesAndCommentsProduceColorsAndSolidBrushes()
    {
        var panel = new Panel();
        Apply(panel, """
                     Panel {
                         --accent: #3698;
                         --hue: 30deg;
                         --channels: 255 50% 0;
                         --alpha: 50%;
                         color: var(--accent);
                         background: hsl(var(--hue) /* channel gap */ 100% 50% / var(--alpha));
                         border-color: rgb(var(--channels) / var(--alpha));
                     }
                     """);

        Assert.Equal(Color.FromSrgbBytes(51, 102, 153, 136), panel.Color);
        var expected = new SolidColorBrush(Color.FromSrgb(1, .5f, 0, .5f));
        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(panel.Background));
        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(panel.BorderBrush));
    }

    [Theory]
    [InlineData("rgb(1, 2 3)")]
    [InlineData("var(--missing, rgb(1, 2 3))")]
    [InlineData("hsl(var(--hue)deg 100% 50%)")]
    [InlineData("rgb(0 0 0 / var(--alpha)%)")]
    [InlineData("rgb(1/**/2 3 4)")]
    [InlineData("hsl(30/**/deg 100% 50%)")]
    [InlineData("rgb/**/(1 2 3)")]
    [InlineData("unknown")]
    [InlineData("var(--missing, unknown)")]
    [InlineData("var(--missing, abc)")]
    [InlineData("#ggg")]
    public void InvalidConsumedColorsKeepDeclarationDiagnostics(string value)
    {
        var panel = new Panel();
        var css = "Panel {\n    --hue: 30; --alpha: 50;\n    color: " + value + ";\n}";

        var error = Assert.Throws<StyleParseException>(() => Apply(panel, css));

        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.Equal("colors.css", error.SourceName);
        Assert.Equal(3, error.Line);
        Assert.Equal(12, error.Column);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void ShadowsPreserveLayerBoundariesThroughVariablesAndColorFunctions()
    {
        var child = new Text();
        var nested = new Panel();
        var panel = new Panel { StyleId = "parent", Children = { child, nested } };
        Apply(panel, """
                     Panel#parent {
                         --offset: 1px -2px;
                         box-shadow: rgba(0, 0, 0, .5) var(--offset) 3 -1 inset, 0 4;
                         text-shadow: var(--offset), 0 0 6 hsl(0 100% 50%);
                     }
                     Text { text-shadow: none; }
                     """);

        Assert.Equal(new BoxShadow[]
        {
            new(1, -2, 3, -1, Color.FromSrgb(0, 0, 0, .5f), true), new(0, 4)
        }, panel.BoxShadow);
        Assert.Equal(new TextShadow[] { new(1, -2), new(0, 0, 6, Color.Red) }, panel.TextShadow);
        Assert.Same(panel.TextShadow, nested.TextShadow);
        Assert.Empty(nested.BoxShadow);
        Assert.Empty(child.TextShadow);
    }

    [Theory]
    [InlineData("text-shadow: 1px")]
    [InlineData("text-shadow: 1 2 3 4")]
    [InlineData("text-shadow: inset 1 2")]
    [InlineData("box-shadow: 1 2 -3")]
    [InlineData("box-shadow: 1 2, , 3 4")]
    [InlineData("box-shadow: 1 2, none")]
    [InlineData("box-shadow: 1 2, red 3 4 black")]
    [InlineData("box-shadow: inset 1 2 inset")]
    [InlineData("box-shadow: 1 red 2")]
    public void InvalidShadowLayerRejectsEntireDeclaration(string declaration)
    {
        var error = Assert.Throws<StyleParseException>(() => Apply(new Panel(), "Panel {\n" + declaration + "; }"));
        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.Equal(2, error.Line);
    }

    private static void Apply(UIElement root, string css)
    {
        var scene = new Window(root);
        scene.SetBaseStyleSheets([]);
        scene.SetStyleSheets([StyleSheet.Parse(css, "colors.css")]);
        root.UpdateStyles();
    }
}
