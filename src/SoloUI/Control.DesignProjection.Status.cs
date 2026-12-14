using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private StatusBar? _appendStatus;
        private StatusBarSegment? _statusSpecimen;
        private Rectangle _appendSegmentBounds;

        internal (DesignMoveGeometry Geometry, Rectangle Segment)? BuildStatusAppend(StatusBar status, StatusBarSegment specimen)
        {
            if (!status.HasStockAppendLayout ||
                FindBoundary(status, toolboxReflow: true) is not Panel { Surface: { TextRenderer: not null } surface } boundary)
            {
                return null;
            }

            _appendStatus = status;
            _statusSpecimen = specimen;
            try
            {
                using var appearance = new ToolboxAppearanceScope(specimen, status);
                var geometry = BuildLayout(status, status.Location, null, rebaseAnchor: false, boundary, surface);
                if (geometry is null || _appendSegmentBounds.IsEmpty || !geometry.Clip(status).Contains(_appendSegmentBounds))
                {
                    return null;
                }
                return (geometry, _appendSegmentBounds);
            }
            finally
            {
                _appendStatus = null;
                _statusSpecimen = null;
                _appendSegmentBounds = Rectangle.Empty;
            }
        }

        private SizeF MeasureStatusResize(StatusBar status, SizeF available, SizeF request)
        {
            var room = status.MeasureRoom(available, status.Margin, request);
            var desired = status.MeasureSegments(room, MeasureGridChild);
            return _desired[status] = status.MeasureResult(desired, status.Margin, _scale, request);
        }

        private void ArrangeStatusResize(StatusBar status, Rectangle bounds)
        {
            var origin = ((long)bounds.X, (long)bounds.Y);
            status.ArrangeSegments(LogicalSize(bounds), child => _desired.GetValueOrDefault(child, child.DesiredSize),
                (child, slot) => ArrangeProjectedAligned(child, slot, origin));
        }

        private SizeF MeasureStatusAppend(StatusBar status, SizeF available)
        {
            var room = status.MeasureRoom(available, status.Margin, status.Size);
            var desired = status.MeasureSegments(room, MeasureStatusSegment, _statusSpecimen);
            return _desired[status] = status.MeasureResult(desired, status.Margin, _scale, status.Size);
        }

        private SizeF MeasureStatusSegment(Control control, SizeF available)
        {
            if (_appendStatus?.Surface?.TextRenderer is not { } renderer ||
                control is not StatusBarSegment { HasStockStatusSegmentLayout: true } segment ||
                segment != _statusSpecimen && (segment.IsMeasureDirty || segment.IsLayoutDirty))
            {
                _valid = false;
                return SizeF.Empty;
            }
            var padding = segment.Padding;
            var room = segment.MeasureRoom(available, segment.Margin, segment.Size);
            var measured = segment.MoveText.MeasureDesignMove(segment, renderer, padding.Inset(room).Width);
            return _desired[segment] = segment.MeasureResult(padding.Outset(measured), segment.Margin, _scale, segment.Size);
        }

        private void ArrangeStatusAppend(StatusBar status, Rectangle bounds)
        {
            if (_statusSpecimen is not { } segment)
            {
                _valid = false;
                return;
            }
            var desired = _desired[segment];
            var origin = ((long)bounds.X, (long)bounds.Y);
            var slot = status.ReadSegmentAppendSlot(LogicalSize(bounds), desired.Width,
                control => _desired[control], (control, childSlot) =>
                    RecordBounds(control, StatusChildBounds(control, childSlot, origin)));
            if (slot.Width <= 0 || slot.Height < desired.Height)
            {
                _valid = false;
                return;
            }
            _appendSegmentBounds = StatusChildBounds(segment, slot, origin);
        }

        private Rectangle StatusChildBounds(Control control, RectangleF slot, (long X, long Y) origin) =>
            PhysicalRectangle(control.AlignedPlacement(slot, control.HorizontalAlignment, control.VerticalAlignment,
                control.Size, _desired[control]), _scale, origin);
    }
}
