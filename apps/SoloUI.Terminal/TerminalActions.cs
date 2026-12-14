using SoloUI.Input;

namespace SoloUI.Terminal;

internal enum TerminalAction
{
    NewTab, CloseTab, NewWindow, NextTab, PreviousTab, MoveTabLeft, MoveTabRight,
    Tab1, Tab2, Tab3, Tab4, Tab5, Tab6, Tab7, Tab8, LastTab,
    SplitRight, SplitDown, FocusLeft, FocusRight, FocusUp, FocusDown, ZoomSplit,
    Copy, Paste, Search, ScrollPageUp, ScrollPageDown, ScrollTop, ScrollBottom,
    IncreaseFont, DecreaseFont, ResetFont, FullScreen, SelectText, Settings, ClosePane, CloseWindow, FindNext, FindPrevious,
    TabMenu, TabList, RenameTab, AutomaticTabName, CheckForUpdates, MovePaneToTab,
}

internal readonly record struct TerminalChord(Key Key, KeyModifiers Modifiers)
{
    internal Shortcut Shortcut => new(Key, Modifiers);

    internal string ConfigText => string.Concat(
        (Modifiers & KeyModifiers.Control) != 0 ? "ctrl+" : "",
        (Modifiers & KeyModifiers.Alt) != 0 ? "alt+" : "",
        (Modifiers & KeyModifiers.Shift) != 0 ? "shift+" : "",
        (Modifiers & KeyModifiers.Meta) != 0 ? "meta+" : "", Key.ToString());
}

internal sealed partial class TerminalActions
{
    private const KeyModifiers _ctrlShift = KeyModifiers.Control | KeyModifiers.Shift;
    private const KeyModifiers _ctrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private static readonly Dictionary<TerminalChord, TerminalAction> _defaults = new()
    {
        [new(Key.T, _ctrlShift)] = TerminalAction.NewTab,
        [new(Key.W, _ctrlShift)] = TerminalAction.CloseTab,
        [new(Key.N, _ctrlShift)] = TerminalAction.NewWindow,
        [new(Key.Tab, _ctrl)] = TerminalAction.NextTab,
        [new(Key.PageDown, _ctrl)] = TerminalAction.NextTab,
        [new(Key.Right, _ctrlShift)] = TerminalAction.NextTab,
        [new(Key.Tab, _ctrlShift)] = TerminalAction.PreviousTab,
        [new(Key.PageUp, _ctrl)] = TerminalAction.PreviousTab,
        [new(Key.Left, _ctrlShift)] = TerminalAction.PreviousTab,
        [new(Key.PageUp, _ctrlShift)] = TerminalAction.MoveTabLeft,
        [new(Key.PageDown, _ctrlShift)] = TerminalAction.MoveTabRight,
        [new(Key.Digit1, KeyModifiers.Alt)] = TerminalAction.Tab1,
        [new(Key.Digit2, KeyModifiers.Alt)] = TerminalAction.Tab2,
        [new(Key.Digit3, KeyModifiers.Alt)] = TerminalAction.Tab3,
        [new(Key.Digit4, KeyModifiers.Alt)] = TerminalAction.Tab4,
        [new(Key.Digit5, KeyModifiers.Alt)] = TerminalAction.Tab5,
        [new(Key.Digit6, KeyModifiers.Alt)] = TerminalAction.Tab6,
        [new(Key.Digit7, KeyModifiers.Alt)] = TerminalAction.Tab7,
        [new(Key.Digit8, KeyModifiers.Alt)] = TerminalAction.Tab8,
        [new(Key.Digit9, KeyModifiers.Alt)] = TerminalAction.LastTab,
        [new(Key.T, _ctrlAlt | KeyModifiers.Shift)] = TerminalAction.MovePaneToTab,
        [new(Key.O, _ctrlShift)] = TerminalAction.SplitRight,
        [new(Key.E, _ctrlShift)] = TerminalAction.SplitDown,
        [new(Key.Left, _ctrlAlt)] = TerminalAction.FocusLeft,
        [new(Key.Right, _ctrlAlt)] = TerminalAction.FocusRight,
        [new(Key.Up, _ctrlAlt)] = TerminalAction.FocusUp,
        [new(Key.Down, _ctrlAlt)] = TerminalAction.FocusDown,
        [new(Key.Enter, _ctrlShift)] = TerminalAction.ZoomSplit,
        [new(Key.C, _ctrlShift)] = TerminalAction.Copy,
        [new(Key.V, _ctrlShift)] = TerminalAction.Paste,
        [new(Key.F, KeyModifiers.Control)] = TerminalAction.Search,
        [new(Key.F, _ctrlShift)] = TerminalAction.Search,
        [new(Key.PageUp, KeyModifiers.Shift)] = TerminalAction.ScrollPageUp,
        [new(Key.PageDown, KeyModifiers.Shift)] = TerminalAction.ScrollPageDown,
        [new(Key.Home, KeyModifiers.Shift)] = TerminalAction.ScrollTop,
        [new(Key.End, KeyModifiers.Shift)] = TerminalAction.ScrollBottom,
        [new(Key.Equal, _ctrlShift)] = TerminalAction.IncreaseFont,
        [new(Key.Equal, _ctrl)] = TerminalAction.IncreaseFont,
        [new(Key.NumpadAdd, _ctrl)] = TerminalAction.IncreaseFont,
        [new(Key.Minus, _ctrl)] = TerminalAction.DecreaseFont,
        [new(Key.NumpadSubtract, _ctrl)] = TerminalAction.DecreaseFont,
        [new(Key.Digit0, _ctrl)] = TerminalAction.ResetFont,
        [new(Key.Numpad0, _ctrl)] = TerminalAction.ResetFont,
        [new(Key.Enter, _ctrl)] = TerminalAction.FullScreen,
        [new(Key.Comma, _ctrl)] = TerminalAction.Settings,
        [new(Key.Comma, _ctrlShift)] = TerminalAction.TabMenu,
        [new(Key.Period, _ctrlShift)] = TerminalAction.TabList,
        [new(Key.Space, _ctrlShift)] = TerminalAction.SelectText,
    };

    private const KeyModifiers _command = KeyModifiers.Meta;
    private const KeyModifiers _commandShift = KeyModifiers.Meta | KeyModifiers.Shift;
    private const KeyModifiers _commandOption = KeyModifiers.Meta | KeyModifiers.Alt;
    private static readonly Dictionary<TerminalChord, TerminalAction> _macDefaults = new()
    {
        [new(Key.T, _command)] = TerminalAction.NewTab,
        [new(Key.N, _command)] = TerminalAction.NewWindow,
        [new(Key.W, _command)] = TerminalAction.CloseTab,
        [new(Key.W, _commandShift)] = TerminalAction.CloseWindow,
        [new(Key.Tab, _ctrl)] = TerminalAction.NextTab,
        [new(Key.Tab, _ctrlShift)] = TerminalAction.PreviousTab,
        [new(Key.Right, _commandShift)] = TerminalAction.NextTab,
        [new(Key.Left, _commandShift)] = TerminalAction.PreviousTab,
        [new(Key.Left, _commandOption | KeyModifiers.Shift)] = TerminalAction.MoveTabLeft,
        [new(Key.Right, _commandOption | KeyModifiers.Shift)] = TerminalAction.MoveTabRight,
        [new(Key.Digit1, _command)] = TerminalAction.Tab1,
        [new(Key.Digit2, _command)] = TerminalAction.Tab2,
        [new(Key.Digit3, _command)] = TerminalAction.Tab3,
        [new(Key.Digit4, _command)] = TerminalAction.Tab4,
        [new(Key.Digit5, _command)] = TerminalAction.Tab5,
        [new(Key.Digit6, _command)] = TerminalAction.Tab6,
        [new(Key.Digit7, _command)] = TerminalAction.Tab7,
        [new(Key.Digit8, _command)] = TerminalAction.Tab8,
        [new(Key.Digit9, _command)] = TerminalAction.LastTab,
        [new(Key.T, _commandOption | KeyModifiers.Shift)] = TerminalAction.MovePaneToTab,
        [new(Key.D, _command)] = TerminalAction.SplitRight,
        [new(Key.D, _commandShift)] = TerminalAction.ClosePane,
        [new(Key.D, _commandOption)] = TerminalAction.SplitDown,
        [new(Key.Left, _commandOption)] = TerminalAction.FocusLeft,
        [new(Key.Right, _commandOption)] = TerminalAction.FocusRight,
        [new(Key.Up, _commandOption)] = TerminalAction.FocusUp,
        [new(Key.Down, _commandOption)] = TerminalAction.FocusDown,
        [new(Key.Enter, _commandShift)] = TerminalAction.ZoomSplit,
        [new(Key.C, _command)] = TerminalAction.Copy,
        [new(Key.V, _command)] = TerminalAction.Paste,
        [new(Key.F, _command)] = TerminalAction.Search,
        [new(Key.PageUp, _command)] = TerminalAction.ScrollPageUp,
        [new(Key.PageDown, _command)] = TerminalAction.ScrollPageDown,
        [new(Key.Home, _command)] = TerminalAction.ScrollTop,
        [new(Key.End, _command)] = TerminalAction.ScrollBottom,
        [new(Key.Equal, _command)] = TerminalAction.IncreaseFont,
        [new(Key.Equal, _commandShift)] = TerminalAction.IncreaseFont,
        [new(Key.NumpadAdd, _command)] = TerminalAction.IncreaseFont,
        [new(Key.Minus, _command)] = TerminalAction.DecreaseFont,
        [new(Key.NumpadSubtract, _command)] = TerminalAction.DecreaseFont,
        [new(Key.Digit0, _command)] = TerminalAction.ResetFont,
        [new(Key.Numpad0, _command)] = TerminalAction.ResetFont,
        [new(Key.F, _command | _ctrl)] = TerminalAction.FullScreen,
        [new(Key.Comma, _command)] = TerminalAction.Settings,
        [new(Key.Comma, _commandShift)] = TerminalAction.TabMenu,
        [new(Key.Period, _commandShift)] = TerminalAction.TabList,
        [new(Key.Space, _commandShift)] = TerminalAction.SelectText,
    };

    private readonly Dictionary<TerminalChord, TerminalAction> _standard;

    internal TerminalActions(bool? macOS = null) => _standard = (macOS ?? OperatingSystem.IsMacOS()) ? _macDefaults : _defaults;

}
