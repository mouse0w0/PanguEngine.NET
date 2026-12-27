using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI.Styling;

public sealed class PropertyValidationStyleTests
{
    [Fact]
    public void LengthDeclarationsRespectSpecialValuesAndNonNegativeEdges()
    {
        var node = new Panel { Width = 40, MaxWidth = 80 };
        Assert.Throws<ArgumentException>(() => node.SetStyle(UIElement.WidthProperty, Length.None));
        Assert.Throws<ArgumentException>(() => node.SetStyle(UIElement.MaxWidthProperty, Length.Auto));
        var edges = new Thickness<Length>(Length.Px(2), Length.Percent(10));
        node.SetStyle(Region.PaddingProperty, edges);
        Assert.Equal(new Thickness(2, 0), node.Padding);
        Assert.Throws<ArgumentException>(() => node.SetStyle(Region.BorderThicknessProperty, edges));
        Assert.Throws<ArgumentException>(() => StyleSetter.Create(Region.BorderThicknessProperty, edges));
        Assert.Throws<ArgumentException>(() =>
            node.SetStyle(Region.CornerRadiusProperty, new CornerRadius<Length>(Length.Percent(10))));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            node.SetStyle(Region.BorderThicknessProperty, new Thickness<Length>(Length.Em(-1))));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            node.SetStyle(UIElement.MarginProperty, new Thickness<Length>(Length.Percent(-1))));
        Assert.Equal(40, node.Width);
        Assert.Equal(80, node.MaxWidth);
        node.SetStyle(UIElement.WidthProperty, Length.Auto);
        node.SetStyle(UIElement.MaxWidthProperty, Length.None);
        Assert.True(double.IsNaN(node.Width));
        Assert.Equal(double.PositiveInfinity, node.MaxWidth);
    }

    [Fact]
    public void FontRelativeOverflowReportsTheWinningEdgeBeforePaddingIsCommitted()
    {
        var panel = new Panel { FontSize = double.MaxValue };
        var window = new Window(panel);
        window.SetStyleSheets([
            StyleSheet.Parse("Panel { padding: 8px; }", "base.css"),
            StyleSheet.Parse("Panel { padding-right: 2em; }", "edge.css")
        ]);

        var error = Assert.Throws<StyleParseException>(panel.UpdateStyles);
        Assert.Equal("edge.css", error.SourceName);
        Assert.Equal(Thickness.Zero, panel.Padding);
    }

    [Fact]
    public void OverflowOnOneEdgeReportsThatEdgesDeclarationAndKeepsTheOtherSources()
    {
        var panel = new Panel();
        var scene = new Window(panel);
        scene.SetStyleSheets([
            StyleSheet.Parse("Panel { padding: 8px; }", "base.css"),
            StyleSheet.Parse("Panel {\n    padding-left: 200%;\n}", "edge.css")
        ]);
        panel.UpdateStyles();
        var error =
            Assert.Throws<StyleParseException>(() => panel.Measure(Size.Infinite, new Size(double.MaxValue, 20)));
        Assert.Equal("edge.css", error.SourceName);
        Assert.Equal(2, error.Line);
        Assert.Equal(5, error.Column);
        Assert.Equal("padding-left".Length, error.Length);
        Assert.Contains("padding at base.css", error.Message);
        Assert.Equal(new Thickness(0, 8, 8, 8), panel.Padding);
    }

    [Fact]
    public void PercentageOverflowDuringMeasureRetainsAdoptedValueAndReportsTheDeclaration()
    {
        var panel = new Panel();
        var scene = new Window(panel);
        scene.SetStyleSheets([StyleSheet.Parse("Panel { width: 200%; }", "width.css")]);
        panel.UpdateStyles();
        var size = new Size(100, 20);
        panel.Measure(size, size);
        panel.Arrange(new Rect(0, 0, size));
        var error = Assert.Throws<StyleParseException>(() => panel.Measure(size, new Size(double.MaxValue, 20)));
        Assert.Equal("width.css", error.SourceName);
        Assert.Contains("width", error.Message);
        Assert.Equal(200, panel.Width);
        Assert.False(panel.IsMeasureValid);
    }

    [Fact]
    public void FontCallbackReplacingAnEqualBoxChangesTheInheritedReference()
    {
        var property = Property.Register<Panel, object>(Guid.NewGuid().ToString());
        var root = new Panel();
        var child = new StackPanel();
        root.Children.Add(child);
        object first = 42;
        object second = 42;
        Assert.NotSame(first, second);
        root.SetValue(property, first);
        var window = new Window(root);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StackPanel>(),
                [
                    StyleSetter.Create(UIElement.FontSizeProperty, 20d),
                    StyleSetter.Create(property, StyleKeyword.Inherit)
                ])
            ])
        ]);
        using var subscription = child.Subscribe(UIElement.FontSizeProperty, (_, _) => root.SetValue(property, second));

        root.UpdateStyles();
        Assert.Same(second, child.GetValue(property));
    }

    [Fact]
    public void InheritedSnapshotReuseHonorsThePropertyComparer()
    {
        var calls = 0;
        var property = Property.Register<Panel, string>(Guid.NewGuid().ToString(), "initial", validate: value =>
        {
            calls++;
            return value.Length > 0;
        }, comparer: StringComparer.OrdinalIgnoreCase);
        var root = new Panel();
        var child = new StackPanel();
        root.Children.Add(child);
        root.SetValue(property, "text");
        var window = new Window(root);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StackPanel>(),
                [
                    StyleSetter.Create(UIElement.FontSizeProperty, 20d),
                    StyleSetter.Create(property, StyleKeyword.Inherit)
                ])
            ])
        ]);
        using var subscription = child.Subscribe(UIElement.FontSizeProperty, (_, _) => root.SetValue(property, "TEXT"));

        calls = 0;
        root.UpdateStyles();
        Assert.Equal(2, calls);
        Assert.True(StringComparer.OrdinalIgnoreCase.Equals("text", child.GetValue(property)));
    }

    [Fact]
    public void InheritanceValidatesOnceWhenTheAncestorDoesNotChangeDuringApplication()
    {
        var calls = 0;
        var property = Property.Register<Panel, int>(Guid.NewGuid().ToString(), validate: value =>
        {
            calls++;
            return value >= 0;
        });
        var root = new Panel();
        var child = new StackPanel();
        root.Children.Add(child);
        root.SetValue(property, 42);
        var scene = new Window(root);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StackPanel>(),
                    [StyleSetter.Create(property, StyleKeyword.Inherit)])
            ])
        ]);
        calls = 0;
        root.UpdateStyles();
        Assert.Equal(42, child.GetValue(property));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void FailedUnmaskingKeepsLocalInputAndCanBeRetriedWithANewBasis()
    {
        var limit = StyleProperty.RegisterLength<Panel>(Guid.NewGuid().ToString(), validate: value => value <= 20);
        var node = new Panel { FontSize = 16 };
        node.SetValue(limit, 4);
        var window = new Window(node);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<Panel>(),
                    [StyleSetter.Create(limit, Length.Em(1))])
            ])
        ]);
        node.UpdateStyles();
        node.FontSize = 30;
        Assert.Throws<ArgumentException>(() => node.ClearValue(limit));
        Assert.Equal(4, node.GetValue(limit));
        Assert.True(Assert.Single(node.GetStyleValueSources(limit)).IsMaskedByLocalValue);
        node.FontSize = 18;
        node.ClearValue(limit);
        Assert.Equal(18, node.GetValue(limit));
        node.FontSize = 20;
        Assert.Equal(20, node.GetValue(limit));
    }

    [Fact]
    public void RejectedDynamicReplacementKeepsTheOriginalDependency()
    {
        var node = new StackPanel { FontSize = 20 };
        node.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        Assert.Throws<ArgumentException>(() => node.SetStyle(StackPanel.SpacingProperty, Length.Percent(50)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            node.SetStyle(StackPanel.SpacingProperty, Length.Em(double.MaxValue)));
        node.FontSize = 24;
        Assert.Equal(12, node.Spacing);
    }

    [Fact]
    public void InvalidRelativeWinnerReportsItsSourceBeforeAnyStyleCommits()
    {
        var panel = new StackPanel();
        var scene = new Window(panel);
        scene.SetStyleSheets([StyleSheet.Parse("StackPanel { opacity: 0.5; spacing: -1em; }", "relative.css")]);
        var error = Assert.Throws<StyleParseException>(panel.UpdateStyles);
        Assert.Equal("relative.css", error.SourceName);
        Assert.Contains("spacing", error.Message);
        Assert.Equal(1, panel.Opacity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidWinnerPreservesSnapshotIncludingWhenMasked(bool masked)
    {
        var node = new StyleNode();
        if (masked)
            node.Value = 40;
        var scene = new Window(node);
        var original = CreateSheet(20);
        scene.SetStyleSheets([original]);
        node.UpdateStyles();
        var notifications = 0;
        using var subscription = node.Subscribe(StyleNode.ValueProperty, (_, _) => notifications++);

        var invalid = CreateSheet(-1);
        scene.SetStyleSheets([invalid]);
        var error = Assert.Throws<ArgumentException>(node.UpdateStyles);

        Assert.StartsWith("Style value must be non-negative.", error.Message);
        Assert.Equal("value", error.ParamName);
        Assert.Same(invalid, Assert.Single(scene.StyleSheets));
        Assert.Equal(masked ? 40 : 20, node.Value);
        Assert.Equal(0, notifications);
        node.ClearValue(StyleNode.ValueProperty);
        Assert.Equal(20, node.Value);
        scene.SetStyleSheets([CreateSheet(30)]);
        node.UpdateStyles();
        Assert.Equal(30, node.Value);
    }

    [Fact]
    public void RejectedNodePreservesItsSnapshotAndEarlierNodesRemainCommitted()
    {
        var first = new StyleNode();
        var second = new StyleNode();
        second.Classes.Add("invalid");
        var panel = new Panel();
        panel.Children.Add(first);
        panel.Children.Add(second);
        var scene = new Window(panel);
        scene.SetStyleSheets([CreateSheet(20)]);
        panel.UpdateStyles();
        var notifications = 0;
        using var subscription = first.Subscribe(StyleNode.ValueProperty, (_, _) => notifications++);
        var candidate = new StyleSheet([
            new StyleRule(StyleSelector.For<StyleNode>(), [StyleSetter.Create(StyleNode.ValueProperty, 30)]),
            new StyleRule(StyleSelector.For<StyleNode>([StyleSelectorCondition.Class("invalid")]),
                [StyleSetter.Create(StyleNode.ValueProperty, -1)])
        ]);

        scene.SetStyleSheets([candidate]);
        Assert.Throws<ArgumentException>(panel.UpdateStyles);

        Assert.Equal(30, first.Value);
        Assert.Equal(20, second.Value);
        Assert.Equal(1, notifications);
        scene.SetStyleSheets([CreateSheet(40)]);
        panel.UpdateStyles();
        Assert.Equal(40, first.Value);
        Assert.Equal(40, second.Value);
    }

    [Fact]
    public void ReadingDoesNotResolvePendingInvalidStyles()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([CreateSheet(-1)]);
        Assert.Equal(0, node.Value);

        Assert.Throws<ArgumentException>(node.UpdateStyles);
        Assert.Equal(0, node.Value);
        Assert.Empty(node.GetStyleValueSources(StyleNode.ValueProperty));
        scene.SetStyleSheets([CreateSheet(20)]);
        Assert.Equal(0, node.Value);
        node.UpdateStyles();
        Assert.Equal(20, node.Value);
    }

    [Fact]
    public void NullableStyleValuesArePassedToTheValidator()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StyleNode>(),
                    [StyleSetter.Create<string?>(StyleNode.OptionalProperty, "invalid")])
            ])
        ]);
        Assert.Throws<ArgumentException>(node.UpdateStyles);
        Assert.Equal("initial", node.GetValue(StyleNode.OptionalProperty));

        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StyleNode>(),
                    [StyleSetter.Create<string?>(StyleNode.OptionalProperty, null)])
            ])
        ]);
        node.UpdateStyles();

        Assert.Null(node.GetValue(StyleNode.OptionalProperty));
    }

    [Fact]
    public void NullableValueTypeStylesValidateBothBoxingForms()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([CreateNullableSheet(null)]);
        node.UpdateStyles();
        Assert.Null(node.GetValue(StyleNode.NullableValueProperty));

        scene.SetStyleSheets([CreateNullableSheet(7)]);
        node.UpdateStyles();
        Assert.Equal(7, node.GetValue(StyleNode.NullableValueProperty));

        scene.SetStyleSheets([CreateNullableSheet(-1)]);
        Assert.Throws<ArgumentException>(node.UpdateStyles);
        Assert.Equal(7, node.GetValue(StyleNode.NullableValueProperty));
    }

    [Fact]
    public void ComponentWinnersAreCombinedBeforeValidation()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([CreateSpacingSheet(4, 4)]);
        node.UpdateStyles();
        Assert.Equal(new Thickness(4, 0, 4, 0), node.GetValue(StyleNode.SpacingProperty));
        var notifications = 0;
        using var subscription = node.Subscribe(StyleNode.SpacingProperty, (_, _) => notifications++);

        scene.SetStyleSheets([CreateSpacingSheet(4, 5)]);
        Assert.Throws<ArgumentException>(node.UpdateStyles);

        Assert.Equal(new Thickness(4, 0, 4, 0), node.GetValue(StyleNode.SpacingProperty));
        Assert.Equal(0, notifications);
    }

    [Theory]
    [InlineData("theme.css", false)]
    [InlineData("theme.css", true)]
    [InlineData(null, false)]
    public void CssRejectionReportsTheWinningDeclarationAndPreservesSnapshot(string? sourceName, bool masked)
    {
        var node = new StyleNode();
        if (masked)
            node.Value = 40;
        var scene = new Window(node);
        scene.SetStyleSheets([CreateSheet(20)]);
        node.UpdateStyles();
        var notifications = 0;
        using var subscription = node.Subscribe(StyleNode.ValueProperty, (_, _) => notifications++);
        scene.SetStyleSheets([
            StyleSheet.Parse(
                "PropertyValidationStyleNode {\n    validated-value: -1;\n}", sourceName)
        ]);

        var error = Assert.Throws<StyleParseException>(node.UpdateStyles);

        Assert.Equal(StyleParseError.InvalidValue, error.Error);
        Assert.Equal(sourceName, error.SourceName);
        Assert.Equal(2, error.Line);
        Assert.Equal(5, error.Column);
        Assert.Equal("validated-value".Length, error.Length);
        var rejection = Assert.IsType<ArgumentException>(error.InnerException);
        Assert.Equal("value", rejection.ParamName);
        Assert.Equal(
            $"Failed to apply style property 'Value': InvalidValue at {sourceName}(2:5).{Environment.NewLine}" +
            $"Reason: {rejection.Message}{Environment.NewLine}" +
            $"Winning declarations:{Environment.NewLine}" +
            $"  validated-value at {sourceName}(2:5)", error.Message);
        Assert.Equal(masked ? 40 : 20, node.Value);
        Assert.Equal(0, notifications);
        node.ClearValue(StyleNode.ValueProperty);
        Assert.Equal(20, node.Value);
        scene.SetStyleSheets([CreateSheet(30)]);
        node.UpdateStyles();
        Assert.Equal(30, node.Value);
    }

    [Fact]
    public void InvalidCssLoserIsNotValidated()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            StyleSheet.Parse("PropertyValidationStyleNode { validated-value: -1; }", "loser.css"),
            StyleSheet.Parse("PropertyValidationStyleNode { validated-value: 20; }", "winner.css")
        ]);

        node.UpdateStyles();

        Assert.Equal(20, node.Value);
        Assert.Equal("winner.css", Assert.Single(node.GetStyleValueSources(StyleNode.ValueProperty)).SheetSourceName);
    }

    [Fact]
    public void RejectedVariableValueReportsTheConsumingDeclaration()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            StyleSheet.Parse(
                "PropertyValidationStyleNode {\n    --candidate: -1;\n    validated-value: var(--candidate);\n}",
                "variables.css")
        ]);

        var error = Assert.Throws<StyleParseException>(node.UpdateStyles);

        Assert.Equal("variables.css", error.SourceName);
        Assert.Equal(3, error.Line);
        Assert.Equal(5, error.Column);
        Assert.Contains("validated-value", error.Message);
        Assert.Equal(0, node.Value);
    }

    [Fact]
    public void RejectedCombinedValueReportsAllWinningDeclarations()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([CreateSpacingSheet(4, 4)]);
        node.UpdateStyles();
        scene.SetStyleSheets([
            StyleSheet.Parse("PropertyValidationStyleNode {\n    validated-spacing-left: 4;\n}", "left.css"),
            StyleSheet.Parse("PropertyValidationStyleNode {\n    validated-spacing-right: 5;\n}", "right.css")
        ]);

        var error = Assert.Throws<StyleParseException>(node.UpdateStyles);

        Assert.Equal("right.css", error.SourceName);
        Assert.Equal(2, error.Line);
        Assert.Equal(5, error.Column);
        Assert.Equal("validated-spacing-right".Length, error.Length);
        Assert.Contains($"{Environment.NewLine}  validated-spacing-left at left.css(2:5)", error.Message);
        Assert.Contains($"{Environment.NewLine}  validated-spacing-right at right.css(2:5)", error.Message);
        Assert.Equal(new Thickness(4, 0, 4, 0), node.GetValue(StyleNode.SpacingProperty));
    }

    [Theory]
    [InlineData(13)]
    [InlineData(14)]
    public void CssValidatorExceptionsPropagateWithoutWrappingAndUpdatesRecover(int value)
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([CreateSheet(20)]);
        node.UpdateStyles();
        scene.SetStyleSheets([
            StyleSheet.Parse(
                $"PropertyValidationStyleNode {{ validated-value: {value}; }}", "validator.css")
        ]);

        if (value == 13)
            Assert.Equal("validator", Assert.Throws<InvalidOperationException>(node.UpdateStyles).Message);
        else
            Assert.Same(StyleNode.ValidatorError, Assert.Throws<ArgumentException>(node.UpdateStyles));
        Assert.Equal(20, node.Value);
        scene.SetStyleSheets([CreateSheet(30)]);
        node.UpdateStyles();
        Assert.Equal(30, node.Value);
    }

    [Fact]
    public void RejectedMixedValueReportsItsCssAndCSharpSources()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StyleNode>(), [
                    StyleSetter.CreateEdge(StyleNode.SpacingProperty, StyleEdge.Left, 4)
                ])
            ]),
            StyleSheet.Parse("PropertyValidationStyleNode { validated-spacing-right: 5; }", "mixed.css")
        ]);

        var error = Assert.Throws<StyleParseException>(node.UpdateStyles);

        Assert.Equal("mixed.css", error.SourceName);
        Assert.Contains("Spacing (Left) from C# selector 'StyleNode'", error.Message);
        Assert.Contains("validated-spacing-right at mixed.css", error.Message);
        Assert.Equal(default(Thickness), node.GetValue(StyleNode.SpacingProperty));
    }

    [Fact]
    public void CSharpRuleLocationDoesNotChangeTheRejectionException()
    {
        var node = new StyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StyleNode>(), [StyleSetter.Create(StyleNode.ValueProperty, -1)],
                    new StyleSourceLocation("manual", 10, 1, 5))
            ], "manual")
        ]);

        var error = Assert.Throws<ArgumentException>(node.UpdateStyles);

        Assert.Equal("value", error.ParamName);
        Assert.StartsWith("Style value must be non-negative.", error.Message);
    }

    private static StyleSheet CreateNullableSheet(int? value) => new([
        new StyleRule(StyleSelector.For<StyleNode>(), [StyleSetter.Create(StyleNode.NullableValueProperty, value)])
    ]);

    private static StyleSheet CreateSpacingSheet(double left, double right) => new([
        new StyleRule(StyleSelector.For<StyleNode>(), [
            StyleSetter.CreateEdge(StyleNode.SpacingProperty, StyleEdge.Left, left),
            StyleSetter.CreateEdge(StyleNode.SpacingProperty, StyleEdge.Right, right)
        ])
    ]);

    private static StyleSheet CreateSheet(int value) => new([
        new StyleRule(StyleSelector.For<StyleNode>(), [StyleSetter.Create(StyleNode.ValueProperty, value)])
    ]);

    private sealed class StyleNode : UIElement
    {
        internal static readonly ArgumentException ValidatorError = new("validator", "candidate");

        internal static readonly Property<int> ValueProperty = Property.Register<StyleNode, int>(
            "Value", validate: static value => value switch
            {
                13 => throw new InvalidOperationException("validator"),
                14 => throw ValidatorError,
                _ => value >= 0
            },
            validationMessage: "Style value must be non-negative.");

        internal static readonly Property<string?> OptionalProperty = Property.Register<StyleNode, string?>(
            "Optional", "initial", validate: static value => value is null or "initial");

        internal static readonly Property<int?> NullableValueProperty = Property.Register<StyleNode, int?>(
            "NullableValue", 5, validate: static value => value is null or >= 0);

        internal static readonly Property<Thickness> SpacingProperty = Property.Register<StyleNode, Thickness>(
            "Spacing", validate: static value => value.Left == value.Right);

        static StyleNode()
        {
            CssRegistry.RegisterElement<StyleNode>("PropertyValidationStyleNode");
            CssRegistry.RegisterProperty<StyleNode, int>("validated-value", ValueProperty,
                static text => checked((int)CssValueConverters.ParseNumber(text)));
            CssRegistry.RegisterProperty<StyleNode>("validated-spacing-left", static text =>
            [
                StyleSetter.CreateEdge(SpacingProperty, StyleEdge.Left, CssValueConverters.ParseLength(text))
            ], keyword => [StyleSetter.CreateEdge(SpacingProperty, StyleEdge.Left, keyword)]);
            CssRegistry.RegisterProperty<StyleNode>("validated-spacing-right", static text =>
            [
                StyleSetter.CreateEdge(SpacingProperty, StyleEdge.Right, CssValueConverters.ParseLength(text))
            ], keyword => [StyleSetter.CreateEdge(SpacingProperty, StyleEdge.Right, keyword)]);
        }

        internal int Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }
}