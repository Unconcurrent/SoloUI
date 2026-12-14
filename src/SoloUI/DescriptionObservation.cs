using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

internal sealed class DescriptionObservation(Application application)
{
    private readonly ConditionalWeakTable<Control, DescriptionPaint> _paint = new();

    internal DescriptionPaint? Read(Control control) =>
        _paint.TryGetValue(control, out var paint) && paint.Attachment == control.Attachment ? paint : null;

    // Keep storage with the control across recycling, but never expose a prior attachment as current.
    internal DescriptionPaint ForCapture(Control control) =>
        _paint.TryGetValue(control, out var paint) ? paint : _paint.GetValue(control, static _ => new());

    private readonly HashSet<DescriptionPaintPart> _unique = [];

    internal void Publish(Control control, DescriptionPaint paint)
    {
        if (control.IsDisposingOrDisposed || control.Surface?.Host?.Application != application) { return; }
        bool changed;
        try { changed = paint.Commit(control.Attachment, _unique); }
        finally { _unique.Clear(); }
        if (changed) { application.NotifyDescriptionChanged(control); }
    }
}

internal readonly record struct DescriptionPaintPart(RectangleF Bounds, string Name, bool Icon);

internal sealed class DescriptionPaint
{
    private string? _text, _icons;
    internal int Attachment { get; private set; } = -1;
    internal List<DescriptionPaintPart> Parts { get; private set; } = [];
    internal List<DescriptionPaintPart> Pending { get; private set; } = [];
    internal string Text => _text ??= Join(false);
    internal string IconNames => _icons ??= Join(true);
    internal bool HasIcons { get; private set; }

    internal bool Commit(int attachment, HashSet<DescriptionPaintPart> unique)
    {
        bool changed = Attachment != attachment;
        Attachment = attachment;
        if (System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Parts)
            .SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Pending))) { return changed; }

        Pending.Sort(static (a, b) =>
        {
            int line = a.Bounds.Top.CompareTo(b.Bounds.Top);
            return line == 0 ? a.Bounds.Left.CompareTo(b.Bounds.Left) : line;
        });
        bool hasIcons = false;
        int next = 0;
        for (int index = 0; index < Pending.Count; index++)
        {
            var part = Pending[index];
            if (!unique.Add(part)) { continue; }
            Pending[next++] = part;
            hasIcons |= part.Icon;
        }
        Pending.RemoveRange(next, Pending.Count - next);
        if (!SameNames(false)) { _text = null; changed = true; }
        if (!SameNames(true)) { _icons = null; changed = true; }
        changed |= HasIcons != hasIcons;
        HasIcons = hasIcons;
        (Parts, Pending) = (Pending, Parts);
        return changed;
    }

    // Geometry may change without changing the names. Compare before materializing a joined string.
    private bool SameNames(bool icons)
    {
        int index = 0;
        foreach (var part in Pending)
        {
            if (part.Icon != icons || part.Name.Length == 0) { continue; }
            while (index < Parts.Count && (Parts[index].Icon != icons || Parts[index].Name.Length == 0)) { index++; }
            if (index == Parts.Count || Parts[index++].Name != part.Name) { return false; }
        }
        for (; index < Parts.Count; index++)
        {
            if (Parts[index].Icon == icons && Parts[index].Name.Length != 0) { return false; }
        }
        return true;
    }

    private string Join(bool icons)
    {
        string first = "";
        int length = 0;
        foreach (var part in Parts)
        {
            if (part.Icon != icons || part.Name.Length == 0) { continue; }
            if (length == 0) { first = part.Name; }
            else { length++; }
            length += part.Name.Length;
        }
        if (length == first.Length) { return first; }
        return string.Create(length, (Parts, icons), static (target, state) =>
        {
            int offset = 0;
            foreach (var part in state.Parts)
            {
                if (part.Icon != state.icons || part.Name.Length == 0) { continue; }
                if (offset > 0) { target[offset++] = ' '; }
                part.Name.AsSpan().CopyTo(target[offset..]);
                offset += part.Name.Length;
            }
        });
    }
}
