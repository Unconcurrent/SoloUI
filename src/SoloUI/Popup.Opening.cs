using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

public partial class Popup
{
    /// <summary>Opens the popup below <paramref name="anchor"/>, lined up with its start, as a dropdown.</summary>
    /// <param name="anchor">The control to place it by, in the popup's window or in a popup of that window.</param>
    /// <returns>Success, or the failure when the system could not create the popup.</returns>
    /// <exception cref="InvalidOperationException">
    /// The popup is not in the anchor's window's popups, the anchor is not shown, or the application is not running.
    /// </exception>
    public Result<PlatformException> Open(Control anchor) => Open(anchor, PopupSide.Below, PopupAlignment.Start);

    /// <summary>Opens the popup next to <paramref name="anchor"/>, as a dropdown or a submenu.</summary>
    /// <param name="anchor">The control to place it by, in the popup's window or in a popup of that window.</param>
    /// <param name="side">The side of the anchor it appears on.</param>
    /// <param name="alignment">How it lines up with the anchor along that side.</param>
    /// <returns>Success, or the failure when the system could not create the popup.</returns>
    /// <exception cref="InvalidOperationException">
    /// The popup is not in the anchor's window's popups, the anchor is not shown, or the application is not running.
    /// </exception>
    public Result<PlatformException> Open(Control anchor, PopupSide side, PopupAlignment alignment)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return Open(anchor, anchor.LocalBounds, side, alignment);
    }

    /// <summary>Opens below the anchor using a captured invocation.</summary>
    /// <param name="anchor">The shown control used for placement.</param>
    /// <param name="invocation">The initiating input, captured before any await.</param>
    /// <returns>Whether the showing was issued, or an explicit refusal.</returns>
    public Result<PlatformException> Open(InvocationContext invocation, Control anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return OpenCore(anchor, anchor.LocalBounds, PopupSide.Below, PopupAlignment.Start, invocation);
    }

    /// <summary>
    /// Opens the popup below <paramref name="anchor"/>, a rectangle in <paramref name="parent"/>'s coordinates, lined up
    /// with its start, as a context menu at the pointer.
    /// </summary>
    /// <param name="parent">The control the rectangle belongs to, in the popup's window or in a popup of that window.</param>
    /// <param name="anchor">The rectangle to place the popup by.</param>
    /// <returns>Success, or the failure when the system could not create the popup.</returns>
    /// <exception cref="InvalidOperationException">
    /// The popup is not in the parent's window's popups, the parent is not shown, or the application is not running.
    /// </exception>
    public Result<PlatformException> Open(Control parent, RectangleF anchor) =>
        Open(parent, anchor, PopupSide.Below, PopupAlignment.Start);

    /// <summary>Opens the popup next to <paramref name="anchor"/>, a rectangle in <paramref name="parent"/>'s coordinates.</summary>
    /// <param name="parent">The control the rectangle belongs to, in the popup's window or in a popup of that window.</param>
    /// <param name="anchor">The rectangle to place the popup by, such as the pointer position for a context menu.</param>
    /// <param name="side">The side of the rectangle it appears on.</param>
    /// <param name="alignment">How it lines up with the rectangle along that side.</param>
    /// <returns>Success, or the failure when the system could not create the popup.</returns>
    /// <exception cref="InvalidOperationException">
    /// The popup is not in the parent's window's popups, the parent is not shown, or the application is not running.
    /// </exception>
    public Result<PlatformException> Open(Control parent, RectangleF anchor, PopupSide side, PopupAlignment alignment) =>
        OpenCore(parent, anchor, side, alignment, invocation: null);

    /// <summary>Opens a popup from the input that activated its actual presenter.</summary>
    /// <param name="parent">The control whose local coordinates describe the anchor.</param>
    /// <param name="anchor">The anchor in the parent's local coordinates.</param>
    /// <param name="side">The preferred side of the anchor.</param>
    /// <param name="alignment">The preferred alignment on that side.</param>
    /// <param name="invocation">The original input cause, required for an input grab.</param>
    /// <returns>The result of issuing the opening, including refusal when the original cause has expired.</returns>
    public Result<PlatformException> Open(
        Control parent, RectangleF anchor, PopupSide side, PopupAlignment alignment, InvocationContext invocation) =>
        OpenCore(parent, anchor, side, alignment, invocation);

    /// <summary>Opens below the anchor on activation, or closes the showing from that same opener.</summary>
    /// <param name="invocation">The routed activation of the opener.</param>
    /// <param name="anchor">The shown control that both triggers and anchors the popup.</param>
    /// <returns>Success when issued or closed, or an explicit refusal.</returns>
    public Result<PlatformException> Toggle(InvocationContext invocation, Control anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        VerifyMutable();
        var opener = new PopupOpener(anchor, this);
        if (!opener.AcceptsActivation(invocation)) { return PopupOpener.RefuseActivation(); }
        return opener.TryToggle(invocation) ? default :
            OpenFrom(opener, anchor, anchor.LocalBounds, PopupSide.Below, PopupAlignment.Start, invocation);
    }

    internal Result<PlatformException> OpenFrom(PopupOpener opener, Control anchor, InvocationContext invocation) =>
        OpenFrom(opener, anchor, anchor.LocalBounds, PopupSide.Below, PopupAlignment.Start, invocation);

    internal Result<PlatformException> OpenFrom(PopupOpener opener, Control parent, RectangleF anchor,
        PopupSide side, PopupAlignment alignment, InvocationContext? invocation) =>
        OpenCore(parent, anchor, side, alignment, invocation, opener);

    private Result<PlatformException> OpenCore(
        Control parent, RectangleF anchor, PopupSide side, PopupAlignment alignment, InvocationContext? invocation,
        PopupOpener opener = default)
    {
        ArgumentNullException.ThrowIfNull(parent);
        VerifyMutable();
        ValidatePlacement(anchor, side, alignment);

        if (_closing)
        {
            return new Result<PlatformException>(new PlatformException("The current popup showing is closing."));
        }

        var (root, parentSurface, parentHost, parentNative, application) = FindOpeningParent(parent);

        var grabsInput = _grabsInput;
        var router = parentSurface.Router;
        var route = router.StartedRoute;
        var routed = grabsInput ? OpeningOrigin(parentSurface, invocation) : InputOrigin.None;
        if (grabsInput && (routed == InputOrigin.None || !router.IsCurrent(route)))
        {
            return new Result<PlatformException>(new PlatformException("The input that requested this popup is no longer available."));
        }

        if (grabsInput && parentSurface.Owner.Popups.IsChangingGrab)
        {
            return new Result<PlatformException>(new PlatformException("The current popup grab is being released."));
        }

        // A popup whose chain is closing cannot gain children: they would outlive their native parent.
        if (parentSurface.Root is Popup { RejectsNewChildren: true })
        {
            throw new InvalidOperationException("A popup cannot open from a popup that is closing.");
        }

        var precedingKeyboard = grabsInput && parentHost.IsRouteSuspended ? parentHost.CurrentReceiverContext : null;
        // Edge case: opening an open popup moves it, which is closing and opening it again; a Closed handler that opened
        // it again meanwhile made the latest opening, which stands.
        if (IsOpen)
        {
            CloseFor(PopupCloseReason.Code);
            if (IsOpen || _root != root)
            {
                return new Result<PlatformException>(new PlatformException("Another showing replaced the requested popup opening."));
            }
        }

        // The host exists before the content is measured, at the parent surface's scale, so text measures through the
        // shared renderer; the native popup comes after.
        var host = CreateOpeningHost(application, root, parentSurface.Scale, opener, invocation);
        root.Host = host;
        SizeF size;
        var measured = false;
        try
        {
            size = Measure(new SizeF(float.PositiveInfinity, float.PositiveInfinity));
            measured = true;
        }
        finally
        {
            if (!measured)
            {
                AbandonOpening(root, host);
            }
        }

        // Measuring runs application code, which may have closed, removed, reopened or disposed the popup, or hidden its
        // anchor; only an opening that is still the popup's own goes on, and an abandoned one leaves nothing behind.
        if (!IsStillOpening(root, host, parent, parentSurface, parentHost, parentNative))
        {
            AbandonOpening(root, host);
            return new Result<PlatformException>(new PlatformException("The popup no longer has a live owner."));
        }

        if (grabsInput)
        {
            var closed = parentSurface.Owner.Popups.CloseGrabsExceptAncestors(parentSurface);
            if (closed.HasFailures || !IsStillOpening(root, host, parent, parentSurface, parentHost, parentNative))
            {
                AbandonOpening(root, host);
                closed.ThrowIfAny();
                return new Result<PlatformException>(new PlatformException("The popup no longer has a live owner."));
            }
        }

        var origin = parent.WindowOrigin;
        var parentAnchor = new RectangleF(origin.X + anchor.X, origin.Y + anchor.Y, anchor.Width, anchor.Height);
        var placement = new PopupPlacement(
            DisplayedAnchor(parentSurface, parentAnchor),
            new SizeF(MathF.Max(1, size.Width), MathF.Max(1, size.Height)),
            side,
            alignment,
            _adjustments,
            grabsInput,
            TracksOpeningPress,
            AcceptsInput)
        {
            Backdrop = PresentationBackdrop,
        };
        if (grabsInput && (!router.IsCurrent(route) || OpeningOrigin(parentSurface, invocation) != routed))
        {
            AbandonOpening(root, host);
            return new Result<PlatformException>(new PlatformException("The input that requested this popup is no longer available."));
        }

        host.BindPopupOpening(parentHost, routed, placement.TracksOpeningPress);
        var result = AcquirePopupShowing(parent, parentSurface, parentHost, parentNative, host, placement, routed);
        if (precedingKeyboard is not null)
        {
            parentHost.FinishReceiverTurn(precedingKeyboard);
            if (parentHost.KeyboardPopup is { } receiving)
            {
                parentHost.Input.TransferKeyboardPrefixTo(receiving);
            }
        }

        if (result.IsSuccess)
        {
            SetterEvents.Raise(this, static popup => popup._opened.RaiseAsync(popup, EventArgs.Empty));
        }

        return result;
    }

    private WindowHost CreateOpeningHost(Application application, SurfaceRoot root, float scale,
        PopupOpener opener, InvocationContext? invocation) => new(application, root, window: null)
        {
            Popup = this,
            ProvisionalScale = scale,
            PopupOpener = opener,
            PopupOpeningGesture = invocation?.PopupGesture ?? default,
        };

    private Result<PlatformException> AcquirePopupShowing(Control parent, SurfaceRoot parentSurface, WindowHost parentHost,
        IPlatformSurface parentNative, WindowHost host, PopupPlacement placement, InputOrigin routed)
    {
        var root = host.Root;
        try
        {
            host.PopupDesktopOwner = parentNative as DesktopChild;
            host.Zoom = (host.PopupDesktopOwner?.Desktop.Root ?? parentHost).Zoom;
            var parentWindow = host.PopupDesktopOwner?.Desktop.Native ?? parentNative;
            var created = host.Application.Platform.CreatePopup(parentWindow, host.NativePlacement(placement), routed, host);
            if (!created.IsSuccess)
            {
                AbandonOpening(root, host);
                return new(created.Error);
            }

            if (!IsStillOpening(root, host, parent, parentSurface, parentHost, parentNative))
            {
                host.Native = created.Value;
                Application.DisposeNativeCapturing(host).ThrowIfAny();
                AbandonOpening(root, host);
                return new(new PlatformException("The popup no longer has a live owner."));
            }

            AdoptOpening(parent, parentSurface, parentHost, host, created.Value, placement);
            return root.Host == host && !host.IsRetiring ? default
                : new(new PlatformException("The popup showing ended during initialization."));
        }
        catch (Exception failure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            if (root.Host == host && host.Native is not null)
            {
                failures.Add(CloseForCapturing(PopupCloseReason.Code, notify: false));
            }

            AbandonOpening(root, host);
            failures.ThrowIfAny();
            throw;
        }
    }

    internal bool PreserveParentFocus { get; init; }

    private void AdoptOpening(Control parent, SurfaceRoot parentSurface, WindowHost parentHost, WindowHost host,
        IPlatformPopup native, in PopupPlacement placement)
    {
        bool grabsInput = placement.GrabsInput;
        _issuedAdjustments = placement.Adjustments;
        host.Native = native;
        host.Application.AddPopupHost(host);
        _openGrabs = grabsInput;
        _placed = false;
        RememberPlacement(placement);
        RememberAnchor(parent, parentSurface);
        _parent = parentSurface.Root as Popup;
        _parent?._children.Add(this);
        Control? opener = null;
        if (placement.AcceptsInput)
        {
            // A passive popup never takes keyboard input and has no focus to return when it closes.
            // Input popups return to a focusable anchor or the previously focused control.
            opener = !PreserveParentFocus && parent.CanHoldFocus && !parent.IsInPointerCommandArea()
                ? parent : parentSurface.FocusedControl;
        }
        _focusReturn = opener is null ? null : new FocusReturn(opener, opener.Attachment, parentHost);
        if (grabsInput && parentSurface.Owner.Host is { } ownerShowing)
        {
            ownerShowing.RetireHistoryInput().ThrowIfAny();
        }
        if (host.Root.Host == host && !host.IsRetiring && grabsInput)
        {
            host.Root.SetFocus(TreeOrder.FindFocusable(this, null, forward: true));
        }

        if (host.Root.Host == host && !host.IsRetiring)
        {
            parentSurface.Owner.RefreshKeyboardSurfaces();
        }
    }

    private (SurfaceRoot Root, SurfaceRoot Parent, WindowHost Host, IPlatformSurface Native, Application Application)
        FindOpeningParent(Control parent)
    {
        if (_root is not { } root || parent.Window != OwnerWindow || OwnerWindow is null)
        {
            throw new InvalidOperationException("Add the popup to the Popups of the window it opens in first.");
        }

        if (parent.Surface is not { Host: { Native: { } parentNative, IsRetiring: false } parentHost } parentSurface || parent == this)
        {
            throw new InvalidOperationException("A popup opens next to a control that is shown.");
        }

        if (Application.Current is not { } application || parentHost.Application != application)
        {
            throw new InvalidOperationException("Open popups while the application runs.");
        }

        return (root, parentSurface, parentHost, parentNative, application);
    }

    private static InputOrigin OpeningOrigin(SurfaceRoot surface, InvocationContext? invocation) =>
        invocation is { } captured ? captured.OriginFor(surface) : surface.Router.ImplicitOrigin;

    private static void AbandonOpening(SurfaceRoot root, WindowHost host)
    {
        if (root.Host == host)
        {
            root.Host = null;
        }

        host.Frame.Dispose();
    }

    // Whether an opening survived the application code that ran during it: the same surface, host, owner and shown anchor,
    // and the very native parent captured at the start. A parent popup closed and opened again on the same surface has a
    // new host and native popup, and the destroyed one can never parent a child.
    private bool IsStillOpening(
        SurfaceRoot root,
        WindowHost host,
        Control parent,
        SurfaceRoot parentSurface,
        WindowHost parentHost,
        IPlatformSurface parentNative) =>
        root.Host == host && _root == root && OwnerWindow is { } owner && parent.Window == owner && !IsDisposingOrDisposed
        && parent.IsVisibleInTree && parent.Surface == parentSurface && parentSurface.Host == parentHost
        && !parentHost.IsRetiring && parentHost.Native == parentNative;

    // Every argument is checked before an open popup is touched.
    private static void ValidatePlacement(RectangleF anchor, PopupSide side, PopupAlignment alignment)
    {
        if (!Enum.IsDefined(side))
        {
            throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown popup side.");
        }

        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Unknown popup alignment.");
        }

        // Edge case: a zero-size anchor, such as the pointer for a context menu, is valid; an infinite or negative one is not.
        var finite = float.IsFinite(anchor.X) && float.IsFinite(anchor.Y) && float.IsFinite(anchor.Width) && float.IsFinite(anchor.Height);
        if (!finite || anchor.Width < 0 || anchor.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(anchor), anchor, "The anchor must be finite and not negative in size.");
        }
    }
}
