namespace SoloUI.Text;

internal sealed class TextRunBuffer
{
    private TextRunGlyph[] _glyphs = [];
    private TextRunCluster[] _clusters = [];
    private int _glyphCount;
    private int _clusterCount;

    internal int Length { get; private set; }
    internal double Width { get; private set; }
    internal double Ascent { get; private set; }
    internal double Descent { get; private set; }
    internal double LineGap { get; private set; }
    internal double NaturalLineHeight => Ascent + Descent + LineGap;
    internal ReadOnlySpan<TextRunGlyph> Glyphs => _glyphs.AsSpan(0, _glyphCount);
    internal ReadOnlySpan<TextRunCluster> Clusters => _clusters.AsSpan(0, _clusterCount);
    internal long CapacityBytes => 128 + ((long)_glyphs.Length * TextRunGlyph.EstimatedBytes) + ((long)_clusters.Length * 32);

    internal void Set(int length, List<TextRunGlyph> glyphs, List<TextRunCluster> clusters,
        double width, double ascent, double descent, double lineGap)
    {
        Ensure(ref _glyphs, glyphs.Count);
        Ensure(ref _clusters, clusters.Count);
        glyphs.CopyTo(_glyphs);
        clusters.CopyTo(_clusters);
        if (_glyphCount > glyphs.Count) { Array.Clear(_glyphs, glyphs.Count, _glyphCount - glyphs.Count); }
        _glyphCount = glyphs.Count;
        _clusterCount = clusters.Count;
        Length = length;
        Width = width;
        Ascent = ascent;
        Descent = descent;
        LineGap = lineGap;
    }

    internal void Append(TextRunBuffer part)
    {
        Ensure(ref _glyphs, _glyphCount + part._glyphCount);
        Ensure(ref _clusters, _clusterCount + part._clusterCount);
        foreach (var cluster in part.Clusters)
        {
            _clusters[_clusterCount++] = cluster with
            {
                Start = cluster.Start + Length,
                X = cluster.X + Width,
                FirstGlyph = cluster.FirstGlyph + _glyphCount,
            };
        }
        foreach (var glyph in part.Glyphs)
        {
            _glyphs[_glyphCount++] = glyph with
            {
                SourceCluster = glyph.SourceCluster + Length,
                X = glyph.X + Width,
            };
        }
        Length += part.Length;
        Width += part.Width;
        Ascent = Math.Max(Ascent, part.Ascent);
        Descent = Math.Max(Descent, part.Descent);
        LineGap = Math.Max(LineGap, part.LineGap);
    }

    internal TextRun Snapshot() => new(Length, Glyphs.ToArray(), Clusters.ToArray(), Width, Ascent, Descent, LineGap);

    internal void CopyTo(TextRunBuffer target)
    {
        Ensure(ref target._glyphs, _glyphCount);
        Ensure(ref target._clusters, _clusterCount);
        Glyphs.CopyTo(target._glyphs);
        Clusters.CopyTo(target._clusters);
        if (target._glyphCount > _glyphCount) { Array.Clear(target._glyphs, _glyphCount, target._glyphCount - _glyphCount); }
        target._glyphCount = _glyphCount;
        target._clusterCount = _clusterCount;
        target.Length = Length;
        target.Width = Width;
        target.Ascent = Ascent;
        target.Descent = Descent;
        target.LineGap = LineGap;
    }

    private static void Ensure<T>(ref T[] buffer, int count)
    {
        if (buffer.Length >= count) { return; }
        int growth = buffer.Length <= int.MaxValue / 2 ? buffer.Length * 2 : count;
        Array.Resize(ref buffer, Math.Max(count, Math.Max(16, growth)));
    }
}
