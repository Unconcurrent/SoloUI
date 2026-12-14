using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Export;
using SoloUI.Text;

namespace SoloUI;

internal sealed class DescriptionPaintCapture(DescriptionObservation observation) : PageCapture
{
    private readonly Dictionary<Control, List<DescriptionPaintPart>?> _pending = [];
    private readonly List<DescriptionPaintPart> _empty = [];
    private readonly Stack<List<DescriptionPaintPart>> _spare = [];
    private DamageRegion? _damage;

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
                foreach (var (control, parts) in _pending) { observation.Publish(control, parts ?? _empty); }
            }
        }
        finally
        {
            // Retain the common frame size, without keeping past text or unusually large paint lists alive.
            foreach (var parts in _pending.Values)
            {
                if (_spare.Count == 512) { break; }
                if (parts is null || parts.Capacity > 128) { continue; }
                parts.Clear();
                _spare.Push(parts);
            }
            _pending.Clear();
            _damage = null;
        }
    }

    // Controls with no painted text or icons still publish an empty result,
    // but must not take a paint buffer away from one that needs it.
    private List<DescriptionPaintPart> Rent() => _spare.TryPop(out var parts) ? parts : [];

    internal override void EnterControl(Control control)
    {
        base.EnterControl(control);
        if (_pending.ContainsKey(control)) { return; }
        List<DescriptionPaintPart>? parts = null;
        if (observation.Read(control) is { } prior)
        {
            foreach (var part in prior.Parts)
            {
                if (control.LocalBounds.IntersectsWith(part.Bounds) &&
                    _damage?.Intersects(control.ProjectChildDeviceBounds(part.Bounds)) != true)
                { (parts ??= Rent()).Add(part); }
            }
        }
        _pending.Add(control, parts);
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
        uint ink, bool trimmed, double horizontalScale = 1)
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
        string? previous = null;
        int index = _pending[control]?.Count ?? 0;
        if (observation.Read(control) is { } prior && index < prior.Parts.Count) { previous = prior.Parts[index].Name; }
        Add(canvas, bounds, previous is not null && value.SequenceEqual(previous) ? previous : value.ToString(), icon: false);
    }

    private void Add(Canvas canvas, RectangleF bounds, string name, bool icon)
    {
        if (Control is not { } control || !bounds.IntersectsWith(canvas.RasterBounds)) { return; }
        var origin = canvas.PhysicalOrigin;
        var local = new RectangleF((float)((bounds.X - origin.X) / canvas.Scale),
            (float)((bounds.Y - origin.Y) / canvas.Scale), bounds.Width / canvas.Scale, bounds.Height / canvas.Scale);
        (_pending[control] ??= Rent()).Add(new(local, name, icon));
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
