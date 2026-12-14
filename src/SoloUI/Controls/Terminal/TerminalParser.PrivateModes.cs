namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser
{
    private static ReadOnlySpan<int> SideEffectFreeModes => [1, 7, 25, 9, 1000, 1002, 1003, 1004, 1006, 2004, 5522];
    private readonly Dictionary<int, bool> _savedPrivateModes = [];
    private bool _conptyFocusProtocol;
    private bool _skipConptyFocusEnable;

    internal void ConfigureConptyFocusProtocol(bool enabled) => _skipConptyFocusEnable = _conptyFocusProtocol = enabled;

    private void SetFocusReporting(bool enabled, bool restoring)
    {
        if (!restoring)
        {
            // The app-local host requests its own focus feed at startup and again after the client resets the mode.
            if (enabled && _skipConptyFocusEnable)
            {
                _skipConptyFocusEnable = false;
                return;
            }
            _explicitFocusReporting = enabled;
            _skipConptyFocusEnable = _conptyFocusProtocol && !enabled;
        }
        FocusReporting = enabled;
    }

    private void SaveOrRestorePrivateModes(ReadOnlySpan<int> modes, bool save)
    {
        foreach (int mode in modes)
        {
            if (save)
            {
                if (ReadPrivateMode(mode) is { } value) { _savedPrivateModes[mode] = value; }
            }
            else if (_savedPrivateModes.TryGetValue(mode, out bool previous) && ReadPrivateMode(mode) != previous)
            {
                SetPrivate(mode, previous, restoring: true);
            }
        }
    }

    private bool? ReadPrivateMode(int mode) => mode switch
    {
        1 => ApplicationCursor,
        6 => Screen.Origin,
        7 => Screen.AutoWrap,
        25 => CursorVisible,
        47 or 1047 or 1049 => Screen.IsAlternate,
        9 or 1000 or 1002 or 1003 => MouseMode == mode,
        1004 => FocusReporting,
        1006 => SgrMouse,
        2004 => BracketedPaste,
        2026 => SynchronizedOutput,
        5522 => ClipboardAvailable?.Invoke() == true ? ClipboardPasteEvents : null,
        _ => null,
    };
}
