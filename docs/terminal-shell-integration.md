# Terminal shell integration

### Saved command history

With session restoration enabled, new interactive Zsh, Bash, and Fish shells use a separate native history for each pane. The Up arrow recalls that pane’s commands after a restart. Shell history filters and disabled history settings still apply. Existing shared history files stay where they are. Restored terminal text and working directories are saved separately.

Fish panes using the default history selection keep their saved commands when `XDG_DATA_HOME` changes. Private sessions and explicitly named Fish histories keep their own behavior. Closing a pane retires its saved history after the shell has finished writing.

If the previous Fish data home is offline, Fish saves new commands in an available data home separately from the earlier history. Reopen the pane after the previous home comes back to recall its saved commands. If no data home is writable, history stays in memory until the shell closes. Clear and Forget remove reachable history and retry unavailable files the next time SoloTerm opens a workspace after the home returns.

Interactive PowerShell 7 also keeps separate history on Windows, macOS and Linux when the shell runs under the same account, PSReadLine is active, and its history path is the platform default. PowerShell 7 appears in Settings when found, or can be configured by its executable path. Custom PSReadLine history paths and filters remain in effect. `SaveNothing` keeps history off, and `SaveAtExit` saves on a normal shell exit.

Tabs and splits opened from a pane can inherit the last local working directory that its shell reported with OSC 7. The initial pane and shells that do not report a directory use the normal process working directory. An explicit `--directory` takes precedence for tabs and splits. The separate new-window command uses its original launch profile.

The bundled interactive Bash, Fish and zsh integrations report the current local directory before the next prompt. When session restore is enabled, each restored pane starts in its last saved local directory if that directory still exists.

A report consists of ESC, `]7;`, an absolute `file://` URI, and BEL or the string terminator ESC followed by a backslash. An empty authority, `localhost` or the actual machine name denotes a local report. Paths with spaces and other URI delimiters need percent encoding. A malformed or foreign report clears the directory available for inheritance. The directory must still exist when the next pane is opened.

For example, this command reports the current PowerShell directory after a successful `Set-Location`. A shell profile can issue the same report from its prompt hook.

```powershell
$uri = ([uri]$PWD.Path).AbsoluteUri
[Console]::Write(([char]27) + ']7;' + $uri + ([char]7))
```

## Windows PowerShell editor selection

For the built-in Windows PowerShell 5.1 choice, SoloTerm uses bundled PSReadLine 2.4.5 when only the inbox 2.0.0 editor is installed. Normal startup profiles still run. If another PSReadLine installation is available, Windows PowerShell and its profiles choose the editor as usual. SoloTerm does not install the bundled module into your PowerShell directories.

## Command activity

SoloTerm installs top-level command hooks on supported interactive Bash 4.4 or later, PowerShell with PSReadLine, Zsh and Fish. Bash also uses the ble.sh command hooks while that editor is attached. The bundled hooks preserve the user's startup and prompt and mark their own OSC 133 start (`C;soloterm=1`) and completion (`D;soloterm=1`). Once the hook reports in, only its markers change foreground activity. Ordinary prompt markers still provide prompt information, including for programs that draw a nested prompt during a command.

Custom launch arguments, WSL distribution shells and incoming console clients can supply ordinary OSC 133 markers. Until a bundled hook reports in, start (`C`) marks work active and prompt or completion (`A`, `B` or `D`) clears it. Without markers, interactive activity is unclassified.

Each tab shows the busy line and protects Close while any of its panes is running foreground work. A returned prompt is idle even if a background job is still running. A foreground `wait` is active until it completes. An explicit command stays busy until its original process exits. Once the shell or original process exits, the pane stops tracking foreground work and can still display its remaining output before applying the configured exit behavior. A transport error ends activity and reports any exit status the pane already received.

The busy line dims after two seconds without a change to live text. A text change in any running pane brightens the line, including in a background tab. Identical redraws, color changes, cursor movement and resizing leave the inactivity timer alone. Both shades indicate running work and keep Close protection active. Extensions see `commandRunning` in both cases.

[OSC 133 shell integration](https://code.visualstudio.com/docs/terminal/shell-integration)

## Kitty compatibility boundary

SoloUI supports the local directory report and the documented startup-profile subset. Kitty’s automatic shell installers are outside this integration. The terminal provides its own tabs, splits, clipboard and scrollback search as UI commands. Kitty `kitten @` commands have no terminal stream or local socket endpoint, and SoloUI provides no non-image kitten executable or action runner. Settings such as `allow_remote_control` and `listen_on` produce unsupported-setting diagnostics when read from a profile. Image protocol support is outside the terminal scope.

On Windows, keyboard negotiation follows the provider that opens the pane. The app-local ConPTY provider accepts only the disambiguation flag (1), verified on x64. Inbox ConPTY reports flags zero and uses legacy input.

[Kitty shell integration](https://sw.kovidgoyal.net/kitty/shell-integration/) · [Kitty directory inheritance](https://sw.kovidgoyal.net/kitty/launch/#cmdoption-launch-cwd) · [Kitty remote control](https://sw.kovidgoyal.net/kitty/remote-control/)

## Clipboard and notifications

Programs can use OSC 52 for plain text or OSC 5522 for MIME transfers. A request for clipboard contents needs approval
from the focused pane unless the user just initiated a paste there. Windows supports plain text and PNG. X11 also
supports the primary selection and common text and image formats. Providers with only a text clipboard accept plain
text transfers. The ordinary Paste action still inserts text unless the program enables MIME paste events.

OSC 99 uses the Linux desktop notification service when available. Capability replies reflect what the running
notification service supports. The Focus action selects the originating pane.
