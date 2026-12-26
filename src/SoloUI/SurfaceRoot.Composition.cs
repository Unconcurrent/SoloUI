using System.Drawing;

namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    private Dictionary<VisualPart, VisualCoverage>? _visualCoverage;
    private int _visualGeometry;
    private bool _visualPending;
    private bool _visualStaged;
    private bool _visualProjection;
    private bool _visualStageOpen;
    private bool _visualChangedAfterStage;
    private DamageRegion? _visualLateDamage;

    internal void TrackVisual(VisualPart part)
    {
        if ((_visualCoverage ??= []).TryAdd(part, new(Dirty: true))) { RequestVisualFrame(part); }
    }

    internal void UntrackVisual(VisualPart part)
    {
        if (_visualCoverage?.Remove(part, out var entry) != true) { return; }
        part.Owner?.VisualPaintChanged();
        if (_visualStageOpen) { AddLateVisualDamage(entry.Completed); }
        else { AddDamage(entry.Completed); }
        RequestVisualFrame(part);
    }

    internal void InvalidateVisual(VisualPart part)
    {
        if (_visualCoverage?.TryGetValue(part, out var entry) != true) { return; }
        _visualCoverage[part] = entry with { Dirty = true };
        RequestVisualFrame(part);
    }

    private void RequestVisualFrame(VisualPart part)
    {
        if (_visualStageOpen)
        {
            _visualChangedAfterStage = true;
            // A painter may have used the old or newly changed part during this pass.
            // Repair its containing clip without mutating the Canvas's borrowed damage.
            if (part.Owner is { } owner) { AddLateVisualDamage(WindowFrame.ClipOf(owner)); }
        }
        _visualPending = true;
        RequestFrame();
    }

    private void AddLateVisualDamage(Rectangle area) => (_visualLateDamage ??= new(64)).Add(area);

    internal void StageVisualCoverage(bool completeRepaint, bool ordinary)
    {
        _visualStageOpen = true;
        _visualChangedAfterStage = false;
        _visualStaged = false;
        if (_visualLateDamage is { } late)
        {
            Damage.Add(late);
            late.Clear();
        }
        if (_visualCoverage is not { Count: > 0 } entries) { return; }
        if (!ordinary)
        {
            _visualProjection = true;
            foreach (var (part, entry) in entries)
            {
                if (entry.Dirty && part.Owner is { } owner)
                {
                    AddDamage(entry.Completed);
                    AddDamage(WindowFrame.ClipOf(owner));
                    RequestPaint(owner, restrictHoverPaint: false);
                }
            }
            return;
        }

        bool geometryChanged = completeRepaint || _visualProjection ||
            GeometryVersion != _visualGeometry || ScrollMoves.Count != 0;
        if (!_visualPending && !geometryChanged) { return; }

        _visualStaged = true;
        foreach (var (part, entry) in entries)
        {
            if (!entry.Dirty && !geometryChanged) { continue; }
            var final = VisualFootprint(part);
            if (entry.Dirty || _visualProjection)
            {
                part.Owner?.VisualPaintChanged();
                AddDamage(entry.Completed);
                AddDamage(final);
            }
            entries[part] = entry with { Settled = final };
        }
    }

    internal void FinishVisualCoverage(bool commit)
    {
        _visualStageOpen = false;
        if (_visualChangedAfterStage) { RequestFrame(); }
        else if (commit) { CommitVisualCoverage(); }
    }

    private void CommitVisualCoverage()
    {
        if (!_visualStaged || _visualCoverage is not { } entries) { return; }
        foreach (var (part, entry) in entries) { entries[part] = entry with { Completed = entry.Settled, Dirty = false }; }
        _visualGeometry = GeometryVersion;
        _visualPending = false;
        _visualProjection = false;
        _visualStaged = false;
    }

    private Rectangle VisualFootprint(VisualPart part)
    {
        if (part.Owner is not { } owner || owner.Surface != this || !owner.IsVisibleInTree ||
            part.PaintBounds is not { Width: > 0, Height: > 0 } bounds)
        {
            return Rectangle.Empty;
        }
        return Rectangle.Intersect(owner.ProjectChildDeviceBounds(bounds), WindowFrame.ClipOf(owner));
    }

    private readonly record struct VisualCoverage(Rectangle Completed = default, Rectangle Settled = default, bool Dirty = false);
}
