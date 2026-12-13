using PanguEngine.Input;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Input;

namespace PanguEngine.Tests.UI;

public sealed class KeyBindingsTests
{
    [Fact]
    public void DispatchRequiresTheExactKeyModifiersAndAction()
    {
        var node = new Canvas();
        var calls = new List<string>();
        var bindings = new KeyBindings<Canvas>()
            .AddBinding(Key.A, KeyModifiers.Control, (_, _) => calls.Add("press"))
            .AddBinding(Key.A, KeyModifiers.Control, KeyAction.Release, (_, _) => calls.Add("release"));
        var match = new KeyEventArgs(node, Key.A, KeyModifiers.Control, false);
        var otherKey = new KeyEventArgs(node, Key.B, KeyModifiers.Control, false);
        var extraModifier = new KeyEventArgs(node, Key.A, KeyModifiers.Control | KeyModifiers.Shift, false);

        Assert.False(bindings.TryHandle(node, otherKey, KeyAction.Press));
        Assert.False(bindings.TryHandle(node, extraModifier, KeyAction.Press));
        Assert.True(bindings.TryHandle(node, match, KeyAction.Press));
        Assert.True(bindings.TryHandle(node, match, KeyAction.Release));
        Assert.Equal(["press", "release"], calls);
    }

    [Fact]
    public void DuplicateBindingLeavesTheOriginalHandlerInPlace()
    {
        var node = new Canvas();
        var calls = 0;
        var bindings = new KeyBindings<Canvas>().AddBinding(Key.A, (_, _) => calls++);

        Assert.Throws<InvalidOperationException>(() =>
            bindings.AddBinding(Key.A, KeyModifiers.None, KeyAction.Press, static (_, _) => { }));

        var args = new KeyEventArgs(node, Key.A, KeyModifiers.None, false);
        Assert.True(bindings.TryHandle(node, args, KeyAction.Press));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void BindingExceptionPropagatesWithoutMarkingEventHandled()
    {
        var node = new Canvas();
        var args = new KeyEventArgs(node, Key.A, KeyModifiers.None, false);
        var expected = new InvalidOperationException("binding");
        var bindings = new KeyBindings<Canvas>().AddBinding(Key.A, (_, _) => throw expected);

        var actual = Assert.Throws<InvalidOperationException>(() => bindings.TryHandle(node, args, KeyAction.Press));

        Assert.Same(expected, actual);
        Assert.False(args.Handled);
    }
}
