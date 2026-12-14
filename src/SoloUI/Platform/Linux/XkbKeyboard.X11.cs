namespace SoloUI.Platform.Linux;

internal sealed unsafe partial class XkbKeyboard
{
    // The connection/device are borrowed. The returned keymap and state retain
    // no owned XCB resource; the keyboard owns only its xkbcommon objects.
    internal static Result<XkbKeyboard, Exception> CreateX11(nint connection, int device, string locale)
    {
        ArgumentException.ThrowIfNullOrEmpty(locale);
        if (locale.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("The compose locale cannot contain a NUL character.", nameof(locale));
        }

        nint context = 0;
        nint keymap = 0;
        nint state = 0;
        nint table = 0;
        nint compose = 0;
        bool transferred = false;
        try
        {
            context = XkbNative.CreateContext(0);
            if (context == 0)
            {
                return new(new XkbInitializationException("XKB could not create the keyboard context."));
            }

            keymap = XkbX11Native.CreateKeymap(context, connection, device, 0);
            if (keymap == 0)
            {
                return new(new XkbInitializationException("XKB could not read the X11 keyboard map."));
            }

            state = XkbX11Native.CreateState(keymap, connection, device);
            if (state == 0)
            {
                return new(new XkbInitializationException("XKB could not read the X11 keyboard state."));
            }

            var composed = CreateCompose(context, locale, out table, out compose);
            if (!composed.IsSuccess)
            {
                return new(composed.Error);
            }

            var keyboard = new XkbKeyboard(context, keymap, state, table, compose);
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
                Release(context, keymap, state, table, compose);
            }
        }
    }

    internal void UpdateX11Modifiers(uint depressed, uint latched, uint locked,
        uint depressedGroup, uint latchedGroup, uint lockedGroup)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = XkbNative.UpdateMask(_state, depressed, latched, locked, depressedGroup, latchedGroup, lockedGroup);
    }
}
