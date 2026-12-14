using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class TableView
{
    private (long Contact, TableColumn Column, long Membership)? _touchHeader;
    private TableColumn? _touchColumn;
    private long _touchColumnId;
    private long _touchMembership;
    private float _touchColumnWidth;
    private float _touchColumnGrab;

    internal override TouchGestures TouchGesturesAt(PointF local) =>
        IsInHeader(local) && EdgeAt(local.X) is not null ? TouchGestures.Drag : base.TouchGesturesAt(local);

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        if (gesture.Kind == TouchGestures.Drag)
        {
            ResizeColumnByTouch(in gesture, point);
            return;
        }
        if (gesture.Kind == TouchGestures.Tap && RouteHeaderTouch(in gesture, point)) { return; }
        base.OnTouchGesture(in gesture);
    }

    private bool RouteHeaderTouch(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            if (!IsInHeader(point)) { return false; }
            if (_touchHeader is null && SortableAt(point.X) is { } column)
            {
                _touchHeader = (gesture.ContactId, column, column.Membership);
            }
            return true;
        }
        if (_touchHeader is not { } press || press.Contact != gesture.ContactId) { return false; }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)
        {
            _touchHeader = null;
            if (gesture.Phase == TouchGesturePhase.Completed) { CompleteHeaderTouch(press.Column, press.Membership, point); }
        }
        return true;
    }

    private void CompleteHeaderTouch(TableColumn column, long membership, PointF point)
    {
        if (!IsInHeader(point) || EdgeAt(point.X) is not null || SortableAt(point.X) != column ||
            column.Membership != membership || Surface?.Host is not { } host) { return; }
        var attachment = Attachment;
        host.Application.Dispatcher.Post(() => Attachment == attachment && CanTakeInput &&
            column.Table == this && column.Membership == membership ? SortHeader(column) : default);
    }

    private void ResizeColumnByTouch(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started && _touchColumn is null && _resizing is null && EdgeAt(point.X) is { } edge)
        {
            _touchColumn = edge;
            _touchColumnId = gesture.ContactId;
            _touchMembership = edge.Membership;
            _touchColumnWidth = edge.Width;
            _touchColumnGrab = point.X - ColumnEnd(edge);
        }
        if (gesture.ContactId != _touchColumnId || _touchColumn is not { } column) { return; }
        bool live = column.Table == this && column.Membership == _touchMembership;
        if (gesture.Phase is TouchGesturePhase.Updated or TouchGesturePhase.Completed && live && _columns.IndexOf(column) is var index)
        {
            column.Width = point.X - _touchColumnGrab - ColumnStart(index);
        }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)
        {
            _touchColumn = null;
            if (gesture.Phase == TouchGesturePhase.Completed && live && CanTakeInput &&
                column.Table == this && column.Membership == _touchMembership && column.Width != _touchColumnWidth)
            {
                SaveColumnPersonalization(column);
            }
        }
    }
}
