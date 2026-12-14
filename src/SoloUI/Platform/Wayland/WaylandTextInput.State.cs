namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandTextInput
{
    private void SendState(in WaylandSurfaceText input)
    {
        if (input.HasSurrounding)
        {
            fixed (byte* text = input.NullTerminatedText)
            {
                Span<WaylandArgument> surrounding = stackalloc WaylandArgument[3];
                surrounding[0].Pointer = (nint)text;
                surrounding[1].Signed = input.CaretByte;
                surrounding[2].Signed = input.AnchorByte;
                _proxy.Send((uint)ZwpTextInputV3Request.SetSurroundingText, surrounding);
            }
        }

        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        bool password = input.State.Purpose == TextInputPurpose.Password;
        arguments[0].Unsigned = password ? 64u | 128u : 0u;
        arguments[1].Unsigned = password ? 8u : 0u;
        _proxy.Send((uint)ZwpTextInputV3Request.SetContentType, arguments[..2]);
        arguments[0].Unsigned = 1; // Change from application state, not a guessed key event.
        _proxy.Send((uint)ZwpTextInputV3Request.SetTextChangeCause, arguments[..1]);
        var rectangle = input.State.CaretBounds;
        int left = Floor(rectangle.Left);
        int top = Floor(rectangle.Top);
        int right = Ceiling(rectangle.Right);
        int bottom = Ceiling(rectangle.Bottom);
        arguments[0].Signed = left;
        arguments[1].Signed = top;
        arguments[2].Signed = (int)Math.Clamp((long)right - left, 1, int.MaxValue);
        arguments[3].Signed = (int)Math.Clamp((long)bottom - top, 1, int.MaxValue);
        _proxy.Send((uint)ZwpTextInputV3Request.SetCursorRectangle, arguments);
        Commit(input);
    }

    private void Disable(in TextInputState state)
    {
        if (_enabled)
        {
            _proxy.Send((uint)ZwpTextInputV3Request.Disable, []);
            Commit(default);
        }

        _enabled = false;
        _hasComposition = false;
        _surroundingSupported = false;
        _hasSent = true;
        _sent = state;
        ClearPending();
    }

    private void Commit(in WaylandSurfaceText input)
    {
        uint serial = unchecked(_serial + 1);
        _history.Record(serial, input);
        _proxy.Send((uint)ZwpTextInputV3Request.Commit, []);
        _serial = serial;
    }

    private static int Floor(float value) => (int)Math.Clamp(Math.Floor(value), int.MinValue, int.MaxValue);

    private static int Ceiling(float value) => (int)Math.Clamp(Math.Ceiling(value), int.MinValue, int.MaxValue);
}
