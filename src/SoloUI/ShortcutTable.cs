using SoloUI.Input;

namespace SoloUI;

/// <summary>A window's shortcuts: keys that run commands from anywhere in the window, after the focused control declined.</summary>
/// <remarks>
/// A key down that no control handled, not a repeat, with exactly a shortcut's modifiers, raises that shortcut's handler.
/// The handler is a semantic event: it does not hold the window's input, and it never runs twice at once, so pressing the
/// shortcut again while its handler is pending does nothing.
/// </remarks>
public sealed class ShortcutTable
{
    private readonly Window _owner;
    private readonly List<Entry> _entries = [];

    internal ShortcutTable(Window owner) => _owner = owner;

    /// <summary>Adds <paramref name="shortcut"/>, raising <paramref name="handler"/> when it is pressed.</summary>
    /// <param name="shortcut">The shortcut.</param>
    /// <param name="handler">The command with its captured invocation. The window is its sender.</param>
    /// <exception cref="ArgumentException">The table already has this shortcut, or the shortcut is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The window is disposed or being disposed.</exception>
    public void Add(Shortcut shortcut, UIHandler<ActivationEventArgs> handler) => _ = AddEntry(shortcut, handler);

    internal Action AddScoped(Shortcut shortcut, UIHandler<ActivationEventArgs> handler)
    {
        var entry = AddEntry(shortcut, handler);
        return () => _entries.Remove(entry);
    }

    private Entry AddEntry(Shortcut shortcut, UIHandler<ActivationEventArgs> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _owner.VerifyPartOwnerAccess();
        if (shortcut.Key == Key.None)
        {
            throw new ArgumentException("A shortcut needs a key.", nameof(shortcut));
        }

        if (IndexOf(shortcut.Key, shortcut.Resolved) >= 0)
        {
            throw new ArgumentException("The window already has this shortcut.", nameof(shortcut));
        }

        var entry = new Entry(this, shortcut, handler);
        _entries.Add(entry);
        return entry;
    }

    /// <summary>Removes <paramref name="shortcut"/>.</summary>
    /// <param name="shortcut">The shortcut.</param>
    /// <returns><see langword="true"/> when the table had it.</returns>
    public bool Remove(Shortcut shortcut)
    {
        _owner.VerifyOwnerThread();
        var index = IndexOf(shortcut.Key, shortcut.Resolved);
        if (index < 0)
        {
            return false;
        }

        _entries.RemoveAt(index);
        return true;
    }

    /// <summary>Gets whether the table has <paramref name="shortcut"/>.</summary>
    /// <param name="shortcut">The shortcut.</param>
    /// <returns><see langword="true"/> when it does; Primary and the platform's own modifier count as the same.</returns>
    public bool Contains(Shortcut shortcut) => IndexOf(shortcut.Key, shortcut.Resolved) >= 0;

    /// <summary>Raises the shortcut matching an unhandled key down, unless its handler is still pending.</summary>
    /// <returns><see langword="true"/> when a shortcut matched, so the key counts as handled.</returns>
    internal bool TryRaise(Key key, KeyModifiers modifiers, InvocationContext invocation)
    {
        var index = IndexOf(key, modifiers);
        if (index < 0)
        {
            return false;
        }

        var entry = _entries[index];
        if (!entry.IsPending && _owner.Host is { } host)
        {
            host.Application.Boundary.Observe(entry.Start(invocation));
        }

        return true;
    }

    /// <summary>Drops every shortcut, as the window's disposal requires.</summary>
    internal void Clear() => _entries.Clear();

    private int IndexOf(Key key, KeyModifiers modifiers)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            var shortcut = _entries[index].Shortcut;
            if (shortcut.Key == key && shortcut.Resolved == modifiers)
            {
                return index;
            }
        }

        return -1;
    }

    // One shortcut and its handlers, kept in the framework's handler list so every target of a combined delegate runs in
    // order and each is observed. A pending command owns the entry's arguments until it finishes.
    private sealed class Entry
    {
        private readonly ShortcutTable _table;
        private HandlerList<ActivationEventArgs> _handlers;
        private readonly ActivationEventArgs _args = new();

        public Entry(ShortcutTable table, Shortcut shortcut, UIHandler<ActivationEventArgs> handler)
        {
            _table = table;
            Shortcut = shortcut;
            _handlers.Add(handler);
        }

        public Shortcut Shortcut { get; }

        public bool IsPending { get; private set; }

        // Pending for the whole raise, every target included, and from before the first one runs, so pressing the
        // shortcut again, even from inside a handler, starts nothing until the raise completes or fails.
        public ValueTask Start(InvocationContext invocation)
        {
            IsPending = true;
            _args.Invocation = invocation;
            var handedOver = false;
            try
            {
                var pending = _handlers.RaiseOwnedAsync(_table._owner, _args, hook: null, continueOnSuspension: true);
                if (!pending.IsCompletedSuccessfully)
                {
                    handedOver = true;
                    return TrackAsync(pending);
                }

                _ = pending.AsTask();
                return default;
            }
            finally
            {
                if (!handedOver)
                {
                    Finish();
                }
            }
        }

        // Its failure reaches the event boundary through the returned task.
        private async ValueTask TrackAsync(ValueTask pending)
        {
            try
            {
                await pending;
            }
            finally
            {
                Finish();
            }
        }

        private void Finish()
        {
            _args.Invocation = default;
            IsPending = false;
        }
    }
}
