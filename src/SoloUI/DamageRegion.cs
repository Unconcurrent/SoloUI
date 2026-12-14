using System.Drawing;

namespace SoloUI;

/// <summary>
/// A set of pairwise disjoint, non-empty integer rectangles in physical pixels, with a fixed capacity.
/// </summary>
/// <remarks>
/// <para>
/// Damage must cover every changed pixel, and covering more only costs extra painting. So when an addition would
/// need more rectangles than the capacity, the region becomes its bounding rectangle. That keeps every operation
/// bounded and allocation-free after construction.
/// </para>
/// <para>
/// Adding a rectangle subtracts the stored rectangles from it, splitting it into at most four pieces per overlap,
/// and stores the pieces that remain. The stored rectangles are therefore disjoint, which the canvas relies on when
/// it clips to them. The caller bounds rectangle coordinates so edge arithmetic cannot overflow.
/// </para>
/// </remarks>
internal sealed class DamageRegion
{
    private readonly Rectangle[] _rectangles;
    private Rectangle[] _pieces;
    private Rectangle[] _nextPieces;
    private int _count;
    private Rectangle _bounds;

    /// <summary>Creates an empty region that holds up to <paramref name="capacity"/> rectangles.</summary>
    /// <param name="capacity">The largest number of rectangles kept before the region becomes its bounding rectangle.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is less than 1.</exception>
    public DamageRegion(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _rectangles = new Rectangle[capacity];
        _pieces = new Rectangle[capacity];
        _nextPieces = new Rectangle[capacity];
    }

    /// <summary>Gets the largest number of rectangles the region keeps.</summary>
    public int Capacity => _rectangles.Length;

    /// <summary>Gets the number of stored rectangles.</summary>
    public int Count => _count;

    /// <summary>Gets whether the region covers no pixel.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>Gets the smallest rectangle containing the region, or <see cref="Rectangle.Empty"/> when it is empty.</summary>
    public Rectangle Bounds => _bounds;

    /// <summary>Gets the stored rectangles. The view is valid until the region next changes.</summary>
    public ReadOnlyMemory<Rectangle> Rectangles => _rectangles.AsMemory(0, _count);

    // Stored rectangles are disjoint. Their bounds alone can contain unpainted holes.
    internal bool Covers(Rectangle area)
    {
        if (!_bounds.Contains(area)) { return false; }
        long remaining = (long)area.Width * area.Height;
        foreach (var damage in Rectangles.Span)
        {
            var overlap = Rectangle.Intersect(damage, area);
            remaining -= (long)overlap.Width * overlap.Height;
        }
        return remaining == 0;
    }

    /// <summary>Gets whether <paramref name="area"/> overlaps any stored rectangle, not merely the bounding rectangle.</summary>
    public bool Intersects(Rectangle area)
    {
        if (!_bounds.IntersectsWith(area))
        {
            return false;
        }

        for (var index = 0; index < _count; index++)
        {
            if (_rectangles[index].IntersectsWith(area))
            {
                return true;
            }
        }

        return false;
    }

    // Intersection preserves disjointness and cannot increase the number of rectangles.
    internal void ClipTo(Rectangle clip)
    {
        if (_count == 0 || clip.Contains(_bounds)) { return; }

        int kept = 0;
        var bounds = Rectangle.Empty;
        for (int index = 0; index < _count; index++)
        {
            var rectangle = Rectangle.Intersect(_rectangles[index], clip);
            if (rectangle.Width <= 0 || rectangle.Height <= 0) { continue; }
            bounds = kept == 0 ? rectangle : Rectangle.Union(bounds, rectangle);
            _rectangles[kept++] = rectangle;
        }
        _count = kept;
        _bounds = bounds;
    }

    /// <summary>Removes every rectangle.</summary>
    public void Clear()
    {
        _count = 0;
        _bounds = Rectangle.Empty;
    }

    /// <summary>Makes the region exactly <paramref name="rectangle"/>, or empty when it has no area.</summary>
    /// <param name="rectangle">The rectangle to cover.</param>
    public void Set(Rectangle rectangle)
    {
        Clear();
        Add(rectangle);
    }

    /// <summary>Adds every rectangle of <paramref name="other"/> to this region.</summary>
    /// <param name="other">The region to add; it is not changed.</param>
    /// <exception cref="ArgumentException"><paramref name="other"/> is this region.</exception>
    public void Add(DamageRegion other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, this))
        {
            throw new ArgumentException("A region cannot be added to itself.", nameof(other));
        }

        var rectangles = other.Rectangles.Span;
        for (var index = 0; index < rectangles.Length; index++)
        {
            Add(rectangles[index]);
        }
    }

    /// <summary>Adds the pixels of <paramref name="rectangle"/> to the region.</summary>
    /// <param name="rectangle">The rectangle to add; one with no area is ignored.</param>
    public void Add(Rectangle rectangle)
    {
        // Edge case: empty and negative-size rectangles cover no pixel.
        if (rectangle.Width <= 0 || rectangle.Height <= 0)
        {
            return;
        }

        if (!RemoveCoveredRectangles(rectangle))
        {
            return;
        }

        var pieceCount = SubtractStoredRectangles(rectangle);
        if (pieceCount < 0 || _count + pieceCount > _rectangles.Length)
        {
            CollapseToBounds(rectangle);
            return;
        }

        Array.Copy(_pieces, 0, _rectangles, _count, pieceCount);
        _count += pieceCount;
        // Rectangles removed as covered lay inside the added one, so this union is still the exact bounding rectangle.
        _bounds = _bounds.IsEmpty ? rectangle : Rectangle.Union(_bounds, rectangle);
    }

    // A failed subtraction leaves a valid region but cannot describe the requested difference within capacity.
    internal bool TrySubtract(Rectangle cut)
    {
        if (!_bounds.IntersectsWith(cut)) { return true; }
        int count = 0;
        for (int index = 0; index < _count; index++)
        {
            count = Subtract(_rectangles[index], cut, _pieces, count);
            if (count < 0) { return false; }
        }
        _count = count;
        _bounds = Rectangle.Empty;
        for (int index = 0; index < count; index++)
        {
            var rect = _pieces[index];
            _rectangles[index] = rect;
            _bounds = index == 0 ? rect : Rectangle.Union(_bounds, rect);
        }
        return true;
    }

    internal bool TrySubtract(ReadOnlySpan<Rectangle> cuts)
    {
        foreach (var cut in cuts)
        {
            if (!TrySubtract(cut)) { return false; }
        }
        return true;
    }

    // Drops stored rectangles inside the new one. Returns false when a stored rectangle already contains it.
    private bool RemoveCoveredRectangles(Rectangle rectangle)
    {
        var kept = 0;
        for (var index = 0; index < _count; index++)
        {
            var stored = _rectangles[index];
            if (stored.Contains(rectangle))
            {
                return false;
            }

            if (!rectangle.Contains(stored))
            {
                _rectangles[kept++] = stored;
            }
        }

        _count = kept;
        return true;
    }

    // Leaves in _pieces the parts of the rectangle no stored rectangle covers. Returns their count, or -1 past capacity.
    private int SubtractStoredRectangles(Rectangle rectangle)
    {
        _pieces[0] = rectangle;
        var pieceCount = 1;
        for (var storedIndex = 0; storedIndex < _count && pieceCount > 0; storedIndex++)
        {
            var stored = _rectangles[storedIndex];
            var nextCount = 0;
            for (var pieceIndex = 0; pieceIndex < pieceCount; pieceIndex++)
            {
                nextCount = Subtract(_pieces[pieceIndex], stored, _nextPieces, nextCount);
                if (nextCount < 0)
                {
                    return -1;
                }
            }

            (_pieces, _nextPieces) = (_nextPieces, _pieces);
            pieceCount = nextCount;
        }

        return pieceCount;
    }

    // Writes piece minus cut into destination from count on: up to four bands above, below, left and right of the overlap.
    internal static int Subtract(Rectangle piece, Rectangle cut, Span<Rectangle> destination, int count)
    {
        if (!piece.IntersectsWith(cut))
        {
            return Append(destination, count, piece);
        }

        var overlap = Rectangle.Intersect(piece, cut);
        if (overlap.Top > piece.Top)
        {
            count = Append(destination, count, Rectangle.FromLTRB(piece.Left, piece.Top, piece.Right, overlap.Top));
        }

        if (count >= 0 && overlap.Bottom < piece.Bottom)
        {
            count = Append(destination, count, Rectangle.FromLTRB(piece.Left, overlap.Bottom, piece.Right, piece.Bottom));
        }

        if (count >= 0 && overlap.Left > piece.Left)
        {
            count = Append(destination, count, Rectangle.FromLTRB(piece.Left, overlap.Top, overlap.Left, overlap.Bottom));
        }

        if (count >= 0 && overlap.Right < piece.Right)
        {
            count = Append(destination, count, Rectangle.FromLTRB(overlap.Right, overlap.Top, piece.Right, overlap.Bottom));
        }

        return count;
    }

    private static int Append(Span<Rectangle> destination, int count, Rectangle rectangle)
    {
        if (count < 0 || count == destination.Length)
        {
            return -1;
        }

        destination[count] = rectangle;
        return count + 1;
    }

    private void CollapseToBounds(Rectangle added)
    {
        // Edge case: overflow, including while splitting. The bounding rectangle still covers every damaged pixel.
        _bounds = _bounds.IsEmpty ? added : Rectangle.Union(_bounds, added);
        _rectangles[0] = _bounds;
        _count = 1;
    }
}
