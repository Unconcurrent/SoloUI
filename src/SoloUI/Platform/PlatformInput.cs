using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform;

/// <summary>
/// Identifies the native input event behind a framework operation, such as the press that opens a menu or starts a drag.
/// </summary>
/// <param name="Token">A backend-issued value with no meaning outside the backend; 0 is <see cref="None"/>.</param>
/// <remarks>
/// <para>
/// Systems such as Wayland accept a popup grab, an interactive move or resize, or a drag only together with the serial
/// of the input that caused it, and the latest native serial may already belong to newer input. Each translated pointer
/// and key event therefore carries its origin, the framework passes the origin of the routed event that asked for the
/// operation, and the backend maps it to its own serial, surface and seat.
/// </para>
/// <para>
/// The backend keeps a bounded number of recent origins. An origin it no longer knows, or one the system rejects as too
/// old, makes the operation fail the way that operation documents; it never falls back to a newer serial.
/// </para>
/// <para>
/// A pointer move carries authority only inside an already grabbed popup chain: there its origin may open a nested
/// grabbing popup, such as a submenu opened by hover, tied to the serial of the chain's original grab. It never authorizes
/// a move, resize or drag and never borrows another, newer serial; a move over a window without a grabbed chain carries
/// no authority. A submenu opened from the keyboard uses its key event's origin as usual.
/// </para>
/// </remarks>
internal readonly record struct InputOrigin(long Token)
{
    /// <summary>Gets the origin of an operation no input caused, such as a popup opened from a timer.</summary>
    public static InputOrigin None => default;
}

/// <summary>What happened to the pointer.</summary>
internal enum PointerInputKind
{
    /// <summary>The pointer entered the surface.</summary>
    Enter,

    /// <summary>The pointer left the surface.</summary>
    Leave,

    /// <summary>The pointer moved.</summary>
    Move,

    /// <summary>A button was pressed.</summary>
    Down,

    /// <summary>A button was released.</summary>
    Up,
}

/// <summary>A translated pointer event.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Position">The pointer position in the surface's logical coordinates.</param>
/// <param name="Button">The button pressed or released, or <see cref="PointerButton.None"/> for other kinds.</param>
/// <param name="Buttons">The buttons held after the event.</param>
/// <param name="Modifiers">The modifier keys held.</param>
/// <param name="Timestamp">When the event happened, as a timestamp of <see cref="IPlatform.Time"/>.</param>
/// <param name="Origin">The native event, for operations this event causes.</param>
/// <param name="DeviceKind">The native pointing device kind, if known.</param>
/// <param name="ContinuingPress">The original press identity when a release continues that press onto a popup.</param>
/// <param name="ContinuingPressHasHeldButtons">Whether the original showing still owns a held button after this transfer.</param>
/// <param name="OutsideSurface">Whether capture delivers the event here while the pointer is outside this surface.</param>
/// <param name="CaptureHasHeldButtons">
/// Whether this showing still owns a held press after an Up when the backend routes presses to separate showings.
/// Null uses the event's button mask.
/// </param>
internal readonly record struct PointerInput(
    PointerInputKind Kind,
    PointF Position,
    PointerButton Button,
    PointerButtons Buttons,
    KeyModifiers Modifiers,
    long Timestamp,
    InputOrigin Origin,
    PointerDeviceKind DeviceKind = PointerDeviceKind.Unknown,
    InputOrigin ContinuingPress = default,
    bool OutsideSurface = false,
    bool? CaptureHasHeldButtons = null,
    bool? ContinuingPressHasHeldButtons = null);

/// <summary>A translated scroll event.</summary>
/// <param name="Position">The pointer position in the surface's logical coordinates.</param>
/// <param name="DeltaX">The horizontal amount; positive scrolls toward the right end of the content.</param>
/// <param name="DeltaY">The vertical amount; positive scrolls toward the bottom of the content.</param>
/// <param name="Unit">The unit of both amounts.</param>
/// <param name="Modifiers">The modifier keys held.</param>
/// <param name="Timestamp">When the event happened, as a timestamp of <see cref="IPlatform.Time"/>.</param>
/// <param name="Origin">The native event, for operations this event causes.</param>
/// <param name="DeviceKind">The native pointing device kind, if known.</param>
/// <param name="Finger">The provider's matched finger motion and axis stop, when available.</param>
/// <param name="IsInertial">Whether the movement is a continuation after direct input.</param>
internal readonly record struct WheelInput(
    PointF Position,
    float DeltaX,
    float DeltaY,
    WheelUnit Unit,
    KeyModifiers Modifiers,
    long Timestamp,
    InputOrigin Origin,
    PointerDeviceKind DeviceKind = PointerDeviceKind.Unknown,
    WheelFingerInput Finger = default,
    bool IsInertial = false);

/// <summary>A translated key event. Its ordinary text may accompany it or arrive as a separate keyboard event.</summary>
/// <param name="IsDown">Whether the key was pressed or repeated rather than released.</param>
/// <param name="Key">
/// The key, normalized as <see cref="Input.Key"/> describes: never changed by Shift or other levels, named, keypad and
/// remapped keys from the system's resulting symbol, such as the xkb state's keysym;
/// letters from the active layout; main row digits by position; other punctuation by the layout's unshifted symbol.
/// </param>
/// <param name="PhysicalKey">The key's position, the key at that place on a US keyboard, independent of layout and remapping.</param>
/// <param name="Modifiers">
/// The latest modifier state the system reported before this key event arrived, in arrival order, never a prediction of
/// the state after it. A modifier key's own press or release is therefore visible from the next event, and sticky, locked
/// and remapped modifiers come only from the system, such as the compositor's mask on Wayland. A backend whose native
/// state already includes the event's own key removes that key's contribution, so every platform reports the same.
/// </param>
/// <param name="IsRepeat">Whether this press repeats a held key. Backends generate repeats when the system does not.</param>
/// <param name="Timestamp">When the event happened, as a timestamp of <see cref="IPlatform.Time"/>.</param>
/// <param name="Origin">The native event, for operations this event causes, such as opening a menu with the Menu key.</param>
/// <param name="TextKey">Provider layout information for consumers that report a key rather than edit text.</param>
/// <param name="NativeDefault">Tracks whether the host may perform its default action for this key.</param>
internal readonly record struct KeyInput(
    bool IsDown,
    Key Key,
    Key PhysicalKey,
    KeyModifiers Modifiers,
    bool IsRepeat,
    long Timestamp,
    InputOrigin Origin,
    KeyTextStroke TextKey = default,
    NativeKeyDefault? NativeDefault = null);

// Native clipboard and scrolling defaults depend on the outcome of the synchronous key route.
internal sealed class NativeKeyDefault(bool clipboard)
{
    internal bool Clipboard => clipboard;
    internal bool Claimed { get; set; }
    internal bool Allowed { get; set; }
}

/// <summary>
/// The fixed part of one ordered text-input change; the committed and composition text travel beside it as spans.
/// </summary>
/// <param name="DeleteBefore">
/// UTF-16 code units to delete before the caret, or before the selection start, after the backend's conversion from the
/// system's units; the count never splits a surrogate pair.
/// </param>
/// <param name="DeleteAfter">UTF-16 code units to delete after the caret, or after the selection end, under the same rule.</param>
/// <param name="CompositionCursorStart">The composition cursor or highlight start, in UTF-16 units within the composition.</param>
/// <param name="CompositionCursorEnd">The composition cursor or highlight end; equal to the start for a plain cursor.</param>
/// <param name="Revision">The snapshot revision used for an input-method edit.</param>
/// <param name="Replacement">An explicit document range supplied by an input client that addresses committed storage.</param>
/// <remarks>
/// The framework applies a change in this order, as one step: remove the current composition, delete the surrounding
/// text, insert the committed text with the caret after it, then show the new composition at the caret. Ordinary typing
/// is a change with only committed text. Backends convert the system's byte offsets to UTF-16 units using the surrounding
/// text they last sent.
/// </remarks>
internal readonly record struct TextInputChange(
    int DeleteBefore,
    int DeleteAfter,
    int CompositionCursorStart,
    int CompositionCursorEnd,
    int Revision,
    TextInputReplacement? Replacement = null)
{
    internal bool KeyboardFallback { get; init; }
}

internal readonly record struct TextInputRange(int Start, int Length)
{
    internal int End => Start + Length;
}

internal readonly record struct TextInputReplacement(TextInputRange Range, int CaretInInsertion);

internal readonly record struct TextInputSelection(int Caret, int Anchor)
{
    internal int Start => Math.Min(Caret, Anchor);
    internal int End => Math.Max(Caret, Anchor);
}

/// <summary>What the input method should do for the focused control.</summary>
internal enum TextInputPurpose
{
    /// <summary>Ordinary text.</summary>
    Normal,

    /// <summary>A password: the input method shows no suggestions and remembers nothing.</summary>
    Password,
}

/// <summary>The input-method state of the focused control.</summary>
/// <param name="Enabled">Whether a text control has focus and the input method should connect.</param>
/// <param name="CaretBounds">The caret rectangle in the surface's logical coordinates, where the candidate window appears.</param>
/// <param name="Purpose">The kind of text being entered.</param>
/// <param name="SurroundingText">
/// The text around the caret without the current composition, at most 4000 UTF-16 units, which the backend trims further
/// where the system limits bytes, as Wayland does; empty for passwords.
/// </param>
/// <param name="Caret">The caret position in <paramref name="SurroundingText"/>, in UTF-16 units.</param>
/// <param name="SelectionAnchor">The other end of the selection in it; equal to the caret when nothing is selected.</param>
/// <param name="Revision">
/// Increases with every state the framework sends. A focus change disables input first, and the backend drops changes the
/// system produced for a disabled state, so a change never reaches a control it was not meant for.
/// </param>
/// <param name="SurroundingStart">The document offset of the surrounding snapshot for a document-backed recipient.</param>
/// <param name="DocumentSelection">The current committed document selection when absolute ranges are supported.</param>
internal readonly record struct TextInputState(
    bool Enabled,
    RectangleF CaretBounds,
    TextInputPurpose Purpose,
    string SurroundingText,
    int Caret,
    int SelectionAnchor,
    int Revision,
    int SurroundingStart = 0,
    TextInputSelection? DocumentSelection = null);

/// <summary>What happened in a drag over the surface.</summary>
internal enum DragInputKind
{
    /// <summary>The drag entered the surface.</summary>
    Enter,

    /// <summary>The drag moved over the surface.</summary>
    Over,

    /// <summary>The drag left the surface or was cancelled.</summary>
    Leave,

    /// <summary>The data was dropped; its content is available.</summary>
    Drop,
}

/// <summary>Identifies one drag session over a surface, so late answers never reach a newer session.</summary>
/// <param name="Token">A backend-issued value; 0 is no session.</param>
internal readonly record struct DragSessionId(long Token);

/// <summary>A translated drag event.</summary>
/// <param name="Session">The session named in <see cref="IPlatformSurface.AcceptDrag(DragSessionId, DragEffects)"/>.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Position">The pointer position in the surface's logical coordinates.</param>
/// <param name="Data">
/// The dragged data. Before <see cref="DragInputKind.Drop"/>, data from another program carries only its kind; the
/// backend transfers the content without blocking before it reports the drop.
/// </param>
/// <param name="AllowedEffects">The effects the source allows.</param>
/// <param name="Modifiers">The modifier keys held, which select between allowed effects.</param>
/// <param name="DroppedEffect">
/// For <see cref="DragInputKind.Drop"/>, the effect the backend reported to the source at the moment of the drop: the one
/// last accepted for this session. <see cref="DragEffects.None"/> for other kinds.
/// </param>
/// <param name="Arrival">The native callback acknowledgement for a synchronous drop, if needed.</param>
/// <param name="SuggestedEffect">
/// For <see cref="DragInputKind.Enter"/> and <see cref="DragInputKind.Over"/>, the system's latest provisional negotiated
/// action, or <see cref="DragEffects.None"/> without one; a backend reports a changed action as another Over, even without
/// movement, and never derives modifiers from it.
/// </param>
/// <param name="LocalTextMove">The provider-verified source receipt for a same-process text move.</param>
/// <param name="LocalTextRotation">The private stock rotation requested for this exact provider position or drop.</param>
internal readonly record struct DragInput(
    DragSessionId Session,
    DragInputKind Kind,
    PointF Position,
    DragData Data,
    DragEffects AllowedEffects,
    KeyModifiers Modifiers,
    DragEffects DroppedEffect,
    DragEffects SuggestedEffect = DragEffects.None,
    SynchronousDrop? Arrival = null,
    TextMoveSource? LocalTextMove = null,
    LocalTextRotation? LocalTextRotation = null)
{
    internal LocalTextTransfer? TextTransfer { get; init; }

    // A refused drop only ends the app's hover feedback. Leave carries the announcement and no transferred contents.
    internal DragInput AsRefusedLeave() => this with
    {
        Kind = DragInputKind.Leave,
        Data = DragData.Announced(Data.HasText, Data.HasFiles),
        DroppedEffect = DragEffects.None,
        Arrival = null,
        LocalTextMove = null,
        LocalTextRotation = null,
        TextTransfer = null,
    };
}
