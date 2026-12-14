namespace SoloUI.Text;

internal readonly ref struct TextLineView
{
    private readonly ReadOnlySpan<BufferLine> _buffers;
    private readonly ReadOnlySpan<LayoutLine> _snapshots;

    internal TextLineView(ReadOnlySpan<BufferLine> lines) { _buffers = lines; }
    internal TextLineView(ReadOnlySpan<LayoutLine> lines) { _snapshots = lines; }
    internal int Count => _buffers.IsEmpty ? _snapshots.Length : _buffers.Length;

    internal GeometryLine this[int index]
    {
        get
        {
            if (!_buffers.IsEmpty)
            {
                BufferLine line = _buffers[index];
                return new(line.Start, line.Length, line.ConsumedLength, line.VisibleLength, line.X, line.Y, line.Width,
                    line.Height, line.IsTrimmed, line.Run.Clusters);
            }

            LayoutLine snapshot = _snapshots[index];
            return new(snapshot.Start, snapshot.Length, snapshot.ConsumedLength, snapshot.VisibleLength, snapshot.X, snapshot.Y,
                snapshot.Width, snapshot.Height, snapshot.IsTrimmed, snapshot.Run.Clusters);
        }
    }
}

internal readonly ref struct GeometryLine(int start, int length, int consumed, int visible, double x, double y,
    double width, double height, bool trimmed, ReadOnlySpan<TextRunCluster> clusters)
{
    internal int Start => start;
    internal int Length => length;
    internal int ConsumedLength => consumed;
    internal int VisibleLength => visible;
    internal double X => x;
    internal double Y => y;
    internal double Width => width;
    internal double Height => height;
    internal bool IsTrimmed => trimmed;
    internal ReadOnlySpan<TextRunCluster> Clusters { get; } = clusters;
}
