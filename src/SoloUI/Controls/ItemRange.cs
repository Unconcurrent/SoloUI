namespace SoloUI.Controls;

/// <summary>A run of consecutive item positions.</summary>
/// <param name="Start">The first position.</param>
/// <param name="Count">How many positions, at least 1.</param>
public readonly record struct ItemRange(int Start, int Count)
{
    /// <summary>Gets the position just past the run.</summary>
    public int End => Start + Count;
}

/// <summary>
/// A set of item positions kept as sorted, separate runs, so selecting every one of ten million items is one run; every
/// query is a binary search over the runs.
/// </summary>
internal sealed class RangeSet
{
    private readonly List<ItemRange> _ranges = [];

    public IReadOnlyList<ItemRange> Ranges => _ranges;

    public int Count { get; private set; }

    public bool Contains(int index)
    {
        var at = RunAtOrBefore(index);
        return at >= 0 && index < _ranges[at].End;
    }

    public void Clear()
    {
        _ranges.Clear();
        Count = 0;
    }

    internal void ReplaceWith(RangeSet source)
    {
        _ranges.Clear();
        _ranges.AddRange(source._ranges);
        Count = source.Count;
    }

    /// <summary>Adds the positions of [start, start + count), merging runs that touch it.</summary>
    public void Add(int start, int count)
    {
        if (count <= 0)
        {
            return;
        }

        Remove(start, count);
        var end = start + count;
        var at = RunAtOrBefore(start);
        var insert = at + 1;

        // Joins the run ending exactly at start and the one starting exactly at end.
        if (at >= 0 && _ranges[at].End == start)
        {
            start = _ranges[at].Start;
            Count -= _ranges[at].Count;
            _ranges.RemoveAt(at);
            insert = at;
        }

        if (insert < _ranges.Count && _ranges[insert].Start == end)
        {
            end = _ranges[insert].End;
            Count -= _ranges[insert].Count;
            _ranges.RemoveAt(insert);
        }

        _ranges.Insert(insert, new ItemRange(start, end - start));
        Count += end - start;
    }

    /// <summary>Removes the positions of [start, start + count), splitting runs that span it.</summary>
    public void Remove(int start, int count)
    {
        if (count <= 0 || _ranges.Count == 0)
        {
            return;
        }

        var end = start + count;
        var at = Math.Max(0, RunAtOrBefore(start));
        while (at < _ranges.Count && _ranges[at].Start < end)
        {
            var run = _ranges[at];
            if (run.End <= start)
            {
                at++;
                continue;
            }

            _ranges.RemoveAt(at);
            Count -= run.Count;
            if (run.Start < start)
            {
                _ranges.Insert(at++, new ItemRange(run.Start, start - run.Start));
                Count += start - run.Start;
            }

            if (run.End > end)
            {
                _ranges.Insert(at++, new ItemRange(end, run.End - end));
                Count += run.End - end;
            }
        }
    }

    /// <summary>Moves positions for <paramref name="count"/> items inserted at <paramref name="index"/>, unselected.</summary>
    public void Insert(int index, int count)
    {
        for (var at = _ranges.Count - 1; at >= 0; at--)
        {
            var run = _ranges[at];
            if (run.End <= index)
            {
                break;
            }

            if (run.Start >= index)
            {
                _ranges[at] = run with { Start = run.Start + count };
                continue;
            }

            // The insertion falls inside the run: its two parts stay selected around the new, unselected items.
            _ranges[at] = new ItemRange(run.Start, index - run.Start);
            _ranges.Insert(at + 1, new ItemRange(index + count, run.End - index));
        }
    }

    /// <summary>Forgets <paramref name="count"/> items removed at <paramref name="index"/> and moves the later ones back.</summary>
    public void RemoveItems(int index, int count)
    {
        Remove(index, count);
        for (var at = _ranges.Count - 1; at >= 0; at--)
        {
            var run = _ranges[at];
            if (run.Start < index)
            {
                break;
            }

            _ranges[at] = run with { Start = run.Start - count };
        }

        // Two runs that met across the removed items join.
        var join = RunAtOrBefore(index - 1);
        if (join >= 0 && join + 1 < _ranges.Count && _ranges[join].End == _ranges[join + 1].Start)
        {
            _ranges[join] = new ItemRange(_ranges[join].Start, _ranges[join].Count + _ranges[join + 1].Count);
            _ranges.RemoveAt(join + 1);
        }
    }

    /// <summary>Gets the position in <see cref="Ranges"/> of the first run ending after <paramref name="index"/>.</summary>
    public int FirstRunEndingAfter(int index)
    {
        var at = RunAtOrBefore(index);
        return at >= 0 && _ranges[at].End > index ? at : at + 1;
    }

    // The last run starting at or before index, or -1.
    private int RunAtOrBefore(int index)
    {
        int low = 0, high = _ranges.Count - 1, found = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (_ranges[middle].Start <= index)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }
}
