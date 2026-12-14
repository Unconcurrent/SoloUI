using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

internal sealed class DescriptionObservation(Application application)
{
    private readonly ConditionalWeakTable<Control, DescriptionPaint> _paint = new();

    internal DescriptionPaint? Read(Control control) =>
        _paint.TryGetValue(control, out var paint) && paint.Attachment == control.Attachment ? paint : null;

    private readonly HashSet<DescriptionPaintPart> _unique = [];
    private readonly List<string> _text = [];
    private readonly List<string> _icons = [];

    internal void Publish(Control control, List<DescriptionPaintPart> parts)
    {
        if (control.IsDisposingOrDisposed || control.Surface?.Host?.Application != application) { return; }
        var current = Read(control);
        bool first = current is null;
        if (current is null)
        {
            current = new DescriptionPaint(control.Attachment);
            _paint.AddOrUpdate(control, current);
        }
        else if (System.Runtime.InteropServices.CollectionsMarshal.AsSpan(current.Parts)
            .SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(parts))) { return; }
        bool changed;
        try { changed = current.Update(parts, _unique, _text, _icons); }
        finally
        {
            _unique.Clear();
            _text.Clear();
            _icons.Clear();
        }
        if (first || changed) { application.NotifyDescriptionChanged(control); }
    }
}

internal readonly record struct DescriptionPaintPart(RectangleF Bounds, string Name, bool Icon);

internal sealed class DescriptionPaint(int attachment)
{
    internal int Attachment => attachment;
    internal List<DescriptionPaintPart> Parts { get; } = [];
    internal string Text { get; private set; } = "";
    internal string IconNames { get; private set; } = "";
    internal bool HasIcons { get; private set; }

    internal bool Update(List<DescriptionPaintPart> parts, HashSet<DescriptionPaintPart> unique,
        List<string> text, List<string> icons)
    {
        bool hasIcons = false;
        parts.Sort(static (a, b) =>
        {
            int line = a.Bounds.Top.CompareTo(b.Bounds.Top);
            return line == 0 ? a.Bounds.Left.CompareTo(b.Bounds.Left) : line;
        });
        Parts.Clear();
        foreach (var part in parts)
        {
            if (!unique.Add(part)) { continue; }
            Parts.Add(part);
            if (part.Icon) { hasIcons = true; }
            if (part.Name.Length > 0) { (part.Icon ? icons : text).Add(part.Name); }
        }
        var name = string.Join(" ", text);
        var iconNames = string.Join(" ", icons);
        bool changed = Text != name || IconNames != iconNames || HasIcons != hasIcons;
        Text = name;
        IconNames = iconNames;
        HasIcons = hasIcons;
        return changed;
    }
}
