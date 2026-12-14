using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal;

internal sealed partial class TerminalView
{
    private static readonly TimeSpan _programQuietDelay = TimeSpan.FromSeconds(2);
    private ProgramTextSnapshot? _programText;
    private UITimer? _programQuietTimer;
    private long? _lastProgramText;

    internal bool HasRecentProgramText => _lastProgramText is null ||
        Window is TerminalWindow owner && owner.Application.IsRunning && ProgramTextRemaining(owner.Application) > TimeSpan.Zero;

    private TimeSpan ProgramTextRemaining(Application application) => _lastProgramText is { } timestamp
        ? _programQuietDelay - application.Time.GetElapsedTime(timestamp, application.Timestamp) : TimeSpan.Zero;

    private void StartProgramTextTracking(Application application)
    {
        if (!application.IsRunning) { return; }
        (_programText ??= new()).Update(Screen);
        _lastProgramText ??= application.Timestamp;
        ArmProgramQuietTimer(application);
    }

    private void StopProgramTextTracking()
    {
        _programQuietTimer?.Stop();
        _programText = null;
        _lastProgramText = null;
    }

    internal override void OnLiveGridUpdated(bool output)
    {
        if (_programText?.Update(Screen) != true || !output || Window is not TerminalWindow owner ||
            !owner.Application.IsRunning) { return; }
        bool wasRecent = HasRecentProgramText;
        _lastProgramText = owner.Application.Timestamp;
        ArmProgramQuietTimer(owner.Application);
        if (!wasRecent) { owner.PaneProgramTextChanged(this); }
    }

    private void ArmProgramQuietTimer(Application application)
    {
        if (_programQuietTimer?.IsRunning == true || !application.IsRunning) { return; }
        var remaining = ProgramTextRemaining(application);
        if (remaining <= TimeSpan.Zero) { return; }
        if (_programQuietTimer is null)
        {
            _programQuietTimer = new UITimer(this);
            _programQuietTimer.Tick += ProgramQuietTimerTick;
        }
        _programQuietTimer.Interval = remaining;
        _programQuietTimer.Start();
    }

    private ValueTask ProgramQuietTimerTick(object sender, EventArgs args)
    {
        _programQuietTimer!.Stop();
        if (HasRunningCommand && Window is TerminalWindow owner)
        {
            if (HasRecentProgramText) { ArmProgramQuietTimer(owner.Application); }
            else { owner.PaneProgramTextChanged(this); }
        }
        return default;
    }

    private sealed class ProgramTextSnapshot
    {
        private (TerminalRow Row, ulong Revision)[] _rows = [];
        private string?[] _text = [];

        internal bool Update(TerminalScreen screen)
        {
            int count = screen.Rows * screen.Columns;
            bool sameSize = _rows.Length == screen.Rows && _text.Length == count;
            if (!sameSize)
            {
                _rows = new (TerminalRow, ulong)[screen.Rows];
                _text = new string?[count];
            }

            bool changed = false;
            for (int index = 0; index < _rows.Length; index++)
            {
                var row = screen.VisibleRows[index];
                var source = (row, row.Revision);
                if (_rows[index] == source) { continue; }
                _rows[index] = source;
                var previous = _text.AsSpan(index * screen.Columns, screen.Columns);
                for (int column = 0; column < previous.Length; column++)
                {
                    var cell = column < row.Cells.Length ? row.Cells[column] : default;
                    string? text = cell.Continuation || cell.Text == " " ? null : cell.Text;
                    if (previous[column] == text) { continue; }
                    previous[column] = text;
                    changed = true;
                }
            }
            return sameSize && changed;
        }
    }
}
