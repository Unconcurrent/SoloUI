using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Keyboard(X11Connection connection, LinuxEventClock clock, string locale) : IDisposable
{
    private XkbKeyboard? _keyboard;
    private int _device;
    private bool _disposed;

    internal byte FirstEvent { get; private set; }

    internal X11KeyboardModifiers CurrentModifiers { get; private set; }

    internal KeyModifiers Modifiers { get; private set; }

    internal Result<PlatformException> Start()
    {
        try
        {
            if (XkbX11Native.Setup(connection.Handle, 1, 0, 0, out _, out _, out byte firstEvent, out _) == 0)
            {
                return new(new PlatformException("The X11 display does not offer the XKB extension."));
            }

            FirstEvent = firstEvent;
            _device = XkbX11Native.CoreKeyboard(connection.Handle);
            if (_device < 0)
            {
                return new(new PlatformException("The X11 display has no core keyboard device."));
            }

            var selected = connection.Check(XkbX11Native.SelectEvents(connection.Handle, checked((ushort)_device),
                7, 0, 7, 255, 255, null));
            return selected.IsSuccess ? Reload() : selected;
        }
        catch (DllNotFoundException error)
        {
            return new(new PlatformException("The X11 keyboard library is unavailable.", error));
        }
        catch (EntryPointNotFoundException error)
        {
            return new(new PlatformException("The X11 keyboard library is incompatible.", error));
        }
    }

    internal Result<PlatformException> StateEvent(nint nativeEvent)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte* data = (byte*)nativeEvent;
        if (data[8] != _device)
        {
            return default;
        }

        if (data[1] is 0 or 1)
        {
            return Reload();
        }

        if (data[1] == 2)
        {
            Apply(new(data[10], data[11], data[12],
                unchecked((uint)*(short*)(data + 14)), unchecked((uint)*(short*)(data + 16)), data[18]));
        }

        return default;
    }

    // XI2's modifier/group snapshot is the state before this key transition.
    // The server supplies repeat flags; never start another framework repeat.
    internal KeyInput Translate(nint nativeEvent, InputOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte* data = (byte*)nativeEvent;
        uint code = *(uint*)(data + 16);
        uint position = code >= 8 ? code - 8 : uint.MaxValue;
        PointerModifiers(nativeEvent);
        uint symbol = _keyboard?.GetSymbol(code) ?? 0;
        uint unshifted = _keyboard?.GetUnshiftedSymbol(code) ?? 0;
        uint character = unshifted == 0 ? 0 : XkbNative.GetCharacter(unshifted);
        var stroke = (_keyboard?.TextStroke(code, unshifted) ?? default) with { NativeCode = code, NativeSymbol = symbol };
        return new(*(ushort*)(data + 8) == 2, LinuxKeyMap.Logical(symbol, unshifted, character, position),
            LinuxKeyMap.Physical(position), Modifiers, (*(uint*)(data + 60) & 65536) != 0,
            clock.Timestamp(*(uint*)(data + 12)), origin, stroke);
    }

    internal void PointerModifiers(nint nativeEvent)
    {
        byte* data = (byte*)nativeEvent;
        Apply(new(*(uint*)(data + 64), *(uint*)(data + 68), *(uint*)(data + 72), data[80], data[81], data[82]));
    }

    internal ReadOnlySpan<char> PressText(uint code, out bool composition)
    {
        composition = false;
        return _keyboard is { } keyboard && (Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0
            ? keyboard.GetPressText(code, out composition) : [];
    }

    internal ReadOnlySpan<char> ReturnedText(uint code, X11KeyboardModifiers original, out bool composition)
    {
        var current = CurrentModifiers;
        Apply(original);
        try { return PressText(code, out composition); }
        finally { Apply(current); }
    }

    private void Apply(X11KeyboardModifiers modifiers)
    {
        CurrentModifiers = modifiers;
        _keyboard?.UpdateX11Modifiers(modifiers.Depressed, modifiers.Latched, modifiers.Locked,
            modifiers.Group, modifiers.LatchedGroup, modifiers.LockedGroup);
        UpdateModifiers();
    }

    internal void ResetComposition() => _keyboard?.ResetComposition();

    private Result<PlatformException> Reload()
    {
        var created = XkbKeyboard.CreateX11(connection.Handle, _device, locale);
        if (!created.IsSuccess)
        {
            return new(new PlatformException("The X11 keyboard map could not be loaded.", created.Error));
        }

        var previous = _keyboard;
        _keyboard = created.Value;
        previous?.Dispose();
        UpdateModifiers();
        return default;
    }

    private void UpdateModifiers()
    {
        Modifiers = _keyboard is { } keyboard
            ? (keyboard.Shift ? KeyModifiers.Shift : 0) | (keyboard.Control ? KeyModifiers.Control : 0)
                | (keyboard.Alt ? KeyModifiers.Alt : 0) | (keyboard.Logo ? KeyModifiers.Meta : 0)
            : KeyModifiers.None;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _keyboard?.Dispose();
            _keyboard = null;
        }
    }
}

internal readonly record struct X11KeyboardModifiers(uint Depressed, uint Latched, uint Locked,
    uint Group, uint LatchedGroup, uint LockedGroup);
