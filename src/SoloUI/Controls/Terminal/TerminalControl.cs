using System.Drawing;
using System.Text;
using SoloUI.Input;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls.Terminal;

/// <summary>Displays a terminal byte stream and routes keyboard, text, and pointer input to an optional transport.</summary>
public partial class TerminalControl : Control
{
    private readonly TerminalScreen _screen = new(80, 24);
    private readonly TerminalParser _parser;
    private readonly UIEvent<EventArgs> _bell;
    private readonly TerminalInput _input;
    private readonly TerminalBoxDrawing _boxDrawing = new();
    private readonly TerminalBrailleDrawing _brailleDrawing = new();
    private readonly TerminalAppearance _appearance;
    private readonly Color[] _palette;
    private readonly HashSet<Key> _terminalKeys = [];
    private PendingKey? _pendingKey;
    private ITerminalTransport? _transport;
    private bool _outputComplete;
    private string _fontFamily;
    private float _fontSize;
    private ReadingPosition? _positionAfterZoom;
    private readonly Font[] _fonts = new Font[4];
    private RectangleF _gridBounds;
    private int _paintRevision;
    private string _composition = "";
    internal TerminalScreen Screen => _screen;
    internal int MouseTrackingMode => _parser.MouseMode;

    /// <summary>Gets the ordinary control declarations for an unconnected terminal.</summary>
    public static new DesignTable<TerminalControl> DesignInfo { get; } =
        DesignTable.Extend<TerminalControl>(Control.DesignInfo, static () => new TerminalControl())
            .CodeOnly(nameof(Transport), "The terminal transport is supplied by application code.")
            .CodeOnly(nameof(LinkHandler), "The host resolves file paths and opens links.")
            .Event<EventArgs>(nameof(Bell), static (control, handler) => control.Bell += handler,
                static (control, handler) => control.Bell -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates a terminal control with the default appearance.</summary>
    public TerminalControl() : this(TerminalAppearance.Default) { }

    /// <summary>Creates a terminal control using the supplied appearance.</summary>
    public TerminalControl(TerminalAppearance appearance) : this(appearance, TerminalParser.AllKeyboardFlags) { }

    internal TerminalControl(TerminalAppearance appearance, int? keyboardFlagCeiling)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentException.ThrowIfNullOrWhiteSpace(appearance.FontFamily);
        if (!float.IsFinite(appearance.FontSize) || appearance.FontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(appearance), "Font size must be positive and finite.");
        }
        if (appearance.Palette is not { Count: 16 } palette)
        {
            throw new ArgumentException("The terminal palette must contain sixteen colors.", nameof(appearance));
        }
        _palette = palette.ToArray();
        _appearance = appearance;
        _fontFamily = appearance.FontFamily;
        _fontSize = appearance.FontSize;
        _parser = new TerminalParser(_screen, keyboardFlagCeiling);
        _bell = new(this);
        _parser.Bell = () => _bell.Raise(EventArgs.Empty);
        _parser.TitleChanged = ReadTitle;
        _parser.PointerCommand = ApplyPointerOsc;
        _parser.PointerReset = ResetPointers;
        _parser.ProgramStatusCommand = ReportProgramStatus;
        _parser.ProgramPrompt = EndProgramStatus;
        _parser.ShellActivity = ShellActivityChanged;
        _parser.ProgramReset = ResetProgramStatus;
        _parser.NotificationCommand = ReportNotice;
        _parser.ClipboardCommand = HandleClipboardCommand;
        _parser.ClipboardReset = ResetTerminalClipboard;
        _parser.ClipboardCancel = CancelTerminalClipboardWrite;
        _parser.ClipboardAvailable = SupportsTerminalClipboard;
        _parser.Reply = QueueReply;
        _parser.ColorCommand = ApplyColorOsc;
        _parser.ColorStackCommand = ApplyColorStack;
        _parser.SynchronizedOutputChanged = SynchronizedOutputChanged;
        UpdateFonts();
        _screen.AlternateChanged = SwitchBuffer;
        _input = new TerminalInput(this);
        Composition.Add(_input, CompositionLayer.Content);
        _selectionDrag = new SelectionDrag(this);
        Composition.Add(_selectionDrag, CompositionLayer.Content);
        AddPart(_historyBar, above: true);
        PointerEnter += (_, e) =>
        {
            UpdateLinkPointer(e.WindowPosition, e.Modifiers);
            return default;
        };
        PointerLeave += (_, _) =>
        {
            UpdateLinkPointer(null, KeyModifiers.None);
            return default;
        };
        _viewport = new Scroll(null, _historyBar, ViewportMoved);
        Composition.Add(_viewport, CompositionLayer.Content);
        Focusable = true;
        TabStop = true;
        BackColor = appearance.Background;
        ForeColor = appearance.Foreground;
    }

    /// <inheritdoc/>
    protected internal override bool PaintsOwnFocusIndicator => true;

    /// <summary>Occurs when the terminal receives a BEL control character.</summary>
    public event UIHandler<EventArgs>? Bell { add => _bell.Add(value); remove => _bell.Remove(value); }

    internal RectangleF GridBounds => _gridBounds;

    internal float CellWidth => _fontSize * 0.6f;
    internal float CellHeight => _fontSize * 1.35f;
    internal virtual bool FitWholeCells => false;
    internal virtual bool UseBlockCursor => false;
    internal string? ReportedTitle { get; private set; }
    internal bool HasReportedTitle { get; private set; }

    private void ReadTitle(string title)
    {
        ReportedTitle = string.IsNullOrWhiteSpace(title) ? null : title;
        HasReportedTitle |= ReportedTitle is not null;
        TerminalTitleChanged();
    }

    internal Action<string>? WorkingDirectoryChanged
    {
        set => _parser.WorkingDirectoryChanged = value;
    }

    private void RefreshPaint()
    {
        if (_refreshingOutput) { return; }
        _gridSnapshotValid = false;
        Set(ref _paintRevision, unchecked(_paintRevision + 1), Affects.Paint);
    }

    private void OnShellOutput()
    {
        if (_heldGrid is not null) { return; }
        if (_refreshingOutput) { return; }
        _refreshingOutput = true;
        try
        {
            _screen.PublishSelection();
            UpdateViewport();
            _find?.TimelineChanged();
            ReconcileSelectionGesture();
            RefreshHoveredLink();
            _input.Refresh();
        }
        finally { _refreshingOutput = false; }

        UpdateOutputDamage();
        OnLiveGridUpdated(output: true);
    }

    internal virtual void OnLiveGridUpdated(bool output) { }

    internal void UpdatePaint()
    {
        RefreshHoveredLink();
        RefreshPaint();
        _input.Refresh();
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        var former = _gridBounds.Size;
        _gridBounds = ArrangeHistoryBar(ArrangeTerminalArea(size), out var cells);
        if (!former.IsEmpty && former != _gridBounds.Size) { ReleaseSynchronizedOutput(); }
        var position = _positionAfterZoom ?? ReadPosition(CellHeight);
        _positionAfterZoom = null;
        Fit(GridBounds.Size, position, cells);
        if (_find is { Visible: true } find) { find.ArrangeOver(GridBounds); }
    }

    internal virtual bool PreserveLiveOriginOnWidthChange => false;

    private void Fit(SizeF size, ReadingPosition position, Size? cells = null)
    {
        bool anchored = _readingAnchor is not null;
        int columns = Math.Clamp(cells?.Width ?? (int)(size.Width / CellWidth), 1, 2048);
        int rows = Math.Clamp(cells?.Height ?? (int)(size.Height / CellHeight), 1, 512);
        bool resized = size.Width > 0 && size.Height > 0 && (_screen.Columns != columns || _screen.Rows != rows);
        if (resized)
        {
            bool preserveLiveOrigin = PreserveLiveOriginOnWidthChange;
            if (_screen.IsAlternate)
            {
                _primaryView = _primaryView with { Rows = _screen.Resize(columns, rows, _primaryView.Rows, preserveLiveOrigin) };
            }
            else { position = position with { Rows = _screen.Resize(columns, rows, position.Rows, preserveLiveOrigin) }; }
            OnLiveGridUpdated(output: false);
            AdvanceModel("resize");
            _find?.TimelineChanged(rebuilt: true);
            ReconcileSelectionGesture();
            if (!_outputComplete && _transport is { } transport)
            {
                PostTransport(transport, current => current.ResizeAsync(columns, rows));
            }
        }
        if (_heldGrid is not null) { return; }
        ConfigureViewport();
        RestorePosition(position);
        if (anchored && position.Rows > 0)
        {
            int first = Math.Max(0, _viewportHistory - position.Rows);
            _readingAnchor = new(_viewportBase + first, position.IntoRow);
        }
        UpdatePaint();
    }

    internal float FontZoomOffset => _fontSize - _appearance.FontSize;

    internal void Zoom(float delta)
    {
        ReleaseSynchronizedOutput();
        var position = _positionAfterZoom ?? ReadPosition(CellHeight);
        float oldHeight = CellHeight;
        _fontSize = delta == 0 ? _appearance.FontSize : Math.Clamp(_fontSize + delta, 8, 48);
        position = position with { IntoRow = position.IntoRow * (CellHeight / oldHeight) };
        _primaryView = _primaryView with { IntoRow = _primaryView.IntoRow * (CellHeight / oldHeight) };
        UpdateFonts();
        if (FitWholeCells)
        {
            _positionAfterZoom = position;
            Invalidate(Affects.Measure | Affects.Paint);
        }
        else { Fit(GridBounds.Size, position); }
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (!_outputComplete && _parser.MouseMode is not (0 or 9) && AtLiveEnd &&
            !e.IsInertial && !e.Modifiers.HasFlag(KeyModifiers.Shift) && ReportWheel(e) is { } data)
        {
            e.Handled = true;
            return SendUserInput(data);
        }
        ReleaseSynchronizedOutput();
        if (e.DeltaY != 0) { _historyBar.Reveal(); }
        _viewport.ConsumeWheel(e);
        return default;
    }

    private byte[]? ReportWheel(WheelEventArgs e)
    {
        if (e.DeltaX == 0 && e.DeltaY == 0) { return null; }
        var point = e.WindowPosition;
        for (Control? control = this; control?.Parent is not null; control = control.Parent)
        {
            point -= new SizeF(control.Bounds.X, control.Bounds.Y);
        }
        if (!GridBounds.Contains(point)) { return null; }
        int direction = e.DeltaY != 0 ? (e.DeltaY < 0 ? 64 : 65) : (e.DeltaX < 0 ? 66 : 67);
        if (e.Modifiers.HasFlag(KeyModifiers.Alt)) { direction |= 8; }
        if (e.Modifiers.HasFlag(KeyModifiers.Control)) { direction |= 16; }
        return EncodeMouse(point, direction, release: false);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        AcknowledgeProgramStatus();
        if (FindHasFocus()) { return default; }
        if (RouteTerminalKey(e) ||
            e.Modifiers == KeyModifiers.None && SelectByKey(e.Key))
        {
            e.Handled = true;
            return default;
        }

        if (ReserveContextMenuKey && e.Key == Key.ContextMenu) { return default; }

        if (_outputComplete)
        {
            e.Handled = e.Key != Key.Tab;
            return default;
        }
        if (_transport is null && !HoldsUserInput) { return default; }

        FlushPendingKey();
        if (TerminalKeys.WaitsForText(e.Key, e.Modifiers, _parser.KeyboardFlags, e.TextKey))
        {
            _pendingKey = new(e.Key, e.PhysicalKey, e.Modifiers, e.IsRepeat, e.TextKey);
            return default;
        }
        if (TerminalKeys.Encode(e.Key, ReportModifiers(e), _parser, e.IsRepeat, physical: e.PhysicalKey, stroke: e.TextKey) is { } text)
        {
            _ = _terminalKeys.Add(e.Key);
            e.Handled = true;
            return Send(text);
        }
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyUp(KeyEventArgs e)
    {
        if (FindHasFocus()) { return default; }
        if (_pendingKey?.Key == e.Key) { FlushPendingKey(); }
        if (!_terminalKeys.Remove(e.Key)) { return default; }
        return TerminalKeys.Encode(e.Key, ReportModifiers(e), _parser, released: true,
            physical: e.PhysicalKey, stroke: e.TextKey) is { } text
            ? Send(text) : default;
    }

    private void FlushPendingKey(string? committed = null)
    {
        if (_pendingKey is not { } key)
        {
            if (committed is not null && TerminalKeys.EncodeCommitted(committed, _parser.KeyboardFlags) is { } encoded)
            {
                _ = Send(encoded).AsTask();
            }
            return;
        }
        _pendingKey = null;
        var data = TerminalKeys.Encode(key.Key, key.Modifiers, _parser, key.Repeated,
            physical: key.Physical, text: committed, stroke: key.TextKey);
        if (data is not null) { _ = _terminalKeys.Add(key.Key); }
        if ((data ?? committed) is { } output) { _ = Send(output).AsTask(); }
    }

    private KeyModifiers ReportModifiers(KeyEventArgs input)
    {
        var (modifier, other) = input.Key switch
        {
            Key.LeftControl => (KeyModifiers.Control, Key.RightControl),
            Key.RightControl => (KeyModifiers.Control, Key.LeftControl),
            Key.LeftShift => (KeyModifiers.Shift, Key.RightShift),
            Key.RightShift => (KeyModifiers.Shift, Key.LeftShift),
            Key.LeftAlt => (KeyModifiers.Alt, Key.RightAlt),
            Key.RightAlt => (KeyModifiers.Alt, Key.LeftAlt),
            Key.LeftMeta => (KeyModifiers.Meta, Key.RightMeta),
            Key.RightMeta => (KeyModifiers.Meta, Key.LeftMeta),
            _ => (KeyModifiers.None, Key.None),
        };
        return input.IsDown || _terminalKeys.Contains(other) ? input.Modifiers | modifier : input.Modifiers & ~modifier;
    }

    private readonly record struct PendingKey(Key Key, Key Physical, KeyModifiers Modifiers, bool Repeated, KeyTextStroke TextKey);

    private ValueTask Send(string text)
    {
        if (_outputComplete) { return default; }
        if (!AtLiveEnd) { ScrollEnd(); }
        return SendUserInput(Encoding.UTF8.GetBytes(text));
    }

    private float RowEdge(int row, float intoRow) => row * CellHeight - intoRow;

    private RectangleF CellPaintBox(int column, int width, float top) => new(column * CellWidth, top, CellWidth * width, CellHeight);

    internal Font GridFont => _fonts[0];

    internal void UseFontFamily(string family)
    {
        if (_fontFamily == family) { return; }
        _fontFamily = family;
        UpdateFonts();
    }

    private void UpdateFonts()
    {
        for (int index = 0; index < _fonts.Length; index++)
        {
            _fonts[index] = new Font(_fontFamily, _fontSize, (index & 1) != 0 ? 700 : 400,
                (index & 2) != 0 ? SoloUI.Text.FontStyle.Italic : SoloUI.Text.FontStyle.Regular);
        }
    }

    private RectangleF CaretBounds() => new(_screen.CursorColumn * CellWidth,
        (_screen.CursorRow + _screen.HistoryCount - _viewportHistory) * CellHeight, CellWidth, CellHeight);

    private bool PaintBlockCursor => UseBlockCursor && _composition.Length == 0;

    private RectangleF CursorPaintBounds(RectangleF caret) =>
        PaintBlockCursor ? caret : new(caret.X, caret.Bottom - 1, caret.Width, 1);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _heldGrid = null;
            EndSelectionGesture();
            _screen.ClearSelection();
            _synchronizedOutputTimer?.Stop();
            StopCopyFlash();
            RetireNotices();
            ResetTerminalClipboard();
            ClearTransport();
            _observationRetired?.Invoke();
            _observationRetired = null;
            _bytesAppended = null;
            _modelUpdated = null;
            _gridPresented = null;
        }
        base.Dispose(disposing);
    }

    private sealed class TerminalInput(TerminalControl owner) : TextInputPart
    {
        private static readonly byte[] _focusIn = "\u001b[I"u8.ToArray();
        private static readonly byte[] _focusOut = "\u001b[O"u8.ToArray();
        private bool _hadKeyboardFocus;

        internal override void StartContext() => ReportFocusChange();

        protected override TextInputRequest GetTextInputRequest() => new(owner.CaretBounds(), "", 0, 0, false);

        protected override void ApplyTextInput(in TextInputEdit edit)
        {
            owner._composition = edit.Composition.ToString();
            if (!edit.Committed.IsEmpty)
            {
                owner.FlushPendingKey(edit.Committed.ToString());
            }
            owner.RefreshPaint();
        }

        protected override void OnInputContextEnded()
        {
            owner.FlushPendingKey();
            owner._terminalKeys.Clear();
            ReportFocusChange();
            if (owner._composition.Length == 0) { return; }
            owner._composition = "";
            owner.RefreshPaint();
        }

        private void ReportFocusChange()
        {
            bool focused = owner.HasKeyboardFocus;
            if (focused == _hadKeyboardFocus) { return; }
            _hadKeyboardFocus = focused;
            if (!owner._parser.FocusReporting || owner._outputComplete) { return; }

            var report = focused ? _focusIn : _focusOut;
            var delivery = owner._parser.FocusReportingRestored && owner._transport is IRestoredTerminalFocusTransport transport
                ? transport.SendRestoredFocusAsync(focused, report) : owner.SendTransport(report);
            _ = delivery.AsTask();
        }

        internal void Refresh() => RefreshTextInput(restart: false);
    }
}
