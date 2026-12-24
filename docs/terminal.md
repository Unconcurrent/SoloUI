# SoloUI Terminal

SoloUI Terminal runs a separate shell in each tab or split pane. Each pane has its own scrollback, search and selection.
A tab shows its remembered name when one is set. Otherwise it shows the title reported by its shell or application. A new tab running the system shell starts with the title **SoloTerm**.

To embed the grid in another SoloUI application, use [TerminalControl](controls/terminal-control.md).

## Build and launch

Run these commands from the repository root with the .NET 10 SDK. The self-contained builds below include the .NET 10.0.12 runtime.

### Windows x64

In PowerShell, publish to a new directory and start the executable from it. Keep the whole directory together when copying or archiving it.

```powershell
dotnet publish apps/SoloUI.Terminal/SoloUI.Terminal.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.12 -warnaserror -o out/terminal-win-x64
.\out\terminal-win-x64\SoloUI.Terminal.exe
```

### Linux x64

Use a Linux shell with a C compiler, C library development headers and a graphical session. Build the PTY helper into the publish directory so it is beside the executable.

```sh
dotnet publish apps/SoloUI.Terminal/SoloUI.Terminal.csproj -c Release -r linux-x64 --self-contained -p:RuntimeFrameworkVersion=10.0.12 -warnaserror -o out/terminal-linux-x64
cc -std=c11 -Wall -Wextra -Werror -O2 apps/SoloUI.Terminal/Platform/Unix/pty.c -o out/terminal-linux-x64/soloui-pty -lutil
./out/terminal-linux-x64/SoloUI.Terminal
```

## Use the terminal

With the built-in profile, the first tab opens your account's login shell on macOS, Bash when available on Linux, or PowerShell on Windows. Windows prefers PowerShell 7 and falls back to Windows PowerShell when available. To choose another installed shell, open the menu beside **+** in the tab strip and choose **Settings**.

Type a shell command and press Enter. On macOS, use Command+T to open a tab and Command+D to split right. On Windows and Linux, use Ctrl+Shift+T and Ctrl+Shift+O. Closing the last tab closes its window when no hidden tabs remain.

Choose **Hide** from a tab's menu to keep it running offscreen. A number beside **+** and its down arrow lists hidden tabs;
choose a tab and **Show** to select it again, or **Close** to end it. The number disappears at zero. Hiding the last visible
tab leaves an empty workspace with those actions. Hidden terminals retain their layout, output and scripting events on
Windows, macOS and Linux, including Wayland and X11. Hidden ordinary tabs remain part of session restoration.

Scripts and extensions can create hidden tabs with `window.createTab({ hidden: true })`. Such tabs belong to the script
invocation or extension runtime: they close when that owner ends, including after a user chooses **Show**. They are not
saved for restoration. Hiding an existing ordinary tab never transfers its ownership to a script.

On macOS, the tabs share the title bar with the window controls. A closable tab shows its Close button on the left when selected or hovered. Select or drag a tab using the rest of its header. The SoloTerm menu beside **+** uses the terminal window's background opacity and blur settings.

On Windows, a console that opens its own SoloTerm window through the default-terminal picker keeps accepting input while any client is attached. Its pane closes when the console ends, and any other panes stay open. Windows Console Host handles delegated launches without an interactive desktop.

When the current SoloTerm release owns both the Windows default-terminal host and the installed `soloterm` command,
a graphical launch releases its redundant SoloTerm launcher console, including a launcher tab forwarded into an existing
window. Caller-provided terminals, older hosts and consoles owned by other products stay attached.
Command-line output, redirected streams and the command's final exit status keep their normal behavior, including help,
invalid arguments and extension commands.

On Linux, the tabs share SoloTerm's custom title bar with the available window controls. With KDE Breeze, the whole row follows the desktop's active and inactive caption colors, and the terminal icon opens the desktop's **Window menu**. You can also open a supported desktop menu with Alt+Space or by right-clicking the blank title area. When the pin is available on X11, click it to keep the terminal on all desktops. Click it again to move the terminal to the current desktop. On Wayland, use the workspace actions offered by the compositor in the window menu.

SoloTerm uses a wider minimum tab size when the visible title bar can fit it. Tabs use compact widths and the tab list when the row gets crowded, leaving room for the window controls. On Linux only, the tab bar also takes the pixels left after fitting whole terminal rows during vertical resize, with Breeze and every other caption style, so a partial row does not leave an empty strip below the terminal. On Windows and macOS the tab bar keeps the same height at every window size, and the remainder stays below the rows.

Enabled packages can add content tabs under **New tab → Extension views**. Select, reorder and close an extension tab like any other tab. Reopen it from the same menu when you want a fresh view. [Extension guide](../apps/SoloUI.Terminal/Extensions/EXTENSIONS.md)

### Dock and undock a live tab

Drag a terminal tab into the work area. SoloTerm previews another terminal tab, starting with the previously selected tab when possible. To target a different tab, move over its header before entering the work area. Move to an edge of the destination pane and release over the shaded split preview. At a corner the nearer edge wins. An exact tie docks to the left or right.

Drag the divider to resize the split. The divider stays visible when the terminal background is translucent. On Linux the tab bar grows to absorb partial rows. Split panes start directly at their top edge, and any row remainder the tab bar does not take expands their visible **Move pane** control below the grid. This keeps complete rows and different zoom levels without empty bands. Click **Return** in the caption to restore the docked tab beside its host tab. When several groups are docked, the return labels include their pane locations. Focus a docked group for its direct action, or click **Return tab…** from the host pane to choose a group. Highlighting a return choice outlines the panes it will move. The tab menu offers the same choices and opens with Ctrl+Shift+Comma on Windows and Linux or Command+Shift+Comma on macOS.

Drag the **Return** button to choose a different position in the tab bar or move the group to another pane edge. The original tab name follows the pointer. The shaded area accepts the drop, and the insertion line shows the new tab position. The remaining pane expands into the vacated space. Both sides keep their original shells, scrollback and selection. Press Escape or release away from a preview to cancel. Switching focus between split terminals keeps their sizes and terminal grids stable.

Every split pane also has a grip in the narrow band below its terminal. Drag that grip to an insertion line in the
tab strip to make the pane a tab, or to another pane's shaded edge to move the split. Click the grip, choose
**Move to new tab** from the pane's right-click menu, or press Ctrl+Alt+Shift+T (Command+Option+Shift+T on macOS)
to place that pane beside its current tab. **Return** also works for split-created panes; docked groups retain their
original Return action. Process, scrollback, pane identity and text size follow the move. Escape, lost capture and
an unshaded drop cancel it. Outside-window tab dragging is not supported.

On Windows, choose **New elevated tab** from the plus menu to open the configured shell as Administrator. Windows handles consent. A shield identifies each elevated tab. A separate checked shield beside the menu action shows that the window can reuse its current authorization. Closing the window ends that authorization.

To find earlier output, press Command+F on macOS or Ctrl+F or Ctrl+Shift+F on Windows and Linux. Type a query and press Enter. Escape returns focus to the pane. To copy output, select it with the pointer or start keyboard selection with Command+Shift+Space on macOS or Ctrl+Shift+Space on Windows and Linux. Use the arrow keys to extend the keyboard selection. Copy with Command+C on macOS or Ctrl+Shift+C on Windows and Linux.

Output keeps the selection active in its pane. It follows scrollback, wrapping changes and identifiable movement in a full-screen redraw. If the display replaces the text or the new location is ambiguous, the selection stays on the closest retained cells. Copy uses the currently highlighted text. Right-click a selection to copy and clear it.

Use the wheel, touchpad, or the scrollbar at the right edge of a pane to read earlier output. Click the track to page or drag the thumb to a position. Command+End on macOS or Shift+End on Windows and Linux returns to live output. The pane keeps your reading position while new output arrives, as long as that position is still in scrollback.

Pass `--config path/to/kitty.conf` to load a profile, and `--directory path/to/work` to set the launch directory. The profile supports shell, font, colors and selected key mappings. Shells can report a local working directory for new tabs and splits with OSC 7. [Profile settings and mappings](terminal-profile.md) · [Shell integration](terminal-shell-integration.md)

### Update SoloTerm

The standard installed application checks for a newer compatible stable release after startup and every 15 minutes while open. It downloads, verifies and stages the update without opening a dialog or disturbing your shells. The recorded runtime line is preserved. Portable copies, development builds and ordinary CLI commands do not activate automatic updates.

Open **Settings** and choose **Check for updates** to see the shared status, check immediately or cancel a staged update. Closing this status dialog leaves automatic preparation running. A verified update remains staged through an offline connection or a failed or declined installation.

Once the installer owns an update, the panel reports that it is applying and offers Refresh status instead of cancellation. If another operation temporarily owns the stage, it reports that the stage is unavailable; nothing is cancelled.

On macOS, **SoloTerm → Check for updates** opens the same status panel.

Keep working, then close your terminal windows and let their shells exit normally. The staged update is handed to the existing installer at normal exit. Windows system installation may request UAC authorization; Linux system installation uses PolicyKit; macOS uses its normal administrator authorization. A busy installation or declined authorization leaves the update staged for a later normal exit or restart. A staged version is not yet the active installed version.

On Linux and macOS, `soloterm update` explicitly downloads and stages the compatible feed release, then starts the installed signed updater. `soloterm update SIGNED_RELEASE.zip` remains available for an existing signed archive. System installations use their trusted system helper; user installations use the trusted bootstrap retained under their own installation. Older installations need the current signed bootstrap once before automatic feed updates are available.

## Default shortcuts

These shortcuts apply to the built-in profiles. You can change them under **Settings → Shortcuts**.

| Action | Windows and Linux | macOS |
| --- | --- | --- |
| Open tab | Ctrl+Shift+T | Command+T |
| Close tab | Ctrl+Shift+W | Command+W |
| Open window | Ctrl+Shift+N | Command+N |
| Next tab | Ctrl+Tab, Ctrl+Page Down, or Ctrl+Shift+Right | Ctrl+Tab or Command+Shift+Right |
| Previous tab | Ctrl+Shift+Tab, Ctrl+Page Up, or Ctrl+Shift+Left | Ctrl+Shift+Tab or Command+Shift+Left |
| Select tabs 1 through 8 | Alt+1 through Alt+8 | Command+1 through Command+8 |
| Select last tab | Alt+9 | Command+9 |
| Open tab list | Ctrl+Shift+Period | Command+Shift+Period |
| Move tab left or right | Ctrl+Shift+Page Up or Ctrl+Shift+Page Down | Command+Option+Shift+Left or Command+Option+Shift+Right |
| Split right or down | Ctrl+Shift+O or Ctrl+Shift+E | Command+D or Command+Option+D |
| Move a split pane to a new tab | Ctrl+Alt+Shift+T | Command+Option+Shift+T |
| Focus a split | Ctrl+Alt+arrow keys | Command+Option+arrow keys |
| Zoom or restore a split | Ctrl+Shift+Enter | Command+Shift+Enter |
| Copy | Ctrl+Shift+C | Command+C |
| Paste | Ctrl+Shift+V | Command+V |
| Find | Ctrl+F or Ctrl+Shift+F | Command+F |
| Scroll a page up or down | Shift+Page Up or Shift+Page Down | Command+Page Up or Command+Page Down |
| Jump to the start or end of scrollback | Shift+Home or Shift+End | Command+Home or Command+End |
| Increase font size | Ctrl+=, Ctrl+Shift+=, or Ctrl+Numpad Add | Command+=, Command+Shift+=, or Command+Numpad Add |
| Decrease font size | Ctrl+- or Ctrl+Numpad Subtract | Command+- or Command+Numpad Subtract |
| Reset font size | Ctrl+0 or Ctrl+Numpad 0 | Command+0 or Command+Numpad 0 |
| Toggle fullscreen | Ctrl+Enter | Ctrl+Command+F |
| Start keyboard text selection | Ctrl+Shift+Space | Command+Shift+Space |
| Open Settings | Ctrl+Comma | Command+Comma |

## Verified hosts and compatibility

- The Windows x64 archive ran the extracted executable on a private Win32 desktop. Verification covered `cmd.exe`, PowerShell, native console input and resize, and Vim through WSL. The app-local ConPTY provider supports Kitty keyboard disambiguation (flag 1) when an application requests it. Vim through WSL verified distinct Ctrl+I and Tab input on x64. Inbox ConPTY reports flags zero and uses legacy input.
- The Linux x64 package ran the published executable and PTY helper with Bash on private X11 and headless Weston Wayland displays in Ubuntu WSL2. The Wayland replay verified native frames and close through an injected toplevel event. Separate Linux verification covered interactive Bash and Vim, resize, scrollback and negotiated Kitty key reporting.
- The macOS arm64 framework-dependent and NativeAOT builds exercised AppKit tab selection, tab Close, window resize and first input to the original zsh pane. The native replay used injected pointer and keyboard events.

Kitty remote control, kittens and the image protocol are outside the supported subset. [Kitty compatibility details](terminal-shell-integration.md#kitty-compatibility-boundary)

Hold Ctrl over a visible URL or file path to underline it, then click to open it with the desktop's registered handler.
The terminal accepts complete whitespace-delimited HTTP and HTTPS URLs and existing local files. Use an absolute path,
a directory-qualified relative path, or a filename with an extension. Use `./` for names without an extension. Each
pane resolves relative paths from its launch directory and its latest valid OSC 7 directory report. Remote filesystem
paths, path expansion, whitespace inside paths and tokens split across display rows are unsupported.
