using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class VirtualItemsView
{
    internal VirtualItemsPresentation? SettledPresentation
    {
        get
        {
            if (_settledItems is not { } settled || Surface is null || !IsVisibleInTree ||
                settled.Attachment != Attachment || settled.Frame != _layout ||
                !IsCurrent(_source, settled.Revision, settled.OrderVersion)) { return null; }

            for (Control? control = this; control is not null; control = control.Parent)
            {
                if (control.IsLayoutDirty) { return null; }
            }
            return settled.Presentation;
        }
    }

    private void CaptureSettledItems(SurfaceRoot surface, ItemSource? source, int? version, int revision, int attachment,
        int count, PlacedRows placed)
    {
        if (Surface != surface || Attachment != attachment || placed.Frame != _layout ||
            !IsCurrent(source, revision, version)) { return; }

        RectangleF? sample = placed.Sample is { } item && IsPresented(item) && !item.Operation.IsParked
            ? item.Control.Bounds : null;
        _settledItems = new(attachment, placed.Frame, revision, version, count, new(_area, _columns, new(_itemWidth, _estimatedHeight),
            _gap, _estimated, RealizedCount, placed.Presented, placed.Parked, placed.ParkedPins, sample));
    }

    private struct PlacedRows(int frame)
    {
        internal readonly int Frame = frame;
        internal int Presented;
        internal int Parked;
        internal int ParkedPins;
        internal RealizedItem? Sample;

        internal void Present(RealizedItem item, RectangleF viewport)
        {
            Presented++;
            if ((Sample is null || item.Index < Sample.Index) && item.Control.Visible &&
                item.Control.Bounds is { Width: > 0, Height: > 0 } bounds && bounds.IntersectsWith(viewport))
            {
                Sample = item;
            }
        }

        internal void Park(bool pinned)
        {
            if (pinned) { ParkedPins++; }
            else { Parked++; }
        }
    }

    private readonly record struct SettledItems(int Attachment, int Frame, int Revision, int? OrderVersion, int Count,
        VirtualItemsPresentation Presentation);
}

internal readonly record struct VirtualItemsPresentation(SizeF Viewport, int Columns, SizeF Nominal, float Gap, bool Estimated,
    int Realized, int Presented, int Parked, int ParkedPins, RectangleF? Sample);
