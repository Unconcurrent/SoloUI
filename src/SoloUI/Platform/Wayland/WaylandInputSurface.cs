using System.Drawing;

namespace SoloUI.Platform.Wayland;

// Native seat lookup for both windows and popups. The framework retains all
// routing, focus and text ownership; this is its last bounded input snapshot.
internal sealed class WaylandInputSurface(nint handle, ISurfaceEvents events)
{
    private WaylandSurfaceText _textInput;

    internal nint Handle { get; } = handle;

    internal bool IsRegistered(IReadOnlyDictionary<nint, WaylandInputSurface> surfaces) =>
        surfaces.TryGetValue(Handle, out var current) && ReferenceEquals(current, this);

    internal bool Unregister(Dictionary<nint, WaylandInputSurface> surfaces) =>
        IsRegistered(surfaces) && surfaces.Remove(Handle);

    internal ISurfaceEvents Events { get; } = events;

    internal ref readonly WaylandSurfaceText TextInput => ref _textInput;

    internal void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding) => _textInput.Set(state, surrounding);

    internal void MoveTextInputTo(WaylandInputSurface replacement)
    {
        replacement._textInput = _textInput;
        _textInput = default;
    }

    internal WaylandPopup? Popup { get; set; }

    internal (nint Owner, InputOrigin Press) PopupOpeningPress { get; set; }

    internal PointF? PopupPositionInParent { get; set; }
}
