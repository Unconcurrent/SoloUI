using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>
/// Binds a shown <see cref="Window"/> to its native surface: the surface's events sink, the window's ordered input queue,
/// its configuration and the display and buffer readiness the frame loop checks.
/// </summary>
/// <remarks>
/// Sink calls only record, as the platform contract requires; the application processes the queue in its next turn.
/// </remarks>
internal sealed partial class WindowHost : ISurfaceEvents
{
    internal GPUDisplay? Graphics { get; set; }

    // While the compositor owns the previous frame, one dirty overlay can be prepared in
    // the CPU bitmap. Any later changes join that damage when the display is ready.
    internal long GraphicsDeadline => Graphics is { } gpu && IsConfigured &&
        Configuration.State != WindowState.Minimized && Configuration.PixelSize is { Width: > 0, Height: > 0 } &&
        (IsDisplayReady || Frame.HasPresentedImage && !Frame.IsPresentationPending && Root.NeedsFrame)
        ? gpu.NextFrame : long.MaxValue;

    private SurfaceConfiguration _pendingConfiguration;
    private bool _backdropChanged;
    private bool _hasPendingConfiguration;
    private readonly Application _application;
    private bool _suggestionApplied;
    internal DesktopWindowPlacement? NormalDesktopPlacement { get; private set; }
    private Queue<(DragSessionId Session, DragInputKind Kind)>? _dragRefusals;
    private DragSessionId _designerRefusedDrag;
    private (DragSessionId Session, bool Delivered) _pendingDrop;
    private (WindowHost Source, InputOrigin Press, PointerButton Button, bool HasHeldButtons)? _continuingPointerRelease;
    private WindowHost? _popupParent;
    private InputOrigin _openingPointerPress;
    private CancellationTokenSource? _showingLifetime;
    private CancellationTokenSource? _historyInputLifetime;

    public WindowHost(Application application, Window window)
        : this(application, window.OwnSurface, window)
    {
    }

    public WindowHost(Application application, SurfaceRoot root, Window? window)
    {
        _application = application;
        Window = window;
        Root = root;
        Frame = new WindowFrame(this);
    }

    /// <summary>Gets the window's frame state: its image, canvas and presentation tracker.</summary>
    public WindowFrame Frame { get; }

    internal OffscreenContent? Offscreen { get; init; }

    /// <summary>Gets whether a routed input event of this surface is suspended, so later events wait behind it.</summary>
    public bool IsRouteSuspended => SuspendedRoute != 0;

    /// <summary>Gets or sets the identity of the suspended route that holds this surface's input, or 0 when none does.</summary>
    public int SuspendedRoute
    {
        get;
        set
        {
            bool changed = (field == 0) != (value == 0);
            field = value;
            if (changed && _application.IsInspectionActive) { _application.NotifyDescriptionChanged(Root.Root); }
        }
    }

    /// <summary>
    /// Lets later input through once <paramref name="route"/> no longer holds it, because it completed or handed its
    /// surface over, as starting a drag does; a newer suspended route keeps holding.
    /// </summary>
    public void ReleaseRoute(int route)
    {
        if (SuspendedRoute == route)
        {
            SuspendedRoute = 0;
            _application.Wake();
        }
    }

    /// <summary>Gets or sets whether the framework asked the surface for frame readiness and still waits for it.</summary>
    public bool IsFrameRequested { get; set; }

    /// <summary>Gets the application the window runs in.</summary>
    public Application Application => _application;

    /// <summary>Gets the hosted window, or null for a popup's host.</summary>
    public Window? Window { get; }
    internal WindowHost? OwnerHost { get; init; }
    internal HostedWindow? Hosted { get; set; }
    internal DesktopWindows? Desktop { get; set; }

    /// <summary>Gets the surface state the host presents and routes input for.</summary>
    public SurfaceRoot Root { get; }

    /// <summary>Gets or sets the native window, for what only windows do: title, size, state and modal blocking.</summary>
    public IPlatformWindow? Surface
    {
        get => field;
        set
        {
            field = value;
            Native = value;
        }
    }

    /// <summary>Gets or sets the native surface, a window or a popup, for presentation, cursor, capture and drags.</summary>
    public IPlatformSurface? Native { get; set; }

    /// <summary>Gets the window's events in arrival order.</summary>
    public WindowInputQueue Input { get; } = new();

    /// <summary>Gets the configuration last processed, or the default before the first one.</summary>
    public SurfaceConfiguration Configuration { get; private set; }

    /// <summary>Gets whether a configuration has been processed, so the window has a size to lay out and paint.</summary>
    public bool IsConfigured { get; private set; }

    /// <summary>Gets whether the window is active.</summary>
    public bool IsActive { get; private set; }

    internal bool IsRetiring { get; private set; }

    internal bool CanAcceptKeyHandoff => !IsRetiring && Root.Host == this && Native is not null &&
        Root.Owner.Host is { IsRetiring: false } && Popup?.IsClosingInChain() != true;

    internal CancellationToken ShowingLifetime => IsRetiring ? new(canceled: true) : (_showingLifetime ??= new()).Token;

    internal int HistoryInputEpoch { get; private set; }

    internal CancellationToken HistoryInputLifetime => (_historyInputLifetime ??= new()).Token;

    internal CleanupFailures RetireHistoryInput()
    {
        HistoryInputEpoch++;
        return EndLifetime(ref _historyInputLifetime);
    }

    internal CleanupFailures BeginRetirement()
    {
        IsRetiring = true;
        var failures = RetireHistoryInput();
        failures.Add(EndLifetime(ref _showingLifetime));
        return failures;
    }

    private static CleanupFailures EndLifetime(ref CancellationTokenSource? source)
    {
        var failures = default(CleanupFailures);
        if (source is { } lifetime)
        {
            source = null;
            failures.Capture(lifetime, static lifetime => lifetime.Cancel());
            lifetime.Dispose();
        }
        return failures;
    }

    /// <summary>Gets or sets whether the display can take a new image.</summary>
    public bool IsDisplayReady { get; set; } = true;

    /// <summary>Gets or sets whether a buffer became free after a presentation found none.</summary>
    public bool IsPresentationAvailable { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Section 7: a configuration is not ordered with input. It is kept, the latest replacing an earlier one since each is
    /// complete, and applied at the start of the next pass even while a route is suspended, so a window whose handler awaits
    /// a dialog keeps laying out and painting at its new size and scale.
    /// </remarks>
    public void Configured(in SurfaceConfiguration configuration)
    {
        if (Popup?.AcceptsPlacementRevision(configuration.PlacementRevision) == false) { return; }
        _systemConfiguration = configuration;
        _pendingConfiguration = ToContent(configuration);
        _hasPendingConfiguration = true;
    }

    /// <summary>Takes the configuration received since the last pass, if any.</summary>
    /// <param name="configuration">The latest configuration.</param>
    /// <returns>True when one arrived.</returns>
    public bool TakePendingConfiguration(out SurfaceConfiguration configuration)
    {
        configuration = _pendingConfiguration;
        var pending = _hasPendingConfiguration;
        _hasPendingConfiguration = false;
        return pending;
    }

    public void BackdropChanged() => _backdropChanged = true;

    internal void ApplyPendingBackdrop()
    {
        if (!_backdropChanged) { return; }
        _backdropChanged = false;
        Window?.RefreshBackdrop();
    }

    // Section 5: while a modal operation blocks the window, what the user tries on it or on its remaining popups is
    // discarded on arrival, even when one of its routes is suspended, so nothing replays afterwards. Leaves and capture
    // loss only end state, and configuration and activation keep applying.
    private bool DiscardsInput => (Window ?? Popup?.OwnerWindow) is { IsModalBlocked: true };

    internal bool CanDispatchModalActivation => DiscardsInput && Input.HasActivation;

    internal bool HasProcessableInput => IsRouteSuspended ? CanDispatchModalActivation : Input.Count > 0;

    /// <inheritdoc/>
    public void CloseRequested()
    {
        if (!DiscardsInput)
        {
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.CloseRequested });
        }
    }

    /// <inheritdoc/>
    public void ActivationChanged(bool active)
    {
        if (Desktop?.Active is { } child) { child.ActivationChanged(active); return; }
        RecordActivation(active, recipient: null);
    }

    public void ActivationTransferred(IPlatformSurface recipient) => RecordActivation(active: false, recipient);

    private void RecordActivation(bool active, IPlatformSurface? recipient)
    {
        if (!active) { Root.Router.InterruptWheelContinuation(); }
        Input.EnqueueActivation(new WindowInput
        {
            Kind = WindowInputKind.ActivationChanged,
            Active = active,
            ActivationRecipient = recipient,
        });
    }

    internal DesignSurface? ToolboxDesign { get; set; }

    /// <inheritdoc/>
    public void FrameReady()
    {
        IsDisplayReady = true;
        IsFrameRequested = false;
    }

    /// <inheritdoc/>
    public void PresentationAvailable() => IsPresentationAvailable = true;

    /// <summary>Gets or sets whether the native surface lost what it showed and needs the current image presented again.</summary>
    public bool IsContentLost { get; set; }

    /// <inheritdoc/>
    /// <remarks>Only records, as sink calls must; the next frame presents the image again in full.</remarks>
    public void NativeContentLost()
    {
        IsContentLost = true;
        Root.RequestFrame();
    }

    /// <inheritdoc/>
    public void Pointer(in PointerInput system)
    {
        var input = Zoom == 1 ? system : system with { Position = ToContent(system.Position) };
        if (Desktop?.Pointer(input) == true) { return; }
        if (!DiscardsInput && Hosted?.Pointer(input) == true) { return; }
        if (input.Kind is PointerInputKind.Down or PointerInputKind.Leave) { Root.Router.InterruptWheelContinuation(); }
        if (input.Kind == PointerInputKind.Up && input.ContinuingPress != InputOrigin.None)
        {
            RecordContinuingPointerRelease(in input);
        }
        if (!DiscardsInput || input.Kind == PointerInputKind.Leave)
        {
            Input.EnqueuePointer(input);
        }
    }

    /// <inheritdoc/>
    public void Touch(in TouchInput system)
    {
        var input = Zoom == 1 ? system : system with { Position = ToContent(system.Position) };
        if (Desktop?.Touch(input) == true) { return; }
        if (input.Kind is TouchInputKind.Down or TouchInputKind.MagnifyStart) { Root.Router.InterruptWheelContinuation(); }
        if (!DiscardsInput || input.Kind is TouchInputKind.Cancel or TouchInputKind.MagnifyCancel)
        {
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.Touch, Touch = input });
        }
    }

    /// <inheritdoc/>
    public void PointerCaptureLost()
    {
        Desktop?.LostCapture();
        Hosted?.Stop();
        Input.Enqueue(new WindowInput { Kind = WindowInputKind.PointerCaptureLost });
    }

    public void PointerPressRetired(in InputOrigin press, PointerButton button, bool hasHeldButtons) =>
        Input.Enqueue(new WindowInput { Kind = WindowInputKind.PointerPressRetired, RetiredPress = (press, button, hasHeldButtons) });

    internal void BindPopupOpening(WindowHost parent, InputOrigin origin, bool tracksOpeningPress)
    {
        _popupParent = parent;
        _openingPointerPress = tracksOpeningPress ? origin : InputOrigin.None;
    }

    private void RecordContinuingPointerRelease(in PointerInput input)
    {
        // A release delivered onto a descendant can belong to the press that opened an ancestor.
        for (var showing = this; showing._popupParent is { } source; showing = source)
        {
            if (showing._openingPointerPress != input.ContinuingPress) { continue; }
            showing._openingPointerPress = InputOrigin.None;
            bool hasHeldButtons = input.ContinuingPressHasHeldButtons ?? input.Buttons != PointerButtons.None;
            _continuingPointerRelease = (source, input.ContinuingPress, input.Button, hasHeldButtons);
            return;
        }
    }

    // End holder tracking before delivery. The opening gesture stays available to the receiving menu until it handles the up.
    internal CleanupFailures SettleContinuingPointerRelease(InputOrigin expected = default, bool finish = true)
    {
        if (_continuingPointerRelease is not { } release || expected != InputOrigin.None && expected != release.Press)
        {
            return default;
        }

        if (finish) { _continuingPointerRelease = null; }
        return release.Source.Root.Host == release.Source
            ? release.Source.Root.Router.SettleTransferredPress(release.Press, release.Button, release.HasHeldButtons, finish)
            : default;
    }

    /// <inheritdoc/>
    public void Wheel(in WheelInput system)
    {
        var input = Zoom == 1 ? system : system with { Position = ToContent(system.Position) };
        if (Desktop?.Wheel(input) == true) { return; }
        if (input.DeltaX != 0 || input.DeltaY != 0 || input.Finger.Motion != WheelAxes.None)
        {
            Root.Router.InterruptWheelContinuation();
        }
        if (!DiscardsInput)
        {
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.Wheel, Wheel = input });
        }
    }

    /// <inheritdoc/>
    public void Drag(in DragInput system)
    {
        var input = Zoom == 1 ? system : system with { Position = ToContent(system.Position) };
        if (input.Data.Toolbox is { } toolbox)
        {
            var routed = Window?.ActiveDesignSurface is { View.IsZoomed: true } view
                ? input with { Position = view.ToContent(input.Position) } : input;
            ReceiveToolboxInput(toolbox, routed);
            return;
        }

        if (input.Kind == DragInputKind.Leave)
        {
            EndDesignerDragRefusal(input.Session);
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.Drag, Drag = input });
            return;
        }

        var designing = Root.Owner.ActiveDesignSurface is not null;
        if (designing || (input.Kind == DragInputKind.Drop && input.Session == _designerRefusedDrag))
        {
            if (RefuseDesignerDragRequest(input) is { } leave)
            {
                Input.Enqueue(new WindowInput { Kind = WindowInputKind.Drag, Drag = leave });
            }
        }
        else if (!DiscardsInput)
        {
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.Drag, Drag = input });
        }
        else if (input.Kind == DragInputKind.Drop)
        {
            QueueDragRefusal(input);
        }
    }

    private void ReceiveToolboxInput(ToolboxDrag toolbox, in DragInput input)
    {
        bool canReceive = CanReceiveToolboxDrag(toolbox);
        if (input.Kind == DragInputKind.Drop)
        {
            if (canReceive) { Input.Enqueue(new WindowInput { Kind = WindowInputKind.ToolboxDrag, Drag = input }); }
            else { input.Arrival?.Refuse(); }
        }
        else
        {
            QueueToolboxObservation(toolbox, input);
            Native?.AcceptDrag(input.Session, canReceive && input.Kind != DragInputKind.Leave ? DragEffects.Copy : DragEffects.None);
        }
    }

    internal bool CanReceiveToolboxDrag(ToolboxDrag toolbox) => !DiscardsInput && toolbox.AimedAt(this);

    internal void QueueToolboxObservation(ToolboxDrag toolbox, in DragInput input)
    {
        if (toolbox.ObservesPosition && (input.Kind == DragInputKind.Leave || CanReceiveToolboxDrag(toolbox)))
        {
            Input.Enqueue(new WindowInput { Kind = WindowInputKind.ToolboxDrag, Drag = input });
        }
    }

    internal void EnterDesignerDragMode(DragSessionId active)
    {
        if (active.Token != 0)
        {
            _designerRefusedDrag = active;
        }

        Input.RefuseDragRequests(RefuseDesignerDragRequest);
        if (HasDragRefusals)
        {
            _application.Wake();
        }

        if (active.Token != 0)
        {
            Native?.AcceptDrag(active, DragEffects.None);
        }
    }

    internal void EndDesignerDragRefusal(DragSessionId session)
    {
        if (_designerRefusedDrag == session)
        {
            _designerRefusedDrag = default;
        }
    }

    internal bool HasDragRefusals => _dragRefusals is { Count: > 0 };

    internal bool DropWasDelivered => _pendingDrop.Delivered;

    internal void BeginDrop(DragSessionId session) => _pendingDrop = (session, false);

    internal void MarkDropDelivered() => _pendingDrop.Delivered = true;

    // Both route completion and native retirement take the same outcome. A negotiated effect alone is not delivery.
    internal void SettleDrop()
    {
        var (session, delivered) = _pendingDrop;
        _pendingDrop = default;
        if (session.Token != 0)
        {
            Native?.CompleteDrop(session, accept: delivered);
        }
    }

    // The sink only records arrivals. Answer the platform independently of any suspended route.
    internal void ProcessDragRefusals()
    {
        while (_dragRefusals is { } refusals && refusals.TryDequeue(out var refusal))
        {
            if (refusal.Kind == DragInputKind.Drop)
            {
                Native?.CompleteDrop(refusal.Session, accept: false);
            }
            else
            {
                Native?.AcceptDrag(refusal.Session, DragEffects.None);
            }
        }
    }

    private DragInput? RefuseDesignerDragRequest(DragInput input)
    {
        QueueDragRefusal(input);
        if (input.Kind == DragInputKind.Drop)
        {
            EndDesignerDragRefusal(input.Session);
            // A control that saw Enter may clear its visual state, but cannot receive the data as a drop.
            return input.AsRefusedLeave();
        }

        _designerRefusedDrag = input.Session;
        return null;
    }

    private void QueueDragRefusal(in DragInput input) =>
        (_dragRefusals ??= new()).Enqueue((input.Session, input.Kind));

    /// <inheritdoc/>
    /// <remarks>A window is never placed by the system relative to an owner; only popups receive this.</remarks>
    public void Placed(RectangleF bounds) =>
        PlacedForRequest(bounds, revision: 0);

    internal DesktopChild? PopupDesktopOwner { get; set; }

    internal PopupPlacement NativePlacement(PopupPlacement placement)
    {
        var anchor = placement.Anchor;
        if (PopupDesktopOwner is { } child) { anchor.Offset(child.Item.Bounds.Location); }
        return placement with { Anchor = ToSystem(anchor), Size = ToSystem(placement.Size) };
    }

    public void PlacedForRequest(RectangleF system, int revision)
    {
        var bounds = ToContent(system);
        if (PopupDesktopOwner is { } child) { bounds.Location = child.Local(bounds.Location); }
        Input.Enqueue(new WindowInput { Kind = WindowInputKind.Placed, Placed = bounds, PlacementRevision = revision });
    }

    /// <inheritdoc/>
    /// <remarks>Only popups are dismissed by the system; a window closes through <see cref="CloseRequested"/>.</remarks>
    public void Dismissed(PlatformException? refusal = null) =>
        Input.Enqueue(new WindowInput { Kind = WindowInputKind.Dismissed, PopupRefusal = refusal });

    /// <summary>Gets or sets the scale to lay out with before the system configures the surface; 1 by default.</summary>
    /// <remarks>A popup takes its parent surface's scale, so it can measure its content before it is shown.</remarks>
    public float ProvisionalScale { get; init; } = 1f;

    /// <summary>Gets or sets the popup this host shows, or null for a window's host.</summary>
    public Popup? Popup { get; set; }
    internal PopupOpener PopupOpener { get; set; }
    internal PopupGesture PopupOpeningGesture { get; init; }

    /// <summary>Applies a configuration taken from the queue in its turn.</summary>
    public void ApplyConfiguration(in SurfaceConfiguration configuration)
    {
        if (Popup?.AcceptsPlacementRevision(configuration.PlacementRevision) == false) { return; }
        FitContentToSuggestion(configuration);
        bool firstConfiguration = !IsConfigured;
        var resized = firstConfiguration || configuration.Size != Configuration.Size || configuration.PixelSize != Configuration.PixelSize
            || configuration.Scale != Configuration.Scale;
        Configuration = configuration;
        IsConfigured = true;
        if (resized) { Frame.InvalidateGeometry(); }
        Window?.ApplyChrome(configuration);
        Desktop?.Resize();
        Window?.RecordWindowState(configuration.State, firstConfiguration);
        if (Window is { TrackDesktopPlacement: true } && configuration.State == WindowState.Normal &&
            configuration.Size.Width > 0 && configuration.Size.Height > 0)
        {
            NormalDesktopPlacement = new(ToSystem(configuration.Size), configuration.DesktopPosition);
        }
        if (resized)
        {
            // Section 7: a resize invalidates layout, and a scale change style and measure for the whole tree.
            Root.Root.Invalidate(Affects.Inherited | Affects.Measure | Affects.Paint);
        }
    }

    // Section 12: the window opens before the system says how much room there is, so the first configuration carrying a
    // suggestion sizes content-sized axes within it. Only once: afterwards the size belongs to the user, and a state the
    // system confirmed, such as maximized, is never overridden.
    private void FitContentToSuggestion(in SurfaceConfiguration configuration)
    {
        _suggestionApplied |= configuration.StartupSessionRestored;
        var bounds = configuration.SuggestedBounds;
        if (_suggestionApplied || !(IsFiniteExtent(bounds.Width) || IsFiniteExtent(bounds.Height)))
        {
            return;
        }

        _suggestionApplied = true;
        if (Window is not { } window)
        {
            return;
        }

        var size = window.Size;
        if ((size.Width > 0 && size.Height > 0 && (window.StartupPlacement is null || configuration.DesktopPosition is not null))
            || configuration.State != WindowState.Normal || Surface is not { } surface)
        {
            return;
        }

        var finiteBounds = new SizeF(IsFiniteExtent(bounds.Width) ? bounds.Width : 0, IsFiniteExtent(bounds.Height) ? bounds.Height : 0);
        var wanted = window.StartupPlacement is { } stored
            ? new SizeF(Cap(stored.Size.Width / Zoom, finiteBounds.Width), Cap(stored.Size.Height / Zoom, finiteBounds.Height))
            : window.RequestedSize(finiteBounds);
        if (wanted != configuration.Size)
        {
            surface.RequestSize(ToSystem(wanted));
        }
    }

    private static float Cap(float extent, float limit) => limit > 0 ? Math.Min(extent, limit) : extent;

    private static bool IsFiniteExtent(float extent) => extent is > 0 and < float.MaxValue;

    /// <summary>Records activation taken from the queue in its turn; deactivation ends every press without activating.</summary>
    public void ApplyActivation(bool active, IPlatformSurface? recipient)
    {
        bool changed = IsActive != active;
        IsActive = active;
        var failures = !active && Window is not null ? RetireHistoryInput() : default;
        failures.Add(Root.Owner.RefreshKeyboardSurfacesCapturing());
        if (!active && !IsActive && Root.Host == this)
        {
            // Section 19: the window deactivating closes every popup that grabs input, after the presses ended, and hides its
            // tooltip.
            failures.Capture(Root.Router, static router => router.RetirePointerModifiers());
            failures.Add(Root.Router.CancelPresses());
            if (Root.Host == this && !IsActive && Window is { } window)
            {
                failures.Add(window.HideToolTipCapturing());
                var keep = window.ActiveDesignSurface?.ReadToolboxTransfer(recipient);
                failures.Add(window.Popups.CloseGrabbingCapturing(PopupCloseReason.OwnerDeactivated, keep));
                failures.Add(window.Popups.CloseOutsideAnchorCapturing(PopupCloseReason.OwnerDeactivated, hit: null));
            }

            if (ToolboxDesign is { } toolbox)
            {
                failures.Capture((toolbox, recipient), static state => state.toolbox.ToolboxDeactivated(state.recipient));
            }
        }
        else if (IsActive && Root.Host == this && Root.PendingFocus is { } pending)
        {
            Root.PendingFocus = null;
            if (pending.Surface == Root && pending.CanHoldFocus)
            {
                failures.Add(Root.ChangeFocusCapturing(pending));
            }
        }

        if (changed && IsActive == active && Root.Host == this && Window is { } changedWindow)
        {
            if (active && Root.FocusedControl is Controls.WebView view)
            {
                failures.Capture(view, static web => web.RestoreNativeFocus());
            }
            failures.Capture(changedWindow, static window => window.ReportActivationChanged());
        }
        failures.ThrowIfAny();
    }

    /// <summary>Starts the close path for a system close request, as its own observed turn.</summary>
    public void RequestCloseFromSystem() => _application.Boundary.Observe(CloseFromSystemAsync());

    private async ValueTask CloseFromSystemAsync()
    {
        if (Window is { } window)
        {
            _ = await window.CloseAsync();
        }
    }
}
