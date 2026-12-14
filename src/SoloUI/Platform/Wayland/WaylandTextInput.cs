using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandTextInput : IWaylandEvents, IDisposable
{
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _proxy;
    private readonly WaylandTextHistory _history = new();
    private char[] _committed = new char[4096];
    private char[] _composition = new char[4096];
    private int _committedLength;
    private int _compositionLength;
    private int _compositionStart;
    private int _compositionEnd;
    private uint _deleteBefore;
    private uint _deleteAfter;
    private uint _serial;
    private nint _focus;
    private TextInputState _sent;
    private bool _hasSent;
    private bool _enabled;
    private bool _pending;
    private bool _hasComposition;
    private bool _surroundingSupported;

    internal WaylandTextInput(WaylandConnection connection, WaylandSeatContext context)
    {
        _context = context;
        _proxy = new(connection, this);
    }

    internal PlatformException? Failure { get; private set; }

    internal void Initialize(WaylandProxy manager, WaylandProtocols protocols)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        arguments[1].Pointer = _context.Seat.Handle;
        nint handle = manager.Create((uint)ZwpTextInputManagerV3Request.GetTextInput,
            protocols.ZwpTextInputV3, arguments, 1);
        if (handle == 0)
        {
            Failure = new PlatformException("Wayland could not create the input-method connection.");
            return;
        }

        _proxy.Bind(handle);
    }

    internal void Update(WaylandInputSurface surface)
    {
        if (!_proxy.IsBound || surface.Handle != _focus)
        {
            return;
        }

        ref readonly var input = ref surface.TextInput;
        var state = input.State;
        if (_hasSent && state == _sent)
        {
            return;
        }

        if (!state.Enabled)
        {
            Disable(state);
            return;
        }

        if (_enabled && _surroundingSupported && !input.HasSurrounding)
        {
            Disable(state with { Enabled = false });
        }

        if (!_enabled)
        {
            _proxy.Send((uint)ZwpTextInputV3Request.Enable, []);
            _enabled = true;
        }

        SendState(input);
        _sent = state;
        _hasSent = true;
        _surroundingSupported = input.HasSurrounding;
    }

    internal void ForgetSurface(nint surface)
    {
        if (_focus == surface)
        {
            EndFocus();
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        switch ((ZwpTextInputV3Event)opcode)
        {
            case ZwpTextInputV3Event.Enter:
                EndFocus(notify: true);
                _focus = arguments[0].Pointer;
                if (_context.Surfaces.TryGetValue(_focus, out var surface))
                {
                    Update(surface);
                }

                break;
            case ZwpTextInputV3Event.Leave:
                if (_focus == arguments[0].Pointer)
                {
                    EndFocus(notify: true);
                }

                break;
            case ZwpTextInputV3Event.CommitString:
                _committedLength = Decode(arguments[0].Pointer, ref _committed);
                _pending = true;
                break;
            case ZwpTextInputV3Event.PreeditString:
                ReadComposition(arguments[0].Pointer, arguments[1].Signed, arguments[2].Signed);
                break;
            case ZwpTextInputV3Event.DeleteSurroundingText:
                _deleteBefore = arguments[0].Unsigned;
                _deleteAfter = arguments[1].Unsigned;
                _pending = true;
                break;
            case ZwpTextInputV3Event.Done:
                Complete(arguments[0].Unsigned);
                break;
        }
    }

    private void Complete(uint serial)
    {
        if ((_pending || _hasComposition) && _enabled
            && _context.Surfaces.TryGetValue(_focus, out var surface) && surface.TextInput.State.Enabled
            && _history.TryRead(serial, _deleteBefore, _deleteAfter, out int revision, out int before, out int after))
        {
            var change = new TextInputChange(before, after, _compositionStart, _compositionEnd, revision);
            surface.Events.TextInput(change, _committed.AsSpan(0, _committedLength), _composition.AsSpan(0, _compositionLength));
            _hasComposition = _compositionLength != 0;
        }

        ClearPending();
    }

    private void ReadComposition(nint text, int begin, int end)
    {
        var bytes = Bytes(text);
        _compositionLength = Decode(text, ref _composition);
        _compositionStart = Utf16Offset(bytes, begin);
        _compositionEnd = Utf16Offset(bytes, end);
        _pending = true;
    }

    private static int Decode(nint text, ref char[] buffer)
    {
        var bytes = Bytes(text);
        int count = Encoding.UTF8.GetCharCount(bytes);
        if (count > buffer.Length)
        {
            Array.Resize(ref buffer, Math.Max(count, buffer.Length * 2));
        }

        return Encoding.UTF8.GetChars(bytes, buffer);
    }

    private static ReadOnlySpan<byte> Bytes(nint text) => text == 0 ? []
        : MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)text);

    private static int Utf16Offset(ReadOnlySpan<byte> text, int offset)
    {
        int count = Math.Clamp(offset, 0, text.Length);
        while (count > 0 && count < text.Length && (text[count] & 0xc0) == 0x80)
        {
            count--;
        }

        return Encoding.UTF8.GetCharCount(text[..count]);
    }

    private void ClearPending()
    {
        _committedLength = 0;
        _compositionLength = 0;
        _compositionStart = 0;
        _compositionEnd = 0;
        _deleteBefore = 0;
        _deleteAfter = 0;
        _pending = false;
    }

    private void EndFocus(bool notify = false)
    {
        if (_context.Surfaces.TryGetValue(_focus, out var surface))
        {
            if (notify && _hasComposition && surface.TextInput.State.Enabled)
            {
                var change = new TextInputChange(0, 0, 0, 0, surface.TextInput.State.Revision);
                surface.Events.TextInput(change, [], []);
            }
        }

        if (_enabled && _proxy.IsBound)
        {
            Disable(_sent with { Enabled = false });
        }

        _focus = 0;
        _enabled = false;
        _hasSent = false;
        _hasComposition = false;
        _surroundingSupported = false;
        _sent = default;
        _history.Clear();
        ClearPending();
    }

    public void Dispose()
    {
        EndFocus();
        _proxy.Destroy((uint)ZwpTextInputV3Request.Destroy);
        _proxy.Dispose();
    }
}
