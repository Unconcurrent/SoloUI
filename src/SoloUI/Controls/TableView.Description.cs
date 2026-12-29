using System.Drawing;

namespace SoloUI.Controls;

public partial class TableView : IControlTable
{
    int IControlTable.ColumnCount => _columns.Count;
    int IControlTable.ColumnRevision => _toolboxColumnRevision;
    int IControlTable.ContentVersion => _source?.ContentVersion ?? 0;

    RecordColumn IControlTable.ColumnAt(int index)
    {
        var column = _columns[index];
        return new(column, column.Membership, column.Binding);
    }

    int IControlTable.IndexOfColumn(RecordColumn token) =>
        token.Owner is TableColumn column && column.Table == this && column.Membership == token.Membership &&
        column.Binding == token.Binding ? _columns.IndexOf(column) : -1;

    RecordColumn? IControlTable.HitColumn(PointF point)
    {
        var origin = WindowOrigin;
        var local = new PointF(point.X - origin.X, point.Y - origin.Y);
        int index = HitTestColumn(local);
        return index >= 0 ? ((IControlTable)this).ColumnAt(index) : null;
    }

    /// <summary>Returns the column under a control-local point in the header or rows, or -1 outside the columns.</summary>
    public int HitTestColumn(PointF point)
    {
        if (!RowArea.Contains(point) && !IsInHeader(point)) return -1;
        int index = FindHeaderColumn(point.X, includeEnd: false);
        return index >= 0 && point.X >= ColumnStart(index) ? index : -1;
    }

    private (int Attachment, int Binding, int Order, int Content, int Columns) CellRevision =>
        (Attachment, SourceRevision, _source?.OrderVersion ?? 0, _source?.ContentVersion ?? 0, _toolboxColumnRevision);

    ControlDescription IControlTable.DescribeColumn(RecordColumn column) => DescribePart(column, null);

    ControlDescription IControlTable.DescribeCell(long key, RecordColumn column) => DescribePart(column, key);

    private ControlDescription DescribePart(RecordColumn token, long? key)
    {
        var expected = CellRevision;
        var source = _source;
        var table = (IControlTable)this;
        int index = table.IndexOfColumn(token);
        if (index < 0) { throw new KeyNotFoundException(); }
        var column = _columns[index];
        var owner = Describe();
        Validate();
        var area = RowArea;
        var row = RectangleF.FromLTRB(area.Left, 0, area.Right, area.Bottom);
        string? text = null;
        if (key is { } record)
        {
            int position = table.IndexOfKey(record);
            Validate();
            if (source is null || position < 0 || DescriptionRecordKey(source, position) != record)
            { throw new KeyNotFoundException(); }
            Validate();
            text = column.Binding is { } binding ? binding.Field.ReadText(record) : ReadCell(source, position, index);
            Validate();
            row = InspectorRowBounds(position);
        }

        var bounds = RectangleF.FromLTRB(ColumnStart(index), row.Top, (float)HeaderEnd(index), row.Bottom);
        var state = owner.State & (ControlDescriptionState.Visible | ControlDescriptionState.Enabled | ControlDescriptionState.Offscreen);
        if (!area.IntersectsWith(bounds) || bounds.Width <= 0) { state |= ControlDescriptionState.Offscreen; }
        var origin = WindowOrigin;
        bounds.Offset(origin.X, origin.Y);
        Validate();
        return new()
        {
            Name = column.Header,
            Role = key.HasValue ? ControlRole.Cell : ControlRole.Group,
            State = state,
            Bounds = bounds,
            Value = text,
        };

        void Validate()
        {
            if (IsDisposingOrDisposed || !ReferenceEquals(_source, source) || CellRevision != expected)
            { throw new KeyNotFoundException("The table changed during the read."); }
        }
    }
}
