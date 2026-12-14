using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class VirtualItemsView
{
    private CopySnapshot _previousCopy = new();
    private CopySnapshot _currentCopy = new();
    private long _settledScrollPixels;

    internal override Rectangle ScrollCopyArea
    {
        get
        {
            var bounds = PhysicalBounds;
            var scale = Surface?.Scale ?? 1;
            return new Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, LayoutRounding.RoundPhysical(_area.Width * scale)),
                Math.Min(bounds.Height, LayoutRounding.RoundPhysical(_area.Height * scale)));
        }
    }

    private DamageRegion? _repairs;
    private bool CanMoveRows => !_estimated && HasOnlyStockUnderlay;

    internal override bool CanCopyScrollArea(Rectangle area) =>
        CanMoveRows && HasOpaqueScrollBackdrop(BackColor, area);

    private bool CanSnapshot(Rectangle area) => !area.IsEmpty && CanCopyScrollArea(area);

    internal override void RepairScroll(SurfaceRoot window, Rectangle overlap)
    {
        if (_repairs is { } repairs) { window.Damage.Add(repairs); }
    }

    private CopyIdentity CopyState(ItemSource source, IItemOrderSnapshot order, SurfaceRoot surface) =>
        new(source, order, source.OrderVersion, _generation, Attachment, PhysicalBounds, ScrollCopyArea, surface.Scale,
            _itemWidth, _estimatedHeight, EffectiveTheme, BackColor);

    private bool BeginCopy(SurfaceRoot surface, ItemSource source, IItemOrderSnapshot order, SizeF size)
    {
        var area = ScrollCopyArea;
        return size == LocalBounds.Size && SameFrame(_previousCopy.Identity, CopyState(source, order, surface)) &&
            _previousCopy.PixelOffset != _viewport.PixelY && CanSnapshot(area) && surface.BeginArrangedScroll(this, area);
    }

    private void FinishCopy(SurfaceRoot surface, ItemSource source, IItemOrderSnapshot order, bool complete, bool trial)
    {
        bool proven = false;
        var move = Point.Empty;
        try
        {
            var area = ScrollCopyArea;
            if (complete && CanSnapshot(area))
            {
                _currentCopy.Capture(this, CopyState(source, order, surface));
                if (trial)
                {
                    long displacement = _previousCopy.PixelOffset - _currentCopy.PixelOffset;
                    if (Scroll.Displacement(0, displacement) is { } pixels)
                    {
                        move = pixels;
                        proven = ProveCopy(_previousCopy, _currentCopy, move);
                    }
                }
            }
            if (!trial && _settledScrollPixels != _viewport.PixelY)
            {
                ScrollCopyResult = _estimated ? "Repaint: measured row heights" :
                    !HasOnlyStockUnderlay ? "Repaint: additional visual layers" :
                    !CanSnapshot(area) ? "Repaint: no opaque background" : "Repaint: layout or data changed";
                surface.AddDamage(area);
            }
            else if (trial && !proven) { ScrollCopyResult = "Repaint: unstable layout or no overlap"; }
            if (complete) { _settledScrollPixels = _viewport.PixelY; }
        }
        finally
        {
            if (trial) { surface.EndArrangedScroll(this, move, proven); }
            (_previousCopy, _currentCopy) = (_currentCopy, _previousCopy);
            _currentCopy.Clear();
        }
    }

    private bool ProveCopy(CopySnapshot previous, CopySnapshot current, Point move)
    {
        if (!SameFrame(previous.Identity, current.Identity) || move.Y == 0 || Math.Abs((long)move.Y) >= current.Identity.Area.Height)
        {
            return false;
        }
        var destination = current.Identity.Area;
        destination.Offset(move);
        destination.Intersect(current.Identity.Area);
        var source = destination;
        source.Offset(0, -move.Y);
        _repairs?.Clear();
        ScrollCopyResult = "Copied";
        foreach (var (key, row) in previous.Rows)
        {
            if (!source.IntersectsWith(row.Bounds)) { continue; }
            bool found = current.Rows.TryGetValue(key, out var next);
            string? reason = found ? CheckPaint(previous, current, row, next, move, source, destination)
                : "Repair: row left overlap";
            if (reason is null) { continue; }
            // Erase old pixels at their copied location as well as drawing the new row.
            var old = Rectangle.Intersect(row.Bounds, source);
            old.Offset(move);
            Repair(old, reason);
            if (found) { Repair(Rectangle.Intersect(next.Bounds, destination), reason); }
        }
        foreach (var (key, row) in current.Rows)
        {
            if (destination.IntersectsWith(row.Bounds) &&
                (!previous.Rows.TryGetValue(key, out var before) || !source.IntersectsWith(before.Bounds)))
            {
                Repair(Rectangle.Intersect(row.Bounds, destination), "Repair: row entered overlap");
            }
        }
        return true;
    }

    private void Repair(Rectangle area, string reason)
    {
        if (area.Width <= 0 || area.Height <= 0) { return; }
        (_repairs ??= new(64)).Add(area);
        if (ScrollCopyResult == "Copied") { ScrollCopyResult = reason; }
    }

    private static string? CheckPaint(CopySnapshot previous, CopySnapshot current, CopyRow before, CopyRow after,
        Point move, Rectangle source, Rectangle destination)
    {
        if (before.Blocks || after.Blocks) { return "Repair: dirty, pinned or overflowing row"; }
        if (before.Count != after.Count || before.Mark != after.Mark || before.Outline != after.Outline ||
            (!before.Mark.IsEmpty || before.Outline) && !ClipsTranslate(before.MarkBounds, after.MarkBounds, move, source, destination))
        {
            return "Repair: row contents, hover or focus changed";
        }
        for (var index = 0; index < before.Count; index++)
        {
            var old = previous.Nodes[before.Start + index];
            var next = current.Nodes[after.Start + index];
            if (!old.Clip.IntersectsWith(source) && !next.Clip.IntersectsWith(destination)) { continue; }
            var moved = old.Bounds;
            moved.Offset(move);
            if (!old.Translatable || !next.Translatable) { return "Repair: position-dependent or external paint"; }
            if (old.Control != next.Control || old.Parent != next.Parent ||
                old.Attachment != next.Attachment || moved != next.Bounds)
            {
                return "Repair: control geometry or binding changed";
            }
            if (!ClipsTranslate(old.Clip, next.Clip, move, source, destination)) { return "Repair: control geometry or binding changed"; }
        }
        return null;
    }

    private static bool SameFrame(CopyIdentity old, CopyIdentity next) =>
        ReferenceEquals(old.Source, next.Source) && ReferenceEquals(old.Order, next.Order) && old == next;

    private static bool ClipsTranslate(Rectangle old, Rectangle next, Point move, Rectangle source, Rectangle destination)
    {
        old.Intersect(source);
        next.Intersect(destination);
        if (old.Width == 0 || old.Height == 0) { return next.Width == 0 || next.Height == 0; }
        old.Offset(move);
        return old == next;
    }

    private readonly record struct CopyIdentity(ItemSource Source, IItemOrderSnapshot Order, int Version, int Generation, int Attachment,
        Rectangle Bounds, Rectangle Area, float Scale, float Width, float Height, Theme Theme, Color Backdrop);

    private readonly record struct CopyRow(Rectangle Bounds, Rectangle MarkBounds, Color Mark, bool Outline,
        int Start, int Count, bool Blocks);
    private readonly record struct CopyNode(Control Control, Control? Parent, Rectangle Bounds, Rectangle Clip, int Attachment,
        bool Translatable);

    private sealed class CopySnapshot
    {
        internal CopyIdentity Identity { get; private set; }
        internal long PixelOffset { get; private set; }
        internal Dictionary<long, CopyRow> Rows { get; } = [];
        internal List<CopyNode> Nodes { get; } = [];

        internal void Clear()
        {
            Identity = default;
            Rows.Clear();
            Nodes.Clear();
        }

        internal void Capture(VirtualItemsView view, CopyIdentity identity)
        {
            Identity = identity;
            PixelOffset = view._viewport.PixelY;
            bool focused = view.ReceivesKeyboard;
            foreach (var item in view._items)
            {
                if (!view.IsPresented(item)) { continue; }
                var clip = Rectangle.Intersect(item.Control.PhysicalBounds, identity.Area);
                var mark = view.RowFill(item.Index, identity.Theme, focused);
                bool outline = view._focusOutline && focused && item.Index == view.FocusedIndex;
                var slot = PhysicalSlot(item.Bounds, identity);
                var markBounds = mark.IsEmpty && !outline ? Rectangle.Empty : Rectangle.Intersect(slot, identity.Area);
                var bounds = markBounds.Width <= 0 || markBounds.Height <= 0 ? clip : Rectangle.Union(clip, markBounds);
                if (bounds.Width <= 0 || bounds.Height <= 0) { continue; }
                var start = Nodes.Count;
                CaptureNode(item.Control, clip);
                var blocks = item.Dirty || view.IsPinned(item) || !slot.Contains(clip);
                Rows.Add(item.Binding.Key, new(bounds, markBounds, mark, outline, start, Nodes.Count - start, blocks));
            }
        }

        private static Rectangle PhysicalSlot(RectangleF slot, CopyIdentity identity)
        {
            var origin = identity.Bounds.Location;
            var scale = identity.Scale;
            return Rectangle.FromLTRB(origin.X + LayoutRounding.RoundPhysical(slot.Left * scale),
                origin.Y + LayoutRounding.RoundPhysical(slot.Top * scale), origin.X + LayoutRounding.RoundPhysical(slot.Right * scale),
                origin.Y + LayoutRounding.RoundPhysical(slot.Bottom * scale));
        }

        private void CaptureNode(Control control, Rectangle clip)
        {
            clip.Intersect(control.PhysicalBounds);
            if (!control.Visible) { clip = Rectangle.Empty; }
            Nodes.Add(new(control, control.Parent, control.PhysicalBounds, clip, control.Attachment, control.HasTranslatablePaint()));
            foreach (var child in control.Children) { CaptureNode(child, clip); }
        }
    }
}
