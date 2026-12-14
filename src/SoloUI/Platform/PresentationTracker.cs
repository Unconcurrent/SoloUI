using System.Drawing;

namespace SoloUI.Platform;

/// <summary>
/// The framework's record of one surface's window image and of the damage each native buffer has missed.
/// </summary>
/// <remarks>
/// <para>
/// The window image is the authoritative picture. A buffer the system still reads cannot be updated, so every
/// change is recorded for every buffer, and a buffer catches up on all of it when it is next presented, not only on
/// the latest change. Separately, the tracker records what changed since the previously shown image, which is what the
/// system is told changed. This is the only damage accumulation; backends acquire, copy and release buffers through it.
/// </para>
/// <para>
/// A new image generation, after a resize or scale change, gives every buffer full damage. A backend whose buffer
/// was made for an older generation recreates it at <see cref="PixelSize"/> once the system releases it.
/// </para>
/// </remarks>
internal sealed class PresentationTracker
{
    private readonly DamageRegion[] _pending;
    private readonly DamageRegion _changed;
    private readonly List<RasterScroll> _copies = new(4);
    private DamageRegion? _repairs;

    // Only a current, single-buffer surface can replay the image moves against its previous presentation.
    // Keep ordinary pending damage intact for a backend that loses its buffer or cannot replay the moves.
    internal void EnableScrollCopies() => _repairs ??= new DamageRegion(64);

    internal void AddScrolls(ReadOnlySpan<RasterScroll> moves)
    {
        bool current = _repairs is not null && BufferCount == 1 && !HasPendingDamage(0);
        _copies.Clear();
        foreach (var move in moves) { AddDamage(move.Area); }
        if (!current) { return; }
        _repairs?.Clear();
        foreach (var move in moves) { _copies.Add(move); }
    }

    internal ReadOnlySpan<RasterScroll> Copies => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_copies);
    internal ReadOnlySpan<Rectangle> Repairs => _repairs is { } damage ? damage.Rectangles.Span : PendingDamage(0);

    /// <summary>Creates a tracker for <paramref name="bufferCount"/> native buffers, before the first image generation.</summary>
    /// <param name="bufferCount">The surface's <see cref="IPlatformSurface.BufferCount"/>.</param>
    /// <param name="rectangleCapacity">The rectangles kept per buffer before its damage becomes one bounding rectangle.</param>
    /// <exception cref="ArgumentOutOfRangeException">Either count is less than 1.</exception>
    public PresentationTracker(int bufferCount, int rectangleCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rectangleCapacity, 1);
        _changed = new DamageRegion(rectangleCapacity);
        _pending = new DamageRegion[bufferCount];
        for (var index = 0; index < _pending.Length; index++)
        {
            _pending[index] = new DamageRegion(rectangleCapacity);
        }
    }

    /// <summary>Gets the number of native buffers tracked.</summary>
    public int BufferCount => _pending.Length;

    /// <summary>Gets the current image generation; 0 before the first image.</summary>
    public int Generation { get; private set; }

    /// <summary>Gets the size of the current window image in physical pixels.</summary>
    public Size PixelSize { get; private set; }

    /// <summary>Starts a new image generation of <paramref name="pixelSize"/>, giving every buffer full damage.</summary>
    /// <param name="pixelSize">The new image size; an empty size, as for a minimized window, damages nothing.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative.</exception>
    public void StartGeneration(Size pixelSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pixelSize.Width);
        ArgumentOutOfRangeException.ThrowIfNegative(pixelSize.Height);
        PixelSize = pixelSize;
        Generation = Generation == int.MaxValue ? 1 : Generation + 1;
        var full = new Rectangle(Point.Empty, pixelSize);
        _copies.Clear();
        _changed.Set(full);
        for (var index = 0; index < _pending.Length; index++)
        {
            _pending[index].Set(full);
        }
    }

    /// <summary>Records that <paramref name="damage"/> of the image changed, for every buffer.</summary>
    /// <param name="damage">The changed rectangle in physical pixels; the part outside the image is ignored.</param>
    public void AddDamage(Rectangle damage)
    {
        var clipped = Rectangle.Intersect(damage, new Rectangle(Point.Empty, PixelSize));
        if (clipped.Width <= 0 || clipped.Height <= 0)
        {
            return;
        }

        if (_copies.Count > 0) { _repairs?.Add(clipped); }
        _changed.Add(clipped);
        for (var index = 0; index < _pending.Length; index++)
        {
            _pending[index].Add(clipped);
        }
    }

    /// <summary>Records that every rectangle of <paramref name="damage"/> changed, for every buffer.</summary>
    /// <param name="damage">The changed rectangles in physical pixels.</param>
    public void AddDamage(ReadOnlySpan<Rectangle> damage)
    {
        for (var index = 0; index < damage.Length; index++)
        {
            AddDamage(damage[index]);
        }
    }

    /// <summary>Gets whether <paramref name="buffer"/> has missed any change.</summary>
    /// <param name="buffer">The buffer index, from 0 to <see cref="BufferCount"/> minus 1.</param>
    /// <returns><see langword="true"/> when the buffer needs copying before it is shown.</returns>
    public bool HasPendingDamage(int buffer) => Pending(buffer).Count > 0;

    /// <summary>Gets the disjoint rectangles <paramref name="buffer"/> must copy from the image, valid until the next change.</summary>
    /// <param name="buffer">The buffer index, from 0 to <see cref="BufferCount"/> minus 1.</param>
    /// <returns>The rectangles in physical pixels, within <see cref="PixelSize"/>.</returns>
    public ReadOnlySpan<Rectangle> PendingDamage(int buffer) => Pending(buffer).Rectangles.Span;

    /// <summary>
    /// Gets the disjoint rectangles that changed since the image was last handed to the system, in any buffer, which the
    /// backend reports to the system as the changed area. Valid until the next change.
    /// </summary>
    public ReadOnlySpan<Rectangle> ChangedSinceLastPresent => _changed.Rectangles.Span;

    /// <summary>Records that <paramref name="buffer"/> now holds the whole current image and was handed to the system.</summary>
    /// <param name="buffer">The buffer index, from 0 to <see cref="BufferCount"/> minus 1.</param>
    public void MarkPresented(int buffer)
    {
        Pending(buffer).Clear();
        _copies.Clear();
        _changed.Clear();
    }

    internal void InvalidateBuffer(int buffer)
    {
        _copies.Clear();
        Pending(buffer).Set(new Rectangle(Point.Empty, PixelSize));
    }

    private DamageRegion Pending(int buffer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(buffer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(buffer, _pending.Length);
        return _pending[buffer];
    }
}
