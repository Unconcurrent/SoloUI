using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private ItemResizePaint? _itemResize;
        private TableResizeCells? _lastTableResizeCells;
        private bool _preparingTableResize;

        private bool PrepareItemResizeContents()
        {
            if (_itemResize is not { Owner: TableView table } paint || table.HasResizeCells(paint)) { return true; }
            var bounds = _bounds.GetValueOrDefault(table, table.PhysicalBounds);
            var clip = bounds;
            for (var parent = table.Parent; parent is not null; parent = parent.Parent)
            {
                clip = Rectangle.Intersect(clip, _bounds.GetValueOrDefault(parent, parent.PhysicalBounds));
            }

            _preparingTableResize = true;
            try
            {
                _lastTableResizeCells = table.PrepareResizeCells(paint, bounds, clip, _scale, _lastTableResizeCells);
                if (_lastTableResizeCells is not { } cells) { return false; }
                _itemResize = paint with { Prepared = cells };
                return true;
            }
            finally { _preparingTableResize = false; }
        }

        private void ArrangeItemResize(ItemView view, Rectangle bounds)
        {
            _itemResize = view.ReadResizeViewport(bounds, _scale, out var vertical, out var horizontal);
            if (_itemResize is null) { _valid = false; return; }

            if (!RecordItemResizeTrack(view.ResizeVerticalBar, vertical)) { return; }
            if (view is TableView table && RecordItemResizeTrack(table.ResizeHorizontalBar, horizontal))
            {
                ArrangeCellResizeEditor(table, bounds);
            }
        }

        private void ArrangeCellResizeEditor(TableView table, Rectangle bounds)
        {
            if (!table.HasOpenCellEditor) { return; }
            if (_itemResize is not { } paint || table.ReadProjectedCellEditor(paint) is not { } editor)
            {
                _valid = false;
                return;
            }
            var control = editor.Editor;
            var slot = control.AlignedPlacement(editor.Slot, control.HorizontalAlignment, control.VerticalAlignment,
                control.Size, control.DesiredSize);
            RecordBounds(control, PhysicalRectangle(slot, _scale, (bounds.X, bounds.Y)));
        }

        private bool RecordItemResizeTrack(ScrollBar bar, ToolboxTableTrack? track)
        {
            if (track is not { } shown) { return RecordBounds(bar, Rectangle.Empty); }
            if (!RecordBounds(bar, shown.Bounds)) { return false; }
            _scrollThumbs ??= new(ReferenceEqualityComparer.Instance);
            _scrollThumbs.Add(bar, shown.Thumb);
            return true;
        }
    }
}
