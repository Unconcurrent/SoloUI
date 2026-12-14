/// <reference lib="esnext.disposable" />

export type Result<T> = Readonly<{ ok: true; value: T }> |
  Readonly<{ ok: false; code: string; message: string }>;
export type MaybePromise<T> = T | PromiseLike<T>;
export interface Subscription extends Disposable { dispose(): void }
export interface ControlSubscription extends Subscription {
  readonly ready: Promise<Result<void>>;
}
export class Control {
  private readonly id: number;
  protected constructor();
  readonly data: SharedObjectData;
  own<T extends Disposable>(resource: T): T;
  dispose(): Promise<Result<void>>;
}
export { Button, Label, StackPanel } from "dotnet:SoloUI.Controls";
export interface SettingsContext {
  readonly windowId: string;
  readonly tabId: string | null;
  readonly surface: "settings" | "tab";
  readonly originPane: Readonly<{ state: Readonly<{ directory: Readonly<{ path: string }> }> }> | null;
}
export interface SettingsPage {
  readonly id: string;
  readonly title: string;
  readonly openInTab?: boolean;
  /** @deprecated Register new tabs with addTab and open: "onEnable". This opens only a tab on fresh enable. */
  readonly tabLifecycle?: "whileEnabled";
  readonly create: (draft: {}, context: SettingsContext) => MaybePromise<Control>;
}
export interface ExtensionTabContext extends SettingsContext {
  readonly surface: "tab";
  readonly tabId: string;
  /** Observes initial mount and later changes to selected, active and unblocked status. */
  onActivityChanged(handler: (active: boolean) => MaybePromise<void>): Subscription;
  /** Runs while the tab is active. Pending handlers skip ticks. Closing the view cancels the timer. */
  every(milliseconds: number, handler: () => MaybePromise<void>): ControlSubscription;
  /** Sets a mounted stock Image from a package PNG or JPEG, or removes its source. */
  setImage(image: import("dotnet:SoloUI.Controls").Image, path: string | null): Promise<Result<void>>;
  /** Registers playback owned by this tab. It starts after mount. */
  playAudio(path: string, options?: { loop?: boolean; whileActive?: boolean; gain?: number }): Promise<Result<TabAudioPlayback>>;
}
export interface TabAudioPlayback {
  /** Reads current playback state after registration and mount. */
  state(): Promise<Result<{ state: "idle" | "starting" | "playing" | "ended" | "failed"; error: string | null }>>;
  /** Queues a retry when playback has failed and its tab is active. Check state for the result. */
  retry(): Promise<Result<void>>;
  stop(): Promise<Result<void>>;
}
export interface ExtensionTab {
  readonly id: string;
  readonly title: string;
  /** All tabs have menu and Close. onEnable opens once on fresh enable. Earlier whileEnabled packages behave the same. */
  readonly open?: "fromMenu" | "onEnable" | "whileEnabled";
  readonly create: (context: ExtensionTabContext) => MaybePromise<Control>;
}
export type DataValue = null | boolean | number | string | readonly DataValue[] | { readonly [key: string]: DataValue };
export interface SharedObjectData {
  read<T extends Record<string, DataValue> = Record<string, DataValue>>(): Promise<Result<{ revision: string; values: T }>>;
  get<T extends DataValue = DataValue>(key: string): Promise<Result<StoredValue<T>>>;
  set<T extends DataValue>(key: string, value: T): Promise<Result<void>>;
  delete(key: string): Promise<Result<void>>;
  update<T extends Record<string, DataValue>>(apply: (draft: T) => MaybePromise<void>): Promise<Result<void>>;
}
export type CliFieldKind<V> = NonNullable<V> extends boolean ? "boolean" :
  NonNullable<V> extends number ? "number" : NonNullable<V> extends string ? "string" :
  NonNullable<V> extends readonly string[] ? "strings" : never;
export type CliFields<A> = { readonly [Key in Extract<keyof A, string>]?: Readonly<{
  kind: CliFieldKind<A[Key]>; description: string; position?: number; flag?: string; required?: boolean;
}> };
export interface CommandContext {
  readonly callerDirectory: string | null;
  readonly windowId?: string;
  readonly paneId?: string;
}
export interface Command<A, R> {
  readonly id: string;
  readonly title: string;
  readonly decodeArgs: (value: DataValue) => A;
  readonly run: (args: A, context: CommandContext) => MaybePromise<Result<R>>;
  readonly cli?: CliFields<A>;
  readonly shortcutArguments?: DataValue;
}
export function defineCommand<A, R>(command: Command<A, R>): Command<A, R>;
declare const serviceTypes: unique symbol;
export interface ServiceCommand<A extends DataValue, R extends DataValue> {
  readonly id: string;
  readonly [serviceTypes]: { readonly argument: A; readonly reply: R };
}
export function serviceCommand<A extends DataValue, R extends DataValue>(id: string): ServiceCommand<A, R>;
export interface ServiceTarget { readonly instanceId: string }
export interface ExtensionServices {
  list(target?: ServiceTarget): Promise<Result<readonly string[]>>;
  invoke<A extends DataValue, R extends DataValue>(service: string, command: ServiceCommand<A, R>,
    argument: NoInfer<A>, target?: ServiceTarget): Promise<Result<R>>;
}
export interface DesktopServices extends ExtensionServices {
  start(name: string, packagePath?: string): Promise<Result<void>>;
  stop(name: string): Promise<Result<void>>;
}
export type StoredValue<T extends DataValue> = Readonly<{ found: true; data: T }> | Readonly<{ found: false }>;
export interface ExtensionStore<T extends DataValue> {
  keys(): Promise<Result<readonly string[]>>;
  get(key: string): Promise<Result<StoredValue<T>>>;
  set(key: string, value: T): Promise<Result<void>>;
  delete(key: string): Promise<Result<void>>;
}
export interface ExtensionStorage {
  open<T extends DataValue = DataValue>(namespace: string): ExtensionStore<T>;
}
export type MessageAttachment = Readonly<{ name: string; contentType: string; base64: string }>;
export type ServiceMessage<T extends DataValue> = Readonly<{
  id: string; body: T; attachments: readonly MessageAttachment[];
}>;
export interface ScheduledAction extends Subscription {
  readonly completion: Promise<Result<void>>;
}
export interface HeadlessContext {
  windows(): Promise<readonly ScriptWindow[]>;
  readonly terminals: TerminalServices;
  readonly services: ExtensionServices;
  readonly storage: ExtensionStorage;
  readonly package: {
    readText(path: string): Promise<Result<string>>;
    readAttachment(path: string, contentType?: string): Promise<Result<MessageAttachment>>;
  };
  readonly commands: {
    register<A, R>(command: Command<A, R>): Subscription;
    run<A, R>(command: Command<A, R>, args: NoInfer<A>): Promise<Result<R>>;
  };
}
export interface ExtensionContext extends HeadlessContext {
  readonly services: DesktopServices;
  readonly ui: {
    addSettingsPage(page: SettingsPage): Subscription;
    /** Registers a tab contribution during desktop activation. */
    addTab(tab: ExtensionTab): void;
    showWindow(window: import("dotnet:SoloUI").Window): Promise<Result<void>>;
  };
  showNotification(options: { title: string; body?: string }): Promise<Result<void>>;
}
export interface ServiceContext extends HeadlessContext {
  handle<A extends DataValue, R extends DataValue>(command: ServiceCommand<A, R>, decode: (value: DataValue) => NoInfer<A>,
    run: (argument: NoInfer<A>) => MaybePromise<Result<NoInfer<R>>>): Subscription;
  scheduleOnce(delayMilliseconds: number, action: () => MaybePromise<void>): ScheduledAction;
}

export interface ScriptInvocation {
  readonly directory: string;
  readonly args: readonly string[];
  readonly instanceId: string | null;
  readonly window: ScriptWindow | null;
  readonly pane: ScriptPane | null;
}
export interface TerminalGrid {
  readonly revision: number;
  readonly outputRevision: number;
  readonly columns: number;
  readonly alternate: boolean;
  readonly cursorRow: number;
  readonly cursorColumn: number;
  readonly firstRow: number;
  readonly historyRows: number;
  readonly timelineRows: number;
  /** First retained timeline row shown in the viewport. */
  readonly viewportTop: number;
  /** Visual blank rows above viewportTop when anchoring the end after a resize. */
  readonly viewportTopPadding: number;
  readonly rows: readonly Readonly<{ text: string; wrapped: boolean; graphemes: readonly TerminalGrapheme[] }>[];
}
export interface TerminalGrapheme {
  readonly column: number;
  readonly text: string;
  readonly width: number;
  readonly foreground: TerminalColor;
  readonly background: TerminalColor;
  readonly effects: number;
  readonly link: string | null;
  readonly directory: string | null;
  /** Selection projected onto this grapheme in the returned grid. Output keeps the pane's active selection. */
  readonly selected: boolean;
}
export type TerminalColor = Readonly<{ kind: "default" | "palette" | "rgb"; value: number }>;
export interface GraphemeChange {
  readonly row: number;
  readonly column: number;
  readonly expected: string;
  readonly replacement: string;
}
export interface GraphemeEdit extends GraphemeChange {
  readonly expectedRevision: number;
  readonly alternate: boolean;
}
export interface GraphemeBatch {
  readonly expectedRevision: number;
  readonly alternate: boolean;
  readonly buffer: "screen" | "timeline";
  readonly changes: readonly GraphemeChange[];
}
export interface TerminalGridUpdate {
  readonly pane: ScriptPane;
  readonly before: number;
  readonly revision: number;
  readonly outputRevision: number;
  readonly alternate: boolean;
  readonly cause: "output" | "edit" | "resize" | "history" | "complete";
}
export interface TerminalGridPaint {
  readonly pane: ScriptPane;
  readonly paint: number;
  readonly revision: number;
  readonly outputRevision: number;
  readonly alternate: boolean;
  readonly liveEnd: boolean;
  readonly viewportTop: number;
  readonly viewportTopPadding: number;
  readonly rows: number;
  readonly columns: number;
}
export interface TerminalOutputChunk {
  readonly pane: ScriptPane;
  readonly offset: number;
  readonly outputRevision: number;
  readonly base64: string;
}
export interface TerminalControlSequence {
  readonly pane: ScriptPane;
  readonly family: "c0" | "esc" | "csi" | "osc" | "dcs" | "apc" | "pm" | "sos";
  readonly disposition: "handled" | "ignored" | "malformed" | "cancelled" | "overLimit" | "incomplete";
  readonly start: number;
  readonly end: number;
  readonly final: number | null;
  readonly parameters: string | null;
  readonly command: number | null;
}
export interface PaneScreen {
  read(): Promise<Result<TerminalGrid>>;
  readRows(first: number, count: number): Promise<Result<TerminalGrid>>;
  replaceGrapheme(edit: GraphemeEdit): Promise<Result<number>>;
  replaceGraphemes(edit: GraphemeBatch): Promise<Result<number>>;
  onUpdated(handler: (event: TerminalGridUpdate) => MaybePromise<void>): Promise<Result<Subscription>>;
  onAfterPaint(handler: (event: TerminalGridPaint) => MaybePromise<void>): Promise<Result<Subscription>>;
}
export interface ShortcutBinding {
  readonly chord: string;
  readonly display: string;
  readonly origin: string;
  readonly effective: boolean;
  readonly assignedTo: string | null;
}
export interface ShortcutCommand {
  readonly id: string;
  readonly title: string;
  readonly group: string;
  readonly scope: string;
  readonly available: boolean;
  readonly bindings: readonly ShortcutBinding[];
}
export interface ScriptPane {
  readonly id: string;
  readonly data: SharedObjectData;
  readonly directory: string | null;
  readonly active: boolean;
  /** True while foreground work is running, including when its tab marker is dim. */
  readonly commandRunning: boolean;
  readonly elevated: boolean;
  readonly acceptsInput: boolean;
  readonly screen: PaneScreen;
  /** Moves this split pane, preserving its session. Omit index to append. */
  moveToTab(index?: number): Promise<Result<void>>;
  /** Re-splits this pane beside another pane in the same window. */
  dockTo(paneId: string, edge: TabDockEdge): Promise<Result<void>>;
  shortcuts(): Promise<Result<readonly ShortcutCommand[]>>;
  writeStdin(text: string): Promise<Result<void>>;
  writeBytes(bytes: Uint8Array): Promise<Result<void>>;
  onOutput(handler: (event: TerminalOutputChunk) => MaybePromise<void>): Promise<Result<Subscription>>;
  onRetired(handler: (event: Readonly<{ pane: ScriptPane }>) => MaybePromise<void>): Promise<Result<Subscription>>;
  onControlSequence(handler: (event: TerminalControlSequence) => MaybePromise<void>): Promise<Result<Subscription>>;
}
export type TabDockEdge = "left" | "right" | "top" | "bottom";
export interface TabNaming {
  readonly directory: string | null;
  readonly reportedDirectory: boolean;
  readonly automaticName: string;
  readonly customName: string | null;
  readonly editable: boolean;
}
export interface ScriptTab {
  readonly id: string;
  readonly data: SharedObjectData;
  readonly title: string;
  readonly selected: boolean;
  /** Visibility at snapshot time; fresh windows() reads reflect later changes. */
  readonly hidden: boolean;
  readonly panes: readonly ScriptPane[];
  naming(): Promise<Result<TabNaming>>;
  setName(name: string | null, expectedDirectory?: string): Promise<Result<void>>;
  promptRename(): Promise<Result<boolean>>;
  dockTo(paneId: string, edge: TabDockEdge): Promise<Result<void>>;
  hide(): Promise<Result<void>>;
  /** Reveals without selecting by default. Does not transfer ownership to the user. */
  show(select?: boolean): Promise<Result<void>>;
  close(): Promise<Result<void>>;
}
export interface ScriptDockedTab {
  readonly id: string;
  readonly data: SharedObjectData;
  readonly title: string;
  readonly parentTabId: string;
  readonly edge: TabDockEdge;
  readonly panes: readonly ScriptPane[];
  dockTo(paneId: string, edge: TabDockEdge): Promise<Result<void>>;
  returnToStrip(index?: number): Promise<Result<void>>;
  hide(): Promise<Result<void>>;
  close(): Promise<Result<void>>;
}
export interface TabDockingEvent {
  readonly window: ScriptWindow;
  readonly tabId: string;
  readonly parentTabId: string;
  readonly edge: TabDockEdge;
  readonly kind: "docked" | "moved" | "returned";
  readonly targetPaneId: string | null;
  readonly index: number | null;
}
export interface ScriptWindow {
  readonly id: string;
  readonly data: SharedObjectData;
  readonly title: string;
  readonly active: boolean;
  readonly tabs: readonly ScriptTab[];
  readonly dockedTabs: readonly ScriptDockedTab[];
  /** Created tabs close when this script finishes or this extension unloads, even after Show. */
  createTab(options?: CreateTabOptions): Promise<Result<ScriptTab>>;
  onTabDockingChanged(handler: (event: TabDockingEvent) => MaybePromise<void>): Promise<Result<Subscription>>;
}
export interface CreateTabOptions {
  readonly title?: string;
  /** Runs offscreen without changing the selected tab, keyboard recipient or native foreground. */
  readonly hidden?: boolean;
  readonly launch?: TerminalServiceLaunch;
}
export interface ScriptContext {
  readonly services: ExtensionServices & Partial<DesktopServices>;
  readonly storage: ExtensionStorage;
  readonly hostKind: "desktop" | "headless";
  readonly invocation: ScriptInvocation;
  windows(): Promise<readonly ScriptWindow[]>;
  readonly terminals: TerminalServices;
  showNotification(options: { title: string; body?: string }): Promise<Result<void>>;
}
export interface TerminalService {
  readonly id: string;
  readonly name: string;
  readonly paneId: string;
  readonly windowId: string | null;
  readonly directory: string | null;
  readonly running: boolean;
  readonly exitCode: number | null;
}
export interface TerminalServiceLaunch {
  readonly executable: string;
  readonly arguments?: readonly string[];
  readonly directory?: string;
}
export interface TerminalServices {
  list(): Promise<Result<readonly TerminalService[]>>;
  start(name: string, windowId: string, launch?: TerminalServiceLaunch): Promise<Result<TerminalService>>;
  attach(id: string, windowId?: string): Promise<Result<TerminalService>>;
  detach(id: string): Promise<Result<TerminalService>>;
  screen(id: string): Promise<Result<TerminalGrid>>;
  pane(id: string): Promise<Result<ScriptPane>>;
  stop(id: string): Promise<Result<void>>;
}
