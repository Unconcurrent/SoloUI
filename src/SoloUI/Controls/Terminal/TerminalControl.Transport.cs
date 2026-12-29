using System.Drawing;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    /// <summary>Gets the current number of terminal columns.</summary>
    public int Columns => _screen.Columns;

    /// <summary>Gets the current number of terminal rows.</summary>
    public int Rows => _screen.Rows;

    /// <summary>Gets or sets the caller-owned recipient of input, protocol replies and subsequent grid size changes.</summary>
    /// <remarks>Use the current Columns and Rows when connecting. Set this property on the UI thread.</remarks>
    public ITerminalTransport? Transport
    {
        get => _transport;
        set
        {
            VerifyMutable();
            if (!ReferenceEquals(_transport, value))
            {
                RetireTouchMouseTransport();
                ResetTerminalClipboard();
                _parser.ConfigureConptyFocusProtocol(value is IRestoredTerminalFocusTransport { UsesConptyFocusProtocol: true });
            }
            _transport = value;
            RefreshHoveredLink();
        }
    }

    /// <summary>Consumes a chunk of UTF-8 terminal output on the UI thread.</summary>
    /// <remarks>Chunks may split UTF-8 characters and escape sequences. The span is consumed before this method returns.</remarks>
    public void AppendOutput(ReadOnlySpan<byte> bytes)
    {
        VerifyMutable();
        if (_outputComplete) { throw new InvalidOperationException("Terminal output is complete."); }
        RecordOutputGrid();
        _parser.Feed(bytes);
        OutputRevision++;
        long start = _outputOffset;
        _outputOffset += bytes.Length;
        _bytesAppended?.Invoke(new(start, OutputRevision, bytes.ToArray()));
        OnShellOutput();
        AdvanceModel("output");
    }

    /// <summary>Completes the byte stream on the UI thread and leaves the final display available for reading and Copy.</summary>
    public void CompleteOutput()
    {
        VerifyMutable();
        if (_outputComplete) { return; }
        RecordOutputGrid();
        _outputComplete = true;
        RetireTouchMouseTransport();
        ResetTerminalClipboard();
        _parser.Finish();
        EndProgramStatus();
        OnShellOutput();
        AdvanceModel("complete");
    }

    internal ulong OutputRevision { get; private set; }
    private long _outputOffset;

    internal void LoadRetainedHistory(IReadOnlyList<TerminalRow> rows, bool showHistory)
    {
        _screen.ImportPrimaryHistory(rows);
        OnShellOutput();
        if (showHistory) { SetViewportOffset(Math.Max(0, _screen.HistoryCount - Rows) * CellHeight); }
        AdvanceModel("history");
    }

    internal void BindKeyboardFlagCeiling(int ceiling) => _parser.BindKeyboardFlagCeiling(ceiling);

    internal void UseCommandEndForShellActivity() => _parser.ExpectTopLevelShellActivity = true;

    internal void ClearTransport()
    {
        RetireTouchMouseTransport();
        _transport = null;
    }

    private ValueTask SendTransport(ReadOnlyMemory<byte> bytes) =>
        _outputComplete ? default : _transport?.SendAsync(bytes) ?? default;

    private ValueTask SendUserInput(ReadOnlyMemory<byte> bytes)
    {
        if (_outputComplete) { return default; }
        if (_transport is not { } transport)
        {
            if (HoldsUserInput) { HoldUserInput(bytes.Span); }
            return default;
        }
        if (!bytes.IsEmpty) { OnTerminalInput(); }
        return transport.SendAsync(bytes);
    }

    internal virtual bool HoldsUserInput => false;

    internal virtual void HoldUserInput(ReadOnlySpan<byte> bytes) { }

    internal virtual void OnTerminalInput() { }

    private void QueueReply(string text)
    {
        if (_writingNotices) { EnqueueNoticeWork(text, reply: true); }
        else { SendReply(text); }
    }

    private void SendReply(string text)
    {
        if (_transport is not { } transport) { return; }
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        PostTransport(transport, current => current.SendAsync(bytes));
    }

    private void PostTransport(ITerminalTransport transport, Func<ITerminalTransport, ValueTask> request)
    {
        if (Window?.Host?.Application is { } application) { application.Dispatcher.Post(Apply); }
        else { _ = Apply().AsTask(); }

        ValueTask Apply() =>
            ReferenceEquals(_transport, transport) ? request(transport) : default;
    }

    internal virtual void TerminalTitleChanged() { }

    internal virtual void FocusTerminal() => _ = Focus();

    internal virtual bool RouteTerminalKey(KeyEventArgs key) => _find?.HandleKey(key) == true;

    internal virtual bool ReserveContextMenuKey => false;

    internal virtual bool RouteFindKey(KeyEventArgs key) => _find?.NavigateByShortcut(key) == true;


    internal virtual RectangleF ArrangeTerminalArea(SizeF size) => new(PointF.Empty, size);
}
