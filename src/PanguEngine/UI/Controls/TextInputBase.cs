using System.Diagnostics;
using PanguEngine.ComponentModel;
using PanguEngine.Desktop;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI.Input;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>Provides shared plain text editing, selection, clipboard, and history operations.</summary>
public abstract class TextInputBase : Control
{
    /// <summary>Identifies the <see cref="Text"/> property.</summary>
    public static readonly DirectProperty<TextInputBase, string> TextProperty =
        Property.RegisterDirect<TextInputBase, string>(
            nameof(Text), static node => node.Text, static (node, value) => node.Text = value,
            unsetValue: string.Empty,
            onChanged: static (node, oldValue, newValue) => node.OnTextChanged(oldValue, newValue));

    /// <summary>Identifies the <see cref="Placeholder"/> property.</summary>
    public static readonly Property<string> PlaceholderProperty = Property.Register<TextInputBase, string>(
        nameof(Placeholder), string.Empty, onChanged: static (node, _, _) => node.OnTextLayoutChanged(),
        validate: static value => value is not null, validationMessage: "Placeholder cannot be null.");

    /// <summary>Identifies the <see cref="PlaceholderColor"/> property.</summary>
    public static readonly Property<Color> PlaceholderColorProperty = Property.Register<TextInputBase, Color>(
        nameof(PlaceholderColor), Color.FromSrgbBytes(139, 148, 160));

    /// <summary>Identifies the <see cref="SelectionBackgroundColor"/> property.</summary>
    public static readonly Property<Color> SelectionBackgroundColorProperty = Property.Register<TextInputBase, Color>(
        nameof(SelectionBackgroundColor), Color.FromSrgbBytes(47, 100, 160));

    /// <summary>Identifies the <see cref="CaretColor"/> property.</summary>
    public static readonly Property<Color> CaretColorProperty = Property.Register<TextInputBase, Color>(
        nameof(CaretColor), Color.FromSrgbBytes(242, 244, 247));

    /// <summary>Identifies the <see cref="IsReadOnly"/> property.</summary>
    public static readonly Property<bool> IsReadOnlyProperty = Property.Register<TextInputBase, bool>(
        nameof(IsReadOnly), false, onChanged: static (node, _, value) =>
        {
            node.SetPseudoClass(PseudoClass.ReadOnly, value);
            node.ResetCaretPhase();
        });

    private static readonly KeyBindings<TextInputBase> KeyBindings = new KeyBindings<TextInputBase>()
        .AddBinding(Key.Left, static (node, _) => node.MoveByTextElement(-1, false))
        .AddBinding(Key.Left, KeyModifiers.Shift, static (node, _) => node.MoveByTextElement(-1, true))
        .AddBinding(Key.Right, static (node, _) => node.MoveByTextElement(1, false))
        .AddBinding(Key.Right, KeyModifiers.Shift, static (node, _) => node.MoveByTextElement(1, true))
        .AddBinding(Key.Home, static (node, _) => node.MoveToLineBoundary(false, false))
        .AddBinding(Key.Home, KeyModifiers.Shift, static (node, _) => node.MoveToLineBoundary(false, true))
        .AddBinding(Key.End, static (node, _) => node.MoveToLineBoundary(true, false))
        .AddBinding(Key.End, KeyModifiers.Shift, static (node, _) => node.MoveToLineBoundary(true, true))
        .AddBinding(Key.Backspace, static (node, _) => node.Delete(-1, false, TextEditingState.DeleteKind.Backspace))
        .AddBinding(Key.Delete, static (node, _) => node.Delete(1, false, TextEditingState.DeleteKind.Delete))
        .AddBinding(Key.Delete, KeyModifiers.Shift, static (node, _) => node.Cut())
        .AddBinding(Key.Insert, KeyModifiers.Shift, static (node, _) => node.Paste())
        .AddBinding(Key.Left, KeyModifiers.Control, static (node, _) => node.MoveByWord(-1, false))
        .AddBinding(Key.Left, KeyModifiers.Control | KeyModifiers.Shift, static (node, _) => node.MoveByWord(-1, true))
        .AddBinding(Key.Right, KeyModifiers.Control, static (node, _) => node.MoveByWord(1, false))
        .AddBinding(Key.Right, KeyModifiers.Control | KeyModifiers.Shift, static (node, _) => node.MoveByWord(1, true))
        .AddBinding(Key.Backspace, KeyModifiers.Control,
            static (node, _) => node.Delete(-1, true, TextEditingState.DeleteKind.Backspace))
        .AddBinding(Key.Delete, KeyModifiers.Control,
            static (node, _) => node.Delete(1, true, TextEditingState.DeleteKind.Delete))
        .AddBinding(Key.A, KeyModifiers.Control, static (node, _) => node.SelectAll())
        .AddBinding(Key.C, KeyModifiers.Control, static (node, _) => node.Copy())
        .AddBinding(Key.Insert, KeyModifiers.Control, static (node, _) => node.Copy())
        .AddBinding(Key.X, KeyModifiers.Control, static (node, _) => node.Cut())
        .AddBinding(Key.V, KeyModifiers.Control, static (node, _) => node.Paste())
        .AddBinding(Key.Z, KeyModifiers.Control, static (node, _) => node.Undo())
        .AddBinding(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, static (node, _) => node.Redo())
        .AddBinding(Key.Y, KeyModifiers.Control, static (node, _) => node.Redo());

    private readonly TextEditingState _editingState = new();
    private string _text = string.Empty;
    private TextEditingState.Change? _pendingChange;
    private long _caretPhaseStart = Stopwatch.GetTimestamp();

    static TextInputBase()
    {
        CssRegistry.RegisterElement<TextInputBase>("TextInputBase");
        CssRegistry.RegisterProperty<TextInputBase, Color>("placeholder-color", PlaceholderColorProperty,
            CssValueConverters.ParseColor);
        CssRegistry.RegisterProperty<TextInputBase, Color>("selection-background-color",
            SelectionBackgroundColorProperty,
            CssValueConverters.ParseColor);
        CssRegistry.RegisterProperty<TextInputBase, Color>("caret-color", CaretColorProperty,
            CssValueConverters.ParseColor);
    }

    /// <summary>Initializes a focusable text input control.</summary>
    protected TextInputBase() => Focusable = true;

    /// <summary>Gets or sets the plain UTF-16 text value, replacing each tab with one ordinary space.</summary>
    /// <exception cref="ArgumentException">The value is null.</exception>
    public string Text
    {
        get => _text;
        set
        {
            if (value is null)
                throw new ArgumentException("Text cannot be null.", nameof(value));
            SetField(TextProperty, ref _text, value.Replace('\t', ' '));
        }
    }

    /// <summary>Gets or sets the text displayed while the text value is empty.</summary>
    /// <exception cref="ArgumentException">The value is null.</exception>
    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>Gets or sets the non-premultiplied placeholder text color.</summary>
    public Color PlaceholderColor
    {
        get => GetValue(PlaceholderColorProperty);
        set => SetValue(PlaceholderColorProperty, value);
    }

    /// <summary>Gets or sets the non-premultiplied selection background color.</summary>
    public Color SelectionBackgroundColor
    {
        get => GetValue(SelectionBackgroundColorProperty);
        set => SetValue(SelectionBackgroundColorProperty, value);
    }

    /// <summary>Gets or sets the non-premultiplied caret color.</summary>
    public Color CaretColor
    {
        get => GetValue(CaretColorProperty);
        set => SetValue(CaretColorProperty, value);
    }

    /// <summary>Gets or sets whether user input can modify the text.</summary>
    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Gets the UTF-16 offset of the selection extent.</summary>
    public int CaretIndex => _editingState.Caret;

    /// <summary>Gets the lowest UTF-16 offset in the current selection.</summary>
    public int SelectionStart => _editingState.SelectionStart;

    /// <summary>Gets the UTF-16 length of the current selection.</summary>
    public int SelectionLength => _editingState.SelectionLength;

    /// <summary>Gets the currently selected text.</summary>
    public string SelectedText => Text.Substring(SelectionStart, SelectionLength);

    /// <summary>Gets whether an edit can be undone.</summary>
    public bool CanUndo => _editingState.CanUndo;

    /// <summary>Gets whether an undone edit can be redone.</summary>
    public bool CanRedo => _editingState.CanRedo;

    /// <summary>Selects a UTF-16 range on text element boundaries.</summary>
    /// <param name="start">The selection start.</param>
    /// <param name="length">The selection length.</param>
    public void Select(int start, int length)
    {
        VerifyEditingAccess();
        _editingState.Select(Text, start, length);
        OnSelectionChanged();
    }

    /// <summary>Selects the entire text value.</summary>
    public void SelectAll()
    {
        VerifyEditingAccess();
        _editingState.SelectAll(Text);
        OnSelectionChanged();
    }

    /// <summary>Collapses the selection at the current caret position.</summary>
    public void ClearSelection()
    {
        VerifyEditingAccess();
        _editingState.ClearSelection();
        OnSelectionChanged();
    }

    /// <summary>Copies the selected text to the shared system clipboard.</summary>
    public void Copy() => Copy(UIToolkit.Clipboard);

    internal void Copy(Clipboard? clipboard)
    {
        VerifyEditingAccess();
        if (clipboard is not null && SelectionLength != 0)
            clipboard.SetText(SelectedText);
    }

    /// <summary>Copies and removes the selected text when editing is enabled.</summary>
    public void Cut() => Cut(UIToolkit.Clipboard);

    internal void Cut(Clipboard? clipboard)
    {
        VerifyEditingAccess();
        if (IsReadOnly || clipboard is null || SelectionLength == 0)
            return;
        clipboard.SetText(SelectedText);
        CommitChange(_editingState.CreateDelete(Text, -1, false, TextEditingState.DeleteKind.Cut));
    }

    /// <summary>Replaces the selection with clipboard text, treating each tab as one ordinary space.</summary>
    public void Paste() => Paste(UIToolkit.Clipboard);

    internal void Paste(Clipboard? clipboard)
    {
        VerifyEditingAccess();
        if (IsReadOnly || clipboard is null || !clipboard.TryGetText(out var clipboardText))
            return;
        var text = FilterInput(clipboardText).Replace('\t', ' ');
        if (text.Length != 0)
            CommitChange(_editingState.CreateInsert(Text, text, TextEditingState.InsertKind.Paste));
    }

    /// <summary>Undoes the most recent edit group.</summary>
    public void Undo()
    {
        VerifyEditingAccess();
        if (!IsReadOnly && _editingState.TryCreateUndo(Text, out var change))
            CommitChange(change);
    }

    /// <summary>Redoes the most recently undone edit group.</summary>
    public void Redo()
    {
        VerifyEditingAccess();
        if (!IsReadOnly && _editingState.TryCreateRedo(Text, out var change))
            CommitChange(change);
    }

    /// <summary>Gets the caret width in logical pixels after layout rounding.</summary>
    protected double CaretWidth => Window?.UseLayoutRounding ?? true
        ? LayoutHelper.RoundLayoutValue(1, Window?.Scale ?? 1)
        : 1;

    /// <summary>Filters user text according to the control's line policy.</summary>
    /// <param name="text">The incoming text.</param>
    /// <returns>The text accepted by the line policy.</returns>
    protected abstract string FilterInput(string text);

    /// <summary>Gets the display projection without changing source UTF-16 offsets.</summary>
    /// <param name="text">The source text.</param>
    /// <returns>The display text.</returns>
    protected virtual string GetDisplayText(string text) => text.Replace('\t', ' ');

    /// <summary>Creates a text layout using the control's typography.</summary>
    /// <param name="text">The source text.</param>
    /// <param name="width">The available line width.</param>
    /// <param name="wrapping">The automatic wrapping mode.</param>
    /// <returns>The text layout, with a blank measurement line for empty input.</returns>
    protected TextLayout CreateTextLayout(string text, double width, TextWrapping wrapping) =>
        UIToolkit.TextLayoutEngine.Layout(new TextLayoutRequest(
            text.Length == 0 ? " " : GetDisplayText(text), CreateFontRequest(), FontSize,
            width, LineHeight, wrapping, TextAlignment.Left));

    /// <summary>Invalidates the geometry affected by text changes.</summary>
    protected virtual void OnTextLayoutChanged() => InvalidateMeasure();

    /// <summary>Updates presentation after editing positions have changed.</summary>
    protected virtual void OnSelectionChanged() => ResetCaretPhase();

    /// <summary>Moves the caret to a text element boundary and optionally extends the selection.</summary>
    /// <param name="index">The target UTF-16 offset.</param>
    /// <param name="extend">Whether to retain the existing selection anchor.</param>
    protected void MoveCaretTo(int index, bool extend)
    {
        SetCaretPosition(index, extend);
        OnSelectionChanged();
    }

    /// <summary>Changes the editing position before a derived control updates its display position.</summary>
    /// <param name="index">The target UTF-16 offset on a text element boundary.</param>
    /// <param name="extend">Whether to retain the existing selection anchor.</param>
    /// <remarks>Call <see cref="OnSelectionChanged"/> after establishing the corresponding display position.</remarks>
    protected void SetCaretPosition(int index, bool extend) => _editingState.MoveTo(Text, index, extend);

    /// <summary>Moves to the beginning or end of the current display line.</summary>
    /// <param name="end">Whether to move to the line end.</param>
    /// <param name="extend">Whether to extend the selection.</param>
    protected virtual void MoveToLineBoundary(bool end, bool extend) => MoveCaretTo(end ? Text.Length : 0, extend);

    /// <summary>Inserts typed text according to the line policy, treating each tab as one ordinary space.</summary>
    /// <param name="text">The typed text.</param>
    protected void InsertText(string text)
    {
        if (IsReadOnly)
            return;
        text = FilterInput(text).Replace('\t', ' ');
        if (text.Length == 0)
            return;
        CommitChange(_editingState.CreateInsert(Text, text, TextEditingState.InsertKind.Typing));
    }

    /// <summary>Gets whether the current blink phase displays the caret.</summary>
    /// <returns>Whether the caret blink phase is visible.</returns>
    protected bool IsCaretVisible() =>
        (Stopwatch.GetTimestamp() - _caretPhaseStart) / (Stopwatch.Frequency / 2) % 2 == 0;

    /// <inheritdoc />
    protected override void OnTextInput(TextInputEventArgs eventArgs)
    {
        base.OnTextInput(eventArgs);
        if (!IsFocused)
            return;
        eventArgs.Handled = true;
        InsertText(eventArgs.Text);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        if (!IsFocused)
            return;
        if (KeyBindings.TryHandle(this, eventArgs, KeyAction.Press))
            eventArgs.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnGotFocus(FocusChangedEventArgs eventArgs)
    {
        ResetCaretPhase();
        base.OnGotFocus(eventArgs);
    }

    /// <inheritdoc />
    protected override void OnLostFocus(FocusChangedEventArgs eventArgs)
    {
        _editingState.EndEditGroup();
        base.OnLostFocus(eventArgs);
    }

    private void OnTextChanged(string oldValue, string newValue)
    {
        var pendingChange = _pendingChange;
        _pendingChange = null;
        if (pendingChange is { } pending &&
            string.Equals(pending.ExpectedText, oldValue, StringComparison.Ordinal) &&
            string.Equals(pending.Text, newValue, StringComparison.Ordinal))
            _editingState.Apply(pending);
        else
            _editingState.SynchronizeExternalText(newValue);
        OnTextLayoutChanged();
        OnSelectionChanged();
    }

    private void MoveByTextElement(int direction, bool extend)
    {
        _editingState.MoveByTextElement(Text, direction, extend);
        OnSelectionChanged();
    }

    private void MoveByWord(int direction, bool extend)
    {
        _editingState.MoveByWord(Text, direction, extend);
        OnSelectionChanged();
    }

    private void Delete(int direction, bool byWord, TextEditingState.DeleteKind kind)
    {
        if (!IsReadOnly)
            CommitChange(_editingState.CreateDelete(Text, direction, byWord, kind));
    }

    private void CommitChange(TextEditingState.Change change)
    {
        if (!change.ChangesText)
        {
            _editingState.Apply(change);
            OnSelectionChanged();
            return;
        }

        _pendingChange = change;
        try
        {
            Text = change.Text;
        }
        finally
        {
            _pendingChange = null;
        }
    }

    private void VerifyEditingAccess() => Window?.VerifyTreeAccess();
    private void ResetCaretPhase() => _caretPhaseStart = Stopwatch.GetTimestamp();
}
