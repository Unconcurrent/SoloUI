using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

internal sealed class DescriptionObservation(Application application)
{
    private readonly ConditionalWeakTable<Control, DescriptionPaint> _paint = new();

    internal DescriptionPaint? Read(Control control) =>
        _paint.TryGetValue(control, out var paint) && paint.Attachment == control.Attachment ? paint : null;

    internal void Publish(Control control, List<DescriptionPaintPart> parts)
    {
        if (control.IsDisposingOrDisposed || control.Surface?.Host?.Application != application) { return; }
        var old = Read(control);
        var current = new DescriptionPaint(control.Attachment, parts);
        _paint.Remove(control);
        _paint.Add(control, current);
        if (old is null || old.Text != current.Text || old.IconNames != current.IconNames || old.HasIcons != current.HasIcons)
        { application.NotifyDescriptionChanged(control); }
    }
}

internal readonly record struct DescriptionPaintPart(RectangleF Bounds, string Name, bool Icon);

internal sealed class DescriptionPaint
{
    internal DescriptionPaint(int attachment, List<DescriptionPaintPart> parts)
    {
        Attachment = attachment;
        parts.Sort(static (a, b) =>
        {
            int line = a.Bounds.Top.CompareTo(b.Bounds.Top);
            return line == 0 ? a.Bounds.Left.CompareTo(b.Bounds.Left) : line;
        });
        var unique = new HashSet<DescriptionPaintPart>();
        var text = new List<string>();
        var icons = new List<string>();
        int written = 0;
        for (int index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            if (!unique.Add(part)) { continue; }
            parts[written++] = part;
            if (part.Icon) { HasIcons = true; }
            if (part.Name.Length > 0) { (part.Icon ? icons : text).Add(part.Name); }
        }
        if (written != parts.Count) { parts.RemoveRange(written, parts.Count - written); }
        Parts = parts;
        Text = string.Join(" ", text);
        IconNames = string.Join(" ", icons);
    }

    internal int Attachment { get; }
    internal List<DescriptionPaintPart> Parts { get; }
    internal string Text { get; }
    internal string IconNames { get; }
    internal bool HasIcons { get; }
}
