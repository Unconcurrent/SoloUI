// HTML textarea APIs normalize CRLF/CR to LF; SoloUI documents retain their original UTF-16 storage.
export function textOffset(text, index, toDocument) {
  if (text.indexOf("\r\n") < 0) return Math.min(index, text.length);
  let ip = 0, op = 0;
  while (ip < text.length && (toDocument ? op : ip) < index) {
    if (text.charCodeAt(ip++) === 13 && text.charCodeAt(ip) === 10) ip++;
    op++;
  }
  return toDocument ? ip : op;
}

// DOM projection only. Roles, attributes and operations are supplied by ControlDescription's managed translator.
export function attachSemantics(api, surface, dispatchKey) {
  const root = document.createElement("div"), nodes = new Map();
  const records = new Map();
  const retired = new FinalizationRegistry(({identity, reference}) => {
    if (records.get(identity) === reference) records.delete(identity);
  });
  Object.assign(root.style, {position:"absolute", inset:"0", pointerEvents:"none", overflow:"clip", cursor:surface.canvas.style.cursor});
  root.dataset.solouiSemantics = "";
  root.inert = surface.canvas.inert;
  surface.element.append(root);
  surface.semanticRoot = root;
  surface.canvas.setAttribute("aria-hidden", "true");
  surface.input.setAttribute("aria-hidden", "true");
  const lifetime = new AbortController(), signal = lifetime.signal;
  surface.lifetime.signal.addEventListener("abort", () => lifetime.abort(), {signal,once:true});
  let editor = null, changing = false;

  function attributes(element, values) {
    for (const name of element.semanticAttributes ?? []) if (!(name in values)) element.removeAttribute(name);
    for (const [name, value] of Object.entries(values)) if (element.getAttribute(name) !== value) element.setAttribute(name, value);
    element.semanticAttributes = Object.keys(values);
  }

  function act(element, action, value = null, trusted = false) {
    if (!surface.acceptsInput || !element.isConnected || element.closest("[inert]") || signal.aborted) return Promise.resolve(false);
    return api.SemanticAction(surface.id, element.semantic.id, action, value, trusted);
  }

  root.addEventListener("focusin", event => {
    if (changing || event.target === surface.input) return;
    const element = event.target.closest("[data-semantic-node]");
    if (element) void act(element, 1).then(accepted => {
      if (!accepted && document.activeElement === element && surface.semanticFocus) {
        changing = true;
        try { surface.semanticFocus.focus({preventScroll:true}); } finally { changing = false; }
      }
    });
  }, {signal});
  root.addEventListener("click", event => {
    if (event.detail !== 0) return;
    const element = event.target.closest("[data-semantic-node]");
    if (!element?.semantic.activate) return;
    event.preventDefault();
    void act(element, element.semantic.activate, null, event.isTrusted && navigator.userActivation?.isActive === true);
  }, {signal});
  for (const type of ["keydown", "keyup"]) root.addEventListener(type, event => {
    if (event.target === surface.input) return;
    const element = event.target.closest("[data-semantic-node]");
    // A popup can take the managed keyboard while the browser keeps focus on its opener.
    // Keep dispatching from that DOM node so the managed grab receives the keys.
    if (element !== surface.semanticFocus && (surface.semanticFocus || element !== document.activeElement)) {
      event.preventDefault();
      return;
    }
    if (event.key === " ") event.preventDefault();
    dispatchKey(surface, event, type === "keydown");
  }, {signal});

  function position(element, {x,y,width,height}) {
    if (element.semanticX !== x) { element.style.left = x+"px"; element.semanticX = x; }
    if (element.semanticY !== y) { element.style.top = y+"px"; element.semanticY = y; }
    if (element.semanticWidth !== width) { element.style.width = width+"px"; element.semanticWidth = width; }
    if (element.semanticHeight !== height) { element.style.height = height+"px"; element.semanticHeight = height; }
  }

  function updateName(element, data, name) {
    if (Object.hasOwn(data.attributes, "aria-label")) {
      data.attributes["aria-label"] = name;
      element.setAttribute("aria-label", name);
      element.valueElement?.setAttribute("aria-label", name);
      if (editor === element) surface.input.setAttribute("aria-label", name);
    }
    if (data.editorHostAttributes) data.editorHostAttributes["aria-label"] = name;
    if (data.attributes.role === "paragraph" || data.attributes.role === "status") {
      element.semanticText = data.text = name;
      element.semanticTextNode.data = name;
    }
  }

  function update(changes) {
    const activeBefore = document.activeElement;
    const followedFocus = surface.element.contains(activeBefore) && activeBefore.tagName !== "IFRAME";
    changing = true;
    try {
      for (const id of changes.removed) {
        const element = nodes.get(id);
        if (element === editor) detachEditor();
        element?.remove();
        nodes.delete(id);
      }
      let reordered, waitingForParent;
      for (const data of changes.updated) {
        if (Array.isArray(data)) {
          const [id,x,y,width,height] = data;
          const element = nodes.get(id);
          Object.assign(element.semantic,{x,y,width,height});
          position(element, element.semantic);
          continue;
        }
        if (data.change !== undefined) {
          const element = nodes.get(data.change), current = element.semantic;
          if (data.order !== undefined) {
            current.order = data.order;
            (reordered ??= new Set()).add(current.parent);
          }
          if (data.name !== undefined) updateName(element, current, data.name);
          continue;
        }
        let element = nodes.get(data.id);
        if (!element) {
          element = data.identity && records.get(data.identity)?.deref() || document.createElement("div");
          if (data.identity && !records.get(data.identity)?.deref()) {
            const reference = new WeakRef(element);
            records.set(data.identity, reference);
            retired.register(element, {identity:data.identity, reference});
          }
          Object.assign(element.style, {position:"absolute", opacity:"0", color:"transparent", overflow:"clip"});
          element.soloUIRecords = start => !signal.aborted && element.isConnected && Number.isInteger(start) &&
            start >= 0 && start < element.semantic.records && api.SemanticPage(surface.id, element.semantic.id, start);
          nodes.set(data.id, element);
        }
        element.dataset.semanticNode = data.id;
        element.id = data.domId;
        element.soloUIFullName = () => !signal.aborted && element.isConnected && nodes.get(data.id) === element
          ? api.SemanticName(surface.id, data.id) : null;
        element.soloUIAction = (name, value = null) => Object.hasOwn(data.operations,name) &&
          (value === null || typeof value === "string") ? act(element, data.operations[name], value) : Promise.resolve(false);
        if (!element.semantic || element.semantic.order !== data.order || element.semantic.parent !== data.parent) {
          (reordered ??= new Set()).add(data.parent);
        }
        if (data.document !== undefined || data.keepText) {
          data.text = data.value = data.document ?? element.semantic.value;
        }
        element.semantic = data;
        position(element, data);
        attributes(element, data.nativeValue ? data.editorHostAttributes : data.attributes);
        element.hidden = !data.visible;
        if (data.focusable && surface.acceptsInput && !data.nativeValue) element.tabIndex = -1;
        else element.removeAttribute("tabindex");
        element.style.pointerEvents = data.visible && surface.acceptsInput ? "auto" : "none";
        if (data.text !== element.semanticText || (data.editor && !data.focused && element === editor)) {
          element.semanticText = data.text;
          if (!element.semanticTextNode) { element.semanticTextNode = document.createTextNode(""); element.prepend(element.semanticTextNode); }
          element.semanticTextNode.data = data.nativeValue || (data.editor && data.focused) ? "" : data.text;
        }
        if (data.nativeValue && editor !== element) attachValue(element);
        const container = data.parent ? nodes.get(data.parent) : root;
        if (!container) {
          // Record descriptions can precede their own list or table.
          (waitingForParent ??= []).push(element);
        } else if (element.parentNode !== container) {
          container.append(element);
          (reordered ??= new Set()).add(data.parent);
        }
      }
      if (waitingForParent) for (const element of waitingForParent) {
        const parent = element.semantic.parent;
        nodes.get(parent).append(element);
        (reordered ??= new Set()).add(parent);
      }
      // Sort each affected sibling list once. Rows moving together already have the right order.
      if (reordered) for (const id of reordered) {
        const container = nodes.get(id) ?? root;
        let previous = -Infinity;
        for (let child = container.firstElementChild; child; child = child.nextElementSibling) {
          if (!child.semantic) continue;
          if (child.semantic.order < previous) {
            const ordered = Array.from(container.children).filter(node => node.semantic);
            ordered.sort((a, b) => a.semantic.order - b.semantic.order);
            let next = container.firstElementChild;
            for (const node of ordered) {
              while (next && !next.semantic) next = next.nextElementSibling;
              if (node === next) next = next.nextElementSibling;
              else container.insertBefore(node, next);
            }
            break;
          }
          previous = child.semantic.order;
        }
      }
      let focused = null;
      for (const element of nodes.values()) {
        if (element.semantic.visible && element.semantic.focusRank > (focused?.semantic.focusRank ?? 0)) focused = element;
      }
      if (editor && (editor !== focused || !focused?.semantic.editor)) detachEditor();
      if (focused?.semantic.editor) attachEditor(focused);
      surface.semanticFocus = focused?.semantic.editor ? surface.input : focused;
      const active = document.activeElement;
      if (focused && (followedFocus || surface.element.contains(active) && active.tagName !== "IFRAME")) {
        const target = surface.semanticFocus;
        if (active !== target) target.focus({preventScroll:true});
      }
    } finally { changing = false; }
  }

  function detachEditor() {
    if (!editor) return;
    const previous = editor;
    attributes(previous, previous.semantic.nativeValue ? previous.semantic.editorHostAttributes : previous.semantic.attributes);
    if (previous.semanticTextNode) previous.semanticTextNode.data = previous.semantic.nativeValue ? "" : previous.semantic.text ?? "";
    // The input never leaves its place in the page: moving or replacing it would take focus, and the keyboard, away.
    previous.removeAttribute("aria-owns");
    attributes(surface.input, {});
    surface.input.readOnly = surface.input.disabled = false;
    surface.input.value = "";
    surface.input.soloUIAction = null;
    surface.input.setAttribute("aria-hidden", "true");
    surface.semanticEditor = null;
    editor = null;
    if (previous.semantic.nativeValue && previous.isConnected) attachValue(previous);
  }

  function attachValue(element) {
    const data = element.semantic;
    if (!element.valueElement) {
      const value = document.createElement("input");
      value.type = "text"; value.readOnly = true; value.autocomplete = "off";
      Object.assign(value.style,{position:"absolute",inset:"0",width:"100%",height:"100%",boxSizing:"border-box",opacity:"0",cursor:"inherit"});
      element.valueElement = value;
    }
    const value = element.valueElement;
    attributes(value,data.attributes);
    value.value = data.value ?? "";
    value.tabIndex = -1;
    value.disabled = data.attributes["aria-disabled"] === "true" || !surface.acceptsInput;
    value.soloUIAction = (name,text = null) => value.isConnected ? element.soloUIAction(name,text) : Promise.resolve(false);
    if (value.parentNode !== element) element.prepend(value);
  }

  function attachEditor(element) {
    const data = element.semantic, input = surface.input;
    if (editor !== element) {
      detachEditor();
      editor = element;
      element.valueElement?.remove();
      // The named host owns the input in the accessibility tree while the element itself stays where it is.
      element.setAttribute("aria-owns", input.id);
    }
    attributes(element,data.editorHostAttributes);
    element.removeAttribute("tabindex");
    if (element.semanticTextNode) element.semanticTextNode.data = "";
    attributes(input, data.attributes);
    input.removeAttribute("aria-hidden");
    input.readOnly = data.attributes["aria-readonly"] === "true" && !surface.textEnabled;
    input.disabled = data.attributes["aria-disabled"] === "true";
    input.soloUIAction = (name, value = null) => input.isConnected && surface.input === input ?
      element.soloUIAction(name,value) : Promise.resolve(false);
    surface.semanticEditor = element;
    // The stable named host exposes control bounds; the existing native proxy stays at the authoritative IME caret.
    let x = 0, y = 0;
    for (let part = data; part; part = nodes.get(part.parent)?.semantic) {
      x += part.x;
      y += part.y;
    }
    Object.assign(input.style, {left:(surface.caretX ?? x)+"px", top:(surface.caretY ?? y)+"px"});
    const raw = data.editText ?? data.value ?? "";
    if (!surface.session && !data.password) {
      if ((surface.editorDocumentValue !== raw || input.value !== surface.editorValue) && input.value !== raw) input.value = raw;
      surface.editorDocumentValue = raw;
      surface.editorValue = input.value;
    }
    if (!surface.session && !data.password && data.editCaret !== undefined) {
      const local = index => Math.min(raw.length, Math.max(0, index - (data.editOffset ?? 0)));
      const start = textOffset(raw, local(Math.min(data.editCaret, data.editAnchor)), false);
      const end = textOffset(raw, local(Math.max(data.editCaret, data.editAnchor)), false);
      const direction = data.editCaret < data.editAnchor ? "backward" : "forward";
      if (input.selectionStart !== start || input.selectionEnd !== end ||
          (start !== end && input.selectionDirection !== direction)) input.setSelectionRange(start, end, direction);
    }
  }

  return {
    update,
    refreshEditor() { if (editor) attachEditor(editor); },
    dispose() {
      lifetime.abort();
      detachEditor();
      attributes(surface.input, {});
      surface.input.setAttribute("aria-hidden", "true");
      surface.semanticFocus = null;
      nodes.clear(); records.clear(); root.remove();
    }
  };
}
