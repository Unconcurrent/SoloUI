using System.Drawing;

namespace SoloUI.Input;

/// <summary>Describes a drag over a control that accepts drops: its data, position, allowed effects and chosen effect.</summary>
/// <remarks>
/// Set <see cref="Effect"/> in a DragEnter or DragOver handler to accept the drop, for example Copy, or Move when
/// <see cref="RoutedInputEventArgs.Modifiers"/> does not hold Ctrl. The effect accepted when the data is dropped is final.
/// </remarks>
public sealed class DragEventArgs : RoutedInputEventArgs
{
    private static readonly DragData _noData = new(string.Empty);
    private readonly Control _root;
    private DragEffects _effect;
    private bool _final;

    internal DragEventArgs(Control root) => _root = root;

    /// <summary>Gets the dragged data. Before the drop, data from another program carries only its kind.</summary>
    public DragData Data { get; private set; } = _noData;

    /// <summary>Gets the pointer position in the logical coordinates of the event's window.</summary>
    public PointF WindowPosition { get; private set; }

    /// <summary>Gets the effects the drag's source allows.</summary>
    public DragEffects AllowedEffects { get; private set; }

    /// <summary>
    /// Gets the system's latest provisional negotiated action for this drag, one allowed effect, or None without one; only a
    /// hint, which a handler may choose, accepting nothing by itself. It says nothing about the modifier keys held. None on
    /// a drop, which carries its final <see cref="Effect"/>.
    /// </summary>
    public DragEffects SuggestedEffect { get; private set; }

    /// <summary>Gets or sets the effect the target chooses; anything but one allowed effect becomes None.</summary>
    /// <remarks>On a drop it holds the effect accepted before the drop, which the source was told; changing it then does nothing.</remarks>
    public DragEffects Effect
    {
        get => _effect;
        set
        {
            // The dropped effect is what the source was told, so it stays fixed through the whole drop.
            if (_final)
            {
                return;
            }

            EffectVersion++;

            _effect = value is DragEffects.Copy or DragEffects.Move or DragEffects.Link && (AllowedEffects & value) == value
                ? value
                : DragEffects.None;
        }
    }

    /// <summary>Returns the pointer position in <paramref name="control"/>'s local logical coordinates.</summary>
    /// <param name="control">The control whose coordinates are wanted, usually the one handling the event.</param>
    /// <returns>The position relative to the control's top-left corner.</returns>
    /// <exception cref="ArgumentException"><paramref name="control"/> is not attached to the event's window.</exception>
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

        var origin = control.WindowOrigin;
        return new PointF(WindowPosition.X - origin.X, WindowPosition.Y - origin.Y);
    }

    internal void Reset(
        DragData data,
        PointF windowPosition,
        DragEffects allowed,
        KeyModifiers modifiers,
        DragEffects effect,
        DragEffects suggested,
        long timestamp,
        bool final)
    {
        Handled = false;
        Data = data;
        WindowPosition = windowPosition;
        AllowedEffects = allowed;
        SuggestedEffect = !final && suggested is DragEffects.Copy or DragEffects.Move or DragEffects.Link
            && (allowed & suggested) == suggested
                ? suggested
                : DragEffects.None;
        Modifiers = modifiers;
        Timestamp = timestamp;
        _effect = effect;
        _final = final;
    }

    /// <summary>Gets how many times a handler chose an effect, the same value included, so the router knows who chose last.</summary>
    internal int EffectVersion { get; private set; }

    internal void SetDropData(DragData data) => Data = data;

    /// <summary>Lets go of the payload once every handler of the event completed.</summary>
    internal void ReleaseData() => Data = _noData;
}
