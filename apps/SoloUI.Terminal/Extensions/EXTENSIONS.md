# SoloTerm extensions

On Apple silicon, the installed framework-dependent and NativeAOT SoloTerm builds both support Extensions and the authoring CLI.

Run `soloterm types --path` to find this guide, the plain TypeScript declarations in `types/soloterm.d.ts`, and the example in `example/`. The declarations describe this release's callable extension API.

Map `soloterm` to `types/soloterm.d.ts`, `dotnet` to `types/dotnet/index.d.ts`, and `dotnet:*` to `types/dotnet/*.d.ts` in your editor's `compilerOptions.paths`. Use absolute paths or copy the declarations beside the project. SoloTerm resolves those imports directly when you load the package. At runtime, import `namespaces`, `types` and `members` from `dotnet` to discover the generated bindings. For example, `members("dotnet:SoloUI.Controls", "ComboBox")` lists the available properties and typed callback.

The installed .NET modules include file and directory operations, paths, byte conversion, streams, string builders, regular expressions, URIs and math. The generated declarations show the supported overloads. Importing a namespace defers native type registration until you access one of its members. Native async methods return promises with typed results. Stream lengths and offsets use `bigint` and bytes use `Uint8Array`. Use `using` or `await using` with the stream bindings to free the native resource before the realm closes.

1. Open the menu beside **+** in the tab strip and choose **Settings**, then **Extensions**. The default Settings shortcut is Command+Comma on macOS and Ctrl+Comma on Windows and Linux. Enter the path to `example/` and choose **Load or reload**.
2. Open the **My Tools** page. The label comes from `message.txt`. The button runs the package's registered command and requests a native desktop notification. The label shows whether the desktop accepted it.
3. Copy the example folder to your workspace before editing it. Change `message.txt`, choose **Load or reload** with the workspace path, and reopen the page. You can also put the files in a ZIP with `index.ts` at the root and load that path.
4. Choose **Disable** on the **Extensions** page to remove the selected package's pages and commands. Close Settings and continue typing in the original pane.

SoloTerm compiles `index.ts` and its relative imports using the embedded TypeScript compiler. Keep other files such as text and data alongside the code and use `ctx.package.readText` to read them. A failed compile or activation keeps the previously loaded version working. Diagnostics identify the source file and location when available. Register pages and commands in `activate`.

This release loads packages for the current SoloTerm process. Name each contribution and return a fresh tree from every Settings page factory. A package's callbacks run on its QuickJS thread. A view's native controls and property operations belong to SoloTerm's UI thread.

### Try the bundled Juju Cat demo

In **Settings → Extensions**, choose **Enable** beside **Juju Cat** and close Settings. The demo opens a tab with an orange pixel-art cat and the supplied soundtrack. Select another tab or window to silence it. Close the tab to stop the demo, or reopen it from **New tab → Extension views → Juju Cat**. **Disable** removes its contribution and closes any open demo tabs. The demo starts disabled in each new SoloTerm host.

### Build an extension tab

Register tabs with `ctx.ui.addTab({ id, title, create })` during activation. Each registration appears under
**New tab → Extension views**. Use `open: "onEnable"` to also open it in the invoking window on a fresh enable.
Every tab has ordinary selection, reordering and Close. Opening a tab again after Close builds a fresh view.
Reload replaces content in open tabs and leaves closed instances closed. Disable closes open views and retires
their callbacks and resources.
Return any embeddable control tree from `create(view)`. Its root fills the tab body. Choose a `ScrollView` if the
content should scroll. Tab IDs and the origin pane are available in the factory.

`view.onActivityChanged` runs after mount and when the tab becomes selected, deselected, active or blocked by a modal.
`view.every` invokes a script callback while the tab is active, skipping ticks when an earlier callback is still
pending. Await its `ready` result and dispose the timer to stop it early. `view.setImage` loads a package PNG or JPEG
into any mounted stock `Image` in the tab. Set the path to `null` to clear it.

`view.playAudio` registers an independent WAVE, MP3 or Ogg Vorbis stream. Pass `loop: true` to repeat it and a gain
between zero and one to set its volume. Playback is scoped to active tabs by default. It starts from the beginning
when the tab becomes active again. Set `whileActive: false` to keep it playing until the tab closes or you call
`stop()`. Registration can succeed before the device opens. Call `state()` on the returned playback handle to read
`idle`, `starting`, `playing`, `ended`, or `failed`, with the error message when present. A failure shows a single
notice with **Retry audio** in the owning view. The handle's `retry()` queues the same attempt when the audio is
eligible to play. Both routes wait for the previous player to retire. Closing or disabling the tab retires its
controls, subscriptions, timers, images and audio. The bundled Juju Cat package shows how TypeScript combines these pieces.

Settings pages use `addSettingsPage`. Its existing `openInTab` option also registers the factory as an ordinary
tab. Earlier packages using `open: "whileEnabled"` in `addTab` or `tabLifecycle: "whileEnabled"` in
`addSettingsPage` open a tab once on fresh enable. The latter creates only a tab. Both forms use ordinary Close
and reopen. Use `addTab`
with `open: "onEnable"` for new registrations that should open automatically. A shipped package can include an
`extension.json` with a `title` to appear with an Enable button under **Settings → Extensions**. Bundled packages
start disabled.

### Build a Settings view with generated controls

Use `types("dotnet:SoloUI.Controls")` from `dotnet` to discover the public embeddable controls. Common choices include `Button`, `ComboBox`, `Grid`, `GroupBox`, `NumericBox`, `ProgressBar`, `ScrollView`, `Slider`, `StackPanel`, `TextArea` and `Toggle`. For each type, `members` and the shipped declaration show the same construction options, readable state, writable properties, actions and events. Existing `soloterm` imports for `Button`, `Label` and `StackPanel` still work.

```ts
import { ComboBox, Label, StackPanel } from "dotnet:SoloUI.Controls";

const picker = new ComboBox({ items: ["Build shell", "Review shell"], selectedIndex: 0 });
const status = new Label({ text: "Build shell" });
picker.onSelectionChanged(async ({ control, selectedIndex, selectedItem }) => {
  const live = await control.get();
  if (live.ok && live.value.selectedIndex === selectedIndex)
    await status.set({ text: selectedItem ?? "Choose a session" });
});
const root = new StackPanel({ spacing: 8, children: [picker, status] });
```

Pass the root back from `create`. The host mounts the tree once and updates the same native instances. Set options before mount to prepare the tree. After mount, await `get()` to read native state, `set()` to apply edits, and a method such as `focus()` or `resetPadding()` to run a native action. Each event captures its declared values when it occurs. Supported input arguments appear in the event's readonly `args`; those values are observations of the routed input. A later `get()` can see a newer value. Callbacks for the same control run in order.

Register during construction to observe the first event after mount. When registering on a mounted control, the subscription's `ready` promise reports when the native handler is attached. Use `dispose()` to detach the handler early, or `using` for registration limited to that lexical scope. `await child.dispose()` removes a mounted child and retires its callbacks. Close the view to dispose its root. Closing a view or reloading its package retires the old controls and subscriptions. Calls on retired controls report `retired`.

The catalog projects supported signatures from public, parameterless SoloUI controls. It handles strings, booleans, numbers, enum names, numeric flags, geometry and string lists. Decimal and 64-bit integer values use strings to preserve precision. Write colors as `#RRGGBB`, `#AARRGGBB` or `null` for an unset color. Reads use uppercase `#AARRGGBB`, so `#00000000` remains distinct from `null`. Continuous dates use `{ dayNumber: "739600" }`, with a signed 64-bit day number encoded as a decimal string. The inspector lists the callable signatures for this build. Custom painting and typed chart models need their own bindings.

Load `authoring-workbench/` and open **Authoring Workbench** from **New tab → Extension views** to try the same authoring route. Adjust its slider with the keyboard, open and type in the note, then close it and open a fresh one. The source uses the generated slider event to update native progress, `focus()` to enter the editor, and `dispose()` to release the note and its listener.

### Compose and open a tab

Add `openInTab: true` to an existing `addSettingsPage` contribution to make the factory available from **New tab → Extension views**. The factory receives `context.surface` as `"settings"` or `"tab"`. The menu selects the same named instance in that window when it is open. Named services and retained shells have their own lifetimes.

`StackPanel.setChildren(children)` changes a mounted container. `GroupBox.setChildren` accepts one child or an empty list. Pass the same instance to retain a direct child, including focus and native state if it moves. Pass a fresh control to insert one. Removing a child retires that subtree and its local callbacks. Use a fresh instance if it needs to return later. Duplicate children, controls from another parent, and invalid new subtrees return an error before the replacement is applied.

```ts
import { Button, GroupBox, StackPanel, TextBox } from "dotnet:SoloUI.Controls";

const add = new Button({ text: "Add follow-up" });
const rows = new StackPanel({ spacing: 6, children: [add] });
add.onClick(async () => {
  const draft = new TextBox({ placeholder: "Follow-up note" });
  const result = await rows.setChildren([add, draft]);
  if (!result.ok) { await add.set({ text: result.message }); return; }
  await add.set({ enabled: false });
  await draft.focus();
});
const group = new GroupBox({ text: "Session", children: [rows] });
```

### Build a session workspace

Load the shipped `session-dashboard/` package and choose **New tab → Extension views → Session Workspace**. Open **Session** to start the dashboard service and send its sample attachment. Use **New retained shell**, or refresh the list and attach an existing shell. Drag the divider, type in the terminal, and choose **Review** to inspect the picker values. Close the workspace tab and reopen it. The service still has the delivery, and reattaching the retained shell returns to the same process, output and selection.

- Give `MenuBar` a list of `MenuItem`s. Use `children: [menu]` to give a `MenuItem` its submenu, and use `onClick()` on action items. The native menu handles opening, dismissal and focus.
- Give `TabView` an array of `TabPage`s. A page accepts one content control. Set `canClose` to expose the native Close action, which removes the page and retires its generated handle and listeners.
- Give `SplitView` two positional children. Use its native divider to resize the regions. In an ordinary extension tab, give the embedded split a height so it has a useful viewport in the surrounding scroll view.
- Import `TerminalSlot` from `dotnet:SoloUI.Terminal`. `attach(sessionId)` moves that exact retained terminal into a mounted slot, `focusTerminal()` gives it keyboard input, and `detach()` leaves the session available to attach elsewhere. Detach an occupied slot before attaching a different session. Closing the containing view detaches its terminal and retires the controls. Use `ctx.terminals` for the session's own lifecycle.

The complete workspace source is in `session-dashboard/workspace.ts`. Use `members("dotnet:SoloUI.Terminal", "TerminalSlot")` to inspect its actions and state. Actions returning a native `Result` report the success value or failure message through the same `ok` envelope as other bindings.

### Open a window with a live list and popup

In **Session Workspace**, open **Session → Open Session Roster**. Select a running session to read its working directory and last workspace mark, if any, below the list. Sort or refresh without losing the selected session. Open **Temporary note** to edit a scratch note in the popup and press Escape to return focus to its button. **Return to selected shell** closes the roster and focuses that session in the originating SoloTerm. Closing the roster retires the view and its subscriptions. The shell and service remain available.

Construct a `Window` from `dotnet:SoloUI` and pass it to `await ctx.ui.showWindow(window)` from the desktop extension. This shows a modeless top-level window. `window.closeAsync()` uses normal window Close. A closed window is retired, so create a fresh instance on reopen. Reloading or disabling the package also disposes its owned windows and popups.

Use `new PopupButton({ text: "Temporary note", children: [popup] })` to anchor a generated `Popup`. Give the popup any supported embeddable controls. The button opens the popup with the native input that invoked it. `popup.onOpened()` can update its live content and `popup.onClosed()` receives a typed `args.reason`. Escape, outside clicks and `await popup.close()` use normal popup dismissal and focus return. Closing a popup leaves its controls available to reopen until the owner retires.

`ListView.records` accepts `readonly ListRecord[]` with a unique string `key` and display `text`. Keep the original typed records in a map by that key when the row also needs data such as a session ID or receipt. Replace the whole displayed snapshot with `await list.set({ records })`. The existing keyed source preserves surviving selection and focused rows. Removed records do not transfer selection to another key. `await list.getSelectedRecord()` reads the focused selected record in one call.

See `session-dashboard/roster.ts` for the actual window. Use `members("dotnet:SoloUI", "Window")`, `members("dotnet:SoloUI", "Popup")`, and `members("dotnet:SoloUI.Controls", "ListView")` to inspect the generated contract.


### Desktop command shortcuts

Commands registered with `ctx.commands.register` in `index.ts` appear in SoloTerm Settings under **Shortcuts**. Users assign the keys. Use a stable command ID and keep the package at the same path so saved bindings can find it again. A command disappears from the active bindings when its registration or extension is disposed. Reloading a package with the same command makes its saved binding usable again.

A shortcut invokes the same typed command as other callers. It passes `shortcutArguments` to `decodeArgs`, or `null` when no argument was supplied. The command context carries the invoking `windowId`, `paneId` and `callerDirectory`. Use these to address the original pane even if focus changes before asynchronous work finishes. Headless commands keep their normal argument and directory handling. Call `pane.shortcuts()` to inspect the live pane's commands, scopes, bindings and conflicts. The catalog is the one shown in Settings.

## Commands without a window

Add a `cli.ts` beside `index.ts` and export `activate(ctx: HeadlessContext)`. A command-only folder or ZIP can have just `cli.ts` and the files it uses. Both entry points can import shared TypeScript and read package assets. The installed example includes a CLI entry that calls generated `System.IO.File` and `Path` methods. Run these commands with the example directory or its ZIP path as `PACKAGE`.

```text
soloterm commands PACKAGE
soloterm run PACKAGE read --help
soloterm run PACKAGE read --heading "notes from today.txt"
soloterm run PACKAGE read --json --path "notes from today.txt"
```

The command receives the invoking shell's working directory as `callerDirectory`. Its typed `cli` declaration describes named flags and positional arguments. Boolean flags are switches. Repeat a string-list flag to append entries. Use `--` before a positional value beginning with a dash, or `--args-json VALUE` to give the command its structured input directly. `--json` before the command's arguments writes its result envelope. Exit 0 means success, 2 means an invalid invocation or missing command, and 1 means the package or command failed. Command discovery runs the package's headless activation code. Use packages you trust.

## Hidden automation tabs

Both `soloterm js` and desktop extensions use `ctx.windows()` and the same tab API. A hidden tab has a real terminal,
layout and raster destination in memory. Its dimensions follow the window's usable terminal area and scale. Creating,
writing to and closing it keep the user's selected tab, keyboard recipient and desktop foreground unchanged.

```js
(async () => {
  const window = (await ctx.windows())[0];
  const created = await window.createTab({ hidden: true, title: "Background task" });
  if (!created.ok) throw new Error(created.message);
  const tab = created.value;
  const pane = tab.panes[0];
  // Register before writing so the response cannot pass the observer.
  let finish;
  const painted = new Promise(resolve => { finish = resolve; });
  const observed = await pane.screen.onAfterPaint(async () => {
    const grid = await pane.screen.read();
    if (grid.ok && grid.value.rows.some(row => row.text.trim() === "AUTOMATION_DONE")) finish(grid.value);
  });
  if (!observed.ok) throw new Error(observed.message);
  try {
    const sent = await pane.writeStdin("echo AUTOMATION_DONE\r");
    if (!sent.ok) throw new Error(sent.message);
    return await painted;
  } finally {
    observed.value.dispose();
    await tab.close();
  }
})()
```

Run the example with `soloterm js --file ./background.js`. `createTab` accepts optional `title`, `hidden` (default false)
and `launch: { executable, arguments?, directory? }`. Without `launch`, it starts the configured shell. `writeStdin`
sends text and terminal key sequences to that pane; `writeBytes` sends a `Uint8Array`, without focusing it. Screen reads,
output subscriptions, updates and `onAfterPaint` keep working while hidden. Paint events follow completed raster work,
including offscreen frames; they are not generated just because the terminal model changed.

Call `tab.hide()` for an existing tab, `tab.show()` to reveal it without selecting, `tab.show(true)` to reveal and select,
or `tab.close()` to end it. A docked tab also supports `hide()` and `close()`; hiding extracts that group into its own
hidden tab. Show a hidden tab before docking it. Tab inventories include `hidden` and `selected` snapshot fields;
read `ctx.windows()` again after a change. User Show from the hidden count selects the tab. Hiding the last visible tab
leaves the window and its caption actions available.

Tabs created with this API belong to their creating script invocation or loaded extension runtime, whether hidden or
visible. Script success, failure or cancellation closes them; extension unload and application exit do likewise.
Choosing Show or calling `show()` does not transfer ownership. Their panes are excluded from session restoration.
User-created tabs retain their normal lifetime when hidden by a script or the user, including after that script ends.
For work that must outlive the script, use the existing retained terminal service API instead.

## Direct JavaScript and live panes

```text
soloterm js --list --json
soloterm js 'globalThis.lastWindows = ctx.windows()'
soloterm js 'lastWindows.then(windows => windows.map(window => window.title))'
soloterm js --file ./check.js -- "literal argument"
soloterm js --stdin
soloterm js --repl
soloterm js --unload
soloterm js --headless 'require("dotnet").namespaces()'
```

Desktop commands use the selected host's JavaScript realm. Globals survive across CLI invocations until `--unload` or host exit. `--headless` executes locally and a headless REPL keeps its state until EOF. It returns an empty desktop inventory. The invoking directory and literal arguments are available in `ctx.invocation`. Promise results are awaited, objects are emitted as JSON, and `--json` also quotes string results. Include the installed `types/script.d.ts` in an editor's JavaScript project for completions on the global `ctx`.

### Select a host, window or pane

`soloterm js --list --json` lists independently running programmable SoloTerm hosts and their windows, tabs, panes and named terminal sessions. Each record has an ID that lasts for its host or live object. Pass `--instance ID`, `--window ID`, or `--pane ID` to target it. Combine IDs to require that exact relationship. A retired target fails without selecting or sending input to another host or pane. Without an explicit target, the CLI picks the active responding host, then the most recently active responding host. A REPL keeps the host it selected.

```text
soloterm js --instance HOST --window WINDOW --pane PANE 'ctx.invocation.pane.screen.read()'
soloterm js --instance HOST --pane PANE 'ctx.invocation.pane.writeStdin("echo hello\r")'
soloterm js --headless --list --json
```

The addressed objects are `ctx.invocation.window` and `ctx.invocation.pane`; each can be null. The owning host checks explicit targets again before it runs code. `ctx.windows()` lists the current host's windows. Headless mode can evaluate JavaScript and run packages even when no window or desktop host is present.

`ctx.windows()` lists that desktop's windows, tabs and panes without changing focus. Folder and ZIP extensions use the same typed method. `writeStdin(text)` queues exactly the supplied UTF-8 text in that pane. Include an explicit carriage return to submit a command. A closed pane handle reports retirement. A direct evaluation has 20 seconds to finish. Cancellation retires its script realm and cancels input still waiting for admission. Input already queued may have reached the shell. Inspect the pane before retrying.

## Observe and edit the terminal model

- `pane.screen.onUpdated(handler)` fires after the parser applies a chunk, or when the screen changes through a resize, edit, history load or output completion. Use `screen.read()` for the current revision, active buffer, row text, graphemes with their zero-based terminal columns, and cursor.
- `pane.onControlSequence(handler)` observes the parser's C0, ESC, CSI and OSC boundaries and ignored DCS, APC, PM and SOS strings. The start and exclusive end offsets count bytes in the pane's parsed stream. Codes can span transport reads. Dispositions describe parser handling, and CSI parameters and OSC command numbers are available without including OSC payloads.
- `pane.screen.onAfterPaint(handler)` reports the model revision of a live grid paint handed off to the provider. `paint` is the window's presentation version. The event marks whether the viewport was at the live end. While synchronized output holds the old grid, parsed updates can continue and the held grid does not produce a live paint event.
- Screen reads and paint events expose `viewportTop` as the first retained row shown and `viewportTopPadding` as the number of visual blank rows above it. Keeping the bottom visible after a resize can move the viewport without changing the coordinates used by the terminal and its child.
- To edit, read the grid and use the matching revision and active buffer in `replaceGrapheme`. Supply a zero-based live row, a leading grapheme column, the expected text and one replacement of the same terminal width. A successful edit retains styling, selection, wrapping and the cursor. It repaints through the ordinary terminal path and appears in Copy. If the model changed, read it again before choosing whether to retry.

Each registration resolves to a disposable subscription. Keep it to observe future activity, or dispose it when the relevant view ends. Reload, Disable and script unload retire the runtime's subscriptions.

`pane.onOutput()` joins the live byte stream and delivers base64 bytes, byte offset and output revision. Its first offset can be nonzero. `pane.screen.readRows(first, count)` reads up to 512 rows from the retained timeline, including history, and reports the timeline and viewport coordinates. Each grapheme carries color roles, effects, link, directory and selection state. `replaceGraphemes` checks every replacement against one revision and commits the whole edit once. Use `buffer: "screen"` for live grid coordinates and `buffer: "timeline"` for timeline coordinates. A stale revision, duplicate coordinate or invalid glyph leaves the buffer untouched. Use `writeBytes()` when the PTY needs exact bytes.

The pane keeps the active selection across output and reflow. `grapheme.selected` describes its projection in the returned grid. During a synchronized update, reads can observe the parsed model while the window and Copy still use the last completed frame. Use `onAfterPaint` when you need to observe a completed presentation.

Use `ctx.terminals.pane(sessionId)` to get a named session handle even while it is detached. Raw output, parser and model observations can continue detached. Paint observations resume once a live pane is shown. `pane.onRetired()` reports final disposal. `control.own(subscription)` ties a disposable registration to a mounted control, even when the subscribed session outlives the control.

To try the shipped `screen-example/`, load it from Settings → Extensions and close Settings. Print the marker in the same pane, then drag to select the output line.

```sh
printf '\033[31m%s\033[0m\n' 'SCREEN-é界-END'
```

From PowerShell, print it with `[Console]::WriteLine(([char]27+'[31mSCREEN-e'+[char]0x0301+[char]0x754c+'-END'+[char]27+'[0m'))`. In Settings → Screen Example, choose **Replace marker**, then close Settings and Copy. The selection contains `SCREEN-á界-END` and the same shell is ready for input.

## Keep a terminal session after closing its view

Load the shipped `session-dashboard/` package from Settings → Extensions. Open **Sessions Dashboard** from **New tab → Extension views**. Optionally name the shell and choose **Start shell**. The new shell tab comes forward. Return to the dashboard tab, choose a session, and use **Attach here** to bring its original pane forward. The current receipt shows the message and accepted or refused attachments below the delivery summary. **Next receipt** changes the current receipt. Closing the dashboard leaves the service and shell tabs live. Closing or detaching a named shell tab keeps its process and terminal model live for reattachment. **Stop session** ends the process and removes its retained state. The same dashboard is available in Settings.

The same `ctx.terminals` API works in a desktop TypeScript package and in its host's direct JavaScript realm. `start(name, windowId, launch?)` opens a named session in the exact window. The optional launch supplies an executable, literal arguments and working directory. `list()` and `screen(id)` are useful while a session is detached. Attach by session ID. An explicit `windowId` selects that window and omitting it opens a new one in the same host. One view at a time owns terminal input and resize. A detached session can keep its host live with zero windows, so it can still be found and reattached from the CLI.

```text
soloterm js --instance HOST 'ctx.terminals.list()'
soloterm js --instance HOST 'ctx.terminals.attach("SESSION_ID")'
soloterm js --instance HOST 'ctx.terminals.stop("SESSION_ID")'
```

Named sessions keep their process and screen while that host runs. Ordinary shell tabs keep their existing close behavior and on-disk restore settings.

### Remember a tab name for a directory

A terminal tab's `naming()` result includes its active pane's `directory`, whether the shell reported it, the automatic and saved names, and whether the profile can save a name. Use `setName(name, expectedDirectory)` to save an exact nonblank name, or pass `null` as the name to return to the automatic title. Supplying the directory you read lets the command refuse if the pane has moved to another directory in the meantime. Both paths use the same remembered names as the tab and overflow menus.

When naming a remote location, `naming().directory` includes the remote host and path. Pass that exact value as the expected directory. A named session can report a remote naming location while new local tabs still inherit its saved local directory.

A pane snapshot reports the directory supplied by its shell. The directory may no longer be available when you try to launch there.

```ts
const naming = await tab.naming();
if (naming.ok && naming.value.editable && naming.value.directory !== null) {
  const saved = await tab.setName("Build output", naming.value.directory);
  if (!saved.ok) console.log(saved.message);
}
```

Use `await tab.promptRename()` to open the same rename dialog. Its successful result is `true` when the user saved and `false` when they dismissed it. The invoking pane retains its input route.

## Read, mark and reload the workspace

Load the shipped `session-dashboard/` folder or a ZIP made from its contents. Open **New tab → Extension views → Session Workspace**. Use the **Session** menu to start the service, send the sample attachment and create a retained shell. Choose **Watch terminal output**. In the attached shell type `echo TRACE-ready` and wait for the output. Select the output line, then choose **Mark TRACE-ready**. Copy now returns `CHECK-ready`. The workspace uses the parsed grid and last completed paint, and generates the receipt text with a native .NET stream and string builder.

Open **Session Roster**, select the shell and read the mark from the pane's shared data below the list. Reload the package from Settings, then return to the same workspace tab. It shows the mark from the tab's shared data. Choose **Attach selected terminal** to type in the same shell. The named service keeps its deliveries. Closing the workspace releases its observations and widgets.

Live windows, tabs, panes and mounted controls expose `data`. Read, set or delete typed JSON fields by name. Cooperating realms see the same keys. A pane keeps its data when detached. Reopening a view builds new controls, while reloading the same tab retains that native tab's data. To update several fields together use `await tab.data.update<MyFields>(draft => { draft.lastMark = "CHECK-ready"; })`. The update reports `conflict` if another writer changed the data while the draft was open. Use `ctx.storage` for values that outlive the object or application.

## Move a live terminal tab

Use a current snapshot from `await ctx.windows()`. Call `await sourceTab.dockTo(targetPane.id, "right")` to move the source tab's entire live pane tree beside a pane in another tab of the same window. The edge may be left, right, top or bottom. Refresh the snapshot and find the same tab ID in `window.dockedTabs` to inspect its parent tab, edge and panes. Call `await docked.dockTo(targetPane.id, "bottom")` to move the group beside another pane outside that group, or `await docked.returnToStrip(index)` to insert it at a zero-based index. Omit the index to append. All three actions preserve the original tab ID, shared data, pane IDs and terminal sessions. A stale target or invalid destination returns a typed failure.

Subscribe with `window.onTabDockingChanged(handler)` to observe a `docked`, `moved` or `returned` event from either the UI or a script. The event includes the source tab ID, containing tab ID, edge, and either target pane ID or return index. Dispose the subscription when it is no longer needed. Closing the window or unloading the extension retires it.

Each split pane also supports `await pane.moveToTab(index)` and `await pane.dockTo(targetPane.id, "right")`,
regardless of whether splitting or tab docking created it. Omitting the tab index appends. These use the same
movement as the pane grip, Return, context menu and shortcut, retaining pane data, process, scrollback and zoom.
A single-pane tab, pane in a hidden tab, stale target or self-drop returns a typed failure. Script-created panes retain their
runtime's close ownership after movement.

## Run a dashboard service from Settings and the CLI

Load `session-dashboard/` and open **Sessions Dashboard**. **Start service** opens its `service.ts` in a separate realm in that host. **Send sample** passes the packaged attachment's exact bytes and displays the receipt. **Schedule update** queues one action in the service. Close Settings and reopen it, or choose **Refresh**, to read the delivery and run counts. **Stop service** ends the service and cancels its pending timers. The shell controls keep their separate session lifetime.

Use the exact host ID printed by `soloterm js --list --json`, even when that host has no windows. Set `PACKAGE` to the shipped dashboard folder or its ZIP.

```text
soloterm run PACKAGE status --instance HOST
soloterm run PACKAGE deliver --instance HOST --id greeting --text "Hello" --asset attachment.txt
soloterm run PACKAGE deliver --instance HOST --id image --text "Read this" --asset attachment.txt --contentType image/png
soloterm run PACKAGE deliver --args-json '{"instance":"HOST","id":"blank","text":""}'
soloterm run PACKAGE schedule --instance HOST --delayMs 1000
soloterm run PACKAGE receipt greeting
```

The service accepts the greeting and its text attachment, refuses the image attachment, and refuses the blank message. Each disposition is saved under its receipt ID. Use **Next receipt** to browse them in Settings. The CLI's `receipt` can read the same store after the host exits. `status` requires the named service in the specified host. A stale host or missing service returns an error. An unconfirmed result can mean the command already ran, so inspect the stored receipt before retrying.

Export `activate(ctx: ServiceContext)` from `service.ts`. Define command argument and result types once with `serviceCommand<Argument, Reply>(id)`, register a decoder and handler with `ctx.handle`, and pass the same descriptor to `ctx.services.invoke` in Settings or `cli.ts`. A local call with no target stays in its desktop host. A headless call supplies `{ instanceId }`. `ctx.services.list` uses the same targeting. Commands take JSON data. The example uses `ServiceMessage` and `package.readAttachment` for an envelope with base64 bytes and lets the receiver record its own decisions.

`ctx.storage.open(namespace)` gives cooperating code the same local JSON store across instances and releases. A missing key is distinct from stored JSON `null`. Sets replace one key at a time. If two writers set the same key, the last completed replacement wins. Keep names and keys within 100 UTF-8 bytes each.

`ctx.scheduleOnce` belongs to the service realm. Its handle exposes completion and can cancel a pending action. A running service survives closing its Settings page and its last window. Disable stops services from that package. Reloading the Settings view keeps the running service, so stop and start it to pick up edits in `service.ts`. Scheduled actions are in memory and run only while the owning service is live. Saved receipts and completed run counts remain on disk.
