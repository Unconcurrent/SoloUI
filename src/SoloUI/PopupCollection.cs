using System.Collections;
using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <summary>
/// The popups a window owns (section 19): the application adds the popups it makes, and components such as context menus
/// manage their own. Closing the window closes these showings. Disposing the window also disposes its owned popups.
/// </summary>
public sealed class PopupCollection : IReadOnlyList<Popup>
{
    private readonly Window _owner;
    private readonly List<Popup> _popups = [];
    private PopupGesture _lastToggle;
    private PopupOpener _lastOpener;

    internal PopupCollection(Window owner) => _owner = owner;

    /// <summary>Gets the number of popups.</summary>
    public int Count => _popups.Count;

    /// <summary>Gets the popup at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <returns>The popup.</returns>
    public Popup this[int index] => _popups[index];

    internal int StructureRevision { get; private set; }

    internal int IndexOfIdentity(Popup popup) => _popups.FindIndex(item => ReferenceEquals(item, popup));

    internal bool SwapAttached(Popup first, Popup second)
    {
        _owner.VerifyOwnerThread();
        if (!ReferenceEquals(first.OwnerWindow, _owner) || !ReferenceEquals(second.OwnerWindow, _owner)) { return false; }
        int left = IndexOfIdentity(first);
        int right = IndexOfIdentity(second);
        if (left < 0 || right < 0 || left == right) { return false; }
        (_popups[left], _popups[right]) = (_popups[right], _popups[left]);
        StructureRevision++;
        return true;
    }

    /// <summary>Makes the window own <paramref name="popup"/>, attaching it and its controls to the window.</summary>
    /// <param name="popup">The popup to add.</param>
    /// <exception cref="InvalidOperationException">It belongs to a window already.</exception>
    /// <exception cref="ObjectDisposedException">The popup or the window is disposed.</exception>
    public void Add(Popup popup) => Insert(Count, popup);

    /// <summary>Inserts a popup at the given position, adopting it into this window.</summary>
    /// <param name="index">The position in the collection, from zero through Count.</param>
    /// <param name="popup">The unowned popup to adopt.</param>
    public void Insert(int index, Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        popup.VerifyPartOwnerAccess();
        _owner.VerifyPartOwnerAccess();
        if (popup.OwnerWindow is not null)
        {
            throw new InvalidOperationException("The popup belongs to a window already; remove it from that window first.");
        }

        _popups.Insert(index, popup);
        StructureRevision++;
        popup.JoinWindow(_owner).ThrowIfAny();
    }

    /// <summary>Closes <paramref name="popup"/> and detaches it from the window, without disposing it.</summary>
    /// <param name="popup">The popup to remove.</param>
    /// <returns>True when the window owned it.</returns>
    public bool Remove(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        _owner.VerifyOwnerThread();
        var failures = RemoveCapturing(popup, out var removed);
        failures.ThrowIfAny();
        return removed;
    }

    /// <summary>Closes and detaches the popup at the given position.</summary>
    /// <param name="index">The position of the popup to remove.</param>
    public void RemoveAt(int index) => Remove(this[index]);

    internal CleanupFailures RemoveCapturing(Popup popup, out bool removed)
    {
        int index = IndexOfIdentity(popup);
        removed = index >= 0;
        if (!removed) { return default; }
        _popups.RemoveAt(index);
        StructureRevision++;
        return popup.LeaveWindow(PopupCloseReason.Code);
    }

    /// <summary>Gets whether an open popup grabs input, and so holds the keyboard instead of the window.</summary>
    internal bool AnyGrabbing
    {
        get
        {
            foreach (var popup in _popups)
            {
                if (popup.OpenGrabs)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets whether the window owns <paramref name="popup"/>.</summary>
    /// <param name="popup">The popup to look for.</param>
    /// <returns>True when it is in the collection.</returns>
    public bool Contains(Popup popup) => IndexOfIdentity(popup) >= 0;

    /// <inheritdoc/>
    public IEnumerator<Popup> GetEnumerator() => _popups.GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal bool IsChangingGrab { get; private set; }

    internal SurfaceRoot? KeyboardSurface
    {
        get
        {
            foreach (var popup in _popups)
            {
                if (popup.OpenGrabs && !popup.HasGrabbingChild)
                {
                    return popup.OwnSurface;
                }
            }

            return null;
        }
    }

    internal CleanupFailures CloseGrabsExceptAncestors(SurfaceRoot parent)
    {
        var failures = default(CleanupFailures);
        IsChangingGrab = true;
        try
        {
            for (var index = _popups.Count - 1; index >= 0; index--)
            {
                if (index < _popups.Count && _popups[index] is { OpenGrabs: true } popup && !popup.IsOnParentChain(parent))
                {
                    failures.Add(popup.CloseForCapturing(PopupCloseReason.Code));
                }
            }
        }
        finally
        {
            IsChangingGrab = false;
        }

        return failures;
    }

    // The result of one activation survives both halves of its physical gesture, even after Closed retires a menu.
    internal bool TryToggle(in PopupOpener opener, InvocationContext invocation)
    {
        if (!opener.AcceptsActivation(invocation)) { return false; }
        var gesture = invocation.PopupGesture;
        if (gesture == _lastToggle && _lastOpener.IsSame(opener)) { return true; }

        for (int index = _popups.Count - 1; index >= 0; index--)
        {
            var popup = _popups[index];
            if (!popup.IsOpen || !popup.Opener.IsSame(opener)) { continue; }
            if (popup.OpeningGesture != gesture)
            {
                _lastToggle = gesture;
                _lastOpener = opener;
                popup.CloseFor(PopupCloseReason.Code);
            }
            return true;
        }
        return false;
    }

    internal CleanupFailures CloseGrabbingCapturing(PopupCloseReason reason, Func<Popup, bool>? keep = null,
        Control? hit = null, PointF point = default, PointerButton button = default)
    {
        var failures = default(CleanupFailures);
        for (var index = _popups.Count - 1; index >= 0; index--)
        {
            if (index < _popups.Count && _popups[index] is { OpenGrabs: true } popup && keep?.Invoke(popup) != true &&
                !popup.Opener.KeepsOnPress(hit, point, button))
            {
                failures.Add(popup.CloseForCapturing(reason));
            }
        }

        return failures;
    }

    internal CleanupFailures CloseOutsideAnchorCapturing(PopupCloseReason reason, Control? hit)
    {
        var failures = default(CleanupFailures);
        for (int index = _popups.Count - 1; index >= 0; index--)
        {
            if (index >= _popups.Count ||
                _popups[index] is not { IsOpen: true, OpenGrabs: false } popup ||
                (popup.DismissOutsideAnchor ?? popup.Opener.Control) is not { } anchor)
            {
                continue;
            }

            if (hit?.Surface is { } surface && popup.IsOnParentChain(surface)) { continue; }
            if (!WithinAnchor(hit, anchor))
            {
                failures.Add(popup.CloseForCapturing(reason));
            }
        }

        return failures;
    }

    internal CleanupFailures RetireDetachedAnchors(SurfaceRoot formerSurface)
    {
        var failures = default(CleanupFailures);
        for (int index = _popups.Count - 1; index >= 0; index--)
        {
            if (index < _popups.Count && _popups[index] is { } popup && popup.LostAnchorOn(formerSurface))
            {
                failures.Add(popup.CloseForCapturing(PopupCloseReason.OwnerClosed));
            }
        }
        return failures;
    }

    private static bool WithinAnchor(Control? hit, Control anchor)
    {
        for (var control = hit; control is not null; control = control.Parent)
        {
            if (control == anchor) { return true; }
        }
        return false;
    }

    /// <summary>
    /// Ends what is in progress on every open popup's surface, as a modal operation beginning on the window requires
    /// (section 5): a drag over it is answered with no effect and presses and capture end without activating, on all of
    /// them even when one's callbacks throw; the failures are returned in order.
    /// </summary>
    internal CleanupFailures EndGesturesCapturing()
    {
        var failures = default(CleanupFailures);
        for (var index = _popups.Count - 1; index >= 0; index--)
        {
            if (index < _popups.Count && _popups[index] is { IsOpen: true, OwnSurface: { } surface })
            {
                surface.Router.RefuseDrag();
                failures.Add(surface.Router.CancelPresses());
            }
        }

        return failures;
    }

    /// <summary>Closes every open popup, as its window closing does, all of them even when one throws; failures in order.</summary>
    internal CleanupFailures CloseAllCapturing(PopupCloseReason reason)
    {
        var failures = default(CleanupFailures);
        for (var index = _popups.Count - 1; index >= 0; index--)
        {
            if (index < _popups.Count)
            {
                failures.Add(_popups[index].CloseForCapturing(reason));
            }
        }

        return failures;
    }

    /// <summary>Closes and disposes every popup, as the window's disposal does, keeping every failure.</summary>
    internal CleanupFailures DisposeAll()
    {
        var failures = default(CleanupFailures);
        while (_popups.Count > 0)
        {
            failures.Add(_popups[^1].DisposeCapturing());
        }

        return failures;
    }

    /// <summary>Marks every popup's controls for the window's new theme.</summary>
    internal void InvalidateTheme()
    {
        foreach (var popup in _popups)
        {
            popup.Invalidate(Affects.Inherited | Affects.Measure | Affects.Paint);
        }
    }
}
