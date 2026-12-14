# TerminalControl

Use `SoloUI.Controls.Terminal.TerminalControl` to display a terminal stream in a regular SoloUI window. Size it with normal layout properties such as `Dock = Edges.Fill`. An optional `TerminalAppearance` sets the font and colors. Each control owns its grid, scrollback, selection, and Find state.

`TerminalAppearance.BackgroundGradient` grades the pane's default background over its full bounds. The solid `Background` still supplies the default color for terminal queries and reverse video. An OSC 11 background or a translucent window backdrop uses the solid color. Explicit cell backgrounds, search and selection paint over the gradient.

Scrolling terminal history reuses rows of the standard cell grid. Subclasses that inherit the painters
qualify automatically. When overriding a painter, override `UsesStockGridPainter` to return `true` only if
the grid's cell pixels and background still move exactly with the rows. This is separate from moving the
whole terminal inside a scroll view.

Implement `ITerminalTransport` to receive keyboard, text, mouse and protocol reply bytes, as well as grid size changes. Set `Transport` on the control's UI thread. Use `Columns` and `Rows` to initialize the transport. Subsequent layout changes call `ResizeAsync`. The transport owns its connection and any process it uses. It may enqueue writes or resize requests and retain the supplied input bytes.

Post incoming output to the UI thread and call `AppendOutput`. Chunks can split a UTF-8 character or an escape sequence. When the stream ends, call `CompleteOutput` to flush its last text and leave the display available for selection and Copy. Create another control for a new terminal stream.

Bind `Copy`, `PasteAsync` and `OpenFind` to the host's buttons. To reserve keys for application commands, handle them in a subclass before calling the base `OnKeyDown` method. The SoloUI Terminal app uses this same control and supplies its shell transport and shortcuts.

Each pane keeps its active selection during terminal output. The highlight follows scrollback, reflow and recognizable movement in an application redraw. When a redraw replaces the selected text or its movement is ambiguous, the range stays on the nearest retained cells, including blank cells. Copy uses the text currently highlighted in the displayed frame. A successful Copy briefly swaps the selection colors. Right-click an existing selection to copy and clear it.

Attach an `ITerminalLinkHandler` to enable Ctrl-click on terminal links. The control resolves complete visible HTTP and
HTTPS tokens and delegates filesystem resolution of path tokens to `ResolveFile`. Return null for missing or ambiguous
files. Keep this synchronous and inexpensive because Ctrl hover can call it without opening anything. Implement
`OpenLinkAsync` to handle the one resolved URI from a click. OSC 8 links use the same opener. Application mouse reporting
takes priority over link gestures.


Scrollback reuses painted pixels only when the previous grid, row geometry and backing pixels still match. A fixed opaque
vertical gradient can reuse scanlines whose sampled background color is unchanged. The terminal redraws exposed bands,
gradient seams, changed cells and affected overlay coverage. Incompatible geometry, paint or backing falls back to a fresh draw.
