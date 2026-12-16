using PanguEngine.Collections;
using PanguEngine.ComponentModel;
using PanguEngine.Input;
using PanguEngine.UI.Input;
using PanguEngine.UI.Styling;
using PanguEngine.UI.Templates;

namespace PanguEngine.UI.Controls;

/// <summary>Selects one item from a drop-down list and optionally accepts an entered value.</summary>
/// <typeparam name="T">A reference type or nullable value type. Null represents no committed value.</typeparam>
public sealed class ComboBox<T> : Control
{
    /// <summary>Identifies the source of available items.</summary>
    public static readonly DirectProperty<ComboBox<T>, IReadOnlyObservableList<T>?> ItemsSourceProperty =
        Property.RegisterDirect<ComboBox<T>, IReadOnlyObservableList<T>?>(nameof(ItemsSource),
            static box => box.ItemsSource, static (box, value) => box.ItemsSource = value,
            onChanged: static (box, _, value) => box.ChangeSource(value));

    /// <summary>Identifies the template used for candidates and the selection-only display.</summary>
    public static readonly DirectProperty<ComboBox<T>, IDataTemplate?> ItemTemplateProperty =
        Property.RegisterDirect<ComboBox<T>, IDataTemplate?>(nameof(ItemTemplate),
            static box => box.ItemTemplate, static (box, value) => box.ItemTemplate = value,
            onChanged: static (box, _, value) => box.OnItemTemplateChanged(value));

    /// <summary>Identifies the committed value used for binding.</summary>
    public static readonly DirectProperty<ComboBox<T>, T?> ValueProperty =
        Property.RegisterDirect<ComboBox<T>, T?>(nameof(Value),
            static box => box.Value, static (box, value) => box.Value = value,
            onChanged: static (box, oldValue, value) => box.OnValueChanged(oldValue, value),
            comparer: EqualityComparer<T?>.Default);

    /// <summary>Identifies whether a committed value is present.</summary>
    public static readonly DirectProperty<ComboBox<T>, bool> HasValueProperty =
        Property.RegisterDirect<ComboBox<T>, bool>(nameof(HasValue), static box => box.HasValue);

    /// <summary>Identifies whether text input opens and filters the candidate list.</summary>
    public static readonly Property<bool> FilterOnInputProperty =
        Property.Register<ComboBox<T>, bool>(nameof(FilterOnInput),
            onChanged: static (box, _, _) => box.OnEditorOptionsChanged());

    /// <summary>Identifies whether confirmed input can commit a value outside the source.</summary>
    public static readonly Property<bool> AllowCustomProperty =
        Property.Register<ComboBox<T>, bool>(nameof(AllowCustom),
            onChanged: static (box, _, allowCustom) =>
            {
                box.OnEditorOptionsChanged();
                if (!allowCustom)
                    box.Value = box._value;
            });

    /// <summary>Identifies whether the first available item is committed when there is no value.</summary>
    public static readonly Property<bool> SelectFirstWhenNoValueProperty =
        Property.Register<ComboBox<T>, bool>(nameof(SelectFirstWhenNoValue),
            onChanged: static (box, _, _) => box.Value = box.Value);

    /// <summary>Identifies the formatter used to display and search items.</summary>
    public static readonly Property<Func<T, string>> ValueFormatterProperty =
        Property.Register<ComboBox<T>, Func<T, string>>(nameof(ValueFormatter),
            static value => value?.ToString() ?? string.Empty,
            onChanged: static (box, _, _) => box.OnValueFormatterChanged());

    /// <summary>Identifies the parser used to confirm custom input.</summary>
    public static readonly Property<Func<string, T?>?> ValueParserProperty =
        Property.Register<ComboBox<T>, Func<string, T?>?>(nameof(ValueParser));

    private readonly DockPanel _main;
    private readonly TextBox _editor = new() { IsReadOnly = true };
    private readonly ListView<Candidate> _list = new() { Focusable = false };
    private readonly Popup _popup = new();
    private ContentControl? _selection;
    private IReadOnlyObservableList<T>? _source;
    private SourceSubscription? _sourceSubscription;
    private ObservableList<Candidate> _unfilteredCandidates = new();
    private ObservableList<Candidate> _candidates;
    private T? _value;
    private string? _draft;
    private bool _writingDisplay;

    private readonly record struct Candidate(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    static ComboBox() => CssRegistry.RegisterElement<ComboBox<T>>("ComboBox");

    /// <summary>Initializes an empty, selection-only combo box.</summary>
    /// <exception cref="NotSupportedException">The type cannot represent an absent value.</exception>
    public ComboBox()
    {
        if (default(T) is not null)
            throw new NotSupportedException("Combo box values must use a reference type or a nullable value type.");

        Focusable = true;
        _editor.Classes.Add("combo-box-editor");
        _editor.PropertyChanged += OnEditorPropertyChanged;
        _editor.TextInput += (_, _) => ClearPreviewForEditorInput();
        _editor.KeyDown += OnEditorKeyDown;
        _editor.GotFocus += (_, _) =>
        {
            if (CanEdit && !_editor.IsPressed)
                _editor.SelectAll();
        };
        _editor.PointerClicked += OnMainClicked;
        _editor.LostFocus += OnMainLostFocus;
        LostFocus += OnMainLostFocus;
        var arrow = new Path { IsHitTestVisible = false };
        arrow.Classes.Add("combo-box-arrow");
        var toggle = new Button { Focusable = false, Content = arrow };
        toggle.Classes.Add("combo-box-toggle");
        toggle.Click += (_, _) => TogglePopup();
        DockPanel.SetDock(toggle, Dock.Right);
        _main = new DockPanel { Children = { toggle, _editor } };
        _main.PointerClicked += OnMainClicked;
        Children.Add(_main);

        _candidates = _unfilteredCandidates;
        _list.Classes.Add("combo-box-list");
        _list.ItemsSource = _candidates;
        _list.PointerClicked += OnCandidateClicked;
        _popup.Content = _list;
        _popup.Subscribe(Window.IsOpenProperty, (_, change) =>
        {
            if (change.NewValue || _list.NavigationIndex < 0)
                return;

            _list.NavigationIndex = -1;
            if (AllowCustom)
                WriteEditorDisplay(_draft ?? FormatValue());
        });
    }

    /// <summary>Gets or sets the live source in its original order. Null entries are not selectable.</summary>
    public IReadOnlyObservableList<T>? ItemsSource
    {
        get => _source;
        set => SetField(ItemsSourceProperty, ref _source, value);
    }

    /// <summary>Gets or sets the display template for candidate values and the selection when editing is disabled.</summary>
    /// <remarks>
    /// The template receives the original non-null value. Candidate visuals are display-only and support
    /// <see cref="IRecyclingDataTemplate"/>. Editable text and filtering always use <see cref="ValueFormatter"/>.
    /// </remarks>
    public IDataTemplate? ItemTemplate
    {
        get;
        set => SetField(ItemTemplateProperty, ref field, value);
    }

    /// <summary>Gets or sets the committed value, or null when there is no value.</summary>
    /// <remarks>
    /// When <see cref="AllowCustom"/> is false, values outside the source are treated as absent.
    /// Values are compared using the default equality comparer for <typeparamref name="T"/>.
    /// </remarks>
    public T? Value
    {
        get => _value;
        set => SetField(ValueProperty, ref _value, ResolveValue(value));
    }

    /// <summary>Gets whether a value has been committed.</summary>
    public bool HasValue => _value is not null;

    /// <summary>Gets or sets whether text input opens and filters the candidate list.</summary>
    public bool FilterOnInput
    {
        get => GetValue(FilterOnInputProperty);
        set => SetValue(FilterOnInputProperty, value);
    }

    /// <summary>Gets or sets whether confirmed input can commit a value outside the source.</summary>
    public bool AllowCustom
    {
        get => GetValue(AllowCustomProperty);
        set => SetValue(AllowCustomProperty, value);
    }

    /// <summary>Gets or sets whether to commit the first selectable item when the current value is absent.</summary>
    /// <remarks>This uses the original source order, independently of search results.</remarks>
    public bool SelectFirstWhenNoValue
    {
        get => GetValue(SelectFirstWhenNoValueProperty);
        set => SetValue(SelectFirstWhenNoValueProperty, value);
    }

    /// <summary>Gets or sets the text used to display values and match search queries.</summary>
    public Func<T, string> ValueFormatter
    {
        get => GetValue(ValueFormatterProperty);
        set => SetValue(ValueFormatterProperty, value);
    }

    /// <summary>Gets or sets the parser for custom input confirmed with Enter.</summary>
    /// <remarks>
    /// A highlighted candidate is committed directly without parsing. A null result keeps the draft available for editing.
    /// A string combo box without a parser uses the single-line editor text directly.
    /// </remarks>
    public Func<string, T?>? ValueParser
    {
        get => GetValue(ValueParserProperty);
        set => SetValue(ValueParserProperty, value);
    }

    private bool CanEdit => FilterOnInput || AllowCustom;
    private bool HasPendingEdit => _draft is not null || _list.NavigationIndex >= 0;

    protected internal override UIElement GetFocusTarget() => _selection is null ? _editor : this;

    protected override void OnPointerWheel(PointerWheelEventArgs eventArgs)
    {
        base.OnPointerWheel(eventArgs);
        if (_popup.IsOpen)
            eventArgs.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        if (eventArgs.Handled || !IsFocusWithin ||
            (eventArgs.Key != Key.Escape && eventArgs.Modifiers != KeyModifiers.None))
            return;

        switch (eventArgs.Key)
        {
            case Key.Up:
            case Key.Down:
                MoveHighlight(eventArgs.Key == Key.Down ? 1 : -1);
                break;
            case Key.Enter:
                if (!eventArgs.IsRepeat)
                    Confirm();
                break;
            case Key.Space when !CanEdit && !_popup.IsOpen:
                if (!eventArgs.IsRepeat)
                    OpenPopup();
                break;
            case Key.Escape when _popup.IsOpen || HasPendingEdit:
                if (!eventArgs.IsRepeat)
                {
                    EndEdit();
                    if (_popup.IsOpen)
                        _popup.Close();
                }

                break;
            default:
                return;
        }

        eventArgs.Handled = true;
    }

    private void ChangeSource(IReadOnlyObservableList<T>? source)
    {
        _sourceSubscription?.Detach();
        _sourceSubscription = source is null ? null : new SourceSubscription(this, source);
        _sourceSubscription?.Attach();
        OnItemsChanged();
    }

    private void OnItemsChanged()
    {
        VerifyMutationAccess();
        var value = ResolveValue(_value, refreshFromSource: true);
        if (!SetField(ValueProperty, ref _value, value))
        {
            _value = value;
            if (_selection is not null && ReferenceEquals(_selection.Content, value))
                _selection.Content = null;
            RefreshCommittedDisplay();
        }

        RefreshSourceCandidates();
    }

    private T? ResolveValue(T? value, bool refreshFromSource = false)
    {
        var keepCustom = AllowCustom && value is not null;
        if (keepCustom && !refreshFromSource)
            return value;
        if (_source is not { } source)
            return keepCustom ? value : default;

        T? match = default;
        T? first = default;
        foreach (var candidate in source)
        {
            if (candidate is null)
                continue;
            first ??= candidate;
            if (value is null)
                break;
            if (ReferenceEquals(candidate, value))
                return candidate;
            if (match is null && ValueProperty.ValuesEqual(candidate, value))
                match = candidate;
        }

        if (match is not null)
            return match;
        if (keepCustom)
            return value;
        return SelectFirstWhenNoValue ? first : default;
    }

    private string FormatValue() => _value is { } value ? ValueFormatter(value) : string.Empty;

    private void OnValueChanged(T? oldValue, T? value)
    {
        if (_popup.IsOpen)
            SynchronizeSelection();
        RefreshCommittedDisplay();
        if (oldValue is null != value is null)
            RaisePropertyChanged(HasValueProperty, oldValue is not null, value is not null);
    }

    private void RefreshCommittedDisplay()
    {
        if (_selection is not null)
            _selection.Content = _value;
        else if (_draft is null && (!AllowCustom || _list.NavigationIndex < 0))
            WriteEditorDisplay(FormatValue());
    }

    private void WriteEditorDisplay(string text)
    {
        _writingDisplay = true;
        try
        {
            _editor.Text = text;
        }
        finally
        {
            _writingDisplay = false;
        }
    }

    private void OnItemTemplateChanged(IDataTemplate? template)
    {
        _list.ItemTemplate = template switch
        {
            null => null,
            IRecyclingDataTemplate recycling => new RecyclingCandidateTemplate(recycling),
            var display => new FuncDataTemplate<Candidate>(item => DisplayOnly(display.Build(item.Value!)))
        };
        UpdateMainContent();
    }

    private void UpdateMainContent()
    {
        if (!CanEdit && ItemTemplate is { } template)
        {
            if (_selection is not null)
            {
                _selection.ContentTemplate = template;
                return;
            }

            _selection = new ContentControl
            {
                IsHitTestVisible = false,
                ClipToBounds = true,
                ContentTemplate = template,
                Content = _value
            };
            _selection.Classes.Add("combo-box-selection");
            if (_editor.IsFocused)
                Focus();
            _main.Children[^1] = _selection;
        }
        else if (_selection is not null)
        {
            _selection = null;
            _main.Children[^1] = _editor;
            WriteEditorDisplay(FormatValue());
            if (IsFocused)
                _editor.Focus();
        }
    }

    private void OnEditorOptionsChanged()
    {
        _editor.IsReadOnly = !CanEdit;
        UpdateMainContent();
        EndEdit();
    }

    private void OnValueFormatterChanged()
    {
        if (_selection is null)
            RefreshCommittedDisplay();
        RefreshSourceCandidates();
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (args is { Key: Key.V, Modifiers: KeyModifiers.Control } or
            { Key: Key.Insert, Modifiers: KeyModifiers.Shift })
            ClearPreviewForEditorInput();
    }

    private void ClearPreviewForEditorInput()
    {
        if (!CanEdit || _list.NavigationIndex < 0)
            return;

        _draft = _editor.Text;
        _list.NavigationIndex = -1;
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_writingDisplay || !ReferenceEquals(args.Property, TextInputBase.TextProperty))
            return;

        _draft = _editor.Text;
        _list.NavigationIndex = -1;
        if (FilterOnInput)
        {
            RefreshCandidates();
            OpenPopup();
        }
    }

    private void OnMainClicked(object? sender, PointerButtonEventArgs args)
    {
        if (!args.Handled && args.Button == MouseButton.Left && !CanEdit)
        {
            args.Handled = true;
            TogglePopup();
        }
    }

    private void OnCandidateClicked(object? sender, PointerButtonEventArgs args)
    {
        if (args.Handled)
            return;

        var index = _list.GetClickedIndex(args);
        if (index < 0)
            return;

        args.Handled = true;
        if (_popup.IsOpen && IsFocusWithin)
            Commit(_candidates[index].Value);
    }

    private void OnMainLostFocus(object? sender, FocusChangedEventArgs args)
    {
        if (IsFocusWithin)
            return;

        if (HasPendingEdit)
            EndEdit();
        if (!_popup.IsOpen)
            return;

        if (UIToolkit.WindowManager.CanChangeWindows)
            _popup.Close();
        else
            UIToolkit.Post(CloseUnfocusedPopup);
    }

    private void CloseUnfocusedPopup()
    {
        if (_popup.IsOpen && !IsFocusWithin)
            _popup.Close();
    }

    private void RefreshSourceCandidates()
    {
        _unfilteredCandidates = new ObservableList<Candidate>(GetSourceCandidates());
        RefreshCandidates();
    }

    private IEnumerable<Candidate> GetSourceCandidates()
    {
        if (_source is not { } source)
            yield break;

        var format = ValueFormatter;
        foreach (var value in source)
        {
            if (value is not null)
                yield return new Candidate(value, format(value));
        }
    }

    private void RefreshCandidates()
    {
        if (AllowCustom && _list.NavigationIndex >= 0)
            WriteEditorDisplay(_draft ?? FormatValue());

        var query = FilterOnInput ? _draft ?? string.Empty : string.Empty;
        _candidates = query.Length == 0
            ? _unfilteredCandidates
            : new ObservableList<Candidate>(_unfilteredCandidates.Where(candidate =>
                candidate.Label.Contains(query, StringComparison.OrdinalIgnoreCase)));
        _list.ItemsSource = _candidates;
        if (_popup.IsOpen)
            SynchronizeSelection();
        if (ShouldCloseEmptyPopup)
        {
            if (UIToolkit.WindowManager.CanChangeWindows)
                _popup.Close();
            else
                UIToolkit.Post(CloseEmptyPopup);
        }
    }

    private bool ShouldCloseEmptyPopup => _popup.IsOpen && _candidates.Count == 0 && AllowCustom;

    private void CloseEmptyPopup()
    {
        if (ShouldCloseEmptyPopup)
            _popup.Close();
    }

    private void OpenPopup()
    {
        if (_popup.IsOpen || _candidates.Count == 0 || !IsFocusWithin)
            return;

        _popup.Width = Bounds.Width;
        _popup.Show(this);
        if (!IsFocusWithin || ShouldCloseEmptyPopup)
        {
            _popup.Close();
            return;
        }

        var selected = SynchronizeSelection();
        if (_draft is null && selected >= 0)
            Highlight(selected);
    }

    private int SynchronizeSelection()
    {
        var match = FindValueIndex();
        if (match < 0)
            _list.Selection.Clear();
        else if (!_list.Selection.IsSelected(match))
            _list.Selection.SelectOnly(match);
        return match;
    }

    private int FindValueIndex()
    {
        if (_value is not { } value)
            return -1;

        var match = -1;
        for (var index = 0; index < _candidates.Count; index++)
        {
            var candidate = _candidates[index].Value;
            if (!typeof(T).IsValueType && ReferenceEquals(candidate, value))
                return index;
            if (match < 0 && ValueProperty.ValuesEqual(candidate, value))
            {
                if (typeof(T).IsValueType)
                    return index;
                match = index;
            }
        }

        return match;
    }

    private void TogglePopup()
    {
        if (_popup.IsOpen)
            _popup.Close();
        else
            OpenPopup();
    }

    private void MoveHighlight(int direction)
    {
        OpenPopup();
        if (!_popup.IsOpen || _candidates.Count == 0)
            return;

        var index = _list.NavigationIndex;
        var next = Math.Clamp(index + direction, 0, _candidates.Count - 1);
        if (index < 0 && direction < 0)
            next = _candidates.Count - 1;
        Highlight(next);
        if (AllowCustom)
            WriteEditorDisplay(_candidates[next].Label);
    }

    private void Highlight(int index)
    {
        _list.NavigationIndex = index;
        _list.ScrollIntoView(index);
    }

    private void Confirm()
    {
        if (!_popup.IsOpen && _list.NavigationIndex < 0 && (!AllowCustom || _draft is null))
        {
            OpenPopup();
            return;
        }

        if (GetConfirmationValue() is { } value)
            Commit(value);
    }

    private T? GetConfirmationValue()
    {
        var index = _list.NavigationIndex;
        if (index >= 0)
            return _candidates[index].Value;
        if (!AllowCustom || _draft is not { } draft)
            return default;
        if (ValueParser is { } parse)
            return parse(draft);
        return typeof(T) == typeof(string) ? (T)(object)draft : default;
    }

    private void Commit(T value)
    {
        EndEdit(value);
        if (_popup.IsOpen)
            _popup.Close();
    }

    /// <summary>Ends editing, accepting a non-null value or restoring the last committed value.</summary>
    private void EndEdit(T? value = default)
    {
        _draft = null;
        _list.NavigationIndex = -1;
        if (value is not null)
        {
            var resolved = ResolveValue(value);
            if (!SetField(ValueProperty, ref _value, resolved))
            {
                _value = resolved;
                if (_popup.IsOpen)
                    SynchronizeSelection();
                _selection?.Content = resolved;
            }
        }

        if (_selection is null)
            WriteEditorDisplay(FormatValue());
        if (!ReferenceEquals(_candidates, _unfilteredCandidates))
            RefreshCandidates();
    }

    private static UIElement? DisplayOnly(UIElement? root)
    {
        root?.IsHitTestVisible = false;
        return root;
    }

    private sealed class RecyclingCandidateTemplate(IRecyclingDataTemplate template) : IRecyclingDataTemplate
    {
        public UIElement? Build(object data) => DisplayOnly(template.Build(((Candidate)data).Value!));

        public UIElement? Update(object data, UIElement root) =>
            DisplayOnly(template.Update(((Candidate)data).Value!, root));

        public void Clear(object data, UIElement root) => template.Clear(((Candidate)data).Value!, root);
    }

    private sealed class SourceSubscription(ComboBox<T> box, IReadOnlyObservableList<T> source)
    {
        private readonly WeakReference<ComboBox<T>> _box = new(box);

        internal void Attach() => source.Changed += OnChanged;

        internal void Detach() => source.Changed -= OnChanged;

        private void OnChanged(object? sender, ListChangedEventArgs<T> args)
        {
            if (!_box.TryGetTarget(out var owner))
            {
                Detach();
                return;
            }

            if (ReferenceEquals(owner._sourceSubscription, this))
                owner.OnItemsChanged();
        }
    }
}