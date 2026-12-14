using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

internal sealed class DesignMoveGeometry
{
    private readonly Dictionary<Control, Rectangle> _bounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Control, (Rectangle Source, Rectangle Destination)> _clips = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Control, Color>? _fills;
    private Dictionary<Control, DesignPaintCommand[]>? _localPaint;
    private Dictionary<ScrollBar, RectangleF>? _scrollThumbs;
    private Dictionary<Grid, GridLayout>? _gridSeparators;
    private Dictionary<TextField, TextFieldResizePaint>? _editors;
    internal TabResizePaint? TabResize { get; private set; }
    internal ItemResizePaint? ItemResize { get; private set; }
    private readonly DamageRegion _source = new(64);
    private readonly DamageRegion _destination = new(64);
    private int _commitReaders;

    internal bool IsReadByCommit => _commitReaders != 0;

    internal void RetainForCommit() => _commitReaders++;

    internal void ReleaseFromCommit() => _commitReaders--;

    internal void Update(Dictionary<Control, Rectangle> bounds, Dictionary<Control, Color>? fills = null,
        Dictionary<ScrollBar, RectangleF>? scrollThumbs = null,
        TabResizePaint? tabResize = null, ItemResizePaint? itemResize = null, Dictionary<TextField, TextFieldResizePaint>? editors = null,
        Dictionary<Control, DesignPaintCommand[]>? localPaint = null, Dictionary<Grid, GridLayout>? gridSeparators = null)
    {
        _fills = fills;
        _localPaint = localPaint;
        TabResize = tabResize;
        ItemResize = itemResize;
        _editors?.Clear();
        if (editors is { Count: > 0 })
        {
            _editors ??= new(ReferenceEqualityComparer.Instance);
            foreach (var (editor, layout) in editors) { _editors.Add(editor, layout); }
        }
        _gridSeparators?.Clear();
        if (gridSeparators is { Count: > 0 })
        {
            _gridSeparators ??= new(ReferenceEqualityComparer.Instance);
            foreach (var (grid, layout) in gridSeparators) { _gridSeparators.Add(grid, layout); }
        }
        _scrollThumbs?.Clear();
        if (scrollThumbs is { Count: > 0 })
        {
            _scrollThumbs ??= new(ReferenceEqualityComparer.Instance);
            foreach (var (bar, thumb) in scrollThumbs) { _scrollThumbs.Add(bar, thumb); }
        }
        _bounds.Clear();
        _clips.Clear();
        _source.Clear();
        _destination.Clear();
        foreach (var (control, rectangle) in bounds) { _bounds.Add(control, rectangle); }
        foreach (Control control in _bounds.Keys)
        {
            var source = Clip(control, projected: false);
            var destination = Clip(control);
            _clips.Add(control, (source, destination));
            _source.Add(source);
            _destination.Add(destination);
        }
    }

    internal ReadOnlySpan<DesignPaintCommand> LocalPaint(Control control) =>
        _localPaint?.GetValueOrDefault(control);

    internal GridLayout? GridSeparators(Grid grid) => _gridSeparators?.GetValueOrDefault(grid);

    internal bool TryGetFill(Control control, out Color color)
    {
        color = default;
        return _fills?.TryGetValue(control, out color) == true;
    }

    internal bool TryGetScrollThumb(ScrollBar bar, out RectangleF thumb)
    {
        thumb = default;
        return _scrollThumbs?.TryGetValue(bar, out thumb) == true;
    }

    internal TextFieldResizePaint? EditorResize(Control? control) =>
        control is TextField field && _editors?.TryGetValue(field, out var editor) == true ? editor : null;

    internal bool ShowsScrollPart(Control control) => control switch
    {
        ScrollBar bar => _scrollThumbs?.ContainsKey(bar) == true,
        ScrollCorner => _bounds.TryGetValue(control, out var bounds) && bounds.Width > 0 && bounds.Height > 0,
        _ => false,
    };

    internal Rectangle Bounds(Control control) => _bounds.GetValueOrDefault(control, control.PhysicalBounds);

    internal Rectangle Clip(Control control, bool projected = true)
    {
        var clip = projected ? Bounds(control) : control.PhysicalBounds;
        for (var parent = control.Parent; parent is not null; parent = parent.Parent)
        {
            clip = Rectangle.Intersect(clip, projected ? Bounds(parent) : parent.PhysicalBounds);
        }
        return clip;
    }

    internal bool MatchesStockProjection(DesignMoveGeometry other) =>
        Matches(other._bounds, other._scrollThumbs, other.TabResize, other.ItemResize, other._editors, other._gridSeparators);

    internal bool Matches(Dictionary<Control, Rectangle> bounds, Dictionary<ScrollBar, RectangleF>? scrollThumbs = null,
        TabResizePaint? tabResize = null, ItemResizePaint? itemResize = null,
        Dictionary<TextField, TextFieldResizePaint>? editors = null, Dictionary<Grid, GridLayout>? gridSeparators = null)
    {
        if (TabResize != tabResize || ItemResize != itemResize || !MatchesEditorResizes(editors) ||
            _bounds.Count != bounds.Count ||
            (_scrollThumbs?.Count ?? 0) != (scrollThumbs?.Count ?? 0) ||
            !MatchesGridSeparators(gridSeparators)) { return false; }
        if (scrollThumbs is not null)
        {
            foreach (var (bar, thumb) in scrollThumbs)
            {
                if (!TryGetScrollThumb(bar, out var previousThumb) || previousThumb != thumb) { return false; }
            }
        }
        foreach (var (control, rectangle) in bounds)
        {
            if (!_bounds.TryGetValue(control, out var previous) || rectangle != previous) { return false; }
            if (_clips[control] != (Clip(control, projected: false), Clip(control))) { return false; }
        }
        return true;
    }

    private bool MatchesEditorResizes(Dictionary<TextField, TextFieldResizePaint>? editors)
    {
        if ((_editors?.Count ?? 0) != (editors?.Count ?? 0)) { return false; }
        if (editors is null) { return true; }
        foreach (var (editor, paint) in editors)
        {
            if (EditorResize(editor) != paint) { return false; }
        }
        return true;
    }

    private bool MatchesGridSeparators(Dictionary<Grid, GridLayout>? separators)
    {
        if ((_gridSeparators?.Count ?? 0) != (separators?.Count ?? 0)) { return false; }
        if (separators is null) { return true; }
        foreach (var (grid, layout) in separators)
        {
            if (GridSeparators(grid) is not { } prior || !layout.SameSeparatorGeometry(prior)) { return false; }
        }
        return true;
    }

    internal bool MatchesLiveLayout()
    {
        foreach (var (control, rectangle) in _bounds)
        {
            if (control.PhysicalBounds != rectangle || WindowFrame.ClipOf(control) != _clips[control].Destination) { return false; }
        }
        if (_gridSeparators is not null)
        {
            foreach (var (grid, layout) in _gridSeparators)
            {
                if (!grid.MatchesTrackSeparators(layout)) { return false; }
            }
        }
        return true;
    }

    internal bool Covers(Rectangle area) => _source.Intersects(area) || _destination.Intersects(area);

    internal void AddDamage(SurfaceRoot root)
    {
        root.Damage.Add(_source);
        root.Damage.Add(_destination);
    }

    internal void ForwardDamage(SurfaceRoot root)
    {
        foreach (var area in _source.Rectangles.Span)
        {
            if (!root.Damage.Intersects(area)) { continue; }
            root.Damage.Add(_destination);
            return;
        }
    }
}

internal readonly record struct TabResizePaint(TabStrip Strip, float Offset);

internal readonly record struct DesignPaintCommand(RectangleF Bounds, Color Color, Drawing.Icon? Icon = null,
    Drawing.DrawingSequence? Sequence = null);
