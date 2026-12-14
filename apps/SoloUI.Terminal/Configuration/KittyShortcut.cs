using SoloUI.Input;

namespace SoloUI.Terminal.Configuration;

internal static class KittyShortcut
{
    internal static void Bind(TerminalActions actions, ReadOnlySpan<char> value)
    {
        var (key, actionText) = TerminalProfileLoader.Split(value);
        if (actionText.Length == 0)
        {
            actions.Bind(ReadChord(key), null, "Kitty map");
            return;
        }

        var (name, arguments) = TerminalProfileLoader.Split(actionText);
        Bind(actions, key, name, arguments, "Kitty map");
    }

    internal static void BindGhostty(TerminalActions actions, ReadOnlySpan<char> value)
    {
        int separator = value.IndexOf('=');
        if (separator <= 0) { throw new FormatException("Expected keybind = chord=action."); }
        string chord = value[..separator].Trim().ToString();
        var action = value[(separator + 1)..].Trim();
        int argument = action.IndexOf(':');
        if (argument < 0) { Bind(actions, chord, action.ToString(), "", "Ghostty keybind"); }
        else { Bind(actions, chord, action[..argument].ToString(), action[(argument + 1)..].ToString(), "Ghostty keybind"); }
    }

    private static void Bind(TerminalActions actions, string key, string name, string arguments, string origin)
    {
        var chord = ReadChord(key);
        if (ReadAction(name, arguments) is not { } action)
        {
            throw new FormatException($"Unsupported Kitty action or arguments for '{name}'.");
        }
        actions.Bind(chord, action, origin);
    }

    internal static TerminalChord ReadChord(string text)
    {
        var keys = text.Split('+');
        KeyModifiers modifiers = KeyModifiers.None;
        for (int index = 0; index < keys.Length - 1; index++)
        {
            var modifier = keys[index].ToLowerInvariant() switch
            {
                "ctrl" or "control" => KeyModifiers.Control,
                "shift" => KeyModifiers.Shift,
                "alt" or "opt" or "option" => KeyModifiers.Alt,
                "super" or "cmd" or "command" or "meta" => KeyModifiers.Meta,
                _ => KeyModifiers.None,
            };
            if (modifier == KeyModifiers.None || (modifiers & modifier) != 0)
            {
                throw new FormatException("Expected a single key chord with distinct supported modifiers.");
            }
            modifiers |= modifier;
        }

        if (ReadKey(keys[^1]) is not { } key)
        {
            throw new FormatException("Expected a single supported key in map.");
        }
        return new(key, modifiers);
    }

    private static Key? ReadKey(string name)
    {
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) { return Key.Digit0 + (name[0] - '0'); }
        if (name.Equals("esc", StringComparison.OrdinalIgnoreCase)) { return Key.Escape; }
        if (name.Equals("return", StringComparison.OrdinalIgnoreCase)) { return Key.Enter; }
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || name.Contains(',', StringComparison.Ordinal)) { return null; }
        return Enum.TryParse(name.Replace("_", "", StringComparison.Ordinal), ignoreCase: true, out Key key)
            && key != Key.None && Enum.IsDefined(key) ? key : null;
    }

    private static TerminalAction? ReadAction(string name, string arguments)
    {
        if (arguments.Length != 0)
        {
            return name switch
            {
                "goto_tab" when arguments is [>= '1' and <= '8'] => TerminalAction.Tab1 + (arguments[0] - '1'),
                "neighboring_window" => ReadNeighbor(arguments),
                "copy_to_clipboard" when arguments == "plain" => TerminalAction.Copy,
                _ => null,
            };
        }

        return name switch
        {
            "new_tab" => TerminalAction.NewTab,
            "close_tab" => TerminalAction.CloseTab,
            "close_window" => TerminalAction.CloseWindow,
            "close_pane" => TerminalAction.ClosePane,
            "new_os_window" => TerminalAction.NewWindow,
            "next_tab" => TerminalAction.NextTab,
            "previous_tab" => TerminalAction.PreviousTab,
            "move_tab_backward" => TerminalAction.MoveTabLeft,
            "move_tab_forward" => TerminalAction.MoveTabRight,
            "copy_to_clipboard" => TerminalAction.Copy,
            "paste_from_clipboard" => TerminalAction.Paste,
            "search_scrollback" => TerminalAction.Search,
            "find_next" => TerminalAction.FindNext,
            "find_previous" => TerminalAction.FindPrevious,
            "settings" => TerminalAction.Settings,
            "scroll_page_up" => TerminalAction.ScrollPageUp,
            "scroll_page_down" => TerminalAction.ScrollPageDown,
            "scroll_home" => TerminalAction.ScrollTop,
            "scroll_end" => TerminalAction.ScrollBottom,
            "toggle_fullscreen" => TerminalAction.FullScreen,
            _ => null,
        };
    }

    private static TerminalAction? ReadNeighbor(string direction) => direction switch
    {
        "left" => TerminalAction.FocusLeft,
        "right" => TerminalAction.FocusRight,
        "top" => TerminalAction.FocusUp,
        "bottom" => TerminalAction.FocusDown,
        _ => null,
    };
}
