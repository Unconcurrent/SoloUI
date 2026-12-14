using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

/// <summary>Retains reusable logical path geometry, without drawing or storing painting commands.</summary>
public sealed class DrawingPath
{
    private readonly List<PathSegment> _segments = [];
    private bool _hasCurrentPoint;

    /// <summary>Creates an empty path.</summary>
    public DrawingPath()
    {
    }

    internal ReadOnlySpan<PathSegment> Segments => CollectionsMarshal.AsSpan(_segments);

    internal DrawingPath Snapshot()
    {
        var copy = new DrawingPath { _hasCurrentPoint = _hasCurrentPoint };
        copy._segments.AddRange(_segments);
        return copy;
    }

    internal void Place(DrawingPath source, PointF origin)
    {
        _segments.Clear();
        _segments.EnsureCapacity(source._segments.Count);
        foreach (var segment in source.Segments)
        {
            _segments.Add(segment with
            {
                First = Translate(segment.First, origin),
                Second = Translate(segment.Second, origin),
                Third = Translate(segment.Third, origin),
            });
        }
        _hasCurrentPoint = source._hasCurrentPoint;
    }

    private static PointF Translate(PointF value, PointF origin) => new(
        (float)Math.Clamp((double)value.X + origin.X, -float.MaxValue, float.MaxValue),
        (float)Math.Clamp((double)value.Y + origin.Y, -float.MaxValue, float.MaxValue));

    /// <summary>Removes all geometry while retaining capacity for allocation-free reuse.</summary>
    public void Clear()
    {
        _segments.Clear();
        _hasCurrentPoint = false;
    }

    /// <summary>Starts a new figure at the given finite logical point.</summary>
    public void MoveTo(PointF point)
    {
        Validate(point);
        _segments.Add(new(PathSegmentKind.Move, point));
        _hasCurrentPoint = true;
    }

    /// <summary>Adds a straight segment from the current point to the given finite logical point.</summary>
    public void LineTo(PointF point)
    {
        RequireCurrentPoint();
        Validate(point);
        _segments.Add(new(PathSegmentKind.Line, point));
    }

    /// <summary>Adds a quadratic curve with a finite control point and endpoint in logical units.</summary>
    public void QuadraticTo(PointF control, PointF end)
    {
        RequireCurrentPoint();
        Validate(control);
        Validate(end);
        _segments.Add(new(PathSegmentKind.Quadratic, control, end));
    }

    /// <summary>Adds a cubic curve with finite control points and endpoint in logical units.</summary>
    public void CubicTo(PointF firstControl, PointF secondControl, PointF end)
    {
        RequireCurrentPoint();
        Validate(firstControl);
        Validate(secondControl);
        Validate(end);
        _segments.Add(new(PathSegmentKind.Cubic, firstControl, secondControl, end));
    }

    /// <summary>Adds an SVG-style elliptical arc ending at the given logical point.</summary>
    /// <param name="radii">Finite nonnegative horizontal and vertical radii. A zero radius produces a line.</param>
    /// <param name="rotationDegrees">Finite clockwise rotation of the ellipse in degrees.</param>
    /// <param name="largeArc">Selects the larger of the two arcs when true.</param>
    /// <param name="sweep">Selects increasing ellipse angles when true.</param>
    /// <param name="end">The finite endpoint in logical units. An endpoint equal to the start adds no arc.</param>
    public void ArcTo(SizeF radii, float rotationDegrees, bool largeArc, bool sweep, PointF end)
    {
        RequireCurrentPoint();
        Validate(end);
        if (!float.IsFinite(radii.Width) || !float.IsFinite(radii.Height) || radii.Width < 0 || radii.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radii));
        }

        if (!float.IsFinite(rotationDegrees))
        {
            throw new ArgumentOutOfRangeException(nameof(rotationDegrees));
        }

        _segments.Add(new(PathSegmentKind.Arc, end, Radii: radii, Rotation: rotationDegrees, LargeArc: largeArc, Sweep: sweep));
    }

    /// <summary>Closes the current figure with a straight segment; an empty path stays empty.</summary>
    public void Close()
    {
        if (_hasCurrentPoint)
        {
            _segments.Add(new(PathSegmentKind.Close, default));
        }
    }

    private void RequireCurrentPoint()
    {
        if (!_hasCurrentPoint)
        {
            throw new InvalidOperationException("Start a figure with MoveTo before adding segments.");
        }
    }

    private static void Validate(PointF point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(point));
        }
    }
}

internal enum PathSegmentKind { Move, Line, Quadratic, Cubic, Arc, Close }

internal readonly record struct PathSegment(
    PathSegmentKind Kind, PointF First, PointF Second = default, PointF Third = default,
    SizeF Radii = default, float Rotation = 0, bool LargeArc = false, bool Sweep = false);
