using System.Drawing;

namespace SoloUI.Controls;

/// <summary>Places one control in a <see cref="Grid"/> across several cells, or in a fixed cell.</summary>
/// <typeparam name="T">The type of the content control.</typeparam>
/// <remarks>The wrapper takes part in layout only: it paints nothing, takes no focus and passes hit testing to its content.</remarks>
public sealed class GridCell<T> : Control, IGridCell
    where T : Control
{
    private readonly ContentSlot<T> _slot;
    private int _columnSpan = 1;
    private int _rowSpan = 1;
    private int? _row;
    private int? _column;

    /// <summary>Creates an empty cell, which fills the cells it spans so its content aligns within them.</summary>
    public GridCell()
    {
        _slot = new ContentSlot<T>(this);
        HorizontalAlignment = Alignment.Stretch;
        VerticalAlignment = Alignment.Stretch;
    }

    /// <summary>Gets or sets the control the cell holds.</summary>
    /// <remarks>
    /// The content is the cell's one child, read from the tree, so content removed or disposed independently is simply
    /// gone. A rejected value changes nothing. A callback that sets the content again while a change runs wins: the cell
    /// ends with exactly the latest content, and every callback failure is reported afterwards, in order.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Set to a control that already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The cell or the control is disposed.</exception>
    public T? Content
    {
        get => _slot.Content;
        set => _slot.Set(value);
    }


    /// <summary>Gets the immutable design declarations for the cell's content and placement.</summary>
    public static new DesignTable<GridCell<T>> DesignInfo { get; } = DesignTable.Extend<GridCell<T>>(
            Control.DesignInfo, static () => new GridCell<T>())
        .Slot(nameof(Content), static control => control.Content, static (control, value) => control.Content = value)
        .Value(nameof(ColumnSpan), static cell => cell.ColumnSpan, static (cell, value) => cell.ColumnSpan = value,
            static (GridCell<T> cell, out int value) => (value = cell._columnSpan) != 1,
            static cell => cell.ColumnSpan = 1, CodeWriters.WholeNumber)
        .Value(nameof(RowSpan), static cell => cell.RowSpan, static (cell, value) => cell.RowSpan = value,
            static (GridCell<T> cell, out int value) => (value = cell._rowSpan) != 1,
            static cell => cell.RowSpan = 1, CodeWriters.WholeNumber)
        .Value(nameof(Column), static cell => cell.Column, static (cell, value) => cell.Column = value,
            static (GridCell<T> cell, out int? value) => (value = cell._column).HasValue,
            static cell => cell.Column = null, WriteIndex)
        .Value(nameof(Row), static cell => cell.Row, static (cell, value) => cell.Row = value,
            static (GridCell<T> cell, out int? value) => (value = cell._row).HasValue,
            static cell => cell.Row = null, WriteIndex)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private static string WriteIndex(DesignWriteContext context, int? value) =>
        value is { } index ? CodeWriters.WholeNumber(context, index) : "null";

    /// <summary>Gets or sets how many columns the cell spans, from 1; spans past the last column are cut there.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1.</exception>
    public int ColumnSpan
    {
        get => _columnSpan;
        set => SetPlacement(ref _columnSpan, Span(value));
    }

    /// <summary>Gets or sets how many rows the cell spans, from 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1.</exception>
    public int RowSpan
    {
        get => _rowSpan;
        set => SetPlacement(ref _rowSpan, Span(value));
    }

    /// <summary>Gets or sets the fixed row, from 0, or <see langword="null"/> to flow.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value.</exception>
    public int? Row
    {
        get => _row;
        set => SetPlacement(ref _row, Index(value));
    }

    /// <summary>Gets or sets the fixed column, from 0, or <see langword="null"/> to flow.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value.</exception>
    public int? Column
    {
        get => _column;
        set => SetPlacement(ref _column, Index(value));
    }

    internal override bool IsHitTarget => false;

    internal override bool IsPlainPainter => true;

    internal override bool HasWidthDependentHeight => Content is { Visible: true, HasWidthDependentAutoHeight: true };

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        ((IGridCell)this).HeightForCellWidth(width, measuredHeight, SettledAlignedHeight);

    float IGridCell.HeightForCellWidth(float width, float measuredHeight, ReadAlignedHeight aligned) =>
        Content is { } child ? ProjectedDesiredSize(new SizeF(width, aligned(child, 0, width, null))).Height : measuredHeight;

    Control? IGridCell.ContentControl => Content;

    private static int Span(int value) =>
        value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A span is at least 1.");

    private static int? Index(int? value) =>
        value is null or >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A row or column is from 0.");

    /// <summary>Measures the content.</summary>
    /// <param name="available">The room the grid offers the cell.</param>
    /// <returns>The content's desired size, or zero without content.</returns>
    protected override SizeF MeasureCore(SizeF available) => Content?.Measure(available) ?? SizeF.Empty;

    /// <summary>Arranges the content in the whole cell.</summary>
    /// <param name="size">The cell's size.</param>
    protected override void ArrangeCore(SizeF size) => Content?.Arrange(new RectangleF(PointF.Empty, size));
}

/// <summary>What a grid reads from a cell wrapper, whatever its content type.</summary>
internal interface IGridCell
{
    Control? ContentControl { get; }

    float HeightForCellWidth(float width, float measuredHeight, Control.ReadAlignedHeight aligned);

    int ColumnSpan { get; }

    int RowSpan { get; }

    int? Row { get; }

    int? Column { get; }
}
