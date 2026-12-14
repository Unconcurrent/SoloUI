
namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private TerminalFindBar? _find;
    private long _findSelectionEpoch;

    internal virtual Shortcut? FindShortcut(int direction) =>
        new(SoloUI.Input.Key.F3, direction < 0 ? SoloUI.Input.KeyModifiers.Shift : SoloUI.Input.KeyModifiers.None);

    internal TerminalFindBar? FindOverlay => _find;
    internal int FindReferenceRow => Math.Max(0, _viewportHistory - ScrollOffset + _screen.Rows - 1);
    internal long FindTimelineBase => TimelineBase;

    internal bool FindHasFocus()
    {
        if (_find is not { Visible: true } find) { return false; }
        for (var control = Window?.FocusedControl; control is not null && control != this; control = control.Parent)
        {
            if (control == find) { return true; }
        }
        return false;
    }

    /// <summary>Shows the terminal's Find bar and optionally focuses its search field.</summary>
    public void OpenFind(bool focus = true)
    {
        VerifyMutable();
        ReleaseSynchronizedOutput();
        if (_find is null)
        {
            _find = new(this);
            AddPart(_find, above: true);
        }
        _find.Open(focus);
        _find.ArrangeOver(GridBounds);
    }

    internal virtual void CloseFind()
    {
        bool hadFocus = FindHasFocus();
        _find?.Hide();
        if (hadFocus) { FocusTerminal(); }
    }

    internal void RefreshFindPaint() => RefreshPaint();

    internal void RevealFindMatch(TerminalMatch match)
    {
        UpdateViewport();
        RevealRow(match.First.Row, atTop: true);
        if (_screen.SelectionEpoch == 0 || _screen.SelectionEpoch == _findSelectionEpoch)
        {
            EndSelectionGesture();
            _screen.Select(match.First.Row, match.First.Column, match.Last.Row, match.Last.Column);
            _findSelectionEpoch = _screen.SelectionEpoch;
        }
        RefreshPaint();
    }
}
