"use strict";

(() => {
  let nextId = 0;
  const states = new WeakMap();
  const failed = (code, message) => ({ ok: false, code, message });
  const retired = () => failed("retired", "This control's view has closed.");
  const mounting = () => failed("busy", "This control is being mounted.");

  class Control {
    constructor(type, { children = [], ...options }) {
      const state = { id: ++nextId, type, options, children: [...children], events: new Map(), view: null, retired: false };
      states.set(this, state);
      Object.defineProperty(this, "data", { value: __objectDataFor("control", () =>
        (state.view?.id ?? "") + "/" + state.id) });
    }

    async get() {
      const control = states.get(this);
      if (control.retired) return retired();
      if (!control.view) return failed("unavailable", "The control has not been mounted.");
      return JSON.parse(await __controlRead(control.view.id, control.id));
    }

    own(resource) {
      if (typeof resource?.[Symbol.dispose] !== "function") throw new TypeError("Expected a disposable resource.");
      const control = states.get(this);
      if (control.retired) resource[Symbol.dispose]();
      else (control.resources ??= new Set()).add(resource);
      return resource;
    }

    async set(options) {
      const control = states.get(this);
      if (control.retired) return retired();
      if (control.pending) return mounting();
      if (!control.view) {
        Object.assign(control.options, options);
        return { ok: true };
      }
      return JSON.parse(await __controlWrite(control.view.id, control.id, JSON.stringify(options)));
    }

    async dispose() {
      const control = states.get(this);
      if (control.retired) return retired();
      if (control.pending) return mounting();
      if (!control.view) {
        retireBranch(control, null);
        return { ok: true };
      }
      const parent = control.parent;
      if (!parent && control.view.window) {
        const result = await this.closeAsync();
        if (!result.ok) return result;
        return result.value ? { ok: true } : failed("canceled", "The window stayed open.");
      }
      if (!parent) return failed("invalid", "Close the view to dispose its root.");
      return replaceChildren(parent, () => parent.children.filter(child => child !== this));
    }
  }
  globalThis.__extensionControlBase = Control;
  globalThis.__extensionControlInView = (instance, view) => {
    const control = states.get(instance);
    return control?.view === view && !control.retired ? control.id : null;
  };

  globalThis.__boundControl = (type, events, limit, actions) => {
    class BoundControl extends Control {
      constructor(options = {}) { super(type, options); }
    }
    if (limit !== 0) Object.defineProperty(BoundControl.prototype, "setChildren", { value(children) {
      if (!Array.isArray(children) || (limit > 0 && children.length > limit) || new Set(children).size !== children.length)
        return Promise.resolve(failed("invalid", "Use distinct children within this control's capacity."));
      const requested = [...children];
      return replaceChildren(states.get(this), () => requested);
    } });
    for (const name of actions) {
      Object.defineProperty(BoundControl.prototype, name, { value: async function (...args) {
        const control = states.get(this);
        if (control.retired) return retired();
        if (!control.view) return failed("unavailable", "The control has not been mounted.");
        return JSON.parse(await __controlCall(control.view.id, control.id, name, JSON.stringify(args)));
      } });
    }
    for (const name of events) {
      Object.defineProperty(BoundControl.prototype, "on" + name, { value(handler) {
        if (typeof handler !== "function") throw new TypeError("Expected a control callback.");
        const control = states.get(this);
        if (control.retired) throw new TypeError("This control's view has closed.");
        if (control.pending) throw new TypeError("This control is being mounted.");
        let signal = control.events.get(name);
        if (!signal) {
          const ready = control.view ? listen(control, name, true) : Promise.resolve({ ok: true });
          control.events.set(name, signal = { entries: new Set(), ready });
        }
        const { entries, ready } = signal;
        const registration = { handler };
        entries.add(registration);
        const dispose = () => {
          if (!entries.delete(registration) || entries.size !== 0 || control.events.get(name) !== signal) return;
          control.events.delete(name);
          if (control.view) void listen(control, name, false);
        };
        return { ready, dispose, [Symbol.dispose]: dispose };
      } });
    }
    return BoundControl;
  };

  async function listen(control, name, enabled) {
    try { return JSON.parse(await __controlListen(control.view.id, control.id, name, enabled)); }
    catch (error) { return failed("unavailable", String(error)); }
  }

  function describe(instance, entries, parent = null) {
    const control = states.get(instance);
    if (!control || control.view || control.pending || control.retired || entries.has(control.id))
      throw new TypeError("Use fresh, distinct controls for new children.");
    const events = [...control.events.keys()];
    entries.set(control.id, { instance, control, parent, events });
    return { id: control.id, type: control.type, options: control.options, events,
      children: control.children.map(child => describe(child, entries, control)) };
  }

  function admit(entries, view) {
    for (const [id, entry] of entries) {
      entry.control.view = view;
      entry.control.parent = entry.parent;
      view.index.set(id, entry);
      for (const event of entry.events) {
        if (!entry.control.events.has(event)) void listen(entry.control, event, false);
      }
    }
  }

  globalThis.__describeControl = (instance, view) => {
    const entries = new Map();
    const tree = describe(instance, entries);
    admit(entries, view);
    return tree;
  };

  async function replaceChildren(control, desired) {
    if (control.retired) return retired();
    if (control.pending) return mounting();
    const view = control.view;
    if (!view) {
      control.children = desired();
      return { ok: true };
    }
    const previous = view.mutation;
    const operation = previous ? previous.catch(() => {}).then(update) : update();
    view.mutation = operation;
    try { return await operation; }
    finally { if (view.mutation === operation) view.mutation = undefined; }

    async function update() {
      if (control.retired) return retired();
      const children = desired();
      const existing = new Set(control.children);
      const entries = new Map();
      let requested;
      try {
        requested = children.map(child => existing.has(child) ? { id: states.get(child).id } : describe(child, entries, control));
      } catch (error) {
        return failed("invalid", String(error));
      }
      for (const entry of entries.values()) entry.control.pending = view;
      try {
        const result = JSON.parse(await __controlChildren(view.id, control.id, JSON.stringify(requested)));
        if (view.closed || control.retired) return retired();
        if (!result.ok) return result;
        const kept = new Set(children);
        for (const child of control.children) {
          if (!kept.has(child)) retireBranch(states.get(child), view);
        }
        control.children = children;
        admit(entries, view);
        return result;
      } finally {
        for (const entry of entries.values()) entry.control.pending = null;
      }
    }
  }

  function retireBranch(control, view) {
    if (!control || control.retired || control.view !== view) return;
    const children = control.children;
    const id = control.id;
    retire(control);
    view?.index.delete(id);
    for (const child of children) retireBranch(states.get(child), view);
  }

  function retire(control) {
    control.retired = true;
    const resources = control.resources;
    control.resources = null;
    if (resources) for (const resource of resources) {
      try { resource[Symbol.dispose](); }
      catch (error) { __extensionReportError(String(error)); }
    }
    control.events.clear();
    control.children = [];
    control.view = null;
    control.parent = null;
  }

  globalThis.__retireControls = view => {
    view.closed = true;
    for (const { control } of view.index.values()) retire(control);
    view.index.clear();
  };

  globalThis.__retireNativeChild = (view, parentId, childId) => {
    const parent = view.index.get(parentId)?.control;
    const child = view.index.get(childId);
    if (!parent || !child) return;
    parent.children = parent.children.filter(instance => instance !== child.instance);
    retireBranch(child.control, view);
  };

  globalThis.__notifyControl = async (index, id, name, state) => {
    const instance = index.get(id);
    const control = instance?.control;
    if (!control?.events.has(name)) return;
    const delivery = control.delivery ? control.delivery.catch(() => {}).then(deliver) : deliver();
    control.delivery = delivery;
    try { await delivery; }
    finally { if (control.delivery === delivery) control.delivery = undefined; }

    async function deliver() {
      const entries = control.events.get(name)?.entries;
      if (!entries) return;
      if (state.args) Object.freeze(state.args);
      const event = Object.freeze({ ...state, control: instance.instance });
      for (const entry of [...entries]) {
        if (!control.retired && entries.has(entry)) await entry.handler(event);
      }
    }
  };
})();
