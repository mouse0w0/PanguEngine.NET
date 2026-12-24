using System.Globalization;
using System.Numerics;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class NumericUpDownTests
{
    [Fact]
    public void DefaultsAndDirectWritesShareTheRangeContract()
    {
        var node = new NumericUpDown<int>();
        Assert.Equal(0, node.Value);
        Assert.Equal(0, node.Minimum);
        Assert.Equal(100, node.Maximum);
        Assert.Equal(1, node.Increment);
        Assert.True(NumericUpDown<int>.ValueProperty.IsDirect);
        Assert.True(NumericUpDown<int>.MinimumProperty.IsDirect);
        Assert.True(NumericUpDown<int>.MaximumProperty.IsDirect);
        node.SetValue(NumericUpDown<int>.ValueProperty, 150);
        Assert.Equal(100, node.Value);
        node.Value = -10;
        Assert.Equal(0, node.Value);
    }

    [Fact]
    public void LatestBoundaryWinsAndNotificationsObserveAnOrderedRange()
    {
        var node = new NumericUpDown<int> { Value = 10 };
        node.PropertyChanged += (_, _) =>
        {
            Assert.True(node.Minimum <= node.Maximum);
            Assert.InRange(node.Value, node.Minimum, node.Maximum);
        };
        node.Minimum = 120;
        Assert.Equal(120, node.Maximum);
        Assert.Equal(120, node.Value);
        node.Maximum = -20;
        Assert.Equal(-20, node.Minimum);
        Assert.Equal(-20, node.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoundaryNotificationReentrancyPublishesEachCommittedValueChangeOnce(bool changeMinimum)
    {
        var node = new NumericUpDown<int> { Value = 10 };
        var changes = new List<(int OldValue, int NewValue)>();
        using var valueSubscription = node.Subscribe(NumericUpDown<int>.ValueProperty,
            (_, change) => changes.Add((change.OldValue, change.NewValue)));
        var dependentProperty = changeMinimum
            ? NumericUpDown<int>.MaximumProperty
            : NumericUpDown<int>.MinimumProperty;
        using var boundarySubscription = node.Subscribe(dependentProperty, (_, change) =>
        {
            if (change.NewValue != (changeMinimum ? 120 : -20))
                return;
            if (changeMinimum)
                node.Maximum = 150;
            else
                node.Minimum = -50;
            node.Value = changeMinimum ? 140 : -40;
        });

        if (changeMinimum)
            node.Minimum = 120;
        else
            node.Maximum = -20;

        Assert.Equal(changeMinimum ? new[] { (10, 120), (120, 140) } : new[] { (10, -20), (-20, -40) }, changes);
        Assert.Equal(changeMinimum ? 140 : -40, node.Value);
        Assert.InRange(node.Value, node.Minimum, node.Maximum);
    }

    [Fact]
    public void InvalidNumericAssignmentsAreRejected()
    {
        var node = new NumericUpDown<double>();
        Assert.Throws<ArgumentException>(() => node.Value = double.NaN);
        Assert.Throws<ArgumentException>(() => node.Minimum = double.NegativeInfinity);
        Assert.Throws<ArgumentException>(() => node.Maximum = double.PositiveInfinity);
        Assert.Throws<ArgumentException>(() => node.Increment = double.NaN);
        Assert.Throws<ArgumentException>(() => node.Increment = -1);
        Assert.Equal(0, node.Value);
        Assert.Equal(1, node.Increment);
    }

    [Fact]
    public void ValueBindingUsesEffectiveValuesAndOnlyNotifiesRealChanges()
    {
        var source = new NumericUpDown<int> { Value = 40 };
        var target = new NumericUpDown<int>();
        target.BindTwoWay(NumericUpDown<int>.ValueProperty, source, NumericUpDown<int>.ValueProperty);
        var changes = 0;
        target.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, NumericUpDown<int>.ValueProperty))
                changes++;
        };
        target.Value = 200;
        Assert.Equal(100, target.Value);
        Assert.Equal(100, source.Value);
        target.Value = 100;
        Assert.Equal(1, changes);
        source.Value = 15;
        Assert.Equal(15, target.Value);
        Assert.Equal(2, changes);
    }

    [Fact]
    [UIThreadTest]
    public void ValidInputUpdatesValueWithoutRewritingUserText()
    {
        using var scene = new Scene<decimal>(new() { Value = 10 });
        scene.Edit("001.00");
        Assert.Equal(1m, scene.Node.Value);
        Assert.Equal("001.00", scene.Editor.Text);
        Assert.True(scene.Editor.CanUndo);
        scene.Key(Key.Enter);
        Assert.Equal("1.00", scene.Editor.Text);
        Assert.False(scene.Editor.CanUndo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("no")]
    [InlineData("2147483648")]
    [UIThreadTest]
    public void InvalidInputRemainsUntilConfirmation(string input)
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit(input);
        Assert.Equal(10, scene.Node.Value);
        Assert.Equal(input, scene.Editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal(10, scene.Node.Value);
        Assert.Equal("10", scene.Editor.Text);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e999")]
    [UIThreadTest]
    public void NonFiniteParsedTextDoesNotBecomeAValue(string input)
    {
        using var scene = new Scene<double>(new() { Value = 10 });
        scene.Edit(input);
        scene.Key(Key.Enter);
        Assert.Equal(10, scene.Node.Value);
        Assert.Equal("10", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest]
    public void ConfirmationClampsParsableOutOfRangeText()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("150");
        Assert.Equal(10, scene.Node.Value);
        scene.Key(Key.Enter);
        Assert.Equal(100, scene.Node.Value);
        scene.Edit("-20");
        scene.Window.ClearFocus();
        Assert.Equal(0, scene.Node.Value);
        Assert.Equal("0", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest]
    public void EscapeRestoresLatestAcceptedValue()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("20");
        scene.Edit("-");
        Assert.True(scene.Window.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
        Assert.Equal(20, scene.Node.Value);
        Assert.Equal("20", scene.Editor.Text);
        Assert.True(scene.Editor.IsFocused);
        Assert.False(scene.Window.ProcessKeyDown(Key.Escape, KeyModifiers.None, false));
    }

    [Fact]
    [UIThreadTest]
    public void ExternalWritesPreserveEditingTextAndInvalidConfirmationUsesLatestValue()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("-");
        scene.Node.Value = 25;
        Assert.Equal("-", scene.Editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal("25", scene.Editor.Text);
        scene.Edit("30");
        scene.Node.Value = 40;
        scene.Key(Key.Enter);
        Assert.Equal(30, scene.Node.Value);
        scene.Edit("80");
        scene.Node.Maximum = 50;
        Assert.Equal("80", scene.Editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal(50, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void UntouchedRoundedTextNeverOverwritesFullPrecisionOrExternalValue()
    {
        using var scene = new Scene<decimal>(new() { FormatString = "F2", Value = 1.234m });
        scene.Node.Focus();
        Assert.Equal("1.23", scene.Editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal(1.234m, scene.Node.Value);
        scene.Node.Value = 2.345m;
        Assert.Equal("1.23", scene.Editor.Text);
        scene.Window.ClearFocus();
        Assert.Equal(2.345m, scene.Node.Value);
        Assert.Equal("2.35", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest]
    public void ProviderIsCapturedPerInstanceAndUsedForParsingAndFormatting()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var first = new NumericUpDown<decimal>();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var second = new NumericUpDown<decimal>();
            Assert.Equal("de-DE", ((CultureInfo)first.FormatProvider).Name);
            Assert.Equal("en-US", ((CultureInfo)second.FormatProvider).Name);
            using var scene = new Scene<decimal>(first, useInvariantProvider: false);
            scene.Edit("1,26");
            Assert.Equal(1.26m, first.Value);
            first.FormatString = "F1";
            Assert.Equal("1,26", scene.Editor.Text);
            scene.Key(Key.Enter);
            Assert.Equal("1,3", scene.Editor.Text);
            Assert.Equal(1.26m, first.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ClearingFormatProviderRestoresInvariantCultureAndDetachesBinding()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var node = new NumericUpDown<decimal> { Value = 1.25m };
            var source = new NumericUpDown<decimal>
            {
                FormatProvider = CultureInfo.GetCultureInfo("fr-FR")
            };
            node.Bind(NumericUpDown.FormatProviderProperty, source, NumericUpDown.FormatProviderProperty);
            var editor = node.ReadOnlyChildren.OfType<TextBox>().Single();
            Assert.Equal("1,25", editor.Text);

            node.ClearValue(NumericUpDown.FormatProviderProperty);
            source.FormatProvider = CultureInfo.GetCultureInfo("de-DE");

            Assert.False(node.IsBound(NumericUpDown.FormatProviderProperty));
            Assert.Same(CultureInfo.InvariantCulture, node.FormatProvider);
            Assert.Equal("1.25", editor.Text);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    [UIThreadTest]
    public void SteppingConfirmsTextBeforeApplyingTheRequestedDirection()
    {
        using var scene = new Scene<int>(new());
        scene.Edit("150");
        scene.Key(Key.Down);
        Assert.Equal(99, scene.Node.Value);
        Assert.Equal("99", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest]
    public void UnsignedStepsSaturateWithoutNegatingIncrementOrWrapping()
    {
        using var scene = new Scene<uint>(new() { Maximum = uint.MaxValue, Value = uint.MaxValue - 1, Increment = 10 });
        scene.Node.Focus();
        scene.Key(Key.Up);
        Assert.Equal(uint.MaxValue, scene.Node.Value);
        scene.Node.Value = 2;
        scene.Key(Key.Down);
        Assert.Equal(0u, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void DecimalAndArbitraryPrecisionIntegerStepsKeepTheirTypePrecision()
    {
        using (var decimalScene = new Scene<decimal>(new()
                   { Value = 1.000000000000000000000000001m, Increment = 0.000000000000000000000000001m }))
        {
            decimalScene.Node.Focus();
            decimalScene.Key(Key.Up);
            Assert.Equal(1.000000000000000000000000002m, decimalScene.Node.Value);
        }

        var value = BigInteger.Pow(10, 100);
        using var integerScene = new Scene<BigInteger>(new() { Maximum = value + 100, Value = value });
        integerScene.Node.Focus();
        integerScene.Key(Key.Up);
        Assert.Equal(value + 1, integerScene.Node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void FloatingOverflowSaturatesToTheFiniteBoundary()
    {
        using var scene = new Scene<double>(new()
        {
            Minimum = -double.MaxValue, Maximum = double.MaxValue, Value = double.MaxValue / 2,
            Increment = double.MaxValue
        });
        scene.Node.Focus();
        scene.Key(Key.Up);
        Assert.Equal(double.MaxValue, scene.Node.Value);
        scene.Node.Value = -double.MaxValue / 2;
        scene.Key(Key.Down);
        Assert.Equal(-double.MaxValue, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void ReadOnlyDiscardsUnacceptedTextAndStillAllowsSelectionAndExternalUpdates()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("150");
        scene.Node.IsReadOnly = true;
        Assert.Equal("10", scene.Editor.Text);
        scene.Window.ProcessTextInput("20");
        scene.Key(Key.Up);
        Assert.Equal(10, scene.Node.Value);
        scene.Key(Key.A, KeyModifiers.Control);
        Assert.Equal("10", scene.Editor.SelectedText);
        scene.Node.Value = 25;
        Assert.Equal("25", scene.Editor.Text);
        scene.Node.IsReadOnly = false;
        scene.Edit("30");
        Assert.Equal(30, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void FocusAndPointerStepsKeepTheTextEditorAsTheOnlyActualFocus()
    {
        var root = CreateFocusHost(out var other);
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 }, root);
        var innerClicks = 0;
        var ancestorClicks = 0;
        scene.Node.PointerClicked += (_, _) => innerClicks++;
        root.PointerClicked += (_, _) => ancestorClicks++;
        Assert.True(scene.Node.Focus());
        Assert.False(scene.Node.IsFocused);
        Assert.Same(scene.Editor, scene.Window.FocusedElement);
        Assert.True(scene.Editor.IsFocusWithin);
        Assert.True(scene.Node.IsFocusWithin);
        Assert.True(root.IsFocusWithin);
        Assert.True(scene.Editor.HasPseudoClass(PseudoClass.FocusWithin));
        Assert.True(scene.Node.HasPseudoClass(PseudoClass.FocusWithin));
        Assert.True(root.HasPseudoClass(PseudoClass.FocusWithin));
        var point = scene.PartCenter("increase");
        scene.Press(point);
        Assert.Equal(11, scene.Node.Value);
        Assert.Same(scene.Editor, scene.Window.FocusedElement);
        Assert.True(scene.Node.IsFocusWithin);
        Assert.True(scene.Node.HasPseudoClass(PseudoClass.FocusWithin));
        scene.Frame(0);
        scene.Release(point);
        Assert.Equal(11, scene.Node.Value);
        Assert.Equal(1, innerClicks);
        Assert.Equal(0, ancestorClicks);
        scene.Edit("150");
        Assert.True(other.Focus());
        Assert.Equal(100, scene.Node.Value);
        Assert.False(scene.Editor.IsFocusWithin);
        Assert.False(scene.Node.IsFocusWithin);
        Assert.True(root.IsFocusWithin);
        Assert.False(scene.Editor.HasPseudoClass(PseudoClass.FocusWithin));
        Assert.False(scene.Node.HasPseudoClass(PseudoClass.FocusWithin));
        Assert.True(root.HasPseudoClass(PseudoClass.FocusWithin));
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PointerCanDecreaseOutOfRangeTextEvenWhenTheOldValueIsAtMinimum()
    {
        using var scene = Scene<int>.OpenWithLayout(new());
        scene.Edit("150");
        Assert.Equal(0, scene.Node.Value);
        Assert.Equal("150", scene.Editor.Text);
        scene.Layout();
        var point = scene.PartCenter("decrease");
        Assert.True(scene.Window.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None));
        Assert.Equal(99, scene.Node.Value);
        Assert.Same(scene.Editor, scene.Window.FocusedElement);
        scene.Release(point);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest(loadFont: true)]
    public void MovingAndRefocusingDuringRangeCleanupKeepsTheNewEditingSession(bool remove)
    {
        var root = CreateFocusHost(out var other);
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 }, root);
        var otherRoot = new Canvas();
        var otherWindow = new Window(otherRoot);
        var transferred = false;
        using var subscription = scene.Editor.Subscribe(UIElement.IsFocusWithinProperty, (_, args) =>
        {
            if (args.NewValue || transferred)
                return;
            transferred = true;
            otherRoot.Children.Add(scene.Node);
            otherWindow.Focus();
            Assert.True(scene.Node.Focus());
        });
        otherWindow.Show();
        scene.Window.Focus();
        try
        {
            Assert.True(scene.Node.Focus());
            if (remove)
                root.Children.Remove(scene.Node);
            else
                Assert.True(other.Focus());
            Assert.True(transferred);
            Assert.Same(scene.Editor, otherWindow.FocusedElement);
            Assert.True(scene.Editor.IsFocused);
            Assert.True(scene.Node.IsFocusWithin);
            otherWindow.PrepareFrame(new Size(400, 120));
            var windows = UIToolkit.WindowManager;
            windows.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
            windows.ProcessTextInput("25");
            Assert.Equal("25", scene.Editor.Text);
            Assert.Equal(25, scene.Node.Value);
            windows.ProcessKeyDown(Key.A, KeyModifiers.Control, false);
            windows.ProcessTextInput("150");
            Assert.Equal("150", scene.Editor.Text);
            Assert.Equal(25, scene.Node.Value);
            windows.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
            Assert.Equal(100, scene.Node.Value);
            Assert.Equal("100", scene.Editor.Text);
        }
        finally
        {
            otherWindow.Close();
        }
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void LongPressRepeatsAfterDelayAndResetsDelayWhenPointerReturns()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        var point = scene.PartCenter("increase");
        scene.Press(point);
        scene.Frame(0);
        scene.Frame(399);
        Assert.Equal(11, scene.Node.Value);
        scene.Frame(400);
        Assert.Equal(12, scene.Node.Value);
        scene.Frame(450);
        Assert.Equal(13, scene.Node.Value);
        scene.Window.ProcessPointerMoved(new Point(300, 80));
        scene.Frame(500);
        scene.Window.ProcessPointerMoved(point);
        scene.Frame(550);
        scene.Frame(949);
        Assert.Equal(13, scene.Node.Value);
        scene.Frame(950);
        Assert.Equal(14, scene.Node.Value);
        scene.Release(point);
        scene.Frame(2000);
        Assert.Equal(14, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void LayoutMovementPausesLongPressAndReturningWaitsForTheFullDelay()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        scene.Press(scene.PartCenter("increase"));
        scene.Frame(0);
        Canvas.SetTop(scene.Node, 60);
        scene.Frame(50);
        scene.Frame(400);
        Assert.Equal(11, scene.Node.Value);
        Canvas.SetTop(scene.Node, 0);
        scene.Frame(450);
        scene.Frame(500);
        scene.Frame(899);
        Assert.Equal(11, scene.Node.Value);
        scene.Frame(900);
        Assert.Equal(12, scene.Node.Value);
    }

    [Theory]
    [InlineData(KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Control)]
    [UIThreadTest]
    public void EnterAndEscapeWorkWithModifiers(KeyModifiers modifiers)
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("150");
        scene.Key(Key.Enter, modifiers);
        Assert.Equal(100, scene.Node.Value);
        scene.Edit("25");
        scene.Edit("-");
        scene.Key(Key.Escape, modifiers);
        Assert.Equal(25, scene.Node.Value);
        Assert.Equal("25", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ClickingInsideTheFocusedEditorPreservesFractionalWheelInput()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        scene.Node.Focus();
        var point = scene.Editor.LocalToWindow(new Point(10, 10));
        scene.Window.ProcessPointerWheel(point, 0, 0.5, KeyModifiers.None);
        scene.Press(point);
        scene.Release(point);
        scene.Window.ProcessPointerWheel(point, 0, 0.5, KeyModifiers.None);
        Assert.Equal(11, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void EqualBoundariesStopLongPressAndRejectFurtherSteps()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        scene.Press(scene.PartCenter("increase"));
        scene.Frame(0);
        scene.Node.Minimum = 20;
        scene.Node.Maximum = 20;
        scene.Frame(400);
        scene.Frame(800);
        scene.Key(Key.Up);
        scene.Key(Key.Down);
        Assert.Equal(20, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void ChangingProviderDuringEditingPreservesTextAndUsesTheNewParser()
    {
        using var scene = new Scene<decimal>(new() { Value = 10 });
        scene.Edit("-");
        scene.Node.FormatProvider = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("-", scene.Editor.Text);
        scene.Edit("2,5");
        Assert.Equal(2.5m, scene.Node.Value);
        scene.Key(Key.Enter);
        Assert.Equal("2,5", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void DisabledNumericControlCannotReceiveFocusOrPointerSteps()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10, IsEnabled = false });
        Assert.False(scene.Node.Focus());
        scene.Press(scene.PartCenter("increase"));
        scene.Frame(0);
        scene.Frame(400);
        Assert.Equal(10, scene.Node.Value);
        Assert.Null(scene.Window.FocusedElement);
    }

    [Theory]
    [InlineData("readonly")]
    [InlineData("disabled")]
    [InlineData("hidden")]
    [InlineData("zero")]
    [InlineData("detach")]
    [InlineData("window")]
    [InlineData("close")]
    [UIThreadTest(loadFont: true)]
    public void LifecycleChangesCancelLongPressWithoutResuming(string change)
    {
        var root = new Canvas();
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 }, root);
        scene.Press(scene.PartCenter("increase"));
        scene.Frame(0);
        switch (change)
        {
            case "readonly":
                scene.Node.IsReadOnly = true;
                scene.Node.IsReadOnly = false;
                break;
            case "disabled":
                scene.Node.IsEnabled = false;
                scene.Node.IsEnabled = true;
                break;
            case "hidden":
                scene.Node.Visibility = Visibility.Hidden;
                scene.Node.Visibility = Visibility.Visible;
                break;
            case "zero":
                scene.Node.Increment = 0;
                scene.Node.Increment = 1;
                break;
            case "detach":
                root.Children.Remove(scene.Node);
                root.Children.Add(scene.Node);
                break;
            case "window":
                UIToolkit.WindowManager.ProcessFocusChanged(false);
                UIToolkit.WindowManager.ProcessFocusChanged(true);
                break;
            case "close":
                scene.Window.Close();
                scene.Window.Show();
                break;
        }

        scene.Frame(400);
        scene.Frame(1000);
        Assert.Equal(11, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void ClosingFromTheInitialStepDoesNotRestartLongPress()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        using var subscription =
            scene.Node.Subscribe(NumericUpDown<int>.ValueProperty, (_, _) => scene.Window.Close());

        scene.Press(scene.PartCenter("increase"));

        Assert.False(scene.Window.IsOpen);
        scene.Window.Show();
        scene.Frame(0);
        scene.Frame(1000);
        Assert.Equal(11, scene.Node.Value);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void PrecisionLimitedLongPressStopsWithoutRepeatedNotifications()
    {
        using var scene = Scene<double>.OpenWithLayout(new() { Maximum = 1e30, Value = 1e20, Increment = 1 });
        var changes = 0;
        scene.Node.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, NumericUpDown<double>.ValueProperty))
                changes++;
        };
        scene.Press(scene.PartCenter("increase"));
        scene.Frame(0);
        scene.Frame(400);
        scene.Frame(800);
        Assert.Equal(1e20, scene.Node.Value);
        Assert.Equal(0, changes);
    }

    [Fact]
    [UIThreadTest(loadFont: true)]
    public void WheelAccumulatesWholeUnitsOnlyWhileFocusedAndConsumesBoundaryInput()
    {
        using var scene = Scene<int>.OpenWithLayout(new() { Value = 10 });
        var point = scene.Editor.LocalToWindow(new Point(10, 10));
        var window = scene.Window;
        Assert.False(window.ProcessPointerWheel(point, 0, 1, KeyModifiers.None));
        scene.Node.Focus();
        Assert.True(window.ProcessPointerWheel(point, 0, 0.4, KeyModifiers.None));
        Assert.Equal(10, scene.Node.Value);
        Assert.True(window.ProcessPointerWheel(point, 0, 0.6, KeyModifiers.None));
        Assert.Equal(11, scene.Node.Value);
        scene.Node.Value = 100;
        scene.Layout();
        Assert.Same(scene.Editor, window.HitTest(point));
        Assert.True(window.ProcessPointerWheel(point, 0, 1, KeyModifiers.None));
        Assert.Equal(100, scene.Node.Value);
        scene.Node.IsReadOnly = true;
        scene.Layout();
        Assert.Same(scene.Editor, window.HitTest(point));
        Assert.False(window.ProcessPointerWheel(point, 0, 1, KeyModifiers.None));
        scene.Node.IsReadOnly = false;
        scene.Node.Increment = 0;
        scene.Layout();
        Assert.Same(scene.Editor, window.HitTest(point));
        Assert.False(window.ProcessPointerWheel(point, 0, 1, KeyModifiers.None));
    }

    [Fact]
    [UIThreadTest]
    public void ModifiedArrowKeysDoNotStepAndZeroIncrementLeavesEditingTextAlone()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("150");
        scene.Key(Key.Up, KeyModifiers.Control);
        Assert.Equal(10, scene.Node.Value);
        scene.Node.Increment = 0;
        scene.Key(Key.Down);
        Assert.Equal(10, scene.Node.Value);
        Assert.Equal("150", scene.Editor.Text);
    }

    [Fact]
    [UIThreadTest]
    public void UndoAndRedoTextUseTheSameLiveValueRules()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Edit("20");
        scene.Key(Key.Z, KeyModifiers.Control);
        Assert.Equal(10, scene.Node.Value);
        scene.Key(Key.Y, KeyModifiers.Control);
        Assert.Equal(20, scene.Node.Value);
    }

    [Fact]
    public void DescendantStylesApplyToDifferentClosedNumericTypes()
    {
        var first = new NumericUpDown<int>();
        var second = new NumericUpDown<decimal>();
        var root = new StackPanel();
        root.Children.Add(first);
        root.Children.Add(second);
        var scene = new Window(root);
        scene.SetStyleSheets([StyleSheet.Parse("NumericUpDown .numeric-up-down-editor { font-size: 23px; }")]);
        root.UpdateStyles();
        Assert.Equal(23, first.ReadOnlyChildren.OfType<TextBox>().Single().FontSize);
        Assert.Equal(23, second.ReadOnlyChildren.OfType<TextBox>().Single().FontSize);
    }

    [Fact]
    [UIThreadTest]
    public void CustomReferenceNumberSupportsEditingAndTypedArithmetic()
    {
        using var scene = new Scene<NumericUpDownTestNumber>(new()
        {
            Value = new(1.000000000000000000000000001m),
            Increment = new(0.000000000000000000000000001m)
        });
        scene.Node.Focus();
        scene.Key(Key.Up);
        Assert.Equal(1.000000000000000000000000002m, scene.Node.Value.Number);
        scene.Edit("2.25");
        Assert.Equal(2.25m, scene.Node.Value.Number);
    }

    [Fact]
    [UIThreadTest]
    public void NaNFromCustomArithmeticIsRejected()
    {
        using var scene = new Scene<NumericUpDownTestNumber>(new() { Value = new(10) { ProduceNaN = true } });
        scene.Node.Focus();
        Assert.Throws<InvalidOperationException>(() => scene.Key(Key.Up));
        Assert.Equal(10m, scene.Node.Value.Number);
    }

    [Fact]
    [UIThreadTest]
    public void CustomParsingOverflowIsPropagatedRatherThanTreatedAsInvalidText()
    {
        using var scene = new Scene<NumericUpDownTestNumber>(new());
        try
        {
            Assert.Throws<OverflowException>(() => scene.Edit("throw"));
        }
        finally
        {
            scene.Key(Key.Escape);
        }

        Assert.Equal(0m, scene.Node.Value.Number);
    }

    [Fact]
    [UIThreadTest]
    public void FormattingOverflowOutsideArithmeticIsNotSaturated()
    {
        using var scene = new Scene<NumericUpDownTestNumber>(new() { Value = new(10) });
        scene.Node.Focus();
        scene.Node.FormatString = "throw";
        try
        {
            Assert.Throws<OverflowException>(() => scene.Key(Key.Up));
            Assert.Equal(10m, scene.Node.Value.Number);
        }
        finally
        {
            scene.Node.FormatString = string.Empty;
        }
    }

    [Fact]
    [UIThreadTest]
    public void NotificationOverflowOutsideArithmeticIsNotSaturated()
    {
        using var scene = new Scene<int>(new() { Value = 10 });
        scene.Node.Focus();
        var failure = new OverflowException("notification");
        scene.Node.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, NumericUpDown<int>.ValueProperty))
                throw failure;
        };
        Assert.Same(failure, Assert.Throws<OverflowException>(() => scene.Key(Key.Up)));
        Assert.Equal(11, scene.Node.Value);
    }

    private static Canvas CreateFocusHost(out Button other)
    {
        other = new Button { Width = 100, Height = 30 };
        Canvas.SetTop(other, 60);
        return new Canvas { Children = { other } };
    }

    private sealed class Scene<T> : IDisposable where T : INumber<T>
    {
        internal Scene(NumericUpDown<T> node, bool useInvariantProvider = true, UIElement? root = null)
        {
            Node = node;
            if (useInvariantProvider)
                node.FormatProvider = CultureInfo.InvariantCulture;
            Window = new Window(root ?? node);
            Window.Show();
            Editor = node.ReadOnlyChildren.OfType<TextBox>().Single();
        }

        internal Window Window { get; }
        internal NumericUpDown<T> Node { get; }
        internal TextBox Editor { get; }

        internal static Scene<T> OpenWithLayout(NumericUpDown<T> node, Canvas? root = null)
        {
            node.Width = 240;
            node.Height = 40;
            root ??= new Canvas();
            root.Children.Add(node);
            var scene = new Scene<T>(node, root: root);
            scene.Layout();
            return scene;
        }

        internal void Edit(string text)
        {
            Assert.True(Node.Focus());
            Key(PanguEngine.Input.Key.A, KeyModifiers.Control);
            if (text.Length == 0)
                Key(PanguEngine.Input.Key.Backspace);
            else
                Window.ProcessTextInput(text);
        }

        internal void Key(Key key, KeyModifiers modifiers = KeyModifiers.None) =>
            Window.ProcessKeyDown(key, modifiers, false);

        internal void Layout() => Window.PrepareFrame(new Size(400, 120));

        internal void Frame(int milliseconds)
        {
            UIToolkit.UpdateFrame(TimeSpan.FromMilliseconds(milliseconds));
            Layout();
        }

        internal void Press(Point point) =>
            Window.ProcessPointerPressed(point, MouseButton.Left, KeyModifiers.None);

        internal void Release(Point point) =>
            Window.ProcessPointerReleased(point, MouseButton.Left, KeyModifiers.None);

        internal Point PartCenter(string role)
        {
            var part = Node.ReadOnlyChildren.Single(child => child.Classes.Contains($"numeric-up-down-{role}"));
            return part.LocalToWindow(new Point(part.Bounds.Width / 2, part.Bounds.Height / 2));
        }

        public void Dispose() => Window.Close();
    }
}
