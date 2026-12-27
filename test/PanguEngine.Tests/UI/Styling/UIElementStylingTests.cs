using PanguEngine.Collections;
using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI.Styling;

[Collection(UIToolkitCollection.Name)]
public sealed class UIElementStylingTests
{
    private static readonly PseudoClass Loading = PseudoClass.Get("loading");
    private static readonly PseudoClass Phantom = PseudoClass.Get("phantom");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedEmAndRemEdgesObserveTheUpdatedRelativeFontTogether(bool throughInheritedFont)
    {
        var root = new Panel { FontSize = 20 };
        var parent = throughInheritedFont ? new Panel() : root;
        if (throughInheritedFont)
            root.Children.Add(parent);
        var child = new Panel();
        parent.Children.Add(child);
        child.SetStyle(Region.PaddingProperty,
            new Thickness<Length>(horizontal: Length.Em(1), vertical: Length.Rem(1)));
        child.SetStyle(UIElement.FontSizeProperty, Length.Percent(150));
        var changes = new List<Thickness>();
        using var subscription = child.Subscribe(Region.PaddingProperty, (_, args) => changes.Add(args.NewValue));
        root.FontSize = 24;
        Assert.Equal(new Thickness(36, 24), Assert.Single(changes));
    }

    [Fact]
    public void InternalFontDependenciesSurviveSuppressedHostNotifications()
    {
        var parent = new Panel { FontSize = 20 };
        var child = new SilentPanel();
        parent.Children.Add(child);
        child.SetStyle(UIElement.WidthProperty, Length.Em(2));
        parent.FontSize = 24;
        Assert.Equal(48, child.Width);
        child.FontSize = 30;
        Assert.Equal(60, child.Width);
    }

    private sealed class SilentPanel : Panel
    {
        protected override void OnPropertyChanged(PropertyChangedEventArgs eventArgs)
        {
        }
    }

    [Fact]
    public void RetryingAfterInterruptedFontCommitAppliesRemainingDeclarationsWithoutRenotifyingTheFont()
    {
        var node = new StackPanel();
        var window = new Window(node);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { font-size: 20px; spacing: 0.5em; }")]);
        var notifications = 0;
        using var subscription = node.Subscribe(UIElement.FontSizeProperty, (_, _) =>
        {
            notifications++;
            throw new InvalidOperationException();
        });
        Assert.Throws<InvalidOperationException>(node.UpdateStyles);
        Assert.Equal(20, node.FontSize);
        Assert.Equal(0, node.Spacing);
        node.UpdateStyles();
        Assert.Equal(1, notifications);
        Assert.Equal(10, node.Spacing);
    }

    [Fact]
    public void RetryingInterruptedFontPropagationRefreshesLocalAndInheritedDeclarations()
    {
        var root = new StackPanel();
        var child = new StackPanel();
        root.Children.Add(child);
        root.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        child.SetStyle(StackPanel.SpacingProperty, StyleKeyword.Inherit);
        child.SetStyle(UIElement.WidthProperty, Length.Em(2));
        child.SetStyle(UIElement.HeightProperty, Length.Rem(3));
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel:root { font-size: 20px; }")]);
        var notifications = 0;
        using var subscription = root.Subscribe(UIElement.FontSizeProperty, (_, _) =>
        {
            notifications++;
            throw new InvalidOperationException();
        });

        Assert.Throws<InvalidOperationException>(root.UpdateStyles);
        Assert.Equal(20, root.FontSize);
        Assert.Equal(8, root.Spacing);
        root.UpdateStyles();

        Assert.Equal(1, notifications);
        Assert.Equal(10, root.Spacing);
        Assert.Equal(10, child.Spacing);
        Assert.Equal(40, child.Width);
        Assert.Equal(60, child.Height);
        Assert.True(root.IsStyleSubtreeValid);
    }

    [Fact]
    public void AnInterruptedInheritedNotificationLeavesPreviouslyStyledDescendantsPending()
    {
        var root = new Panel();
        var parent = new Panel();
        var child = new StackPanel();
        root.Children.Add(parent);
        parent.Children.Add(child);
        child.SetStyle(UIElement.FontSizeProperty, Length.Em(2));
        child.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { width: 1em; }")]);
        root.UpdateStyles();
        using var subscription =
            parent.Subscribe(UIElement.FontSizeProperty, (_, _) => throw new InvalidOperationException());

        Assert.Throws<InvalidOperationException>(() => root.FontSize = 20);
        Assert.False(root.IsStyleSubtreeValid);
        Assert.Equal(32, child.Width);
        root.UpdateStyles();
        Assert.Equal(40, child.FontSize);
        Assert.Equal(40, child.Width);
        Assert.Equal(20, child.Spacing);
        Assert.True(root.IsStyleSubtreeValid);
    }

    [Fact]
    public void RetryingALocalRelativeFontSkipsRemovedSheetDependencies()
    {
        var limit = StyleProperty.RegisterLength<StackPanel>(Guid.NewGuid().ToString(), validate: value => value <= 20);
        var root = new Panel();
        var child = new StackPanel();
        root.Children.Add(child);
        child.SetStyle(UIElement.FontSizeProperty, Length.Em(1));
        var window = new Window(root);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StackPanel>(),
                    [StyleSetter.Create(limit, Length.Em(1))])
            ])
        ]);
        root.UpdateStyles();
        Assert.Equal(16, child.GetValue(limit));
        using var subscription =
            root.Subscribe(UIElement.FontSizeProperty, (_, _) => throw new InvalidOperationException());
        Assert.Throws<InvalidOperationException>(() => root.FontSize = 30);

        window.SetStyleSheets([]);
        root.UpdateStyles();
        Assert.Equal(30, child.FontSize);
        Assert.Equal(0, child.GetValue(limit));
    }

    [Fact]
    public void RetryingInvalidLocalDependencyRequiresAValidCalculation()
    {
        var limit = StyleProperty.RegisterLength<Panel>(Guid.NewGuid().ToString(), validate: value => value <= 20);
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        child.SetStyle(limit, Length.Em(1));
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("Panel:root { font-size: 30px; }")]);

        Assert.Throws<ArgumentException>(root.UpdateStyles);
        Assert.Throws<ArgumentException>(root.UpdateStyles);
        Assert.False(root.IsStyleSubtreeValid);
        Assert.Equal(16, child.GetValue(limit));
        window.SetStyleSheets([StyleSheet.Parse("Panel:root { font-size: 18px; }")]);
        root.UpdateStyles();
        Assert.Equal(18, child.GetValue(limit));
        Assert.True(root.IsStyleSubtreeValid);
    }

    [Fact]
    public void RetryingAnInheritedPercentageRechecksAnInterruptedCalculationWithoutAPixelChange()
    {
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        child.SetStyle(UIElement.WidthProperty, StyleKeyword.Inherit);
        var window = new Window(root) { UseLayoutRounding = false };
        child.Measure(new Size(100, 20), new Size(double.MaxValue, 20));
        child.Arrange(new Rect(0, 0, 100, 20));
        window.SetStyleSheets([StyleSheet.Parse("Panel:root { width: 200%; }")]);

        Assert.Throws<ArgumentOutOfRangeException>(root.UpdateStyles);
        Assert.Throws<ArgumentOutOfRangeException>(root.UpdateStyles);
        Assert.True(double.IsNaN(child.Width));
        window.SetStyleSheets([StyleSheet.Parse("Panel:root { width: 50%; }")]);
        root.UpdateStyles();
        Assert.Equal(double.MaxValue / 2, child.Width);
    }

    [Fact]
    public void RetryingInvalidLocalLengthDoesNotAdvanceToLaterStyleSetters()
    {
        var limit = StyleProperty.RegisterLength<StackPanel>(Guid.NewGuid().ToString(), validate: value => value <= 20);
        var node = new StackPanel();
        node.SetStyle(limit, Length.Em(1));
        var window = new Window(node);
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { font-size: 30px; opacity: 0.5; }")]);

        Assert.Throws<ArgumentException>(node.UpdateStyles);
        Assert.Equal(1, node.Opacity);
        Assert.Throws<ArgumentException>(node.UpdateStyles);
        Assert.Equal(1, node.Opacity);
        node.SetStyle(limit, Length.Em(0.5));
        node.UpdateStyles();
        Assert.Equal(0.5, node.Opacity);
    }

    [Fact]
    public void FailedRemovalReleasesTheOldWindowAndReconnectsTheWholeSubtree()
    {
        var limit = StyleProperty.RegisterLength<Panel>(Guid.NewGuid().ToString(), validate: value => value <= 12);
        var root = new Panel { FontSize = 10 };
        var child = new Panel { FontSize = 16 };
        var nested = new Panel();
        child.Children.Add(nested);
        root.Children.Add(child);
        _ = new Window(root);
        child.SetStyle(limit, Length.Rem(1));
        nested.SetStyle(UIElement.WidthProperty, Length.Rem(2));
        root.UpdateStyles();
        root.Measure(new Size(100, 100));

        Assert.Throws<ArgumentException>(() => root.Children.Remove(child));
        Assert.Empty(root.Children);
        Assert.Null(child.Parent);
        Assert.Null(child.Window);
        Assert.Null(nested.Window);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsStyleValid);
        root.FontSize = 11;
        Assert.Equal(10, child.GetValue(limit));
        Assert.Throws<ArgumentException>(child.UpdateStyles);
        child.FontSize = 12;
        child.UpdateStyles();
        Assert.Equal(12, child.GetValue(limit));
        Assert.Equal(24, nested.Width);

        var next = new Panel { FontSize = 9 };
        var window = new Window(next);
        next.Children.Add(child);
        Assert.Same(window, nested.Window);
        Assert.Equal(9, child.GetValue(limit));
        Assert.Equal(18, nested.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedAttachmentKeepsNewOwnershipAndAllowsRecovery(bool crossWindow)
    {
        var limit = StyleProperty.RegisterLength<Panel>(Guid.NewGuid().ToString(), validate: value => value <= 20);
        var old = new Panel();
        var target = new Panel { FontSize = 30 };
        var window = new Window(target);
        var child = new Panel();
        var nested = new Panel();
        child.Children.Add(nested);
        if (crossWindow)
        {
            _ = new Window(old);
            old.Children.Add(child);
        }

        nested.SetStyle(limit, Length.Em(1));
        target.UpdateStyles();
        target.Measure(new Size(100, 100));

        Assert.Throws<ArgumentException>(() => target.Children.Add(child));
        Assert.Empty(old.Children);
        Assert.Same(child, Assert.Single(target.Children));
        Assert.Same(target, child.Parent);
        Assert.Same(window, child.Window);
        Assert.Same(window, nested.Window);
        Assert.False(target.IsMeasureValid);
        Assert.False(target.IsStyleValid);
        Assert.Throws<ArgumentException>(target.UpdateStyles);
        target.FontSize = 18;
        target.UpdateStyles();
        Assert.Equal(18, nested.GetValue(limit));
    }

    [Fact]
    public void ParentNotificationFailureDoesNotStartWindowNotificationsDuringCleanup()
    {
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        _ = new Window(root);
        var error = new InvalidOperationException("parent");
        using var parent = child.Subscribe(UIElement.ParentProperty, (_, _) => throw error);
        using var window = child.Subscribe(UIElement.WindowProperty,
            (_, _) => throw new InvalidOperationException("window"));

        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => root.Children.Remove(child)));
    }

    [Fact]
    public void FailedBatchRemovalDoesNotLeaveLaterChildrenAttachedToTheOldRoot()
    {
        var limit = StyleProperty.RegisterLength<Panel>(Guid.NewGuid().ToString(), validate: value => value <= 12);
        var root = new Panel { FontSize = 10 };
        var parent = new Panel { Visibility = Visibility.Hidden, StyleId = "parent" };
        var sibling = new Panel();
        root.Children.AddRange([parent, sibling]);
        var first = new Panel { FontSize = 16 };
        var next = new Panel { FontSize = 20 };
        parent.Children.AddRange([first, next]);
        var window = new Window(root);
        window.SetStyleSheets([StyleSheet.Parse("#parent:empty + Panel { opacity: 0.5; }")]);
        first.SetStyle(limit, Length.Rem(1));
        next.SetStyle(UIElement.WidthProperty, Length.Rem(2));
        root.UpdateStyles();
        Assert.Equal(1, sibling.Opacity);

        Assert.Throws<ArgumentException>(parent.Children.Clear);
        Assert.Empty(parent.Children);
        Assert.Null(next.Parent);
        Assert.Null(next.Window);
        Assert.True(first.IsEffectivelyVisible);
        Assert.True(next.IsEffectivelyVisible);
        next.UpdateStyles();
        Assert.Equal(40, next.Width);
        root.FontSize = 11;
        Assert.Equal(40, next.Width);
        root.UpdateStyles();
        Assert.Equal(0.5, sibling.Opacity);
    }

    [Fact]
    public void RootDependenciesDistinguishElementsWithEqualBusinessValues()
    {
        var root = new Panel();
        var left = new Panel();
        var right = new Panel();
        root.Children.Add(left);
        root.Children.Add(right);
        var first = new EqualPanel();
        var second = new EqualPanel();
        left.Children.Add(first);
        right.Children.Add(second);
        first.SetStyle(UIElement.WidthProperty, Length.Rem(2));
        second.SetStyle(UIElement.WidthProperty, Length.Rem(1));
        root.FontSize = 20;
        Assert.Equal(40, first.Width);
        Assert.Equal(20, second.Width);
        first.ClearValue(UIElement.WidthProperty);
        root.FontSize = 24;
        Assert.Equal(24, second.Width);
    }

    private sealed class EqualPanel : Panel
    {
        public override bool Equals(object? obj) => obj is EqualPanel;
        public override int GetHashCode() => 1;
    }

    [Fact]
    public void EqualBindingWriteRemovesTheDeclarationAndBoundTargetsRejectSetStyle()
    {
        var node = new StackPanel { FontSize = 16 };
        var source = new StackPanel { Spacing = 8 };
        node.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        node.Bind(StackPanel.SpacingProperty, source, StackPanel.SpacingProperty);
        node.FontSize = 20;
        Assert.Equal(8, node.Spacing);
        Assert.Throws<InvalidOperationException>(() => node.SetStyle(StackPanel.SpacingProperty, StyleKeyword.Initial));
        source.Spacing = 6;
        Assert.Equal(6, node.Spacing);
        node.Unbind(StackPanel.SpacingProperty);
        node.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        Assert.Equal(10, node.Spacing);
    }

    [Fact]
    public void LocalKeywordsRejectReadOnlyProperties()
    {
        var node = new Button();

        Assert.Throws<ArgumentException>(() => node.SetStyle(Control.IsPressedProperty, StyleKeyword.Initial));
        Assert.Throws<ArgumentException>(() => node.SetStyle(Control.IsPressedProperty, StyleKeyword.Inherit));
    }

    [Fact]
    public void ExplicitInheritanceSkipsIncompatibleAncestorsAndTracksConcreteNull()
    {
        var property = Property.Register<StackPanel, string?>(Guid.NewGuid().ToString(), "default");
        var ancestor = new StackPanel();
        var gap = new Panel();
        var child = new StackPanel();
        ancestor.Children.Add(gap);
        gap.Children.Add(child);
        ancestor.SetValue(property, null);
        child.SetStyle(property, StyleKeyword.Inherit);
        Assert.Null(child.GetValue(property));
        ancestor.SetValue(property, "changed");
        Assert.Equal("changed", child.GetValue(property));
        child.SetStyle(property, StyleKeyword.Unset);
        Assert.Equal("default", child.GetValue(property));
    }

    [Fact]
    public void EqualSpacingReplacementsSwitchDependenciesAndClearUsesTheLatestMaskedRule()
    {
        var parent = new Panel { FontSize = 16 };
        var panel = new StackPanel();
        parent.Children.Add(panel);
        var window = new Window(parent);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<StackPanel>(),
                    [StyleSetter.Create(StackPanel.SpacingProperty, Length.Em(0.5))])
            ])
        ]);
        parent.UpdateStyles();
        Assert.Equal(8, panel.Spacing);
        var changes = new List<double>();
        using var subscription = panel.Subscribe(StackPanel.SpacingProperty, (_, args) => changes.Add(args.NewValue));

        panel.Spacing = 8;
        panel.SetStyle(StackPanel.SpacingProperty, Length.Em(0.5));
        parent.FontSize = 20;
        Assert.Equal(10, panel.Spacing);
        panel.Spacing = 10;
        window.SetStyleSheets([StyleSheet.Parse("StackPanel { spacing: 0.25em; }")]);
        parent.UpdateStyles();
        parent.FontSize = 24;
        Assert.Equal(10, panel.Spacing);
        panel.ClearValue(StackPanel.SpacingProperty);
        Assert.Equal(6, panel.Spacing);
        parent.FontSize = 32;
        Assert.Equal(new double[] { 10, 6, 8 }, changes);
    }

    [Fact]
    public void RelativeFontAndRootDependenciesFollowAReparentedSubtree()
    {
        var first = new Panel { FontSize = 16 };
        var second = new Panel { FontSize = 24 };
        var branch = new Panel { FontSize = 20 };
        var child = new StackPanel();
        first.Children.Add(branch);
        branch.Children.Add(child);
        child.SetStyle(UIElement.FontSizeProperty, Length.Percent(150));
        child.SetStyle(StackPanel.SpacingProperty, Length.Rem(0.5));
        Assert.Equal(30, child.FontSize);
        Assert.Equal(8, child.Spacing);

        first.Children.Remove(branch);
        second.Children.Add(branch);
        first.FontSize = 40;
        Assert.Equal(12, child.Spacing);
        second.FontSize = 32;
        branch.FontSize = 16;
        Assert.Equal(16, child.Spacing);
        Assert.Equal(24, child.FontSize);
    }

    [Fact]
    public void LocalKeywordsOnAnAttachedPropertyMaskTheRuleUntilCleared()
    {
        var property = Property.RegisterAttached<Panel, UIElement, int>(Guid.NewGuid().ToString(), 7,
            inherits: true);
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        root.SetValue(property, 8);
        var window = new Window(root);
        window.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<Panel>(),
                    [StyleSetter.Create(property, 10)])
            ])
        ]);
        root.UpdateStyles();
        Assert.Equal(10, child.GetValue(property));
        child.SetStyle(property, StyleKeyword.Initial);
        Assert.Equal(7, child.GetValue(property));
        child.SetStyle(property, StyleKeyword.Unset);
        root.SetValue(property, 9);
        Assert.Equal(9, child.GetValue(property));
        child.ClearValue(property);
        Assert.Equal(10, child.GetValue(property));
    }

    [Fact]
    public void LocalValueMasksStyleAndClearRestoresStyle()
    {
        var button = new Button();
        ApplyTheme(button, Rule(StyleSelector.For<Button>(), Setter(Region.BackgroundProperty, Brush(1, 2, 3))));

        button.Background = new SolidColorBrush(4, 5, 6);
        Assert.Equal(new SolidColorBrush(4, 5, 6), button.Background);

        button.ClearValue(Region.BackgroundProperty);
        Assert.Equal(new SolidColorBrush(1, 2, 3), button.Background);
    }

    [Fact]
    public void BindingMasksStyleAndUnbindKeepsLocalUntilClear()
    {
        var source = new Button { Background = Brush(7) };
        var target = new Button();
        ApplyTheme(target, Rule(StyleSelector.For<Button>(), Setter(Region.BackgroundProperty, Brush(1))));
        target.Bind(Region.BackgroundProperty, source, Region.BackgroundProperty);

        source.Background = Brush(8);

        Assert.Equal(Brush(8), target.Background);
        Assert.True(Assert.Single(target.GetStyleValueSources(Region.BackgroundProperty)).IsMaskedByLocalValue);

        target.Unbind(Region.BackgroundProperty);
        source.Background = Brush(9);

        Assert.Equal(Brush(8), target.Background);
        target.ClearValue(Region.BackgroundProperty);
        Assert.Equal(Brush(1), target.Background);
        Assert.False(Assert.Single(target.GetStyleValueSources(Region.BackgroundProperty)).IsMaskedByLocalValue);
    }

    [Fact]
    public void LocalValueMasksStyleChangeWithoutNotification()
    {
        var button = new Button();
        ApplyTheme(button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("primary")]),
                Setter(Region.BackgroundProperty, Brush(1))));
        button.Background = new SolidColorBrush(7, 7, 7);

        var changes = 0;
        button.PropertyChanged += (_, e) =>
            changes += ReferenceEquals(e.Property, Region.BackgroundProperty) ? 1 : 0;

        button.Classes.Add("primary");

        button.GetStyleRoot().UpdateStyles();

        Assert.Equal(new SolidColorBrush(7, 7, 7), button.Background);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ClassMutationRecomputesOnlyOnRealChange()
    {
        var button = new Button();
        ApplyTheme(button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("primary")]),
                Setter(Region.BackgroundProperty, Brush(1))));

        var changes = 0;
        button.PropertyChanged += (_, e) =>
            changes += ReferenceEquals(e.Property, Region.BackgroundProperty) ? 1 : 0;

        Assert.True(button.Classes.Add("primary"));
        button.GetStyleRoot().UpdateStyles();
        Assert.False(button.Classes.Add("primary"));
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, changes);
    }

    [Fact]
    public void StyleIdChangeRecomputesOnlyOnRealChange()
    {
        var button = new Button();
        ApplyTheme(button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Id("save")]),
                Setter(Region.BackgroundProperty, Brush(1))));

        var changes = 0;
        button.PropertyChanged += (_, e) =>
            changes += ReferenceEquals(e.Property, Region.BackgroundProperty) ? 1 : 0;

        button.StyleId = "save";
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, changes);

        button.StyleId = "save";
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, changes);

        button.StyleId = "other";
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(2, changes);
    }

    [Fact]
    public void PseudoClassChangeTriggersStyleRefresh()
    {
        var button = new Button();
        ApplyTheme(button, Rule(
            StyleSelector.For<Button>([StyleSelectorCondition.Pseudo(PseudoClass.Hover)]),
            Setter(Region.BackgroundProperty, Brush(9))));

        var original = button.Background;

        button.SetHovered(true);
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(Brush(9), button.Background);

        button.SetHovered(false);
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(original, button.Background);
    }

    [Fact]
    public void EarlierPropertyHandlerCanLocallyMaskLaterStyleNotification()
    {
        var button = new Button();
        var scene = new Window(button);
        var changes = new List<PropertyChangedEventArgs>();
        button.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, Region.BackgroundProperty) &&
                !ReferenceEquals(e.Property, Region.BorderBrushProperty))
                return;
            changes.Add(e);
            if (changes.Count == 1)
                button.SetValue(ReferenceEquals(e.Property, Region.BackgroundProperty)
                    ? Region.BorderBrushProperty
                    : Region.BackgroundProperty, Brush(9));
        };
        var sheet = new StyleSheet([
            Rule(StyleSelector.For<Button>(), Setter(Region.BackgroundProperty, Brush(1))),
            Rule(StyleSelector.For<Button>(), Setter(Region.BorderBrushProperty, Brush(2)))
        ]);

        scene.SetStyleSheets([sheet]);
        button.UpdateStyles();

        Assert.Equal(2, changes.Count);
        Assert.NotSame(changes[0].Property, changes[1].Property);
        Assert.Equal(Brush(9), changes[1].NewValue);
        var maskedProperty = ReferenceEquals(changes[0].Property, Region.BackgroundProperty)
            ? Region.BorderBrushProperty
            : Region.BackgroundProperty;
        Assert.Equal(Brush(9), button.GetValue(maskedProperty));
    }

    [Fact]
    public void ClassSwitchLocallyMasksLaterStyleNotification()
    {
        var button = new Button();
        ApplyTheme(
            button,
            Rule(
                StyleSelector.For<Button>(),
                Setter(Region.BackgroundProperty, Brush(1)),
                Setter(Region.BorderBrushProperty, Brush(2))),
            Rule(
                StyleSelector.For<Button>([StyleSelectorCondition.Class("primary")]),
                Setter(Region.BackgroundProperty, Brush(5)),
                Setter(Region.BorderBrushProperty, Brush(6))));

        var changes = new List<PropertyChangedEventArgs>();
        button.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, Region.BackgroundProperty) &&
                !ReferenceEquals(e.Property, Region.BorderBrushProperty))
                return;
            changes.Add(e);
            if (changes.Count == 1)
                button.SetValue(ReferenceEquals(e.Property, Region.BackgroundProperty)
                    ? Region.BorderBrushProperty
                    : Region.BackgroundProperty, Brush(9));
        };

        button.Classes.Add("primary");
        button.GetStyleRoot().UpdateStyles();

        Assert.Equal(2, changes.Count);
        Assert.NotSame(changes[0].Property, changes[1].Property);
        Assert.Equal(Brush(9), changes[1].NewValue);
        var maskedProperty = ReferenceEquals(changes[0].Property, Region.BackgroundProperty)
            ? Region.BorderBrushProperty
            : Region.BackgroundProperty;
        Assert.Equal(Brush(9), button.GetValue(maskedProperty));
    }

    [Fact]
    public void StyleChangeExceptionStopsRemainingNotifications()
    {
        var button = new Button();
        var scene = new Window(button);
        scene.SetBaseStyleSheets([]);
        var notified = new List<Property>();
        var failure = new InvalidOperationException("style-fail");
        button.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, Region.BackgroundProperty) ||
                ReferenceEquals(e.Property, Region.BorderBrushProperty))
            {
                notified.Add(e.Property);
                throw failure;
            }
        };

        scene.SetStyleSheets([
            new StyleSheet([
                Rule(StyleSelector.For<Button>(), Setter(Region.BackgroundProperty, Brush(1))),
                Rule(StyleSelector.For<Button>(), Setter(Region.BorderBrushProperty, Brush(2)))
            ])
        ]);
        var exception = Assert.Throws<InvalidOperationException>(button.UpdateStyles);

        Assert.Same(failure, exception);
        var property = Assert.Single(notified);
        Assert.Equal(property == Region.BackgroundProperty ? Brush(1) : null, button.Background);
        Assert.Equal(property == Region.BorderBrushProperty ? Brush(2) : null, button.BorderBrush);
        Assert.False(button.IsUpdatingStyles);
        Assert.False(button.Window!.IsUpdatingLayout);
    }

    [Fact]
    public void ComparisonFailureKeepsThePropertyCommitAndLeavesLaterNodesPending()
    {
        var root = new Panel();
        var first = new Panel();
        var failing = new GuardedStyleNode();
        var last = new Panel();
        root.Children.Add(first);
        root.Children.Add(failing);
        root.Children.Add(last);
        var scene = new Window(root);
        scene.SetStyleSheets([
            new StyleSheet([
                Rule(StyleSelector.For<Panel>(), Setter(UIElement.OpacityProperty, 0.4)),
                Rule(StyleSelector.For<GuardedStyleNode>(),
                    Setter(GuardedStyleNode.ValueProperty, new GuardedValue(0.5)))
            ])
        ]);
        var firstNotifications = 0;
        first.PropertyChanged += (_, args) =>
            firstNotifications += args.Property == UIElement.OpacityProperty ? 1 : 0;

        GuardedValue.ThrowOnCompare = true;
        try
        {
            Assert.Throws<InvalidOperationException>(root.UpdateStyles);
        }
        finally
        {
            GuardedValue.ThrowOnCompare = false;
        }

        Assert.Equal(0.4, first.Opacity);
        Assert.Equal(0.5, failing.GetValue(GuardedStyleNode.ValueProperty).Number);
        Assert.Equal(1d, last.Opacity);
        Assert.False(root.IsStyleSubtreeValid);
        Assert.False(failing.IsStyleSubtreeValid);
        Assert.False(root.IsUpdatingStyles);
        Assert.False(scene.IsUpdatingLayout);

        root.UpdateStyles();

        Assert.Equal(0.5, failing.GetValue(GuardedStyleNode.ValueProperty).Number);
        Assert.Equal(0.4, last.Opacity);
        Assert.Equal(1, firstNotifications);
        Assert.True(root.IsStyleSubtreeValid);
    }

    [Fact]
    public void LaterChildUpdateDoesNotClearAncestorInvalidation()
    {
        var root = new Panel();
        var first = new Panel { StyleId = "first" };
        var last = new Panel { StyleId = "last" };
        root.Children.Add(first);
        root.Children.Add(last);
        var scene = new Window(root);
        scene.SetStyleSheets([StyleSheet.Parse("#first.active, #last.active { opacity: 0.4; }")]);
        root.UpdateStyles();
        var notifications = 0;
        first.PropertyChanged += (_, args) =>
        {
            if (args.Property != UIElement.OpacityProperty)
                return;
            notifications++;
            last.Classes.Add("active");
        };

        first.Classes.Add("active");
        root.UpdateStyles();

        Assert.Equal(0.4, last.Opacity);
        Assert.True(first.IsStyleSubtreeValid);
        Assert.True(last.IsStyleSubtreeValid);
        Assert.True(root.IsStyleValid);
        Assert.False(root.IsStyleSubtreeValid);

        root.UpdateStyles();

        Assert.True(root.IsStyleSubtreeValid);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void NotificationFailureStopsBeforeUpdatingLaterNodes()
    {
        var root = new Panel();
        var first = new Panel();
        var last = new Panel();
        root.Children.Add(first);
        root.Children.Add(last);
        var scene = new Window(root);
        scene.SetStyleSheets([StyleSheet.Parse("Panel { opacity: 0.4; }")]);
        var expected = new InvalidOperationException("notification failed");
        first.PropertyChanged += (_, args) =>
        {
            if (args.Property == UIElement.OpacityProperty)
                throw expected;
        };

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(root.UpdateStyles));
        Assert.Equal(0.4, first.Opacity);
        Assert.Equal(1d, last.Opacity);
        Assert.False(root.IsStyleSubtreeValid);

        Assert.False(root.IsUpdatingStyles);
        Assert.False(first.IsUpdatingStyles);
        Assert.False(last.IsUpdatingStyles);

        root.UpdateStyles();

        Assert.Equal(0.4, last.Opacity);
        Assert.True(root.IsStyleSubtreeValid);
    }

    [Fact]
    public void StandaloneStyleNotificationCannotReenterTheSameTree()
    {
        var button = new Button();
        Exception? error = null;
        button.PropertyChanged += (_, args) =>
        {
            if (args.Property != Region.BackgroundProperty)
                return;
            Assert.True(button.IsUpdatingStyles);
            error = Record.Exception(button.UpdateStyles);
        };

        button.UpdateStyles();

        Assert.IsType<InvalidOperationException>(error);
        Assert.False(button.IsUpdatingStyles);
        Assert.True(button.IsStyleSubtreeValid);
    }

    [Fact]
    public void RemovedLaterNodeIsNotUpdatedByTheOldTree()
    {
        var root = new Panel();
        var first = new Panel();
        var last = new Button();
        root.Children.Add(first);
        root.Children.Add(last);
        var scene = new Window(root);
        scene.SetStyleSheets([StyleSheet.Parse("Panel { opacity: 0.4; } Button { background: #010203; }")]);
        first.PropertyChanged += (_, args) =>
        {
            if (args.Property == UIElement.OpacityProperty)
                root.Children.Remove(last);
        };

        root.UpdateStyles();

        Assert.Null(last.Parent);
        Assert.Null(last.Window);
        Assert.Null(last.Background);
        Assert.False(last.IsStyleSubtreeValid);
        last.UpdateStyles();
        Assert.True(last.IsStyleSubtreeValid);
        Assert.NotEqual(new SolidColorBrush(1, 2, 3), last.Background);
    }

    [Fact]
    public void ReentrantStyleChangeRemainsPendingUntilTheNextApplication()
    {
        var button = new Button();
        ApplyTheme(
            button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("x")]),
                Setter(Region.BackgroundProperty, Brush(5))),
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("extra")]),
                Setter(Region.BackgroundProperty, Brush(9))));

        var backgroundNotifications = 0;
        var collectionNotifications = 0;
        button.Classes.Changed += (_, _) => collectionNotifications++;
        button.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, Region.BackgroundProperty))
                return;
            backgroundNotifications++;
            if (!button.Classes.Contains("extra"))
                button.Classes.Add("extra");
        };

        button.Classes.Add("x");
        button.GetStyleRoot().UpdateStyles();

        Assert.Equal(Brush(5), button.Background);
        Assert.Equal(1, backgroundNotifications);
        button.GetStyleRoot().UpdateStyles();

        Assert.Equal(Brush(9), button.Background);
        Assert.True(button.Classes.SetEquals(["x", "extra"]));
        Assert.Equal(2, backgroundNotifications);
        Assert.Equal(2, collectionNotifications);
    }

    [Fact]
    public void UnhandledClassListenerReentrancyStopsNotificationAndKeepsStylesPending()
    {
        var button = new Button();
        ApplyTheme(
            button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("x")]),
                Setter(Region.BackgroundProperty, Brush(5))),
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("extra")]),
                Setter(Region.BackgroundProperty, Brush(9))));
        var original = button.Background;
        var notifications = 0;
        var collectionNotifications = 0;
        var attemptReentrancy = true;
        button.Classes.Changed += (_, _) =>
        {
            if (attemptReentrancy)
                button.Classes.Add("extra");
        };
        button.Classes.Changed += (_, _) => collectionNotifications++;
        button.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, Region.BackgroundProperty))
                return;
            notifications++;
        };

        Assert.Throws<InvalidOperationException>(() => button.Classes.Add("x"));

        Assert.Equal(original, button.Background);
        Assert.True(button.Classes.SetEquals(["x"]));
        Assert.Equal(0, notifications);
        Assert.Equal(0, collectionNotifications);
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(Brush(5), button.Background);
        Assert.Equal(1, notifications);

        attemptReentrancy = false;
        button.Classes.Add("extra");
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(Brush(9), button.Background);
        Assert.Equal(2, notifications);
        Assert.Equal(1, collectionNotifications);
    }

    [Fact]
    public void NotificationFailureStopsPendingRecompute()
    {
        var expected = new InvalidOperationException("first notification failed");
        var button = new Button();
        ApplyTheme(
            button,
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("x")]),
                Setter(Region.BackgroundProperty, Brush(5))),
            Rule(StyleSelector.For<Button>([StyleSelectorCondition.Class("extra")]),
                Setter(Region.BackgroundProperty, Brush(9))));
        var notifications = 0;
        button.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, Region.BackgroundProperty))
                return;
            notifications++;
            if (notifications == 1)
            {
                button.Classes.Add("extra");
                throw expected;
            }
        };

        button.Classes.Add("x");
        var actual = Assert.Throws<InvalidOperationException>(button.GetStyleRoot().UpdateStyles);

        Assert.Same(expected, actual);
        Assert.Equal(Brush(5), button.Background);
        Assert.True(button.Classes.Contains("extra"));
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void ClassSetBatchPublishesOneChangeBeforeStylesAreApplied()
    {
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".primary.wide { opacity: 0.4; }")]);
        node.UpdateStyles();
        IObservableSet<string> classes = node.Classes;
        var order = new List<string>();
        var changes = new List<SetChangedEventArgs<string>>();
        node.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, UIElement.OpacityProperty))
                order.Add("style");
        };
        classes.Changed += (sender, change) =>
        {
            Assert.Same(node.Classes, sender);
            Assert.Equal(1d, node.Opacity);
            Assert.False(node.IsStyleValid);
            Assert.True(classes.SetEquals(["primary", "wide"]));
            order.Add("set");
            changes.Add(change);
        };

        classes.UnionWith(["primary", "wide", "primary"]);

        Assert.Equal(new[] { "set" }, order);
        node.UpdateStyles();
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(new[] { "set", "style" }, order);
        var change = Assert.Single(changes);
        Assert.True(new HashSet<string>(change.AddedItems).SetEquals(["primary", "wide"]));
        Assert.Empty(change.RemovedItems);
        Assert.False(classes.Add("primary"));
        Assert.Single(changes);
        Assert.True(node.IsStyleValid);
        Assert.Same(StringComparer.Ordinal, classes.Comparer);
    }

    [Fact]
    public void ClassSetUsesOrdinalMembershipAndProvidesALiveReadOnlyView()
    {
        var node = new Canvas();
        var view = node.Classes.AsReadOnly();

        Assert.True(node.Classes.Add("primary"));
        Assert.True(node.Classes.Add("Primary"));
        Assert.False(node.Classes.Add("primary"));
        Assert.Equal(2, view.Count);
        Assert.True(view.SetEquals(["primary", "Primary"]));
        Assert.Same(StringComparer.Ordinal, view.Comparer);
    }

    [Theory]
    [InlineData("invalid class")]
    [InlineData("")]
    [InlineData(null)]
    public void ClassSetAcceptsNamesWithoutSelectorValidation(string? className)
    {
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".valid { opacity: 0.4; }")]);
        node.Classes.Add("kept");
        var changes = new List<SetChangedEventArgs<string>>();
        node.Classes.Changed += (_, change) => changes.Add(change);

        node.Classes.UnionWith(["valid", className!]);
        node.UpdateStyles();

        Assert.True(node.Classes.SetEquals(["kept", "valid", className!]));
        Assert.Equal(0.4, node.Opacity);
        Assert.True(new HashSet<string>(Assert.Single(changes).AddedItems).SetEquals(["valid", className!]));
        node.Classes.SymmetricExceptWith(["kept", "valid", className!, className!]);
        node.UpdateStyles();
        Assert.Empty(node.Classes);
        Assert.Equal(1d, node.Opacity);
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public void ClassSetComparisonFailureKeepsThePropertyCommitAndPublishedSetChange()
    {
        var node = new GuardedStyleNode();
        var scene = new Window(node);
        scene.SetStyleSheets([
            new StyleSheet([
                Rule(StyleSelector.For<GuardedStyleNode>(),
                    Setter(GuardedStyleNode.ValueProperty, new GuardedValue(0.5)))
            ])
        ]);
        node.Classes.Add("kept");
        node.UpdateStyles();
        var previousSource = Assert.Single(node.GetStyleValueSources(GuardedStyleNode.ValueProperty));
        var notifications = 0;
        node.Classes.Changed += (_, _) => notifications++;
        GuardedValue.ThrowOnCompare = true;
        try
        {
            node.Classes.UnionWith(["first", "second"]);
            Assert.Throws<InvalidOperationException>(node.UpdateStyles);
        }
        finally
        {
            GuardedValue.ThrowOnCompare = false;
        }

        Assert.True(node.Classes.SetEquals(["kept", "first", "second"]));
        Assert.Equal(1, notifications);
        Assert.Same(scene, node.Window);
        Assert.NotSame(previousSource, Assert.Single(node.GetStyleValueSources(GuardedStyleNode.ValueProperty)));
        node.Classes.UnionWith(["first", "second"]);
        Assert.Equal(1, notifications);
        Assert.False(node.IsStyleSubtreeValid);
        Assert.True(node.Classes.Remove("first"));
        Assert.Equal(2, notifications);
        node.UpdateStyles();
        Assert.True(node.IsStyleValid);
    }

    [Fact]
    public void ClassSetStyleNotificationFailureKeepsCommittedStateAndPublishedSetChange()
    {
        var expected = new InvalidOperationException("style notification failed");
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".primary { opacity: 0.4; }")]);
        var failNotification = true;
        var collectionNotifications = 0;
        node.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, UIElement.OpacityProperty) && failNotification)
                throw expected;
        };
        node.Classes.Changed += (_, _) => collectionNotifications++;

        node.Classes.Add("primary");
        Assert.Same(expected, Assert.Throws<InvalidOperationException>(node.UpdateStyles));

        Assert.True(node.Classes.Contains("primary"));
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(1, collectionNotifications);
        failNotification = false;
        node.Classes.Remove("primary");
        node.UpdateStyles();
        Assert.Equal(1d, node.Opacity);
        Assert.Equal(2, collectionNotifications);
    }

    [Fact]
    public void ClassSetListenerFailureLeavesStylesPendingAndReleasesMutationProtection()
    {
        var expected = new InvalidOperationException("class listener failed");
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".primary { opacity: 0.4; }")]);
        node.UpdateStyles();
        var laterCalls = 0;
        EventHandler<SetChangedEventArgs<string>> failing = (_, _) => throw expected;
        node.Classes.Changed += failing;
        node.Classes.Changed += (_, _) => laterCalls++;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => node.Classes.Add("primary")));

        Assert.True(node.Classes.Contains("primary"));
        Assert.Equal(1d, node.Opacity);
        Assert.False(node.IsStyleValid);
        Assert.Equal(0, laterCalls);
        node.UpdateStyles();
        Assert.Equal(0.4, node.Opacity);
        node.Classes.Changed -= failing;
        node.Classes.Remove("primary");
        node.UpdateStyles();
        Assert.Equal(1d, node.Opacity);
        Assert.Equal(1, laterCalls);
    }

    [Fact]
    public void ClassSetListenerCannotReenterEvenForAnUnchangedRequest()
    {
        var node = new Canvas();
        var notifications = 0;
        Action[] mutations =
        [
            () => node.Classes.Add("primary"),
            () => node.Classes.Add("invalid class"),
            () => node.Classes.Add(null!),
            () => node.Classes.Remove("absent"),
            node.Classes.Clear,
            () => node.Classes.UnionWith(null!),
            () => node.Classes.IntersectWith(["primary"]),
            () => node.Classes.ExceptWith([]),
            () => node.Classes.SymmetricExceptWith([]),
            () => ((ICollection<string>)node.Classes).Add("primary")
        ];
        node.Classes.Changed += (_, _) =>
        {
            notifications++;
            foreach (var mutation in mutations)
                Assert.Throws<InvalidOperationException>(mutation);
        };

        node.Classes.Add("primary");

        Assert.True(node.Classes.SetEquals(["primary"]));
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void StandardCollectionInterfacesUseNormalClassSetSemantics()
    {
        var node = new Canvas();
        ISet<string> set = node.Classes;
        ICollection<string> collection = node.Classes;

        Assert.True(set.Add("invalid class"));
        collection.Add(null!);
        set.UnionWith(["valid", "invalid class"]);

        Assert.True(set.SetEquals(["valid", "invalid class", null!]));
        set.SymmetricExceptWith(["valid", "invalid class"]);
        Assert.Null(Assert.Single(set));
    }

    [Fact]
    public void ClassSetRemovalOperationsAllowInvalidLookupValues()
    {
        var node = new Canvas();
        node.Classes.UnionWith(["kept", "removed"]);
        var notifications = 0;
        node.Classes.Changed += (_, _) => notifications++;

        node.Classes.IntersectWith(["kept", "invalid class", null!]);
        node.Classes.ExceptWith(["invalid class", null!]);
        Assert.False(node.Classes.Remove(null!));

        Assert.Equal("kept", Assert.Single(node.Classes));
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void ClassSetInputPreparationCannotReenterTheSet()
    {
        var node = new Canvas();
        node.Classes.Add("kept");

        IEnumerable<string> Input()
        {
            yield return "next";
            node.Classes.Clear();
        }

        Assert.Throws<InvalidOperationException>(() => node.Classes.UnionWith(Input()));

        Assert.Equal("kept", Assert.Single(node.Classes));
        Assert.True(node.Classes.Add("next"));
    }

    [Fact]
    public void StyleNotificationSubscriptionChangesAffectSubsequentClassEvents()
    {
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".primary { opacity: 0.4; }")]);
        var removedCalls = 0;
        var addedCalls = 0;
        var changedSubscription = false;
        EventHandler<SetChangedEventArgs<string>> removed = (_, _) => removedCalls++;
        EventHandler<SetChangedEventArgs<string>> added = (_, _) => addedCalls++;
        node.Classes.Changed += removed;
        node.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty) || changedSubscription)
                return;
            changedSubscription = true;
            node.Classes.Changed -= removed;
            node.Classes.Changed += added;
        };

        node.Classes.Add("primary");

        Assert.Equal(1, removedCalls);
        Assert.Equal(0, addedCalls);
        node.UpdateStyles();
        node.Classes.Remove("primary");
        Assert.Equal(1, removedCalls);
        Assert.Equal(1, addedCalls);
    }

    [Fact]
    public void StyleIdNotificationClassChangeLeavesNestedStylesPending()
    {
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse("#trigger { opacity: 0.4; } #trigger.extra { opacity: 0.9; }")]);
        var order = new List<(string Kind, double Opacity)>();
        node.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty))
                return;
            order.Add(("style", node.Opacity));
            if (!node.Classes.Contains("extra"))
                node.Classes.Add("extra");
        };
        node.Classes.Changed += (_, _) => order.Add(("set", node.Opacity));

        node.StyleId = "trigger";
        node.UpdateStyles();

        Assert.True(node.Classes.Contains("extra"));
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(new[] { ("style", 0.4), ("set", 0.4) }, order);
        node.UpdateStyles();
        Assert.Equal(0.9, node.Opacity);
        Assert.Equal(new[] { ("style", 0.4), ("set", 0.4), ("style", 0.9) }, order);
    }

    [Fact]
    public void PseudoClassNotificationClassChangePublishesBeforeTheNextStyleUpdate()
    {
        var node = new PseudoClassHost();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(":loading { opacity: 0.4; } :loading.extra { opacity: 0.9; }")]);
        var styleNotifications = 0;
        var collectionNotifications = 0;
        node.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty))
                return;
            styleNotifications++;
            if (!node.Classes.Contains("extra"))
                node.Classes.Add("extra");
            else
                Assert.False(node.Classes.Add("extra"));
        };
        node.Classes.Changed += (_, _) =>
        {
            Assert.Equal(0.4, node.Opacity);
            Assert.Equal(1, styleNotifications);
            collectionNotifications++;
        };

        node.Set(Loading, true);
        node.UpdateStyles();

        Assert.True(node.Classes.SetEquals(["extra"]));
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(1, styleNotifications);
        node.UpdateStyles();
        Assert.Equal(0.9, node.Opacity);
        Assert.Equal(2, styleNotifications);
        Assert.Equal(1, collectionNotifications);
    }

    [Fact]
    public void NestedClassStyleNotificationFailureKeepsCommittedStateAndPublishedSetChange()
    {
        var expected = new InvalidOperationException("nested style notification failed");
        var node = new Canvas();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse("#trigger { opacity: 0.4; } #trigger.extra { opacity: 0.9; }")]);
        var reactToNotification = true;
        var collectionNotifications = 0;
        node.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty) || !reactToNotification)
                return;
            if (!node.Classes.Contains("extra"))
                node.Classes.Add("extra");
            else
                throw expected;
        };
        node.Classes.Changed += (_, _) => collectionNotifications++;

        node.StyleId = "trigger";
        node.UpdateStyles();
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(1, collectionNotifications);
        Assert.Same(expected, Assert.Throws<InvalidOperationException>(node.UpdateStyles));

        Assert.True(node.Classes.SetEquals(["extra"]));
        Assert.Equal(0.9, node.Opacity);
        Assert.Equal(1, collectionNotifications);
        reactToNotification = false;
        node.Classes.Remove("extra");
        node.UpdateStyles();
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(2, collectionNotifications);
    }

    [Fact]
    public void StandaloneLayoutDoesNotUpdateStyles()
    {
        var button = new Button();
        var window = new Window(button);
        window.SetBaseStyleSheets([StyleSheet.Parse("Button { width: 40px; background: #010203; }")]);

        button.Measure(Size.Infinite);
        button.Arrange(new Rect(0, 0, button.DesiredSize));

        Assert.Equal(Size.Zero, button.DesiredSize);
        Assert.Null(button.Background);
        Assert.Empty(button.GetStyleValueSources(Region.BackgroundProperty));

        button.GetStyleRoot().UpdateStyles();
        Assert.False(button.IsMeasureValid);
        button.Measure(Size.Infinite);
        Assert.Equal(40, button.DesiredSize.Width);
        Assert.Equal(new SolidColorBrush(1, 2, 3), button.Background);
    }

    [Fact]
    public void SourceReportsWinningDeclarationAndLocalMask()
    {
        var button = new Button();
        ApplyTheme(
            button,
            Rule(
                StyleSelector.For<Button>([StyleSelectorCondition.Class("primary")]),
                Setter(Region.BackgroundProperty, Brush(1, 2, 3))));
        button.Classes.Add("primary");
        button.Background = new SolidColorBrush(9, 9, 9);
        button.GetStyleRoot().UpdateStyles();

        var source = Assert.Single(button.GetStyleValueSources(Region.BackgroundProperty));

        Assert.True(source.IsMaskedByLocalValue);
        Assert.Equal("Button.primary", source.SelectorText);
        Assert.Equal(StyleOrigin.Author, source.Origin);
        Assert.Equal(0, source.SheetIndex);
    }

    [Fact]
    public void SourceReportsWinningBranchFromSelectorList()
    {
        var button = new Button();
        var scene = new Window(button);
        scene.SetStyleSheets([StyleSheet.Parse(".plain, #target { opacity: 0.4; }")]);
        button.Classes.Add("plain");
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(".plain", Assert.Single(button.GetStyleValueSources(UIElement.OpacityProperty)).SelectorText);
        button.StyleId = "target";
        button.Opacity = 0.9;
        button.GetStyleRoot().UpdateStyles();
        var source = Assert.Single(button.GetStyleValueSources(UIElement.OpacityProperty));
        Assert.Equal("#target", source.SelectorText);
        Assert.True(source.IsMaskedByLocalValue);
        button.StyleId = null;
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(".plain", Assert.Single(button.GetStyleValueSources(UIElement.OpacityProperty)).SelectorText);
        button.ClearValue(UIElement.OpacityProperty);
        Assert.Equal(0.4, button.Opacity);
        button.Classes.Remove("plain");
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(1d, button.Opacity);
    }

    [Fact]
    public void SourceQueryReturnsEmptyWithoutDeclarationAndRejectsWrongTarget()
    {
        var node = new Canvas();

        Assert.Empty(node.GetStyleValueSources(UIElement.WidthProperty));
        Assert.Throws<ArgumentException>(() =>
            node.GetStyleValueSources(Text.ContentProperty));
    }

    [Fact]
    public void StyleSelectorInputsRemainCommittedWhenApplicationFails()
    {
        var node = new GuardedStyleNode { StyleId = "old" };
        var sheet = new StyleSheet([
            Rule(
                StyleSelector.For<GuardedStyleNode>(),
                Setter(GuardedStyleNode.ValueProperty, new GuardedValue(0.5)))
        ]);
        var scene = new Window(node);
        scene.SetStyleSheets([sheet]);
        node.UpdateStyles();
        GuardedValue.ThrowOnCompare = true;
        try
        {
            node.StyleId = "new";
            node.Classes.Add("primary");
            Assert.Throws<InvalidOperationException>(node.GetStyleRoot().UpdateStyles);
        }
        finally
        {
            GuardedValue.ThrowOnCompare = false;
        }

        Assert.Equal("new", node.StyleId);
        Assert.Equal("primary", Assert.Single(node.Classes));
        Assert.Same(scene, node.Window);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectorChangesDuringNodeNotificationRemainPending(bool changeId)
    {
        var node = new GuardedStyleNode { StyleId = "original" };
        var scene = new Window(node);
        scene.SetStyleSheets([
            new StyleSheet([
                Rule(
                    StyleSelector.For<GuardedStyleNode>(),
                    Setter(GuardedStyleNode.ValueProperty, new GuardedValue(0.5)))
            ])
        ]);
        using var subscription = node.Subscribe(GuardedStyleNode.ValueProperty, (_, _) =>
        {
            if (changeId)
                node.StyleId = "nested";
            else
                node.Classes.Add("nested");
        });
        node.Classes.Add("outer");
        node.GetStyleRoot().UpdateStyles();

        Assert.Equal(changeId ? "nested" : "original", node.StyleId);
        Assert.Equal(!changeId, node.Classes.Contains("nested"));
        Assert.False(node.IsStyleSubtreeValid);
        node.GetStyleRoot().UpdateStyles();
        Assert.True(node.IsStyleSubtreeValid);
    }

    [Fact]
    public void StyleComparisonUsesThePropertyValueEqualityContract()
    {
        var node = new EquatableNode();
        var firstSheet = new StyleSheet([
            Rule(
                StyleSelector.For<EquatableNode>(),
                Setter(EquatableNode.ValueProperty, new EquatableValue(1)))
        ]);
        var secondSheet = new StyleSheet([
            Rule(
                StyleSelector.For<EquatableNode>(),
                Setter(EquatableNode.ValueProperty, new EquatableValue(1)))
        ]);
        var scene = new Window(node);
        scene.SetStyleSheets([firstSheet]);
        node.UpdateStyles();
        var notifications = 0;
        node.PropertyChanged += (_, e) =>
            notifications += ReferenceEquals(e.Property, EquatableNode.ValueProperty) ? 1 : 0;

        scene.SetStyleSheets([secondSheet]);
        node.UpdateStyles();

        Assert.Equal(0, notifications);
    }

    [Fact]
    public void PseudoClassHandlerExceptionStillInvalidatesStyle()
    {
        var button = new Button();
        ApplyTheme(button, Rule(
            StyleSelector.For<Button>([StyleSelectorCondition.Pseudo(PseudoClass.Hover)]),
            Setter(Region.BackgroundProperty, Brush(9))));
        button.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, UIElement.IsHoveredProperty))
                throw new InvalidOperationException("hover-handler-fail");
        };

        Assert.Throws<InvalidOperationException>(() => button.SetHovered(true));

        Assert.True(button.HasPseudoClass(PseudoClass.Hover));
        Assert.NotEqual(Brush(9), button.Background);
        button.GetStyleRoot().UpdateStyles();
        Assert.Equal(Brush(9), button.Background);
    }

    [Fact]
    public void PseudoClassValidationFailureKeepsOldStylesUntilExplicitRetry()
    {
        var node = new GuardedStyleNode();
        var reject = false;
        var property = Property.Register<GuardedStyleNode, int>(Guid.NewGuid().ToString(),
            validate: _ => !reject);
        ApplyTheme(
            node,
            Rule(
                StyleSelector.For<GuardedStyleNode>(),
                Setter(UIElement.OpacityProperty, 0.25)),
            Rule(
                StyleSelector.For<GuardedStyleNode>(),
                Setter(property, 1)),
            Rule(
                StyleSelector.For<GuardedStyleNode>([StyleSelectorCondition.Pseudo(PseudoClass.Hover)]),
                Setter(UIElement.OpacityProperty, 0.75)));

        Assert.Equal(0.25, node.Opacity);
        var hoverEvents = 0;
        var hoverSubscriptions = 0;
        node.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, UIElement.IsHoveredProperty))
                hoverEvents++;
        };
        using var subscription = node.Subscribe(UIElement.IsHoveredProperty, (_, _) => hoverSubscriptions++);
        reject = true;
        node.SetHovered(true);
        Assert.Throws<ArgumentException>(node.GetStyleRoot().UpdateStyles);
        reject = false;

        Assert.True(node.HasPseudoClass(PseudoClass.Hover));
        Assert.Equal(0.25, node.Opacity);
        Assert.Equal(1, hoverEvents);
        Assert.Equal(1, hoverSubscriptions);

        node.SetHovered(true);
        Assert.Equal(0.25, node.Opacity);
        node.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.75, node.Opacity);

        node.SetHovered(false);
        node.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.25, node.Opacity);
        node.SetHovered(true);
        node.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.75, node.Opacity);
    }

    [Fact]
    public void CustomControlCanActivateNamedPseudoClass()
    {
        var control = new CustomStateControl();
        ApplyTheme(
            control,
            Rule(
                StyleSelector.For<CustomStateControl>([StyleSelectorCondition.Pseudo(Loading)]),
                Setter(Region.BackgroundProperty, Brush(6))));

        control.SetLoading(true);
        control.GetStyleRoot().UpdateStyles();

        Assert.True(control.HasPseudoClass(Loading));
        Assert.Equal(Brush(6), control.Background);

        control.SetLoading(false);
        control.GetStyleRoot().UpdateStyles();

        Assert.False(control.HasPseudoClass(Loading));
        Assert.NotEqual(Brush(6), control.Background);
    }

    [Fact]
    public void NamedPseudoClassChangeTriggersStyleRefresh()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Loading)]),
                Setter(UIElement.OpacityProperty, 0.4)));

        Assert.Equal(1d, host.Opacity);

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.4, host.Opacity);

        host.Set(Loading, false);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1d, host.Opacity);
    }

    [Fact]
    public void NamedPseudoClassCombinationRequiresAllNamesAndSupportsWithdrawal()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([
                    StyleSelectorCondition.Pseudo(PseudoClass.Hover), StyleSelectorCondition.Pseudo(Loading)
                ]),
                Setter(UIElement.OpacityProperty, 0.4)));

        host.Set(PseudoClass.Hover, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1d, host.Opacity);

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.4, host.Opacity);

        host.Set(PseudoClass.Hover, false);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1d, host.Opacity);
    }

    [Fact]
    public void PseudoClassStyleNotificationFailureKeepsCommittedSnapshot()
    {
        var host = new PseudoClassHost();
        ApplyTheme(host, Rule(
            StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Loading)]),
            Setter(UIElement.OpacityProperty, 0.4)));
        var expected = new InvalidOperationException("style notification failed");
        var notifications = 0;
        host.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty))
                return;
            notifications++;
            throw expected;
        };

        host.Set(Loading, true);
        Assert.Same(expected, Assert.Throws<InvalidOperationException>(host.GetStyleRoot().UpdateStyles));
        Assert.True(host.HasActivePseudoClass(Loading));
        Assert.Equal(0.4, host.Opacity);
        Assert.Single(host.GetStyleValueSources(UIElement.OpacityProperty));

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void NamedPseudoClassIsCaseInsensitiveAndDeduplicated()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Loading)]),
                Setter(UIElement.OpacityProperty, 0.4)));

        var refreshes = 0;
        host.PropertyChanged += (_, e) =>
            refreshes += ReferenceEquals(e.Property, UIElement.OpacityProperty) ? 1 : 0;

        host.Set(PseudoClass.Get("LOADING"), true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.4, host.Opacity);

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, refreshes);
    }

    [Fact]
    public void SameNamedPseudoClassValueIsANoOp()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Loading)]),
                Setter(UIElement.OpacityProperty, 0.4)));

        var refreshes = 0;
        host.PropertyChanged += (_, e) =>
            refreshes += ReferenceEquals(e.Property, UIElement.OpacityProperty) ? 1 : 0;

        host.Set(Loading, false);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0, refreshes);

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, refreshes);

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1, refreshes);
    }

    [Fact]
    public void PseudoClassStyleNotificationDefersNestedStateChangesUntilNextApplication()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Loading)]),
                Setter(UIElement.OpacityProperty, 0.4)),
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Phantom)]),
                Setter(UIElement.OpacityProperty, 0.7)));
        var notifications = 0;
        host.PropertyChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Property, UIElement.OpacityProperty))
                return;
            notifications++;
            if (host.Opacity != 0.4)
                return;

            host.Set(Phantom, true);
            host.Set(Loading, false);
            host.Set(Phantom, true);
        };

        host.Set(Loading, true);
        host.GetStyleRoot().UpdateStyles();

        Assert.False(host.HasActivePseudoClass(Loading));
        Assert.True(host.HasActivePseudoClass(Phantom));
        Assert.Equal(0.4, host.Opacity);
        Assert.Equal(1, notifications);
        Assert.False(host.IsStyleValid);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.7, host.Opacity);
        Assert.Equal(2, notifications);
        host.Set(Phantom, false);
        Assert.False(host.HasActivePseudoClass(Phantom));
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(1d, host.Opacity);
        Assert.Equal(3, notifications);
    }

    [Fact]
    public void UnknownNamedPseudoClassIsLegalAndMatchesOnlyWhenActive()
    {
        var host = new PseudoClassHost();
        ApplyTheme(
            host,
            Rule(
                StyleSelector.For<PseudoClassHost>([StyleSelectorCondition.Pseudo(Phantom)]),
                Setter(UIElement.OpacityProperty, 0.4)));

        Assert.Equal(1d, host.Opacity);

        host.Set(Phantom, true);
        host.GetStyleRoot().UpdateStyles();
        Assert.Equal(0.4, host.Opacity);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void OpenSceneStyleIdRejectsWrongThreadButAllowsNoOps()
    {
        var button = new Button { StyleId = "save" };
        var scene = new Window(button);
        scene.Show();
        Exception? styleIdError = null;
        Exception? noOpError = null;
        var thread = new Thread(() =>
        {
            styleIdError = Record.Exception(() => button.StyleId = "other");
            noOpError = Record.Exception(() => button.StyleId = "save");
        });

        thread.Start();
        thread.Join();

        Assert.IsType<InvalidOperationException>(styleIdError);
        Assert.Null(noOpError);
        Assert.Equal("save", button.StyleId);
        scene.Close();
    }

    [Theory]
    [InlineData(0, new[] { "kept", "next" })]
    [InlineData(1, new string[] { })]
    [InlineData(2, new string[] { })]
    [InlineData(3, new[] { "kept", "next" })]
    [InlineData(4, new string[] { })]
    [InlineData(5, new string[] { })]
    [InlineData(6, new[] { "kept", "next" })]
    [UIThreadTest]
    public void ClassSetMutationsInvalidateStylesBeforeListenersRun(
        int operation, string[] expected)
    {
        var node = new Canvas();
        node.Classes.Add("kept");
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".next { opacity: 0.4; }")]);
        scene.Show();
        node.UpdateStyles();
        Assert.True(node.IsStyleValid);
        IObservableSet<string> classes = node.Classes;
        Action[] mutations =
        [
            () => classes.Add("next"),
            () => classes.Remove("kept"),
            classes.Clear,
            () => classes.UnionWith(["next"]),
            () => classes.IntersectWith([]),
            () => classes.ExceptWith(["kept"]),
            () => classes.SymmetricExceptWith(["next"])
        ];
        var notifications = 0;
        classes.Changed += (_, _) =>
        {
            notifications++;
            Assert.False(node.IsStyleValid);
            Assert.False(node.IsStyleSubtreeValid);
        };

        mutations[operation]();

        Assert.True(classes.SetEquals(expected));
        Assert.Equal(1d, node.Opacity);
        Assert.Equal(1, notifications);
        node.UpdateStyles();
        Assert.Equal(classes.Contains("next") ? 0.4 : 1d, node.Opacity);
        Assert.True(node.IsStyleValid);
        Assert.True(node.IsStyleSubtreeValid);
        scene.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void OpenScenePseudoClassInputsRejectWrongThreadButAllowNoOps()
    {
        var host = new PseudoClassHost();
        var scene = new Window(host);
        scene.Show();
        Exception? wrongThreadError = null;
        Exception? noOpError = null;
        var thread = new Thread(() =>
        {
            wrongThreadError = Record.Exception(() => host.Set(Loading, true));
            noOpError = Record.Exception(() => host.Set(Loading, false));
        });

        thread.Start();
        thread.Join();

        Assert.IsType<InvalidOperationException>(wrongThreadError);
        Assert.Null(noOpError);
        Assert.False(host.HasActivePseudoClass(Loading));
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void PseudoClassInputsCanChangeDuringLayoutButNotDrawing()
    {
        var node = new StyleMutationNode();
        var scene = new Window(node);
        Exception? layoutError = null;
        Exception? drawingError = null;
        node.MeasureAction = () => layoutError = Record.Exception(() => node.Set(Loading, true));
        node.DrawAction = () => drawingError = Record.Exception(() => node.Set(Loading, false));
        scene.Show();

        scene.PrepareFrame(new Size(20, 20));
        _ = scene.CreateDrawCommandList();

        Assert.Null(layoutError);
        Assert.IsType<InvalidOperationException>(drawingError);
        Assert.True(node.HasActivePseudoClass(Loading));
        scene.Close();
    }

    [Fact]
    public void PseudoClassInputsInvalidateStylesDuringApplicationNotification()
    {
        var host = new PseudoClassHost();
        var scene = new Window(host);
        scene.SetStyleSheets([
            new StyleSheet([
                Rule(StyleSelector.For<PseudoClassHost>(), Setter(UIElement.OpacityProperty, 0.3))
            ])
        ]);
        host.UpdateStyles();
        Exception? error = null;
        host.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, UIElement.OpacityProperty))
                error = Record.Exception(() => host.Set(Loading, true));
        };

        scene.SetStyleSheets([
            new StyleSheet([
                Rule(StyleSelector.For<PseudoClassHost>(), Setter(UIElement.OpacityProperty, 0.8))
            ])
        ]);
        host.UpdateStyles();

        Assert.Null(error);
        Assert.True(host.HasActivePseudoClass(Loading));
    }

    [Fact]
    [UIThreadTest]
    public void ClassChangesDuringDrawingApplyStylesOnTheNextFrame()
    {
        var node = new StyleMutationNode();
        var scene = new Window(node);
        scene.SetStyleSheets([StyleSheet.Parse(".layout { opacity: 0.4; } .drawing { opacity: 0.7; }")]);
        var collectionNotifications = 0;
        node.Classes.Changed += (_, _) => collectionNotifications++;
        Exception? layoutStyleIdError = null;
        Exception? layoutClassError = null;
        Exception? drawingStyleIdError = null;
        Exception? drawingClassError = null;
        node.MeasureAction = () =>
        {
            layoutStyleIdError = Record.Exception(() => node.StyleId = "layout");
            layoutClassError = Record.Exception(() => node.Classes.Add("layout"));
        };
        node.DrawAction = () =>
        {
            drawingStyleIdError = Record.Exception(() => node.StyleId = "drawing");
            drawingClassError = Record.Exception(() => node.Classes.Add("drawing"));
        };
        scene.Show();

        scene.PrepareFrame(new Size(20, 20));
        _ = scene.CreateDrawCommandList();

        Assert.Null(layoutStyleIdError);
        Assert.Null(layoutClassError);
        Assert.IsType<InvalidOperationException>(drawingStyleIdError);
        Assert.Null(drawingClassError);
        Assert.Equal("layout", node.StyleId);
        Assert.True(node.Classes.SetEquals(["layout", "drawing"]));
        Assert.Equal(0.4, node.Opacity);
        Assert.Equal(2, collectionNotifications);
        Assert.False(node.IsStyleValid);
        Assert.False(node.IsStyleSubtreeValid);

        scene.PrepareFrame(new Size(20, 20));

        Assert.Equal(0.7, node.Opacity);
        Assert.True(node.IsStyleValid);
        Assert.True(node.IsStyleSubtreeValid);
        Assert.Equal(2, collectionNotifications);
        scene.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void StyleChangesApplyAfterAllChildrenCompleteTheCurrentLayoutPass(bool duringArrange)
    {
        var root = new StackPanel();
        var first = new StyleMutationNode { Height = 10 };
        var second = new StyleMutationNode { StyleId = "target", Height = 10 };
        root.Children.Add(first);
        root.Children.Add(second);
        var scene = new Window(root);
        scene.SetStyleSheets([StyleSheet.Parse("#target { width: 10; } .wide #target { width: 20; }")]);
        var measuredWidths = new List<double>();
        var arrangedWidths = new List<double>();
        second.MeasureAction = () => measuredWidths.Add(second.Width);
        second.ArrangeAction = () => arrangedWidths.Add(second.Width);
        if (duringArrange)
            first.ArrangeAction = () => root.Classes.Add("wide");
        else
            first.MeasureAction = () => root.Classes.Add("wide");
        scene.Show();
        try
        {
            scene.PrepareFrame(new Size(100, 100));

            Assert.Equal(new[] { 10d, 20d }, measuredWidths);
            Assert.Equal(duringArrange ? new[] { 10d, 20d } : new[] { 20d }, arrangedWidths);
            Assert.Equal(20, second.Bounds.Width);
            Assert.True(root.IsMeasureValid);
            Assert.True(root.IsArrangeValid);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    public void StyleClassesImplementReadOnlySetRelations()
    {
        var button = new Button();
        button.Classes.Add("primary");
        button.Classes.Add("wide");
        IReadOnlySet<string> classes = button.Classes;

        Assert.True(classes.IsSubsetOf(["primary", "wide", "extra"]));
        Assert.True(classes.IsProperSupersetOf(["primary"]));
        Assert.True(classes.Overlaps(["other", "wide"]));
        Assert.True(classes.SetEquals(["wide", "primary"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void LayoutAndStyleApplicationDoNotBlockUnrelatedScenes(bool duringLayout)
    {
        var node = new StyleMutationNode();
        var scene = new Window(node);
        var other = new Window(new Panel());
        var visited = false;
        Action updateOther = () =>
        {
            visited = true;
            Assert.True(scene.IsUpdatingLayout);
            Assert.Equal(!duringLayout, node.IsUpdatingStyles);
            Assert.False(other.IsUpdatingLayout);
            Assert.False(other.Content!.IsUpdatingStyles);
            other.Content = new Panel();
            other.Scale = 2;
            other.SetStyleSheets([StyleSheet.Parse("Panel { opacity: 0.6; }")]);
            other.Content!.UpdateStyles();
            Assert.Equal(0.6, other.Content.Opacity);
            Assert.True(scene.IsUpdatingLayout);
            Assert.Equal(!duringLayout, node.IsUpdatingStyles);
            if (!duringLayout)
            {
                Assert.Throws<InvalidOperationException>(node.UpdateStyles);
                Assert.Throws<InvalidOperationException>(() => node.Measure(new Size(100, 100)));
            }
        };
        if (duringLayout)
            node.MeasureAction = updateOther;
        else
            node.PropertyChanged += (_, args) =>
            {
                if (args.Property == UIElement.OpacityProperty)
                    updateOther();
            };
        scene.SetStyleSheets([StyleSheet.Parse("* { opacity: 0.4; }")]);
        scene.Show();
        try
        {
            scene.PrepareFrame(new Size(100, 100));

            Assert.True(visited);
            Assert.False(scene.IsUpdatingLayout);
            Assert.False(node.IsUpdatingStyles);
        }
        finally
        {
            scene.Close();
        }
    }

    private static void ApplyTheme(UIElement node, params StyleRule[] rules)
    {
        var scene = new Window(node);
        scene.SetStyleSheets([new StyleSheet(rules)]);
        node.UpdateStyles();
    }

    private static StyleRule Rule(StyleSelector selector, params StyleSetter[] setters) =>
        new(selector, setters);

    private static StyleSetter Setter<T>(Property<T> property, T value) =>
        StyleSetter.Create(property, value);

    private static Brush Brush(byte value) => new SolidColorBrush(value, value, value);

    private static Brush Brush(byte r, byte g, byte b) => new SolidColorBrush(r, g, b);

    private sealed class EquatableNode : UIElement
    {
        internal static readonly Property<EquatableValue> ValueProperty =
            Property.Register<EquatableNode, EquatableValue>(
                "Value",
                new EquatableValue(0), comparer: EqualityComparer<EquatableValue>.Default);
    }

    private sealed class EquatableValue(int value) : IEquatable<EquatableValue>
    {
        public bool Equals(EquatableValue? other) => other is not null && value == other.Value;

        private int Value => value;
    }

    private class PseudoClassHost : UIElement
    {
        internal void Set(PseudoClass pseudoClass, bool active) => SetPseudoClass(pseudoClass, active);

        internal bool HasActivePseudoClass(PseudoClass pseudoClass) => HasPseudoClass(pseudoClass);
    }

    private sealed class GuardedValue(double number) : IEquatable<GuardedValue>
    {
        internal static bool ThrowOnCompare;

        internal double Number => number;

        public bool Equals(GuardedValue? other)
        {
            if (ThrowOnCompare)
                throw new InvalidOperationException("guarded value comparison failed");
            return other is not null && number.Equals(other.Number);
        }

        public override bool Equals(object? obj) => obj is GuardedValue other && Equals(other);

        public override int GetHashCode() => number.GetHashCode();
    }

    private sealed class GuardedStyleNode : UIElement
    {
        internal static readonly Property<GuardedValue> ValueProperty =
            Property.Register<GuardedStyleNode, GuardedValue>("Value", new GuardedValue(0),
                comparer: EqualityComparer<GuardedValue>.Default);
    }

    private sealed class CustomStateControl : Control
    {
        internal void SetLoading(bool value) => SetPseudoClass(Loading, value);
    }

    private sealed class StyleMutationNode : PseudoClassHost
    {
        internal Action? MeasureAction { get; set; }
        internal Action? ArrangeAction { get; set; }
        internal Action? DrawAction { get; set; }

        protected override Size MeasureCore(Size availableSize)
        {
            MeasureAction?.Invoke();
            return Size.Zero;
        }

        protected override void DrawCore(DrawingContext context) => DrawAction?.Invoke();

        protected override void ArrangeCore(Size finalSize) => ArrangeAction?.Invoke();
    }
}