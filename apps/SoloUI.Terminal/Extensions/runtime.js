"use strict";

(() => {
  const cache = new Map();
  const pages = new Map();
  const tabs = new Map();
  const commands = new Map();
  const views = new Map();
  let nextWindow = 0;

  function subscription(remove) {
    let alive = true;
    function dispose() {
      if (alive) { alive = false; remove(); }
    }
    return { dispose, [Symbol.dispose]: dispose };
  }

  const ok = value => ({ ok: true, value });
  const failed = (code, message) => ({ ok: false, code, message });

  const api = { Control: __extensionControlBase, defineCommand: command => command,
    serviceCommand: id => Object.freeze({ id }) };
  let compatibilityTypes;
  for (const name of ["Button", "Label", "StackPanel"]) {
    Object.defineProperty(api, name, { get() {
      const types = __requireDotNet("dotnet:SoloUI.Controls");
      compatibilityTypes ??= {
        Button: types.Button,
        Label: class extends types.Label { constructor(options) { super({ wrapping: "wrap", ...options }); } },
        StackPanel: class extends types.StackPanel { constructor(options) { super({ spacing: 8, ...options }); } },
      };
      return compatibilityTypes[name];
    } });
  }

  function register(map, value, changed = () => {}) {
    if (typeof value?.id !== "string" || !value.id.trim() || map.has(value.id))
      throw new TypeError("A contribution needs a unique nonempty ID.");
    map.set(value.id, value);
    changed();
    return subscription(() => {
      map.delete(value.id);
      changed();
    });
  }

  const context = {
    ...__extensionServices,
    windows: __terminalWindowSnapshots,
    terminals: __terminalSessions,
    package: {
      async readText(name) {
        const value = __readAsset(name);
        return value === null ? failed("unavailable", `Package file '${name}' was not found.`) : ok(value);
      },
      async readAttachment(path, contentType = "application/octet-stream") {
        const base64 = __readAssetBytes(path);
        return base64 === null ? failed("unavailable", `Package file '${path}' was not found.`)
          : ok({ name: path.split("/").pop(), contentType, base64 });
      },
    },
    commands: {
      register: command => register(commands, command, () => {
        if (__hasDesktop) __extensionCommandsChanged(__extensionCommands());
      }),
      async run(command, args, invocation = { callerDirectory: null }) {
        if (commands.get(command.id) !== command) return failed("retired", "The command is not registered.");
        return await command.run(command.decodeArgs(args), invocation);
      },
    },
  };
  if (__canScheduleService) {
    context.handle = (operation, decodeArgs, run) => register(commands,
      { id: operation.id, title: operation.id, decodeArgs, run });
  }
  if (__hasDesktop) {
    context.ui = {
      addSettingsPage(page) {
        if (page.tabLifecycle === "whileEnabled")
          return register(tabs, { id: page.id, title: page.title, open: "onEnable", create: view => page.create({}, view) });
        const settings = register(pages, page);
        if (page.openInTab !== true) return settings;
        // Adapt the older dual-surface API at its registration boundary.
        try {
          const tab = register(tabs, { id: page.id, title: page.title, async create(view) {
            const { ScrollView, StackPanel } = __requireDotNet("dotnet:SoloUI.Controls");
            const root = await page.create({}, view);
            return new ScrollView({ children: [new StackPanel({
              padding: { left: 12, top: 12, right: 12, bottom: 12 }, spacing: 8, children: [root],
            })] });
          } });
          return subscription(() => { tab.dispose(); settings.dispose(); });
        } catch (error) {
          settings.dispose();
          throw error;
        }
      },
      addTab(tab) {
        const open = tab.open === "whileEnabled" ? "onEnable" : tab.open;
        if (open !== undefined && open !== "fromMenu" && open !== "onEnable")
          throw new TypeError("Use fromMenu or onEnable for a tab's opening policy.");
        register(tabs, { id: tab.id, title: tab.title, open, create: view => tab.create(view) });
      },
      showWindow: async root => {
        const id = "window-" + ++nextWindow;
        const view = { id, index: new Map(), closed: false, window: true };
        views.set(id, view);
        try {
          const tree = __describeControl(root, view);
          const result = JSON.parse(await __extensionShowWindow(id, JSON.stringify(tree)));
          if (!result.ok) __extensionCloseView(id);
          return result;
        } catch (error) {
          __extensionCloseView(id);
          return failed("invalid", String(error));
        }
      },
    };
    context.showNotification = async options => JSON.parse(await __notify(JSON.stringify(options)));
  }

  function load(name) {
    if (cache.has(name)) return cache.get(name).exports;
    const module = { exports: {} };
    cache.set(name, module);
    try {
      const source = __readModule(name);
      const run = new Function("require", "module", "exports", source + "\n//# sourceURL=" + encodeURI(name));
      run(request => {
        if (request === "soloterm") return api;
        if (request === "dotnet" || request.startsWith("dotnet:")) return __requireDotNet(request);
        return load(__resolveModule(name, request));
      }, module, module.exports);
      return module.exports;
    } catch (error) {
      cache.delete(name);
      throw error;
    }
  }

  globalThis.__extensionActivate = async () => {
    const entry = load(__entry);
    if (typeof entry.activate !== "function") throw new TypeError(`Export activate(ctx) from '${__entry}'.`);
    await entry.activate(context);
    return JSON.stringify({
      settings: Array.from(pages.values(), page => ({ id: page.id, title: String(page.title) })),
      tabs: Array.from(tabs.values(), tab =>
        ({ id: tab.id, title: String(tab.title), openOnEnable: tab.open === "onEnable" })),
    });
  };
  globalThis.__extensionView = async (id, pageId, settings) => {
    const data = JSON.parse(settings);
    const inTab = data.surface === "tab";
    const page = (inTab ? tabs : pages).get(pageId);
    if (!page) throw new TypeError("The extension view is no longer registered.");
    const view = { id, index: new Map(), closed: false };
    views.set(id, view);
    try {
      const root = await (inTab ? page.create(tabContext(view, data)) : page.create({}, data));
      if (views.get(id) !== view) return "null";
      return JSON.stringify(__describeControl(root, view));
    } catch (error) {
      if (views.get(id) === view) __extensionCloseView(id);
      throw error;
    }
  };
  function tabContext(view, data) {
    let nextResource = 0;
    view.timers = new Map();
    view.activityHandlers = new Set();

    async function use(pending) {
      if (view.closed) return failed("retired", "This extension tab has closed.");
      try { return JSON.parse(await pending()); }
      catch (error) { return failed(view.closed ? "retired" : "unavailable", String(error)); }
    }

    const release = id => use(() => __extensionReleaseViewResource(view.id, id));

    return Object.freeze({
      ...data,
      onActivityChanged(handler) {
        if (typeof handler !== "function") throw new TypeError("Expected a tab activity callback.");
        if (view.closed) return subscription(() => {});
        const entry = { handler };
        view.activityHandlers.add(entry);
        return subscription(() => view.activityHandlers.delete(entry));
      },
      every(milliseconds, handler) {
        if (!Number.isInteger(milliseconds) || milliseconds < 1 || milliseconds > 2147483647)
          throw new RangeError("Use a positive integer timer interval.");
        if (typeof handler !== "function") throw new TypeError("Expected a timer callback.");
        const id = ++nextResource;
        if (!view.closed) view.timers.set(id, handler);
        const ready = use(() => __extensionViewTimer(view.id, id, milliseconds));
        void ready.then(result => { if (!result.ok) view.timers.delete(id); });
        return { ready, ...subscription(() => {
          view.timers.delete(id);
          void ready.then(result => { if (result.ok) return release(id); });
        }) };
      },
      setImage(image, path) {
        if (view.closed) return Promise.resolve(failed("retired", "This extension tab has closed."));
        const control = __extensionControlInView(image, view);
        if (control === null) return Promise.resolve(failed("invalid", "Use a mounted Image from this tab."));
        if (path !== null && (typeof path !== "string" || !path.length))
          return Promise.resolve(failed("invalid", "Supply a package image path or null."));
        return use(() => __extensionImage(view.id, control, path ?? ""));
      },
      async playAudio(path, { loop = false, whileActive = true, gain = 1 } = {}) {
        if (typeof path !== "string" || !path.length)
          return failed("invalid", "Supply a package audio path.");
        const id = ++nextResource;
        const result = await use(() => __extensionViewAudio(view.id, id, path, loop, whileActive, gain));
        return result.ok ? ok({
          state: () => use(() => __extensionViewAudioState(view.id, id)),
          retry: () => use(() => __extensionRetryViewAudio(view.id, id)),
          stop: () => release(id),
        }) : result;
      },
    });
  }

  globalThis.__extensionTabActivity = async (id, active) => {
    const view = views.get(id);
    if (!view?.activityHandlers || view.active === active) return;
    view.active = active;
    const previous = view.activityDelivery;
    const delivery = previous ? previous.catch(() => {}).then(deliver) : deliver();
    view.activityDelivery = delivery;
    try { await delivery; }
    finally { if (view.activityDelivery === delivery) view.activityDelivery = undefined; }

    async function deliver() {
      for (const entry of [...view.activityHandlers]) {
        if (!view.closed && view.activityHandlers.has(entry)) await entry.handler(active);
      }
    }
  };

  globalThis.__extensionTabTick = async (id, timer) => {
    const view = views.get(id);
    if (view && !view.closed) await view.timers?.get(timer)?.();
  };

  globalThis.__extensionControlEvent = async (viewId, id, name, state) => {
    const view = views.get(viewId);
    if (view) await __notifyControl(view.index, id, name, JSON.parse(state));
  };
  globalThis.__extensionNativeRemove = (viewId, parentId, childId) => {
    const view = views.get(viewId);
    if (view) __retireNativeChild(view, parentId, childId);
  };
  globalThis.__extensionCloseView = id => {
    const view = views.get(id);
    if (view) {
      __retireControls(view);
      view.activityHandlers?.clear();
      view.timers?.clear();
    }
    views.delete(id);
  };
  function decodeCli(fields, arguments_) {
    if (arguments_[0] === "--args-json") {
      if (arguments_.length !== 2) throw new TypeError("Use --args-json with a single JSON value.");
      return JSON.parse(arguments_[1]);
    }
    if (!fields && arguments_.length === 0) return null;
    const definitions = Object.entries(fields ?? {});
    const flags = new Map(definitions.map(([key, field]) => ["--" + (field.flag ?? key), [key, field]]));
    const positions = new Map(definitions.filter(([, field]) => field.position !== undefined).map(pair => [pair[1].position, pair]));
    const values = Object.create(null);
    let position = 0;
    let literal = false;
    for (let index = 0; index < arguments_.length; index++) {
      let argument = arguments_[index];
      if (!literal && argument === "--") { literal = true; continue; }
      const flag = !literal && argument.startsWith("--");
      const entry = flag ? flags.get(argument) : positions.get(position++);
      if (!entry) throw new TypeError(`Unexpected argument '${argument}'.`);
      const [key, field] = entry;
      if (field.kind === "boolean" && flag) {
        if (key in values) throw new TypeError(`Argument '${key}' was supplied twice.`);
        values[key] = true;
        continue;
      }
      if (flag) argument = arguments_[++index];
      if (argument === undefined || (flag && argument.startsWith("--"))) throw new TypeError(`Missing value for '${key}'.`);
      if (field.kind === "strings") {
        (values[key] ??= []).push(argument);
        continue;
      }
      if (key in values) throw new TypeError(`Argument '${key}' was supplied twice.`);
      if (field.kind === "number") {
        const number = Number(argument);
        if (!argument.trim() || !Number.isFinite(number)) throw new TypeError(`Expected a number for '${key}'.`);
        values[key] = number;
      } else if (field.kind === "boolean") {
        if (argument !== "true" && argument !== "false") throw new TypeError(`Expected true or false for '${key}'.`);
        values[key] = argument === "true";
      } else values[key] = argument;
    }
    for (const [key, field] of definitions) {
      if (field.required && !(key in values)) throw new TypeError(`Missing required argument '${key}'.`);
    }
    return values;
  }

  globalThis.__extensionRunCommand = async (id, args, callerDirectory) => {
    const command = commands.get(id);
    if (!command) return JSON.stringify(failed("unavailable", `Command '${id}' was not found.`));
    let values;
    try { values = decodeCli(command.cli, JSON.parse(args)); }
    catch (error) { return JSON.stringify(failed("invalid", error.message)); }
    return JSON.stringify(await context.commands.run(command, values, { callerDirectory }));
  };
  globalThis.__serviceInvoke = async (id, argument) => {
    const command = commands.get(id);
    if (!command) return JSON.stringify(failed("unavailable", `Command '${id}' was not found.`));
    let args;
    try { args = command.decodeArgs(JSON.parse(argument)); }
    catch (error) { return JSON.stringify(failed("invalid", String(error))); }
    return JSON.stringify(await command.run(args, { callerDirectory: null }));
  };
  globalThis.__extensionInvokeShortcut = async (id, callerDirectory, windowId, paneId) => {
    const command = commands.get(id);
    if (!command) return JSON.stringify(failed("retired", "The command is not registered."));
    return JSON.stringify(await context.commands.run(command, command.shortcutArguments ?? null,
      { callerDirectory, windowId, paneId }));
  };
  globalThis.__extensionCommands = () => JSON.stringify(Array.from(commands.values(), command =>
    ({ id: command.id, title: String(command.title), cli: command.cli ?? {} })));
})();
