using PanguEngine.Client.UI;
using PanguEngine.Collections;
using PanguEngine.ComponentModel;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;
using PanguEngine.UI.Templates;
using CursorShape = PanguEngine.Windowing.CursorShape;

namespace PanguEngine.Tests.UI;

[Collection(TextServicesCollection.Name)]
public sealed class ComboBoxTests
{
    [Fact]
    public void SelectionAndRowsUseIndependentTemplateRootsAndClicksCommitTheOriginalItem()
    {
        using var context = new TextTestContext();
        var first = new BusinessValue(1);
        var second = new BusinessValue(2);
        var box = new ComboBox<BusinessValue>
        {
            Width = 180,
            Height = 36,
            ItemsSource = new ObservableList<BusinessValue>([first, second]),
            Value = first,
            ItemTemplate = new FuncDataTemplate<BusinessValue>(item => new Button { Content = $"Row {item.Id}" })
        };
        using var scene = new Scene(box);
        var selected = Descendants(box).OfType<Button>().Single(button => Equals(button.Content, "Row 1"));
        scene.Click(Center(selected));
        scene.Frame();
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.NotSame(selected, CandidateAt(popup, 0).ContentRoot);
        var row = Assert.IsType<Button>(CandidateAt(popup, 1).ContentRoot);
        Assert.Equal("Row 2", row.Content);

        scene.Click(Center(row));
        scene.Frame();

        Assert.Same(second, box.Value);
        Assert.True(box.IsFocusWithin);
        Assert.False(popup.IsOpen);
        Assert.Contains(Descendants(box).OfType<Button>(), button => Equals(button.Content, "Row 2"));
    }

    [Fact]
    public void EditableTemplateFiltersFormattedTextAndKeepsTheDraftWhenTheTemplateChanges()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), filterOnInput: true);
        box.ValueFormatter = value => $"{value} Hz";
        box.ItemTemplate = new FuncDataTemplate<int?>(value => new Text { Content = $"Rate {value}" });
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        Assert.Equal("30 Hz", editor.SelectedText);
        scene.Type("20 h");
        scene.Frame();
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.Equal("Rate 120", Assert.IsType<Text>(CandidateAt(popup, 0).ContentRoot).Content);

        box.ItemTemplate = null;
        scene.Frame();
        Assert.Equal("120 Hz", Assert.IsType<Text>(CandidateAt(popup, 0).ContentRoot).Content);
        Assert.Equal("20 h", editor.Text);
        Assert.Equal(30, box.Value);
        scene.Key(Key.Escape);
        Assert.Equal("30 Hz", editor.Text);
    }

    [Fact]
    public void SwitchingModesKeepsFocusAndRestoresTheSelectedTemplate()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]));
        box.ItemTemplate = new FuncDataTemplate<int?>(value => new Text { Content = $"{value} Hz" });
        using var scene = new Scene(box);
        Assert.True(box.Focus());
        box.AllowCustom = true;
        scene.Frame();
        var editor = Assert.Single(Descendants(box).OfType<TextBox>());
        Assert.True(editor.IsFocused);
        Assert.Equal("30", editor.SelectedText);
        scene.Click(Center(editor));
        scene.Type("5");
        Assert.Equal("305", editor.Text);

        box.AllowCustom = false;
        scene.Frame();
        Assert.True(box.IsFocusWithin);
        Assert.Equal("30 Hz", Assert.Single(Descendants(box).OfType<Text>()).Content);
    }

    [Fact]
    public void PointerRefocusPlacesTheCaretInTheVisiblePartOfLongText()
    {
        using var context = new TextTestContext();
        var text = new string('W', 80);
        var box = new ComboBox<string> { Width = 180, Height = 32, AllowCustom = true, Value = text };
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Key(Key.Home);
        scene.Menu.ClearFocus();

        scene.Click(Center(editor));

        Assert.Equal(0, editor.SelectionLength);
        Assert.InRange(editor.CaretIndex, 1, text.Length / 2);
    }

    [Fact]
    public void ScrollingTemplatedCandidatesRecyclesWithTheOriginalValues()
    {
        using var context = new TextTestContext();
        var template = new RateTemplate();
        var box = new ComboBox<int?>
        {
            Width = 180,
            Height = 32,
            ItemsSource = new ObservableList<int?>(Enumerable.Range(1, 100).Select(value => (int?)value)),
            ItemTemplate = template
        };
        using var scene = new Scene(box);
        Assert.True(box.Focus());
        scene.Key(Key.Space);
        scene.Frame();
        scene.Key(Key.Up);
        scene.Frame();

        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.True(template.Reused);
        Assert.Equal("100", Assert.IsType<Text>(CandidateAt(popup, 99).ContentRoot).Content);
    }

    [Theory]
    [InlineData(false, "1")]
    [InlineData(true, "144")]
    public void BrowsingKeepsTheEditorFocusedAndClickingTheHighlightedRowCommits(
        bool allowCustom, string expectedText)
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120, 144]), filterOnInput: true,
            allowCustom: allowCustom);
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("1");
        scene.Key(Key.Down);
        scene.Key(Key.Down);
        scene.Frame();

        Assert.True(editor.IsFocused);
        Assert.Equal(expectedText, editor.Text);
        Assert.Equal(30, box.Value);
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        scene.Click(Center(CandidateAt(popup, 1)));

        Assert.Equal(144, box.Value);
        Assert.False(popup.IsOpen);
        Assert.True(editor.IsFocused);
    }

    [Fact]
    public void ReplacingSelectedTextWithIdenticalInputDiscardsThePreview()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([1, 2]), filterOnInput: true);
        box.Value = 1;
        using var scene = new Scene(box);
        scene.FocusEditor(box);
        scene.Key(Key.Down);
        scene.Edit("1");
        scene.Key(Key.Enter);
        Assert.Equal(1, box.Value);
    }

    [Fact]
    public void PastingFromAnEmptyClipboardDiscardsThePreview()
    {
        using var context = new TextTestContext();
        context.Clipboard.SetText(string.Empty);
        var box = CreateNumberBox(new ObservableList<int?>([1, 2]), filterOnInput: true);
        box.Value = 1;
        using var scene = new Scene(box);
        scene.FocusEditor(box);
        scene.Key(Key.Down);

        scene.Key(Key.V, KeyModifiers.Control);
        scene.Key(Key.Enter);

        Assert.Equal(1, box.Value);
    }

    [Fact]
    public void FilteringAndPreviewKeepTheCommittedCandidateSelected()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120, 144]), filterOnInput: true, allowCustom: true);
        box.Value = 120;
        using var scene = new Scene(box);
        scene.FocusEditor(box);
        scene.Key(Key.Down);
        scene.Frame();
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        var selected = CandidateAt(popup, 1);
        var preview = CandidateAt(popup, 2);
        Assert.True(selected.HasPseudoClass(PseudoClass.Selected));
        Assert.False(selected.HasPseudoClass(PseudoClass.Current));
        Assert.True(preview.HasPseudoClass(PseudoClass.Current));
        Assert.False(preview.HasPseudoClass(PseudoClass.Selected));

        scene.Edit("14");
        scene.Frame();
        Assert.False(CandidateAt(popup, 0).HasPseudoClass(PseudoClass.Selected));
        Assert.Equal(120, box.Value);
        scene.Edit("1");
        scene.Frame();
        Assert.True(CandidateAt(popup, 0).HasPseudoClass(PseudoClass.Selected));
        scene.Key(Key.Enter);
        Assert.Equal(1, box.Value);
    }

    [Theory]
    [InlineData(KeyModifiers.None)]
    [InlineData(KeyModifiers.Control)]
    [InlineData(KeyModifiers.Shift)]
    public void ClickingTheSelectedRowConfirmsItInsteadOfThePreview(KeyModifiers modifiers)
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Key(Key.Down);
        scene.Frame();
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.Equal("120", editor.Text);
        using var closing = popup.Subscribe(Window.IsOpenProperty, (_, _) => scene.Menu.ClearFocus());
        var changes = 0;
        using var changed = box.Subscribe(ComboBox<int?>.ValueProperty, (_, _) => changes++);

        scene.Click(Center(CandidateAt(popup, 0)), modifiers);

        Assert.False(popup.IsOpen);
        Assert.Equal(0, changes);
        Assert.Equal(30, box.Value);
        Assert.Equal("30", editor.Text);
    }

    [Fact]
    public void OutsidePressClearsThePreviewWhenFocusStaysInTheEditor()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([60, 144]), filterOnInput: true, allowCustom: true);
        box.Value = 60;
        using var scene = new Scene(new Canvas { Children = { box } });
        var editor = scene.FocusEditor(box);
        scene.Edit("14");
        scene.Key(Key.Down);
        scene.Frame();
        Assert.Equal("144", editor.Text);
        Assert.Equal(60, box.Value);

        scene.Click(new Point(380, 240));

        Assert.Empty(scene.Menu.OwnedWindows);
        Assert.True(editor.IsFocused);
        Assert.Equal(60, box.Value);
        Assert.Equal("14", editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal(14, box.Value);
    }

    [Theory]
    [InlineData(Key.Enter, 144)]
    [InlineData(Key.Escape, 60)]
    public void ExplicitPreviewActionsDoNotParseTheDraft(Key key, int expected)
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([60, 144]), filterOnInput: true, allowCustom: true);
        box.Value = 60;
        box.ValueParser = _ => throw new InvalidOperationException();
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("14");
        scene.Key(Key.Down);
        Assert.Equal("144", editor.Text);
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        using var changed = key == Key.Escape
            ? popup.Subscribe(Window.IsOpenProperty, (_, _) => scene.Menu.ClearFocus())
            : box.Subscribe(ComboBox<int?>.ValueProperty, (_, _) => scene.Menu.ClearFocus());

        scene.Key(key);

        Assert.False(popup.IsOpen);
        Assert.Equal(expected, box.Value);
        Assert.Equal(expected.ToString(), editor.Text);
    }

    [Fact]
    public void EnterParsesOnceWhenTheValueChangeMovesFocus()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), filterOnInput: true, allowCustom: true);
        var other = new Button();
        using var scene = new Scene(new StackPanel { Children = { box, other } });
        var parsed = new List<string>();
        box.ValueParser = text =>
        {
            parsed.Add(text);
            return int.Parse(text);
        };
        using var changed = box.Subscribe(ComboBox<int?>.ValueProperty, (_, _) => other.Focus());
        scene.FocusEditor(box);
        scene.Edit("12");
        scene.Frame();

        scene.Key(Key.Enter);

        Assert.Equal("12", Assert.Single(parsed));
        Assert.True(other.IsFocused);
        Assert.Equal(12, box.Value);
    }

    [Fact]
    public void FocusTransferDiscardsTheDraftAndPreview()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([60, 144]), filterOnInput: true, allowCustom: true);
        box.Value = 60;
        box.ValueParser = _ => throw new InvalidOperationException();
        var other = new Button();
        using var scene = new Scene(new StackPanel { Children = { box, other } });
        var editor = scene.FocusEditor(box);
        scene.Edit("14");
        scene.Key(Key.Down);
        Assert.Equal("144", editor.Text);
        Assert.Equal(60, box.Value);

        Assert.True(other.Focus());

        Assert.Empty(scene.Menu.OwnedWindows);
        Assert.Equal(60, box.Value);
        Assert.Equal("60", editor.Text);
    }

    [Fact]
    public void ClosingWithTheArrowDropsThePreviewButKeepsTheDraftForConfirmation()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 144]), filterOnInput: true, allowCustom: true);
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("14");
        scene.Key(Key.Down);
        scene.Frame();
        Assert.Equal("144", editor.Text);

        scene.Click(Center(Descendants(box).OfType<Button>().Single()));
        Assert.Empty(scene.Menu.OwnedWindows);
        Assert.Equal("14", editor.Text);
        Assert.Equal(30, box.Value);

        scene.Key(Key.Enter);
        Assert.Equal(14, box.Value);
        Assert.Empty(scene.Menu.OwnedWindows);
    }

    [Fact]
    public void LeavingCustomInputWithoutAPopupDiscardsTheDraft()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        using var scene = new Scene(new Canvas { Children = { box } });
        var editor = scene.FocusEditor(box);
        scene.Edit("75");
        Assert.Empty(scene.Menu.OwnedWindows);
        scene.Click(new Point(380, 240));

        Assert.False(editor.IsFocused);
        Assert.Equal(30, box.Value);
        Assert.Equal("30", editor.Text);
    }

    [Fact]
    public void ClickingOutsideAllWindowsDiscardsCustomInput()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        using var scene = new Scene(box);
        scene.Menu.FillSurface = false;
        scene.Menu.Width = 200;
        scene.Menu.Height = 60;
        scene.Frame();
        scene.FocusEditor(box);
        scene.Edit("75");
        scene.Click(new Point(380, 240));
        Assert.Null(UIToolkit.WindowManager.FocusedWindow);
        Assert.Equal(30, box.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HidingTheOwnerOrLosingHostFocusDiscardsThePendingEdit(bool hideOwner)
    {
        using var context = new TextTestContext();
        using var scene = new Scene(new Panel());
        var owner = new Window();
        owner.Show(scene.Menu);
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), filterOnInput: true, allowCustom: true);
        var child = new Window(box);
        child.Show(owner);
        scene.Frame();
        var editor = scene.FocusEditor(box);
        scene.Edit("12");
        scene.Key(Key.Down);
        Assert.Equal("120", editor.Text);

        if (hideOwner)
            owner.Hide();
        else
            UIToolkit.WindowManager.ProcessFocusChanged(false);

        Assert.False(editor.IsFocused);
        Assert.Empty(child.OwnedWindows);
        Assert.Equal(30, box.Value);
        Assert.Equal("30", editor.Text);
    }

    [Fact]
    public void CustomInputWithoutFilteringDoesNotOpenOrNarrowTheCandidates()
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        using var scene = new Scene(box);
        scene.FocusEditor(box);

        scene.Edit("75");
        Assert.Empty(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.Equal(30, box.Value);
        scene.Key(Key.Enter);
        Assert.Equal(75, box.Value);

        scene.Key(Key.Down);
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        scene.Edit("81");
        scene.Frame();
        scene.Click(Center(CandidateAt(popup, 1)));

        Assert.Equal(120, box.Value);
    }

    [Fact]
    public void EqualBindingEchoKeepsTheExactCandidateAndDoesNotWriteBackAgain()
    {
        using var context = new TextTestContext();
        var first = new BusinessValue(1);
        var chosen = new BusinessValue(1);
        var box = new ComboBox<BusinessValue>
        {
            Width = 180,
            Height = 32,
            ItemsSource = new ObservableList<BusinessValue>([first, chosen])
        };
        var source = new CopyingValueSource();
        box.BindTwoWay(ComboBox<BusinessValue>.ValueProperty, source, CopyingValueSource.ValueProperty);
        using var scene = new Scene(box);

        scene.FocusEditor(box);
        scene.Key(Key.Down);
        scene.Key(Key.Down);
        scene.Key(Key.Enter);

        Assert.Same(chosen, box.Value);
        Assert.Equal(chosen, source.Value);
        Assert.NotSame(chosen, source.Value);
        scene.Key(Key.Space);
        scene.Frame();
        var reopened = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.True(CandidateAt(reopened, 1).HasPseudoClass(PseudoClass.Selected));
        Assert.True(CandidateAt(reopened, 1).HasPseudoClass(PseudoClass.Current));
        scene.Click(new Point(380, 240));
        Assert.False(reopened.IsOpen);
        Assert.Same(chosen, box.Value);
        Assert.Equal(1, source.Writes);
    }

    [Fact]
    public void EditorCursorFollowsChangesToEditability()
    {
        using var context = new TextTestContext();
        var box = new ComboBox<string>();
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        Assert.Equal(CursorShape.Arrow, editor.Cursor);

        box.AllowCustom = true;
        scene.Frame();
        Assert.Equal(CursorShape.IBeam, editor.Cursor);

        box.AllowCustom = false;
        scene.Frame();
        Assert.Equal(CursorShape.Arrow, editor.Cursor);
    }

    [Fact]
    public void PopupUsesTheAnchorWidthAtEachOpeningEvenWithLongCandidates()
    {
        using var context = new TextTestContext();
        var box = new ComboBox<string>
        {
            Width = 180,
            Height = 32,
            ItemsSource = new ObservableList<string>([new string('W', 40)])
        };
        using var scene = new Scene(box);
        scene.FocusEditor(box);
        scene.Key(Key.Space);
        scene.Frame();
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.Equal(180d, popup.Bounds.Width);

        box.Width = 260;
        scene.Frame();
        Assert.Equal(260d, box.Bounds.Width);
        Assert.Equal(180d, popup.Bounds.Width);

        scene.Key(Key.Escape);
        Assert.False(popup.IsOpen);
        scene.Key(Key.Space);
        scene.Frame();

        var reopened = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        Assert.Equal(260d, reopened.Bounds.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstClickOnAnotherButtonInTheParentPopupDismissesOnlyTheCandidates(bool layOutCandidates)
    {
        using var context = new TextTestContext();
        var trigger = new Button { Width = 100, Height = 30 };
        using var scene = new Scene(new Canvas { Children = { trigger } });
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), filterOnInput: true, allowCustom: true);
        box.ValueParser = _ => throw new InvalidOperationException();
        var other = new Button { Width = 50, Height = 32 };
        Canvas.SetLeft(other, 170);
        var parent = new Popup
        {
            Content = new Canvas { Width = 230, Height = 40, Children = { box, other } },
            UseWindowBounds = true,
            OffsetX = 10,
            OffsetY = 35
        };
        parent.Show(trigger);
        scene.Frame();
        var editor = scene.FocusEditor(box);
        if (layOutCandidates)
        {
            scene.Edit("1");
            scene.Frame();
        }
        else
        {
            scene.Key(Key.Down);
        }

        var candidates = Assert.Single(parent.OwnedWindows.OfType<Popup>());
        if (layOutCandidates)
            Assert.Equal(parent.Bounds.Y + box.Bounds.Y + box.Bounds.Height, candidates.Bounds.Y);

        var clicks = new List<int?>();
        other.Click += (_, _) => clicks.Add(box.Value);
        scene.Click(Center(other));
        scene.Frame();

        Assert.Equal(30, Assert.Single(clicks));
        Assert.True(parent.IsOpen);
        Assert.False(candidates.IsOpen);
        Assert.Equal("30", editor.Text);
    }

    [Fact]
    public void ClearingTheSourceWhileArrangingACandidateRemovesTheRowAndKeepsTheDraft()
    {
        using var context = new TextTestContext();
        var source = new ObservableList<int?>([30, 120]);
        var box = CreateNumberBox(source, filterOnInput: true, allowCustom: true);
        box.ItemTemplate = new FuncDataTemplate<int?>(value =>
        {
            var label = new Text { Content = $"{value} Hz" };
            label.Subscribe(UIElement.BoundsProperty, (_, change) =>
            {
                if (change.NewValue.Width > 0)
                    source.Clear();
            });
            return label;
        });
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("12");
        scene.Key(Key.Down);
        var popup = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        scene.Frame();
        Assert.Empty(source);
        Assert.Empty(Descendants(popup.Content!).OfType<ItemContainer>());
        scene.Frame();
        Assert.False(popup.IsOpen);
        Assert.Equal("12", editor.Text);
        scene.Key(Key.Enter);
        Assert.Equal(12, box.Value);
    }

    [Fact]
    public void ClearingCandidatesFromABoundsNotificationKeepsTheDraftAvailableForCommit()
    {
        using var context = new TextTestContext();
        var source = new ObservableList<int?>([30, 120]);
        var box = CreateNumberBox(source, filterOnInput: true, allowCustom: true);
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("12");
        scene.Frame();
        var candidates = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        using var bounds = scene.Menu.Subscribe(Window.BoundsProperty, (_, _) => source.Clear());

        scene.Frame(410);
        scene.Frame(410);

        Assert.False(candidates.IsOpen);
        Assert.Equal("12", editor.Text);
        Assert.Equal(30, box.Value);
        scene.Key(Key.Enter);
        Assert.Equal(12, box.Value);
    }

    [Fact]
    public void ReplacingAPopupCanClearTheCandidatesBeforeKeyboardNavigation()
    {
        using var context = new TextTestContext();
        var source = new ObservableList<int?>([30, 120]);
        var box = CreateNumberBox(source, allowCustom: true);
        using var scene = new Scene(box);
        scene.FocusEditor(box);
        var previous = new Popup();
        previous.Show(scene.Menu);
        using var closing = previous.Subscribe(Window.IsOpenProperty, (_, _) => source.Clear());

        scene.Key(Key.Down);

        Assert.Empty(scene.Menu.OwnedWindows);
        Assert.Equal(30, box.Value);
    }

    [Fact]
    public void ClickingANonfocusableSiblingInAFocusedPopupDiscardsTheDraft()
    {
        using var context = new TextTestContext();
        using var scene = new Scene(new Panel());
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        var button = new Button { Focusable = false, Width = 60, Height = 32 };
        Canvas.SetLeft(button, 170);
        var popup = new Popup
        {
            Content = new Canvas { Width = 230, Height = 40, Children = { box, button } }
        };
        popup.Show(scene.Menu);
        scene.Frame();
        var editor = scene.FocusEditor(box);
        scene.Edit("75");
        var texts = new List<string>();
        button.Click += (_, _) => texts.Add(editor.Text);

        scene.Click(Center(button));

        Assert.Equal("30", Assert.Single(texts));
        Assert.Equal(30, box.Value);
        Assert.False(editor.IsFocused);
        Assert.True(popup.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReenablingAnUnfocusedAnchorDoesNotLeaveCandidatesClickable(bool duringLayout)
    {
        using var context = new TextTestContext();
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), allowCustom: true);
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        scene.Edit("75");
        scene.Key(Key.Up);
        scene.Frame();
        var candidates = Assert.Single(scene.Menu.OwnedWindows.OfType<Popup>());
        var candidatePoint = Center(CandidateAt(candidates, 1));
        if (duringLayout)
        {
            using var bounds = scene.Menu.Subscribe(Window.BoundsProperty, (_, _) =>
            {
                box.IsEnabled = false;
                box.IsEnabled = true;
            });
            scene.Frame(410);
            Assert.True(candidates.IsOpen);
            candidatePoint = Center(CandidateAt(candidates, 1));
        }
        else
        {
            box.IsEnabled = false;
            box.IsEnabled = true;
        }

        Assert.Equal(30, box.Value);
        scene.Click(candidatePoint);
        scene.Frame(410);

        Assert.False(editor.IsFocused);
        Assert.False(candidates.IsOpen);
        scene.FocusEditor(box);
        scene.Menu.ClearFocus();
        Assert.Equal(30, box.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingTheSelectedItemWithTheSameInstanceRefreshesItsLabelWithoutChangingValue(bool useTemplate)
    {
        using var context = new TextTestContext();
        var item = new RenamableValue { Name = "previous" };
        var source = new ObservableList<RenamableValue>([item]);
        var box = new ComboBox<RenamableValue>
            { ItemsSource = source, Value = item, ValueFormatter = value => value.Name };
        if (useTemplate)
            box.ItemTemplate = new FuncDataTemplate<RenamableValue>(value => new Text { Content = value.Name });
        using var scene = new Scene(box);
        var changes = 0;
        using var changed = box.Subscribe(ComboBox<RenamableValue>.ValueProperty, (_, _) => changes++);

        item.Name = "updated";
        source[0] = item;

        Assert.Same(item, box.Value);
        var displayed = useTemplate
            ? Assert.Single(Descendants(box).OfType<Text>()).Content
            : scene.FocusEditor(box).Text;
        Assert.Equal("updated", displayed);
        Assert.Equal(0, changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovingTheCurrentItemWritesOnlyTheFinalValueToTheBinding(bool selectFirst)
    {
        var items = new ObservableList<int?>([0, 60]);
        var box = new ComboBox<int?> { ItemsSource = items, SelectFirstWhenNoValue = selectFirst };
        var source = new NumberValueSource { Value = 60 };
        box.BindTwoWay(ComboBox<int?>.ValueProperty, source, NumberValueSource.ValueProperty);
        var values = new List<int?>();
        using var watch = source.Subscribe(NumberValueSource.ValueProperty, (_, change) => values.Add(change.NewValue));
        Assert.Equal(60, box.Value);

        items.Remove(60);

        int? expected = selectFirst ? 0 : null;
        Assert.Equal(expected, Assert.Single(values));
        Assert.Equal(expected, source.Value);
        Assert.Equal(selectFirst, box.HasValue);
    }

    [Fact]
    public void EscapeWithNoCandidatesCancelsEditingBeforeDismissingTheDialog()
    {
        using var context = new TextTestContext();
        using var scene = new Scene(new Panel());
        var box = CreateNumberBox(new ObservableList<int?>([30, 120]), filterOnInput: true, allowCustom: true);
        var dialog = new Dialog<int?> { Content = box };
        _ = dialog.ShowModal(scene.Menu);
        scene.Frame();
        var editor = scene.FocusEditor(box);
        scene.Edit("1");
        var candidates = Assert.Single(dialog.OwnedWindows.OfType<Popup>());
        scene.Edit("not a number");
        Assert.False(candidates.IsOpen);
        scene.Key(Key.Enter);
        Assert.Equal("not a number", editor.Text);
        Assert.Equal(30, box.Value);

        scene.Key(Key.Escape);
        scene.Key(Key.Escape, isRepeat: true);
        Assert.True(dialog.IsOpen);
        Assert.Equal("30", editor.Text);
        scene.Key(Key.Escape);
        Assert.False(dialog.IsOpen);
    }

    private static ComboBox<int?> CreateNumberBox(IReadOnlyObservableList<int?> source,
        bool filterOnInput = false, bool allowCustom = false) => new()
    {
        Width = 150,
        Height = 32,
        ItemsSource = source,
        FilterOnInput = filterOnInput,
        AllowCustom = allowCustom,
        Value = 30,
        ValueParser = static text => int.TryParse(text, out var value) ? value : null
    };

    private static ItemContainer CandidateAt(Popup popup, int index) =>
        Descendants(popup.Content!).OfType<ItemContainer>().Single(item => item.Index == index);

    private static IEnumerable<UIElement> Descendants(UIElement node)
    {
        if (node is not Container parent)
            yield break;

        foreach (var child in parent.ReadOnlyChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static Point Center(UIElement node)
    {
        var window = node.Window!;
        var output = window.OutputBounds!.Value;
        var bounds = node.Bounds;
        var center = node.LocalToWindow(new Point(bounds.Width / 2, bounds.Height / 2));
        return new Point(output.X + center.X * window.Scale, output.Y + center.Y * window.Scale);
    }

    private sealed class Scene : IDisposable
    {
        private readonly UIManager _ui = new();

        internal Scene(UIElement content)
        {
            Menu = new GameMenu(content);
            _ui.Open(Menu);
            Frame();
        }

        internal GameMenu Menu { get; }

        internal TextBox FocusEditor(UIElement box)
        {
            Assert.True(box.Focus());
            return Assert.IsType<TextBox>(_ui.Windows.FocusedWindow!.FocusedElement);
        }

        internal void Edit(string text)
        {
            Key(PanguEngine.Input.Key.A, KeyModifiers.Control);
            Type(text);
        }

        internal void Type(string text) => _ui.Windows.ProcessTextInput(text);

        internal void Key(Key key, KeyModifiers modifiers = KeyModifiers.None, bool isRepeat = false) =>
            _ui.Windows.ProcessKeyDown(key, modifiers, isRepeat);

        internal void Frame(double width = 400) => _ui.UpdateFrame(new Size(width, 260), 0);

        internal void Click(Point point, KeyModifiers modifiers = KeyModifiers.None)
        {
            _ui.Windows.ProcessPointerPressed(point, MouseButton.Left, modifiers);
            _ui.Windows.ProcessPointerReleased(point, MouseButton.Left, modifiers);
        }

        public void Dispose() => _ui.Destroy();
    }

    private sealed class RateTemplate : IRecyclingDataTemplate
    {
        internal bool Reused { get; private set; }

        public UIElement Build(object data) => new Text { Content = Assert.IsType<int>(data).ToString() };

        public UIElement Update(object data, UIElement root)
        {
            var text = Assert.IsType<Text>(root);
            Assert.Empty(text.Content);
            text.Content = Assert.IsType<int>(data).ToString();
            Reused = true;
            return text;
        }

        public void Clear(object data, UIElement root)
        {
            var text = Assert.IsType<Text>(root);
            Assert.Equal(Assert.IsType<int>(data).ToString(), text.Content);
            text.Content = string.Empty;
        }
    }

    [Fact]
    public void CustomModeRefreshesAnEqualReplacementWithoutPublishingAValueChange()
    {
        using var context = new TextTestContext();
        var first = new NamedOption(1, "previous");
        var replacement = new NamedOption(1, "updated");
        var source = new ObservableList<NamedOption>([first]);
        var box = new ComboBox<NamedOption>
        {
            AllowCustom = true, ItemsSource = source, Value = first, ValueFormatter = item => item.Label
        };
        using var scene = new Scene(box);
        var editor = scene.FocusEditor(box);
        var changes = 0;
        using var changed = box.Subscribe(ComboBox<NamedOption>.ValueProperty, (_, _) => changes++);

        source[0] = replacement;

        Assert.Same(replacement, box.Value);
        Assert.Equal("updated", editor.Text);
        Assert.Equal(0, changes);
    }

    private sealed record BusinessValue(int Id);

    private sealed record NamedOption(int Id, string Label)
    {
        public bool Equals(NamedOption? other) => Id == other?.Id;

        public override int GetHashCode() => Id;
    }

    private sealed class RenamableValue
    {
        internal string Name { get; set; } = string.Empty;
    }

    private sealed class CopyingValueSource : ObservableObject
    {
        internal static readonly DirectProperty<CopyingValueSource, BusinessValue?> ValueProperty =
            Property.RegisterDirect<CopyingValueSource, BusinessValue?>(nameof(Value),
                static source => source.Value, static (source, value) => source.Value = value);

        private BusinessValue? _value;

        internal int Writes { get; private set; }

        internal BusinessValue? Value
        {
            get => _value;
            set
            {
                Assert.InRange(++Writes, 1, 2);
                SetField(ValueProperty, ref _value, value is null ? null : new BusinessValue(value.Id));
            }
        }
    }

    private sealed class NumberValueSource : ObservableObject
    {
        internal static readonly Property<int?> ValueProperty =
            Property.Register<NumberValueSource, int?>(nameof(Value));

        internal int? Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }
}