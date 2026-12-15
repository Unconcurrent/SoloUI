using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class DrawingSurface
{
    private const int _block = 8;
    private const int _across = _side / _block;
    private const int _bytes = _block * _block * 4;

    // Repeated passes of a translucent brush must blend against the same pre-stroke pixels.
    // Keep an index into this change only while the tile participates in the current stroke.
    private sealed class Scratch
    {
        internal byte[] Mask { get; } = new byte[_pixels];
        internal int[] Blocks { get; } = new int[_across * _across];

        internal void Reset()
        {
            Array.Clear(Mask);
            Array.Clear(Blocks);
        }
    }

    private readonly record struct StrokeTile(Bitmap Image, bool Added, Scratch Work)
    {
        internal void ReadOriginal(Change change, int pixel, Span<byte> output)
        {
            int y = pixel / _side, x = pixel % _side;
            while (!output.IsEmpty)
            {
                int index = y / _block * _across + x / _block;
                ref int saved = ref Work.Blocks[index];
                if (saved == 0) { saved = change.Capture(Image, (y / _block * _side + x / _block) * _block * 4); }
                int start = (y % _block * _block + x % _block) * 4;
                int length = Math.Min(output.Length, (_block - x % _block) * 4);
                change.Block(saved - 1).Slice(start, length).CopyTo(output);
                output = output[length..];
                x += length / 4;
            }
        }
    }

    private sealed class Change
    {
        private const int _perPage = 16;
        private readonly List<byte[]> _pages = [];
        private readonly List<(Bitmap Tile, int Offset)> _savedBlocks = [];
        internal Dictionary<Point, Bitmap>? Cleared { get; init; }
        internal List<Point> Added { get; } = [];
        internal int Cost => _pages.Count * _perPage * _bytes + (Cleared?.Count ?? 0) * _pixels * 4 + Added.Count * 8;

        internal Span<byte> Block(int index) => _pages[index / _perPage].AsSpan(index % _perPage * _bytes, _bytes);

        internal int Capture(Bitmap tile, int offset)
        {
            int index = _savedBlocks.Count;
            if (index / _perPage == _pages.Count) { _pages.Add(new byte[_perPage * _bytes]); }
            _savedBlocks.Add((tile, offset));
            var previous = Block(index);
            var pixels = tile.Pixels;
            for (int i = 0; i < _block; i++)
            {
                pixels.Slice(offset + i * _side * 4, _block * 4).CopyTo(previous[(i * _block * 4)..]);
            }
            return index + 1;
        }

        internal void Restore()
        {
            for (int index = 0; index < _savedBlocks.Count; index++)
            {
                var (image, offset) = _savedBlocks[index];
                var previous = Block(index);
                var pixels = image.WritablePixels;
                for (int i = 0; i < _block; i++)
                {
                    previous.Slice(i * _block * 4, _block * 4).CopyTo(pixels[(offset + i * _side * 4)..]);
                }
            }
        }

        internal bool Reset()
        {
            Release();
            if (Cleared is not null || Cost > 512 * 1024) { return false; }
            _savedBlocks.Clear();
            Added.Clear();
            return true;
        }

        internal void Release()
        {
            if (Cleared is null) { return; }
            foreach (var tile in Cleared.Values) { tile.Dispose(); }
        }
    }
}
