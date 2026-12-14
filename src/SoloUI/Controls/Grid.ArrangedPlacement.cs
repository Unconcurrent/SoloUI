using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI.Controls;

public partial class Grid
{
    // The track solver drops its child references after arrange. Keep only weak child keys for the settled stamps.
    private ConditionalWeakTable<Control, ArrangedPlacement>? _arrangedPlacements;

    private void RecordArrangedPlacement(Control child, GridSlot slot, int version, int attachment, int parentRevision)
    {
        var placements = _arrangedPlacements ??= new();
        var record = placements.GetValue(child, static _ => new());
        record.Slot = new(version, attachment, slot.Row, slot.Column, slot.RowSpan, slot.ColumnSpan);
        record.ParentRevision = parentRevision;
    }

    internal GridCellPlacement? ReadArrangedPlacement(Control child)
    {
        if (!_arrangedTracksValid || IsLayoutDirty || IsMeasureDirty || child.Parent != this || !child.Visible ||
            _arrangedPlacements is not { } placements || !placements.TryGetValue(child, out var record) ||
            record.ParentRevision != child.ParentRevision)
        {
            return null;
        }
        var slot = record.Slot;
        return slot.Version == _arrangedTrackVersion && slot.Attachment == child.Attachment ? slot : null;
    }

    internal SizeF ReadDesignTrackLimits(Control child, SizeF room)
    {
        if (ReadArrangedPlacement(child) is not { } slot) { return new(float.PositiveInfinity, float.PositiveInfinity); }
        return new(HasFixedTrackExtent(_columnWidths, ArrangedColumns.Length, slot.Column, slot.ColumnSpan, horizontal: true)
                ? room.Width : float.PositiveInfinity,
            HasFixedTrackExtent(_rowHeights, ArrangedRows.Length, slot.Row, slot.RowSpan, horizontal: false)
                ? room.Height : float.PositiveInfinity);
    }

    private bool HasFixedTrackExtent(IReadOnlyList<GridLength> tracks, int count, int start, int span, bool horizontal)
    {
        if (span < 1 || start < 0 || start > count - span) { return false; }
        var fallback = horizontal ? GridLengthKind.Share : GridLengthKind.Auto;
        bool independentBudget = HasIndependentDesignExtent(horizontal);
        bool includesShare = false;
        for (int index = start; index < start + span; index++)
        {
            var kind = index < tracks.Count ? tracks[index].Kind : fallback;
            if (kind == GridLengthKind.Auto || kind == GridLengthKind.Share && !independentBudget) { return false; }
            includesShare |= kind == GridLengthKind.Share;
        }
        if (!includesShare) { return true; }
        // A fixed budget of Fixed and Share tracks cannot change through a child request.
        for (int index = 0; index < count; index++)
        {
            if ((index < tracks.Count ? tracks[index].Kind : fallback) == GridLengthKind.Auto) { return false; }
        }
        return true;
    }

    private sealed class ArrangedPlacement
    {
        internal GridCellPlacement Slot;
        internal int ParentRevision;
    }
}

internal readonly record struct GridCellPlacement(int Version, int Attachment, int Row, int Column, int RowSpan, int ColumnSpan);
