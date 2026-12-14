using System.Drawing;

namespace SoloUI.Input;

/// <summary>Describes a pointer press, release, move, entry or exit.</summary>
public sealed class PointerEventArgs : RoutedInputEventArgs
{
    private readonly Control _root;
    private PointF[] _intermediate = [];
    private int _intermediateCount;

    internal PointerEventArgs(Control root) => _root = root;

    /// <summary>Gets the pointer position in the logical coordinates of the event's surface root, the window or popup.</summary>
    public PointF WindowPosition { get; private set; }

    /// <summary>Gets the originating device for a move, if known. Other pointer events report Unknown.</summary>
    public PointerDeviceKind DeviceKind { get; private set; }

    /// <summary>
    /// Gets the earlier positions of a move that combined several pointer moves, oldest first, in the same coordinates as
    /// <see cref="WindowPosition"/>; empty unless moves were combined. All positions share <see cref="DeviceKind"/>.
    /// </summary>
    /// <remarks>
    /// Moves combine while a suspended handler holds the surface's input, so drawing and selection still see the path. The
    /// history is bounded, not complete: at most 256 earlier positions are kept per move, the oldest dropped first. The
    /// positions stay valid for the whole route, including after an await; a span cannot live across an await, so read it
    /// before or after one.
    /// </remarks>
    public ReadOnlySpan<PointF> IntermediateWindowPositions => _intermediate.AsSpan(0, _intermediateCount);

    /// <summary>Gets the router's pointer gesture when the event was routed, so a suspended delivery can tell it ended since.</summary>
    internal int Gesture { get; private set; }

    internal bool OutsideSurface { get; private set; }

    internal bool PreserveFocus { get; set; }

    /// <summary>Gets the button pressed or released, or <see cref="PointerButton.None"/> for moves, entries and exits.</summary>
    public PointerButton Button { get; private set; }

    /// <summary>
    /// Gets how many successive presses of <see cref="Button"/> this press or release belongs to: 1 for a single press, 2
    /// for a double click and on upward; 0 for moves, entries and exits.
    /// </summary>
    /// <remarks>
    /// A press counts on from the previous one when it uses the same button within the system double-click time and
    /// distance of it (section 7). Moving farther than that distance, losing capture or pressing another button starts
    /// again at 1. A release reports its press's count. Text controls select a word at 2 and a line at 3 or more.
    /// </remarks>
    public int ClickCount { get; private set; }

    /// <summary>Gets the buttons held after the event.</summary>
    public PointerButtons Buttons { get; private set; }

    /// <summary>Returns the pointer position in <paramref name="control"/>'s local logical coordinates.</summary>
    /// <param name="control">The control whose coordinates are wanted, usually the one handling the event.</param>
    /// <returns>The position relative to the control's top-left corner.</returns>
    /// <exception cref="ArgumentException"><paramref name="control"/> is not attached to the event's window or popup.</exception>
    public PointF GetPosition(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        Control root = control;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        if (root != _root)
        {
            throw new ArgumentException("The control is not attached to the event's window.", nameof(control));
        }

        return control.SurfaceToLocal(WindowPosition);
    }

    internal void Reset(
        PointF windowPosition,
        PointerButton button,
        PointerButtons buttons,
        KeyModifiers modifiers,
        long timestamp,
        PointF[] intermediate,
        int intermediateCount,
        int gesture,
        int clickCount = 0,
        PointerDeviceKind deviceKind = PointerDeviceKind.Unknown,
        bool outsideSurface = false)
    {
        Handled = false;
        PreserveFocus = false;
        Invocation = default;
        ClickCount = clickCount;
        Gesture = gesture;
        OutsideSurface = outsideSurface;
        DeviceKind = deviceKind;
        WindowPosition = windowPosition;
        Button = button;
        Buttons = buttons;
        Modifiers = modifiers;
        Timestamp = timestamp;
        _intermediate = intermediate;
        _intermediateCount = intermediateCount;
    }
}
