using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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
    // Keep the published prefix readable until the frame commits. A repaint appends to the
    // same storage, so re-exposing a label or icon does not need a second backing array.
    private readonly List<DescriptionPaintPart> _parts = [];
    private int _published;
    internal ReadOnlySpan<DescriptionPaintPart> Parts => CollectionsMarshal.AsSpan(_parts)[.._published];
    private Span<DescriptionPaintPart> Pending => CollectionsMarshal.AsSpan(_parts)[_published..];
    internal int PendingCount => _parts.Count - _published;
    internal void Add(DescriptionPaintPart part) => _parts.Add(part);
    internal void DiscardPending() => _parts.RemoveRange(_published, PendingCount);
    internal string Text => _text ??= Join(false);
    internal string IconNames => _icons ??= Join(true);
    internal bool HasIcons { get; private set; }

    internal bool Commit(int attachment, HashSet<DescriptionPaintPart> unique)
    {
        bool changed = Attachment != attachment;
        Attachment = attachment;
        var pending = Pending;
        if (Parts.SequenceEqual(pending)) { return changed; }

        pending.Sort(static (a, b) =>
        {
            int line = a.Bounds.Top.CompareTo(b.Bounds.Top);
            return line == 0 ? a.Bounds.Left.CompareTo(b.Bounds.Left) : line;
        });
        bool hasIcons = false;
        int next = 0;
        for (int index = 0; index < pending.Length; index++)
        {
            var part = pending[index];
            if (!unique.Add(part)) { continue; }
            pending[next++] = part;
            hasIcons |= part.Icon;
        }
        pending = pending[..next];
        if (!SameNames(pending, false)) { _text = null; changed = true; }
        if (!SameNames(pending, true)) { _icons = null; changed = true; }
        changed |= HasIcons != hasIcons;
        HasIcons = hasIcons;
        pending.CopyTo(CollectionsMarshal.AsSpan(_parts));
        _published = next;
        return changed;
    }

    // Geometry may change without changing the names. Compare before materializing a joined string.
    private bool SameNames(ReadOnlySpan<DescriptionPaintPart> pending, bool icons)
    {
        var parts = Parts;
        int index = 0;
        foreach (var part in pending)
        {
            if (part.Icon != icons || part.Name.Length == 0) { continue; }
            while (index < parts.Length && (parts[index].Icon != icons || parts[index].Name.Length == 0)) { index++; }
            if (index == parts.Length || parts[index++].Name != part.Name) { return false; }
        }
        for (; index < parts.Length; index++)
        {
            if (parts[index].Icon == icons && parts[index].Name.Length != 0) { return false; }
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
        return string.Create(length, (Paint: this, icons), static (target, state) =>
        {
            int offset = 0;
            foreach (var part in state.Paint.Parts)
            {
                if (part.Icon != state.icons || part.Name.Length == 0) { continue; }
                if (offset > 0) { target[offset++] = ' '; }
                part.Name.AsSpan().CopyTo(target[offset..]);
                offset += part.Name.Length;
            }
        });
    }
}
