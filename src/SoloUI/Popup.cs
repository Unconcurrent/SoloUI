using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI;

// Design: Popup.
// Look: Popover fill with PopoverForeground text, 1 px Border, PopoverShadow, radius 0. Menus and dropdown lists pad
//   PopupPadding above and below. A popup is at least as wide as its anchor field when it drops down from one.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Opens below and start-aligned, flipping and sliding to stay on screen; closes by the chain rules of
//   section 19. A grabbing popup holds the keyboard; tooltips never do.
/// <summary>
/// A surface of its own placed next to an anchor in a window or another popup: menus, dropdowns, tooltips and interactive
/// panels (section 19).
/// </summary>
/// <remarks>
/// <para>
/// Like a window, a popup is a root: it holds its own controls in <see cref="Controls"/> with their own focus, layout and
/// frames, and uses its window's theme. Add it to <see cref="Window.Popups"/> before opening it; that window owns its
/// lifetime. Closing the window closes the popup's current showing. Disposing the window disposes the popup.
/// </para>
/// <para>
/// A popup that grabs input, as menus do, is opened while handling the input that opens it; opened after an await the
/// system may refuse it. Use the captured invocation for an opening after an await. A compositor refusal reports
/// <see cref="Closed"/> with <see cref="PopupCloseReason.Refused"/>. Closing a
/// popup closes the popups opened from it first. A press outside the whole chain closes the chain, a press in a popup closes
/// those opened from it, and Escape closes the innermost. Focus returns to the anchor when it can hold focus, otherwise to
/// the control that had it when the popup opened.
/// </para>
/// </remarks>
public partial class Popup : Control
{
    private readonly ControlCollection _controls;
    private readonly ValueChangeEvent<EventArgs> _selectionChanged;
    private readonly SurfaceTextSelection _selection;
    private readonly List<Popup> _children = [];
    private SurfaceRoot? _root;
    private Popup? _parent;
    private Control? _borrowedContent;
    private FocusReturn? _focusReturn;
    private bool _grabsInput = true;
    internal const PopupAdjustments DefaultAdjustments = PopupAdjustments.Flip | PopupAdjustments.Slide;
    private PopupAdjustments _adjustments = DefaultAdjustments;
    private bool _openGrabs;
    private bool _closing;
    private HandlerList<EventArgs> _opened;
    private HandlerList<PopupClosedEventArgs> _closed;

    /// <summary>Describes a popup's owned controls, opening preferences and events.</summary>
    public static new DesignTable<Popup> DesignInfo { get; } = DesignTable.Extend<Popup>(Control.DesignInfo, static () => new Popup())
        .Collection<Control>(nameof(Controls), static popup => popup.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
        .Value(nameof(GrabsInput), static popup => popup.GrabsInput, static (popup, value) => popup.GrabsInput = value,
            static (Popup popup, out bool value) => !(value = popup.GrabsInput),
            static popup => popup.GrabsInput = true, CodeWriters.Boolean)
        .Value(nameof(Adjustments), static popup => popup.Adjustments, static (popup, value) => popup.Adjustments = value,
            static (Popup popup, out PopupAdjustments value) => (value = popup.Adjustments) != DefaultAdjustments,
            static popup => popup.Adjustments = DefaultAdjustments, WriteAdjustments)
        .Event<EventArgs>(nameof(Opened), static (popup, handler) => popup.Opened += handler,
            static (popup, handler) => popup.Opened -= handler, isDefault: false)
        .Event<PopupClosedEventArgs>(nameof(Closed), static (popup, handler) => popup.Closed += handler,
            static (popup, handler) => popup.Closed -= handler, isDefault: false)
        .Event<EventArgs>(nameof(TextSelectionChanged), static (popup, handler) => popup.TextSelectionChanged += handler,
            static (popup, handler) => popup.TextSelectionChanged -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private static string WriteAdjustments(DesignWriteContext context, PopupAdjustments value) =>
        $"(global::SoloUI.PopupAdjustments){CodeWriters.WholeNumber(context, (int)value)}";

    /// <summary>Creates a closed, empty popup that grabs input.</summary>
    public Popup()
    {
        _controls = new ControlCollection(this);
        _selectionChanged = new ValueChangeEvent<EventArgs>(this);
        _selection = new SurfaceTextSelection(NotifyTextSelectionChanged);
    }

    /// <summary>Occurs when the surface's committed text selection changes.</summary>
    public event UIHandler<EventArgs> TextSelectionChanged
    {
        add => _selectionChanged.Add(value);
        remove => _selectionChanged.Remove(value);
    }

    /// <summary>Gets the current text range, or null when there is no selected range.</summary>
    public TextSelectionRange? TextSelection
    {
        get
        {
            VerifyOwnerThread();
            return _selection.Snapshot;
        }
    }

    /// <summary>Reads the current copyable text without touching the clipboard.</summary>
    /// <returns>An immutable string, empty when the range contains no copyable text.</returns>
    public string GetSelectedText()
    {
        VerifyOwnerThread();
        return _selection.GetSelectedText();
    }

    private void NotifyTextSelectionChanged()
    {
        if (!IsDisposingOrDisposed)
        {
            _selectionChanged.Raise(EventArgs.Empty);
        }
    }

    /// <summary>Occurs after the popup opened.</summary>
    public event UIHandler<EventArgs>? Opened
    {
        add
        {
            VerifyMutable();
            _opened.Add(value);
        }

        remove => _opened.Remove(value);
    }

    /// <summary>Occurs after the popup closed, for any reason.</summary>
    public event UIHandler<PopupClosedEventArgs>? Closed
    {
        add
        {
            VerifyMutable();
            _closed.Add(value);
        }

        remove => _closed.Remove(value);
    }

    /// <summary>Gets the popup's controls, laid out by Dock and Anchor.</summary>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }

    /// <summary>Gets whether the presentation participates in hit testing and focus.</summary>
    internal virtual bool AcceptsInput => true;

    internal virtual float PresentationCornerRadius => 0;
    internal virtual WindowBackdrop PresentationBackdrop => WindowBackdrop.Opaque;

    /// <summary>Gets whether the popup is open.</summary>
    public bool IsOpen => _root?.Host is { Native: not null };

    /// <summary>Gets whether the popup, while open, grabbed input when it opened, which closing decisions follow.</summary>
    internal bool OpenGrabs => IsOpen && _openGrabs;

    // Editable choice suggestions share keyboard input with the anchor in the owner surface.
    internal Control? DismissOutsideAnchor { get; set; }

    internal PopupOpener Opener => _root?.Host?.PopupOpener ?? default;
    internal PopupGesture OpeningGesture => _root?.Host?.PopupOpeningGesture ?? default;

    internal bool TracksOpeningPress { get; set; }

    internal bool IsOnParentChain(SurfaceRoot parent)
    {
        for (var popup = parent.Root as Popup; popup is not null; popup = popup._parent)
        {
            if (ReferenceEquals(this, popup))
            {
                return true;
            }
        }

        return false;
    }

    internal bool HasGrabbingChild
    {
        get
        {
            foreach (var child in _children)
            {
                if (child.OpenGrabs || child.HasGrabbingChild)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the window this popup belongs to through its <see cref="Window.Popups"/>, or null.</summary>
    internal Window? OwnerWindow { get; private set; }

    internal Controls.PopupButton? AnchorButton { get; set; }

    /// <summary>Gets the popup's surface state while it belongs to a window.</summary>
    internal SurfaceRoot? OwnSurface => _root;

    /// <summary>Closes the popup, and the popups opened from it first; nothing happens when it is closed.</summary>
    public void Close()
    {
        VerifyOwnerThread();
        CloseFor(PopupCloseReason.Code);
    }

    /// <summary>Uses the theme's Popover colour, the background of every popup.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The background colour.</returns>
    protected override Color DefaultBackColor(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return theme.Popover;
    }

    /// <summary>Uses the theme's PopoverForeground for the popup's text.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The foreground colour.</returns>
    protected override Color DefaultForeColor(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return theme.PopoverForeground;
    }

    internal void BorrowContent(Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        VerifyMutable();
        if (IsOpen || _borrowedContent is not null)
        {
            throw new InvalidOperationException("A popup can borrow one content root before opening.");
        }

        if (AdoptionRefusal(content) is { } refusal)
        {
            throw refusal;
        }

        _borrowedContent = content;
        var failure = BorrowPart(content);
        if (failure.HasFailures)
        {
            failure.Add(ReleaseBorrowedContent());
            failure.ThrowIfAny();
        }
    }

    private CleanupFailures ReleaseBorrowedContent()
    {
        var content = _borrowedContent;
        _borrowedContent = null;
        return content is not null && content.Parent == this ? RemoveChildCapturing(content) : default;
    }

    /// <summary>Measures the popup's controls by their Dock and Anchor.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var padding = Padding;
        var room = padding.Inset(available);
        return padding.Outset(_borrowedContent?.Measure(room) ?? DockAnchorLayout.Measure(this, room));
    }

    /// <summary>Arranges the popup's controls by their Dock and Anchor.</summary>
    /// <param name="size">The popup's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var padding = Padding;
        var bounds = new RectangleF(padding.Left, padding.Top, MathF.Max(0, size.Width - padding.Horizontal),
            MathF.Max(0, size.Height - padding.Vertical));
        if (_borrowedContent is { } content)
        {
            content.ArrangeExact(bounds);
        }
        else
        {
            DockAnchorLayout.Arrange(this, bounds);
        }
    }

    /// <summary>Joins <paramref name="window"/>'s popups: the popup and its controls are now attached to that window.</summary>
    internal CleanupFailures JoinWindow(Window window)
    {
        OwnerWindow = window;
        _root = new SurfaceRoot(this, window, _selection);
        return AttachAsSurfaceRoot(window, _root);
    }

    /// <summary>Leaves its window's popups: ownership ends first, so a Closed handler cannot reopen it there.</summary>
    internal CleanupFailures LeaveWindow(PopupCloseReason reason)
    {
        var root = _root;
        OwnerWindow = null;
        var failures = CloseForCapturing(reason);

        // Edge case: a callback already gave it to another window; that newer ownership stands.
        if (_root != root || OwnerWindow is not null)
        {
            return failures;
        }

        failures.Add(DetachAsSurfaceRoot());
        _root = null;
        return failures;
    }

    /// <summary>Closes the popup for <paramref name="reason"/>: the popups opened from it first, innermost first.</summary>
    internal void CloseFor(PopupCloseReason reason) => CloseForCapturing(reason).ThrowIfAny();

    /// <summary>
    /// Closes the popup and the popups opened from it, children first, finishing every owed step of the whole chain even
    /// when one throws; the failures are returned in the order they occurred for the enclosing boundary to rethrow.
    /// </summary>
    internal CleanupFailures CloseForCapturing(PopupCloseReason reason) => CloseForCapturing(reason, notify: true);

    private CleanupFailures CloseForCapturing(PopupCloseReason reason, bool notify)
    {
        if (_root is not { Host: { } host } root || _closing)
        {
            return default;
        }

        // Children close first; for them it is their owner closing, unless the whole chain goes for the same reason. While
        // this runs the popup is closing and refuses new children, so the loop ends.
        _closing = true;
        _menuPresentationAnchor = null;
        ForgetAnchor();
        var failures = default(CleanupFailures);
        try
        {
            // Close every native role before callbacks in this subtree can close an ancestor or the window.
            if (host.Native is not null)
            {
                RetireNativeChain(ref failures);
            }

            // Native roles in this subtree have retired. Unlink the subtree before callbacks, so ancestor closure
            // cannot revisit a close already in progress.
            _parent?._children.Remove(this);
            _parent = null;
            var childReason = reason is PopupCloseReason.OutsideClick or PopupCloseReason.OwnerDeactivated
                ? reason
                : PopupCloseReason.OwnerClosed;
            while (_children.Count > 0)
            {
                failures.Add(_children[^1].CloseForCapturing(childReason));
            }

            failures.Add(host.Application.ClosePopupHost(host));
            root.Owner.Host?.RetireKeyboardShowing(host);
            failures.Add(ReleaseBorrowedContent());
            try
            {
                root.Owner.RefreshKeyboardSurfaces();
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }

            try
            {
                RestoreFocus();
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }
        }
        finally
        {
            _closing = false;
        }

        if (!notify)
        {
            return failures;
        }

        try
        {
            SetterEvents.Raise(this, reason,
                static (popup, closedFor) => popup._closed.RaiseAsync(popup, new PopupClosedEventArgs(closedFor)));
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        // The owner can retire the rest of its chain before reporting these failures.
        return failures;
    }

    private void RetireNativeChain(ref CleanupFailures failures)
    {
        for (var index = _children.Count - 1; index >= 0; index--)
        {
            _children[index].RetireNativeChain(ref failures);
        }

        if (_root?.Host is { Native: not null } host)
        {
            failures.Add(Application.DisposeNativeCapturing(host));
        }
    }

    /// <summary>Closes the popups opened from this one, as a press inside it does.</summary>
    internal void CloseChildrenOutsidePress(Control? hit, PointF point, PointerButton button)
    {
        var failures = default(CleanupFailures);
        for (int index = _children.Count - 1; index >= 0; index--)
        {
            if (index < _children.Count && !_children[index].Opener.KeepsOnPress(hit, point, button))
            {
                failures.Add(_children[index].CloseForCapturing(PopupCloseReason.OutsideClick));
            }
        }

        failures.ThrowIfAny();
    }

    /// <summary>Records where the system placed the popup.</summary>
    /// <summary>The system dismissed the popup: refused before it was placed, or an outside press closed its chain.</summary>
    internal void ApplyDismissed(PlatformException? refusal)
    {
        if (refusal is not null)
        {
            var application = _root?.Host?.Application;
            Control source = _menuPresentationAnchor ?? this;
            var failures = CloseForCapturing(PopupCloseReason.Refused);
            if (application is not null)
            {
                application.Boundary.Observe(application.ReportBuiltInFailureAsync(source, refusal));
            }
            failures.ThrowIfAny();
            return;
        }

        if (!_placed)
        {
            CloseFor(PopupCloseReason.Refused);
            return;
        }

        var chainRoot = this;
        while (chainRoot._parent is { } parent)
        {
            chainRoot = parent;
        }

        chainRoot.CloseFor(PopupCloseReason.OutsideClick);
    }

    /// <summary>Closes the popup when it is open and its window or chain is disposed with it.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var failures = ReleaseBorrowedContent();
        if (OwnerWindow is { } window)
        {
            failures.Add(window.Popups.RemoveCapturing(this, out _));
        }
        if (AnchorButton is { } button) failures.Capture(button, static owner => owner.ReleasePopup());

        _opened = default;
        _closed = default;
        failures.Add(base.ReleaseFrameworkState());
        return failures;
    }

    // Section 19: focus goes back to the control that had it when the popup opened, now when its surface is active, else
    // when that surface next activates.
    private void RestoreFocus()
    {
        var focusReturn = _focusReturn;
        _focusReturn = null;
        if (focusReturn is not { Control: var opener, Attachment: var attachment, Host: var showing } ||
            opener.Surface is not { Host: { Native: not null, IsRetiring: false } host } surface ||
            host != showing || opener.Attachment != attachment || !opener.CanHoldFocus)
        {
            return;
        }

        if (host.IsActive || surface.Root is Popup)
        {
            opener.Focus();
        }
        else
        {
            surface.PendingFocus = opener;
        }
    }

    private readonly record struct FocusReturn(Control Control, int Attachment, WindowHost Host);
}
