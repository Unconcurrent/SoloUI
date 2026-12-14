using System.Drawing;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    // State belongs to the managed recipient. IMM and its composition belong to the focused HWND.
    private RectangleF _imeCaret;
    private int _imeRevision;
    private WindowsImeSession<WindowsSurface> _ime;
    private char _highSurrogate;
    private int _surrogateRepeat;

    public void SetTextInput(in TextInputState state)
    {
        _imeCaret = state.CaretBounds;
        _imeRevision = state.Revision;
        var receiver = NativeKeyboardWindow;
        if (state.Enabled && state.Purpose != TextInputPurpose.Password)
        {
            receiver.BindIme(this);
        }
        else if (receiver._ime.Recipient == this)
        {
            receiver.BindIme(null);
        }
    }

    // IMM needs the caret and revision, so it can consume the borrowed publication without copying the text.
    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding) => SetTextInput(state);

    internal WindowsSurface NativeKeyboardWindow
    {
        get
        {
            var receiver = this;
            while (receiver is WindowsPopup && receiver.Owner is { } owner)
            {
                receiver = owner;
            }

            return receiver;
        }
    }

    private void DisposeTextInput()
    {
        _imeCaret = default;
        _imeRevision = 0;
        _highSurrogate = default;
        var receiver = NativeKeyboardWindow;
        if (receiver == this || receiver._ime.Recipient == this)
        {
            receiver.BindIme(null);
        }
    }

    internal void DisableInitialIme() => _ = Win32.ImmAssociateContextEx(Handle, 0, 0);

    private void BindIme(WindowsSurface? recipient)
    {
        if (_ime.Recipient != recipient)
        {
            // IMM can synchronously deliver messages while a composition is being cancelled or an HWND is re-associated.
            // Remove delivery authority before either call and publish the new recipient only after association succeeds.
            if (_ime.Detach() is not null)
            {
                CancelNativeComposition();
            }

            _ = Win32.ImmAssociateContextEx(Handle, 0, 0);
            if (recipient is not null && Win32.ImmAssociateContextEx(Handle, 0, 0x10u) != 0)
            {
                _ime.Attach(recipient);
            }
        }

        if (_ime.Recipient is { } current)
        {
            PositionCandidate(current);
        }
    }

    private void RetireNativeComposition()
    {
        if (_ime.EndComposition() is not null)
        {
            CancelNativeComposition();
        }
    }

    private void CancelNativeComposition()
    {
        var window = Handle;
        var context = Win32.ImmGetContext(window);
        if (context == 0)
        {
            return;
        }

        try
        {
            _ = Win32.ImmNotifyIME(context, 0x15, 4, 0);
        }
        finally
        {
            _ = Win32.ImmReleaseContext(window, context);
        }
    }

    private void PositionCandidate(WindowsSurface recipient)
    {
        var window = Handle;
        var context = Win32.ImmGetContext(window);
        if (context == 0)
        {
            return;
        }

        try
        {
            var bounds = recipient._imeCaret;
            var start = recipient.ScreenPoint(bounds.Location);
            var end = recipient.ScreenPoint(new PointF(bounds.Right, bounds.Bottom));
            if (Handle != window || _ime.Recipient != recipient || recipient.Handle == 0 ||
                Win32.ScreenToClient(window, ref start) == 0 || Win32.ScreenToClient(window, ref end) == 0)
            {
                return;
            }

            var candidate = new Win32.CandidateForm
            {
                Style = 0x80,
                Position = new Win32.Point { X = start.X, Y = end.Y },
                Exclude = new Win32.Rect { Left = start.X, Top = start.Y, Right = end.X, Bottom = end.Y },
            };
            _ = Win32.ImmSetCandidateWindow(context, in candidate);
        }
        finally
        {
            _ = Win32.ImmReleaseContext(window, context);
        }
    }

    private WindowsSurface? ImeRecipient => _nativeKeyboardActive && _ime.Recipient is { Handle: not 0 } recipient ? recipient : null;

    private bool HandleText(uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            case 0x0102: // WM_CHAR
                CommitCharacter((char)wParam, Math.Max(1, (int)lParam & 0xffff));
                return true;
            case 0x0109: // WM_UNICHAR
                if (wParam == 0xffff)
                {
                    result = 1;
                    return true;
                }

                _highSurrogate = default;
                if (wParam <= 0x10ffff && System.Text.Rune.TryCreate((int)wParam, out var rune))
                {
                    Span<char> scalar = stackalloc char[2];
                    var length = rune.EncodeToUtf16(scalar);
                    CommitOrdinary(scalar[..length], Math.Max(1, (int)lParam & 0xffff));
                }

                return true;
            case 0x010d: // WM_IME_STARTCOMPOSITION
                if (ImeRecipient is { } start)
                {
                    _ime.BeginComposition();
                    PositionCandidate(start);
                }

                return true;
            case 0x010e: // WM_IME_ENDCOMPOSITION
                EndCompositionMessage();
                return true;
            case 0x010f: // WM_IME_COMPOSITION
                if (lParam == 0)
                {
                    EndCompositionMessage();
                }
                else if (ImeRecipient is { } update && _ime.Composition == update)
                {
                    ReadComposition(update, (uint)lParam);
                }

                return true;
            case 0x0286: // WM_IME_CHAR; the matching result has already come through WM_IME_COMPOSITION.
                return true;
            case 0x0281: // WM_IME_SETCONTEXT
                result = Win32.DefWindowProc(Handle, message, wParam, lParam & unchecked((nint)~0x80000000u));
                return true;
            default:
                return false;
        }
    }

    private void EndCompositionMessage()
    {
        if (_ime.EndComposition() is { } end && ImeRecipient == end)
        {
            end.DeliverComposition(end._imeRevision, [], [], 0);
        }
    }

    private void CommitCharacter(char value, int repeat)
    {
        if (!_nativeKeyboardActive || char.IsControl(value))
        {
            _highSurrogate = default;
            return;
        }

        if (char.IsHighSurrogate(value))
        {
            _highSurrogate = value;
            _surrogateRepeat = repeat;
            return;
        }

        Span<char> text = stackalloc char[2];
        if (char.IsLowSurrogate(value))
        {
            if (_highSurrogate != default)
            {
                text[0] = _highSurrogate;
                text[1] = value;
                CommitOrdinary(text, Math.Min(_surrogateRepeat, repeat));
            }
        }
        else
        {
            text[0] = value;
            CommitOrdinary(text[..1], repeat);
        }

        _highSurrogate = default;
    }

    private void CommitOrdinary(ReadOnlySpan<char> scalar, int repeat)
    {
        if (!_nativeKeyboardActive)
        {
            return;
        }

        if (repeat == 1)
        {
            Events.KeyboardText(scalar);
            return;
        }

        var length = scalar.Length * repeat;
        Span<char> text = length <= 128 ? stackalloc char[length] : new char[length];
        for (var offset = 0; offset < length; offset += scalar.Length)
        {
            scalar.CopyTo(text[offset..]);
        }

        Events.KeyboardText(text);
    }

    private void DeliverComposition(int revision, ReadOnlySpan<char> result, ReadOnlySpan<char> preedit, int cursor) =>
        Events.KeyboardComposition(new TextInputChange(0, 0, cursor, cursor, revision), result, preedit);

    private void ReadComposition(WindowsSurface recipient, uint flags)
    {
        var revision = recipient._imeRevision;
        var window = Handle;
        var context = Win32.ImmGetContext(window);
        if (context == 0)
        {
            return;
        }

        try
        {
            var result = (flags & 0x800) != 0 ? Composition(context, 0x800) : [];
            var preedit = (flags & 0x1b8) != 0 ? Composition(context, 8) : [];
            var cursor = Math.Clamp(Win32.ImmGetCompositionString(context, 0x80, null, 0), 0, preedit.Length);
            if (ImeRecipient == recipient && _ime.Composition == recipient && recipient._imeRevision == revision)
            {
                recipient.DeliverComposition(revision, result, preedit, cursor);
            }
        }
        finally
        {
            _ = Win32.ImmReleaseContext(window, context);
        }
    }

    private static char[] Composition(nint context, uint part)
    {
        var length = Win32.ImmGetCompositionString(context, part, null, 0);
        if (length <= 0 || (length & 1) != 0)
        {
            return [];
        }

        var result = new char[length / 2];
        fixed (char* buffer = result)
        {
            return Win32.ImmGetCompositionString(context, part, buffer, (uint)length) == length ? result : [];
        }
    }
}
