using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    public bool OfferMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_pressedPage is not { } page || _pressedClose || !IsPressLive(page) ||
            Window is not { } window || Surface is not { } surface ||
            _view.Pages.IndexOf(page) is not (var origin and >= 0) || origin >= _count ||
            !surface.Router.ClaimDrag(this, e.Gesture))
        {
            return false;
        }

        BeginHeaderDrag(page, origin, window, e.WindowPosition);
        return true;
    }

    private void BeginHeaderDrag(TabPage page, int origin, Window window, PointF position)
    {
        // The stationary headers retain their order. Measure their midpoints once with the dragged slot removed.
        var headers = LiveHeaders;
        var separators = new float[_count - 1];
        float left = 0;
        for (int index = 0, next = 0; index < _count; index++)
        {
            if (index == origin) { continue; }
            float width = headers.End(index) - headers.Start(index);
            separators[next++] = left + width / 2;
            left += width;
        }

        var overlay = new DragOverlay(window, this, page, TabBounds(origin).Size, _pressHotspot);
        var drag = new TabDrag(page, origin, _view.DesignPageOrderRevision, separators, overlay);
        _drag = drag;
        _view.HeaderDocking?.Begin(page, _selectedBeforePress);
        overlay.Follow(position);
        window.AddClientOverlay(overlay);
        Invalidate(Affects.Paint);
        FollowHeader(position);
    }

    public void CandidateEnded()
    {
    }

    internal override void CaptureEnded()
    {
        if (_touchHeader != 0) { return; }
        EndDrag(restore: true);
        _pressedPage = null;
        _press.Cancel();
        _emptyPress = null;
    }

    private bool IsDragLive(TabDrag drag) => IsPressLive(drag.Page) && _view.DesignPageOrderRevision == drag.OrderRevision;

    private void FollowHeader(PointF position)
    {
        if (_drag is not { } drag) { return; }
        if (!IsDragLive(drag) || _view.Pages.IndexOf(drag.Page) is not (var from and >= 0))
        {
            EndDrag(restore: false);
            return;
        }

        drag.Overlay.Follow(position);
        if (_view.HeaderDocking is { } docking)
        {
            var local = new PointF(position.X - WindowOrigin.X, position.Y - WindowOrigin.Y);
            int header = TabAt(local);
            bool inStrip = IsInReorderBand(position);
            docking.Preview(position, header >= 0 ? _view.Pages[header] : null, inStrip);
            if (!inStrip) return;
        }
        float x = Math.Clamp(position.X - WindowOrigin.X, 0, HeadersWidth);
        float left = x - _pressHotspot.X + Offset;
        float slack = 1 / (Surface?.Scale ?? 1f);
        int target = from;
        while (target > 0 && left < drag.Separators[target - 1] - slack) { target--; }
        while (target < drag.Separators.Length && left > drag.Separators[target] + slack) { target++; }
        if (target == from) { return; }
        drag.OrderRevision++;
        _view.MovePage(from, target);
    }

    private void FinishDrag(PointF? position, bool cancelStock = false)
    {
        if (_view.HeaderDocking is null)
        {
            EndDrag(restore: cancelStock);
            return;
        }

        bool inStrip = position is { } point && IsInReorderBand(point);
        if (inStrip && position is { } end) FollowHeader(end);
        EndDrag(restore: !inStrip, dockDrop: inStrip ? null : position);
    }

    private bool IsInReorderBand(PointF position) =>
        position.Y >= WindowOrigin.Y && position.Y < WindowOrigin.Y + LocalBounds.Height;

    internal bool TryInsertion(PointF point, out int index, out RectangleF marker)
    {
        index = 0;
        marker = RectangleF.Empty;
        var local = new PointF(point.X - WindowOrigin.X, point.Y - WindowOrigin.Y);
        if (!LocalBounds.Contains(local) || _count == 0) return false;
        if (local.X >= HeadersWidth) return TryAppendInsertion(out index, out marker);
        var headers = LiveHeaders;
        int first = headers.FirstVisible(Offset);
        if (first < 0) return false;
        index = first;
        float edge = 0;
        for (int tab = first; tab < _count; tab++)
        {
            var bounds = TabBounds(tab);
            if (bounds.Left >= HeadersWidth) break;
            float left = Math.Max(0, bounds.Left);
            float right = Math.Min(HeadersWidth, bounds.Right);
            if (local.X < (left + right) / 2)
            {
                index = tab;
                edge = left;
                break;
            }
            index = tab + 1;
            edge = right;
        }
        marker = InsertionMarker(edge, HeadersWidth);
        return marker.Height > 0;
    }

    internal bool TryAppendInsertion(out int index, out RectangleF marker)
    {
        index = _count;
        marker = _count == 0 || LocalBounds.Width < 2 ? RectangleF.Empty :
            InsertionMarker(Math.Min(LocalBounds.Width, TabBounds(_count - 1).Right), LocalBounds.Width);
        return !marker.IsEmpty;
    }

    private RectangleF InsertionMarker(float edge, float width) =>
        new(WindowOrigin.X + Math.Clamp(edge - 1, 0, Math.Max(0, width - 3)),
            WindowOrigin.Y + 2, Math.Min(3, width), Math.Max(0, LocalBounds.Height - 4));

    private void EndDrag(bool restore, PointF? dockDrop = null)
    {
        if (_drag is not { } drag) { return; }
        _drag = null;
        drag.Overlay.Owner?.CompositionIfAny?.Remove(drag.Overlay);
        bool live = IsDragLive(drag);
        if (restore && live && _view.Pages.IndexOf(drag.Page) is var current && current != drag.Origin)
        {
            _view.MovePage(current, drag.Origin);
        }
        RevealSelected();
        _view.HeaderDocking?.End(live ? dockDrop : null);
    }

    private sealed class TabDrag(TabPage page, int origin, int revision, float[] separators, DragOverlay overlay)
    {
        internal TabPage Page { get; } = page;
        internal int Origin { get; } = origin;
        internal int OrderRevision { get; set; } = revision;
        internal float[] Separators { get; } = separators;
        internal DragOverlay Overlay { get; } = overlay;
    }

    private sealed class DragOverlay(Window window, TabStrip strip, TabPage page, SizeF size, PointF hotspot) : VisualPart
    {
        internal void Follow(PointF pointer)
        {
            var room = window.LocalBounds.Size;
            float x = Math.Clamp(pointer.X - hotspot.X, 0, Math.Max(0, room.Width - size.Width));
            float y = Math.Clamp(pointer.Y - hotspot.Y, 0, Math.Max(0, room.Height - size.Height));
            SetPaintBounds(new RectangleF(x, y, size.Width, size.Height));
        }

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            var bounds = PaintBounds.GetValueOrDefault();
            var canvas = context.Canvas;
            var theme = strip.EffectiveTheme;
            using var clip = canvas.Clip(bounds);
            var header = strip.PrepareHeader(theme, bounds, page, selected: true, hovered: false);
            header.PaintFace(canvas);
            var caption = header.Caption;
            if (page.HeaderText.Length == 0 || caption.Width <= 0) { return; }
            canvas.DrawString(page.HeaderText, strip.Font, caption, header.CaptionInk,
                horizontalAlignment: strip.CaptionAlignment, verticalAlignment: Alignment.Center,
                trimming: TextTrimming.CharacterEllipsis);
        }
    }
}
