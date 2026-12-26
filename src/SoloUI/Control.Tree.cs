using System.Runtime.InteropServices;
using SoloUI.Controls;

namespace SoloUI;

/// <content>The control tree: parent, children, composite parts, attachment to a window and name lookup.</content>
public abstract partial class Control
{
    // Tree order: parts drawn below the public children, the public children, then parts drawn above them.
    private List<Control>? _children;
    private int _partsBelow;
    private int _publicCount;

    // Counts attaches and detaches, so a delivery can tell the attachment it started on from a later one to the same window.
    private int _attachment;
    private Control? _parent;
    private Window? _window;
    private SurfaceRoot? _surface;
    private bool _isPart;
    private bool _borrowedByParent;
    private Window? _notifiedWindow;
    private int _childrenVersion;

    /// <summary>Gets the parent control, or <see langword="null"/> for a window or a control not added anywhere.</summary>
    public Control? Parent => _parent;

    /// <summary>Gets the window the control is attached to, or <see langword="null"/> while it is detached.</summary>
    public Window? Window => _window;

    /// <summary>Gets the resolved theme for this control, including before it joins a window.</summary>
    public Theme EffectiveTheme
    {
        get
        {
            if (ToolboxAppearance is { } appearance && appearance.Contains(this)) { return appearance.Theme; }
            if ((this as Window ?? _window) is { } window)
            {
                return window.ResolvedTheme;
            }

            var application = Application.Current ?? Application.NotYetRunning;
            return application is null ? Theme.DetachedDefault : application.ResolveTheme(application.DefaultTheme);
        }
    }

    /// <summary>
    /// Gets the surface the control is on, the window's or a popup's, for routing, focus and painting; null while detached.
    /// </summary>
    internal SurfaceRoot? Surface => _surface;

    internal bool IsInternalChild => _isPart;

    /// <summary>Gets the children in tree order, parts included, which is the order of painting and of hit testing in reverse.</summary>
    internal ReadOnlySpan<Control> Children => _children is null ? default : CollectionsMarshal.AsSpan(_children);

    /// <summary>Gets the public children, without the internal parts below and above them, as content layouts place them.</summary>
    internal ReadOnlySpan<Control> PublicChildren => Children.Slice(_partsBelow, _publicCount);

    /// <summary>Gets the number of public children.</summary>
    internal int PublicChildCount => _publicCount;

    /// <summary>Returns the first descendant in tree order named <paramref name="name"/> that is a <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The control type to find.</typeparam>
    /// <param name="name">The <see cref="Name"/> to match, compared ordinally.</param>
    /// <returns>The control, or <see langword="null"/> when none matches.</returns>
    /// <remarks>The internal parts of composite controls are never returned or searched.</remarks>
    /// <exception cref="ArgumentException"><paramref name="name"/> is <see langword="null"/> or empty.</exception>
    public T? Find<T>(string name)
        where T : Control
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var children = Children;
        for (var index = _partsBelow; index < _partsBelow + _publicCount; index++)
        {
            var child = children[index];
            if (child is T match && string.Equals(child.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            var found = child.Find<T>(name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Adds <paramref name="part"/> as an internal part of this composite control, which applications cannot reach.</summary>
    /// <param name="part">The part, which must not have a parent.</param>
    /// <param name="above">Whether the part is drawn above the public children, as scroll bars are, rather than below them.</param>
    /// <exception cref="InvalidOperationException">The part already has a parent, or it is a window.</exception>
    /// <exception cref="ObjectDisposedException">This control or the part is disposed.</exception>
    protected void AddPart(Control part, bool above)
    {
        ArgumentNullException.ThrowIfNull(part);
        InsertChild(above ? ChildCount : _partsBelow, part, above ? ChildKind.PartAbove : ChildKind.PartBelow);
    }

    /// <summary>Removes the internal part <paramref name="part"/>, detaching it.</summary>
    /// <param name="part">A part previously added with <see cref="AddPart"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="part"/> is not a part of this control.</exception>
    protected void RemovePart(Control part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part._parent != this || !part._isPart)
        {
            throw new ArgumentException("The control is not a part of this control.", nameof(part));
        }

        RemoveChild(part);
    }

    /// <summary>Called after the control is attached to <paramref name="window"/>, parents before children.</summary>
    /// <param name="window">The window the control now belongs to.</param>
    /// <remarks>Subscribe to anything outside the control's own tree here, never in the constructor.</remarks>
    protected virtual void OnAttached(Window window)
    {
    }

    /// <summary>Called after the control is detached from <paramref name="window"/>, children before parents.</summary>
    /// <param name="window">The window the control belonged to.</param>
    /// <remarks>Release every subscription made in <see cref="OnAttached"/> here.</remarks>
    protected virtual void OnDetached(Window window)
    {
    }

    /// <summary>Inserts a public child at <paramref name="publicIndex"/> among the public children.</summary>
    internal void InsertPublicChild(int publicIndex, Control child)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(publicIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(publicIndex, _publicCount);
        InsertChild(_partsBelow + publicIndex, child, ChildKind.Public);
    }

    /// <summary>Gets the public child at <paramref name="publicIndex"/>.</summary>
    internal Control PublicChild(int publicIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(publicIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(publicIndex, _publicCount);
        return Children[_partsBelow + publicIndex];
    }

    /// <summary>
    /// Moves the public child at <paramref name="from"/> to <paramref name="to"/> while it stays attached, as reordering
    /// does: membership is unchanged, so no structural hook runs, and focus, capture and state inside it are kept.
    /// </summary>
    internal void MovePublicChild(int from, int to)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, _publicCount);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, _publicCount);
        if (from == to || _children is not { } children)
        {
            return;
        }

        var child = children[_partsBelow + from];
        children.RemoveAt(_partsBelow + from);
        children.Insert(_partsBelow + to, child);
        PublicChildrenRevision++;
        Invalidate(Affects.Measure | Affects.Paint);
    }

    // Attachment paints the child, removal damages its old footprint, and layout handles any displaced siblings.
    internal virtual bool HasLocalChildDamage(Control child) => IsPlainPainter && !HasVisualComposition;

    internal int ParentRevision { get; private set; }
    internal int PublicChildrenRevision { get; private set; }

    /// <summary>Gets the position of <paramref name="child"/> among the public children, or -1.</summary>
    internal int IndexOfPublicChild(Control child)
    {
        int index = child._isPart ? -1 : IndexOfChild(child);
        return index < 0 ? -1 : index - _partsBelow;
    }

    private int IndexOfChild(Control child)
    {
        if (child._parent != this || _children is not { } children) { return -1; }
        for (int index = 0; index < children.Count; index++)
        {
            if (ReferenceEquals(children[index], child)) { return index; }
        }
        return -1;
    }

    /// <summary>Removes <paramref name="child"/>, public or part, and detaches it.</summary>
    /// <remarks>Every owed detach callback runs; the first one that threw is rethrown afterwards.</remarks>
    internal void RemoveChild(Control child) => RemoveChildCapturing(child).ThrowIfAny();

    /// <summary>Removes and detaches <paramref name="child"/>, returning the callback failures instead of throwing them.</summary>
    internal CleanupFailures RemoveChildCapturing(Control child) =>
        InTreeOperation((Parent: this, Child: child), static state => state.Parent.RemoveChildCore(state.Child));

    private CleanupFailures RemoveChildCore(Control child)
    {
        VerifyOwnerThread();
        var children = _children;
        int index = IndexOfChild(child);
        if (index < 0 || children is null)
        {
            throw new ArgumentException("The control is not a child of this control.", nameof(child));
        }

        // The area the child covered must repaint, including content it hid.
        _surface?.AddPlacementDamage(child, child.PhysicalBounds);
        Invalidate(HasLocalChildDamage(child) ? Affects.Measure : Affects.Measure | Affects.Paint);
        children.RemoveAt(index);
        _childrenVersion++;
        if (index < _partsBelow)
        {
            _partsBelow--;
        }
        else if (!child._isPart)
        {
            _publicCount--;
            PublicChildrenRevision++;
        }

        child._parent = null;
        child.ParentRevision++;
        child._isPart = false;
        child._borrowedByParent = false;

        // An anchoring record belongs to the parent relationship; a control placed in another parent starts afresh.
        child.ForgetAnchorPlacement();
        var failures = default(CleanupFailures);
        if (child._surface is { } surface)
        {
            // Capture, hover and focus inside the subtree are forgotten before it leaves the surface; a throwing callback
            // there never stops the detach, which reports it afterwards.
            child.MarkDetached();
            failures.Add(surface.Forget(child, this, index));
            failures.Add(surface.Owner.Popups.RetireDetachedAnchors(surface));
        }

        // Always reconciled: a child removed from an already detached parent inside a detach callback still owes its
        // OnDetached. The tree is consistent before any callback runs; a throwing OnDetached leaves it detached.
        child.TouchStructure();
        failures.Add(child.DeliverNotificationsCapturing());
        return failures;
    }

    /// <summary>
    /// Runs after a control became one of this control's children or its content, whichever way it entered: added to a
    /// collection, set as content, or moved here from another parent.
    /// </summary>
    /// <param name="control">The control that entered.</param>
    /// <remarks>
    /// Structural content such as Controls and content slots raises no change events; these hooks are its notification
    /// (section 25). They report membership, not each step: when the outermost tree operation completes, including the
    /// changes its callbacks made, the container learns the net change, so a control that left and came back meanwhile, or
    /// passed through another container, is not reported. Added and removed always alternate for each control. They run
    /// after the tree changed and the attach callbacks ran. A container whose content lives in an inner part, such as a
    /// scroll view, gets them for that content.
    /// </remarks>
    protected virtual void OnControlAdded(Control control)
    {
    }

    /// <summary>
    /// Runs after a control stopped being one of this control's children or its content, whichever way it left: removed,
    /// replaced, adopted by another parent, or disposed, including while this control is disposed.
    /// </summary>
    /// <param name="control">The control that left.</param>
    /// <remarks>Like <see cref="OnControlAdded"/>, it reports the net change of the outermost tree operation.</remarks>
    protected virtual void OnControlRemoved(Control control)
    {
    }

    /// <summary>
    /// Gets the control that reports structural changes of this control's public children: itself, or for an inner part
    /// holding a container's content, that container.
    /// </summary>
    internal virtual Control StructuralOwner => this;

    // The tree operations running on this thread and the controls whose membership they changed; the outermost one
    // reports the net change of each when it returns (section 25).
    [ThreadStatic]
    private static int _treeDepth;

    [ThreadStatic]
    private static List<Control>? _touched;

    private bool _structureTouched;

    /// <summary>
    /// Runs <paramref name="body"/> as one tree operation (section 25). The body's failures and those of reporting the net
    /// change come back together in occurrence order; when the body throws, the outermost operation still reports, and the
    /// exception propagates unchanged when it is the only failure, or with the others as an aggregate.
    /// </summary>
    internal static CleanupFailures InTreeOperation<TState>(TState state, Func<TState, CleanupFailures> body)
    {
        BeginTreeOperation();
        CleanupFailures failures;
        try
        {
            failures = body(state);
        }
        catch (Exception exception)
        {
            var all = default(CleanupFailures);
            all.Add(exception);
            all.Add(EndTreeOperation());
            if (all.HasSeveral)
            {
                all.ThrowIfAny();
            }

            throw;
        }

        failures.Add(EndTreeOperation());
        return failures;
    }

    // Starts a tree operation; operations started inside it, by it or its callbacks, report with it.
    private static void BeginTreeOperation() => _treeDepth++;

    // Ends a tree operation. The outermost one reconciles every touched control once, in the order they were touched, as
    // still part of the operation, so changes the hooks make join the same pass; it returns the hooks' failures.
    private static CleanupFailures EndTreeOperation()
    {
        if (_treeDepth > 1)
        {
            _treeDepth--;
            return default;
        }

        var failures = default(CleanupFailures);
        try
        {
            for (var index = 0; _touched is { } touched && index < touched.Count; index++)
            {
                var control = touched[index];
                control._structureTouched = false;
                failures.Add(control.ReconcileStructure());
            }
        }
        finally
        {
            _touched?.Clear();
            _treeDepth = 0;
        }

        PublishSelectionOrderChanges(ref failures);
        return failures;
    }

    private void TouchStructure()
    {
        if (!_structureTouched)
        {
            _structureTouched = true;
            (_touched ??= []).Add(this);
        }
    }

    // The container this control was last reported to as having entered, or null; hooks follow state, not the walk.
    private Control? _reportedOwner;

    // The container this control currently belongs to as a public child or content, or null.
    private Control? CurrentStructuralOwner => _parent is { } parent && !_isPart ? parent.StructuralOwner : null;

    // Brings what containers were told in line with where the control actually is: a removal from the container it was
    // reported to, then an addition to the one it is in now. A change made by a callback reconciles itself first, so
    // reports never run out of order and a control that left and came back meanwhile is not reported at all.
    private CleanupFailures ReconcileStructure()
    {
        var failures = default(CleanupFailures);
        while (_reportedOwner != CurrentStructuralOwner)
        {
            if (_reportedOwner is { } former)
            {
                _reportedOwner = null;
                failures.Add(former.NotifyStructure(this, added: false));
                continue;
            }

            var current = CurrentStructuralOwner;
            _reportedOwner = current;
            failures.Add(current?.NotifyStructure(this, added: true) ?? default);
        }

        return failures;
    }

    // Runs the hook, keeping its failure so the rest of the change completes, as attach and detach callbacks do.
    private CleanupFailures NotifyStructure(Control child, bool added)
    {
        var failures = default(CleanupFailures);
        try
        {
            if (added)
            {
                OnControlAdded(child);
            }
            else
            {
                OnControlRemoved(child);
            }
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    /// <summary>Runs the release hook, returning its failure instead of throwing it, so disposal goes on.</summary>
    internal CleanupFailures ReleaseOwnedCapturing()
    {
        var failures = default(CleanupFailures);
        try
        {
            Dispose(disposing: true);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    /// <summary>Disposes this control, returning its failure instead of throwing it, so a parent's disposal goes on.</summary>
    internal CleanupFailures DisposeCapturing()
    {
        var failures = default(CleanupFailures);
        try
        {
            Dispose();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    private void ReleaseFrameworkStateCapturing(ref CleanupFailures failures)
    {
        var textMenu = _builtInTextMenu;
        _builtInTextMenu = null;
        ContextMenu?.RemoveReference(this);
        ContextMenuEntry = null;
        if (textMenu is not null)
        {
            failures.Capture(textMenu, static menu => menu.Dispose());
        }

        try
        {
            failures.Add(ReleaseFrameworkState());
        }
        catch (Exception error)
        {
            failures.Add(error);
        }
    }

    internal static void DisposeOwnedPart(ControlPart part, ref CleanupFailures failures)
    {
        try
        {
            part.Release();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            part.Dispose();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
    }

    private int ChildCount => _children?.Count ?? 0;

    /// <summary>Returns why <paramref name="child"/> cannot become a child of this control now, or null when it can.</summary>
    internal Exception? AdoptionRefusal(Control child)
    {
        VerifyOwnerThread();
        child.VerifyOwnerThread();
        if (IsDisposingOrDisposed)
        {
            return new ObjectDisposedException(GetType().FullName);
        }

        if (child.IsDisposingOrDisposed)
        {
            return new ObjectDisposedException(child.GetType().FullName);
        }

        if (child._parent is not null)
        {
            return new InvalidOperationException("The control already has a parent; remove it from that parent first.");
        }

        if (child is Window)
        {
            return new InvalidOperationException("A window is a top-level control and cannot be added to a parent.");
        }

        if (child is Popup)
        {
            return new InvalidOperationException("A popup is a surface of its own; add it to a window's Popups instead.");
        }

        // Edge case: adding an ancestor would make the tree a cycle.
        for (var ancestor = this; ancestor is not null; ancestor = ancestor._parent)
        {
            if (ancestor == child)
            {
                return new InvalidOperationException("A control cannot be added to itself or to one of its descendants.");
            }
        }

        return ChildRefusal(child);
    }

    /// <summary>Returns why this container does not take <paramref name="child"/>, as a menu takes only items, or null.</summary>
    private protected virtual Exception? ChildRefusal(Control child) => null;

    private protected virtual void ReconcileAdoptedState() { }

    /// <summary>
    /// Inserts a public child like <see cref="InsertPublicChild"/>, returning the attach callback failures instead of
    /// throwing them; a refused adoption still throws before anything changes.
    /// </summary>
    internal CleanupFailures InsertPublicChildCapturing(int publicIndex, Control child)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(publicIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(publicIndex, _publicCount);
        return InsertChildCapturing(_partsBelow + publicIndex, child, ChildKind.Public);
    }

    internal CleanupFailures BorrowPart(Control child) => InsertChildCapturing(ChildCount, child, ChildKind.BorrowedPart);

    private void InsertChild(int index, Control child, ChildKind kind) => InsertChildCapturing(index, child, kind).ThrowIfAny();

    private CleanupFailures InsertChildCapturing(int index, Control child, ChildKind kind) =>
        InTreeOperation(
            (Parent: this, Index: index, Child: child, Kind: kind),
            static state => state.Parent.InsertChildCore(state.Index, state.Child, state.Kind));

    private CleanupFailures InsertChildCore(int index, Control child, ChildKind kind)
    {
        if (kind != ChildKind.BorrowedPart && child is Menu { SplitOwner: not null })
        {
            throw new InvalidOperationException("A split button already owns the menu.");
        }

        if (AdoptionRefusal(child) is { } refusal)
        {
            throw refusal;
        }

        child.ValidateToolTipAdoption(this);

        // Every piece of bookkeeping commits before any callback runs, so a callback sees a consistent tree and a
        // throwing callback cannot leave the counts disagreeing with the children.
        (_children ??= []).Insert(index, child);
        _childrenVersion++;
        child._parent = this;
        child.ParentRevision++;
        child._isPart = kind != ChildKind.Public;
        child._borrowedByParent = kind == ChildKind.BorrowedPart;
        if (kind == ChildKind.Public)
        {
            _publicCount++;
            PublicChildrenRevision++;
        }
        else if (kind == ChildKind.PartBelow)
        {
            _partsBelow++;
        }

        if (_window is { } window && _surface is { } surface)
        {
            child.MarkAttached(window, surface);
        }

        // Invalidated after attaching, so the window hears about the new child and schedules a frame; the parent lays
        // out again for its new child, even when the child itself is a size boundary.
        child.Invalidate(Affects.Measure | Affects.Paint | Affects.Inherited);
        Invalidate(HasLocalChildDamage(child) ? Affects.Measure : Affects.Measure | Affects.Paint);
        child.TouchStructure();
        var failures = default(CleanupFailures);
        failures.Capture(child, static control => control.ReconcileAdoptedState());
        failures.Add(child.DeliverNotificationsCapturing());
        return failures;
    }

    /// <summary>Makes this control the root of its own surface, without calling <see cref="OnAttached"/> on it.</summary>
    /// <remarks>A window is attached to itself from construction, before a derived constructor could handle a callback.</remarks>
    private protected void AttachAsRoot(Window window, SurfaceRoot surface)
    {
        _window = window;
        _surface = surface;
        _notifiedWindow = window;
    }

    /// <summary>
    /// Attaches this parentless control as the root of its own surface, such as a popup added to a window's popups,
    /// delivering the attach callbacks of its subtree and returning their failures.
    /// </summary>
    internal CleanupFailures AttachAsSurfaceRoot(Window window, SurfaceRoot surface)
    {
        MarkAttached(window, surface);
        return DeliverNotificationsCapturing();
    }

    /// <summary>Detaches a surface root attached by <see cref="AttachAsSurfaceRoot"/>, delivering the detach callbacks.</summary>
    internal CleanupFailures DetachAsSurfaceRoot()
    {
        MarkDetached();
        return DeliverNotificationsCapturing();
    }

    // Phase one of attaching: the whole subtree belongs to the window and surface before any callback runs.
    private void MarkAttached(Window window, SurfaceRoot surface)
    {
        _window = window;
        _surface = surface;
        _attachment++;
        if (this is Controls.WebView webView) { webView.TrackShowing(surface); }
        surface.GeometryChanged();
        TrackCompositionVisuals(surface, attach: true);
        InvalidateSelectionOrder(surface);
        var children = _children;
        for (var index = 0; children is not null && index < children.Count; index++)
        {
            children[index].MarkAttached(window, surface);
        }
    }

    private void MarkDetached()
    {
        var former = _surface;
        former?.GeometryChanged();
        if (former is not null) { TrackCompositionVisuals(former, attach: false); }
        if (this is Controls.WebView webView) { webView.TrackShowing(null); }
        _window = null;
        former?.ForgetFocusPaint(this);
        _surface = null;
        _attachment++;
        _alignmentArrangement = AlignmentArrangement.None;
        _settledDock = null;
        InvalidateSelectionOrder(former);
        StopTimers();
        var children = _children;
        for (var index = 0; children is not null && index < children.Count; index++)
        {
            children[index].MarkDetached();
        }
    }

    // Callbacks follow state, not walk position. Each control remembers the window its OnAttached was delivered for. The
    // detach pass, children first, delivers OnDetached wherever that differs from the actual window; the attach pass,
    // parents first, delivers OnAttached wherever it is missing. A callback that changes the tree runs its own passes for
    // what it moved, and a walk whose children changed restarts; revisited controls are already balanced, so every
    // attachment gets exactly one OnAttached and one matching OnDetached whatever callbacks do to the tree.
    //
    // Every owed callback is delivered even when another throws: each callback's exception is recorded, the walks go on,
    // and the failures are rethrown once both passes finished, one unchanged or several as an aggregate in occurrence
    // order, so a throwing descendant never cheats its parent of its OnDetached or a later sibling of its OnAttached.
    private void DeliverNotifications() => DeliverNotificationsCapturing().ThrowIfAny();

    private CleanupFailures DeliverNotificationsCapturing()
    {
        var failures = default(CleanupFailures);
        DeliverDetaches(ref failures);
        DeliverAttaches(ref failures);
        return failures;
    }

    private void DeliverDetaches(ref CleanupFailures failures)
    {
        var children = _children;
        var version = _childrenVersion;
        for (var index = 0; children is not null && index < children.Count; index++)
        {
            children[index].DeliverDetaches(ref failures);
            if (version != _childrenVersion)
            {
                version = _childrenVersion;
                index = -1;
            }
        }

        if (_notifiedWindow is { } notified && notified != _window)
        {
            _notifiedWindow = null;
            InvokeDetached(notified, ref failures);
        }
    }

    private void DeliverAttaches(ref CleanupFailures failures)
    {
        if (_window is { } window && _notifiedWindow != window)
        {
            if (_notifiedWindow is { } stale)
            {
                // Edge case: moved between windows inside a callback before its detach was delivered.
                _notifiedWindow = null;
                InvokeDetached(stale, ref failures);
            }

            if (_window != window)
            {
                return;
            }

            _notifiedWindow = window;
            InvokeAttached(window, ref failures);
        }

        var children = _children;
        var version = _childrenVersion;
        for (var index = 0; children is not null && index < children.Count; index++)
        {
            children[index].DeliverAttaches(ref failures);
            if (version != _childrenVersion)
            {
                version = _childrenVersion;
                index = -1;
            }
        }
    }

    // The two lifecycle callback sites of the cleanup guarantee: application code runs here, and its exception is recorded
    // for after the walk.
    private void InvokeAttached(Window window, ref CleanupFailures failures)
    {
        try
        {
            OnAttached(window);
            if (this is IPersonalizedControl { PersistPersonalization: true, PersonalizationKey: { Length: > 0 } } &&
                Window == window && window.Host is { } host)
            {
                host.Application.QueuePersonalizationRestore(window);
            }
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
    }

    private void InvokeDetached(Window window, ref CleanupFailures failures)
    {
        // A tooltip shown for a control leaving its window hides first; a failure hiding it never skips the control's own
        // detach callback, and both are reported.
        try
        {
            failures.Add(window.HideToolTipFor(this));
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            OnDetached(window);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
    }

    private enum ChildKind
    {
        Public,
        PartBelow,
        PartAbove,
        BorrowedPart,
    }
}
