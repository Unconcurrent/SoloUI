# SoloUI Terminal profiles

Open the menu beside **+** in the tab strip and choose **Settings**. The default shortcut is Command+Comma on macOS and Ctrl+Comma on Windows and Linux. Under **Preferences → Appearance**, choose a bundled font or select **Custom Font** to choose an installed font. Set **Font Size (pt)** to 6–36 points. Fractions such as `12.5` work, and the default is 11 points. Both samples preview the draft font and size. Save applies font preferences to future launches using the default profile. Open panes and panes that inherit their appearance are unchanged. Zoom shortcuts change only the active pane. Reset text size returns it to its loaded profile size. New tabs and splits in an open window read the current shell and starting-directory preferences. Running shells keep their current process and directory.

With no configuration option, SoloTerm reads its per-user profile when present and uses built-in defaults otherwise. Preferences save to this file. Shortcuts follow the profile used by the pane that opened Settings.

- Linux uses `$XDG_CONFIG_HOME/soloterm/config`, falling back to `~/.config/soloterm/config`.
- macOS uses `~/Library/Application Support/soloterm/config`.
- Windows uses `%APPDATA%\soloterm\config`.

Use `soloterm --config path/to/kitty.conf` to load an explicit Kitty-format profile, or `soloterm --config NONE` for built-in defaults. New windows inherit either override. An optional `--directory` takes precedence and applies to the initial shell and new tabs, splits and windows.

Use `soloterm --help` or `soloterm -h` to list launch options and `soloterm --version` to print the release version. These options print to standard output and exit before starting a terminal. `-c` is short for `--config`. `-d` and `--working-directory` are aliases for `--directory`. Long options with values accept both `--option value` and `--option=value`. Use the equals form for values that begin with a dash. An explicit directory is resolved relative to the launcher's working directory. With no explicit directory, **Inherited** uses the current reported directory of the source pane when available and otherwise the caller's directory. **Manual** uses an absolute directory. Clearing the Manual field fills it from Inherited when you select Manual or save. If a saved shell or directory becomes unavailable, new shells use the platform shell or inherited directory and show a notice.

### Window backdrop

**Background opacity** changes the terminal background without fading text or tab controls. The profile setting
`background-opacity` accepts a whole percentage from 0 (fully transparent background) to 100 (opaque, the default).
`background-blur` accepts 0 (off, the default) through 100. With a system preset, any nonzero value enables the
effect and the desktop controls its strength. An opaque terminal background covers the blur.

On Windows the default opaque terminal background has a subtle charcoal gradient. An explicit `background` color or a
custom backdrop uses a solid terminal background. Saving backdrop settings updates the existing panes in that
window. Each visible pane keeps its own background color, including at the window edge. A shell's color override
remains in effect in that pane until the shell resets it. Opacity is applied once across the terminal body, including
the resize insets and the space around panes. The caption and tabs follow the Windows SoloTerm preset.

Settings shows what the current window can use. Save applies changes to that window when its desktop supports
live updates. Some presentation paths need a new window for transparency. Saved preferences are retained when
the desktop cannot apply them.

### Restore sessions

In **Settings → Sessions**, turn on **Restore terminal sessions on startup** to keep window groups, open tabs, working directories and retained terminal text on this computer. An ordinary launch after all SoloTerm windows close reopens the saved groups. An unzoomed pane picks up the profile's saved font size, and a zoomed pane keeps its relative adjustment within the supported range. **New window** and command launches keep their own behavior. Close a tab or pane to remove it from the saved group. **Forget this window** leaves it open and removes it from the next restart. **Clear saved sessions** forgets the saved windows. It removes inactive files immediately. Open shells continue normally, and SoloTerm removes their saved files when their windows close. Turning restoration off uses the same cleanup.

Restored text is scrollback. Prior commands and processes are never rerun. A saved command tab offers to start a new shell. A saved elevated tab asks for normal Windows consent and keeps its output and retry action if consent is refused.

On Wayland, a compositor that offers XDG session management may also restore a window's position, size and state during startup. The compositor chooses which details it restores. SoloTerm keeps its saved size and maximize preference as a fallback.

With session restoration enabled, new interactive Zsh, Bash, and Fish shells record commands in a separate history for each pane. Restart SoloTerm and press Up in a restored pane to recall that pane’s commands. Commands from an existing shared history stay in their original file. Shell history filters and disabled history settings still apply.

PowerShell 7 panes using the default PSReadLine history location also keep their own history. Explicit PSReadLine history locations, SaveNothing, and PSReadLine key bindings stay in effect. SaveAtExit preserves commands PowerShell saved on its own exit. Output can contain private text, including command echoes. Save only the sessions you want to retain.

Use `soloterm --title="Build notes" --hold -e tool "two words" "" --literal` to run a command. Put terminal options before `-e` or `--`. Both forms take an executable, resolve a bare program name on PATH, and pass all remaining arguments directly to that program, including `--help` and `--version`. To use shell syntax, explicitly launch a shell. `--hold` keeps the initial command's output visible after exit until you dismiss it. The launch title applies to the initial tab until the first nonempty shell title. A later empty report restores the numbered shell title. New tabs, splits and windows start interactive shells under the selected profile.

### Remember a tab name

Right-click a tab or its row in the tab overflow menu and choose **Rename Tab…**. The dialog shows the directory that will remember the name and the current automatic title. **Cancel** keeps the previous name. **Use Automatic Name** in the same menu clears the saved name for that directory. You can name a tab without selecting it or leaving the pane you were typing in.

For the selected tab, press Ctrl+Shift+Comma (Command+Shift+Comma on macOS). Open the full tab list with Ctrl+Shift+Period (Command+Shift+Period on macOS) at any width. The tab-strip chevron also opens it when tabs overflow or become too narrow to show an identifying title. To rename from the list, highlight a row and press the Menu key or Shift+F10. You can rebind the tab list, tab menu, rename and reset commands in **Settings → Shortcuts**.

Names follow the active pane in a split and match its host and full directory. Two directories with the same leaf name can keep different names. New tabs and later launches using the same profile pick up the saved name. The dialog identifies the launch directory when the shell has yet to report its working directory. A directory change while the dialog is open leaves its displayed save target intact. `--config NONE` uses automatic titles.

For an SSH session, a remote directory report or a shell title like `user@server: ~/project` supplies a separate name for that remote location. The rename dialog shows the server and path. A directory report takes precedence over titles from the same remote host. A title from a different host can switch the naming location during nested SSH. A local directory report or a recognized local shell title restores local naming when SSH exits. After a title-only return, later local titles with absolute paths update the naming directory until the shell supplies a local directory report. A home-relative local title can reuse the last reported local directory for the pane.


```text
font_family Consolas
font_size 12
foreground #eeeecc
background #123456
map f6 new_tab
map ctrl+shift+t
```

Settings keeps your chosen font name. If the family is absent or has no usable face on this system, the preview and new
terminals use JetBrains Mono and Settings shows the fallback.

The example adds F6 and releases Ctrl+Shift+T to the child on Windows and Linux. On macOS, use `map super+t` to release the default Command+T chord. A map applies to one chord. Later entries for the same chord win. Unmentioned chords keep the built-in shortcuts. The same supported actions also accept Ghostty entries such as `keybind = ctrl+shift+right=next_tab`. A Ghostty action argument uses a colon, as in `copy_to_clipboard:plain`. Use `ctrl`, `shift`, `alt` or `super` with a letter, digit or named key such as `f6`, `page_down` or `enter`.

Supported actions are `new_tab`, `close_tab`, `new_os_window`, `next_tab`, `previous_tab`, `move_tab_backward`, `move_tab_forward`, `goto_tab 1` through `goto_tab 8`, `neighboring_window left|right|top|bottom`, `copy_to_clipboard`, `paste_from_clipboard`, `settings`, `search_scrollback`, `find_next`, `find_previous`, `scroll_page_up`, `scroll_page_down`, `scroll_home`, `scroll_end` and `toggle_fullscreen`. Search uses SoloUI’s built-in scrollback search.


### Shortcuts

Open **Settings → Shortcuts** to search by command or key. Select a command and choose **Add shortcut**. Press the chord you want to use, or press Escape to leave capture. When a chord already has an owner, keep that binding or move it to the selected command. You can remove one chord, clear the command's bindings, or restore its platform defaults. Save applies the changes to the active profile and its open panes. Cancel leaves the profile unchanged. An explicit `--config FILE` edits that file's shortcuts. `--config NONE` shows built-in shortcuts for reference.

SoloTerm reserves no function keys for terminal commands by default. F1 through F12 use the ordinary legacy sequences. F13 through F24 can also reach an application that enables the Kitty keyboard protocol, provided the host delivers those keys. Native desktop key assignments can apply before SoloTerm receives an event. A user binding takes precedence while its command is available in the current focus scope.

Manual command overrides use `shortcut = NewTab F6,ctrl+shift+T`, `shortcut = NewTab none` or `shortcut = NewTab default`. These override that command's imported bindings. Use the editor to resolve shared chords. Imported maps keep their established last-valid-entry order. Registered extension commands appear under their package name. An unloaded package's saved binding remains visible as unavailable. The terminal receives that chord until the package returns.

**Move to new tab** is listed under Panes and defaults to Ctrl+Alt+Shift+T on Windows and Linux or
Command+Option+Shift+T on macOS. Its profile command is `MovePaneToTab`, for example
`shortcut = MovePaneToTab ctrl+shift+Y`. It moves the focused split pane without restarting its shell.

**Check for updates** can be assigned a shortcut in the editor. Its manual profile command is `CheckForUpdates`.

The default is the bundled JetBrains Mono at 11 points. Use a literal font family and a size from 6 to 36 points to override it. Colors accept `#RGB` or `#RRGGBB`. Blank lines and lines beginning with `#` are comments. Use `shell .` for the platform default, or set `shell` to an executable followed by separate arguments. Single or double quotes preserve spaces and empty arguments. Double quotes accept escaped quotes and backslashes. For Windows paths ending in a backslash, use single quotes. The loader passes argument values literally. **Default shell** offers the installed shells and WSL distributions. Windows prefers PowerShell 7 when available and otherwise Windows PowerShell. Linux prefers Bash when available. macOS uses your account's login shell when available, such as zsh. Choose **Profile shell** to use an existing shell command from the profile. For example:

```text
shell 'C:\Program Files\PowerShell\7\pwsh.exe' -NoLogo -NoProfile
```

Unsupported settings and malformed values produce a diagnostic on standard error with the source line. A later malformed line leaves the last valid setting in effect. An explicit unreadable file or invalid launch directory stops startup. The subset covers the options above. Includes, startup sessions, shell expansion, multi-key maps and arbitrary mapped commands produce diagnostics.

Terminal keeps up to 10,000 scrollback rows per pane and uses the same wheel and touchpad behavior as other SoloUI controls. Ghostty's `scrollback-limit` and `mouse-scroll-multiplier` settings produce unsupported-setting diagnostics.

[Kitty configuration](https://sw.kovidgoyal.net/kitty/conf/) · [Kitty actions](https://sw.kovidgoyal.net/kitty/actions/) · [Kitty invocation](https://sw.kovidgoyal.net/kitty/invocation/)

Command+F on macOS or Ctrl+F or Ctrl+Shift+F on Windows and Linux opens Find in the active pane. A single-line selection seeds the query. The overlay searches
scrollback and wrapped lines as you type. Alt+C toggles case sensitivity, Alt+W toggles whole-word matching, and
Alt+R toggles regular expressions. On macOS, use Option instead of Alt for these three shortcuts. Use the Previous and Next buttons or assign each command a shortcut. In the Find field, Enter goes to the previous
match and Shift+Enter goes to the next. Up and Down recall queries. Drag the left edge to resize the overlay or
double-click it to switch between the default and available width. Escape closes Find and returns focus to the pane.
Opening and closing keep your selection, reading position and grid size. Navigating can reveal a match. If there is
no terminal selection, the navigated match can be copied like selected text.

Set `selection-foreground` and
`selection-background` for selected text. Override any of the 16 ANSI colors
with a line such as `palette 1=#cc0403`.

## Failures and reconnecting

If a command fails, SoloTerm shows a notice and keeps the window open. A pane that fails to parse or paint pauses independently. Use **Resume** to try it again. Output continues to drain into a bounded buffer while paused. The failing chunk may be incomplete and the oldest paused output expires after 4 MiB.

Normal, unelevated local shells run under separate owners on Windows (ConPTY), Linux (X11 and Wayland) and macOS (PTY). Closing a tab deliberately ends its session. If the window process dies, start SoloTerm normally with the same profile. Living detached shells reappear in their saved panes when possible, or as additional tabs. The shell process, its jobs and working directory remain live. The owner keeps up to 4 MiB of recent output in memory for rebuilding primary scrollback. A detached parser reconstructs that history without sending old commands, clipboard requests or replies. The owner remembers the alternate screen, application cursor and keypad, bracketed paste, mouse and focus modes independently of the history buffer. On reattachment SoloTerm restores these modes and briefly changes the grid size to request a fresh screen from a full-screen application. It sends no keystrokes. A program that ignores size changes may still need its own redraw command. Incomplete escape sequences and earlier display state can be lost. The separate **Restore terminal sessions on startup** preference controls saved layouts and transcripts.

Recovery requires the owner and shell to remain alive. It cannot survive a reboot, logout that ends the owner, termination of the entire process tree or a crash in the owner itself. Detached owners have no expiry. Jobs can continue consuming resources until the shell exits or you reconnect and close the tab. An SSH client inside the shell still depends on its remote connection.

- An elevated Windows shell ends when its verified window process dies. **Retry elevation** starts a fresh administrator shell with consent. The original privileged session cannot be claimed by another process.
- A delegated tab displays an existing console program handed over by Windows. SoloTerm cannot reconnect to that program after the handoff is lost.
- Tabs drawn by extensions have no owned shell. Reopening an extension starts a new view and loses its in-memory state.

### Reports

SoloTerm keeps the ten latest reports in the current user's local application data folder under `SoloTerm/Crashes`. On Windows this is under Local AppData, on macOS under Library/Application Support, and on Linux under XDG_DATA_HOME or ~/.local/share. The notice for a refused operation gives the folder. Repeated faults with the same exception type and top frame share one report and notice. The count updates periodically and at clean shutdown. Reports stay local.

A report contains timestamps, version, source revision, system and process resource counters, a built-in operation name, managed exception types and frames, and structural pane state. It excludes exception messages, command lines, environment variables, screen contents and scrollback text. An independent observer records the last available sample if the process ends without a clean shutdown. That sample may be several seconds old. A forced exit and a native fault can look alike. The report includes an exit code where available and does not claim a faulting thread or stack when none was delivered.
