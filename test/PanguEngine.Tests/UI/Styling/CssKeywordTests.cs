using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI.Styling;

public sealed class CssKeywordTests
{
    [Fact]
    public void InitialAndUnsetWinTheCascadeAndOnlyInheritableUnsetFollowsTheParent()
    {
        var parent = new Panel { FontSize = 20, Opacity = 0.4, FontFamily = "Parent" };
        var child = new Panel { StyleId = "child" };
        parent.Children.Add(child);
        var window = new Window(parent);
        window.SetBaseStyleSheets([StyleSheet.Parse("#child { font-size: 10px; opacity: 0.2; font-family: Base; }")]);
        window.SetStyleSheets([
            StyleSheet.Parse("""
                             #child { --reset: uNsEt; font-size: var(--reset); opacity: var(--reset); font-family: INITIAL; }
                             """, "reset.css")
        ]);
        parent.UpdateStyles();
        Assert.Equal(20, child.FontSize);
        Assert.Equal(1, child.Opacity);
        Assert.Equal(string.Empty, child.FontFamily);
        Assert.Equal("reset.css", Assert.Single(child.GetStyleValueSources(UIElement.OpacityProperty)).SheetSourceName);
        parent.FontSize = 24;
        Assert.Equal(24, child.FontSize);
        window.SetStyleSheets([]);
        parent.UpdateStyles();
        Assert.Equal(10, child.FontSize);
        Assert.Equal(0.2, child.Opacity);
        Assert.Equal("Base", child.FontFamily);
    }

    [Theory]
    [InlineData("150%")]
    [InlineData("1.5em")]
    [InlineData("1.5rem")]
    public void RootFontUsesTheInitialSizeAndOtherRootLengthsUseTheWinningSize(string font)
    {
        var root = new StackPanel();
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse($"StackPanel {{ spacing: 0.5rem; font-size: {font}; }}")]);
        root.UpdateStyles();
        Assert.Equal(24, root.FontSize);
        Assert.Equal(12, root.Spacing);
        root.FontSize = 20;
        Assert.Equal(10, root.Spacing);
        root.ClearValue(UIElement.FontSizeProperty);
        Assert.Equal(24, root.FontSize);
        Assert.Equal(12, root.Spacing);
    }

    [Fact]
    public void ReplacingAnInheritedEdgeDoesNotPublishTheOutgoingDeclarationWithTheNewParentValue()
    {
        var parent = new Panel { StyleId = "parent" };
        var child = new Panel { StyleId = "child" };
        parent.Children.Add(child);
        var window = new Window(parent);
        window.SetStyleSheets([StyleSheet.Parse("#parent { padding: 4px; } #child { padding-left: inherit; }")]);
        parent.UpdateStyles();
        var changes = new List<Thickness>();
        using var subscription = child.Subscribe(Region.PaddingProperty, (_, args) => changes.Add(args.NewValue));
        window.SetStyleSheets([StyleSheet.Parse("#parent { padding: 8px; } #child { padding-right: inherit; }")]);
        parent.UpdateStyles();
        Assert.Equal(new Thickness(0, 0, 8, 0), Assert.Single(changes));
        parent.Padding = new Thickness(12);
        Assert.Equal(new Thickness(0, 0, 12, 0), child.Padding);
    }

    [Fact]
    public void DescendantSheetReplacementDoesNotRefreshTheOutgoingRelativeLength()
    {
        var root = new Panel { StyleId = "root" };
        var child = new StackPanel();
        root.Children.Add(child);
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("#root { font-size: 20px; } StackPanel { spacing: 1em; }")]);
        root.UpdateStyles();
        var changes = new List<double>();
        using var subscription = child.Subscribe(StackPanel.SpacingProperty, (_, args) => changes.Add(args.NewValue));
        window.SetStyleSheets([StyleSheet.Parse("#root { font-size: 30px; } StackPanel { spacing: 0.5em; }")]);
        root.UpdateStyles();
        Assert.Equal(15, Assert.Single(changes));
        root.FontSize = 40;
        Assert.Equal(20, child.Spacing);
    }

    [Fact]
    public void AttachedLengthsAndCornersUseTheTargetFontAcrossCssAndLocalDeclarations()
    {
        var canvas = new Canvas { FontSize = 20 };
        var target = new Panel { StyleId = "target", FontSize = 12 };
        canvas.Children.Add(target);
        var window = new Window(canvas);
        window.SetStyleSheets([StyleSheet.Parse("#target { left: -0.5em; border-radius: 1em 0.5rem 3pt 0; }")]);
        canvas.UpdateStyles();
        Assert.Equal(-6, Canvas.GetLeft(target));
        Assert.Equal(new CornerRadius(12, 10, 4, 0), target.CornerRadius);
        target.SetStyle(Region.CornerRadiusProperty,
            new CornerRadius<Length>(Length.Em(1), Length.Rem(0.5), Length.Pt(3), Length.Px(0)));
        target.FontSize = 16;
        canvas.FontSize = 24;
        Assert.Equal(-8, Canvas.GetLeft(target));
        Assert.Equal(new CornerRadius(16, 12, 4, 0), target.CornerRadius);
    }

    [Fact]
    public void SharedDeclarationsResolveOncePerElementWithTheWinningFont()
    {
        var resolver = new StyleResolver([], [StyleSheet.Parse("StackPanel { spacing: 0.5em; font-size: 150%; }")]);
        var first = new Panel { FontSize = 20 };
        var second = new Panel { FontSize = 32 };
        var a = new StackPanel();
        var b = new StackPanel();
        first.Children.Add(a);
        second.Children.Add(b);
        var firstSnapshot = resolver.Resolve(a);
        var secondSnapshot = resolver.Resolve(b);
        first.FontSize = 40;
        Assert.Equal(30, firstSnapshot.GetValue(UIElement.FontSizeProperty));
        Assert.Equal(15, firstSnapshot.GetValue(StackPanel.SpacingProperty));
        Assert.Equal(24, secondSnapshot.GetValue(StackPanel.SpacingProperty));
        Assert.Equal(0, a.Spacing);
    }

    [Theory]
    [InlineData("96px")]
    [InlineData("1in")]
    [InlineData("2.54cm")]
    [InlineData("25.4mm")]
    [InlineData("101.6Q")]
    [InlineData("72pt")]
    [InlineData("6pc")]
    public void AbsoluteLengthsAreIndependentOfFontAndScale(string length)
    {
        var panel = new StackPanel { FontSize = 24 };
        var window = new Window(panel) { Scale = 2 };
        window.SetStyleSheets([StyleSheet.Parse($"StackPanel {{ spacing: {length}; }}")]);
        panel.UpdateStyles();
        Assert.Equal(96, panel.Spacing, 10);
        panel.SetStyle(StackPanel.SpacingProperty, Length.In(1));
        Assert.Equal(96, panel.Spacing);
    }

    [Fact]
    public void ReplacingTheFontAndItsDependentDeclarationOnlyPublishesTheFinalSpacing()
    {
        var panel = new StackPanel();
        var window = new Window(panel);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { font-size: 20px; spacing: 1em; }", "first.css")]);
        panel.UpdateStyles();
        var values = new List<double>();
        using var subscription = panel.Subscribe(StackPanel.SpacingProperty, (_, args) =>
        {
            Assert.Equal("second.css",
                Assert.Single(panel.GetStyleValueSources(StackPanel.SpacingProperty)).SheetSourceName);
            values.Add(args.NewValue);
        });
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { spacing: 0.5em; font-size: 30px; }", "second.css")]);
        panel.UpdateStyles();
        Assert.Equal(15, Assert.Single(values));
    }

    [Fact]
    public void FontCallbackCanChangeTheBasisOfARemainingDeclaration()
    {
        var panel = new StackPanel();
        var window = new Window(panel);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { font-size: 20px; spacing: 1em; }")]);
        using (panel.Subscribe(UIElement.FontSizeProperty, (_, args) =>
               {
                   if (args.NewValue == 20)
                       panel.FontSize = 30;
               }))
        {
            panel.UpdateStyles();
        }

        Assert.Equal(30, panel.FontSize);
        Assert.Equal(30, panel.Spacing);
        panel.ClearValue(UIElement.FontSizeProperty);
        Assert.Equal(20, panel.FontSize);
        Assert.Equal(20, panel.Spacing);
    }

    [Fact]
    public void VariableKeywordExpandsFontAndInheritedEdgesKeepTheirOwnUnits()
    {
        var root = new Panel();
        var child = new StackPanel();
        root.Children.Add(child);
        var window = new Window(root);
        window.SetStyleSheets([
            StyleSheet.Parse("""
                             Panel { font: 15pt 'inherit'; margin: 1em 5%; }
                             StackPanel { --base: InHeRiT; font: var(--base); margin: inherit; margin-left: 4px; spacing: 0.5em; }
                             """)
        ]);
        root.UpdateStyles();
        child.Measure(Size.Infinite, new Size(200, 100));
        child.Arrange(new Rect(0, 0, 200, 100));
        Assert.Equal("inherit", child.FontFamily);
        Assert.Equal(10, child.Spacing);
        Assert.Equal(new Thickness(4, 20, 10, 20), child.Margin);
        Assert.Equal("font", Assert.Single(child.GetStyleValueSources(UIElement.FontSizeProperty)).CssPropertyName);
        child.FontSize = 40;
        Assert.Equal(20, child.Margin.Top);
        root.FontSize = 30;
        Assert.Equal(30, child.Margin.Top);
    }

    [Fact]
    public void RelativeFontShorthandUsesParentSizeBeforeOtherDeclarations()
    {
        var root = new Panel { FontSize = 16 };
        var child = new StackPanel();
        root.Children.Add(child);
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { spacing: 1em; font: 1.5em/2 Example; }")]);
        root.UpdateStyles();
        Assert.Equal(24, child.Spacing);
        root.FontSize = 20;
        Assert.Equal(30, child.Spacing);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("AuTo")]
    public void AutoDimensionsOverrideFixedStylesAndUseMeasuredContent(string keyword)
    {
        var panel = new Panel
        {
            StyleId = "target",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        panel.Children.Add(new Panel { Width = 120, Height = 40 });
        var scene = new Window(panel);
        scene.SetBaseStyleSheets([StyleSheet.Parse("#target { width: 32px; height: 16px; }")]);
        scene.SetStyleSheets([StyleSheet.Parse($"#target {{ width: {keyword}; height: {keyword}; }}")]);
        panel.UpdateStyles();

        panel.Measure(new Size(500, 500));
        panel.Arrange(new Rect(0, 0, 500, 500));

        Assert.True(double.IsNaN(panel.Width));
        Assert.True(double.IsNaN(panel.Height));
        Assert.Equal(new Size(120, 40), panel.DesiredSize);
        Assert.Equal(new Rect(0, 0, 120, 40), panel.Bounds);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("NoNe")]
    public void MaximumDimensionsNoneOverrideFiniteLimitsAndAllowStretch(string keyword)
    {
        var panel = new Panel();
        var scene = new Window(panel);
        scene.SetBaseStyleSheets([StyleSheet.Parse("Panel { max-width: 80px; max-height: 40px; }")]);
        scene.SetStyleSheets([StyleSheet.Parse($"Panel {{ max-width: {keyword}; max-height: {keyword}; }}")]);
        panel.UpdateStyles();

        panel.Measure(new Size(500, 500));
        panel.Arrange(new Rect(0, 0, 200, 100));

        Assert.Equal(double.PositiveInfinity, panel.MaxWidth);
        Assert.Equal(double.PositiveInfinity, panel.MaxHeight);
        Assert.Equal(new Rect(0, 0, 200, 100), panel.Bounds);
    }

    [Theory]
    [InlineData("background", "none")]
    [InlineData("background", "NoNe")]
    [InlineData("background-color", "none")]
    [InlineData("background-color", "NoNe")]
    [InlineData("border-color", "none")]
    [InlineData("border-color", "NoNe")]
    public void RegionBrushNoneClearsExistingStyleWithoutRemovingBorderThickness(string propertyName, string keyword)
    {
        var panel = new Panel();
        var property = propertyName == "border-color" ? Region.BorderBrushProperty : Region.BackgroundProperty;
        var scene = new Window(panel);
        scene.SetBaseStyleSheets([
            StyleSheet.Parse($"Panel {{ {propertyName}: #123456; border-thickness: 4px; }}")
        ]);
        panel.UpdateStyles();
        Assert.Equal(new SolidColorBrush(0x12, 0x34, 0x56), panel.GetValue(property));

        scene.SetStyleSheets([StyleSheet.Parse($"Panel {{ {propertyName}: {keyword}; }}")]);
        panel.UpdateStyles();

        Assert.Null(panel.GetValue(property));
        Assert.Equal(new Thickness(4), panel.BorderThickness);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("NoNe")]
    public void ShapeBrushNoneClearsExistingFillAndStroke(string keyword)
    {
        var rectangle = new Rectangle();
        var scene = new Window(rectangle);
        scene.SetBaseStyleSheets([StyleSheet.Parse("Rectangle { fill: #123456; stroke: #654321; }")]);
        rectangle.UpdateStyles();
        Assert.NotNull(rectangle.Fill);
        Assert.NotNull(rectangle.Stroke);

        scene.SetStyleSheets([StyleSheet.Parse($"Rectangle {{ fill: {keyword}; stroke: {keyword}; }}")]);
        rectangle.UpdateStyles();

        Assert.Null(rectangle.Fill);
        Assert.Null(rectangle.Stroke);
    }

    [Theory]
    [InlineData("transparent", 0, 0, 0, 0)]
    [InlineData("#123456", 0x12, 0x34, 0x56, 255)]
    [InlineData("#12345678", 0x12, 0x34, 0x56, 0x78)]
    public void BrushColorsStillProduceSolidBrushes(string value, byte r, byte g, byte b, byte a)
    {
        var panelResolver = new StyleResolver([], [
            StyleSheet.Parse($"Panel {{ background: {value}; border-color: {value}; }}")
        ]);
        var panelStyle = panelResolver.Resolve(new Panel());
        var shapeResolver = new StyleResolver([], [
            StyleSheet.Parse($"Rectangle {{ fill: {value}; stroke: {value}; }}")
        ]);
        var shapeStyle = shapeResolver.Resolve(new Rectangle());
        var expected = new SolidColorBrush(r, g, b, a);

        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(panelStyle.GetValue(Region.BackgroundProperty)));
        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(panelStyle.GetValue(Region.BorderBrushProperty)));
        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(shapeStyle.GetValue(Shape.FillProperty)));
        Assert.Equal(expected, Assert.IsType<SolidColorBrush>(shapeStyle.GetValue(Shape.StrokeProperty)));
    }

    [Theory]
    [InlineData("120")]
    [InlineData("120px")]
    public void NumericLengthsRemainSupportedForAllDimensions(string value)
    {
        var resolver = new StyleResolver([], [
            StyleSheet.Parse($$"""
                               Panel { width: {{value}}; height: {{value}}; min-width: {{value}}; min-height: {{value}};
                                       max-width: {{value}}; max-height: {{value}}; }
                               """)
        ]);
        var style = resolver.Resolve(new Panel());

        Assert.Equal(120d, style.GetValue(UIElement.WidthProperty));
        Assert.Equal(120d, style.GetValue(UIElement.HeightProperty));
        Assert.Equal(120d, style.GetValue(UIElement.MinWidthProperty));
        Assert.Equal(120d, style.GetValue(UIElement.MinHeightProperty));
        Assert.Equal(120d, style.GetValue(UIElement.MaxWidthProperty));
        Assert.Equal(120d, style.GetValue(UIElement.MaxHeightProperty));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0px")]
    public void ZeroMinimumDimensionsRemoveExistingLowerLimits(string value)
    {
        var panel = new Panel();
        var scene = new Window(panel);
        scene.SetBaseStyleSheets([
            StyleSheet.Parse(
                "Panel { width: 20px; height: 10px; min-width: 100px; min-height: 50px; }")
        ]);
        panel.UpdateStyles();
        panel.Measure(new Size(500, 500));
        panel.Arrange(new Rect(0, 0, 500, 500));
        Assert.Equal(new Size(100, 50), panel.DesiredSize);

        scene.SetStyleSheets([StyleSheet.Parse($"Panel {{ min-width: {value}; min-height: {value}; }}")]);
        panel.UpdateStyles();
        panel.Measure(new Size(500, 500));
        panel.Arrange(new Rect(0, 0, 500, 500));

        Assert.Equal(0d, panel.MinWidth);
        Assert.Equal(0d, panel.MinHeight);
        Assert.Equal(new Size(20, 10), panel.DesiredSize);
        Assert.Equal(20d, panel.Bounds.Width);
        Assert.Equal(10d, panel.Bounds.Height);
    }

    [Theory]
    [InlineData("min-width", "auto")]
    [InlineData("min-width", "none")]
    [InlineData("min-height", "auto")]
    [InlineData("min-height", "none")]
    [InlineData("max-width", "auto")]
    [InlineData("max-height", "auto")]
    [InlineData("width", "none")]
    [InlineData("height", "none")]
    [InlineData("margin", "auto")]
    [InlineData("padding", "none")]
    [InlineData("border-thickness", "none")]
    [InlineData("width", "autopx")]
    [InlineData("height", "autopx")]
    [InlineData("max-width", "nonepx")]
    [InlineData("max-height", "nonepx")]
    [InlineData("width", "12vw")]
    [InlineData("border-thickness", "12%")]
    [InlineData("background", "auto")]
    [InlineData("border-color", "nonepx")]
    public void KeywordsAreRejectedOutsideTheirPropertySemantics(string propertyName, string value)
    {
        var resolver = new StyleResolver([], [StyleSheet.Parse($"Panel {{ {propertyName}: {value}; }}")]);

        var error = Assert.Throws<StyleParseException>(() => resolver.Resolve(new Panel()));

        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("max-width")]
    [InlineData("max-height")]
    public void DimensionConvertersPreserveNegativeValueValidation(string propertyName)
    {
        var panel = new Panel();
        var scene = new Window(panel);
        scene.SetStyleSheets([StyleSheet.Parse($"Panel {{ {propertyName}: -1px; }}")]);

        var error = Assert.Throws<StyleParseException>(panel.UpdateStyles);

        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.IsType<ArgumentException>(error.InnerException);
    }

    [Fact]
    public void VariablesApplyDimensionAndBrushKeywordsAfterSubstitution()
    {
        var panel = new Panel { StyleId = "target" };
        var rectangle = new Rectangle();
        panel.Children.Add(rectangle);
        var scene = new Window(panel);
        scene.SetBaseStyleSheets([
            StyleSheet.Parse("""
                             #target { width: 80px; height: 40px; max-width: 100px; max-height: 50px;
                                       background: #123456; border-color: #654321; }
                             Rectangle { fill: #123456; stroke: #654321; }
                             """)
        ]);
        scene.SetStyleSheets([
            StyleSheet.Parse("""
                             #target { --size: AuTo; --empty: NoNe;
                                       width: var(--size); height: var(--size);
                                       max-width: var(--empty); max-height: var(--empty);
                                       background-color: var(--empty); border-color: var(--empty); }
                             Rectangle { fill: var(--empty); stroke: var(--empty); }
                             """)
        ]);

        panel.UpdateStyles();

        Assert.True(double.IsNaN(panel.Width));
        Assert.True(double.IsNaN(panel.Height));
        Assert.Equal(double.PositiveInfinity, panel.MaxWidth);
        Assert.Equal(double.PositiveInfinity, panel.MaxHeight);
        Assert.Null(panel.Background);
        Assert.Null(panel.BorderBrush);
        Assert.Null(rectangle.Fill);
        Assert.Null(rectangle.Stroke);
    }
}