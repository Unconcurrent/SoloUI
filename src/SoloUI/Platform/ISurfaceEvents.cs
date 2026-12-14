using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform;

/// <summary>
/// The framework sink for one surface. The backend calls it in native arrival order, on the UI thread, from inside
/// <see cref="IPlatform.Wait"/>; every call only records the event for the framework's next turn.
/// </summary>
internal interface ISurfaceEvents
{
    /// <summary>Records the size, scale and state the system chose for the surface.</summary>
    /// <param name="configuration">The new configuration, which replaces any earlier one.</param>
    void Configured(in SurfaceConfiguration configuration);

    /// <summary>Records that the user asked to close the window, for example with its close button.</summary>
    void CloseRequested();

    /// <summary>Records that the window gained or lost keyboard focus from the system.</summary>
    /// <param name="active">Whether the window is now the active window.</param>
    void ActivationChanged(bool active);

    /// <summary>Records focus loss with an exact receiving surface supplied by the provider.</summary>
    void ActivationTransferred(IPlatformSurface recipient) => ActivationChanged(false);

    /// <summary>Records that the display can take a new image, in answer to <see cref="IPlatformSurface.RequestFrame"/>.</summary>
    void FrameReady();

    /// <summary>Records that a native buffer became free after <see cref="IPlatformSurface.TryPresent"/> found none.</summary>
    void PresentationAvailable();

    /// <summary>
    /// Records that the surface lost what it showed without a size or scale change, such as an older shell recreating a
    /// popup to move it, or a lost graphics device. The framework then presents its current image again in full, to fresh
    /// native buffers, without repainting controls. A lost connection is <see cref="IPlatform"/>'s concern, never this.
    /// </summary>
    void NativeContentLost();

    /// <summary>Records a change in the effects available to the current showing.</summary>
    void BackdropChanged() { }

    /// <summary>Records a pointer movement, press, release, entry or exit.</summary>
    /// <param name="input">The pointer event in the surface's logical coordinates.</param>
    void Pointer(in PointerInput input);

    /// <summary>Records a direct contact on this showing.</summary>
    void Touch(in TouchInput input) { }

    /// <summary>Records that the system ended pointer capture, for example because another window grabbed the pointer.</summary>
    void PointerCaptureLost();

    /// <summary>Retires one transferred press when its native popup ends before the release arrives.</summary>
    void PointerPressRetired(in InputOrigin press, PointerButton button, bool hasHeldButtons) => PointerCaptureLost();

    /// <summary>Records a wheel or touchpad scroll.</summary>
    /// <param name="input">The scroll event in the surface's logical coordinates.</param>
    void Wheel(in WheelInput input);

    /// <summary>Records a key press, repeat or release on this showing.</summary>
    /// <param name="input">The key event.</param>
    void Key(in KeyInput input);

    /// <summary>Records a key press and its ordinary text on this showing.</summary>
    /// <param name="input">The key event.</param>
    /// <param name="text">Optional ordinary text from this key press, admitted for the current editor lifetime.</param>
    void Key(in KeyInput input, ReadOnlySpan<char> text) => Key(input);

    /// <summary>Queues a native-window key for the logical keyboard surface.</summary>
    void KeyboardKey(in KeyInput input);

    /// <summary>Queues ordinary text on the focused native window, in order with <see cref="KeyboardKey"/>.</summary>
    void KeyboardText(ReadOnlySpan<char> text);

    // A synchronous native geometry query can read the matching editor layout and never pumps routed events.
    bool TryGetTextInputBounds(int revision, TextInputRange requested, ReadOnlySpan<char> marked,
        out TextInputRange covered, out RectangleF bounds)
    {
        covered = default;
        bounds = default;
        return false;
    }

    bool TryGetTextInputIndex(int revision, PointF point, ReadOnlySpan<char> marked, out int index)
    {
        index = default;
        return false;
    }

    /// <summary>Queues an input-method return for this exact keyboard showing and text revision.</summary>
    void KeyboardInputSnapshot(in KeyInput input, int revision, ReadOnlySpan<char> text,
        TextInputDeliverySequence? sequence = null)
    {
    }

    /// <summary>Queues an ordered XKB fallback on this exact showing and live editor context.</summary>
    void KeyboardFallbackSnapshot(in KeyInput input, int revision, ReadOnlySpan<char> text) { }

    /// <summary>Starts an internal ordered text sequence for this live showing and editor revision.</summary>
    TextInputDeliverySequence? OpenTextDelivery(int revision) => null;

    /// <summary>Orders end of the exact native text sequence behind its admitted arrivals.</summary>
    void EndTextDelivery(TextInputDeliverySequence sequence) => sequence.Retire();

    /// <summary>Queues one composition or commit under an exact native text sequence.</summary>
    void KeyboardCompositionSequence(TextInputDeliverySequence sequence, in TextInputChange change,
        ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
    }

    /// <summary>Records a snapshot edit for this exact keyboard showing in the native receiver's order.</summary>
    void KeyboardComposition(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition) =>
        TextInput(change, committed, composition);

    /// <summary>Records one ordered text-input change: typed text, or an input method's deletion, commit and composition.</summary>
    /// <param name="change">The deletion lengths, composition cursor and state revision.</param>
    /// <param name="committed">The text to insert at the caret; empty when nothing is committed.</param>
    /// <param name="composition">The new uncommitted composition text; empty ends any composition.</param>
    /// <remarks>
    /// The spans are valid only during the call; the framework copies them into its own reused storage, so typing does
    /// not allocate. The backend calls this only while text input is enabled for the revision it last received.
    /// </remarks>
    void TextInput(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition);

    /// <summary>Records a drag entering, moving over, leaving or dropping on the surface.</summary>
    /// <param name="input">The drag event in the surface's logical coordinates.</param>
    void Drag(in DragInput input);

    /// <summary>Records the position the system gave a popup, relative to its owner, in the owner's logical coordinates.</summary>
    /// <param name="bounds">The popup bounds.</param>
    void Placed(RectangleF bounds);

    void PlacedForRequest(RectangleF bounds, int revision) => Placed(bounds);

    /// <summary>Records that the system closed a popup, for example on an outside click or when its owner lost focus.</summary>
    /// <param name="refusal">The error when a deferred native operation lost the showing.</param>
    void Dismissed(PlatformException? refusal = null);
}

/// <summary>The size, scale and state of a surface, chosen by the system.</summary>
/// <param name="Size">The size in logical units.</param>
/// <param name="PixelSize">The window image size in physical pixels, which the backend derives from the size and scale.</param>
/// <param name="Scale">Physical pixels per logical unit, such as 1.0, 1.25 or 2.0.</param>
/// <param name="State">The window state; <see cref="WindowState.Normal"/> for popups.</param>
/// <param name="SystemTitleBar">
/// Whether the system draws the title bar; when <see langword="false"/>, the framework shows its own title bar.
/// Always <see langword="false"/> for popups.
/// </param>
/// <param name="SuggestedBounds">
/// The largest size the system suggests, such as Wayland's configure bounds, in logical units, or <see cref="SizeF.Empty"/>
/// when it suggests none. A window without an explicit size measures its content within these bounds and asks for the
/// result, so a large form never opens bigger than the screen.
/// </param>
/// <param name="PlacementRevision">The popup placement request this configuration acknowledges, when supplied.</param>
/// <remarks>
/// <see cref="State"/> reports only states the system confirms. A minimize request the system never confirms, as on
/// Wayland, leaves the last confirmed state.
/// </remarks>
internal readonly record struct SurfaceConfiguration(
    SizeF Size,
    Size PixelSize,
    float Scale,
    WindowState State,
    bool SystemTitleBar,
    SizeF SuggestedBounds,
    int PlacementRevision = 0)
{
    internal NativeCaptionLayout NativeCaption { get; init; }
    internal DesktopWindowPosition? DesktopPosition { get; init; }
    internal bool StartupSessionRestored { get; init; }
}

// Logical insets inside a provider's extended client. A zero height means normal decorations.
internal readonly record struct NativeCaptionLayout(
    Thickness VisibleInsets, float Leading, float Trailing, float Height, bool FixedHeight = false, bool HideIcon = false)
{
    internal NativeCaptionButtons Buttons { get; init; }

    // An interaction inset can still use the caption artwork when the native client covers it.
    internal float RightPaintOutset { get; init; }
}

internal enum NativeCaptionButton { None, Minimize, Maximize, Close, Menu, AllDesktops }

internal readonly record struct NativeCaptionButtons(Rectangle Minimize, Rectangle Maximize, Rectangle Close)
{
    internal NativeCaptionButton Hovered { get; init; }
    internal NativeCaptionButton Pressed { get; init; }
    internal bool Visible => Minimize.Width > 0 && Minimize.Height > 0;

    internal NativeCaptionButtons WithBandBottom(int bottom) => !Visible || bottom <= Minimize.Top ? this : this with
    {
        Minimize = Extend(Minimize, bottom),
        Maximize = Extend(Maximize, bottom),
        Close = Extend(Close, bottom),
    };

    private static Rectangle Extend(Rectangle button, int bottom) =>
        Rectangle.FromLTRB(button.Left, button.Top, button.Right, Math.Max(bottom, button.Top));

    internal Rectangle Bounds(NativeCaptionButton button) => button switch
    {
        NativeCaptionButton.Minimize => Minimize,
        NativeCaptionButton.Maximize => Maximize,
        NativeCaptionButton.Close => Close,
        _ => Rectangle.Empty,
    };
}
