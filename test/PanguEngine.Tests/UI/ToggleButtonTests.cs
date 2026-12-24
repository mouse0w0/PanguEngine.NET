using System.ComponentModel;
using PanguEngine.ComponentModel;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;
using PropertyChangedEventArgs = System.ComponentModel.PropertyChangedEventArgs;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ToggleButtonTests
{
    [Fact]
    [UIThreadTest(false)]
    public void ExternalWritesAndClearValueNotifyWithoutClicking()
    {
        var button = new ToggleButton();
        var changes = new List<bool>();
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        using var subscription = button.Subscribe(ToggleButton.IsCheckedProperty, (_, args) =>
        {
            Assert.Equal(args.NewValue, button.HasPseudoClass(PseudoClass.Checked));
            changes.Add(args.NewValue);
        });

        button.IsChecked = true;
        button.IsChecked = true;
        button.ClearValue(ToggleButton.IsCheckedProperty);

        Assert.Equal(new[] { true, false }, changes);
        Assert.False(button.IsChecked);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void PointerActivationTogglesBeforeClick()
    {
        var (window, button) = OpenButton();
        var observed = new List<bool>();
        button.Click += (_, _) => observed.Add(button.IsChecked);

        Click(window);
        Click(window);

        Assert.Equal(new[] { true, false }, observed);
        Assert.False(button.IsChecked);
        window.Close();
    }

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public void KeyboardActivationUsesExistingTimingAndIgnoresRepeats(Key key)
    {
        var (window, button) = OpenButton();
        var observed = new List<bool>();
        button.Click += (_, _) => observed.Add(button.IsChecked);
        Assert.True(button.Focus());

        window.ProcessKeyDown(key, KeyModifiers.None, false);
        window.ProcessKeyDown(key, KeyModifiers.None, isRepeat: true);
        Assert.Equal(key == Key.Enter, button.IsChecked);
        Assert.Equal(key == Key.Enter ? 1 : 0, observed.Count);
        if (key == Key.Space)
            Assert.True(button.HasPseudoClass(PseudoClass.Pressed));
        window.ProcessKeyUp(key, KeyModifiers.None, false);
        window.ProcessKeyUp(key, KeyModifiers.None, false);

        Assert.Equal(new[] { true }, observed);
        window.ProcessKeyDown(key, KeyModifiers.None, false);
        window.ProcessKeyUp(key, KeyModifiers.None, false);
        Assert.Equal(new[] { true, false }, observed);
        window.Close();
    }

    [Fact]
    public void OtherPointerButtonsAndReleaseOutsideDoNotToggle()
    {
        var (window, button) = OpenButton();
        var clicks = 0;
        button.Click += (_, _) => clicks++;

        Click(window, MouseButton.Right);
        Click(window, MouseButton.Middle);
        window.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(90, 90), MouseButton.Left, KeyModifiers.None);

        Assert.False(button.IsChecked);
        Assert.Equal(0, clicks);
        window.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FocusLossOrDisableCancelsSpaceWithoutClearingSelection(bool disable)
    {
        var (window, button) = OpenButton();
        button.IsChecked = true;
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        Assert.True(button.Focus());
        window.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        if (disable)
            button.IsEnabled = false;
        else
            window.ClearFocus();
        window.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        if (disable)
            Click(window);

        Assert.True(button.IsChecked);
        Assert.True(button.HasPseudoClass(PseudoClass.Checked));
        Assert.False(button.HasPseudoClass(PseudoClass.Pressed));
        Assert.Equal(0, clicks);
        window.Close();
    }

    [Fact]
    public void TwoWayPropertyBindingSurvivesActivationAndSynchronizesPeers()
    {
        var (window, button) = OpenButton();
        var model = new BooleanModel();
        var peer = new ToggleButton();
        button.BindTwoWay(ToggleButton.IsCheckedProperty, model, BooleanModel.ValueProperty);
        peer.BindTwoWay(ToggleButton.IsCheckedProperty, model, BooleanModel.ValueProperty);
        var observed = new List<bool>();
        button.Click += (_, _) => observed.Add(model.Value);

        Click(window);
        Assert.True(model.Value);
        Assert.True(peer.IsChecked);
        model.Value = false;
        Assert.False(button.IsChecked);
        Assert.False(peer.IsChecked);
        Click(window);

        Assert.True(button.IsBound(ToggleButton.IsCheckedProperty));
        Assert.True(peer.IsChecked);
        Assert.Equal(new[] { true, true }, observed);
        window.Close();
    }

    [Fact]
    public void OneWayBindingDoesNotWriteBackAndLaterSourceChangesResynchronize()
    {
        var (window, button) = OpenButton();
        var model = new BooleanModel();
        button.Bind(ToggleButton.IsCheckedProperty, model, BooleanModel.ValueProperty);

        Click(window);
        Assert.True(button.IsChecked);
        Assert.False(model.Value);
        Assert.True(button.IsBound(ToggleButton.IsCheckedProperty));
        model.Value = true;
        model.Value = false;

        Assert.False(button.IsChecked);
        Assert.False(button.HasPseudoClass(PseudoClass.Checked));
        window.Close();
    }

    [Fact]
    public void NotifyPropertyChangedBindingWritesBackAndReflectsExternalChanges()
    {
        var (window, button) = OpenButton();
        var model = new NotifyingBooleanModel();
        button.BindTwoWay(ToggleButton.IsCheckedProperty, model, source => source.Value);
        var clicks = 0;
        button.Click += (_, _) => clicks++;

        Click(window);
        Assert.True(model.Value);
        model.Value = false;

        Assert.False(button.IsChecked);
        Assert.Equal(1, clicks);
        Assert.True(button.IsBound(ToggleButton.IsCheckedProperty));
        window.Close();
    }

    [Fact]
    public void ClickObservesTheTargetValueWhenTheSourceRejectsWithoutNotification()
    {
        var (window, button) = OpenButton();
        var model = new NotifyingBooleanModel { RejectTrue = true };
        button.BindTwoWay(ToggleButton.IsCheckedProperty, model, source => source.Value);
        var observed = new List<bool>();
        button.Click += (_, _) => observed.Add(button.IsChecked);

        Click(window);

        Assert.Equal(new[] { true }, observed);
        Assert.False(model.Value);
        Assert.True(button.HasPseudoClass(PseudoClass.Checked));
        Assert.True(button.IsBound(ToggleButton.IsCheckedProperty));
        window.Close();
    }

    [Fact]
    public void PropertyNotificationFailurePreservesStateAndStopsClick()
    {
        var (window, button) = OpenButton();
        var error = new InvalidOperationException("state notification");
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        using var subscription = button.Subscribe(ToggleButton.IsCheckedProperty, (_, _) => throw error);

        var actual = Assert.Throws<InvalidOperationException>(() => Click(window));

        Assert.Same(error, actual);
        Assert.True(button.IsChecked);
        Assert.True(button.HasPseudoClass(PseudoClass.Checked));
        Assert.Equal(0, clicks);
        window.Close();
    }

    [Fact]
    public void BindingWriteFailurePreservesTargetAndStopsClick()
    {
        var (window, button) = OpenButton();
        var error = new InvalidOperationException("source write");
        var model = new NotifyingBooleanModel { WriteError = error };
        button.BindTwoWay(ToggleButton.IsCheckedProperty, model, source => source.Value);
        var clicks = 0;
        button.Click += (_, _) => clicks++;

        var actual = Assert.Throws<InvalidOperationException>(() => Click(window));

        Assert.Same(error, actual);
        Assert.True(button.IsChecked);
        Assert.False(model.Value);
        Assert.True(button.IsBound(ToggleButton.IsCheckedProperty));
        Assert.Equal(0, clicks);
        window.Close();
    }

    [Fact]
    public void ClickFailureDoesNotRollbackTheToggle()
    {
        var (window, button) = OpenButton();
        var error = new InvalidOperationException("click");
        button.Click += (_, _) => throw error;

        var actual = Assert.Throws<InvalidOperationException>(() => Click(window));

        Assert.Same(error, actual);
        Assert.True(button.IsChecked);
        window.Close();
    }

    private static (Window Window, ToggleButton Button) OpenButton()
    {
        var root = new Canvas();
        var button = new ToggleButton { Width = 80, Height = 32 };
        root.Children.Add(button);
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        return (window, button);
    }

    private static void Click(Window window, MouseButton button = MouseButton.Left)
    {
        window.ProcessPointerPressed(new Point(5, 5), button, KeyModifiers.None);
        window.ProcessPointerReleased(new Point(5, 5), button, KeyModifiers.None);
    }

    private sealed class BooleanModel : ObservableObject
    {
        public static readonly Property<bool> ValueProperty = Property.Register<BooleanModel, bool>(nameof(Value));

        public bool Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }

    private sealed class NotifyingBooleanModel : INotifyPropertyChanged
    {
        private bool _value;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool RejectTrue { get; init; }
        public Exception? WriteError { get; init; }

        public bool Value
        {
            get => _value;
            set
            {
                if (WriteError is { } error)
                    throw error;
                var accepted = value && !RejectTrue;
                if (_value == accepted)
                    return;
                _value = accepted;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }
    }
}
