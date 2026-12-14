using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal sealed unsafe partial class WpeWebView
{
    private const string _inputOwner = "soloui-input-owner";
    private static nuint _inputType;
    private nint _inputMethod;
    private RectangleF _caret;
    private string _surrounding = string.Empty;
    private int _caretOffset;
    private int _selectionAnchor;
    private string _preedit = string.Empty;
    private uint _preeditCursor;
    private bool _editable;

    public TextInputRequest? TextInput => _editable && _focused && _inputMethod != 0 && _option is null
        ? new(_caret, _surrounding, _caretOffset, _selectionAnchor, WpeNative.InputPurpose(_inputMethod) == 6)
        : null;

    private void InitializeInputMethod()
    {
        if (_inputType == 0)
        {
            nuint parent = WpeNative.InputMethodType();
            WpeGObject.QueryType(parent, out var type);
            _inputType = WpeGObject.RegisterType(parent, "SoloUIWebKitInputMethod", type.ClassSize,
                (nint)(delegate* unmanaged<nint, nint, void>)&InitializeInputClass, type.InstanceSize, 0, 0);
        }
        _inputMethod = WpeGObject.New(_inputType, 0, null, null);
        WpeGObject.SetData(_inputMethod, _inputOwner, GCHandle.ToIntPtr(_callbacks));
        Connect(_inputMethod, "notify::input-purpose", (nint)(delegate* unmanaged<nint, nint, nint, void>)&InputPurposeChanged);
        WpeNative.SetInputMethod(_web, _inputMethod);
    }

    private void RetireInputMethod()
    {
        if (_inputMethod == 0) { return; }
        EndTextInput();
        WpeNative.SetInputMethod(_web, 0);
        WpeGObject.SetData(_inputMethod, _inputOwner, 0);
        Unref(ref _inputMethod);
    }

    public void ApplyTextInput(in TextInputEdit edit)
    {
        if (!_editable || !_focused || _inputMethod == 0) { return; }
        if (edit.KeyboardFallback && MatchesKeyText(edit.Committed))
        {
            _expectedKeyText = default;
            return;
        }
        _expectedKeyText = default;
        if (edit.DeleteBefore != 0 || edit.DeleteAfter != 0)
        {
            int start = Math.Max(0, Math.Min(_caretOffset, _selectionAnchor) - edit.DeleteBefore);
            int end = Math.Min(_surrounding.Length, Math.Max(_caretOffset, _selectionAnchor) + edit.DeleteAfter);
            WpeGObject.EmitDelete(_inputMethod, "delete-surrounding", start - _caretOffset, (uint)(end - start));
        }
        if (!edit.Committed.IsEmpty)
        {
            WpeGObject.EmitText(_inputMethod, "committed", edit.Committed.ToString());
            _preedit = string.Empty;
        }

        if (edit.Composition.IsEmpty) { EndTextInput(); }
        else
        {
            bool started = _preedit.Length == 0;
            _preedit = edit.Composition.ToString();
            _preeditCursor = (uint)Math.Clamp(edit.CompositionCursorStart, 0, _preedit.Length);
            if (started) { WpeGObject.Emit(_inputMethod, "preedit-started"); }
            WpeGObject.Emit(_inputMethod, "preedit-changed");
        }
    }

    private bool MatchesKeyText(ReadOnlySpan<char> text)
    {
        if (_expectedKeyText.Value == 0 || text.Length != _expectedKeyText.Utf16SequenceLength) { return false; }
        return Rune.DecodeFromUtf16(text, out var rune, out _) == System.Buffers.OperationStatus.Done && rune == _expectedKeyText;
    }

    public void EndTextInput()
    {
        _expectedKeyText = default;
        if (_preedit.Length == 0 || _inputMethod == 0) { return; }
        _preedit = string.Empty;
        _preeditCursor = 0;
        WpeGObject.Emit(_inputMethod, "preedit-finished");
    }

    private void PublishEditableSnapshot()
    {
        // WebKit supplies caret and surroundings only for its active editable element. These can arrive before it
        // enters the input context, for example when pointer focus and the first editor-state update share a turn.
        bool restart = _focused && !_editable;
        _editable |= _focused;
        RefreshInput(restart);
    }

    private void RefreshInput(bool restart)
    {
        long attachment = _placement.Attachment;
        Queue(() => site.RefreshTextInput(attachment, restart));
    }

    private static WpeWebView? InputOwner(nint context)
    {
        nint handle = WpeGObject.GetData(context, _inputOwner);
        return handle == 0 ? null : Owner(handle);
    }

    // WebKitInputMethodContextClass extends GObjectClass with five signal slots and eight public virtual slots.
    // Query the native GLib parent size so the offsets do not assume a processor word size.
    [UnmanagedCallersOnly]
    private static void InitializeInputClass(nint instance, nint data)
    {
        WpeGObject.QueryType(WpeGObject.TypeFromName("GObject"), out var parent);
        var slots = (nint*)((byte*)instance + parent.ClassSize);
        slots[6] = (nint)(delegate* unmanaged<nint, nint*, nint*, uint*, void>)&GetPreedit;
        slots[8] = (nint)(delegate* unmanaged<nint, void>)&EditableFocusIn;
        slots[9] = (nint)(delegate* unmanaged<nint, void>)&EditableFocusOut;
        slots[10] = (nint)(delegate* unmanaged<nint, int, int, int, int, void>)&SetCaret;
        slots[11] = (nint)(delegate* unmanaged<nint, byte*, uint, uint, uint, void>)&SetSurrounding;
        slots[12] = (nint)(delegate* unmanaged<nint, void>)&ResetPreedit;
    }

    [UnmanagedCallersOnly]
    private static void GetPreedit(nint context, nint* text, nint* underlines, uint* cursor)
    {
        var owner = InputOwner(context);
        *underlines = 0;
        *cursor = owner?._preeditCursor ?? 0;
        *text = WpeGObject.Duplicate(owner?._preedit ?? string.Empty);
    }

    [UnmanagedCallersOnly]
    private static void EditableFocusIn(nint context) => UpdateEditable(context, true);

    [UnmanagedCallersOnly]
    private static void EditableFocusOut(nint context) => UpdateEditable(context, false);

    private static void UpdateEditable(nint context, bool editable)
    {
        if (InputOwner(context) is not { } owner) { return; }
        try
        {
            owner._editable = editable;
            if (!editable) { owner._surrounding = string.Empty; owner._caretOffset = owner._selectionAnchor = 0; }
            owner.RefreshInput(restart: true);
        }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void InputPurposeChanged(nint context, nint property, nint data)
    {
        var owner = Owner(data);
        try { owner.RefreshInput(restart: true); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void SetCaret(nint context, int x, int y, int width, int height)
    {
        if (InputOwner(context) is not { } owner) { return; }
        try { owner._caret = new(x, y, width, height); owner.PublishEditableSnapshot(); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void SetSurrounding(nint context, byte* text, uint length, uint cursor, uint selection)
    {
        if (InputOwner(context) is not { } owner) { return; }
        try
        {
            var utf8 = new ReadOnlySpan<byte>(text, checked((int)length));
            owner._surrounding = Encoding.UTF8.GetString(utf8);
            owner._caretOffset = Encoding.UTF8.GetCharCount(utf8[..(int)Math.Min(cursor, length)]);
            owner._selectionAnchor = Encoding.UTF8.GetCharCount(utf8[..(int)Math.Min(selection, length)]);
            owner.PublishEditableSnapshot();
        }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void ResetPreedit(nint context)
    {
        if (InputOwner(context) is not { } owner) { return; }
        owner._preedit = string.Empty;
        owner._preeditCursor = 0;
        owner._expectedKeyText = default;
    }
}
