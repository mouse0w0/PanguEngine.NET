using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class TextTests
{
    [Fact]
    [UIThreadTest(loadFont: true)]
    public void InheritedShadowsFollowTheDrawingElementsColorWithoutReflow()
    {
        var text = new Text { Content = "Sample", Color = Color.Red };
        var root = new Panel { Children = { text } };
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var layout = GetCommand(scene).Layout;

        root.TextShadow = [new TextShadow(1, 2)];
        var inherited = GetCommand(scene);
        Assert.Equal(Color.Red, inherited.ShadowColor);
        Assert.Equal(new TextShadow(1, 2), Assert.Single(inherited.Shadows));
        text.TextShadow = [];
        Assert.Empty(GetCommand(scene).Shadows);
        text.Color = Color.Blue;
        text.ClearValue(UIElement.TextShadowProperty);
        var restored = GetCommand(scene);
        Assert.Same(layout, restored.Layout);
        Assert.Equal(Color.Blue, restored.ShadowColor);
        Assert.Single(restored.Shadows);
        scene.Close();
    }

    [Fact]
    public void InheritedTypographyReflowsWhileInheritedColorReusesLayout()
    {
        using var context = new TextTestContext();
        var alias = context.RegisterAlias();
        var root = new Panel();
        var text = new Text { Content = "Hello" };
        root.Children.Add(text);
        var scene = new Window(root) { UseLayoutRounding = false };
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var initial = GetCommand(scene);

        root.FontFamily = alias.FamilyName;
        root.LineHeight = 1.5;

        Assert.False(text.IsMeasureValid);
        scene.PrepareFrame(new Size(400, 200));
        var reflow = GetCommand(scene);
        Assert.NotSame(initial.Layout, reflow.Layout);
        Assert.Same(context.FontManager.Match(alias), reflow.Layout.Lines[0].GlyphRuns[0].FontFace);
        Assert.True(reflow.Layout.Height > initial.Layout.Height);

        root.Color = Color.FromSrgbBytes(10, 20, 30);
        var recolored = GetCommand(scene);

        Assert.Same(reflow.Layout, recolored.Layout);
        Assert.Equal(root.Color, recolored.Color);
        scene.Close();
    }

    [Fact]
    public void NewMeasurementRequiresInitializedToolkitServices()
    {
        var text = new Text { Content = "Hello" };

        Assert.Throws<InvalidOperationException>(() => text.Measure(Size.Infinite));
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void DetachedAndSceneOwnedTextUseSharedToolkitServices()
    {
        var detached = new Text { Content = "Detached" };
        var sceneOwned = new Text { Content = "Screen owned" };
        _ = new Window(sceneOwned);

        detached.Measure(Size.Infinite);
        sceneOwned.Measure(Size.Infinite);

        Assert.True(detached.DesiredSize.Width > 0);
        Assert.True(sceneOwned.DesiredSize.Width > 0);
    }

    [Fact]
    public void DefaultsUseCurrentDefaultFaceAndMeasureDrawShareLayout()
    {
        using var context = new TextTestContext();
        var text = new Text { Content = "Hello" };
        var scene = new Window(text) { UseLayoutRounding = false };
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var first = GetCommand(scene);
        var second = GetCommand(scene);

        Assert.Same(first.Layout, second.Layout);
        Assert.Same(context.DefaultFace, first.Layout.Lines[0].GlyphRuns[0].FontFace);
        Assert.Equal(text.DesiredSize.Width, first.Layout.Width);
        Assert.Equal(text.DesiredSize.Height, first.Layout.Height);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void EmptyContentMeasuresEmptyAndProducesNoCommand()
    {
        var text = new Text();
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));

        Assert.Equal(Size.Zero, text.DesiredSize);
        Assert.Empty(scene.CreateDrawCommandList());
        scene.Close();
    }

    [Fact]
    public void WrapUsesAvailableWidthAndMissingFamilyUsesDefaultFace()
    {
        using var context = new TextTestContext();
        var text = new Text
        {
            Content = "A long line that must wrap",
            FontFamily = "Missing Family",
            Wrapping = TextWrapping.Wrap
        };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(60, 200));
        var command = GetCommand(scene);

        Assert.True(command.Layout.Lines.Count > 1);
        Assert.True(command.Layout.Width <= 60);
        Assert.All(command.Layout.Lines.SelectMany(line => line.GlyphRuns),
            run => Assert.Same(context.DefaultFace, run.FontFace));
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ColorChangeKeepsLayoutInstance()
    {
        var text = new Text { Content = "Hello" };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var before = GetCommand(scene);

        text.Color = Color.FromSrgbBytes(10, 20, 30);
        var after = GetCommand(scene);

        Assert.Same(before.Layout, after.Layout);
        Assert.Equal(Color.FromSrgbBytes(10, 20, 30), after.Color);
        Assert.True(text.IsMeasureValid);
        scene.Close();
    }

    [Fact]
    public void LayoutInputsAndAvailableWidthReplaceCachedLayout()
    {
        using var context = new TextTestContext();
        var text = new Text { Content = "Hello world" };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var previous = GetCommand(scene).Layout;

        ReplaceAfter(() => text.Content = "Changed");
        var alias = context.RegisterAlias();
        ReplaceAfter(() => text.FontFamily = alias.FamilyName);
        ReplaceAfter(() => text.FontWeight = FontWeight.Bold);
        ReplaceAfter(() => text.FontStyle = FontStyle.Italic);
        ReplaceAfter(() => text.FontSize = 20);
        ReplaceAfter(() => text.LineHeight = 1.5);
        ReplaceAfter(() => text.Wrapping = TextWrapping.Wrap);
        ReplaceAfter(() => text.Alignment = TextAlignment.Center);

        scene.PrepareFrame(new Size(300, 200));
        var widthChanged = GetCommand(scene).Layout;
        Assert.NotSame(previous, widthChanged);
        previous = widthChanged;

        scene.Close();

        void ReplaceAfter(Action change)
        {
            change();
            scene.PrepareFrame(new Size(400, 200));
            var current = GetCommand(scene).Layout;
            Assert.NotSame(previous, current);
            previous = current;
        }
    }

    [Fact]
    public void RegisteredRequestedFontKeepsCachedLayoutUntilLayoutInputChanges()
    {
        using var context = new TextTestContext();
        var requestedFont = new Font("Testxx Han Sans CN");
        var text = new Text
        {
            Content = "Hello",
            FontFamily = requestedFont.FamilyName,
            FontWeight = requestedFont.Weight,
            FontStyle = requestedFont.Style
        };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var initial = GetCommand(scene).Layout;
        Assert.Same(context.DefaultFace, initial.Lines[0].GlyphRuns[0].FontFace);

        var registered = context.RegisterAlias();
        scene.PrepareFrame(new Size(400, 200));

        Assert.Same(initial, GetCommand(scene).Layout);

        text.Content = "Changed";
        scene.PrepareFrame(new Size(400, 200));
        var refreshed = GetCommand(scene).Layout;
        Assert.NotSame(initial, refreshed);
        Assert.Same(
            context.FontManager.Match(registered),
            refreshed.Lines[0].GlyphRuns[0].FontFace);
        scene.Close();
    }

    [Fact]
    public void DefaultFontChangeKeepsCachedLayoutUntilLayoutInputChanges()
    {
        using var context = new TextTestContext();
        var text = new Text { Content = "Hello" };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var initial = GetCommand(scene).Layout;
        var replacement = context.RegisterAlias();

        context.FontManager.DefaultFont = replacement;
        scene.PrepareFrame(new Size(400, 200));

        Assert.Same(initial, GetCommand(scene).Layout);

        text.Content = "Changed";
        scene.PrepareFrame(new Size(400, 200));
        var refreshed = GetCommand(scene).Layout;
        Assert.NotSame(initial, refreshed);
        Assert.Same(
            context.FontManager.Match(replacement),
            refreshed.Lines[0].GlyphRuns[0].FontFace);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ScaleAndLayoutRoundingReflowReplaceLogicalLayout()
    {
        var text = new Text { Content = "Hello" };
        var scene = new Window(text);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var initial = GetCommand(scene).Layout;

        scene.Scale = 2;
        scene.PrepareFrame(new Size(800, 400));
        var scaled = GetCommand(scene).Layout;
        Assert.NotSame(initial, scaled);

        scene.UseLayoutRounding = false;
        scene.PrepareFrame(new Size(800, 400));
        Assert.NotSame(scaled, GetCommand(scene).Layout);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void InheritedFontSizeInvalidatesMeasurementAndReplacesTextLayout()
    {
        var root = new Panel { FontSize = 18 };
        var text = new Text { Content = "Inherited size" };
        root.Children.Add(text);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(400, 200));
        var before = GetCommand(scene);
        Assert.Equal(18d, before.FontSize);

        root.FontSize = 28;

        Assert.False(text.IsMeasureValid);
        scene.PrepareFrame(new Size(400, 200));
        var after = GetCommand(scene);
        Assert.Equal(28d, after.FontSize);
        Assert.NotSame(before.Layout, after.Layout);
        Assert.True(after.Layout.Height > before.Layout.Height);
        scene.Close();
    }

    private static DrawTextCommand GetCommand(Window scene) =>
        Assert.Single(scene.CreateDrawCommandList().OfType<DrawTextCommand>());
}
