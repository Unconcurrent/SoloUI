# Control descriptions and accessibility

`Control.Describe()` reads one semantic snapshot on the control's owning UI thread. The public inspector, Windows
UI Automation, Linux AT-SPI, macOS NSAccessibility and the browser projection use that same description. It contains `Role`, display `Name`,
optional `PopupRole` and `Value`, state flags, surface
logical `Bounds`, supported `Actions`, an optional numeric `Range` and optional indexed `Records`.

`Control.Name` remains the authored selector. `GetType().Name` remains the CLR type. Neither is an accessible display
name or role. Built-in controls describe their actual meaning before their first paint: buttons invoke their existing
Press behavior, choices reuse their existing selection/toggle operations, and fields edit through the existing editor.
Password fields omit their value. Numeric semantic values use invariant culture; the numeric editor still formats its
visible text with its configured culture.

## Custom controls

The default display name is nonempty `ToolTipText`, then text observed in the last painted frame in reading order,
then observed icon names, then empty. The default role is a group for children or mixed text/icon content, text for
text, image for icons and decorative for shapes alone. Decorative controls are excluded from the native control and
content views. The base supports focus when focusable; painting an apparent button does not invent an invoke action.

Text and icon observation attaches only while an inspector session, native accessibility provider or connected browser
semantic bridge is retained.
It shares the existing paint observation boundary, supports simultaneous PDF observation and retires with the last
consumer. Ordinary unattached painting does not collect text or icons. Before observation has painted a control, use
a tooltip or an override when its meaning must already be available.

Override `DescribeCore(ref ControlDescription)` and call the base to retain ordinary visibility, enabled state,
focus, bounds and actions. For example, a custom status display can supply its prepared data directly:

```csharp
protected override void DescribeCore(ref ControlDescription description)
{
    base.DescribeCore(ref description);
    description.Role = ControlRole.Status;
    description.Name = CurrentStatus;
}
```

Keep the override observational: it reads prepared UI state and does not mutate controls, load data or paint.
For a custom button, derive from `ButtonBase` so its description and invoke action reuse the same Press and Click
implementation as pointer and keyboard input. A different custom operation can advertise an action and handle it in
`PerformDescriptionActionCoreAsync`; preserve the base handler for other actions and reuse the operation's owning
implementation. `PerformDescriptionActionAsync` validates one action and applies ordinary routing, visibility,
enabled, modality and lifetime admission. A refused operation returns false. Observe its returned task once.
Use `DescriptionActionInvocation` when passing the admitted cause to an existing input operation. It captures the
current routed cause; it does not grant an input origin to a generic programmatic call.

## Indexed records

An `IControlRecords` describes existing records without creating row controls or copying a second tree. Read `Count`,
`GetKey(index)` and `IndexOfKey(key)` through the source's existing index, then `Describe(key)` only for the requested
record. It includes unrealized records. List/table/tree records and painted tab faces use this same interface.
`PerformActionAsync` delegates selection, focus, activation or revealing to the existing view. `ReadSelectedKeys` reads
only selected records into the caller's bounded span; it does not scan unselected rows. An `ItemView` subclass can
adapt `PerformDescriptionRecordActionCoreAsync` when selecting a record has a specialized existing action: a ComboBox
choice commits through the picker activation, while ordinary list selection remains selection.

`OrderVersion` reports membership/order changes even when keys retain identity. `SelectionVersion` reports the owning
selection's keyed membership changes without scanning the source. Reordering the same selected keys leaves that semantic
revision unchanged, independently of the ordinary position-based `SelectionChanged` event and `OrderVersion`.
Translators use those revisions to notify clients from the container,
including records for which no provider has been retained; native selection delta work is bounded to 20 events, matching UIA's
limit; larger changes invalidate the selection container.

Retain the source identity and version with a native record reference. Source replacement, positional membership
changes, detachment and disposal retire the corresponding reference. Keyed references survive reorder and scrolling.
Painted tab keys likewise survive reorder and retire when a page is detached, even if it is later reattached.
The inspector's realized-row references retain their stricter viewport and geometry lifetime; reveal a key again
after that realization changes.

## Windows

The Windows backend exposes one generic UI Automation fragment over the existing controls and indexed records.
It maps semantic roles, names, values, state, physical screen bounds, navigation and supported patterns. Common
patterns include Invoke, Value, Toggle, RangeValue, ExpandCollapse, Selection, SelectionItem, ItemContainer and VirtualizedItem.
Pattern availability comes from the description, not a switch over CLR control types. ItemContainer supports indexed
next-record lookup and direct AutomationId lookup by invariant record key; arbitrary name searches are unsupported.

The provider uses the application's existing STA, standard COM marshaling and UI Automation's `UseComThreading`
contract. Native references own observation leases. Existing property invalidation and successful frames feed
coalesced notifications for live native references. Disposed or detached references return ElementNotAvailable.
No inspector transport or development endpoint is needed for native accessibility. Immutable provider identity remains
available during native disconnection; mutable reads and actions still reject retired elements. Host-provider identity
is retained through queued disconnection and released on the owning thread. Typed unsupported pattern calls return
native refusal without an application error dialog.

Windows UIA can retain provider references in its own cache after a query client's process exits. Client exit alone
therefore does not prove last-native-consumer retirement. Observation remains attached while those references exist;
control/window retirement disconnects UIA resources and releases observation. No timeout expires otherwise valid
native references.

Table cell/grid patterns, full hierarchical tree patterns and text selection patterns are outside the current UIA subset.

A native UIA action enters the existing UI-thread input router with `InvocationKind.Accessibility` and a scoped
Windows-provider-owned origin. ComboBox, DatePicker and menu expansion retain the existing popup and native-provider
validation. The origin retires when the native request returns. Expired, disabled, modal-blocked or incompatible
requests refuse before native creation; generic programmatic popup actions receive no origin and return false
without an error dialog. No pointer or keyboard gesture is synthesized. This Windows authority does not grant a
Wayland compositor serial or browser gesture.

## Linux

Wayland and X11 expose one description-driven AT-SPI adapter through the existing Linux desktop services and UI-thread
D-Bus owner. It registers on the session's accessibility bus and recovers registry/transport loss without restarting
the desktop. The control tree and indexed sources remain authoritative; no inspector endpoint or duplicated semantic
tree is involved. Common capabilities are names, roles, values, state, parent/child navigation, action invocation,
Unicode text reads and replacement, numeric values, selection and supported control focus. Interface availability
comes from each description rather than CLR control types.

Component `WINDOW` bounds are physical pixels relative to the client surface origin; `PARENT` bounds use the described
parent's origin. X11 `SCREEN` bounds use the existing provider's actual native translation. Wayland does not supply an
authoritative global surface position: screen-position queries and unsupported position changes return an explicit
native error. Relative bounds are never reported as screen bounds. Wayland geometry changes notify visible-data
invalidation so clients can requery the supported coordinate space. X11 native movement feeds the same description
refresh and compares authoritative screen bounds even when window-relative geometry is unchanged. Native translation
uses the actual client origin plus physical local offsets, including indexed records beyond X11's short point fields.

Use `ChildCount` and indexed `GetChildAtIndex` for large sources. Existing described control parts precede virtual
records in that native child index. Record attributes include the invariant `record-key`; keyed identity survives
reorder. Bulk child/cache discovery is bounded to 256 control entries and explicitly refuses larger requests. Selection deltas
and selected-child pages are bounded to 20 entries. A larger change invalidates the container; inspect individual
indexed child states for larger selections. AT-SPI `Selection.SelectChild` adds in a multiple-selection container;
single-selection containers keep replacement behavior. This native operation remains distinct from the shared
replacement `select` action. Selection does not imply focus or revealing; clients can request those supported actions
separately. Discovery, subscription and select-all do not materialize virtual rows.

AT-SPI D-Bus has no per-object reference-release handshake. Actual consumer connections and event subscriptions own
observation; a querying connection can retain its exported native cache until it disconnects. Control/window retirement
retires native references, and connection/service loss releases its ownership. No timeout invalidates live references.
The provider retains only exported references and native comparison facts, not an alternate child/record hierarchy.

Native actions enter the existing UI-thread router with a scoped semantic origin. They grant no pointer/key gesture,
Wayland compositor serial or XI2 master-device authority. Disabled, hidden, detached, stale, modal-blocked, suspended
and unsupported requests refuse. Grab-required popup activation without the provider's native authority returns false
promptly, without an error dialog or suspended turn. The supported popup alternative is the existing genuine pointer
or keyboard gesture route: its provider-owned event supplies the exact native serial/device authority and retires
through the existing input lifetime. Generic programmatic popup calls still receive no origin.

The tested libatspi 2.62.2 client aborts in its numeric setter's error path after a refused write. Successful numeric
reads/writes work; refusal is verified through an independent AT-SPI D-Bus peer. Clients must handle native property
errors rather than treating a refused write as success. The provider preserves that typed refusal. The upstream
[setter implementation](https://github.com/GNOME/at-spi2-core/blob/2.62.2/atspi/atspi-value.c#L131-L132)
contains the unchecked null-reply release.

This is an implemented AT-SPI subset, not full platform parity or screen-reader conformance. Full Text caret/selection,
text geometry, table/grid/tree-specific interfaces, collection search, bulk selection mutation and global Wayland
position operations are not supplied.

## macOS

The NSAccessibility translator projects
shared descriptions through the existing AppKit view and one generic `NSAccessibilityElement` subclass. Supported
facts include names, roles, values, enabled/selected/expanded/focused state, native screen frames, parent/children,
numeric ranges and indexed keyed records. Native AppKit/WebKit views retain their own accessibility and input owners.
For static text, [`accessibilityValue`](https://developer.apple.com/documentation/appkit/nsaccessibilitystatictext/accessibilityvalue())
uses the description's explicit `Value`, then its `Name`; password values remain excluded. Value notifications compare
that same effective text, so a name-only text update also changes the native value.
Native custom actions expose `Reveal`, `Add to selection` and `Remove from selection` through the same shared
operations. Record selection remains independent of focus and revealing. Tables and outlines expose indexed rows and selected
rows through the same record projection.

On a stock table, use `AXColumns` in display order and `AXRows` in source order. Request a cell with
`AXCellForColumnAndRow` using zero-based column and row indices, or page through the children of a row or column.
All three routes address the same cell. Its parent is the row. Its unit column and row index ranges follow the
current positions. The title comes from the column header and the value from the displayed field or source mapping.
Moving an attached column preserves the cell reference. A positional source can supply different text after that
move. Removing or rebinding the column retires its old cells. Selection accepts rows only. This subset does not
provide cell editing, column selection or sorting actions.

On a stock outline, `AXRows` gives the flat visible order. An outline row has the outline as its `AXParent`.
Use `AXDisclosedByRow` for the logical parent, `AXDisclosureLevel` for depth from zero and `AXDisclosedRows`
for immediate visible children. Reading a row never requests a load. Set `AXDisclosing` on a parent to request
expansion or collapse. During an asynchronous load the row stays closed until the owner publishes its children.
A collapse can withdraw the request while that load finishes. Read back the state and visible rows to check the
result. Descendants that leave the visible order lose their references on refresh.
Observe `AXRowExpanded` and `AXRowCollapsed` on the outline. AppKit delivers the row that changed, including
for nested rows. Observe `AXRowCountChanged` on the outline for changes in the number of visible rows.

The first actual AX discovery query attaches observation for that native host. An unqueried host does not observe
paint. AppKit has no per-client release handshake; reader exit does not retire the host lease. Only requested proxies
and their comparison facts are cached, without a copied child hierarchy or materialized virtual source. Proxies stay
stable across autorelease drains and keyed reorder. Control/attachment/source retirement posts
`NSAccessibilityUIElementDestroyedNotification` while the native object exists, removes its binding and refuses stale
reads/actions. Native host retirement releases every proxy and its observation lease. No timeout revokes live identities.
This lifetime follows Apple's
[custom accessibility object contract](https://developer.apple.com/documentation/objectivec/nsobject-swift.class/accessibilitynotifieswhendestroyed).

Indexed `AXChildren` count and ranged reads address unrealized records directly; a returned child page is limited to
256 entries. An oversized bulk read refuses rather than silently truncating. Selected-child reads are limited to
twenty selected keys; larger selections require individual indexed state reads. Existing child membership/order and
record source/order/selection revisions feed coalesced native notifications. An unrequested selected key changes its
container notification; a retained row reports its own state transition independently. Unchanged state stays quiet.
The combined control/record index must fit a signed 32-bit index.

On a multiple-selection item view, set `AXSelectedChildren` on a list or `AXSelectedRows` on a table or outline
to replace its selected records. Supply an array of current row elements from that view. An empty array clears
selection. Repeated elements count once. The twenty-key limit applies to reads. To check a larger write, read the
indexed count and the individual rows' `AXSelected` flags. A reordered request for the same set stays quiet.

The view resolves only supplied records and commits one set of position ranges. Selection does not move the cursor
or reveal rows. A keyed row can be offscreen or move during an earlier reorder. Replacing the source retires the
old references even if the view immediately returns to the original source. A foreign, stale or unavailable member
invalidates the whole request. Changes to the attachment, binding, order, membership or selection mode during
validation also cancel the request, preserving intervening changes. Verify actual state after a write.
A keyed cell follows row and column moves. Collapsing a parent retires descendant references.
Read back membership and disclosure after a request, since disabled writes can return AX success.

Frames use AppKit screen points and its bottom-left origin, as required by `accessibilityFrame`; AppKit translates the
public AX coordinate representation. They are not backing-pixel bounds. Native action names reflect current admission;
supported Boolean action selectors remain dispatchable and enforce current admission inside the callback and existing
route. An outdated action advertisement therefore grants no permission to act. Unsupported properties and setters
remain unavailable. Requests use
the existing UI-thread native-action route with a scoped AppKit origin, never a synthesized pointer/key event. The
origin retires when the native request returns. Disabled, hidden, retired, stale, modal-blocked, suspended and
unsupported requests refuse. Generic programmatic calls receive no native origin. Existing popup validation,
document editing, selection and undo owners remain authoritative.

The macOS text interface exposes a single selected range, selected text, character count,
insertion line, visible range, substrings, visual line ranges, character extents, point hits and range frames.
It requires a live description with one matching selectable presentation. Editors must supply the committed value.
Only static text can use its name in place of a missing value. Supported subjects include single-line fields, multiline
editors and selectable labels. Read-only text supports selection. Passwords, active preedit, ambiguous parts, painted
text without a selection owner and virtual records have no text-range interface.

Offsets count UTF-16 code units. An index inside a grapheme resolves to its full extent. A selection must start and
end on grapheme boundaries. A changed selection takes focus and rechecks the target, document revision and input
admission after focus callbacks. When keyboard navigation belongs to a different control, the request leaves focus
and selection unchanged. Across labels, the active endpoint retains its own line and wrap affinity.
Writing the normalized range already owned by the same member preserves direction,
caret affinity, viewport and undo grouping. The native range carries no revision. After an edit clients must query
again because an old offset that still fits can refer to different text. Observe the selected range and
`AXSelectedTextChanged` for selection changes and `AXValueChanged` for committed changes.

Range frames enclose the visible pieces of the requested visual lines. A visible caret has height and zero width.
The visible range spans the first through last visible positions. A point must hit displayed text inside the clipped
viewport. The focused input method still uses its own first-line bounds.
A selection that splits a grapheme or a value change on a read-only field can return `kAXErrorSuccess`.
Read back the range or value to confirm the result.

Native `AXEnabled` combines the shared enabled state with the surface's existing modal, file-panel and persistent
route-suspension state. Changes queue the existing bounded exported-node layout notifications, including when
blocking ends. Transient router phases are not exposed as disabled. Native child counts, pages and child indices
omit hidden materialized controls consistently; virtual records retain direct indexed access without enumeration.
Compact visibility comparison bits also invalidate an exported parent's layout when an unrequested child hides,
including a same-turn hide/show swap with unchanged count.
AppKit can return `kAXErrorSuccess` for an `AXPress` whose Boolean callback
refuses it. That return code acknowledges the transport; it does not prove the action occurred. Clients must use
current availability and observed state to determine completion. Disabled, hidden, modal-blocked and suspended presses preserve the
application's invocation count. No native exception transport or additional runtime library is used.

Destruction preserves cached read-only identity while AppKit serializes its notification, without consulting a dead
control/source or admitting an action. Requested descendants retire before their ancestors. Bindings and observation
still retire with their actual UI owner.

Client behavior can vary across assistive technologies. Check the resulting state with the target client.

## Browser

Every mounted browser surface has a transparent semantic DOM projection over its canvas. Standard browser accessibility
and role/name clients can discover controls without enabling the development inspector. Roles, names, values, state,
actions and popup meaning come from `ControlDescription`; JavaScript applies the supplied DOM facts and forwards input.
`PopupRole` describes a popup before it opens: common values are `List`, `Menu` and `Calendar`. A calendar is exposed as
a dialog containing its existing named buttons. An open popup's existing opener connects `aria-controls` to its actual
semantic content. Authored selectors remain separate `data-control-name` attributes.

The connected bridge is the real observation consumer. It holds one lease per surface, independent of screen-reader
detection. Closing the window or removing its DOM host retires that bridge, its references and pending replies. A host
reconnection acquires a fresh bridge; references from the retired bridge stay disconnected. Final application teardown
releases all leases. With no consumers, the existing ordinary paint path collects no text or icon facts. Mounted
browser applications therefore pay for semantic observation; no unreliable detection decides whether discovery works.
Non-input popups also expose their content, while remaining pointer-transparent and outside keyboard focus.

DOM elements retain identity across property updates and equal-count replacement/reorder follows existing membership
revisions. Indexed containers project a page of at most 64 records plus at most twenty selected keys, with total/position
metadata and the focused record relationship. Keyboard navigation and the shared viewport update that page. Discovery
and selection do not realize every record. An explicit client can call `container.soloUIRecords(startIndex)` to inspect
another bounded page without selection or realization. Source replacement and positional identity revisions retire
old records. Keyed records retain resident identity across reorder; a retained DOM element can also be reused when its
same keyed record returns to the page. Evicted elements are disconnected and cannot act until they are projected again;
the cache holds only weak DOM references. Test `isConnected` before reading a retained element's current attributes.

Ordinary pointer, touch, wheel and keyboard input still use the existing SoloUI routes. Programmatic DOM `click()`
forwards the described activation; focusing a semantic node requests its shared focus action. For additional supported
operations, `element.soloUIAction("Select")`, `soloUIAction("ScrollIntoView")` or `soloUIAction("SetValue", "12")` returns
a promise for admission/completion. Names are the public `ControlAction` names; unsupported, invalid, disabled, hidden,
modal, suspended or retired requests return false. Bridge retirement settles pending replies as refused; it cannot
undo an application operation already accepted. No inspector transport is involved.
Selected-text copy drags recognize both canvas and semantic hits; text and drag cursors follow the same shared pointer
surface. Native HTML keeps its own pointer boundary and does not become a managed text-drop target.

Focus a textbox, then find the textarea by its role and name before using a driver that requires an input element for
filling. One proxy per surface uses the existing editor, revision-checked document replacement, selection,
keyboard, composition, clipboard and undo mechanisms. The proxy is one element that stays in place for the life of the
surface and serves whichever control has text focus, so a saved reference addresses the control focused now. It is
never moved or replaced, because either takes focus away and a phone then drops its on-screen keyboard; it asks for
that keyboard only while a text control has focus, again when a finger lifts in that control, so a dismissed keyboard
returns. A composition is the text the proxy shows changed since the composition began, not the text its events carry:
a phone keyboard composes over the word already at the caret, and that part of the document is replaced rather than
repeated. A press ends the composition and keeps its text. The stable named group keeps the field's logical bounds and owns
the proxy in the accessibility tree; the proxy stays at the shared caret, preserving the existing IME anchor. Inactive combobox values use readonly
native value elements so the actual browser accessibility value is available; these are projections, not editors.
Focus switches to the same single input proxy and retains existing select-only type-ahead. DOM newline offsets translate back to the
document's original UTF-16 storage, and differences preserve surrogate boundaries. Numeric semantic values remain
invariant while their active proxy reads the existing editor's localized document. Password values are omitted.
Readonly editors retain native selection and copy through the shared selection owner while continuing to refuse writes.
Native HTML islands retain their own browser tree,
input and focus; their document listeners follow actual document lifetimes, including host reconnection.

A semantic request does not invent browser user activation. Grab-required in-page popup expansion needs an existing
genuine browser pointer/key route, or browser-supplied trusted activation; an unsupported semantic expansion refuses
promptly. File pickers, clipboard permissions, URL opening and other privileged APIs keep their browser checks.
Generic programmatic control calls receive no native origin. Refusal creates no error dialog or suspended input turn.

Rich text geometry and full table cell and hierarchical tree semantics are outside the browser projection.
