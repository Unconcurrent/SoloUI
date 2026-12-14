using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandKeyboard : IWaylandEvents, IDisposable
{
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _proxy;
    private readonly WaylandKeyRepeat _repeat;
    private readonly string _locale;
    private XkbKeyboard? _keyboard;

    internal WaylandKeyboard(WaylandConnection connection, WaylandSeatContext context, string locale)
    {
        _context = context;
        _locale = locale;
        _proxy = new WaylandProxy(connection, this);
        _repeat = new WaylandKeyRepeat(context.Time);
        // Older keyboards without repeat_info have no compositor preference.
        // Modern negotiated versions replace this before the first key event.
        _repeat.Configure(25, 600);
    }

    internal WaylandProxy Proxy => _proxy;

    internal nint Focus { get; private set; }

    internal long Deadline => _repeat.Deadline;

    internal PlatformException? Failure { get; private set; }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        switch ((WlKeyboardEvent)opcode)
        {
            case WlKeyboardEvent.Keymap:
                ReplaceKeymap(arguments[0].Unsigned, arguments[1].Signed, arguments[2].Unsigned);
                break;
            case WlKeyboardEvent.Enter:
                Reset();
                Focus = arguments[1].Pointer;
                // The keys array establishes held state, not new presses. The
                // required following modifiers event supplies authoritative masks.
                break;
            case WlKeyboardEvent.Leave:
                if (Focus == arguments[1].Pointer)
                {
                    Reset();
                }

                break;
            case WlKeyboardEvent.Key:
                Key(arguments[0].Unsigned, arguments[2].Unsigned, arguments[3].Unsigned != 0, repeated: false,
                    _context.EventClock.Timestamp(arguments[1].Unsigned));
                break;
            case WlKeyboardEvent.Modifiers:
                Modifiers(arguments[1].Unsigned, arguments[2].Unsigned, arguments[3].Unsigned, arguments[4].Unsigned);
                break;
            case WlKeyboardEvent.RepeatInfo:
                _repeat.Configure(arguments[0].Signed, arguments[1].Signed);
                break;
        }
    }

    // Called from Wait after dispatching native releases, so a release already
    // available at the deadline cancels the repeat before it can be emitted.
    internal void EmitRepeat()
    {
        if (_repeat.TryTake(out uint code))
        {
            Key(serial: 0, code, pressed: true, repeated: true, _context.Time.GetTimestamp());
        }
    }

    internal void ForgetSurface(nint surface)
    {
        if (Focus == surface)
        {
            Reset();
        }
    }

    internal void ResetTextComposition(nint surface)
    {
        if (Focus == surface)
        {
            _keyboard?.ResetComposition();
        }
    }

    internal void Reset()
    {
        if (Focus != 0)
        {
            _context.ForgetClipboardInput();
        }

        Focus = 0;
        _repeat.Cancel();
        _keyboard?.ResetComposition();
        _keyboard?.UpdateModifiers(0, 0, 0, 0);
        _context.Modifiers = KeyModifiers.None;
    }

    public void Dispose()
    {
        Reset();
        if (_proxy.Version >= 3)
        {
            _proxy.Destroy((uint)WlKeyboardRequest.Release);
        }

        _proxy.Dispose();
        _keyboard?.Dispose();
        _keyboard = null;
    }

    private void ReplaceKeymap(uint format, int descriptor, uint length)
    {
        _repeat.Cancel();
        _keyboard?.Dispose();
        _keyboard = null;
        _context.Modifiers = KeyModifiers.None;
        var created = WaylandKeymap.Compile(format, descriptor, length, _locale);
        if (created.IsSuccess)
        {
            _keyboard = created.Value;
        }
        else
        {
            Failure ??= new PlatformException("The compositor keyboard map could not be loaded.", created.Error);
        }
    }

    private void Key(uint serial, uint code, bool pressed, bool repeated, long timestamp)
    {
        if (code > uint.MaxValue - 8 || !_context.Surfaces.TryGetValue(Focus, out WaylandInputSurface? surface))
        {
            return;
        }

        if (!repeated)
        {
            if (pressed) { _context.FingerScroll.Interrupt(); }
            _context.NoteClipboardInput(serial);
        }

        uint xkbCode = code + 8;
        uint symbol = _keyboard?.GetSymbol(xkbCode) ?? 0;
        uint unshifted = _keyboard?.GetUnshiftedSymbol(xkbCode) ?? 0;
        uint character = unshifted == 0 ? 0 : XkbNative.GetCharacter(unshifted);
        var origin = repeated ? InputOrigin.None : _context.Origins.Add(Focus, _context.Seat.Handle, serial,
            WaylandInputAuthority.Popup | WaylandInputAuthority.SystemMenu | WaylandInputAuthority.Activation);
        bool composition = false;
        var text = pressed ? GetPressText(surface, xkbCode, out composition) : [];
        var stroke = (_keyboard?.TextStroke(xkbCode, unshifted) ?? default) with
        {
            NativeCode = xkbCode,
            NativeSymbol = symbol,
            NativeComposition = composition,
        };
        var input = new KeyInput(pressed, LinuxKeyMap.Logical(symbol, unshifted, character, code), LinuxKeyMap.Physical(code),
            _context.Modifiers, repeated, timestamp, origin, stroke);
        surface.Events.Key(input, text);
        if (!pressed)
        {
            _repeat.Released(code);
        }
        else if (!repeated && _keyboard?.CanRepeat(xkbCode) == true)
        {
            _repeat.Pressed(code, repeatable: true);
        }
    }

    // A wl_keyboard event delivered to the application was not consumed by
    // the input method. Merely enabling text-input-v3 does not replace this
    // ordinary XKB/compose path when no IME handles the physical key.
    private ReadOnlySpan<char> GetPressText(WaylandInputSurface surface, uint xkbCode, out bool composition)
    {
        composition = false;
        if (_keyboard is null || !surface.TextInput.State.Enabled
            || (_context.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            return [];
        }

        return _keyboard.GetPressText(xkbCode, out composition);
    }

    private void Modifiers(uint depressed, uint latched, uint locked, uint group)
    {
        if (_keyboard is not null)
        {
            _keyboard.UpdateModifiers(depressed, latched, locked, group);
            _context.Modifiers = (_keyboard.Shift ? KeyModifiers.Shift : 0)
                | (_keyboard.Control ? KeyModifiers.Control : 0) | (_keyboard.Alt ? KeyModifiers.Alt : 0)
                | (_keyboard.Logo ? KeyModifiers.Meta : 0);
        }
    }

}
