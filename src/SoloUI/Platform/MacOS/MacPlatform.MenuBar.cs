using SoloUI.Controls;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacPlatform
{
    private readonly Dictionary<nint, MenuItem> _menuCommands = [];
    private readonly Dictionary<nint, List<nint>> _menuContents = [];
    private Action<MenuItem>? _activateCommand;
    private MenuBar? _nativeBar;

    public void ConfigureMenuBar(MenuBar bar, Action<MenuItem> activate)
    {
        if (_applicationMenu is not { } menu) return;
        using var pool = new MacAutoreleasePool();
        _nativeBar = bar;
        _activateCommand = activate;
        foreach (var child in bar.Controls)
        {
            if (child is not MenuItem { Submenu: { } submenu } title) continue;
            nint item = AddMenuItem(menu.Main, title.DisplayText);
            Send(item, Selector("setSubmenu:"), BuildMenu(title.DisplayText, submenu));
        }
        bar.IsNative = true;
    }

    private nint BuildMenu(string title, Menu source)
    {
        nint menu = NewMenu(title);
        Send(menu, Selector("setAutoenablesItems:"), (byte)0);
        var handles = _menuContents[menu] = [];
        foreach (var child in source.Controls)
        {
            if (child is Separator) { AddMenuSeparator(menu); continue; }
            if (child is not MenuItem command) continue;
            nint item;
            if (command.Submenu is { } nested)
            {
                item = AddMenuItem(menu, command.DisplayText);
                Send(item, Selector("setSubmenu:"), BuildMenu(command.DisplayText, nested));
            }
            else
            {
                item = AddMenuItem(menu, command.DisplayText, "soloUIMenuCommand:", KeyEquivalent(command.Shortcut), _observer);
                if (command.Shortcut is { } shortcut)
                    Send(item, Selector("setKeyEquivalentModifierMask:"), ModifierMask(shortcut.Resolved));
            }
            handles.Add(item);
            _menuCommands.Add(item, command);
        }
        Send(menu, Selector("setDelegate:"), _observer);
        return menu;
    }

    private static string KeyEquivalent(Shortcut? shortcut) => shortcut?.Key switch
    {
        >= Key.A and <= Key.Z => ((char)('a' + (shortcut.Value.Key - Key.A))).ToString(),
        >= Key.F1 and <= Key.F12 => ((char)(0xf704 + (shortcut.Value.Key - Key.F1))).ToString(),
        Key.Enter => "\r",
        Key.Space => " ",
        _ => ""
    };

    private static nint ModifierMask(KeyModifiers modifiers) =>
        ((modifiers & KeyModifiers.Shift) == 0 ? 0 : 1 << 17) |
        ((modifiers & KeyModifiers.Control) == 0 ? 0 : 1 << 18) |
        ((modifiers & KeyModifiers.Alt) == 0 ? 0 : 1 << 19) |
        ((modifiers & KeyModifiers.Meta) == 0 ? 0 : 1 << 20);

    private bool CanInvoke(MenuItem command) =>
        _nativeBar?.Window is { IsActive: true, IsModalBlocked: false } && command.Bar == _nativeBar && command.IsCommandEligible();

    private void UpdateMenu(nint menu)
    {
        if (!_menuContents.TryGetValue(menu, out var handles)) return;
        foreach (nint item in handles)
        {
            var command = _menuCommands[item];
            using var title = new MacString(command.DisplayText);
            Send(item, Selector("setTitle:"), title.Handle);
            Send(item, Selector("setHidden:"), command.Visible ? (byte)0 : (byte)1);
            Send(item, Selector("setState:"), command.Checked ? (nint)1 : 0);
            Send(item, Selector("setEnabled:"), CanInvoke(command) ? (byte)1 : (byte)0);
        }
    }

    private void InvokeMenuCommand(nint item)
    {
        if (_menuCommands.TryGetValue(item, out var command) && CanInvoke(command)) _activateCommand?.Invoke(command);
    }

    private void RetireMenuBar()
    {
        foreach (nint menu in _menuContents.Keys) Send(menu, Selector("setDelegate:"), (nint)0);
        _menuContents.Clear();
        _menuCommands.Clear();
        _activateCommand = null;
        if (_nativeBar != null) _nativeBar.IsNative = false;
        _nativeBar = null;
    }
}
