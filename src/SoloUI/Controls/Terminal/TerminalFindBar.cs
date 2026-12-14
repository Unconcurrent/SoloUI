using System.Drawing;
using System.Text.RegularExpressions;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalFindBar : Control
{
    private const float _defaultWidth = 416;
    private readonly TerminalControl _pane;
    private readonly TextBox _query = new() { Name = "FindQuery", Placeholder = "Find" };
    private readonly ToggleButton _case = Option("Aa", "Match case (Alt+C)");
    private readonly ToggleButton _word = Option("Word", "Whole word (Alt+W)");
    private readonly ToggleButton _regex = Option(".*", "Regular expression (Alt+R)");
    private readonly Label _count = new() { TextSelectable = false, Padding = new Thickness(5, 0, 0, 0) };
    private readonly Button _previous = Action("chevron-up", "Previous match");
    private readonly Button _next = Action("chevron-down", "Next match");
    private readonly Button _close = Action("x", "Close Find (Escape)");
    private readonly ResizeGrip _grip;
    private readonly UITimer _timer;
    private readonly UITimer _historyTimer;
    private readonly List<string> _history = [];
    private TerminalFindScan? _pending, _displayed;
    private int _current = -1;
    private int _queuedMoves;
    private int _historyIndex = -1;
    private int _stableHistory;
    private long _scanBase;
    private string _historyDraft = "";
    private float _requestedWidth = _defaultWidth;
    private bool _fromHistory;
    private bool _refresh;
    private bool _invalidPattern;
    private bool _partial;
    private bool _provisionalActive;
    private (TerminalRow Row, long Index, int Column)? _activeMatch;
    private TerminalMatch? _activeRange;

    internal TerminalFindBar(TerminalControl pane)
    {
        _pane = pane;
        HorizontalAlignment = Alignment.Stretch;
        VerticalAlignment = Alignment.Stretch;
        _grip = new ResizeGrip(this);
        _timer = new UITimer(this) { Interval = TimeSpan.FromMilliseconds(8) };
        _timer.Tick += (_, _) => { SearchSlice(); return default; };
        _historyTimer = new UITimer(this) { Interval = TimeSpan.FromMilliseconds(500) };
        _historyTimer.Tick += (_, _) => { _historyTimer.Stop(); RememberQuery(); return default; };
        foreach (var child in new Control[] { _grip, _query, _case, _word, _regex, _count, _previous, _next, _close })
        {
            child.HorizontalAlignment = Alignment.Stretch;
            child.VerticalAlignment = Alignment.Stretch;
            AddPart(child, above: true);
            child.KeyDown += (_, e) =>
            {
                if (!e.Handled) { e.Handled = HandleKey(e, child == _query); }
                return default;
            };
        }
        _query.TextChanged += (_, _) =>
        {
            if (!_fromHistory)
            {
                _historyIndex = -1;
                if (Visible && Window?.Host?.Application.IsRunning == true)
                {
                    _historyTimer.Stop();
                    _historyTimer.Start();
                }
            }
            StartSearch();
            return default;
        };
        foreach (var toggle in new[] { _case, _word, _regex })
        {
            toggle.CheckedChanged += (_, _) => { StartSearch(); return default; };
        }
        _previous.Click += (_, _) => { Navigate(-1); return default; };
        _next.Click += (_, _) => { Navigate(1); return default; };
        _close.Click += (_, _) => { Close(); return default; };
        Visible = false;
    }

    internal TextBox Query => _query;
    internal string ResultLabel => _count.Text;

    internal void RefreshShortcutHints()
    {
        _previous.ToolTipText = FindHint("Previous match", -1);
        _next.ToolTipText = FindHint("Next match", 1);
    }

    private string FindHint(string title, int direction) =>
        _pane.FindShortcut(direction) is { } shortcut ? $"{title} ({shortcut})" : title;

    private static ToggleButton Option(string text, string tip) => new()
    {
        Text = text,
        ToolTipText = tip,
        Padding = new Thickness(1, 0, 1, 0),
    };

    private static Button Action(string icon, string tip) => new()
    {
        Icon = Lucide.Get(icon),
        Style = ButtonStyle.Ghost,
        ToolTipText = tip,
    };

    internal void Open(bool focus)
    {
        RefreshShortcutHints();
        bool opening = !Visible;
        if (opening) { Visible = true; }
        if ((opening || focus && !_pane.FindHasFocus()) && _pane.Screen.CopySelection() is { Length: > 0 } selection &&
            !selection.Contains('\n', StringComparison.Ordinal))
        {
            _query.Text = selection;
        }
        if (opening) { StartSearch(); }
        if (focus && Window?.Host?.Application is { } application)
        {
            application.Dispatcher.Post(() =>
            {
                if (Visible && _query.Focus()) { _ = _query.GetCapability<IEditTarget>()?.SelectAll(); }
            });
        }
    }

    internal void Hide()
    {
        if (!Visible) { return; }
        RememberQuery();
        Visible = false;
        _timer.Stop();
        _historyTimer.Stop();
        _pending = _displayed = null;
        _queuedMoves = 0;
        _pane.RefreshFindPaint();
    }

    private void Close() => _pane.CloseFind();

    internal void TimelineChanged(bool rebuilt = false)
    {
        if (!Visible || _invalidPattern || _query.Document.Length == 0) { return; }
        int history = _pane.Screen.HistoryCount;
        long baseRow = _pane.FindTimelineBase;
        if (!rebuilt && _scanBase == baseRow &&
            _pending is { } pending && pending.RowsRead <= Math.Min(history, _stableHistory))
        {
            _stableHistory = history;
            return;
        }

        bool published = _displayed is not null;
        var previous = _pending ?? _displayed;
        _displayed = null;
        long evicted = baseRow - _scanBase;
        if (!rebuilt && previous is not null && evicted >= 0 && evicted <= _stableHistory)
        {
            try { _pending = previous.ContinueAfterOutput((int)evicted, _stableHistory); }
            catch (RegexMatchTimeoutException) { Reject("Search timed out"); return; }
            _scanBase = baseRow;
            _stableHistory = history;
            _refresh = false;
            // Ordinary output leaves only the live tail to refresh. Publish it before another input can observe stale matches.
            if (published)
            {
                SearchSlice();
                if (_pending is null) { return; }
                try
                {
                    if (_pending.ReadRetainedBody() is { } body && body.Step(384) &&
                        (body.Count != 0 || TryFindActivePoint(out var active) && active.Row < body.FirstSearchedRow))
                    {
                        Publish(body, partial: true);
                        Schedule();
                        return;
                    }
                }
                catch (RegexMatchTimeoutException) { Reject("Search timed out"); return; }
            }
        }
        else
        {
            _pending = null;
            _refresh = true;
        }
        if (published) { SetResult("Searching", false); }
        Schedule();
    }

    internal bool HandleKey(KeyEventArgs e, bool queryFocused = false, bool routeCommand = true)
    {
        if (!Visible) { return false; }
        switch (e.Key, e.Modifiers)
        {
            case (Key.Escape, KeyModifiers.None or KeyModifiers.Shift): Close(); return true;
            case (Key.Enter or Key.NumpadEnter, KeyModifiers.None) when queryFocused: Navigate(-1); return true;
            case (Key.Enter or Key.NumpadEnter, KeyModifiers.Shift) when queryFocused: Navigate(1); return true;
            case (Key.Up, KeyModifiers.None) when queryFocused: Recall(-1); return true;
            case (Key.Down, KeyModifiers.None) when queryFocused: Recall(1); return true;
            case (Key.C, KeyModifiers.Alt): if (!e.IsRepeat) { _case.Checked = !_case.Checked; } return true;
            case (Key.W, KeyModifiers.Alt): if (!e.IsRepeat) { _word.Checked = !_word.Checked; } return true;
            case (Key.R, KeyModifiers.Alt): if (!e.IsRepeat) { _regex.Checked = !_regex.Checked; } return true;
        }
        return routeCommand && _pane.RouteFindKey(e);
    }

    internal bool NavigateByShortcut(KeyEventArgs e)
    {
        for (int direction = -1; direction <= 1; direction += 2)
        {
            if (_pane.FindShortcut(direction) is { } shortcut && shortcut.Key == e.Key && shortcut.Resolved == e.Modifiers)
            {
                Navigate(direction);
                return true;
            }
        }
        return false;
    }

    private void StartSearch()
    {
        if (!Visible) { return; }
        _pending = _displayed = null;
        _invalidPattern = false;
        _current = -1;
        _activeMatch = null;
        _activeRange = null;
        _provisionalActive = false;
        _queuedMoves = 0;
        _refresh = true;
        _pane.RefreshFindPaint();
        SetResult(_query.Text.Length == 0 ? "" : "Searching", false);
        Schedule();
    }

    private void Schedule()
    {
        if (!_timer.IsRunning && Window?.Host?.Application.IsRunning == true) { _timer.Start(); }
    }

    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        if (Visible) { Schedule(); }
    }

    private void SearchSlice()
    {
        if (_pane.HoldsSynchronizedOutput) { return; }
        try
        {
            if (_refresh)
            {
                _refresh = false;
                _scanBase = _pane.FindTimelineBase;
                _stableHistory = _pane.Screen.HistoryCount;
                string text = _query.Text;
                _pending = text.Length == 0 ? null : new(_pane.Screen, text, new(_case.Checked, _word.Checked, _regex.Checked));
            }
            if (_pending is { } job)
            {
                if (!job.Step(384)) { return; }
                _pending = null;
                Publish(job, partial: false);
                if (_queuedMoves != 0 && _current >= 0) { Move(_queuedMoves); }
                _queuedMoves = 0;
            }
            _timer.Stop();
        }
        catch (RegexParseException)
        {
            _invalidPattern = true;
            Reject("Invalid pattern");
        }
        catch (RegexMatchTimeoutException)
        {
            Reject("Search timed out");
        }
    }

    private void Publish(TerminalFindScan result, bool partial)
    {
        _displayed = result;
        _partial = partial;
        RestoreActiveMatch(result, partial);
        PublishCount();
        _pane.RefreshFindPaint();
    }

    private void Reject(string message)
    {
        _timer.Stop();
        _pending = _displayed = null;
        _queuedMoves = 0;
        _pane.RefreshFindPaint();
        SetResult(message, false, error: true);
    }

    internal void Navigate(int direction)
    {
        _pane.ReleaseSynchronizedOutput();
        _historyTimer.Stop();
        RememberQuery();
        if (_displayed is { Count: > 0 })
        {
            try { Move(direction); }
            catch (RegexMatchTimeoutException) { Reject("Search timed out"); }
        }
        else if (_timer.IsRunning) { _queuedMoves += direction; }
    }

    private void Move(int direction)
    {
        if (_displayed is not { Count: > 0 } result) { return; }
        int count = result.Count;
        int from = _provisionalActive ? direction > 0 ? -1 : 0 : _current;
        _provisionalActive = false;
        _current = ((from + direction) % count + count) % count;
        var match = RememberActiveMatch(result);
        _pane.RevealFindMatch(match);
        PublishCount();
    }

    private bool TryFindActivePoint(out TerminalPoint point)
    {
        if (_activeMatch is { } anchor)
        {
            long row = anchor.Index - _pane.FindTimelineBase;
            if (row >= 0 && row < _pane.Screen.TimelineLength && ReferenceEquals(anchor.Row, _pane.Screen.TimelineRow((int)row)))
            {
                point = new((int)row, anchor.Column);
                return true;
            }
        }
        point = default;
        return false;
    }

    private void RestoreActiveMatch(TerminalFindScan result, bool partial)
    {
        _provisionalActive = false;
        int count = result.Count;
        if (TryFindActivePoint(out var point))
        {
            if (partial && point.Row < result.FirstSearchedRow && _activeRange is { } previous)
            {
                // The body excludes the head still being repaired. Its omission cannot invalidate a surviving match.
                int shift = point.Row - previous.First.Row;
                _activeRange = new(point, previous.Last with { Row = previous.Last.Row + shift });
                _provisionalActive = true;
                return;
            }
            int found = result.IndexAtOrAfter(point);
            if (found < count && result.MatchAt(found) is var match && match.First == point)
            {
                _current = found;
                _activeRange = match;
                return;
            }
        }
        if (count == 0) { _current = -1; _activeMatch = null; _activeRange = null; return; }
        int near = result.IndexAtOrAfter(new(_pane.FindReferenceRow + 1, 0));
        _current = Math.Clamp(near - 1, 0, count - 1);
        RememberActiveMatch(result);
    }

    private TerminalMatch RememberActiveMatch(TerminalFindScan result)
    {
        var match = result.MatchAt(_current);
        _activeRange = match;
        var point = match.First;
        _activeMatch = (_pane.Screen.TimelineRow(point.Row), _pane.FindTimelineBase + point.Row, point.Column);
        return match;
    }

    private void PublishCount()
    {
        if (_provisionalActive && _displayed is { } body)
        {
            int known = body.Count + 1;
            SetResult($"{Math.Min(_current + 1, known)} of {known}+", true);
            return;
        }
        if (_displayed is not { Count: > 0 } result) { SetResult("No results", false); return; }
        SetResult($"{_current + 1} of {result.Count}{(_partial ? "+" : "")}", true);
    }

    private void SetResult(string text, bool hasMatches, bool error = false)
    {
        _count.Text = text;
        if (error) { _count.ForeColor = EffectiveTheme.Destructive; }
        else { _count.ForeColor = Color.Empty; }
        _previous.Enabled = _next.Enabled = hasMatches;
    }

    private void RememberQuery()
    {
        string text = _query.Text;
        if (text.Length == 0) { return; }
        _history.Remove(text);
        _history.Add(text);
        if (_history.Count > 50) { _history.RemoveAt(0); }
        _historyIndex = -1;
    }

    private void Recall(int direction)
    {
        if (_history.Count == 0) { return; }
        if (_historyIndex < 0) { _historyIndex = _history.Count; _historyDraft = _query.Text; }
        _historyIndex = Math.Clamp(_historyIndex + direction, 0, _history.Count);
        _fromHistory = true;
        try { _query.Text = _historyIndex < _history.Count ? _history[_historyIndex] : _historyDraft; }
        finally { _fromHistory = false; }
        _ = _query.GetCapability<IEditTarget>()?.SelectAll();
    }

    internal void ArrangeOver(RectangleF area)
    {
        float width = Math.Min(_requestedWidth, Math.Max(0, area.Width - 4));
        float height = Math.Min(area.Height, EffectiveTheme.Metrics.ControlHeight + 8);
        Arrange(new RectangleF(area.Right - width, area.Top, width, height));
    }

    protected override void ArrangeCore(SizeF size)
    {
        float scale = Math.Min(1, size.Width / 320);
        float left = 0;
        Place(_grip, 6 * scale);
        Place(_query, Math.Max(0, size.Width - 261 * scale));
        Place(_case, 26 * scale);
        Place(_word, 36 * scale);
        Place(_regex, 24 * scale);
        Place(_count, 94 * scale);
        Place(_previous, 25 * scale);
        Place(_next, 25 * scale);
        Place(_close, Math.Max(0, size.Width - left));

        void Place(Control child, float width)
        {
            width = Math.Min(width, Math.Max(0, size.Width - left));
            child.Arrange(new RectangleF(left, 3, width, Math.Max(0, size.Height - 7)));
            left += width;
        }
    }

    protected override Color DefaultBackColor(Theme theme) => theme.Popover;
    protected override Color DefaultForeColor(Theme theme) => theme.Foreground;

    protected override void OnPaint(in PaintContext context) =>
        context.Canvas.FillRectangle(new RectangleF(0, LocalBounds.Height - 1, LocalBounds.Width, 1), context.Theme.Border);

    protected override ValueTask OnPointerDown(PointerEventArgs e) { e.Handled = true; return default; }
    protected override ValueTask OnPointerUp(PointerEventArgs e) { e.Handled = true; return default; }
    protected override ValueTask OnPointerMove(PointerEventArgs e) { e.Handled = true; return default; }
    protected override ValueTask OnWheel(WheelEventArgs e) { e.Handled = true; return default; }

    private sealed class ResizeGrip : Control
    {
        private readonly ResizeDrag _move;
        private readonly TerminalFindBar _bar;

        internal ResizeGrip(TerminalFindBar bar)
        {
            _bar = bar;
            _move = new(this);
            Cursor = Cursor.ResizeHorizontal;
            Composition.Add(_move, CompositionLayer.Content);
        }

        protected override void OnPaint(in PaintContext context)
        {
            float width = IsPointerOver ? 2 : 1;
            context.Canvas.FillRectangle(new RectangleF((LocalBounds.Width - width) / 2, 4, width,
                Math.Max(0, LocalBounds.Height - 8)), IsPointerOver ? context.Theme.Ring : context.Theme.Border);
        }

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button == PointerButton.Left) { _move.Stage(e); e.Handled = true; }
            return default;
        }

        protected override ValueTask OnPointerMove(PointerEventArgs e)
        {
            _move.Follow(e);
            return default;
        }

        protected override ValueTask OnPointerUp(PointerEventArgs e)
        {
            if (e.Button == PointerButton.Left && e.ClickCount == 2 && LocalBounds.Contains(e.GetPosition(this)))
            {
                _bar.SetWidth(_bar._requestedWidth == _defaultWidth ? float.MaxValue : _defaultWidth);
            }
            return default;
        }

        private sealed class ResizeDrag(ResizeGrip grip) : DragBehavior
        {
            private float _start, _width, _previous;
            private bool _dragging;

            internal void Stage(PointerEventArgs e)
            {
                if (!RegisterDrag(e)) { return; }
                _start = e.WindowPosition.X;
                _width = grip._bar.Bounds.Width;
                _previous = grip._bar._requestedWidth;
            }

            internal void Follow(PointerEventArgs e)
            {
                if (_dragging) { grip._bar.SetWidth(_width + _start - e.WindowPosition.X); }
            }

            protected override void OnDragThreshold(PointerEventArgs move)
            {
                _dragging = TryClaimDrag(move);
                Follow(move);
            }

            protected override void OnDragEnded(bool completed)
            {
                if (_dragging && !completed) { grip._bar.SetWidth(_previous); }
                _dragging = false;
            }
        }
    }

    private void SetWidth(float width)
    {
        _requestedWidth = Math.Max(245, width);
        ArrangeOver(_pane.GridBounds);
    }
}
