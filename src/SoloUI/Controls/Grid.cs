using System.Drawing;
using SoloUI.Visuals;
using System.Text;

namespace SoloUI.Controls;

// Design: Grid.
// Look: Invisible except separators: when enabled they are 1 px Border lines between rows or columns, centred in the
//   gap and never doubled at the outer edges. SPECIFICATION.md wins on any conflict; sizes are logical units, colours
//   are theme roles.
/// <summary>A container that flows its children into columns, row by row, with optional separator lines.</summary>
/// <remarks>
/// <para>
/// Children fill <see cref="Columns"/> columns left to right, then the next row, adding rows as needed, so a two-column form
/// of labels and fields needs no row or column numbers. Wrap a child in <see cref="GridCell{T}"/> to span cells or to fix
/// its cell; fixed cells are placed first and the others flow around them.
/// </para>
/// <para>
/// Columns without an entry in <see cref="ColumnWidths"/> share the remaining width equally; rows without an entry in
/// <see cref="RowHeights"/> fit their content.
/// </para>
/// </remarks>
public partial class Grid : Control
{
    private readonly ControlCollection _controls;
    private readonly GridLayout _layout = new();
    private GridLayout? _responsiveLayout;
    private int _columns = 1;
    private IReadOnlyList<GridLength> _columnWidths = [];
    private IReadOnlyList<GridLength> _rowHeights = [];
    private GridSeparators _separators;
    private PreparedRectangles? _separatorPart;
    private bool _arrangedTracksValid;

    private int _arrangedTrackVersion;

    internal int ArrangedTrackVersion => _arrangedTrackVersion;
    internal bool HasArrangedTracks => _arrangedTracksValid;
    internal ReadOnlySpan<float> ArrangedColumns => _arrangedTracksValid ? _layout.Columns : [];
    internal ReadOnlySpan<float> ArrangedRows => _arrangedTracksValid ? _layout.Rows : [];

    internal GridToolboxSlot? ReadToolboxSlot(Point? pointer, Predicate<GridToolboxSlot>? permits = null)
    {
        if (!CanReadToolboxSlots() || Surface is not { } surface) { return null; }
        var clip = WindowFrame.ClipOf(this);
        if (clip.Width <= 0 || clip.Height <= 0) { return null; }
        var origin = new PointF(Padding.Left, Padding.Top);
        if (pointer is { } pixel)
        {
            if (!clip.Contains(pixel)) { return null; }
            int row = TrackAt(ArrangedRows, pixel.Y - PhysicalBounds.Y, origin.Y, surface.Scale);
            int column = TrackAt(ArrangedColumns, pixel.X - PhysicalBounds.X, origin.X, surface.Scale);
            var slot = ReadVacancy(row, column, clip, origin);
            return slot is { } found && (permits is null || permits(found)) ? found : null;
        }
        for (int row = 0; row < ArrangedRows.Length; row++)
        {
            for (int column = 0; column < ArrangedColumns.Length; column++)
            {
                if (ReadVacancy(row, column, clip, origin) is { } slot && (permits is null || permits(slot))) { return slot; }
            }
        }
        return null;
    }

    internal GridToolboxSlot? ReadToolboxSlot(int row, int column) => CanReadToolboxSlots()
        ? ReadVacancy(row, column, WindowFrame.ClipOf(this), new(Padding.Left, Padding.Top)) : null;

    private bool CanReadToolboxSlots() => GetType() == typeof(Grid) && _arrangedTracksValid && !IsMeasureDirty && !IsLayoutDirty &&
        HasExactDesignMoveOrigin && Surface is not null;

    private int TrackAt(ReadOnlySpan<float> tracks, int pixel, float origin, float scale)
    {
        float offset = 0;
        for (int track = 0; track < tracks.Length; track++)
        {
            float start = origin + Outer + offset;
            if (pixel < LayoutRounding.PhysicalEdge(start, scale)) { break; }
            if (pixel < LayoutRounding.PhysicalEdge(start + tracks[track], scale)) { return track; }
            offset += tracks[track] + Gap;
        }
        return -1;
    }

    private GridToolboxSlot? ReadVacancy(int row, int column, Rectangle clip, PointF origin)
    {
        if ((uint)row >= (uint)ArrangedRows.Length || (uint)column >= (uint)ArrangedColumns.Length ||
            !_layout.IsVacant(row, column)) { return null; }
        var bounds = ProjectChildDeviceBounds(_layout.CellBounds(new(null, row, column, 1, 1), Gap, Outer, origin));
        var visible = Rectangle.Intersect(clip, bounds);
        return visible.Width > 0 && visible.Height > 0 ? new(row, column, bounds, visible, _arrangedTrackVersion) : null;
    }

    internal bool MatchesToolboxSlot(GridCell<Control> cell, GridToolboxSlot slot) =>
        _arrangedTracksValid && !IsLayoutDirty && !IsMeasureDirty && cell.Parent == this && cell.PhysicalBounds == slot.Bounds &&
        Rectangle.Intersect(WindowFrame.ClipOf(this), cell.PhysicalBounds) == slot.Clip &&
        ReadArrangedPlacement(cell) == new GridCellPlacement(_arrangedTrackVersion, cell.Attachment, slot.Row, slot.Column, 1, 1);

    /// <summary>Creates an empty one-column grid.</summary>
    public Grid() => _controls = new ControlCollection(this);

    /// <summary>Gets the grid's children, in flow order.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several children at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }


    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<Grid> DesignInfo { get; } = DesignTable.Extend<Grid>(
            Control.DesignInfo, static () => new Grid())
        .Collection<Control>(nameof(Controls), static control => control.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
        .Value(nameof(Columns), static grid => grid.Columns, static (grid, value) => grid.Columns = value,
            static (Grid grid, out int value) => (value = grid._columns) != 1,
            static grid => grid.Columns = 1, CodeWriters.WholeNumber)
        .Value(nameof(ColumnWidths), static grid => grid.ColumnWidths, static (grid, value) => grid.ColumnWidths = value,
            static (Grid grid, out IReadOnlyList<GridLength> value) => (value = grid._columnWidths).Count != 0,
            static grid => grid.ColumnWidths = [], WriteTracks)
        .Value(nameof(RowHeights), static grid => grid.RowHeights, static (grid, value) => grid.RowHeights = value,
            static (Grid grid, out IReadOnlyList<GridLength> value) => (value = grid._rowHeights).Count != 0,
            static grid => grid.RowHeights = [], WriteTracks)
        .Value(nameof(Separators), static grid => grid.Separators, static (grid, value) => grid.Separators = value,
            static (Grid grid, out GridSeparators value) => (value = grid._separators) != GridSeparators.None,
            static grid => grid.Separators = GridSeparators.None, static (_, value) => $"global::SoloUI.GridSeparators.{value}")
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the number of columns, from 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1.</exception>
    /// <exception cref="ArgumentException">Set below the number of <see cref="ColumnWidths"/> entries.</exception>
    public int Columns
    {
        get => _columns;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (_columnWidths.Count > value)
            {
                throw new ArgumentException("There are more column widths than columns.", nameof(value));
            }

            Set(ref _columns, value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets or sets the widths of the first columns; the rest share the remaining width equally.</summary>
    /// <exception cref="ArgumentException">Set to more entries than <see cref="Columns"/>.</exception>
    public IReadOnlyList<GridLength> ColumnWidths
    {
        get => _columnWidths;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count > _columns)
            {
                throw new ArgumentException("There are more column widths than columns.", nameof(value));
            }

            Set(ref _columnWidths, Array.AsReadOnly(value.ToArray()), Affects.Measure | Affects.Paint, ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>Gets or sets the heights of the first rows; the rest fit their content.</summary>
    public IReadOnlyList<GridLength> RowHeights
    {
        get => _rowHeights;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Set(ref _rowHeights, Array.AsReadOnly(value.ToArray()), Affects.Measure | Affects.Paint, ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>Gets whether this is a plain grid drawing no separators, so it paints nothing but its background.</summary>
    internal override bool IsPlainPainter => GetType() == typeof(Grid) && _separators == GridSeparators.None;

    /// <summary>Gets or sets which separator lines the grid draws, in the theme's Border colour.</summary>
    public GridSeparators Separators
    {
        get => _separators;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown separator style.");
            }

            if (!Set(ref _separators, value, Affects.Measure | Affects.Paint)) { return; }
            if (value != GridSeparators.None && _separatorPart is null)
            {
                var part = new PreparedRectangles(PrepareSettledSeparators);
                Composition.Add(part, CompositionLayer.Content);
                _separatorPart = part;
            }
            else if (value == GridSeparators.None && _separatorPart is { } part)
            {
                _separatorPart = null;
                Composition.Remove(part);
                part.Dispose();
            }
            Window?.ActiveDesignSurface?.GridSeparatorsChanged?.Invoke(this);
        }
    }

    /// <summary>Measures the tracks and the children in them.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        ForgetArrangedTracks();
        var padding = Padding;
        PlaceTracks(_layout);
        try
        {
            return SizeTracks(_layout, available, padding);
        }
        finally
        {
            _layout.ForgetControls();
        }
    }

    /// <summary>Sizes the tracks for the final size and arranges each child in its cell.</summary>
    /// <param name="size">The grid's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        ForgetArrangedTracks();
        var padding = Padding;
        PlaceTracks(_layout);
        try
        {
            SizeTracks(_layout, size, padding);
            foreach (var child in PublicChildren)
            {
                if (!child.Visible)
                {
                    child.ArrangeExact(new RectangleF(padding.Left, padding.Top, 0, 0));
                }
            }
            foreach (var child in _layout.Unplaced)
            {
                child.ArrangeExact(new RectangleF(padding.Left, padding.Top, 0, 0));
            }

            int version = _arrangedTrackVersion + 1;
            var origin = new PointF(padding.Left, padding.Top);
            foreach (var slot in _layout.Slots)
            {
                ArrangeSlot(slot, origin, version);
            }
            _arrangedTracksValid = true;
            _arrangedTrackVersion = version;
        }
        finally
        {
            _layout.ForgetControls();
        }
    }

    internal bool CanProjectTracks => GetType() == typeof(Grid) && _arrangedTracksValid &&
        (CompositionIfAny is null || CompositionIfAny.Parts is [] ||
         CompositionIfAny.Parts is [var entry] && entry.Part == _separatorPart);

    internal void PlaceTracks(GridLayout layout) => layout.Place(PublicChildren, _columns);

    internal SizeF SizeTracks(GridLayout layout, SizeF available, Thickness padding,
        Func<Control, SizeF, SizeF>? project = null, GridLayout.ProjectHeight? height = null) =>
        padding.Outset(layout.Size(_columnWidths, _rowHeights, _columns, padding.Inset(available), Gap, Outer, padding.Left,
            project: project, projectHeight: height));

    internal RectangleF TrackSlot(GridLayout layout, in GridSlot slot, PointF origin) =>
        layout.CellBounds(slot, Gap, Outer, origin);

    internal bool MatchesTrackSeparators(GridLayout layout) =>
        _arrangedTracksValid && _layout.SameSeparatorGeometry(layout);

    internal override bool HasWidthDependentHeight => _layout.ResponsiveChildren;

    internal override float HeightForArrangedWidth(float width, float measuredHeight)
    {
        var layout = _responsiveLayout ??= new GridLayout();
        var padding = Padding;
        var room = padding.Inset(new SizeF(width, SettledMeasureRoom.Height));
        layout.Place(PublicChildren, _columns);
        try
        {
            if (layout.Slots.Count != _layout.Slots.Count) { return measuredHeight; }
            var content = layout.Size(_columnWidths, _rowHeights, _columns, room, Gap, Outer, padding.Left, _layout);
            return ProjectedDesiredSize(padding.Outset(content)).Height;
        }
        finally
        {
            layout.ForgetControls();
        }
    }

    private void ArrangeSlot(GridSlot slot, PointF origin, int version)
    {
        if (slot.Control is not { } child) { return; }
        int attachment = child.Attachment;
        int parentRevision = child.ParentRevision;
        child.Arrange(TrackSlot(_layout, slot, origin));
        if (child.Parent == this && child.Attachment == attachment && child.ParentRevision == parentRevision)
        {
            RecordArrangedPlacement(child, slot, version, attachment, parentRevision);
        }
    }

    /// <summary>Drops the grid's layout cache with the rest of its framework state.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        ForgetArrangedTracks();
        _layout.Release();
        _responsiveLayout?.Release();
        _arrangedPlacements = null;
        return base.ReleaseFrameworkState();
    }

    private void ForgetArrangedTracks()
    {
        if (_arrangedTracksValid)
        {
            _arrangedTracksValid = false;
            _arrangedTrackVersion++;
        }
    }

    internal void PaintTrackSeparators(in PaintContext context, SizeF size, GridLayout layout)
    {
        if (_separatorPart is not { } marks) { return; }
        marks.Clear();
        var damage = context.Damage;
        PrepareTrackSeparators(marks, in size, layout, context.Theme.Border, in damage, context.Canvas.Scale);
        marks.Paint(context);
    }

    private void PrepareSettledSeparators(PreparedRectangles marks, in PreparationContext context)
    {
        var size = Bounds.Size;
        var damage = context.PaintDamage;
        PrepareTrackSeparators(marks, in size, _layout, context.Theme.Border, in damage, context.Scale);
    }

    private void PrepareTrackSeparators(PreparedRectangles marks, in SizeF size, GridLayout layout, Color color,
        in RectangleF damage, float scale)
    {
        var padding = Padding;
        var gap = Gap;
        var outer = Outer;
        var area = new RectangleF(new PointF(padding.Left, padding.Top), padding.Inset(size));
        // A logical edge can snap into the damage by a fraction of a device pixel.
        float pixel = 1 / scale;
        var visible = RectangleF.Inflate(damage, pixel, pixel);
        if (outer > 0 && visible.IntersectsWith(area)) { marks.AddOutline(in area, color, outer); }

        // Section 12: lines follow cell boundaries piece by piece and stop at a spanning cell, never crossing its interior.
        var columns = layout.Columns;
        var rows = layout.Rows;
        var left = area.X + outer;
        var top = area.Y + outer;
        for (var column = 1; column < columns.Length; column++)
        {
            var x = left + GridLayout.Offset(columns, column, gap) - gap;
            for (var row = 0; row < rows.Length; row++)
            {
                if (layout.IsOpen(column, row, vertical: true))
                {
                    AddSeparator(new(x, top + GridLayout.Offset(rows, row, gap), gap, rows[row]));
                }
            }
        }

        for (var row = 1; row < rows.Length; row++)
        {
            var y = top + GridLayout.Offset(rows, row, gap) - gap;
            for (var column = 0; column < columns.Length; column++)
            {
                if (layout.IsOpen(row, column, vertical: false))
                {
                    var x = left + GridLayout.Offset(columns, column, gap);
                    AddSeparator(new(x, y, columns[column], gap));
                }
            }

            // Where lines meet, the crossing is drawn when any line reaching it is, so lines stay continuous.
            for (var column = 1; column < columns.Length; column++)
            {
                if (layout.IsOpen(column, row - 1, vertical: true) || layout.IsOpen(column, row, vertical: true)
                    || layout.IsOpen(row, column - 1, vertical: false) || layout.IsOpen(row, column, vertical: false))
                {
                    var x = left + GridLayout.Offset(columns, column, gap) - gap;
                    AddSeparator(new(x, y, gap, gap));
                }
            }
        }
        void AddSeparator(in RectangleF bounds)
        {
            if (visible.IntersectsWith(bounds)) { marks.AddFill(in bounds, color); }
        }
    }

    private float Gap => _separators == GridSeparators.None ? 0 : EffectiveTheme.Metrics.BorderWidth;

    private float Outer => _separators == GridSeparators.BetweenAndAround ? Gap : 0;

    private static string WriteTracks(DesignWriteContext context, IReadOnlyList<GridLength> tracks)
    {
        StringBuilder expression = new("new global::SoloUI.GridLength[]");
        expression.AppendLine().AppendLine("            {");
        for (int index = 0; index < tracks.Count; index++)
        {
            GridLength track = tracks[index];
            expression.Append("                global::SoloUI.GridLength.").Append(track.Kind);
            if (track.Kind != GridLengthKind.Auto)
            {
                expression.Append('(').Append(CodeWriters.Number(context, track.Value)).Append(')');
            }
            expression.AppendLine(",");
        }

        return expression.Append("            }").ToString();
    }
}

internal readonly record struct GridToolboxSlot(int Row, int Column, Rectangle Bounds, Rectangle Clip, int TrackVersion);
