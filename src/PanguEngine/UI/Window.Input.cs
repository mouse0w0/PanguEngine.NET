using PanguEngine.Input;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Input;

namespace PanguEngine.UI;

public partial class Window
{
    private readonly List<HitPathEntry> _hoverPath = [];
    private UIElement[] _focusWithinPath = [];

    private readonly UIElement?[] _pressedTargets =
        new UIElement?[(int)MouseButton.Button12 - (int)MouseButton.Left + 1];

    private Control[]? _leftPressedControls;
    private Point _pointerOutputPosition;
    private Point _pointerPosition;
    private UIElement? _windowFocus;
    private bool _hasPointerPosition;
    private bool _isChangingFocus;
    private bool _isRoutingInput;

    internal sealed class InputStateCleanupSnapshot
    {
        internal InputStateCleanupSnapshot(
            UIElement? focusedNode,
            UIElement[] focusWithinPath,
            Control[] pressedControls,
            HitPathEntry[] hoverPath,
            UIElement[] exitedNodes,
            Point pointerPosition)
        {
            FocusedElement = focusedNode;
            FocusWithinPath = focusWithinPath;
            PressedControls = pressedControls;
            HoverPath = hoverPath;
            ExitedNodes = exitedNodes;
            PointerPosition = pointerPosition;
        }

        internal UIElement? FocusedElement { get; }
        internal UIElement[] FocusWithinPath { get; }
        internal Control[] PressedControls { get; }
        internal HitPathEntry[] HoverPath { get; }
        internal UIElement[] ExitedNodes { get; }
        internal Point PointerPosition { get; }
    }

    /// <summary>
    /// Gets the element that currently owns keyboard focus.
    /// </summary>
    public UIElement? FocusedElement { get; private set; }

    /// <summary>
    /// Finds the frontmost deepest element at a point in window logical coordinates.
    /// </summary>
    /// <param name="windowPoint">The point in window logical coordinates.</param>
    /// <returns>The deepest hit element, or null when the root subtree is not hit.</returns>
    public UIElement? HitTest(Point windowPoint)
    {
        var path = BuildHitPath(windowPoint);
        return path.Count == 0 ? null : path[^1].Node;
    }

    /// <summary>
    /// Clears keyboard focus using a complete focus transition.
    /// </summary>
    public void ClearFocus()
    {
        if (!IsWindowActive())
            return;

        VerifyOwnerThread();
        _ = ChangeFocus(null);
    }

    internal bool TryFocus(UIElement node)
    {
        if (!IsWindowActive())
            return false;

        VerifyOwnerThread();
        if (!CanFocus(node))
            return false;

        var target = node.GetFocusTarget();
        return CanFocus(target) && RequestElementFocus(target);
    }

    private bool RequestElementFocus(UIElement target) => IsFocused
        ? ChangeFocus(target)
        : UIToolkit.WindowManager.TryFocusElement(this, target);

    internal bool FocusElement(UIElement target) => AcceptsFocusedInput() && CanFocus(target) && ChangeFocus(target);

    private void FocusPointerTarget(HitPathEntry[] path)
    {
        for (var pathIndex = path.Length - 1; pathIndex >= 0; pathIndex--)
        {
            if (CanFocus(path[pathIndex].Node))
            {
                var targetNode = path[pathIndex].Node.GetFocusTarget();
                if (CanFocus(targetNode))
                {
                    _ = RequestElementFocus(targetNode);
                    return;
                }
            }
        }

        if (this is not Popup)
            _ = ChangeFocus(null);
    }

    internal void RefreshPointerAfterLayout()
    {
        VerifyOwnerThread();
        VerifyNotTransitioningOrUpdatingLayout();
        if (!IsWindowActive() || !_hasPointerPosition || WindowManager.IsBlocked(this))
            return;

        BeginInputRouting();
        try
        {
            UpdateHover(ToLogicalPoint(_pointerOutputPosition));
            _ = CompleteInput(false);
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>
    /// Updates pointer hover state and routes a pointer movement event.
    /// </summary>
    /// <param name="position">The pointer position in output coordinates.</param>
    /// <returns>Whether the routed movement event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessPointerMoved(Point position)
    {
        BeginInputRouting();
        try
        {
            var logicalPosition = UpdatePointerPosition(position);
            UpdateHover(logicalPosition);

            if (!IsWindowActive())
                return CompleteInput(false);

            HitPathEntry[] path;
            var pressedTarget = _pressedTargets[GetButtonIndex(MouseButton.Left)];
            if (pressedTarget is not null && ReferenceEquals(pressedTarget.Window, this))
                path = BuildPathForNode(pressedTarget, logicalPosition).ToArray();
            else
                path = _hoverPath.ToArray();
            if (path.Length == 0)
                return CompleteInput(false);

            var args = new PointerEventArgs(path[^1].Node, logicalPosition, path);
            Bubble(
                path,
                args,
                static (node, eventArgs) => node.RaisePointerMoved(eventArgs));
            return CompleteInput(args.Handled);
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>
    /// Updates pointer and focus state and routes a pointer press event.
    /// </summary>
    /// <param name="position">The pointer position in output coordinates.</param>
    /// <param name="button">The button that was pressed.</param>
    /// <param name="modifiers">The modifiers held when the button was pressed.</param>
    /// <returns>Whether the routed press event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessPointerPressed(
        Point position,
        MouseButton button,
        KeyModifiers modifiers)
    {
        BeginInputRouting(button);
        try
        {
            var logicalPosition = UpdatePointerPosition(position);
            UpdateHover(logicalPosition);

            if (!AcceptsPointerInput())
                return CompleteInput(false);

            var path = _hoverPath.ToArray();
            var index = GetButtonIndex(button);
            var target = path.Length == 0 ? null : path[^1].Node;
            _pressedTargets[index] = target;
            if (button == MouseButton.Left)
            {
                var oldPressedControls = _leftPressedControls;
                var controls = GetControls(path);
                var newPressedControls = controls.Length == 0 ? null : controls;
                _leftPressedControls = newPressedControls;

                ProjectPressedDifference(oldPressedControls, newPressedControls);
            }

            if (!AcceptsPointerInput())
                return CompleteInput(false);

            FocusPointerTarget(path);

            if (!AcceptsPointerInput() || path.Length == 0)
                return CompleteInput(false);

            var args = new PointerButtonEventArgs(
                path[^1].Node,
                logicalPosition,
                button,
                modifiers,
                path);
            Bubble(
                path,
                args,
                static (node, eventArgs) => node.RaisePointerPressed(eventArgs));
            return CompleteInput(args.Handled);
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>
    /// Routes a pointer release and, when applicable, a click to the corresponding press target.
    /// </summary>
    /// <param name="position">The pointer position in output coordinates.</param>
    /// <param name="button">The button that was released.</param>
    /// <param name="modifiers">The modifiers held when the button was released.</param>
    /// <returns>Whether either the routed release or click event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessPointerReleased(
        Point position,
        MouseButton button,
        KeyModifiers modifiers)
    {
        BeginInputRouting(button);
        try
        {
            var logicalPosition = UpdatePointerPosition(position);
            UpdateHover(logicalPosition);

            if (!AcceptsPointerInput())
                return CompleteInput(false);

            var buttonIndex = GetButtonIndex(button);
            var target = _pressedTargets[buttonIndex];
            _pressedTargets[buttonIndex] = null;
            if (button == MouseButton.Left)
            {
                var pressedControls = _leftPressedControls;
                _leftPressedControls = null;
                ClearPressedControls(pressedControls);
            }

            if (target is null || !IsActive(target) || !AcceptsPointerInput())
                return CompleteInput(false);

            var path = BuildPathForNode(target, logicalPosition);
            if (path.Count == 0)
                return CompleteInput(false);

            var args = new PointerButtonEventArgs(
                target,
                logicalPosition,
                button,
                modifiers,
                path);
            Bubble(
                path,
                args,
                static (node, eventArgs) => node.RaisePointerReleased(eventArgs));
            var handled = args.Handled;

            if (!IsActive(target) || !AcceptsPointerInput())
                return CompleteInput(handled);

            if (OutputBounds is { } bounds &&
                !ReferenceEquals(UIToolkit.WindowManager.HitWindow(
                    new Point(bounds.X + position.X, bounds.Y + position.Y)), this))
                return CompleteInput(handled);

            var currentPath = BuildHitPath(logicalPosition);
            if (currentPath.Count == 0 || !ReferenceEquals(currentPath[^1].Node, target))
                return CompleteInput(handled);

            var pointerClickedArgs = new PointerButtonEventArgs(
                target,
                logicalPosition,
                button,
                modifiers,
                currentPath);
            Bubble(
                currentPath,
                pointerClickedArgs,
                static (node, eventArgs) => node.RaisePointerClicked(eventArgs));
            return CompleteInput(handled || pointerClickedArgs.Handled);
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>
    /// Updates pointer hover state and routes a pointer wheel event.
    /// </summary>
    /// <param name="position">The pointer position in output coordinates.</param>
    /// <param name="deltaX">The horizontal wheel delta.</param>
    /// <param name="deltaY">The vertical wheel delta.</param>
    /// <param name="modifiers">The modifiers held when the wheel event occurred.</param>
    /// <returns>Whether the routed wheel event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessPointerWheel(
        Point position,
        double deltaX,
        double deltaY,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        BeginInputRouting(deltaX, deltaY);
        try
        {
            var logicalPosition = UpdatePointerPosition(position);
            UpdateHover(logicalPosition);
            if (!IsWindowActive() || _hoverPath.Count == 0)
                return CompleteInput(false);

            var path = _hoverPath.ToArray();
            var args = new PointerWheelEventArgs(
                path[^1].Node,
                logicalPosition,
                deltaX,
                deltaY,
                modifiers,
                path);
            Bubble(
                path,
                args,
                static (node, eventArgs) => node.RaisePointerWheel(eventArgs));
            return CompleteInput(args.Handled);
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>
    /// Routes a key press from the focused element, then lets the window handle an unhandled press.
    /// </summary>
    /// <param name="key">The key that was pressed.</param>
    /// <param name="modifiers">The modifiers held when the key was pressed.</param>
    /// <param name="isRepeat">Whether this is a repeated key press.</param>
    /// <returns>Whether the routed key event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessKeyDown(Key key, KeyModifiers modifiers, bool isRepeat = false)
    {
        BeginInputRouting();
        try
        {
            if (key == Key.Escape && isRepeat)
                return CompleteInput(true);

            if (IsFocused)
            {
                var handled = BubbleFocusedInput(
                    source => new KeyEventArgs(source, key, modifiers, isRepeat),
                    static (node, args) => node.RaiseKeyDown(args));
                if (handled || !IsFocused)
                    return CompleteInput(handled);
            }

            return CompleteInput(ReferenceEquals(UIToolkit.WindowManager.GetKeyDownTarget(key), this) &&
                                 OnKeyDown(key, modifiers, isRepeat));
        }
        finally
        {
            EndInputRouting();
        }
    }

    /// <summary>Handles a key press not consumed by the focused element or its ancestors.</summary>
    /// <param name="key">The key that was pressed.</param>
    /// <param name="modifiers">The modifiers held when the key was pressed.</param>
    /// <param name="isRepeat">Whether this is a repeated key press.</param>
    /// <returns>Whether the window handled the press.</returns>
    /// <remarks>Also called when no element has focus. By default, Escape closes a modal window.</remarks>
    protected virtual bool OnKeyDown(Key key, KeyModifiers modifiers, bool isRepeat)
    {
        if (key != Key.Escape || !IsModal)
            return false;

        Close();
        return true;
    }

    /// <summary>
    /// Routes a key release event from the focused element.
    /// </summary>
    /// <param name="key">The key that was released.</param>
    /// <param name="modifiers">The modifiers held when the key was released.</param>
    /// <param name="isRepeat">Whether the input source marked this event as a repeat.</param>
    /// <returns>Whether the routed key event was handled.</returns>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public bool ProcessKeyUp(Key key, KeyModifiers modifiers, bool isRepeat = false)
    {
        return ProcessFocusedInput(
            source => new KeyEventArgs(source, key, modifiers, isRepeat),
            static (node, args) => node.RaiseKeyUp(args));
    }

    /// <summary>
    /// Routes committed text input from the focused element.
    /// </summary>
    /// <param name="text">The text supplied by the input source.</param>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// </remarks>
    public void ProcessTextInput(string text)
    {
        _ = ProcessFocusedInput(
            source => new TextInputEventArgs(source, text),
            static (node, eventArgs) => node.RaiseTextInput(eventArgs));
    }

    /// <summary>
    /// Processes a host focus change, clearing interaction state and canceling pending pointer input on focus loss.
    /// </summary>
    /// <param name="focused">Whether the host has focus.</param>
    /// <remarks>
    /// Call on the host UI thread, outside lifecycle transitions, layout, and other input routing.
    /// Regaining host focus does not restore previous element focus or pointer state.
    /// </remarks>
    public void ProcessFocusChanged(bool focused)
    {
        BeginInputRouting();
        try
        {
            if (focused)
                return;

            CancelPendingPointerInput();
            _ = CompleteInput(false);
        }
        finally
        {
            EndInputRouting();
        }
    }

    internal void SuspendWindowInput()
    {
        _windowFocus = FocusedElement ?? _windowFocus;
        CancelPendingPointerInput();
    }

    internal void RestoreWindowFocus()
    {
        var focus = _windowFocus;
        _windowFocus = null;
        if (focus is not null && FocusedElement is null)
            TryFocus(focus);
    }

    internal void ClearWindowHover()
    {
        _pendingPointerPosition = null;
        _hasPointerPosition = false;
        UpdateHover(_pointerPosition, pointerPresent: false);
    }

    internal InputStateCleanupSnapshot? CommitInputStateAfterTreeChange()
    {
        return CommitInputStateCore(clearAll: false);
    }

    internal void CommitAndNotifyInputStateAfterNodeUnavailable(UIElement node)
    {
        if (!ReferenceEquals(node.Window, this) ||
            (node.IsEnabled && node.Visibility == Visibility.Visible) ||
            !IsWindowActive())
            return;

        if (!BeginRuntimeOperationIfOpen())
            return;

        try
        {
            var snapshot = CommitInputStateCore(clearAll: false);
            if (snapshot is not null)
                NotifyInputStateLoss(snapshot);
        }
        finally
        {
            EndRuntimeOperation();
        }
    }

    internal void NotifyInputStateLoss(InputStateCleanupSnapshot snapshot)
    {
        var ownsFocusGuard = snapshot.FocusedElement is not null && !_isChangingFocus;
        if (ownsFocusGuard)
            _isChangingFocus = true;
        try
        {
            ClearFocusWithin(snapshot.FocusWithinPath, 0);
            if (snapshot.FocusedElement is { } focusedNode)
                ClearFocusedState(focusedNode);

            for (var index = snapshot.PressedControls.Length - 1; index >= 0; index--)
                snapshot.PressedControls[index].SetPressed(false);

            for (var index = snapshot.ExitedNodes.Length - 1; index >= 0; index--)
                snapshot.ExitedNodes[index].SetHovered(false);

            if (snapshot.FocusedElement is { } focused)
                focused.RaiseLostFocus(new FocusChangedEventArgs(focused, null));

            if (snapshot.ExitedNodes.Length != 0)
            {
                var args = new PointerEventArgs(snapshot.ExitedNodes[^1], snapshot.PointerPosition, snapshot.HoverPath);
                for (var index = snapshot.ExitedNodes.Length - 1; index >= 0; index--)
                    snapshot.ExitedNodes[index].RaisePointerExited(args);
            }

            RefreshPointerCursor();
        }
        finally
        {
            if (ownsFocusGuard)
                _isChangingFocus = false;
        }
    }

    private void CancelPendingPointerInput()
    {
        var pressedTargets = _pressedTargets.ToArray();
        var pointerPosition = _pointerPosition;
        var snapshot = CommitInputStateForClose();
        if (snapshot is not null)
            NotifyInputStateLoss(snapshot);

        RefreshPointerCursor();

        for (var index = 0; index < pressedTargets.Length; index++)
        {
            var target = pressedTargets[index];
            if (target is null || !IsInputStateCurrent(target))
                continue;

            var path = BuildPathForNode(target, pointerPosition);
            if (path.Count == 0)
                continue;

            var args = new PointerButtonEventArgs(
                target,
                pointerPosition,
                (MouseButton)((int)MouseButton.Left + index),
                KeyModifiers.None,
                path);
            Bubble(
                path,
                args,
                static (node, eventArgs) => node.RaisePointerCanceled(eventArgs),
                stopWhenBlocked: false);
        }
    }

    private InputStateCleanupSnapshot? CommitInputStateForClose()
    {
        var snapshot = CommitInputStateCore(clearAll: true);
        _pointerOutputPosition = Point.Zero;
        _pointerPosition = Point.Zero;
        _hasPointerPosition = false;
        _pendingPointerPosition = null;
        return snapshot;
    }

    private InputStateCleanupSnapshot? CommitInputStateCore(bool clearAll)
    {
        var focused = FocusedElement;
        var lostFocus = focused is not null && (clearAll || !IsInputStateCurrent(focused));
        var focusWithinPath = lostFocus ? _focusWithinPath : [];
        if (lostFocus)
        {
            FocusedElement = null;
            _focusWithinPath = [];
        }

        for (var index = 0; index < _pressedTargets.Length; index++)
        {
            var target = _pressedTargets[index];
            if (target is not null && (clearAll || !IsInputStateCurrent(target)))
                _pressedTargets[index] = null;
        }

        Control[] pressedControls = [];
        if (_leftPressedControls is { } oldPressedControls)
        {
            var leftTarget = _pressedTargets[GetButtonIndex(MouseButton.Left)];
            if (clearAll || leftTarget is null)
            {
                pressedControls = oldPressedControls;
                _leftPressedControls = null;
            }
            else
            {
                pressedControls = oldPressedControls
                    .Where(control => !IsInputStateCurrent(control))
                    .ToArray();
                var retainedControls = oldPressedControls
                    .Where(IsInputStateCurrent)
                    .ToArray();
                _leftPressedControls = retainedControls.Length == 0 ? null : retainedControls;
            }
        }

        var oldHoverPath = _hoverPath.ToArray();
        var exitedNodes = oldHoverPath
            .Where(entry => clearAll || !IsInputStateCurrent(entry.Node))
            .Select(static entry => entry.Node)
            .ToArray();
        _hoverPath.Clear();
        if (!clearAll)
        {
            _hoverPath.AddRange(oldHoverPath.Where(entry => IsInputStateCurrent(entry.Node)));
        }

        if (!lostFocus && pressedControls.Length == 0 && exitedNodes.Length == 0)
            return null;

        return new InputStateCleanupSnapshot(
            lostFocus ? focused : null,
            focusWithinPath,
            pressedControls,
            oldHoverPath,
            exitedNodes,
            _pointerPosition);
    }

    private List<HitPathEntry> BuildHitPath(Point windowPoint)
    {
        var root = Content;
        if (root is null)
            return [];

        VerifyTreeAccess();
        if (OutputBounds is { } bounds)
        {
            var x = windowPoint.X * Scale;
            var y = windowPoint.Y * Scale;
            if (x < 0 || x >= bounds.Width || y < 0 || y >= bounds.Height ||
                !UIToolkit.WindowManager.ContainsOutputPoint(bounds.X + x, bounds.Y + y))
                return [];
        }

        var path = new List<HitPathEntry>();
        _ = root.TryBuildHitPath(
            new Point(
                windowPoint.X - root.Bounds.X,
                windowPoint.Y - root.Bounds.Y),
            path);
        return path;
    }

    private List<HitPathEntry> BuildPathForNode(UIElement node, Point windowPoint)
    {
        var root = Content;
        if (root is null || !ReferenceEquals(node.Window, this))
            return [];

        var nodes = new List<UIElement>();
        for (var current = node; current is not null; current = current.Parent)
        {
            nodes.Add(current);
            if (ReferenceEquals(current, root))
                break;
        }

        if (!ReferenceEquals(nodes[^1], root))
            return [];

        nodes.Reverse();
        var path = new List<HitPathEntry>(nodes.Count);
        var localPoint = new Point(
            windowPoint.X - root.Bounds.X,
            windowPoint.Y - root.Bounds.Y);
        path.Add(new HitPathEntry(root, localPoint));
        for (var index = 1; index < nodes.Count; index++)
        {
            localPoint = new Point(
                localPoint.X - nodes[index].Bounds.X,
                localPoint.Y - nodes[index].Bounds.Y);
            path.Add(new HitPathEntry(nodes[index], localPoint));
        }

        return path;
    }

    private bool ProcessFocusedInput<TEventArgs>(
        Func<UIElement, TEventArgs> createEventArgs,
        Action<UIElement, TEventArgs> raise)
        where TEventArgs : InputEventArgs
    {
        BeginInputRouting();
        try
        {
            return CompleteInput(BubbleFocusedInput(createEventArgs, raise));
        }
        finally
        {
            EndInputRouting();
        }
    }

    private bool BubbleFocusedInput<TEventArgs>(
        Func<UIElement, TEventArgs> createEventArgs,
        Action<UIElement, TEventArgs> raise)
        where TEventArgs : InputEventArgs
    {
        if (FocusedElement is not null && !CanFocus(FocusedElement))
            _ = ChangeFocus(null);
        if (!AcceptsFocusedInput() || FocusedElement is null)
            return false;

        var path = BuildPathForNode(FocusedElement, _pointerPosition);
        if (path.Count == 0)
            return false;

        var args = createEventArgs(FocusedElement);
        Bubble(path, args, raise);
        return args.Handled;
    }

    private void UpdateHover(Point windowPosition, bool pointerPresent = true)
    {
        if (!IsWindowActive())
            return;

        var cleanupSnapshot = CommitInputStateCore(clearAll: false);
        if (cleanupSnapshot is not null)
            NotifyInputStateLoss(cleanupSnapshot);
        if (!IsWindowActive())
            return;

        _pointerPosition = windowPosition;
        var oldPath = _hoverPath.ToArray();
        var newPath = pointerPresent ? BuildHitPath(windowPosition).ToArray() : [];
        _hoverPath.Clear();
        _hoverPath.AddRange(newPath);

        var commonLength = 0;
        while (commonLength < oldPath.Length &&
               commonLength < newPath.Length &&
               ReferenceEquals(oldPath[commonLength].Node, newPath[commonLength].Node))
        {
            commonLength++;
        }

        for (var index = oldPath.Length - 1; index >= commonLength; index--)
            oldPath[index].Node.SetHovered(false);

        for (var index = commonLength; index < newPath.Length; index++)
        {
            var node = newPath[index].Node;
            if (!CanSetHovered(node))
                continue;

            node.SetHovered(true);
        }

        if (oldPath.Length != 0)
        {
            var args = new PointerEventArgs(oldPath[^1].Node, windowPosition, oldPath);
            for (var index = oldPath.Length - 1; index >= commonLength; index--)
            {
                if (!IsWindowActive())
                    return;
                if (!ReferenceEquals(oldPath[index].Node.Window, this))
                    continue;
                oldPath[index].Node.RaisePointerExited(args);
            }
        }

        if (newPath.Length != 0)
        {
            var args = new PointerEventArgs(newPath[^1].Node, windowPosition, newPath);
            for (var index = commonLength; index < newPath.Length; index++)
            {
                if (!IsWindowActive())
                    return;
                if (!ReferenceEquals(newPath[index].Node.Window, this))
                    continue;
                newPath[index].Node.RaisePointerEntered(args);
            }
        }

        RefreshPointerCursor();
    }

    private Point UpdatePointerPosition(Point outputPosition)
    {
        var logicalPosition = ToLogicalPoint(outputPosition);
        _pointerOutputPosition = outputPosition;
        _hasPointerPosition = true;
        return logicalPosition;
    }

    private bool ChangeFocus(UIElement? next)
    {
        BeginRuntimeOperation();
        try
        {
            if (_isChangingFocus)
                throw new InvalidOperationException("A UI focus transition is already being notified.");
            if (ReferenceEquals(FocusedElement, next))
                return true;

            var old = FocusedElement;
            FocusedElement = next;
            var eventArgs = new FocusChangedEventArgs(old, next);
            _isChangingFocus = true;
            try
            {
                UpdateFocusWithin(next);
                if (old is not null)
                    ClearFocusedState(old);

                if (next is not null &&
                    IsWindowActive() &&
                    ReferenceEquals(FocusedElement, next) &&
                    ReferenceEquals(next.Window, this) &&
                    CanFocus(next))
                {
                    next.SetFocused(true);
                }

                old?.RaiseLostFocus(eventArgs);

                if (next is not null &&
                    IsWindowActive() &&
                    ReferenceEquals(FocusedElement, next) &&
                    IsActive(next))
                {
                    next.RaiseGotFocus(eventArgs);
                }
            }
            finally
            {
                _isChangingFocus = false;
            }

            return true;
        }
        finally
        {
            EndRuntimeOperation();
        }
    }

    private void UpdateFocusWithin(UIElement? focused)
    {
        var nodes = new List<UIElement>();
        for (var current = focused; current is not null; current = current.Parent)
            nodes.Add(current);
        nodes.Reverse();

        var oldPath = _focusWithinPath;
        var newPath = nodes.ToArray();
        _focusWithinPath = newPath;
        var commonLength = 0;
        while (commonLength < oldPath.Length &&
               commonLength < newPath.Length &&
               ReferenceEquals(oldPath[commonLength], newPath[commonLength]))
        {
            commonLength++;
        }

        ClearFocusWithin(oldPath, commonLength);
        for (var index = commonLength; index < newPath.Length; index++)
        {
            if (!ReferenceEquals(_focusWithinPath, newPath))
                return;

            newPath[index].SetFocusWithin(true);
        }
    }

    private static void ClearFocusWithin(UIElement[] path, int startIndex)
    {
        for (var index = path.Length - 1; index >= startIndex; index--)
        {
            var node = path[index];
            if (node.Window is { } window &&
                window._focusWithinPath.Any(current => ReferenceEquals(current, node)))
            {
                continue;
            }

            node.SetFocusWithin(false);
        }
    }

    private static void ClearFocusedState(UIElement node)
    {
        if (node.Window is { } window && ReferenceEquals(window.FocusedElement, node))
            return;

        node.SetFocused(false);
    }

    private bool CanFocus(UIElement node)
    {
        if (!IsActive(node) ||
            !node.IsEnabled ||
            !node.Focusable ||
            node.Visibility != Visibility.Visible)
        {
            return false;
        }

        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (!ancestor.IsEnabled || ancestor.Visibility != Visibility.Visible)
                return false;
            if (ReferenceEquals(ancestor, Content))
                return true;
        }

        return ReferenceEquals(node, Content);
    }

    private bool CanSetHovered(UIElement node) =>
        IsWindowActive() &&
        ReferenceEquals(node.Window, this) &&
        ContainsNodeReference(_hoverPath, node) &&
        IsInputStateCurrent(node);

    private bool CanSetPressed(Control control)
    {
        if (!IsWindowActive() ||
            !ReferenceEquals(control.Window, this) ||
            _leftPressedControls is not { } controls ||
            !ContainsControlReference(controls, control) ||
            !IsInputStateCurrent(control))
        {
            return false;
        }

        var target = _pressedTargets[GetButtonIndex(MouseButton.Left)];
        return target is not null && IsInputStateCurrent(target);
    }

    private void ProjectPressedDifference(
        Control[]? oldControls,
        Control[]? newControls)
    {
        if (oldControls is not null)
        {
            for (var index = oldControls.Length - 1; index >= 0; index--)
            {
                var control = oldControls[index];
                if (newControls is not null && ContainsControlReference(newControls, control))
                    continue;

                control.SetPressed(false);
            }
        }

        if (newControls is null)
            return;

        foreach (var control in newControls)
        {
            if ((oldControls is not null && ContainsControlReference(oldControls, control)) ||
                !CanSetPressed(control))
            {
                continue;
            }

            control.SetPressed(true);
        }
    }

    private static void ClearPressedControls(Control[]? controls)
    {
        if (controls is null)
            return;

        for (var index = controls.Length - 1; index >= 0; index--)
            controls[index].SetPressed(false);
    }

    private static Control[] GetControls(IReadOnlyList<HitPathEntry> path)
    {
        var controls = new List<Control>();
        foreach (var entry in path)
        {
            if (entry.Node is Control control)
                controls.Add(control);
        }

        return controls.ToArray();
    }

    private static bool ContainsControlReference(
        Control[] controls,
        Control candidate)
    {
        foreach (var control in controls)
        {
            if (ReferenceEquals(control, candidate))
                return true;
        }

        return false;
    }

    internal bool IsInputStateCurrent(UIElement node)
    {
        if (!ReferenceEquals(node.Window, this))
            return false;

        for (var current = node; current is not null; current = current.Parent)
        {
            if (!current.IsEnabled || current.Visibility != Visibility.Visible)
                return false;
            if (ReferenceEquals(current, Content))
                return true;
        }

        return false;
    }

    private static bool ContainsNodeReference(
        IReadOnlyList<HitPathEntry> path,
        UIElement node)
    {
        foreach (var entry in path)
        {
            if (ReferenceEquals(entry.Node, node))
                return true;
        }

        return false;
    }

    private void Bubble<TEventArgs>(
        IReadOnlyList<HitPathEntry> path,
        TEventArgs eventArgs,
        Action<UIElement, TEventArgs> raise,
        bool stopWhenBlocked = true)
        where TEventArgs : InputEventArgs
    {
        for (var index = path.Count - 1; index >= 0; index--)
        {
            if (!ReferenceEquals(path[index].Node.Window, this))
                continue;
            raise(path[index].Node, eventArgs);
            if (eventArgs.Handled)
                break;
            if (stopWhenBlocked && WindowManager.IsBlocked(this))
            {
                eventArgs.Handled = true;
                break;
            }
        }
    }

    /// <summary>Gets whether this window can process updates.</summary>
    private protected bool IsWindowActive() =>
        IsOpen && IsVisible && _isInteractionActive;

    private bool AcceptsFocusedInput() => IsWindowActive() && IsFocused;

    private bool AcceptsPointerInput() => IsWindowActive() && !WindowManager.IsBlocked(this) &&
                                          (this is Popup popup ? popup.HasAvailableOwner : IsFocused);

    private bool IsActive(UIElement node) =>
        IsWindowActive() && ReferenceEquals(node.Window, this);

    private void BeginInputRouting()
    {
        VerifyCanBeginInputRouting();
        StartInputRouting();
    }

    private void BeginInputRouting(MouseButton button)
    {
        VerifyCanBeginInputRouting();
        VerifyMouseButton(button);
        StartInputRouting();
    }

    private void BeginInputRouting(double deltaX, double deltaY)
    {
        VerifyCanBeginInputRouting();
        VerifyWheelDelta(deltaX, nameof(deltaX));
        VerifyWheelDelta(deltaY, nameof(deltaY));
        StartInputRouting();
    }

    private void VerifyCanBeginInputRouting()
    {
        if (!IsWindowActive() || !UIToolkit.WindowManager.IsRegistered(this) || WindowManager.IsBlocked(this))
        {
            throw new InvalidOperationException("The UI window is not active.");
        }

        if (IsUpdatingLayout)
            throw new InvalidOperationException("The UI window cannot route input during layout.");
        if (_isTransitioning)
            throw new InvalidOperationException("The UI window cannot route input during a lifecycle transition.");
        if (_isRoutingInput)
            throw new InvalidOperationException("The UI window is already routing input.");
    }

    private void StartInputRouting()
    {
        BeginRuntimeOperation();
        _isRoutingInput = true;
    }

    private void EndInputRouting()
    {
        _pendingPointerPosition = null;
        _isRoutingInput = false;
        EndRuntimeOperation();
    }

    private static int GetButtonIndex(MouseButton button) =>
        (int)button - (int)MouseButton.Left;

    internal static void VerifyMouseButton(MouseButton button)
    {
        if (button is < MouseButton.Left or > MouseButton.Button12)
            throw new ArgumentOutOfRangeException(nameof(button));
    }

    private static void VerifyWheelDelta(double value, string parameterName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, "A wheel delta must be finite.");
    }
}