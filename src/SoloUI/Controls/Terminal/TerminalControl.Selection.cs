using System.Drawing;
using System.Globalization;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private readonly SelectionDrag _selectionDrag;
    private RowPoint? _anchor, _extent;
    private bool _dragging, _keySelection;
    private bool _rightCopyPress;
    private UITimer? _selectionScrollTimer;
    private PointF _selectionPointer;
    private long TimelineBase => _screen.LinesScrolled - _screen.HistoryCount;

    /// <inheritdoc/>
    protected override async ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button == PointerButton.Right) { _rightCopyPress = false; }
        var point = e.GetPosition(this);
        if (!GridBounds.Contains(point)) { return; }
        if (e.Button == PointerButton.Right && !CanReportMouseAt(point, e.Modifiers) &&
            HitsVisibleSelection(point))
        {
            FocusTerminal();
            _rightCopyPress = e.Handled = true;
            _ = CopySelection(clear: true);
            return;
        }
        bool held = HoldsSynchronizedOutput;
        var shownLink = held && e.Button == PointerButton.Left ? ResolveVisibleLink(point, e.Modifiers) : null;
        ReleaseSynchronizedOutput();
        FocusTerminal();
        if (ReportMouse(e, point, release: false) is { } data)
        {
            e.Handled = true;
            await SendUserInput(data);
            return;
        }
        if (e.Button != PointerButton.Left) { return; }
        var hit = ReadPoint(point);
        if (e.Modifiers.HasFlag(KeyModifiers.Control) && !hit.Boundary &&
            _screen.TimelineRow((int)(hit.Row - TimelineBase)).Cells[hit.Column].Link is { } link &&
            Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
            _linkHandler is { } explicitHandler)
        {
            await explicitHandler.OpenLinkAsync(uri);
            return;
        }

        EndSelectionGesture();
        if (e.Modifiers.HasFlag(KeyModifiers.Shift) && _screen.SelectionEndpoints().Anchor is { } original)
        {
            _selectionDrag.StageExtension(e);
            if (_selectionDrag.OwnsPress)
            {
                _anchor = ReadEndpoint(original);
                ContinueSelection(hit);
                return;
            }
        }
        var inferred = ResolveVisibleLink(point, e.Modifiers);
        if (inferred is { } target && (!held || target == shownLink))
        {
            _selectionDrag.Stage(e, hit);
            if (_selectionDrag.OwnsPress) { _pressedLink = target; return; }
        }

        if (_screen.SelectionEpoch != 0)
        {
            _screen.ClearSelection();
            RefreshPaint();
        }
        _selectionDrag.Stage(e, hit);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        UpdateLinkPointer(e.OutsideSurface ? null : e.WindowPosition, e.Modifiers);
        if (_dragging && e.Buttons.HasFlag(PointerButtons.Left))
        {
            ReleaseSynchronizedOutput();
            if (_dragging) { TrackSelectionPointer(point); }
        }
        if (!_selectionDrag.OwnsPress && ReportMouse(e, point, release: false) is { } data)
        {
            return SendUserInput(data);
        }
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        if (e.Button == PointerButton.Right && _rightCopyPress)
        {
            _rightCopyPress = false;
            e.Handled = true;
            return default;
        }
        if (e.Button == PointerButton.Left && !_dragging && _pressedLink is { } pressed &&
            !e.OutsideSurface && ResolveVisibleLink(e.GetPosition(this), e.Modifiers) == pressed && _linkHandler is { } handler)
        {
            _pressedLink = null;
            _selectionDrag.Retire();
            e.Handled = true;
            return pressed.File is { } file && handler is ITerminalOutputFileLinkHandler contextual
                ? contextual.OpenFileAsync(file) : handler.OpenLinkAsync(pressed.Uri);
        }
        bool selecting = _selectionDrag.OwnsPress;
        if (e.Button == PointerButton.Left)
        {
            _pressedLink = null;
            StopPointerSelection();
            _selectionDrag.Retire();
        }
        if (!selecting && ReportMouse(e, e.GetPosition(this), release: true) is { } data)
        {
            return SendUserInput(data);
        }
        return default;
    }

    private void ContinueSelection(PointF point) => ContinueSelection(ReadPoint(point));

    private void ContinueSelection(RowPoint extent)
    {
        if (extent == _extent) { return; }
        _extent = extent;
        MarkSelection();
        RefreshPaint();
    }

    private RowPoint ReadPoint(PointF position)
    {
        var reading = ReadPosition(CellHeight);
        int last = Math.Max(0, LayoutRounding.PhysicalEdge(GridBounds.Height, CellScale) - 1);
        float y = Math.Clamp(position.Y, 0, LayoutRounding.LogicalEdge(last, CellScale));
        int first = VisibleTimelineStart(reading);
        int row = first + RowAt(y, reading.IntoRow);
        if (row < 0) { return new(TimelineBase, 0, Boundary: true); }
        row = Math.Min(row, _screen.TimelineLength - 1);
        var line = _screen.TimelineRow(row);
        int column = Math.Min(ColumnAt(position.X), _screen.Columns - 1);
        return column >= line.Used ? new(TimelineBase + row, line.Used, Boundary: true) : new(TimelineBase + row, column);
    }

    internal void BeginKeySelection()
    {
        ReleaseSynchronizedOutput();
        EndSelectionGesture();
        _keySelection = true;
        _anchor = _extent = new RowPoint(TimelineBase + _screen.HistoryCount + _screen.CursorRow, _screen.CursorColumn);
        MarkSelection();
        RefreshPaint();
    }

    private bool SelectByKey(Key key)
    {
        if (!_keySelection || key is not (Key.Escape or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End))
        {
            return false;
        }
        ReleaseSynchronizedOutput();
        if (!_keySelection || _extent is not { } extent) { return false; }
        if (key == Key.Escape)
        {
            EndSelectionGesture();
            _screen.ClearSelection();
            RefreshPaint();
            return true;
        }
        long line = extent.Row;
        int column = extent.Column;
        switch (key)
        {
            case Key.Left: column--; break;
            case Key.Right: column++; break;
            case Key.Up: line--; break;
            case Key.Down: line++; break;
            case Key.Home: column = 0; break;
            case Key.End: column = _screen.Columns - 1; break;
            default: return false;
        }
        _extent = new RowPoint(Math.Clamp(line, TimelineBase, TimelineBase + _screen.TimelineLength - 1),
            Math.Clamp(column, 0, _screen.Columns - 1));
        MarkSelection();
        int row = (int)(_extent.Value.Row - TimelineBase);
        RevealRow(row, atTop: false);
        RefreshPaint();
        return true;
    }

    private void EndSelectionGesture()
    {
        _selectionDrag.DiscardAnchor();
        _pressedLink = null;
        StopPointerSelection();
        _keySelection = false;
        _touchSelection = 0;
        _anchor = _extent = null;
    }

    private void MarkSelection()
    {
        if (_anchor is not { } anchor || _extent is not { } extent) { return; }
        var (first, last) = Compare(anchor, extent) <= 0 ? (anchor, extent) : (extent, anchor);
        _screen.Select((int)(first.Row - TimelineBase), first.Column, (int)(last.Row - TimelineBase), last.Column,
            new TerminalPoint((int)(anchor.Row - TimelineBase), anchor.Column, anchor.Boundary),
            new TerminalPoint((int)(extent.Row - TimelineBase), extent.Column, extent.Boundary), last.Boundary);
    }

    private void ReconcileSelectionGesture()
    {
        if (!_dragging && !_keySelection && _touchSelection == 0) { return; }
        var (anchor, extent) = _screen.SelectionEndpoints();
        if (anchor is not { } start || _keySelection && extent is null)
        {
            EndSelectionGesture();
            return;
        }
        var last = extent ?? start;
        _anchor = ReadEndpoint(start);
        _extent = ReadEndpoint(last);
    }


    private RowPoint ReadEndpoint(TerminalPoint endpoint) => new(TimelineBase + endpoint.Row, endpoint.Column, endpoint.Boundary);

    private static int Compare(RowPoint a, RowPoint b)
    {
        if (a.Row != b.Row) { return a.Row.CompareTo(b.Row); }
        return a.Column == b.Column ? b.Boundary.CompareTo(a.Boundary) : a.Column.CompareTo(b.Column);
    }

    private void TrackSelectionPointer(PointF point)
    {
        _selectionPointer = point;
        ContinueSelection(point);
        if (SelectionScrollDirection() == 0) { _selectionScrollTimer?.Stop(); }
        else { (_selectionScrollTimer ??= CreateSelectionScrollTimer()).Start(); }
    }

    private int SelectionScrollDirection()
    {
        float offset = _viewport.Offset.Y;
        if (_selectionPointer.Y < GridBounds.Top && offset > 0) { return -1; }
        if (_selectionPointer.Y >= GridBounds.Bottom && offset < _viewport.Travel.Height) { return 1; }
        return 0;
    }

    private UITimer CreateSelectionScrollTimer()
    {
        var timer = new UITimer(this) { Interval = TimeSpan.FromMilliseconds(45) };
        timer.Tick += (_, _) =>
        {
            int direction = _dragging ? SelectionScrollDirection() : 0;
            if (direction != 0)
            {
                ReleaseSynchronizedOutput();
                if (_dragging)
                {
                    SetViewportOffset(_viewport.Offset.Y + direction * CellHeight);
                    ContinueSelection(_selectionPointer);
                }
            }
            if (!_dragging || SelectionScrollDirection() == 0) { timer.Stop(); }
            return default;
        };
        return timer;
    }

    private void StopPointerSelection()
    {
        _dragging = false;
        _selectionScrollTimer?.Stop();
    }

    private byte[]? ReportMouse(PointerEventArgs e, PointF point, bool release)
    {
        int mode = _parser.MouseMode;
        if (!CanReportMouseAt(point, e.Modifiers)) { return null; }
        bool move = e.Button == PointerButton.None;
        if (!AdmitsMouse(mode, move, release, e.Buttons)) { return null; }
        int button = MouseButton(e.Button, e.Buttons);
        int code = button | (move ? 32 : 0) | (e.Modifiers.HasFlag(KeyModifiers.Alt) ? 8 : 0) |
            (e.Modifiers.HasFlag(KeyModifiers.Control) ? 16 : 0);
        return EncodeMouse(point, code, release);
    }

    private bool CanReportMouseAt(PointF point, KeyModifiers modifiers)
    {
        if (_transport is null || _outputComplete || _parser.MouseMode == 0 || modifiers.HasFlag(KeyModifiers.Shift) ||
            !AtLiveEnd || !GridBounds.Contains(point))
        {
            return false;
        }
        int row = ProtocolMouseRow(point);
        return row >= 0 && (_parser.SgrMouse ||
            (Math.Min(ColumnAt(point.X), _screen.Columns - 1) < 223 &&
             row < 223));
    }

    private int ProtocolMouseRow(PointF point) =>
        Math.Min(RowAt(point.Y) + _viewportHistory - _screen.HistoryCount, _screen.Rows - 1);

    private byte[]? EncodeMouse(PointF point, int code, bool release)
    {
        int x = Math.Min(ColumnAt(point.X) + 1, _screen.Columns);
        int y = ProtocolMouseRow(point) + 1;
        if (y <= 0) { return null; }
        if (_parser.SgrMouse)
        {
            string report = string.Create(CultureInfo.InvariantCulture, $"\u001b[<{code};{x};{y}{(release ? 'm' : 'M')}");
            return Encoding.ASCII.GetBytes(report);
        }
        if (x > 223 || y > 223) { return null; }
        return [27, (byte)'[', (byte)'M', (byte)(32 + (release ? (code & ~3) | 3 : code)), (byte)(32 + x), (byte)(32 + y)];
    }

    private static bool AdmitsMouse(int mode, bool move, bool release, PointerButtons buttons)
    {
        if (release) { return mode != 9; }
        return !move || mode == 1003 || mode == 1002 && buttons != PointerButtons.None;
    }

    private static int MouseButton(PointerButton button, PointerButtons held) => button switch
    {
        PointerButton.Left => 0,
        PointerButton.Middle => 1,
        PointerButton.Right => 2,
        _ when held.HasFlag(PointerButtons.Left) => 0,
        _ when held.HasFlag(PointerButtons.Middle) => 1,
        _ when held.HasFlag(PointerButtons.Right) => 2,
        _ => 3,
    };

    private readonly record struct RowPoint(long Row, int Column, bool Boundary = false);

    private sealed class SelectionDrag(TerminalControl owner) : DragBehavior
    {
        private (RowPoint Point, TerminalRow Row, TerminalCell Cell)? _start;

        private bool _extending;
        internal bool OwnsPress { get; private set; }

        internal void Stage(PointerEventArgs press, RowPoint point)
        {
            if (!RegisterDrag(press)) { return; }
            var row = owner._screen.TimelineRow((int)(point.Row - owner.TimelineBase));
            _start = (point, row, point.Boundary ? default : row.Cells[point.Column]);
            OwnsPress = true;
        }

        internal void StageExtension(PointerEventArgs press)
        {
            _extending = OwnsPress = RegisterDrag(press);
        }

        internal void DiscardAnchor()
        {
            _start = null;
            _extending = false;
        }

        internal void Retire()
        {
            DiscardAnchor();
            OwnsPress = false;
        }

        protected override void OnDragThreshold(PointerEventArgs move)
        {
            owner._pressedLink = null;
            if ((move.Buttons & PointerButtons.Left) == 0) { return; }
            var anchor = _extending && owner._screen.SelectionEndpoints().Anchor is { } original
                ? owner.ReadEndpoint(original) : SurvivingStart();
            if (anchor is not { } point || !TryClaimDrag(move)) { return; }
            DiscardAnchor();
            owner._anchor = point;
            owner._dragging = true;
            owner.TrackSelectionPointer(move.GetPosition(owner));
        }

        private RowPoint? SurvivingStart()
        {
            if (_start is not { } start) { return null; }
            long index = start.Point.Row - owner.TimelineBase;
            if (index < 0 || index >= owner._screen.TimelineLength ||
                !ReferenceEquals(start.Row, owner._screen.TimelineRow((int)index))) { return null; }
            if (start.Point.Boundary) { return start.Point.Column == start.Row.Used ? start.Point : null; }
            var cell = start.Row.Cells[start.Point.Column];
            return cell.Text == start.Cell.Text && cell.Width == start.Cell.Width ? start.Point : null;
        }

        protected override void OnDragEnded(bool completed)
        {
            Retire();
            owner._pressedLink = null;
            owner.StopPointerSelection();
        }
    }
}
