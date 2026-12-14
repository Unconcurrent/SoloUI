using SoloUI.Input;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Owns one seat's compiled keyboard state. The platform feeds compositor masks,
// not synthetic modifier transitions. All calls belong to that platform's UI thread.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class XkbKeyboard : IDisposable
{
    private const uint _textV1 = 1;
    private const uint _effectiveModifiers = 1 << 3;
    private readonly nint _context;
    private readonly nint _keymap;
    private readonly nint _state;
    private readonly nint _composeTable;
    private readonly nint _composeState;
    private byte[] _textBuffer = new byte[128];
    private char[] _pressText = new char[128];
    private bool _disposed;

    private XkbKeyboard(nint context, nint keymap, nint state, nint composeTable, nint composeState)
    {
        _context = context;
        _keymap = keymap;
        _state = state;
        _composeTable = composeTable;
        _composeState = composeState;
    }

    internal bool Shift => IsModifierActive("Shift\0"u8);

    internal bool Control => IsModifierActive("Control\0"u8);

    internal bool Alt => IsModifierActive("Mod1\0"u8);

    internal bool Logo => IsModifierActive("Mod4\0"u8);

    // Keymap bytes are copied/compiled by XKB before this returns. The caller may
    // therefore unmap and close the Wayland keymap FD immediately afterwards.
    internal static Result<XkbKeyboard, Exception> Create(ReadOnlySpan<byte> keymapText, string locale)
    {
        ArgumentException.ThrowIfNullOrEmpty(locale);
        if (locale.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("The compose locale cannot contain a NUL character.", nameof(locale));
        }

        if (!keymapText.IsEmpty && keymapText[^1] == 0)
        {
            keymapText = keymapText[..^1];
        }

        if (keymapText.IsEmpty)
        {
            return new(new InvalidDataException("The compositor supplied an empty keyboard map."));
        }

        return Compile(keymapText, locale);
    }

    internal void UpdateModifiers(uint depressed, uint latched, uint locked, uint group)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Wayland's single group value is the locked layout. The compositor
        // already combined depressed and latched layout contributions.
        // The return value is a changed-components bitmask, not an error code.
        _ = XkbNative.UpdateMask(_state, depressed, latched, locked, 0, 0, group);
    }

    internal uint GetSymbol(uint keycode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return XkbNative.GetKeySymbol(_state, keycode);
    }

    internal KeyTextStroke TextStroke(uint keycode, uint unshifted)
    {
        var locked = (IsModifierActive("Lock\0"u8, 1 << 2) ? KeyboardLocks.Caps : KeyboardLocks.None) |
            (IsModifierActive("NumLock\0"u8, 1 << 2) ? KeyboardLocks.Num : KeyboardLocks.None);
        uint shifted = GetLevelSymbol(keycode, 1);
        return new((int)XkbNative.GetCharacter(unshifted), (int)XkbNative.GetCharacter(shifted), locked);
    }

    internal uint GetUnshiftedSymbol(uint keycode) => GetLevelSymbol(keycode, 0);

    private uint GetLevelSymbol(uint keycode, uint level)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint layout = XkbNative.GetKeyLayout(_state, keycode);
        uint* symbols = null;
        return layout != uint.MaxValue && XkbNative.GetSymbolsByLevel(_keymap, keycode, layout, level, &symbols) == 1
            ? symbols[0] : 0;
    }

    internal bool CanRepeat(uint keycode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return XkbNative.KeyRepeats(_keymap, keycode) != 0;
    }

    // This borrowed text stays valid only until the next call. Copy it into
    // the core's ordered input payload before returning from a native callback.
    // Call for presses/repeats only, and never while text-input-v3 owns commits.
    internal ReadOnlySpan<char> GetPressText(uint keycode, out bool composition)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool composed = false;
        composition = false;
        if (_composeState != 0)
        {
            int feedResult = XkbComposeNative.Feed(_composeState, GetSymbol(keycode));
            int status = feedResult == 1 ? XkbComposeNative.GetStatus(_composeState) : 0;
            composition = status != 0;
            if (status == 1)
            {
                return [];
            }

            if (status == 3)
            {
                // Follow the traditional X11 cancellation policy: swallow the
                // cancelling key, rather than replaying a partial compose sequence.
                XkbComposeNative.Reset(_composeState);
                return [];
            }

            composed = status == 2;
        }

        int length = ReadText(keycode, composed);
        if (length >= _textBuffer.Length)
        {
            Array.Resize(ref _textBuffer, checked(length + 1));
            length = ReadText(keycode, composed);
        }

        if (composed)
        {
            XkbComposeNative.Reset(_composeState);
        }

        if (length > _pressText.Length) { Array.Resize(ref _pressText, length); }
        int written = Encoding.UTF8.GetChars(_textBuffer.AsSpan(0, length), _pressText);
        var text = _pressText.AsSpan(0, written);
        foreach (char value in text)
        {
            // Return, Tab and other control keys already reach the routed key handlers.
            if (char.IsControl(value)) { return []; }
        }

        return text;
    }

    internal void ResetComposition()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_composeState != 0)
        {
            XkbComposeNative.Reset(_composeState);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Release(_context, _keymap, _state, _composeTable, _composeState);
        }
    }

    private bool IsModifierActive(ReadOnlySpan<byte> name, uint components = _effectiveModifiers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        fixed (byte* pointer = name)
        {
            return XkbNative.IsModifierActive(_state, pointer, components) > 0;
        }
    }

    private int ReadText(uint keycode, bool composed)
    {
        fixed (byte* pointer = _textBuffer)
        {
            return composed
                ? XkbComposeNative.GetText(_composeState, pointer, (nuint)_textBuffer.Length)
                : XkbNative.GetKeyText(_state, keycode, pointer, (nuint)_textBuffer.Length);
        }
    }

    private static Result<XkbKeyboard, Exception> Compile(ReadOnlySpan<byte> text, string locale)
    {
        nint context = 0;
        nint keymap = 0;
        nint state = 0;
        nint composeTable = 0;
        nint composeState = 0;
        bool transferred = false;
        try
        {
            context = XkbNative.CreateContext(0);
            if (context == 0)
            {
                return new(new XkbInitializationException("XKB could not create the keyboard context."));
            }

            fixed (byte* pointer = text)
            {
                keymap = XkbNative.CreateKeymap(context, pointer, (nuint)text.Length, _textV1, 0);
            }

            if (keymap == 0)
            {
                return new(new InvalidDataException("XKB could not compile the compositor keyboard map."));
            }

            state = XkbNative.CreateState(keymap);
            if (state == 0)
            {
                return new(new XkbInitializationException("XKB could not create the keyboard state."));
            }

            var composed = CreateCompose(context, locale, out composeTable, out composeState);
            if (!composed.IsSuccess) { return new(composed.Error); }

            var keyboard = new XkbKeyboard(context, keymap, state, composeTable, composeState);
            transferred = true;
            return new(keyboard);
        }
        catch (DllNotFoundException error)
        {
            return new(error);
        }
        catch (EntryPointNotFoundException error)
        {
            return new(error);
        }
        finally
        {
            if (!transferred)
            {
                Release(context, keymap, state, composeTable, composeState);
            }
        }
    }

    private static Result<Exception> CreateCompose(nint context, string locale, out nint table, out nint state)
    {
        byte[] localeText = Encoding.UTF8.GetBytes(locale + '\0');
        fixed (byte* pointer = localeText)
        {
            table = XkbComposeNative.CreateTable(context, pointer, 0);
        }

        // A locale may have no Compose file. Basic keyboard text still works.
        state = table == 0 ? 0 : XkbComposeNative.CreateState(table, 0);
        return table != 0 && state == 0
            ? new(new XkbInitializationException("XKB could not create the compose state.")) : default;
    }

    private static void Release(nint context, nint keymap, nint state, nint composeTable, nint composeState)
    {
        if (composeState != 0)
        {
            XkbComposeNative.ReleaseState(composeState);
        }

        if (composeTable != 0)
        {
            XkbComposeNative.ReleaseTable(composeTable);
        }

        if (state != 0)
        {
            XkbNative.ReleaseState(state);
        }

        if (keymap != 0)
        {
            XkbNative.ReleaseKeymap(keymap);
        }

        if (context != 0)
        {
            XkbNative.ReleaseContext(context);
        }
    }
}
