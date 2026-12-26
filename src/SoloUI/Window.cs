using System.Drawing;
using SoloUI.Text;

namespace SoloUI;

// Design: Window.
// Look: Background fill under the whole client area; the system title bar where the platform draws one, otherwise
//   TitleBar. No border of its own. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme
//   roles.
// Behaviour: Content-sized unless Size is set; inactive windows keep painting and show inactive selections. Closing
//   awaits Closing; a dialog or popup restores the focus it took.
/// <summary>A top-level window: its title, theme and control tree.</summary>
/// <remarks>
/// A window is the root of its control tree and is always attached to itself, so its own <c>OnAttached</c> and
/// <c>OnDetached</c> are never called. It cannot be added to another control. Show it with <see cref="Show()"/> while the
/// application runs, or through <c>Application.Run</c> for the main window, and close it with <see cref="CloseAsync"/>.
/// </remarks>
public partial class Window : Control
{
    internal void AddClientOverlay(VisualPart overlay) => Composition.Add(overlay, CompositionLayer.Overlay);

    internal Action? ShowingRetired { get; set; }

    private readonly ControlCollection _controls;
    private ClosingDecision? _decision;
    private readonly SurfaceRoot _root;
    private readonly ValueChangeEvent<EventArgs> _selectionChanged;
    private int _modalDepth;
    private string? _title;
    private float _zoom = 1f;
    private Theme? _theme;
    private HandlerList<ClosingEventArgs> _closing;

    /// <summary>Creates a hidden window with the <see cref="Theme.Default"/> theme.</summary>
    public Window()
    {
        _controls = new ControlCollection(this);
        _backdropChanged = new(this);
        _selectionChanged = new ValueChangeEvent<EventArgs>(this);
        _activationChanged = new ValueChangeEvent<EventArgs>(this);
        _stateChanged = new ValueChangeEvent<EventArgs>(this, (_, args) => OnStateChanged(args));
        _root = new SurfaceRoot(this, this, new SurfaceTextSelection(NotifyTextSelectionChanged));
        AttachAsRoot(this, _root);
    }

    /// <summary>Gets the window's controls, laid out by <c>Dock</c> and <c>Anchor</c>.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several controls at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }

    /// <summary>Gets or sets the title shown by the system.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public string Title
    {
        get => _title ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetTitleRequest(value);
        }
    }

    /// <summary>Clears the title declaration and restores the default title.</summary>
    public void ResetTitle() => SetTitleRequest(null);

    private void SetTitleRequest(string? title)
    {
        var previous = Title;
        if (Set(ref _title, title, Affects.None) && Title != previous)
        {
            Host?.Surface?.SetTitle(Title);
            _titleBar?.Invalidate(Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets or sets how large everything in the window is drawn, compared with the scale of the system.</summary>
    /// <value>1 by default. Every length in the window, its own size included, counts in the enlarged pixels.</value>
    /// <remarks>A change keeps the window as large as it is, so its content gets less room or more. A popup keeps the zoom with
    /// which it was opened.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not between 0.25 and 8.</exception>
    public float Zoom
    {
        get => _zoom;
        set
        {
            if (value is not (>= .25f and <= 8)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (!Set(ref _zoom, value, Affects.None) || Host is not { } host) { return; }
            host.ChangeZoom(value);
            host.Surface?.SetSizeLimits(host.ToSystem(MinimumSize), host.ToSystem(MaximumSize));
        }
    }

    /// <summary>Gets or sets the local theme request. A null request inherits the application default.</summary>
    /// <remarks><see cref="Theme.Default"/> follows the system light/dark preference and accent colour.</remarks>
    public Theme? Theme
    {
        get => _theme;
        set
        {
            // By reference: Theme.Default equals Theme.White by value but follows the system, so switching between them
            // is a change.
            if (Set(ref _theme, value, Affects.Inherited | Affects.Measure | Affects.Paint, ReferenceEqualityComparer.Instance))
            {
                // Section 19: popups use their window's theme.
                Popups.InvalidateTheme();
            }
        }
    }

    /// <summary>Restores inheritance of the application theme.</summary>
    public void ResetTheme() => Theme = null;

    internal void InvalidateApplicationTheme()
    {
        if (_theme is null)
        {
            Invalidate(Affects.Inherited | Affects.Measure | Affects.Paint);
            Popups.InvalidateTheme();
        }
    }

    /// <summary>Occurs when the window is asked to close, by <see cref="CloseAsync"/> or the system's close button.</summary>
    /// <remarks>Set <see cref="ClosingEventArgs.Cancel"/>, after an <see langword="await"/> if needed, to keep the window open.</remarks>
    public event UIHandler<ClosingEventArgs>? Closing
    {
        add
        {
            VerifyMutable();
            _closing.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _closing.Remove(value);
        }
    }

    internal Theme ResolvedTheme
    {
        get
        {
            var application = Host?.Application ?? Application.Current ?? Application.NotYetRunning;
            var request = _theme ?? application?.DefaultTheme ?? Theme.Default;
            return application?.ResolveTheme(request) ?? (ReferenceEquals(request, Theme.Default) ? Theme.DetachedDefault : request);
        }
    }

    /// <summary>
    /// Observes the start of a routed key or pointer button action, including actions handled by a child.
    /// Return an optional callback to compare the resulting state after successful routing and default actions.
    /// The event arguments are borrowed for this call only. A failed or retired route discards the callback.
    /// </summary>
    protected internal virtual Action? BeforeButtonInput(Input.RoutedInputEventArgs input, bool down) => null;

    /// <summary>Paints the window background with the theme's Background role.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The background colour.</returns>
    protected override Color DefaultBackColor(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return theme.WindowSurface.IsEmpty ? theme.Background : theme.WindowSurface;
    }

    /// <summary>Uses the theme's Foreground for the window's text, the root of foreground inheritance.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The foreground colour.</returns>
    protected override Color DefaultForeColor(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return theme.Foreground;
    }

    /// <summary>Measures the window's controls by their Dock and Anchor.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var visible = CaptionInsets.Inset(available);
        var title = _titleBar?.Measure(new SizeF(visible.Width,
            HasMergedClientCaption ? visible.Height : DesiredChromeHeight)) ?? SizeF.Empty;
        var chrome = DesiredChromeHeight;
        var caption = MeasureCaption(new(visible.Width, Math.Max(0, visible.Height - chrome)));
        var padding = Padding;
        var content = padding.Outset(DockAnchorLayout.Measure(this, padding.Inset(visible, chrome + caption.Height)),
            chrome + caption.Height);
        return CaptionInsets.Outset(new(Math.Max(content.Width, Math.Max(caption.Width, title.Width)), content.Height));
    }

    /// <summary>Arranges the window's content and reserves its own title band.</summary>
    /// <param name="size">The window's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var insets = CaptionInsets;
        var visible = insets.Inset(size);
        float desired = DesiredChromeHeight;
        float chrome = HasMergedClientCaption
            ? ResolveArrangedCaptionHeight(visible, desired, MergedCaptionFloor)
            : MathF.Min(visible.Height, desired);
        ChromeTop = chrome;
        _arrangedCaptionHeight = ArrangeCaption(new(visible.Width, visible.Height - chrome), insets.Left, insets.Top + chrome);
        DockAnchorLayout.Arrange(this, ContentBounds(size, chrome + _arrangedCaptionHeight));
        _titleBar?.ArrangeExact(new RectangleF(insets.Left, insets.Top, visible.Width, chrome));
        Host?.Desktop?.Fit(ClientContentBounds);
    }

    internal RectangleF ClientContentBounds
    {
        get
        {
            var size = LocalBounds.Size;
            return ContentBounds(size, MathF.Min(size.Height, ChromeTop + _arrangedCaptionHeight));
        }
    }

    internal SizeF ClientMeasureRoom(SizeF available) => Padding.Inset(CaptionInsets.Inset(available), ChromeTop + _arrangedCaptionHeight);

    private RectangleF ContentBounds(SizeF size, float chrome)
    {
        var insets = CaptionInsets;
        var padding = Padding;
        var room = padding.Inset(insets.Inset(size), chrome);
        return new RectangleF(insets.Left + padding.Left, insets.Top + padding.Top + chrome, room.Width, room.Height);
    }

    /// <summary>Gets the window's shortcuts, which keys reach after the focused control and its parents leave them unhandled.</summary>
    public ShortcutTable Shortcuts => field ??= new ShortcutTable(this);

    internal Controls.MenuBar? MenuBar { get; set; }

    /// <summary>Gets whether the window paints nothing but its background, always true since its painting is sealed.</summary>
    internal override bool IsPlainPainter => true;

    /// <summary>
    /// Paints nothing: a window shows only its background, so scroll views over it can scroll by moving pixels. For a
    /// custom background, put a control behind the content.
    /// </summary>
    /// <param name="context">The paint context.</param>
    protected sealed override void OnPaint(in PaintContext context)
    {
    }

    /// <summary>Fills the window with its effective background colour, as every control's default does.</summary>
    /// <param name="context">The paint context.</param>
    /// <remarks>Sealed, so every window paints only its background (section 14).</remarks>
    protected sealed override void OnPaintBackground(in PaintContext context)
    {
        var backdrop = EffectiveBackdrop;
        PaintClientMaterial(in context, backdrop);
        bool translucent = backdrop.OpacityPercent < 100;
        if (translucent || CaptionBackgroundGradient is not null || _captionBand?.UsesWindowCaptionFace == true)
        {
            PaintCaptionFace(in context, fill: translucent);
        }
    }

    internal virtual void ArrangeClientMaterial(Rectangle client, DamageRegion damage) { }

    internal virtual void PaintClientMaterial(in PaintContext context, WindowBackdrop backdrop)
    {
        if (!BackColor.IsEmpty) { context.Canvas.FillRectangle(LocalBounds, backdrop.WithOpacity(BackColor)); }
    }

    /// <summary>
    /// Gets the popups the window owns. Add a popup here before opening it. Closing retires its showing, and disposing
    /// the window disposes the owned popup (section 19).
    /// </summary>
    public PopupCollection Popups => field ??= new PopupCollection(this);

    /// <summary>Gets or sets whether a file dialog of this window is open; a window has one at a time.</summary>
    internal bool IsFileDialogOpen { get; set; }

    /// <summary>Gets whether a modal operation, such as a file dialog, blocks the window's input.</summary>
    internal bool IsModalBlocked => _modalDepth > 0;

    /// <summary>
    /// Blocks the window's input for a modal operation until <see cref="EndModal"/>; operations nest. Natively the
    /// window takes no input, input that still arrives at it or its popups is discarded on arrival, an ongoing drag over
    /// it is answered with no effect, a press in progress ends without activating and its grabbing popups close
    /// (section 5).
    /// </summary>
    /// <remarks>
    /// Ending the press runs capture callbacks; when any threw, the blocking is undone and their failures rethrown in order.
    /// </remarks>
    internal void BeginModal()
    {
        if (_modalDepth++ != 0)
        {
            return;
        }

        var failures = default(CleanupFailures);
        if (Host is { } showing) { failures.Add(showing.RetireHistoryInput()); }
        try
        {
            if (OperatingSystem.IsBrowser() || !HostOwnedWindows) { Host?.Surface?.SetModalBlocked(true); }
            RefreshKeyboardSurfaces();
            OwnSurface.Router.RefuseDrag();
            failures.Add(OwnSurface.Router.CancelPresses());
            failures.Add(Popups.CloseGrabbingCapturing(PopupCloseReason.OwnerDeactivated));
            failures.Add(Popups.EndGesturesCapturing());
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        if (failures.HasFailures)
        {
            try
            {
                EndModal();
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }

            failures.ThrowIfAny();
        }
    }

    /// <summary>Ends a modal operation <see cref="BeginModal"/> started; the last one restores the window's input.</summary>
    internal void EndModal()
    {
        if (_modalDepth == 0 || --_modalDepth != 0)
        {
            return;
        }

        var failures = default(CleanupFailures);
        try
        {
            Host?.Surface?.SetModalBlocked(false);
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        try
        {
            RefreshKeyboardSurfaces();
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        failures.ThrowIfAny();
    }

    /// <summary>Gets the control with keyboard focus, or <see langword="null"/> when none has it.</summary>
    public Control? FocusedControl
    {
        get { ObserveFocus(); return _root.FocusedControl; }
    }

    /// <summary>Gets the binding to the native window while the window is shown.</summary>
    internal WindowHost? Host
    {
        get => _root.Host;
        set => _root.Host = value;
    }

    /// <summary>Occurs when the surface's committed text selection changes.</summary>
    public event UIHandler<EventArgs> TextSelectionChanged
    {
        add => _selectionChanged.Add(value);
        remove => _selectionChanged.Remove(value);
    }

    /// <summary>Gets the current text range, or null when there is no selected range.</summary>
    public TextSelectionRange? TextSelection => _root.ReadTextSelection();

    /// <summary>Reads the current copyable text without touching the clipboard.</summary>
    /// <returns>An immutable string, empty when the range contains no copyable text.</returns>
    public string GetSelectedText() => _root.ReadSelectedText();

    private void NotifyTextSelectionChanged()
    {
        if (!IsDisposingOrDisposed)
        {
            _selectionChanged.Raise(EventArgs.Empty);
        }
    }

    internal void RefreshKeyboardSurfaces() => RefreshKeyboardSurfacesCapturing().ThrowIfAny();

    internal CleanupFailures RefreshKeyboardSurfacesCapturing()
    {
        var failures = default(CleanupFailures);
        var recipient = Host is { IsActive: true, IsRetiring: false } && !IsModalBlocked ? Popups.KeyboardSurface ?? _root : null;
        if (_root != recipient)
        {
            failures.Add(_root.UpdateKeyboardStateCapturing());
        }

        var popups = Popups;
        for (var index = popups.Count - 1; index >= 0; index--)
        {
            if (index < popups.Count && popups[index].OwnSurface is { } surface && surface != recipient)
            {
                failures.Add(surface.UpdateKeyboardStateCapturing());
            }
        }

        var current = Host is { IsActive: true, IsRetiring: false } && !IsModalBlocked ? popups.KeyboardSurface ?? _root : null;
        if (current is not null)
        {
            failures.Add(current.UpdateKeyboardStateCapturing());
        }

        if (ActiveDesignSurface?.PopupPolicyChanged is { } changed)
        {
            failures.Capture(changed, static notify => notify());
        }
        if (ActiveDesignSurface?.RevealKeyboardChanged is { } revealChanged)
        {
            failures.Capture(revealChanged, static notify => notify());
        }
        return failures;
    }

    /// <summary>Gets the window's own surface state: its routing, focus, damage and frame requests.</summary>
    internal SurfaceRoot OwnSurface => _root;

    /// <summary>Shows the window on screen.</summary>
    /// <returns>Success, also when already shown, or the <see cref="PlatformException"/> when the system refused to create it.</returns>
    /// <remarks>The main window is shown by <c>Application.Run</c>; show other windows while the application runs.</remarks>
    /// <exception cref="InvalidOperationException">No application is running.</exception>
    public Result<PlatformException> Show()
    {
        VerifyMutable();
        var application = Application.Current ?? throw new InvalidOperationException("Show windows while the application runs.");
        return application.ShowWindow(this);
    }

    /// <summary>
    /// Asks the window to close: raises <see cref="Closing"/> and, unless a handler cancels, closes the window.
    /// The system's close button takes the same path.
    /// </summary>
    /// <returns>Whether the window closed; <see langword="false"/> when cancelled or not shown.</returns>
    /// <remarks>A call while an earlier one is still deciding shares its outcome. Closing the main window ends the run.</remarks>
    public ValueTask<bool> CloseAsync()
    {
        VerifyOwnerThread();
        if (Host is not { } host)
        {
            return ValueTask.FromResult(false);
        }

        // A pending decision is joined only by calls for the showing it started for; a window closed and shown again
        // decides anew.
        if (_decision is { } current && current.Host == host)
        {
            if (current.Task is { } pending)
            {
                return new ValueTask<bool>(pending);
            }

            if (current.Deciding)
            {
                // Edge case: called from inside a Closing handler that has not suspended yet; it shares that decision.
                current.Joiners ??= new TaskCompletionSource<bool>();
                return new ValueTask<bool>(current.Joiners.Task);
            }
        }

        var decision = new ClosingDecision(host);
        _decision = decision;
        var closing = CloseCoreAsync(decision);

        // A decision that finished synchronously is never kept, so a later call decides again.
        if (!closing.IsCompleted && _decision == decision)
        {
            decision.Task = closing;
        }

        return new ValueTask<bool>(closing);
    }

    /// <summary>
    /// Gets the size a window without an explicit size and without measurable content opens at, in logical units: the one
    /// place this default is written.
    /// </summary>
    internal static SizeF DefaultSize => new(800, 600);

    /// <summary>
    /// Gets the size to open the native window at, per axis: the explicit Size where set, else the content's desired size
    /// measured within <paramref name="bounds"/>, the system's suggestion, else the default; content-sized axes stay within
    /// the suggestion and the size limits.
    /// </summary>
    /// <param name="bounds">The system's suggested bounds, or <see cref="SizeF.Empty"/> when it suggests none.</param>
    internal SizeF RequestedSize(SizeF bounds)
    {
        var size = Size;
        if (size.Width > 0 && size.Height > 0)
        {
            return size;
        }

        // Section 12: an explicit axis constrains the content measurement; a content-sized axis is measured within the
        // suggestion, so a large form never opens bigger than the screen. Content without an intrinsic size, such as one
        // panel docked to fill, gives the default.
        var room = new SizeF(
            size.Width > 0 ? size.Width : bounds.Width > 0 ? bounds.Width : float.PositiveInfinity,
            size.Height > 0 ? size.Height : bounds.Height > 0 ? bounds.Height : float.PositiveInfinity);
        var desired = Measure(room);
        var minimum = MinimumSize;
        var maximum = MaximumSize;
        return new SizeF(
            size.Width > 0 ? size.Width : ContentExtent(desired.Width, DefaultSize.Width, bounds.Width, minimum.Width, maximum.Width),
            size.Height > 0
                ? size.Height
                : ContentExtent(desired.Height, DefaultSize.Height, bounds.Height, minimum.Height, maximum.Height));
    }

    /// <summary>Forwards size changes made from code to the native window.</summary>
    /// <remarks>
    /// Each explicit axis is requested; an axis left to content keeps the size the system confirmed, which the user may have
    /// chosen by resizing, so setting only a width never resets the height.
    /// </remarks>
    private protected override void OnPlacementChanged()
    {
        if (Host is not { Surface: { } surface } host)
        {
            return;
        }

        surface.SetSizeLimits(host.ToSystem(MinimumSize), host.ToSystem(MaximumSize));
        var size = Size;
        if (size.Width <= 0 && size.Height <= 0)
        {
            return;
        }

        var current = host.IsConfigured ? host.Configuration.Size : RequestedSize(SizeF.Empty);
        surface.RequestSize(host.ToSystem(new SizeF(size.Width > 0 ? size.Width : current.Width,
            size.Height > 0 ? size.Height : current.Height)));
    }

    // One content-sized axis: the desired extent, or the default without one, within the suggestion and the size limits.
    private static float ContentExtent(float desired, float fallback, float bound, float minimum, float maximum)
    {
        // Layout can saturate an unbounded measurement to float.MaxValue while adding padding or chrome.
        var extent = desired is > 0 and < float.MaxValue ? desired : fallback;
        extent = bound > 0 ? MathF.Min(extent, bound) : extent;
        extent = maximum > 0 ? MathF.Min(extent, maximum) : extent;
        return MathF.Max(extent, minimum);
    }

    // Section 4: destroying the native window and its registration is framework cleanup, after the overridable hook, so a
    // derived window's throwing hook cannot leave it alive. Disposal never raises Closing.
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        // Section 19: the window's popups close and are disposed before the window.
        var failures = Popups.DisposeAll();
        if (Host is { } host)
        {
            failures.Add(host.Application.WindowClosedCapturing(this));
        }

        _closing = default;
        Shortcuts.Clear();
        failures.Add(ReleaseDesignInitialization());
        failures.Add(base.ReleaseFrameworkState());
        return failures;
    }

    private async Task<bool> CloseCoreAsync(ClosingDecision decision)
    {
        var closed = false;
        decision.Deciding = true;
        try
        {
            var args = new ClosingEventArgs();
            var raise = _closing.RaiseOwnedAsync(this, args, hook: null, continueOnSuspension: true);
            decision.Deciding = false;
            await raise;

            // Only the showing the decision started for closes: a window closed and shown again meanwhile stays open.
            if (!args.Cancel && Host == decision.Host)
            {
                decision.Host.Application.WindowClosed(this);
                closed = true;
            }

            return closed;
        }
        finally
        {
            decision.Deciding = false;

            // A decision finishing late never clears a newer one, and completes only the calls that joined it.
            if (_decision == decision)
            {
                _decision = null;
            }

            decision.Joiners?.SetResult(closed);
        }
    }

    // One Closing decision: the host it started for and the calls that joined it from inside its handlers.
    private sealed class ClosingDecision(WindowHost host)
    {
        public WindowHost Host { get; } = host;

        public bool Deciding { get; set; }

        public Task<bool>? Task { get; set; }

        public TaskCompletionSource<bool>? Joiners { get; set; }
    }

}
