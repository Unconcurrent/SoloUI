using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private Dictionary<TextField, TextFieldResizePaint>? _editorResizes;

        private bool ResizesEditor(TextField field, Rectangle bounds) =>
            _size.HasValue && (RequestedSize(field).HasValue || field.PhysicalBounds.Size != bounds.Size);

        private bool ArrangeEditorResize(TextField field, Rectangle bounds)
        {
            var layout = field.ReadEditorResize(LogicalSize(bounds));
            var (pixels, limit) = field.ReadEditorResizeScroll(layout, _scale);
            var offset = new PointF((float)(pixels.X / (double)_scale), (float)(pixels.Y / (double)_scale));
            _editorResizes ??= new(ReferenceEqualityComparer.Instance);
            _editorResizes[field] = new(field, layout.Field, layout.Error, layout.Entry, offset);
            var origin = ((long)bounds.X, (long)bounds.Y);
            if (field is not TextArea)
            {
                var (first, second) = field.ReadResizeAdornments(LogicalSize(bounds), layout.Field);
                return ArrangeFieldAdornment(first, origin) && ArrangeFieldAdornment(second, origin);
            }

            if (field.ResizeFieldBars is not ({ } vertical, { } horizontal)) { return false; }
            return ArrangeScrollResizeTrack(vertical, layout.Vertical.Shown, layout.Vertical.Slot, origin,
                layout.Entry.Height, pixels.Y, limit.Y) &&
                ArrangeScrollResizeTrack(horizontal, layout.Horizontal.Shown, layout.Horizontal.Slot, origin,
                    layout.Entry.Width, pixels.X, limit.X);
        }

        private bool ArrangeFieldAdornment(TextField.FieldAdornment adornment, (long X, long Y) origin) =>
            adornment.Icon is not { Visible: true } glyph ||
            RecordBounds(glyph, PhysicalRectangle(glyph.ExactPlacement(adornment.Bounds), _scale, origin));
    }
}

internal readonly record struct TextFieldResizePaint(TextField Owner, RectangleF Field, RectangleF Error, RectangleF Entry,
    PointF Offset);
