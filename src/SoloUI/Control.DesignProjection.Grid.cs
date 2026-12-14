using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private Stack<GridLayout>? _gridScratch;
        private Dictionary<Grid, GridLayout>? _gridSeparators;

        private SizeF? MeasureGridMember(Control control, SizeF available, SizeF? requested) =>
            _size is null ? null : control switch
            {
                Grid { CanProjectTracks: true } grid => MeasureGrid(grid, available, requested ?? grid.Size),
                IGridCell cell => MeasureGridCell(control, cell, available),
                _ => null,
            };

        private SizeF MeasureGrid(Grid grid, SizeF available, SizeF size)
        {
            var padding = grid.Padding;
            var room = grid.MeasureRoom(available, grid.Margin, size);
            var layout = RentGridLayout();
            try
            {
                grid.PlaceTracks(layout);
                var content = grid.SizeTracks(layout, room, padding, MeasureGridChild, ReadGridAlignedHeight);
                return _desired[grid] = grid.MeasureResult(content, grid.Margin, _scale, size);
            }
            finally { ReturnGridLayout(layout); }
        }

        private SizeF MeasureGridCell(Control cell, IGridCell wrapper, SizeF available)
        {
            var room = cell.MeasureRoom(available, cell.Margin, cell.Size);
            var content = wrapper.ContentControl is { } child ? MeasureGridChild(child, room) : SizeF.Empty;
            return _desired[cell] = cell.MeasureResult(content, cell.Margin, _scale, cell.Size);
        }

        private SizeF MeasureGridChild(Control child, SizeF available) => _desired[child] = Measure(child, available);

        private void ArrangeGrid(Grid grid, Rectangle bounds)
        {
            bool paintsSeparators = grid.Separators != GridSeparators.None;
            var layout = paintsSeparators ? new GridLayout() : RentGridLayout();
            var size = LogicalSize(bounds);
            var padding = grid.Padding;
            var origin = ((long)bounds.X, (long)bounds.Y);
            var inset = new PointF(padding.Left, padding.Top);
            try
            {
                grid.PlaceTracks(layout);
                grid.SizeTracks(layout, size, padding, MeasureGridChild, ReadGridAlignedHeight);
                foreach (var child in layout.Unplaced)
                {
                    Arrange(child, new RectangleF(inset, SizeF.Empty), origin);
                    if (!_valid) { return; }
                }
                foreach (var slot in layout.Slots)
                {
                    if (!_valid || slot.Control is not { } child) { return; }
                    ArrangeGridChild(child, grid.TrackSlot(layout, slot, inset), origin);
                }
                if (_valid && paintsSeparators)
                {
                    (_gridSeparators ??= new(ReferenceEqualityComparer.Instance))[grid] = layout;
                }
            }
            finally
            {
                if (paintsSeparators) { layout.ForgetControls(); }
                else { ReturnGridLayout(layout); }
            }
        }

        private bool ArrangeGridMember(Control control, Rectangle bounds)
        {
            if (_size is null) { return false; }
            if (control is Grid { CanProjectTracks: true } grid &&
                (RequestedSize(grid) is not null || bounds.Size != grid.PhysicalBounds.Size || ProjectsDescendant(grid)))
            {
                ArrangeGrid(grid, bounds);
                return true;
            }
            if (control is not IGridCell cell) { return false; }
            if (cell.ContentControl is { Visible: true } child)
            {
                ArrangeGridChild(child, new RectangleF(PointF.Empty, LogicalSize(bounds)), (bounds.X, bounds.Y));
            }
            return true;
        }

        private void ArrangeGridChild(Control child, RectangleF slot, (long X, long Y) origin) =>
            ArrangeProjectedAligned(child, slot, origin);

        private GridLayout RentGridLayout() => _gridScratch is { Count: > 0 } scratch ? scratch.Pop() : new GridLayout();

        private void ReturnGridLayout(GridLayout layout)
        {
            layout.ForgetControls();
            (_gridScratch ??= new()).Push(layout);
        }
    }
}
