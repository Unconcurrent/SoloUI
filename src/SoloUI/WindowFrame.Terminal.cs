using System.Drawing;
using SoloUI.Controls.Terminal;
using SoloUI.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private bool _recordTerminalPaint;
    private Dictionary<TerminalControl, TerminalPaint>? _terminalCandidate;
    private Dictionary<TerminalControl, TerminalPaint>? _terminalPending;

    private HashSet<TerminalControl>? _terminalScrollCandidates;
    private DamageRegion? _terminalScrollRepair;
    private int _terminalScrollEpoch;
    private bool _terminalScrollApplied;

    internal void RecordTerminalScrollPaint(Canvas canvas, TerminalControl pane)
    {
        if (!_recordTerminalPaint || !ReferenceEquals(canvas, _canvas) || _tracker is not { } tracker) { return; }
        if (canvas.PhysicalOrigin.X != pane.PhysicalBounds.Left || canvas.PhysicalOrigin.Y != pane.PhysicalBounds.Top) { return; }
        pane.StageScrollPaint(tracker.Generation, _terminalScrollEpoch);
        (_terminalScrollCandidates ??= []).Add(pane);
    }

    private void CommitTerminalScrollPaint()
    {
        if (_terminalScrollCandidates is not { } candidates) { return; }
        foreach (var pane in candidates) { pane.CommitScrollPaint(); }
        candidates.Clear();
    }

    private void ApplyTerminalScrollMoves(SurfaceRoot window, Size size, int generation, float scale, Rectangle priorRing)
    {
        var moves = window.ScrollMoves;
        foreach (var move in moves)
        {
            if (!move.Terminal || move.Viewport is not TerminalControl pane ||
                pane.Surface != window || !pane.IsVisibleInTree) { continue; }

            var viewport = pane.ScrollPaintViewport;
            var area = pane.ScrollCopyArea;
            var repair = _terminalScrollRepair ??= new(64);
            repair.Clear();
            if (!_recordTerminalPaint || _needsCompleteRepaint || area.IsEmpty || OverlappingScroll(moves, in move) ||
                !CanTranslateViewport(window, in move, area, size, scale, priorRing) ||
                !pane.TryPlanViewportScroll(generation, _terminalScrollEpoch, window.Damage, repair, out var offset))
            {
                window.AddDamage(viewport);
                continue;
            }

            if (_image is { } image) { CopyWithin(image, area, offset); }
            else { _rasterScrolls.Add(new(area, offset)); }
            window.Damage.Add(repair);
            AddExposed(window, area, offset);
            if (viewport.Right > area.Right)
            {
                window.AddDamage(Rectangle.FromLTRB(area.Right, viewport.Top, viewport.Right, viewport.Bottom));
            }
            _copied.Add(area);
            _terminalScrollApplied = true;
        }
    }

    internal void RecordTerminalPaint(Canvas canvas, TerminalControl pane, TerminalPaint paint)
    {
        if (_recordTerminalPaint && ReferenceEquals(canvas, _canvas))
            (_terminalCandidate ??= [])[pane] = paint;
    }

    private void CommitTerminalPaint()
    {
        if (_terminalCandidate is not { Count: > 0 } candidate) return;
        var pending = _terminalPending ??= [];
        foreach (var (pane, paint) in candidate) pending[pane] = paint;
        candidate.Clear();
    }

    private void PresentTerminalPaint()
    {
        if (_terminalPending is not { Count: > 0 } pending) return;
        foreach (var (pane, paint) in pending)
        {
            pane.DeliverPaint(paint with { Paint = PresentedPaintVersion });
            if (_cyclesWindow != 0 && TerminalCyclesTrace.Log.IsEnabled() && paint.Attachment == pane.Attachment &&
                pane.IsVisibleInTree && !pane.IsDisposingOrDisposed)
                TerminalCyclesTrace.Log.Work(_cyclesWindow, (long)PresentedPaintVersion, paint.CycleBytes,
                    paint.ViewportTop, paint.Rows, paint.Columns, paint.CycleHead, paint.CycleTail);
        }
        pending.Clear();
    }
}
