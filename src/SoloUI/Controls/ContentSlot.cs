namespace SoloUI.Controls;

/// <summary>
/// The one content child of a wrapper such as a grid cell or a scroll view: read from the tree, so content removed or
/// disposed independently is simply gone, and changed by reconciling the tree to the latest requested content.
/// </summary>
/// <typeparam name="T">The type of the content control.</typeparam>
/// <remarks>
/// A rejected value changes nothing. A callback that sets the content again while a change runs wins: the owner ends with
/// exactly the latest content, and every callback failure is reported afterwards, in order. The request is forgotten when
/// the change ends, so the tree is the owner's only reference to its content.
/// </remarks>
internal sealed class ContentSlot<T>
    where T : Control
{
    private readonly Control _owner;
    private T? _wanted;
    private bool _changing;
    private bool _again;

    public ContentSlot(Control owner) => _owner = owner;

    /// <summary>Gets the content, the owner's first public child.</summary>
    public T? Content => _owner.PublicChildCount > 0 ? _owner.PublicChild(0) as T : null;

    /// <summary>Makes <paramref name="value"/> the content.</summary>
    /// <exception cref="InvalidOperationException">The control already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The owner or the control is disposed.</exception>
    public void Set(T? value)
    {
        // A disposed owner refuses every use, null included; while it is disposing, callbacks may still clear it.
        ObjectDisposedException.ThrowIf(_owner.IsDisposed, _owner);
        if (value is not null && value.Parent != _owner && _owner.AdoptionRefusal(value) is { } refusal)
        {
            throw refusal;
        }

        _wanted = value;
        if (_changing)
        {
            // Edge case: set from a callback of the change in progress, including a structural hook reporting it after the
            // reconciliation, which runs again for the latest value.
            _again = true;
            return;
        }

        _changing = true;
        var failures = default(CleanupFailures);
        try
        {
            do
            {
                _again = false;
                failures.Add(Control.InTreeOperation(this, static slot => slot.Reconcile()));
            }
            while (_again);
        }
        finally
        {
            _changing = false;
            _again = false;
            _wanted = null;
        }

        failures.ThrowIfAny();
    }

    // Brings the public children to exactly the wanted content: others leave first, then the wanted one joins; a callback
    // that changes the wanted content meanwhile starts another round, so the latest value wins.
    private CleanupFailures Reconcile()
    {
        var failures = default(CleanupFailures);
        while (true)
        {
            var wanted = _wanted;
            for (var index = _owner.PublicChildCount - 1; index >= 0; index--)
            {
                if (_owner.PublicChild(index) is { } child && child != wanted)
                {
                    failures.Add(_owner.RemoveChildCapturing(child));
                }
            }

            if (wanted is not null && ReferenceEquals(_wanted, wanted) && wanted.Parent != _owner)
            {
                // Edge case: a detach callback gave the wanted control to another parent; that refusal is reported and the
                // owner stays empty.
                if (_owner.AdoptionRefusal(wanted) is { } refusal)
                {
                    failures.Add(refusal);
                    _wanted = null;
                }
                else
                {
                    failures.Add(_owner.InsertPublicChildCapturing(0, wanted));
                }
            }

            if (ReferenceEquals(_wanted, wanted))
            {
                return failures;
            }
        }
    }
}
