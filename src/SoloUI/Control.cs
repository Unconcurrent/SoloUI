using System.Drawing;

namespace SoloUI;

// Design: Control.
// Scope: Rules every control follows; each control file adds only its own look. Names such as ControlHeight, IconSize
//   or FieldPadding are ThemeMetrics values and must be read from the theme; plain numbers are the control's own fixed
//   shape. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Colour: Paint only theme roles and ThemeMetrics, never literals. State colours come from Theme.StateColor and
//   StateTextColor: hover 12 % and pressed 22 % toward Foreground, busy 35 % and disabled 60 % toward Background,
//   disabled text 55 %. Order: Disabled, Busy, Pressed while hovered, Hovered, Default.
// Shape: Corner radius 0 everywhere; radio buttons are the only round shape. Borders and separators are 1 px Border;
//   input field borders are 1 px Input. No shadows except popups (PopoverShadow) and dialogs (DialogShadow).
// Motion: No transitions, fades or easing: every state change repaints in its final look in the next frame. The only
//   animations are the indeterminate ProgressBar and the caret blink.
// Focus: The framework draws the focus ring while HasKeyboardFocus is true, however focus arrived: 1 px Ring, 2 px
//   outside the bounds. Text and dropdown fields turn their own border Ring instead; focused rows draw a 1 px Ring
//   outline inside the row. Display text never shows a ring, only its selection.
// Text: Inter 13 on an 18 line in Foreground; secondary text, tooltips, status and error messages 12; dialog titles 14
//   semibold; section headers 11 uppercase semibold MutedForeground. Numbers in tables and number fields use tabular
//   figures. Text that does not fit ends in an ellipsis unless the control wraps.
// Icons: Bundled Lucide outlines, IconSize in buttons and bars, SmallIconSize inside fields, rows and tabs, stroke 1.75
//   logical units after fitting, before surface scale; ordinary SVG strokes scale normally. Coloured like the text
//   beside them, so they follow the state colours too.
// Feel: Hover follows the pointer immediately. Pressed shows only while the pointer is over the pressed control;
//   leaving shows Default, coming back shows Pressed again. Busy shows the busy cursor and drops clicks; Disabled
//   ignores input and never shows hover.
// Tooltips: ToolTip and ToolTipText show 500 ms after the pointer rests on the control, below the pointer, in a
//   non-grabbing popup: Popover fill, 1 px Border, PopoverShadow, PopupPadding above and below, FieldPadding beside,
//   SmallFont, wrapping at 400. They hide on press, key press, wheel or leave, and never take focus.
// Review: Check both White and Black, scales 1, 1.5 and 2, every state, keyboard only use, and that nothing repaints
//   or allocates when nothing changed.
/// <summary>The base class of everything drawn inside a window.</summary>
/// <remarks>
/// <para>
/// A control has at most one parent. Adding it to a parent that belongs to a window attaches it, and removing it detaches
/// it. A detached control may be added again. Detaching is not disposing.
/// </para>
/// <para>
/// A property setter stores its value through <see cref="Set{T}(ref T, T, Affects)"/>, which compares it, records what the change
/// <see cref="Affects"/> and returns whether it changed, so the control raises its own change event only on a change.
/// Applications never call a refresh method.
/// </para>
/// </remarks>
public abstract partial class Control : IDisposable
{
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;

    private string? _name;
    private bool? _visible;
    private bool? _enabled;
    private Affects _pending;
    private bool _layoutDirty;
    private bool _disposed;
    private bool _disposing;
    private List<UITimer>? _timers;
    private List<Action>? _ownedEventReleases;
    private ControlComposition? _composition;

    /// <summary>Gets or sets the name that identifies the control to <see cref="Find{T}"/>, in diagnostics and in test failures.</summary>
    /// <remarks>Empty by default. Names need not be unique; <see cref="Find{T}"/> returns the first match in tree order.</remarks>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public string Name
    {
        get => _name ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Set(ref _name, value, Affects.None);
        }
    }

    /// <summary>Gets or sets whether the control is shown. A hidden control takes no space in layout and receives no input.</summary>
    public bool Visible
    {
        get => _visible ?? true;
        set => SetVisibleRequest(value);
    }

    private void SetVisibleRequest(bool? value)
    {
        if (Set(ref _visible, value, Affects.Measure | Affects.Paint))
        {
            InvalidateSelectionOrder();
            // A hidden control can be left out of the next arrangement altogether.
            if (!Visible) _surface?.AddPlacementDamage(this, PhysicalBounds);
            InvalidateParentPlacement();
            if (value == false)
            {
                _surface?.RevalidateFocus();
            }
        }
    }

    /// <summary>Gets or sets whether the control accepts input. Disabling a control disables its whole subtree.</summary>
    /// <remarks>This is the control's own setting; <see cref="IsEnabledInTree"/> also considers its ancestors.</remarks>
    public bool Enabled
    {
        get => _enabled ?? true;
        set => SetEnabledRequest(value);
    }

    private void SetEnabledRequest(bool? value)
    {
        if (Set(ref _enabled, value, Affects.Inherited | Affects.Paint))
        {
            InvalidateSelectionOrder();
            if (value == false)
            {
                _surface?.RevalidateFocus();
            }
            NotifyDesignInputEligibilityChanged();
        }
    }

    /// <summary>Gets whether the control and every ancestor are enabled.</summary>
    public bool IsEnabledInTree
    {
        get
        {
            for (var control = this; control is not null; control = control._parent)
            {
                if (!control.Enabled)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Gets whether the control has been disposed.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Gets whether disposal has started or finished, after which the control cannot be inserted or receive children.</summary>
    internal bool IsDisposingOrDisposed => _disposed || _disposing;

    /// <summary>Gets what changed since the framework last processed this control, for the frame.</summary>
    internal Affects PendingChanges => _pending;

    /// <summary>Gets whether the control or a descendant needs layout, for the frame.</summary>
    internal bool IsLayoutDirty => _layoutDirty;

    /// <summary>
    /// Ends the control: detaches it from its parent, disposes its children last first, calls
    /// <see cref="Dispose(bool)"/> with <see langword="true"/> and releases framework state such as its timers.
    /// Later calls do nothing.
    /// </summary>
    /// <remarks>
    /// Every step runs even when one throws; then the single exception is rethrown unchanged, or several together as an
    /// <see cref="AggregateException"/>. A disposed control cannot be added to a parent again, and using it throws
    /// <see cref="ObjectDisposedException"/>.
    /// </remarks>
    public void Dispose()
    {
        VerifyOwnerThread();
        if (_disposed || _disposing)
        {
            return;
        }

        // From here the control and everything still inside it refuse insertion, so a callback can neither re-add the
        // control somewhere live nor re-add a child to it and stall the loop below.
        _disposing = true;

        // The whole disposal, resource hook and framework cleanup included, is one tree operation: containers learn its net
        // change once it is done, including changes the hook makes.
        try
        {
            InTreeOperation(this, static control => control.DisposeCore()).ThrowIfAny();
        }
        finally
        {
            GC.SuppressFinalize(this);
        }
    }

    private CleanupFailures DisposeCore()
    {
        var failures = default(CleanupFailures);
        if (_surface?.Host?.Offscreen is { } presentation && presentation.Content == this)
            failures.Add(presentation.Retire());
        if (_parent is { } parent)
        {
            failures.Add(parent.RemoveChildCapturing(this));
        }

        // Each child's own Dispose detaches it first, so every round removes one child; a callback that removes or adds
        // siblings only changes what the next round finds, and a child already being disposed re-entrantly is only removed.
        while (_children is { Count: > 0 } children)
        {
            var child = children[^1];
            failures.Add(child.IsDisposingOrDisposed || child._borrowedByParent
                ? RemoveChildCapturing(child)
                : child.DisposeCapturing());
        }

        ReleaseToolTip(ref failures);
        failures.Add(ReleaseOwnedCapturing());

        // Framework state goes last and never depends on the hook above: timers, then state a derived framework type owns,
        // such as a window's native surface.
        StopTimers();
        _timers = null;
        ReleaseInputState();
        ReleaseOwnedEvents();
        ReleasePresentations();
        _composition?.DisposeParts(ref failures);
        _composition = null;
        ReleaseFrameworkStateCapturing(ref failures);
        _disposed = true;
        return failures;
    }

    /// <summary>Gets this control's owned visual and behavior composition.</summary>
    protected ControlComposition Composition
    {
        get
        {
            VerifyMutable();
            return _composition ??= new ControlComposition(this);
        }
    }

    internal ControlComposition? CompositionIfAny => _composition;

    /// <summary>Checks that a custom setter can mutate this control before changing its declared values or content.</summary>
    /// <exception cref="ObjectDisposedException">The control is being disposed or is disposed.</exception>
    /// <exception cref="InvalidOperationException">The caller is on a different thread from the control's owner.</exception>
    protected void VerifyMutable()
    {
        ThrowIfTerminal();
        VerifyOwnerThread();
    }

    internal void VerifyOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            throw new InvalidOperationException("This operation requires the thread that created the control.");
        }
    }

    /// <summary>
    /// Compares <paramref name="value"/> with <paramref name="field"/>, stores it when it differs and records what the change
    /// affects. Every public property setter of a control uses this helper.
    /// </summary>
    /// <typeparam name="T">The property type.</typeparam>
    /// <param name="field">The backing field.</param>
    /// <param name="value">The new value.</param>
    /// <param name="affects">What a change of this property affects.</param>
    /// <returns><see langword="true"/> when the value changed, so the caller raises its change event.</returns>
    /// <exception cref="ObjectDisposedException">The control is disposed.</exception>
    protected bool Set<T>(ref T field, T value, Affects affects) => Set(ref field, value, affects, EqualityComparer<T>.Default);

    /// <summary>
    /// Stores <paramref name="value"/> like <see cref="Set{T}(ref T, T, Affects)"/>, deciding whether it changed with
    /// <paramref name="comparer"/>, for values whose identity matters more than their contents.
    /// </summary>
    /// <typeparam name="T">The property type.</typeparam>
    /// <param name="field">The backing field.</param>
    /// <param name="value">The new value.</param>
    /// <param name="affects">What a change of this property affects.</param>
    /// <param name="comparer">Decides whether the old and new values are the same.</param>
    /// <returns><see langword="true"/> when the value changed.</returns>
    /// <exception cref="ObjectDisposedException">The control is disposed.</exception>
    protected bool Set<T>(ref T field, T value, Affects affects, IEqualityComparer<T> comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        VerifyMutable();
        if (comparer.Equals(field, value))
        {
            return false;
        }

        field = value;
        Invalidate(affects);
        return true;
    }

    /// <summary>Releases what this control owns, such as bitmaps, caches and subscriptions outside its own tree.</summary>
    /// <param name="disposing">Always <see langword="true"/>: the framework calls it from <see cref="Dispose()"/>.</param>
    /// <remarks>
    /// Called once, after the control was detached and its children were disposed, and before the framework releases its
    /// own state, so an override never needs to dispose children or detach. This base implementation does nothing, so the
    /// framework's cleanup never depends on a base call; a class deriving from a component that overrides this method calls
    /// <c>base.Dispose(disposing)</c>, as in any .NET hierarchy, so that component releases what it owns. An exception
    /// thrown here does not stop the disposal.
    /// </remarks>
    protected virtual void Dispose(bool disposing)
    {
    }

    /// <summary>Releases framework state a framework type owns, after the overridable release hook, whatever it did.</summary>
    private protected virtual CleanupFailures ReleaseFrameworkState() => default;

    internal bool CanDeliverOwnedEvent =>
        Environment.CurrentManagedThreadId == _ownerThread && !IsDisposingOrDisposed;

    internal void VerifyPartOwnerAccess() => VerifyMutable();

    internal void RegisterOwnedEvent(Action release)
    {
        VerifyMutable();
        (_ownedEventReleases ??= []).Add(release);
    }

    private void ReleaseOwnedEvents()
    {
        if (_ownedEventReleases is not { } releases)
        {
            return;
        }

        _ownedEventReleases = null;
        foreach (var release in releases)
        {
            release();
        }
    }

    /// <summary>Records <paramref name="timer"/> as owned by this control, so detaching stops it.</summary>
    internal void AdoptTimer(UITimer timer) => (_timers ??= []).Add(timer);

    internal void ReleaseTimer(UITimer timer) => _timers?.Remove(timer);

    /// <summary>Stops every timer this control owns.</summary>
    internal void StopTimers()
    {
        var timers = _timers;
        for (var index = 0; timers is not null && index < timers.Count; index++)
        {
            timers[index].Stop();
        }
    }

    /// <summary>Records what a change affects; the window applies it in its next frame.</summary>
    /// <param name="affects">What changed.</param>
    /// <param name="restrictHoverPaint">Whether the owner's audited hover change only needs uncertain painters repainted.</param>
    internal void Invalidate(Affects affects, bool restrictHoverPaint = false)
    {
        if (_surface?.Host?.Application is { IsInspectionActive: true } application)
        { application.NotifyDescriptionChanged(this); }
        if (affects == Affects.None)
        {
            return;
        }

        _pending |= affects;
        if ((affects & Affects.Inherited) != 0)
        {
            // Inherited values such as the theme feed descendants' measurements, so every one is measured again.
            MarkSubtreeMeasureDirty(this);
        }

        if ((affects & Affects.Measure) != 0)
        {
            _layoutInputRevision++;
            InvalidateLayout();
        }

        if ((affects & Affects.Paint) != 0)
        {
            // An invariant hover can matter to other painters, but this control's pixels did not change.
            if (!restrictHoverPaint) PaintRevision++;
            _surface?.RequestPaint(this, restrictHoverPaint);
        }

        _surface?.RequestFrame();
        InvalidatePresenters(affects);
    }

    // A bounded visual contributes to the retained pixels without requesting an owner-wide repaint.
    internal void VisualPaintChanged() => PaintRevision++;

    // Local raster changes need no layout. Include fractional edge pixels and respect every ancestor clip.
    internal void InvalidateRegion(RectangleF area)
    {
        if (_surface is not { } surface || !Visible) { return; }
        PaintRevision++;
        var bounds = RectangleF.Intersect(LocalBounds, area);
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        var pixels = ProjectChildDeviceBounds(bounds);
        pixels.Inflate(1, 1);
        pixels.Intersect(WindowFrame.ClipOf(this));
        if (pixels.Width <= 0 || pixels.Height <= 0) { return; }
        surface.AddDamage(pixels);
        surface.RequestFrame();
        InvalidatePresenters(Affects.Paint);
    }

    private static void MarkSubtreeMeasureDirty(Control control)
    {
        control._layoutInputRevision++;
        control.MarkMeasureDirty();
        control._layoutDirty = true;
        foreach (var child in control.Children)
        {
            MarkSubtreeMeasureDirty(child);
            child.InvalidatePresenters(Affects.Inherited);
        }
    }

    // Section 10: this control and its ancestors are measured again, up to the first ancestor whose size cannot depend on
    // its children; above that, ancestors are only marked so the frame finds the dirty subtree.
    private void InvalidateLayout()
    {
        MarkMeasureDirty();
        _layoutDirty = true;
        var remeasure = !HasExplicitSize;
        for (var ancestor = _parent; ancestor is not null; ancestor = ancestor._parent)
        {
            if (remeasure)
            {
                ancestor.MarkMeasureDirty();
                remeasure = !ancestor.HasExplicitSize;
            }

            if (ancestor._layoutDirty && !remeasure)
            {
                break;
            }

            ancestor._layoutDirty = true;
        }
    }

    /// <summary>Clears what the frame processed for this control.</summary>
    internal void ClearPendingChanges()
    {
        _pending = Affects.None;
        _layoutDirty = false;
    }
}
