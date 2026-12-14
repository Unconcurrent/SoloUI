using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Ime
{
    private static readonly UTF8Encoding _utf8 = new(false, true);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOpened(nint im, nint data) => WithClient(im, data, static owner => owner.RequestStyles());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnStyles(nint im, X11ImeValueReply* reply, nint data) =>
        WithClient(im, data, owner => owner.ApplyStyles(reply));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnContext(nint im, ushort ic, nint data) => WithClient(im, data, owner => owner.AcceptContext(ic));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnContextRetired(nint im, ushort ic, nint data) => WithClient(im, data, owner =>
    {
        if (owner._retiring == ic)
        {
            owner._retiring = 0;
            owner.CompleteRequest();
        }
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDisconnect(nint im, nint data) => WithClient(im, data, static owner => owner.EndConfiguredInput());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnForward(nint im, ushort ic, X11ImeCoreKey* key, nint data) => WithClient(im, data, owner =>
    {
        if (key != null && owner.ValidContext(ic) is { } context && (key->Kind & 0x7f) is 2 or 3)
        {
            var eventStamp = new X11ImeKeyStamp(key->Sequence, key->KeyCode, (key->Kind & 0x7f) == 2, key->Time, key->Window);
            int revision = context.Delivery.Revision;
            if (owner._keys.TryReturn(eventStamp, revision, out var input, out var modifiers, context.Delivery))
            {
                owner._platform.ResumeImeKey(context.Surface, input, key->KeyCode, modifiers, revision,
                    fallback: false, context.Delivery);
            }
        }
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCommit(nint im, ushort ic, uint flags, byte* text, uint length, nint symbols, nuint symbolCount, nint data) =>
        WithClient(im, data, owner =>
        {
            if (owner.ValidContext(ic) is { } context && (flags & 2) != 0 && owner.Decode(text, length) is { } committed)
            {
                owner.Publish(context, committed, string.Empty, 0);
            }
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPreeditDraw(nint im, ushort ic, X11ImeDraw* draw, nint data) =>
        WithClient(im, data, owner =>
        {
            if (draw == null || (owner._style & X11ImeProtocol.PreeditCallbacks) == 0 || owner.ValidContext(ic) is not { } context)
            {
                return;
            }

            string? replacement = owner.Decode((byte*)draw->Text, draw->TextLength);
            if (replacement is not null && X11ImeProtocol.TryReplacePreedit(context.Composition, draw->ReplacedAt,
                draw->ReplacedLength, replacement, draw->Caret, out var composition, out int cursor))
            {
                owner.Publish(context, null, composition, cursor);
            }
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPreeditCaret(nint im, ushort ic, X11ImeCaret* caret, nint data) =>
        WithClient(im, data, owner =>
        {
            if (caret != null && caret->Direction == 10 && owner.ValidContext(ic) is { } context &&
                X11ImeProtocol.TryCharacterOffset(context.Composition, caret->Position, out int cursor))
            {
                owner.Publish(context, null, context.Composition, cursor);
            }
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPreeditDone(nint im, ushort ic, nint data) => WithClient(im, data, owner =>
    {
        if (owner.ValidContext(ic) is { Composition.Length: > 0 } context) { owner.Publish(context, null, string.Empty, 0); }
    });

    private static void WithClient(nint im, nint data, Action<X11Ime> action)
    {
        if (data == 0 || GCHandle.FromIntPtr(data).Target is not X11Ime owner || owner._disposed || owner._client != im)
        {
            return;
        }
        try { action(owner); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { owner._faulted = true; }
    }

    private ImeContext? ValidContext(ushort id) =>
        _context is { } context && context.Id == id && Current(context)
            ? context : null;

    private void Publish(ImeContext context, string? committed, string composition, int cursor)
    {
        context.Composition = composition;
        context.Cursor = cursor;
        _platform.PublishIme(context.Surface, context.Delivery, committed.AsSpan(), composition, cursor);
    }

    private string? Decode(byte* source, nuint length)
    {
        if (length == 0) { return string.Empty; }
        if (source == null || length > 65536) { return null; }
        if (X11ImeNative.Encoding(_client) == 1) { return _utf8.GetString(new ReadOnlySpan<byte>(source, (int)length)); }

        byte* converted = X11ImeNative.ConvertCompoundText(source, length, out nuint utf8Length);
        if (converted == null) { return null; }
        try { return utf8Length <= 65536 ? _utf8.GetString(new ReadOnlySpan<byte>(converted, (int)utf8Length)) : null; }
        finally { XcbNative.Free((nint)converted); }
    }
}
