using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform;

/// <summary>A native surface that shows a framework window image and delivers input: a window or a popup.</summary>
/// <remarks>
/// <para>
/// The backend chooses the size and scale and reports them through <see cref="ISurfaceEvents.Configured"/>; the
/// framework never assumes a requested size was applied. Input serials, configure acknowledgements and native
/// handles stay inside the backend.
/// </para>
/// <para>
/// Disposing destroys the native surface. Buffers the system still reads are released only after the system
/// releases them. No sink is called after disposal.
/// </para>
/// </remarks>
internal interface IPlatformSurface : IDisposable
{
    ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(
        IWebViewSite site, WebViewOptions options, CancellationToken cancellationToken) =>
        new(new Result<IWebViewSession, WebViewException>(
            new WebViewException(WebViewFailure.EngineUnavailable, "This showing has no supported web view engine.")));

    // Allows a provider to publish a prepared child placement when the managed pixels have not changed.
    bool TryPublishWebViewGeometry() => true;

    // Only the final presentation surface may opt into straight RGBA. Public bitmaps stay premultiplied BGRA.
    bool PresentsStraightRgba => false;

    bool SupportsLocalDesignerDrag => false;
    bool SupportsRenderedDesignerDrag => false;
    bool SupportsLocalTextMove => false;
    bool SupportsLocalTextRotation => false;
    /// <summary>Gets the number of native buffers this surface presents through, which sizes its tracker.</summary>
    int BufferCount { get; }

    /// <summary>Sets the pointer image shown over the surface, and outside it while the framework holds pointer capture.</summary>
    /// <param name="cursor">The pointer image the framework chose under its cursor priority rules.</param>
    /// <remarks>During a system drag session the system shows its own drag cursor instead.</remarks>
    void SetCursor(Cursor cursor);

    /// <summary>
    /// Asks the system to keep delivering pointer events to this surface while a button is held, even outside it.
    /// </summary>
    /// <param name="captured">Whether the framework holds capture.</param>
    /// <param name="continuingPress">The exact press being handed off to a queued native operation, or None.</param>
    /// <remarks>
    /// Where the system already delivers events to the pressed surface, as Wayland's implicit grab does, this is a
    /// no-op. When the system ends capture itself, the backend calls <see cref="ISurfaceEvents.PointerCaptureLost"/>.
    /// </remarks>
    void SetPointerCapture(bool captured, InputOrigin continuingPress = default);

    /// <summary>Tells the system that a held finger has lifted a drag source, where it offers a touch for that.</summary>
    void TouchLifted() { }

    /// <summary>Starts a drag of <paramref name="data"/> from this surface, which the system runs between turns.</summary>
    /// <param name="data">The dragged data.</param>
    /// <param name="allowedEffects">The effects the source allows.</param>
    /// <param name="origin">The pointer press, on this surface, that the drag continues.</param>
    /// <returns>The accepted session task or the platform's refusal before a session starts.</returns>
    /// <remarks>The deferred result carries any failure to issue the session, the selected effect, or None on cancellation.</remarks>
    Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin);

    /// <summary>Connects or disconnects the input method and gives it the focused control's text, caret and selection.</summary>
    /// <param name="state">The text-input state of the focused control.</param>
    /// <remarks>
    /// The framework sends a new state whenever focus, text, caret, selection or caret bounds change, at most once per
    /// frame. Systems that ask synchronously, such as the macOS text input client, are answered from the last state.
    /// </remarks>
    void SetTextInput(in TextInputState state);

    // The span is borrowed for this call. A backend which retains it owns an independent snapshot.
    void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding)
        => SetTextInput(state with { SurroundingText = new(surrounding) });

    /// <summary>Asks for one <see cref="ISurfaceEvents.FrameReady"/> when the display can take a new image.</summary>
    /// <remarks>
    /// Repeated requests before the event arrives produce one event. Before the surface has shown its first image the
    /// backend reports readiness at once, so a first frame never waits for a display callback that cannot come.
    /// </remarks>
    void RequestFrame();

    /// <summary>Copies the damaged parts of the window image into a free native buffer and shows it.</summary>
    /// <param name="presentation">The framework's tracker of this surface's image generation and per-buffer damage.</param>
    /// <param name="pixels">
    /// The window image: premultiplied BGRA8 in sRGB encoding, tightly packed, <see cref="PresentationTracker.PixelSize"/>
    /// in size and of generation <see cref="PresentationTracker.Generation"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the image was handed to the system; <see langword="false"/> when every buffer is still
    /// in use, in which case the backend calls <see cref="ISurfaceEvents.PresentationAvailable"/> once a buffer is free.
    /// </returns>
    /// <remarks>
    /// The backend takes a free buffer, recreating it first if its size or generation is stale, and copies exactly the
    /// rectangles <see cref="PresentationTracker.PendingDamage"/> returns for it. It tells the system that the rectangles
    /// of <see cref="PresentationTracker.ChangedSinceLastPresent"/> changed, such as Wayland buffer damage or DXGI dirty
    /// rectangles, calls <see cref="PresentationTracker.MarkPresented"/> and hands the buffer to the system. It never
    /// writes a buffer the system still reads and never allocates more buffers than <see cref="BufferCount"/>.
    /// </remarks>
    bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels);

    /// <summary>Reports the effect the framework accepts for a drag over this surface, after its enter or over handlers.</summary>
    /// <param name="session">The session the answer belongs to; answers for an ended session are ignored.</param>
    /// <param name="effect">The accepted effect, one of the allowed effects, or <see cref="DragEffects.None"/> to refuse a drop.</param>
    /// <remarks>
    /// Systems that need an answer before the framework's handlers can run, such as OLE and macOS dragging, are answered
    /// with the provisional effect last accepted. A synchronous native drop uses the negotiated effect only when
    /// its arrival is acknowledged before returning to the system. Drop handlers cannot change the negotiated effect.
    /// A source told Move deletes its data, so Move is
    /// reported only when it was accepted before the drop. That effect arrives as <see cref="DragInput.DroppedEffect"/>.
    /// </remarks>
    void AcceptDrag(DragSessionId session, DragEffects effect);

    // The private rotation uses the ordinary wire action. Providers that lack the association ignore the ticket.
    void AcceptDrag(DragSessionId session, DragEffects effect, LocalTextRotation? rotation) => AcceptDrag(session, effect);

    /// <summary>Reports that the framework finished handling a <see cref="DragInputKind.Drop"/>, ending the transfer.</summary>
    /// <param name="session">The dropped session; a call for an unknown session is ignored.</param>
    /// <param name="accept">True only if delivery began at a live drop target, acknowledging the negotiated effect.</param>
    /// <remarks>
    /// Settlement consumes the pending offer once. Disposing the surface cancels transfers still waiting to route.
    /// </remarks>
    void CompleteDrop(DragSessionId session, bool accept);
}

/// <summary>A native top-level window.</summary>
internal interface IPlatformWindow : IPlatformSurface
{
    bool SupportsTouchWindowInteraction => false;

    IWindowTouchInteraction? BeginTouchWindowInteraction(in TouchInput down, Edges edges) => null;

    /// <summary>Gets the optional support offered for this shown window.</summary>
    WindowCapabilities Capabilities => default;
    ClientCaption? ClientCaption => null;
    Result<PlatformException> ToggleAllDesktops() =>
        new(new PlatformException("The native desktop does not offer this window action."));

    /// <summary>Issues an activation request or returns an explicit refusal.</summary>
    ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin) =>
        new(new Result<PlatformException>(new PlatformException("This backend cannot request native window activation.")));

    /// <summary>Uses a platform-issued desktop activation token for this showing.</summary>
    Result<PlatformException> RequestDesktopActivation(string token) =>
        new(new PlatformException("This backend cannot use a desktop activation token."));

    /// <summary>Issues a relative placement or returns an explicit refusal.</summary>
    Result<PlatformException> PlaceBeside(IPlatformWindow reference, PlacementSide side, float gap) =>
        new(new PlatformException("This backend does not support programmatic window positioning."));

    bool TryPlacePairBeside(IPlatformWindow first, IPlatformWindow second,
        ReadOnlySpan<WindowPairPlacement> placements, float gap) => false;

    /// <summary>Shows the window. Its first <see cref="ISurfaceEvents.Configured"/> precedes its first frame.</summary>
    void Show();

    /// <summary>Hides the window without destroying it.</summary>
    void Hide();

    /// <summary>Sets the title shown by the system and in task switchers.</summary>
    /// <param name="title">The title text.</param>
    void SetTitle(string title);

    void SetCaptionRegions(in RectangleF reserved, in RectangleF blankContent, in RectangleF systemIcon) { }

    void SetCaptionDark(bool dark) { }

    WindowBackdropSupport BackdropSupport => default;

    WindowBackdrop ApplyBackdrop(WindowBackdrop requested) => WindowBackdrop.Opaque;

    /// <summary>Updates a window's artwork where the backend supports native icons.</summary>
    /// <param name="icon">The requested artwork, or null to clear it.</param>
    void SetIcon(Icon? icon) { }

    /// <summary>Sets the size limits in logical units; <see cref="SizeF.Empty"/> removes a limit.</summary>
    /// <param name="minimum">The smallest size the user can resize to.</param>
    /// <param name="maximum">The largest size the user can resize to.</param>
    void SetSizeLimits(in SizeF minimum, in SizeF maximum);

    /// <summary>Asks for a new size in logical units. The system may refuse or adjust it; the result arrives as configuration.</summary>
    /// <param name="size">The requested size.</param>
    void RequestSize(in SizeF size);

    /// <summary>Asks for a new state. The system may refuse it; the result arrives as configuration.</summary>
    /// <param name="state">The requested state.</param>
    void RequestState(WindowState state);

    void RequestStartupState(WindowState state) => RequestState(state);

    void SetDesktopSession(DesktopWindowSession? session) { }

    /// <summary>Starts a system window move driven by a pointer press, for a SoloUI title bar.</summary>
    /// <param name="origin">The press on this window that drives the move.</param>
    /// <returns>The accepted request's completion or the platform's immediate refusal.</returns>
    Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin);

    /// <summary>Starts a system window resize from <paramref name="edges"/>, driven by a pointer press.</summary>
    /// <param name="edges">One edge or two adjacent edges forming a corner.</param>
    /// <param name="origin">The press on this window that drives the resize.</param>
    /// <returns>The accepted request's completion or the platform's immediate refusal.</returns>
    Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin);

    /// <summary>Requests the system window menu at a surface-local logical point.</summary>
    /// <param name="position">The point in the window surface's logical coordinates.</param>
    /// <param name="origin">The exact routed pointer or key input that requested the menu.</param>
    /// <returns>
    /// Success when the request was issued, not confirmation that a menu became visible; a failure when native support or
    /// valid input authority is unavailable. Connection failures still follow the ordinary platform failure path.
    /// </returns>
    Result<PlatformException> ShowSystemMenu(PointF position, InputOrigin origin) =>
        new(new PlatformException("The native window menu is unavailable."));

    /// <summary>Tells the system whether a modal dialog of this window is open, so it applies native modality where it exists.</summary>
    /// <param name="blocked">Whether a modal dialog owned by this window is showing.</param>
    /// <remarks>
    /// On Windows this disables the window, so the system flashes the dialog when the owner is clicked. The framework
    /// itself stops routing input to a blocked window on every platform, whatever the system does, and clears the block on
    /// every path that ends the dialog: its result, cancellation, the dialog's disposal and the owner's disposal.
    /// <see cref="WindowOptions.Owner"/> alone only keeps a window above its owner and never blocks input.
    /// </remarks>
    void SetModalBlocked(bool blocked);

    /// <summary>Marks the window as a modal dialog of its owner, or ends the mark.</summary>
    /// <param name="modal">Whether the window is a modal dialog now.</param>
    /// <remarks>
    /// Called on a shown dialog for its modal lifetime, beside <see cref="SetModalBlocked"/> on its owner, and cleared on
    /// every path that ends the dialog. <see cref="WindowOptions.Owner"/> alone keeps an owned window parented without
    /// this hint. On Wayland it maps to the xdg dialog modal hint where the compositor offers it, and to nothing elsewhere.
    /// </remarks>
    void SetModal(bool modal);
}

/// <summary>A native popup surface placed relative to its owner, for menus, dropdowns and tooltips.</summary>
/// <remarks>
/// The framework disposes every popup before its owner. The system reports actual placement through
/// <see cref="ISurfaceEvents.Placed"/> and can dismiss an issued showing through <see cref="ISurfaceEvents.Dismissed"/>.
/// </remarks>
internal interface IPlatformPopup : IPlatformSurface
{
    /// <summary>Gets whether the provider clips the popup to rounded corners.</summary>
    bool HasRoundedCorners => false;

    /// <summary>Sets the popup corner radius in logical units on providers with native clipping.</summary>
    void SetCornerRadius(float radius) { }

    bool ConfirmsToolboxPlacement => false;
    /// <summary>Moves or resizes a shown popup to a new placement.</summary>
    /// <param name="placement">The new placement relative to the owner.</param>
    /// <returns>Success when requested, or a refusal which leaves the previous showing in place.</returns>
    Result<PlatformException> Reposition(in PopupPlacement placement);
}

/// <summary>The initial settings of a native window.</summary>
/// <param name="Title">The title.</param>
/// <param name="Size">
/// The requested size in logical units, never empty: the window's own size when set, otherwise its measured content size,
/// otherwise the framework default of 800 by 600, all computed by the core. When the system leaves the size to the
/// application, such as a Wayland configure of zero, the backend uses this size clamped to the size limits.
/// </param>
/// <param name="MinimumSize">The smallest size, or <see cref="SizeF.Empty"/> for none.</param>
/// <param name="MaximumSize">The largest size, or <see cref="SizeF.Empty"/> for none.</param>
/// <param name="Resizable">Whether the user can resize the window.</param>
/// <param name="Owner">The window a dialog belongs to, which the system keeps it above; <see langword="null"/> for a main window.</param>
/// <param name="Icon">Optional artwork for the native window.</param>
/// <param name="PreferClientDecorations">Prefer the framework title bar if the backend can suppress the native one.</param>
/// <param name="HostCaption">Extend the client into supported native caption chrome.</param>
/// <param name="NativeCaptionMinimumSize">Minimum logical size when the native caption is hosted.</param>
/// <param name="LaunchIdentity">The stable shell identity and installed launcher for the native window.</param>
/// <param name="TrackDesktopPlacement">Whether the application retains confirmed normal placement.</param>
/// <param name="StartupPlacement">Optional normal geometry from a previous showing.</param>
/// <param name="StartMaximized">Whether the window requests a maximized first showing.</param>
/// <param name="StartMinimized">Whether the window requests a minimized first showing.</param>
/// <param name="ShowWithoutActivation">Whether a supported backend should avoid activating the first showing.</param>
internal sealed record WindowOptions(
    string Title,
    SizeF Size,
    SizeF MinimumSize,
    SizeF MaximumSize,
    bool Resizable,
    IPlatformWindow? Owner,
    Icon? Icon = null,
    bool PreferClientDecorations = false,
    bool HostCaption = false,
    SizeF NativeCaptionMinimumSize = default,
    WindowLaunchIdentity? LaunchIdentity = null,
    bool TrackDesktopPlacement = false,
    DesktopWindowPlacement? StartupPlacement = null,
    bool StartMaximized = false,
    bool StartMinimized = false,
    bool ShowWithoutActivation = false)
{
    internal WindowBackdrop Backdrop { get; init; } = WindowBackdrop.Opaque;
    internal string? DesktopFileId { get; init; }
    internal bool PaintHostedCaptionButtons { get; init; }
    internal string? MacWindowCycleGroup { get; init; }
    internal DesktopWindowSession? DesktopSession { get; init; }
}

internal sealed record WindowLaunchIdentity(string AppId, string Launcher, int NameResource);

/// <summary>Where a popup appears relative to an anchor rectangle in its owner.</summary>
/// <param name="Anchor">The anchor rectangle in the owner's logical coordinates, such as the bounds of a dropdown button.</param>
/// <param name="Size">The popup size in logical units.</param>
/// <param name="Side">The side of the anchor the popup appears on.</param>
/// <param name="Alignment">How the popup lines up with the anchor along that side.</param>
/// <param name="Adjustments">How the system may move or resize the popup to keep it on screen.</param>
/// <param name="GrabsInput">
/// Whether the popup takes keyboard focus and closes on an outside click, as menus and dropdowns do; tooltips do not.
/// A grabbing popup requires live input authority at creation. A native dismissal after issue arrives through
/// <see cref="ISurfaceEvents.Dismissed"/>.
/// </param>
/// <param name="TracksOpeningPress">Whether an actual title press can continue onto this showing.</param>
/// <param name="AcceptsInput">Whether the showing accepts pointer input.</param>
/// <param name="Revision">The exact placement request to acknowledge, or zero for an ordinary placement.</param>
internal readonly record struct PopupPlacement(
    RectangleF Anchor,
    SizeF Size,
    PopupSide Side,
    PopupAlignment Alignment,
    PopupAdjustments Adjustments,
    bool GrabsInput,
    bool TracksOpeningPress = false,
    bool AcceptsInput = true,
    int Revision = 0)
{
    internal WindowBackdrop Backdrop { get; init; } = WindowBackdrop.Opaque;
}
