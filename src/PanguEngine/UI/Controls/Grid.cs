using System.Globalization;
using PanguEngine.ComponentModel;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>Arranges child elements in explicitly assigned rows and columns.</summary>
/// <remarks>
/// Empty definitions represent one proportional track. Unassigned children share the first cell.
/// Measurement resolves columns before measuring row content at the resulting widths.
/// </remarks>
public sealed class Grid : Panel
{
    /// <summary>Identifies the <see cref="RowDefinitions"/> property.</summary>
    public static readonly Property<GridDefinitions> RowDefinitionsProperty =
        Property.Register<Grid, GridDefinitions>(nameof(RowDefinitions), GridDefinitions.Empty,
            onChanged: static (node, _, _) => node.InvalidateMeasure());

    /// <summary>Identifies the <see cref="ColumnDefinitions"/> property.</summary>
    public static readonly Property<GridDefinitions> ColumnDefinitionsProperty =
        Property.Register<Grid, GridDefinitions>(nameof(ColumnDefinitions), GridDefinitions.Empty,
            onChanged: static (node, _, _) => node.InvalidateMeasure());

    /// <summary>Identifies the <see cref="RowSpacing"/> property.</summary>
    public static readonly StyleProperty<double, Length> RowSpacingProperty =
        StyleProperty.RegisterLength<Grid>(nameof(RowSpacing),
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: IsFiniteNonNegative,
            validationMessage: "Row spacing must be finite and non-negative.", cssName: "row-spacing");

    /// <summary>Identifies the <see cref="ColumnSpacing"/> property.</summary>
    public static readonly StyleProperty<double, Length> ColumnSpacingProperty =
        StyleProperty.RegisterLength<Grid>(nameof(ColumnSpacing),
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: IsFiniteNonNegative,
            validationMessage: "Column spacing must be finite and non-negative.", cssName: "column-spacing");

    /// <summary>Identifies the attached zero-based row index property.</summary>
    public static readonly Property<int> RowProperty =
        Property.RegisterAttached<Grid, UIElement, int>("Row",
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: static value => value >= 0,
            validationMessage: "A grid row index cannot be negative.");

    /// <summary>Identifies the attached zero-based column index property.</summary>
    public static readonly Property<int> ColumnProperty =
        Property.RegisterAttached<Grid, UIElement, int>("Column",
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: static value => value >= 0,
            validationMessage: "A grid column index cannot be negative.");

    /// <summary>Identifies the attached row span property.</summary>
    public static readonly Property<int> RowSpanProperty =
        Property.RegisterAttached<Grid, UIElement, int>("RowSpan", 1,
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: static value => value >= 1,
            validationMessage: "A grid row span must be at least one.");

    /// <summary>Identifies the attached column span property.</summary>
    public static readonly Property<int> ColumnSpanProperty =
        Property.RegisterAttached<Grid, UIElement, int>("ColumnSpan", 1,
            onChanged: static (node, _, _) => node.InvalidateMeasure(), validate: static value => value >= 1,
            validationMessage: "A grid column span must be at least one.");

    private GridAxis _columns = null!;
    private GridAxis _rows = null!;

    static Grid()
    {
        CssRegistry.RegisterElement<Grid>("Grid");
        CssRegistry.RegisterProperty<Grid, GridDefinitions>("row-definitions", RowDefinitionsProperty,
            GridDefinitions.Parse);
        CssRegistry.RegisterProperty<Grid, GridDefinitions>("column-definitions", ColumnDefinitionsProperty,
            GridDefinitions.Parse);
        CssRegistry.RegisterProperty<UIElement, int>("grid-row", RowProperty, ParseIndex);
        CssRegistry.RegisterProperty<UIElement, int>("grid-column", ColumnProperty, ParseIndex);
        CssRegistry.RegisterProperty<UIElement, int>("grid-row-span", RowSpanProperty, ParseIndex);
        CssRegistry.RegisterProperty<UIElement, int>("grid-column-span", ColumnSpanProperty, ParseIndex);
    }

    /// <summary>Gets or sets the immutable row definitions; an empty sequence represents one star row.</summary>
    public GridDefinitions RowDefinitions
    {
        get => GetValue(RowDefinitionsProperty);
        set => SetValue(RowDefinitionsProperty, value);
    }

    /// <summary>Gets or sets the immutable column definitions; an empty sequence represents one star column.</summary>
    public GridDefinitions ColumnDefinitions
    {
        get => GetValue(ColumnDefinitionsProperty);
        set => SetValue(ColumnDefinitionsProperty, value);
    }

    /// <summary>Gets or sets the finite non-negative distance between rows in logical pixels.</summary>
    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>Gets or sets the finite non-negative distance between columns in logical pixels.</summary>
    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    /// <summary>Gets the attached zero-based row index.</summary>
    /// <param name="node">The child element.</param>
    /// <returns>The assigned row index.</returns>
    public static int GetRow(UIElement node) => node.GetValue(RowProperty);

    /// <summary>Sets the attached zero-based row index.</summary>
    /// <param name="node">The child element.</param>
    /// <param name="value">The non-negative row index.</param>
    public static void SetRow(UIElement node, int value) => node.SetValue(RowProperty, value);

    /// <summary>Gets the attached zero-based column index.</summary>
    /// <param name="node">The child element.</param>
    /// <returns>The assigned column index.</returns>
    public static int GetColumn(UIElement node) => node.GetValue(ColumnProperty);

    /// <summary>Sets the attached zero-based column index.</summary>
    /// <param name="node">The child element.</param>
    /// <param name="value">The non-negative column index.</param>
    public static void SetColumn(UIElement node, int value) => node.SetValue(ColumnProperty, value);

    /// <summary>Gets the number of rows spanned by an element.</summary>
    /// <param name="node">The child element.</param>
    /// <returns>The assigned row span.</returns>
    public static int GetRowSpan(UIElement node) => node.GetValue(RowSpanProperty);

    /// <summary>Sets the number of rows spanned by an element.</summary>
    /// <param name="node">The child element.</param>
    /// <param name="value">The row span, at least one.</param>
    public static void SetRowSpan(UIElement node, int value) => node.SetValue(RowSpanProperty, value);

    /// <summary>Gets the number of columns spanned by an element.</summary>
    /// <param name="node">The child element.</param>
    /// <returns>The assigned column span.</returns>
    public static int GetColumnSpan(UIElement node) => node.GetValue(ColumnSpanProperty);

    /// <summary>Sets the number of columns spanned by an element.</summary>
    /// <param name="node">The child element.</param>
    /// <param name="value">The column span, at least one.</param>
    public static void SetColumnSpan(UIElement node, int value) => node.SetValue(ColumnSpanProperty, value);

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        var window = Window;
        var round = window?.UseLayoutRounding ?? true;
        var scale = window?.Scale ?? 1;
        var columnSpacing = round ? LayoutHelper.RoundLayoutValue(ColumnSpacing, scale) : ColumnSpacing;
        var rowSpacing = round ? LayoutHelper.RoundLayoutValue(RowSpacing, scale) : RowSpacing;
        var columns = new GridAxis(ColumnDefinitions, columnSpacing);
        var rows = new GridAxis(RowDefinitions, rowSpacing);
        var cells = GetCells(columns, rows);
        columns.Allocate(availableSize.Width, ContentReference.Width, round, scale);
        rows.Allocate(availableSize.Height, ContentReference.Height, round, scale);

        Discover(columns, horizontal: true, availableSize.Width, ContentReference.Width);
        Discover(rows, horizontal: false, availableSize.Height, ContentReference.Height);

        foreach (var cell in cells)
            cell.Node.Measure(new Size(columns.GetExtent(cell.Column, cell.ColumnSpan),
                rows.GetExtent(cell.Row, cell.RowSpan)), GetReference(columns, rows, cell));

        var result = new Size(columns.DesiredExtent, rows.DesiredExtent);
        _columns = columns;
        _rows = rows;
        return result;

        void Discover(GridAxis axis, bool horizontal, double available, double reference)
        {
            var deferAllocated = axis.HasAutomaticTracks && double.IsFinite(reference);
            var ordered = cells.OrderBy(cell => horizontal ? cell.ColumnSpan : cell.RowSpan).ToArray();
            if (deferAllocated)
            {
                foreach (var cell in cells)
                    if (!IsAllocated(cell))
                        MeasureCell(cell);
                foreach (var cell in ordered)
                    if (!IsAllocated(cell))
                        AddRequirement(cell);
                axis.Allocate(available, reference, round, scale);
                axis.ResetRequirements();
            }

            foreach (var cell in cells)
            {
                if (!deferAllocated || IsAllocated(cell))
                    MeasureCell(cell);
            }

            foreach (var cell in ordered)
                AddRequirement(cell);
            axis.Allocate(available, reference, round, scale);

            bool IsAllocated(Cell cell) => double.IsFinite(horizontal
                ? columns.GetReference(cell.Column, cell.ColumnSpan)
                : rows.GetReference(cell.Row, cell.RowSpan));

            void MeasureCell(Cell cell)
            {
                var constraint = new Size(horizontal
                        ? columns.GetDiscoveryConstraint(cell.Column, cell.ColumnSpan, false)
                        : columns.GetExtent(cell.Column, cell.ColumnSpan),
                    rows.GetDiscoveryConstraint(cell.Row, cell.RowSpan, true));
                cell.Node.Measure(constraint, GetReference(columns, rows, cell));
            }

            void AddRequirement(Cell cell)
            {
                if (cell.Node.Visibility != Visibility.Collapsed)
                    axis.AddRequirement(horizontal ? cell.Column : cell.Row,
                        horizontal ? cell.ColumnSpan : cell.RowSpan,
                        horizontal ? cell.Node.DesiredSize.Width : cell.Node.DesiredSize.Height);
            }
        }
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        var window = Window;
        var round = window?.UseLayoutRounding ?? true;
        var scale = window?.Scale ?? 1;
        _columns.Allocate(contentBounds.Width, ContentReference.Width, round, scale);
        _rows.Allocate(contentBounds.Height, ContentReference.Height, round, scale);
        foreach (var cell in GetCells(_columns, _rows))
        {
            if (cell.Node.Visibility == Visibility.Collapsed)
            {
                cell.Node.Arrange(Rect.Zero);
                continue;
            }

            var (x, width) = _columns.GetSlot(cell.Column, cell.ColumnSpan, contentBounds.X);
            var (y, height) = _rows.GetSlot(cell.Row, cell.RowSpan, contentBounds.Y);
            cell.Node.ArrangeAllocated(new Rect(x, y, width, height), GetReference(_columns, _rows, cell));
        }
    }

    private static Size GetReference(GridAxis columns, GridAxis rows, Cell cell) => new(
        columns.GetReference(cell.Column, cell.ColumnSpan), rows.GetReference(cell.Row, cell.RowSpan));

    private Cell[] GetCells(GridAxis columns, GridAxis rows) => Children.Select(node =>
    {
        var (column, columnSpan) = columns.GetRange(GetColumn(node), GetColumnSpan(node));
        var (row, rowSpan) = rows.GetRange(GetRow(node), GetRowSpan(node));
        return new Cell(node, column, columnSpan, row, rowSpan);
    }).ToArray();

    private static int ParseIndex(string value)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var result))
            throw new FormatException($"Grid index or span '{value}' must be a unitless integer.");
        return result;
    }

    private readonly record struct Cell(UIElement Node, int Column, int ColumnSpan, int Row, int RowSpan);
}