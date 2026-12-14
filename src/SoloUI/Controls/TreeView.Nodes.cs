namespace SoloUI.Controls;

/// <summary>Arguments naming one node of a tree.</summary>
/// <param name="node">The node.</param>
public sealed class TreeNodeEventArgs(TreeNode node) : EventArgs
{
    private List<TreeNode>? _children;
    private bool _settled;

    /// <summary>Gets the node.</summary>
    public TreeNode Node { get; } = node;

    /// <summary>Stages a child to publish when the node's entire load succeeds.</summary>
    /// <param name="child">A child that is available for adoption when the load settles.</param>
    /// <exception cref="InvalidOperationException">The load has settled.</exception>
    public void AddChild(TreeNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (_settled)
        {
            throw new InvalidOperationException("The tree load has settled.");
        }

        (_children ??= []).Add(child);
    }

    internal List<TreeNode>? StagedChildren => _children;

    internal void Seal()
    {
        _settled = true;
        _children = null;
    }
}

public partial class TreeView
{
    internal void SiblingSpansSwapped(TreeNode formerLeft, TreeNode formerRight)
    {
        var left = VisibleSpan(formerLeft);
        if (left.Row >= 0)
        {
            var right = VisibleSpan(formerRight);
            _visible.SwapSpans(left.Row, left.Count, right.Row, right.Count);
        }
        NotifyNodeStateChanged();
    }
}

/// <summary>
/// The tree's visible nodes as one flat list, the rows its view shows: updated per expand, collapse and node change, never
/// rebuilt per frame. Node identity is the stable key, so selections survive expanding and collapsing above them.
/// </summary>
internal sealed class VisibleNodes : ItemSource
{
    private readonly List<TreeNode> _nodes = [];
    private readonly Dictionary<long, int> _positions = [];
    private bool _positionsStale;

    internal int IdentityPaintVersion { get; private set; }

    public override int Count => _nodes.Count;

    public override bool HasKeys => true;

    public TreeNode this[int index] => _nodes[index];

    public override string GetText(int index) => _nodes[index].Text;

    public override long GetKey(int index) => _nodes[index].Key;

    // Positions by key, rebuilt once after the rows change, so finding many keys again is linear, not quadratic.
    public override int IndexOfKey(long key)
    {
        if (_positionsStale)
        {
            _positions.Clear();
            for (var index = 0; index < _nodes.Count; index++)
            {
                _positions[_nodes[index].Key] = index;
            }

            _positionsStale = false;
        }

        return _positions.TryGetValue(key, out var found) ? found : -1;
    }

    public int IndexOf(TreeNode node) => IndexOfKey(node.Key) is var index and >= 0 && _nodes[index] == node ? index : -1;

    public void Insert(int index, List<TreeNode> nodes)
    {
        if (nodes.Count > 0)
        {
            _nodes.InsertRange(index, nodes);
            _positionsStale = true;
            NotifyInserted(index, nodes.Count);
        }
    }

    public void RemoveRange(int index, int count)
    {
        if (count > 0)
        {
            _nodes.RemoveRange(index, count);
            _positionsStale = true;
            NotifyRemoved(index, count);
        }
    }

    internal void SwapSpans(int left, int leftCount, int right, int rightCount)
    {
        int end = right + rightCount;
        _nodes.Reverse(left, leftCount);
        _nodes.Reverse(left + leftCount, right - left - leftCount);
        _nodes.Reverse(right, rightCount);
        _nodes.Reverse(left, end - left);
        if (!_positionsStale)
        {
            for (int index = left; index < end; index++)
            {
                _positions[_nodes[index].Key] = index;
            }
        }
        NotifyReordered();
    }

    public void Changed(int index)
    {
        IdentityPaintVersion++;
        NotifyChanged(index, 1);
    }

    public void Clear()
    {
        _nodes.Clear();
        _positionsStale = true;
        NotifyReset();
    }
}
