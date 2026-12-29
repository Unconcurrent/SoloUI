using SoloUI.Text;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    private ReadOnlyMemory<Rectangle> _selectedTextClips;
    private TextCoverage.Plane? _selectedTextTransfer;
    private uint _selectedTextInk;

    internal bool HasSelectedTextInk => !_selectedTextClips.IsEmpty;

    internal void SetSelectedTextInk(ReadOnlyMemory<Rectangle> clips, uint ink, TextCoverage.Plane? transfer)
    {
        _selectedTextClips = clips;
        _selectedTextInk = ink;
        _selectedTextTransfer = transfer;
    }

    internal void BlendCoverageRow(int x, int y, ReadOnlySpan<byte> coverage, uint color, TextCoverage.Plane? transfer = default)
    {
        var selected = SelectedTextClipAt(y);
        foreach (Rectangle damage in _damage.Span)
        {
            var (left, count) = ClipRow(x, y, coverage.Length, damage);
            if (count == 0) { continue; }
            int right = left + count;
            int first = Math.Max(left, selected.Left);
            int last = Math.Min(right, selected.Right);
            if (first >= last)
            {
                BlendCoverageSpan(y, left, coverage.Slice(left - x, count), color, transfer);
                continue;
            }
            BlendCoverageSpan(y, left, coverage.Slice(left - x, first - left), color, transfer);
            BlendCoverageSpan(y, first, coverage.Slice(first - x, last - first), _selectedTextInk, _selectedTextTransfer);
            BlendCoverageSpan(y, last, coverage.Slice(last - x, right - last), color, transfer);
        }
    }

    // The glyph renderer already intersected bounds with the union of clipped damage.
    // Split on the individual damage rectangles here so gaps in that union stay untouched.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void BlendGlyphMask(Rectangle bounds, ReadOnlySpan<byte> mask, int stride, uint color, TextCoverage.Plane? transfer)
    {
        if (HasSelectedTextInk)
        {
            for (int y = 0; y < bounds.Height; y++)
            {
                BlendCoverageRow(bounds.X, bounds.Y + y, mask.Slice(y * stride, bounds.Width), color, transfer);
            }
            return;
        }

        var pixels = TargetPixels;
        foreach (var damage in _damage.Span)
        {
            var visible = Rectangle.Intersect(bounds, damage);
            if (visible.Width <= 0 || visible.Height <= 0) { continue; }

            int maskOffset = ((visible.Top - bounds.Top) * stride) + visible.Left - bounds.Left;
            int targetOffset = (visible.Top * TargetStride) + (visible.Left * 4);
            uint background = BitConverter.IsLittleEndian
                ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(pixels[targetOffset..]) : 0;
            var backdrop = GlyphBackdrop(background, color, transfer);
            for (int y = visible.Top; y < visible.Bottom; y++)
            {
                var target = pixels.Slice(targetOffset, visible.Width * 4);
                var coverage = mask.Slice(maskOffset, visible.Width);
                if (backdrop.IsEmpty) { PixelOperations.BlendCoverage(target, coverage, color, transfer, StraightRgba); }
                else { BlendGlyphBackdrop(target, coverage, backdrop, background, color, transfer); }
                targetOffset += TargetStride;
                maskOffset += stride;
            }
        }
    }

    // Retain a few recurring ink and background pairs across changes of control and state.
    // The tables contain final target pixels, so their format is part of the key.
    private GlyphBackdrops _glyphBackdrops;
    private int _lastBackdrop;
    private int _nextBackdrop;
    private GlyphBackdropKey _glyphBackdropTrial;
    private int _glyphBackdropHits;

    private ReadOnlySpan<uint> GlyphBackdrop(uint background, uint color, TextCoverage.Plane? transfer)
    {
        // Cache exact blends for the observed packed backdrop, including its alpha. Zero alpha
        // and the non-little-endian sentinel stay on the existing scalar path.
        if (background >> 24 == 0) { return default; }
        var key = new GlyphBackdropKey(background, color, transfer, StraightRgba);
        ref var last = ref _glyphBackdrops[_lastBackdrop];
        if (key == last.Key) { return last.Table; }
        for (int i = 0; i < _backdropCount; i++)
        {
            if (i == _lastBackdrop || _glyphBackdrops[i].Key != key) { continue; }
            _lastBackdrop = i;
            return _glyphBackdrops[i].Table;
        }
        if (key != _glyphBackdropTrial)
        {
            _glyphBackdropTrial = key;
            _glyphBackdropHits = 1;
            return default;
        }
        // Wait for a stable color pair before preparing the exact blends for all mask values.
        if (++_glyphBackdropHits < 8) { return default; }
        ref var entry = ref _glyphBackdrops[_nextBackdrop];
        Span<uint> table = entry.Table;
        table.Fill(background);
        Span<byte> ramp = stackalloc byte[256];
        for (int i = 0; i < ramp.Length; i++) { ramp[i] = (byte)i; }
        PixelOperations.BlendCoverage(MemoryMarshal.AsBytes(table), ramp, color, transfer, StraightRgba);
        entry.Key = key;
        _lastBackdrop = _nextBackdrop;
        _nextBackdrop = (_nextBackdrop + 1) % _backdropCount;
        _glyphBackdropHits = 0;
        return table;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BlendGlyphBackdrop(Span<byte> target, ReadOnlySpan<byte> mask, ReadOnlySpan<uint> table,
        uint background, uint color, TextCoverage.Plane? transfer)
    {
        var packed = MemoryMarshal.Cast<byte, uint>(target);
        for (int index = 0; index < mask.Length; index++)
        {
            int amount = mask[index];
            if (amount == 0) { continue; }
            if (packed[index] == background) { packed[index] = table[amount]; }
            else { PixelOperations.BlendCoverage(target.Slice(index * 4, 4), mask.Slice(index, 1), color, transfer, StraightRgba); }
        }
    }

    private readonly record struct GlyphBackdropKey(uint Background, uint Ink, TextCoverage.Plane? Transfer, bool Straight);

    private const int _backdropCount = 4;

    [InlineArray(_backdropCount)]
    private struct GlyphBackdrops { private Backdrop _first; }

    private struct Backdrop
    {
        internal GlyphBackdropKey Key;
        internal GlyphBackdropTable Table;
    }

    [InlineArray(256)]
    private struct GlyphBackdropTable { private uint _first; }

    private void BlendCoverageSpan(int y, int x, ReadOnlySpan<byte> coverage, uint color, TextCoverage.Plane? transfer)
    {
        if (coverage.IsEmpty || color >> 24 == 0) { return; }
        int offset = (y * TargetStride) + (x * 4);
        PixelOperations.BlendCoverage(TargetPixels.Slice(offset, coverage.Length * 4), coverage, color, transfer, StraightRgba);
    }

    private Rectangle SelectedTextClipAt(int y)
    {
        var clips = _selectedTextClips.Span;
        int low = 0;
        int high = clips.Length;
        // Prepared visual lines occupy disjoint bands in physical Y.
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (y >= clips[middle].Bottom) { low = middle + 1; }
            else { high = middle; }
        }
        return low < clips.Length && clips[low].Top <= y ? clips[low] : default;
    }

    internal void BlendGradientRow(int x, int y, ReadOnlySpan<byte> coverage, GradientSampler gradient)
    {
        if (gradient.ConstantAcrossRow)
        {
            BlendCoverageRow(x, y, coverage, gradient.At(x, y));
            return;
        }

        foreach (Rectangle damage in _damage.Span)
        {
            var (left, count) = ClipRow(x, y, coverage.Length, damage);
            if (count == 0) { continue; }
            int maskStart = left - x;
            uint first = gradient.At(left, y);
            uint last = gradient.At(left + count - 1, y);
            if (first == last)
            {
                BlendCoverageSpan(y, left, coverage.Slice(maskStart, count), first, null);
                continue;
            }
            if (gradient.LongRuns)
            {
                int offset = 0;
                while (offset < count)
                {
                    uint color = offset == 0 ? first : gradient.At(left + offset, y);
                    int run = gradient.RunLength(left + offset, y, count - offset, color);
                    BlendCoverageSpan(y, left + offset, coverage.Slice(maskStart + offset, run), color, null);
                    offset += run;
                }
                continue;
            }

            int middleStart = 0;
            int middleEnd = count;
            if (first == gradient.RowStartColor)
            {
                int low = 1;
                int high = count;
                while (low < high)
                {
                    int middle = low + ((high - low) >> 1);
                    if (gradient.At(left + middle, y) == first) { low = middle + 1; }
                    else { high = middle; }
                }
                middleStart = low;
                BlendCoverageSpan(y, left, coverage.Slice(maskStart, middleStart), first, null);
            }
            if (last == gradient.RowEndColor)
            {
                int low = middleStart;
                int high = count - 1;
                while (low < high)
                {
                    int middle = low + ((high - low) >> 1);
                    if (gradient.At(left + middle, y) == last) { high = middle; }
                    else { low = middle + 1; }
                }
                middleEnd = low;
                BlendCoverageSpan(y, left + middleEnd, coverage.Slice(maskStart + middleEnd, count - middleEnd), last, null);
            }

            if (middleStart < middleEnd)
            {
                Span<byte> destination = TargetPixels.Slice((y * TargetStride) + ((left + middleStart) * 4), (middleEnd - middleStart) * 4);
                for (int index = middleStart; index < middleEnd; index++)
                {
                    uint amount = coverage[maskStart + index];
                    if (amount == 0) { continue; }
                    uint color = gradient.At(left + index, y);
                    if (amount != 255) { color = PixelOperations.Scale(color, amount); }
                    PixelOperations.FillTarget(destination.Slice((index - middleStart) * 4, 4), color, StraightRgba);
                }
            }
        }
    }

    internal void BlendPixelsRow(int x, int y, ReadOnlySpan<byte> pixels)
    {
        foreach (Rectangle damage in _damage.Span)
        {
            var (left, count) = ClipRow(x, y, pixels.Length / 4, damage);
            if (count == 0) { continue; }
            BlendBitmapRow(TargetPixels.Slice((y * TargetStride) + (left * 4), count * 4),
                pixels.Slice((left - x) * 4, count * 4));
        }
    }

    private (int Left, int Count) ClipRow(int x, int y, int length, Rectangle damage)
    {
        Rectangle clip = Rectangle.Intersect(_clip, damage);
        if (y < clip.Top || y >= clip.Bottom) { return default; }
        int left = Math.Max(x, clip.Left);
        int right = (int)Math.Min((long)x + length, clip.Right);
        return right <= left ? default : (left, right - left);
    }
}
