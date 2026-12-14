using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal sealed unsafe partial class WpeWebView
{
    private const string _inputWorld = "SoloUI.WpeInput";
    private const string _tabExit = "tabExit";
    private const uint _cancelKeyMarker = 0x0100E001;
    private const uint _tabMarker = 0x0100E100;
    private const uint _tabSymbol = 0xff09;
    private long _keyIntent;
    private long _inputDocument;
    private uint _tabSequence;
    private TabIntent? _pendingTab;
    private const int _pointerResetCoordinate = -268435456;

    private readonly Dictionary<uint, KeyPress> _keys = [];
    private readonly Dictionary<uint, PointerPress> _buttons = [];
    private PointF? _pointer;
    private uint _buttonModifiers;
    private Rune _expectedKeyText;

    private readonly record struct TabIntent(uint Token, long KeyIntent, long Attachment, long Document, bool Backward);

    private readonly record struct KeyPress(uint Symbol, uint Modifiers, bool Suppressed);
    private readonly record struct PointerPress(int Source, uint Modifiers);

    private static uint EventTime => unchecked((uint)(WpeGObject.MonotonicMicroseconds() / 1000));

    public bool HandleKey(KeyEventArgs key, bool isDown)
    {
        uint code = key.TextKey.NativeCode;
        if (code == 0) { return false; }
        uint modifiers = Modifiers(key.Modifiers, key.TextKey.Locks);
        if (!isDown)
        {
            _expectedKeyText = default;
            if (!_keys.Remove(code, out var previous)) { return false; }
            if (!previous.Suppressed) { SendKey(code, previous.Symbol, modifiers, false); }
            return true;
        }

        _expectedKeyText = default;
        ++_keyIntent;
        _pendingTab = null;
        if (key.IsRepeat && !_keys.ContainsKey(code)) { return false; }
        // XKB reports Shift+Tab as ISO_Left_Tab, which WPE exposes to the DOM as Unidentified.
        uint symbol = key.Key == Key.Tab ? _tabSymbol : key.TextKey.NativeSymbol;
        if (HandleHostKey(key, code, symbol, modifiers)) { return true; }
        if (_editable && key.TextKey.NativeComposition) { return true; }
        if (symbol == 0) { return false; }
        if (key.Key == Key.Tab && key.Modifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            uint token = checked(++_tabSequence);
            _pendingTab = new(token, _keyIntent, _placement.Attachment, _inputDocument, key.Modifiers == KeyModifiers.Shift);
            SendTabMarker(token);
        }
        SendKey(code, symbol, modifiers, true);
        if ((key.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0 &&
            Rune.TryCreate((int)XkbNative.GetCharacter(symbol), out Rune rune) && !Rune.IsControl(rune))
        {
            _expectedKeyText = rune;
        }
        return true;
    }

    private bool HandleHostKey(KeyEventArgs key, uint code, uint symbol, uint modifiers)
    {
        if (key.IsRepeat && _keys[code].Suppressed && _option?.Showing is null) { return true; }
        if (!key.IsRepeat && key.Key != Key.None &&
            site.TryReservedShortcut(_placement.Attachment, key.Key, key.Modifiers, repeat: false))
        {
            _keys[code] = new(symbol, modifiers, true);
            return true;
        }
        if (_option?.Showing is { } choice)
        {
            if (key.Key == Key.Tab && key.Modifiers is KeyModifiers.None or KeyModifiers.Shift) { FinishOption(null); }
            else
            {
                if (!key.IsRepeat) { _keys[code] = new(symbol, modifiers, true); }
                choice.HandleKey(key);
                return true;
            }
        }
        if (!key.IsRepeat) { _keys[code] = new(symbol, modifiers, _editable && key.TextKey.NativeComposition); }
        return _keys[code].Suppressed;
    }

    public void CancelKeyGestures()
    {
        _expectedKeyText = default;
        ++_keyIntent;
        _pendingTab = null;
        foreach (var (code, press) in _keys)
        {
            if (press.Suppressed || press.Symbol == 0) { continue; }
            // Ordered native events mark the next release so WebKit retires it without button activation.
            SendKey(0, _cancelKeyMarker, 0, true);
            SendKey(code, press.Symbol, press.Modifiers, false);
        }
        _keys.Clear();
    }

    private void SendKey(uint code, uint symbol, uint modifiers, bool isDown)
    {
        const int keyboard = 2;
        if (symbol == 0) { return; }
        var kind = isDown ? WpeEventKind.KeyDown : WpeEventKind.KeyUp;
        Send(WpeNative.NewKeyEvent(kind, _view, keyboard, EventTime, modifiers, code, symbol));
    }

    private void SendTabMarker(uint token)
    {
        // Marker and Tab share the same ordered native event stream and focused frame.
        for (uint part = 0; part < 4; ++part)
        {
            uint octet = (token >> (24 - (int)part * 8)) & 255;
            SendKey(0, _tabMarker + part * 256 + octet, 0, true);
        }
    }

    public bool HandlePointer(PointerEventArgs pointer, WebViewPointerKind kind)
    {
        var position = Local(pointer.WindowPosition);
        if (kind == WebViewPointerKind.Down && _option is { } existing)
        {
            FinishOption(null);
            if (existing.Anchor.Contains(position)) { return true; }
        }
        int source = InputSource(pointer.DeviceKind);
        uint modifiers = Modifiers(pointer.Modifiers);
        uint button = ButtonNumber(pointer.Button);
        if (kind == WebViewPointerKind.Move)
        {
            if (_pointer is null) { SendMotion(WpeEventKind.PointerEnter, source, modifiers, position, default); }
            SendMotion(WpeEventKind.PointerMove, source, modifiers, position,
                _pointer is { } from ? new(position.X - from.X, position.Y - from.Y) : default);
        }
        else if (button != 0)
        {
            bool down = kind == WebViewPointerKind.Down;
            uint flag = 1u << ((int)button + 7);
            if (down)
            {
                _pendingTab = null;
                _buttonModifiers |= flag;
                _buttons[button] = new(source, modifiers);
            }
            else
            {
                if (!_buttons.Remove(button)) { return false; }
                _buttonModifiers &= ~flag;
            }
            var eventKind = down ? WpeEventKind.PointerDown : WpeEventKind.PointerUp;
            Send(WpeNative.NewButtonEvent(eventKind, _view, source, EventTime, modifiers | _buttonModifiers,
                button, position.X, position.Y, down ? (uint)pointer.ClickCount : 0));
        }
        else { return false; }
        _pointer = position;
        return true;
    }

    private void SendMotion(WpeEventKind type, int source, uint modifiers, PointF position, PointF delta) =>
        Send(WpeNative.NewMotionEvent(type, _view, source, EventTime, modifiers | _buttonModifiers,
            position.X, position.Y, delta.X, delta.Y));

    public void CancelPointerGesture()
    {
        if (_view == 0) { return; }
        // WPE has no mouse-cancel event. A press outside any document hit clears WebKit's
        // click target, including an explicit DOM pointer capture. Release outside to retire the native presses.
        var outside = new PointF(_pointerResetCoordinate, _pointerResetCoordinate);
        if (_pointer is not null) { SendMotion(WpeEventKind.PointerLeave, 0, 0, outside, default); }
        foreach (var (button, press) in _buttons)
        {
            Send(WpeNative.NewButtonEvent(WpeEventKind.PointerDown, _view, press.Source, EventTime,
                press.Modifiers | _buttonModifiers, button, outside.X, outside.Y, 0));
            _buttonModifiers &= ~(1u << ((int)button + 7));
            Send(WpeNative.NewButtonEvent(WpeEventKind.PointerUp, _view, press.Source, EventTime, press.Modifiers | _buttonModifiers,
                button, outside.X, outside.Y, 0));
        }
        _buttons.Clear();
        _pointer = null;
    }

    private unsafe bool InstallInputBridge()
    {
        // WebKit may retarget the out-of-view reset to a captured DOM element. Hide only that
        // native reset event from page handlers. The real admitted press and the settling up keep their usual route.
        const string source = """
            (() => {
                const ignoreReset = event => {
                    if (!event.isTrusted || event.screenX > -134217728 || event.screenY > -134217728) return;
                    event.preventDefault();
                    event.stopImmediatePropagation();
                };
                for (const type of ['mousedown', 'pointerdown', 'pointermove', 'mousemove'])
                    window.addEventListener(type, ignoreReset, { capture: true, passive: false });
                let cancelUp = false;
                let tabToken = 0, tabPart = 0;
                window.addEventListener('keydown', event => {
                    if (!event.isTrusted) return;
                    if (event.code === 'Unidentified') {
                        const code = event.key.codePointAt(0);
                        if (code === 0xE001) {
                            cancelUp = true;
                            tabPart = 0;
                            event.preventDefault();
                            event.stopImmediatePropagation();
                            return;
                        }
                        const index = code - 0xE100;
                        if (index >= 0 && index < 1024) {
                            const part = index >>> 8;
                            if (part === 0) { tabToken = 0; tabPart = 0; }
                            if (part === tabPart) { tabToken = tabToken * 256 + (index & 255); ++tabPart; }
                            event.preventDefault();
                            event.stopImmediatePropagation();
                            return;
                        }
                    }
                    cancelUp = false;
                    const token = tabPart === 4 ? tabToken : 0;
                    tabPart = 0;
                    if (!token || event.key !== 'Tab' || event.altKey || event.ctrlKey || event.metaKey) return;
                    const flags = (event.shiftKey ? 1 : 0) | (window === window.top ? 2 : 0);
                    setTimeout(() => {
                        if (!event.defaultPrevented && !document.hasFocus())
                            window.webkit.messageHandlers.tabExit.postMessage(token * 4 + flags);
                    }, 0);
                }, true);
                window.addEventListener('keyup', event => {
                    if (event.isTrusted && cancelUp) {
                        cancelUp = false;
                        event.preventDefault();
                        event.stopImmediatePropagation();
                    }
                }, true);
            })();
            """;
        const int allFrames = 0;
        const int documentStart = 0;
        nint manager = WpeNative.ContentManager(_web);
        if (WpeNative.RegisterInputMessage(manager, _tabExit, _inputWorld) == 0) { return false; }
        Connect(manager, "script-message-received::" + _tabExit, (nint)(delegate* unmanaged<nint, nint, nint, void>)&TabExit);
        nint script = WpeNative.NewUserScript(source, allFrames, documentStart, _inputWorld, 0, 0);
        try { WpeNative.AddUserScript(manager, script); }
        finally { WpeNative.UnrefUserScript(script); }
        return true;
    }

    [UnmanagedCallersOnly]
    private static void TabExit(nint manager, nint message, nint data)
    {
        var owner = Owner(data);
        try { owner.OnTabExit((long)WpeNative.ToDouble(message)); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    private void OnTabExit(long reply)
    {
        bool backward = (reply & 1) != 0;
        bool mainDocument = (reply & 2) != 0;
        if (_pendingTab is not { } intent || reply >> 2 != intent.Token || intent.Backward != backward ||
            !IsCurrentTab(intent)) { return; }
        _pendingTab = null;
        _ = site.Application.Posts.TryPost(new PostedWork(() => ResolveTabExit(intent, mainDocument)));
    }

    private void EnterPage(WebViewFocusDirection direction)
    {
        if (direction == WebViewFocusDirection.Programmatic) { return; }
        const uint tabCode = 23;
        uint modifiers = direction == WebViewFocusDirection.Backward ? 2u : 0;
        SendKey(tabCode, _tabSymbol, modifiers, true);
        SendKey(tabCode, _tabSymbol, modifiers, false);
    }

    public void PointerLeft()
    {
        if (_pointer is null) { return; }
        SendMotion(WpeEventKind.PointerLeave, 0, 0, new(-1, -1), default);
        _pointer = null;
        site.PublishCursor(_placement.Attachment, null);
    }

    public bool HandleWheel(WheelEventArgs wheel)
    {
        var position = Local(wheel.WindowPosition);
        int source = InputSource(wheel.DeviceKind);
        const double preciseMultiplier = 2.5;
        double divisor = wheel.IsPrecise ? preciseMultiplier : 1;
        Send(WpeNative.NewScrollEvent(_view, source, EventTime, Modifiers(wheel.Modifiers), -wheel.DeltaX / divisor,
            -wheel.DeltaY / divisor, wheel.IsPrecise ? 1 : 0, 0, position.X, position.Y));
        return true;
    }

    private PointF Local(PointF window) => new(window.X - _placement.Bounds.X, window.Y - _placement.Bounds.Y);

    private void Send(nint input)
    {
        if (input == 0) { return; }
        try { WpeNative.SendEvent(_view, input); }
        finally { WpeNative.ReleaseEvent(input); }
    }

    private static int InputSource(PointerDeviceKind kind) => kind switch
    {
        PointerDeviceKind.Trackpad => 4,
        _ => 0,
    };

    private static uint ButtonNumber(PointerButton button) => button switch
    {
        PointerButton.Left => 1,
        PointerButton.Middle => 2,
        PointerButton.Right => 3,
        PointerButton.Back => 4,
        PointerButton.Forward => 5,
        _ => 0,
    };

    private static uint Modifiers(KeyModifiers modifiers, KeyboardLocks locks = default) =>
        ((modifiers & KeyModifiers.Control) != 0 ? 1u : 0) |
        ((modifiers & KeyModifiers.Shift) != 0 ? 2u : 0) |
        ((modifiers & KeyModifiers.Alt) != 0 ? 4u : 0) |
        ((modifiers & KeyModifiers.Meta) != 0 ? 8u : 0) |
        ((locks & KeyboardLocks.Caps) != 0 ? 16u : 0);
}
