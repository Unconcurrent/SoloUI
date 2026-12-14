using System.Drawing;

namespace SoloUI;

/// <summary>The Dock and Anchor layout of section 12, shared by the window's default layout and the panel.</summary>
/// <remarks>
/// Docked children take space in child order, the first taking the outer edge, and Dock wins over Anchor. An anchored
/// child's placement is recorded in logical units the first time it is arranged, and every later arrangement is computed
/// from that record, not from previously rounded results, so repeated resizes never drift.
/// </remarks>
internal static class DockAnchorLayout
{
    /// <summary>Measures the children of <paramref name="container"/> and returns the content size, padding excluded.</summary>
    public static SizeF Measure(Control container, SizeF available) => Measure(container, available, out _);

    internal static SizeF Measure(Control container, SizeF available, out bool responsiveChildren)
    {
        var pass = new LivePass();
        var measured = Measure(container, available, ref pass);
        responsiveChildren = pass.ResponsiveChildren;
        return measured;
    }

    internal static SizeF Measure<T>(Control container, SizeF available, ref T pass) where T : struct, IMeasurePass
    {
        float left = container.Padding.Left;
        float usedWidth = 0, usedHeight = 0, width = 0, height = 0, anchoredWidth = 0, anchoredHeight = 0;
        foreach (var child in container.PublicChildren)
        {
            // Invisible controls take no room, docked ones included.
            if (!child.Visible)
            {
                pass.Measure(child, SizeF.Empty);
                continue;
            }

            if (child.Dock == Edges.None)
            {
                // Section 12: an undocked child sits at its Location, its margin outside, so the container covers that extent.
                var desired = pass.Measure(child, new SizeF(float.PositiveInfinity, float.PositiveInfinity));
                var placement = pass.AnchorPlacement(child, out var parentSize);
                if (!parentSize.IsEmpty && float.IsFinite(available.Width) &&
                    KeepsNaturalHeight(child.Anchor) && pass.UsesWidthDependentHeight(child))
                {
                    var room = new RectangleF(container.Padding.Left, 0, available.Width, parentSize.Height);
                    desired.Height = AnchorSlot(child, room, placement, desired, parentSize, true, ref pass).Height;
                }
                anchoredWidth = MathF.Max(anchoredWidth, placement.X + desired.Width);
                anchoredHeight = MathF.Max(anchoredHeight, placement.Y + desired.Height);
                continue;
            }

            var offer = new SizeF(MathF.Max(0, available.Width - usedWidth), MathF.Max(0, available.Height - usedHeight));
            var size = pass.Measure(child, offer);
            switch (child.Dock)
            {
                case Edges.Left or Edges.Right:
                    float sideWidth = Math.Min(size.Width, offer.Width);
                    float sideX = child.Dock == Edges.Right && float.IsFinite(offer.Width) ? left + offer.Width - sideWidth : left;
                    float sideHeight = HeightForWidth(child, sideX, sideWidth, size.Height, ref pass);
                    if (child.Dock == Edges.Left) { left += sideWidth; }
                    height = MathF.Max(height, usedHeight + sideHeight);
                    usedWidth += size.Width;
                    break;
                case Edges.Top or Edges.Bottom:
                    width = MathF.Max(width, usedWidth + size.Width);
                    usedHeight += HeightForWidth(child, left, offer.Width, size.Height, ref pass);
                    break;
                default:
                    width = MathF.Max(width, usedWidth + size.Width);
                    height = MathF.Max(height, usedHeight + HeightForWidth(child, left, offer.Width, size.Height, ref pass));
                    break;
            }
        }

        return new SizeF(
            MathF.Max(MathF.Max(width, usedWidth), anchoredWidth), MathF.Max(MathF.Max(height, usedHeight), anchoredHeight));
    }

    /// <summary>Arranges the children of <paramref name="container"/> inside <paramref name="content"/>, its area minus padding.</summary>
    public static void Arrange(Control container, RectangleF content)
    {
        var pass = new LivePass();
        Arrange(container, content, ref pass);
    }

    internal static void Arrange<T>(Control container, RectangleF content, ref T pass) where T : struct, IPass
    {
        var remaining = content;
        foreach (var child in container.PublicChildren)
        {
            if (!child.Visible)
            {
                pass.Arrange(child, new RectangleF(content.Location, SizeF.Empty), null);
                continue;
            }

            if (child.Dock == Edges.None)
            {
                ArrangeAnchored(child, content, ref pass);
                continue;
            }

            var desired = pass.DesiredSize(child);
            RectangleF slot;
            switch (child.Dock)
            {
                case Edges.Left:
                    slot = new RectangleF(remaining.X, remaining.Y, MathF.Min(desired.Width, remaining.Width), remaining.Height);
                    remaining = RectangleF.FromLTRB(slot.Right, remaining.Top, remaining.Right, remaining.Bottom);
                    break;
                case Edges.Right:
                    var right = MathF.Min(desired.Width, remaining.Width);
                    slot = new RectangleF(remaining.Right - right, remaining.Y, right, remaining.Height);
                    remaining = RectangleF.FromLTRB(remaining.Left, remaining.Top, slot.Left, remaining.Bottom);
                    break;
                case Edges.Top:
                    var topHeight = HeightForWidth(child, remaining.X, remaining.Width, desired.Height, ref pass);
                    slot = new RectangleF(remaining.X, remaining.Y, remaining.Width, MathF.Min(topHeight, remaining.Height));
                    remaining = RectangleF.FromLTRB(remaining.Left, slot.Bottom, remaining.Right, remaining.Bottom);
                    break;
                case Edges.Bottom:
                    var bottomHeight = HeightForWidth(child, remaining.X, remaining.Width, desired.Height, ref pass);
                    var bottom = MathF.Min(bottomHeight, remaining.Height);
                    slot = new RectangleF(remaining.X, remaining.Bottom - bottom, remaining.Width, bottom);
                    remaining = RectangleF.FromLTRB(remaining.Left, remaining.Top, remaining.Right, slot.Top);
                    break;
                default:
                    slot = remaining;
                    remaining = new RectangleF(remaining.X, remaining.Y, 0, 0);
                    break;
            }

            pass.Arrange(child, slot, child.Dock);
        }
    }

    private static void ArrangeAnchored<T>(Control child, RectangleF content, ref T pass) where T : struct, IPass
    {
        var placement = pass.AnchorPlacement(child, out var parentSize);
        if (parentSize.IsEmpty)
        {
            // Anchors are relative to the content size at the first arrangement after the location changed.
            parentSize = content.Size;
            pass.RecordAnchorSize(child, parentSize);
        }

        bool responsive = KeepsNaturalHeight(child.Anchor) && pass.UsesWidthDependentHeight(child);
        pass.Arrange(child, AnchorSlot(child, content, placement, pass.DesiredSize(child), parentSize, responsive, ref pass), Edges.None);
    }

    private static float HeightForWidth<T>(Control child, float x, float width, float measuredHeight, ref T pass)
        where T : struct, IMeasurePass =>
        float.IsFinite(width) && pass.UsesWidthDependentHeight(child)
            ? pass.HeightForWidth(child, x, width, measuredHeight) : measuredHeight;

    internal interface IMeasurePass
    {
        SizeF Measure(Control control, SizeF available);
        bool UsesWidthDependentHeight(Control control);
        float HeightForWidth(Control control, float x, float width, float height) => control.HeightForSlotWidth(x, width, height);
        RectangleF AnchorPlacement(Control control, out SizeF parentSize);
    }

    internal interface IPass : IMeasurePass
    {
        SizeF DesiredSize(Control control);
        void RecordAnchorSize(Control control, SizeF size);
        void Arrange(Control control, RectangleF slot, Edges? dock);
    }

    private struct LivePass : IPass
    {
        internal bool ResponsiveChildren { get; private set; }

        public SizeF Measure(Control control, SizeF available)
        {
            var desired = control.Measure(available);
            ResponsiveChildren |= control.Visible && control.HasWidthDependentAutoHeight;
            return desired;
        }
        public SizeF DesiredSize(Control control) => control.DesiredSize;
        public bool UsesWidthDependentHeight(Control control) => control.HasWidthDependentAutoHeight;
        public RectangleF AnchorPlacement(Control control, out SizeF parentSize) => control.AnchorPlacement(out parentSize);
        public void RecordAnchorSize(Control control, SizeF size) => control.SetAnchorParentSize(size);
        public void Arrange(Control control, RectangleF slot, Edges? dock) => control.ArrangeExact(slot, dock);
    }

    internal readonly struct SettledMeasurePass : IMeasurePass
    {
        public SizeF Measure(Control control, SizeF available) => control.DesiredSize;
        public bool UsesWidthDependentHeight(Control control) => control.HasWidthDependentAutoHeight;
        public RectangleF AnchorPlacement(Control control, out SizeF parentSize) => control.AnchorPlacement(out parentSize);
    }

    internal static RectangleF AnchorSlot(Control child, RectangleF content, RectangleF placement, SizeF desired,
        SizeF parentSize, bool useWidthDependentHeight = true)
    {
        var pass = default(SettledMeasurePass);
        return AnchorSlot(child, content, placement, desired, parentSize, useWidthDependentHeight, ref pass);
    }

    private static RectangleF AnchorSlot<T>(Control child, RectangleF content, RectangleF placement, SizeF desired,
        SizeF parentSize, bool useWidthDependentHeight, ref T pass) where T : struct, IMeasurePass
    {
        var anchor = child.Anchor;
        var (x, width) = Axis(placement.X, placement.Width, desired.Width, parentSize.Width, content.Width,
            (anchor & Edges.Left) != 0, (anchor & Edges.Right) != 0);
        float wantedHeight = useWidthDependentHeight && KeepsNaturalHeight(anchor)
            ? pass.HeightForWidth(child, content.X + x, width, desired.Height) : desired.Height;
        var (y, height) = Axis(placement.Y, placement.Height, wantedHeight, parentSize.Height, content.Height,
            (anchor & Edges.Top) != 0, (anchor & Edges.Bottom) != 0);
        return new RectangleF(content.X + x, content.Y + y, width, height);
    }

    private static bool KeepsNaturalHeight(Edges anchor) => (anchor & (Edges.Top | Edges.Bottom)) != (Edges.Top | Edges.Bottom);

    // One axis of the anchoring table: both edges keep both gaps by resizing, one edge keeps its gap, neither keeps the
    // offset from the centre. Sizes never become negative; when limits prevent both gaps, the leading edge stays.
    private static (float Position, float Size) Axis(
        float recorded, float recordedSize, float desired, float recordedParent, float parent, bool leading, bool trailing)
    {
        if (leading && trailing)
        {
            var trailingGap = recordedParent - (recorded + recordedSize);
            return (recorded, MathF.Max(0, parent - recorded - trailingGap));
        }

        if (trailing)
        {
            var trailingGap = recordedParent - (recorded + recordedSize);
            return (parent - trailingGap - desired, desired);
        }

        if (leading)
        {
            return (recorded, desired);
        }

        var centreOffset = recorded + (recordedSize / 2) - (recordedParent / 2);
        return ((parent / 2) + centreOffset - (desired / 2), desired);
    }
}
