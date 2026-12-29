using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Export;
using SoloUI.Text;

namespace SoloUI;

internal sealed class DescriptionPaintCapture(DescriptionObservation observation) : PageCapture
{
    private readonly Dictionary<Control, DescriptionPaint> _pending = [];
    private DamageRegion? _damage;
    // A retained layer repaints in its own coordinates, possibly beyond the window damage.
    internal (DamageRegion Damage, Point Origin)? Layer { get; set; }

    internal void BeginFrame(DamageRegion damage)
    {
        _pending.Clear();
        _damage = damage;
    }

    internal void FinishFrame(bool commit)
    {
        try
        {
            if (commit)
            {
                foreach (var (control, paint) in _pending) { observation.Publish(control, paint); }
            }
        }
        finally
        {
            foreach (var paint in _pending.Values) { paint.DiscardPending(); }
            _pending.Clear();
            _damage = null;
        }
    }

    internal override void EnterControl(Control control)
    {
        base.EnterControl(control);
        if (_pending.ContainsKey(control)) { return; }
        var paint = observation.ForCapture(control);
        _pending.Add(control, paint);
        if (paint.Attachment != control.Attachment) { return; }
        // Appending a preserved part may grow the shared array. Copy each value before the append.
        int published = paint.Parts.Length;
        for (int i = 0; i < published; i++)
        {
            var part = paint.Parts[i];
            if (control.LocalBounds.IntersectsWith(part.Bounds) &&
                !Repainted(control.ProjectChildDeviceBounds(part.Bounds)))
            {
                paint.Add(part);
            }
        }
    }

    private bool Repainted(Rectangle bounds)
    {
        if (Layer is not { } layer) return _damage?.Intersects(bounds) == true;
        bounds.Offset(-layer.Origin.X, -layer.Origin.Y);
        return layer.Damage.Intersects(bounds);
    }

    internal override void RecordIcon(Canvas canvas, Icon icon, RectangleF bounds)
    {
        string name = icon.Origin switch
        {
            { Kind: ArtworkOriginKind.Lucide } origin => origin.Value,
            { Kind: ArtworkOriginKind.File } origin => System.IO.Path.GetFileNameWithoutExtension(origin.Value),
            { Kind: ArtworkOriginKind.Resource } origin => origin.Value,
            _ => "",
        };
        Add(canvas, bounds, name, icon: true);
    }

    internal override void DrawLine(Canvas canvas, ReadOnlySpan<char> source, ReadOnlySpan<TextRunGlyph> glyphs,
        ReadOnlySpan<TextRunCluster> clusters, double x, double top, double baseline, double width, double height,
        uint ink, bool trimmed, double horizontalScale = 1, string? originalText = null)
    {
        if (source.IsEmpty || ink >> 24 == 0) { return; }
        double scale = canvas.Scale;
        var bounds = new RectangleF((float)canvas.PhysicalOrigin.AddX(x * scale),
            (float)canvas.PhysicalOrigin.AddY(top * scale), (float)(width * scale), (float)(height * scale));
        if (Control is not { } control || !bounds.IntersectsWith(canvas.RasterBounds)) { return; }
        // Stock editors and labels already expose their complete document in DescribeCore.
        // Capturing the drawn fragment would materialize another string on every keystroke.
        var type = control.GetType();
        if (type == typeof(Controls.TextBox) || type == typeof(Controls.TextArea) ||
            type == typeof(Controls.Label) && ((Controls.Label)control).HasDocumentText) { return; }
        var value = source.Trim();
        var paint = _pending[control];
        int index = paint.PendingCount;
        string? previous = index < paint.Parts.Length ? paint.Parts[index].Name : null;
        var name = originalText?.Length == value.Length ? originalText :
            previous is not null && value.SequenceEqual(previous) ? previous : value.ToString();
        Add(canvas, bounds, name, icon: false);
    }

    private void Add(Canvas canvas, RectangleF bounds, string name, bool icon)
    {
        if (Control is not { } control || !bounds.IntersectsWith(canvas.RasterBounds)) { return; }
        var origin = canvas.PhysicalOrigin;
        var local = new RectangleF((float)((bounds.X - origin.X) / canvas.Scale),
            (float)((bounds.Y - origin.Y) / canvas.Scale), bounds.Width / canvas.Scale, bounds.Height / canvas.Scale);
        _pending[control].Add(new(local, name, icon));
    }

    internal override void Fill(Rectangle rectangle, uint color) { }
    internal override void Image(Bitmap image, Rectangle placement, Rectangle clip, bool link = false) { }
    internal override void AddLink(RectangleF clip) { }
    internal override void Path(Rectangle clip, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width = 0, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
    }
    internal override void StrokeLine(Rectangle clip, DevicePoint start, DevicePoint end, uint color, double width) { }
    internal override void Rounded(Rectangle clip, in RoundedRectangleGeometry shape, uint color) { }
    internal override void Ellipse(Rectangle clip, DevicePoint center, double x, double y, uint color, double width) { }
    internal override Exception Unsupported(string description) => new NotSupportedException(description);
    internal override void CannotRecord(string description) { }
}
