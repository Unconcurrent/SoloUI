#!/usr/bin/env node
import { readFile, writeFile } from 'node:fs/promises';
import { createInterface } from 'node:readline';
import { pathToFileURL } from 'node:url';
import { spawn } from 'node:child_process';

// All UI discovery and state comes from the public SoloUI inspector, never an accessibility or private app tree.
export async function connectCdp(address) {
  const socket = new WebSocket(address);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  let next = 0;
  const pending = new Map(), listeners = new Map();
  socket.addEventListener('message', event => {
    const message = JSON.parse(event.data);
    if (message.id) {
      const waiter = pending.get(message.id);
      if (!waiter) return;
      pending.delete(message.id);
      clearTimeout(waiter.timer);
      if (message.error) waiter.reject(new Error(message.error.message));
      else waiter.resolve(message.result);
    } else for (const listener of listeners.get(message.method) ?? []) listener(message.params);
  });
  socket.addEventListener('close', () => {
    for (const waiter of pending.values()) { clearTimeout(waiter.timer); waiter.reject(new Error('DevTools disconnected.')); }
    pending.clear();
  });
  return {
    send(method, params = {}) {
      return new Promise((resolve, reject) => {
        const id = ++next;
        const timer = setTimeout(() => { pending.delete(id); reject(new Error(`DevTools timeout: ${method}`)); }, 65000);
        pending.set(id, { resolve, reject, timer });
        socket.send(JSON.stringify({ id, method, params }));
      });
    },
    on(method, listener) {
      const group = listeners.get(method) ?? [];
      group.push(listener); listeners.set(method, group);
    },
    close() { socket.close(); }
  };
}

export async function connectInspector(endpoint, pageUrl) {
  let address = endpoint;
  if (!endpoint.startsWith('ws:')) {
    const response = await fetch(new URL('/json/list', endpoint));
    if (!response.ok) throw new Error('Cannot discover the development browser.');
    const pages = (await response.json()).filter(page => page.type === 'page' && (!pageUrl || page.url === pageUrl));
    if (pages.length !== 1) throw new Error('Select exactly one development page with --page URL or a page WebSocket URL.');
    address = pages[0].webSocketDebuggerUrl;
  }
  return inspectorClient(await connectCdp(address));
}

export function inspectorClient(cdp) {
  let logicalKeys;
  const contacts = new Map();
  async function evaluate(expression) {
    const result = await cdp.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.text + ': ' + result.exceptionDetails.exception?.description);
    return result.result.value;
  }
  async function request(value) {
    const json = JSON.stringify(value);
    return JSON.parse(await evaluate(`globalThis.soloUIInspector(${JSON.stringify(json)})`));
  }
  async function execute(value) {
    if (value.operation === 'capture' && !value.changedOnly) return capture(value);
    if (value.operation !== 'input' || value.path === 'simulated-input') return request(value);
    const before = await request({ operation: 'inspect', ...selector(value) });
    if (!before.ok) return before;
    const state = before.state;
    if (!state.inputAvailable) return { ...before, ok: false, error: 'Refused', message: 'The target cannot take input.' };
    if (!state.pageBounds) return { ok: false, error: 'Unavailable', message: 'No live browser surface geometry.' };
    const flags = value.modifiers ?? 0;
    if (!Number.isInteger(flags) || flags < 0 || flags > 15)
      return { ok: false, error: 'InvalidValue', state, message: 'Use SoloUI modifier flags Shift=1, Control=2, Alt=4, Meta=8.' };
    const modifiers = (flags & 1) << 3 | flags & 2 | (flags & 4) >> 2 | (flags & 8) >> 1;
    for (const field of ['x', 'y', 'dx', 'dy']) {
      if (value[field] !== undefined && (typeof value[field] !== 'number' || !Number.isFinite(Math.fround(value[field]))))
        return { ok: false, error: 'InvalidValue', state, message: field + ' must be a finite logical coordinate.' };
    }
    for (const field of ['deleteBefore', 'deleteAfter']) {
      if (value[field] !== undefined && (!Number.isInteger(value[field]) || value[field] < 0 || value[field] > 2147483647))
        return { ok: false, error: 'InvalidValue', state, message: field + ' must be a nonnegative Int32.' };
    }
    const metrics = await cdp.send('Page.getLayoutMetrics');
    const viewport = metrics.cssVisualViewport ?? metrics.visualViewport;
    const bounds = state.bounds, page = state.pageBounds;
    const x = page.x + (value.x ?? bounds.x + bounds.width / 2) * page.width / state.viewport.width - viewport.pageX;
    const y = page.y + (value.y ?? bounds.y + bounds.height / 2) * page.height / state.viewport.height - viewport.pageY;
    switch (value.input) {
      case 'click':
        await cdp.send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1 });
        await cdp.send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', clickCount: 1 });
        break;
      case 'pointerMove': await cdp.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y }); break;
      case 'pointerDown': case 'pointerUp':
        await cdp.send('Input.dispatchMouseEvent', {
          type: value.input === 'pointerDown' ? 'mousePressed' : 'mouseReleased', x, y, button: 'left', clickCount: 1
        }); break;
      case 'scroll':
        await cdp.send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: value.dx ?? 0, deltaY: value.dy ?? 0 }); break;
      case 'text': case 'composition':
        if (!state.focused) return { ok: false, error: 'Refused', state, message: 'The target does not own keyboard focus.' };
        if (typeof value.text !== 'string' || value.input === 'composition' && typeof value.composition !== 'string')
          return { ok: false, error: 'InvalidValue', state, message: 'Text and composition must be strings.' };
        if (value.deleteBefore || value.deleteAfter)
          return { ok: false, error: 'Unavailable', state, message: 'Real browser input does not expose surrounding deletion.' };
        if (value.input === 'text' || value.text) await cdp.send('Input.insertText', { text: value.text });
        if (value.input === 'composition') await cdp.send('Input.imeSetComposition', {
          text: value.composition, selectionStart: value.composition.length, selectionEnd: value.composition.length
        });
        break;
      case 'keyDown': case 'keyUp':
        if (!state.focused) return { ok: false, error: 'Refused', state, message: 'The target does not own keyboard focus.' };
        logicalKeys ??= (await request({ operation: 'attach' })).keys;
        if (!logicalKeys?.includes(value.key) || value.key === 'None')
          return { ok: false, error: 'InvalidValue', state, message: 'Unknown SoloUI logical key.' };
        const key = browserKey(value.key);
        if (!key) return { ok: false, error: 'Unavailable', state, message: 'This logical key has no real browser encoding.' };
        await cdp.send('Input.dispatchKeyEvent', { type: value.input === 'keyDown' ? 'keyDown' : 'keyUp',
          ...key, modifiers }); break;
      case 'touchDown': case 'touchMove': case 'touchUp': case 'touchCancel': {
        const id = value.contact;
        if (!Number.isSafeInteger(id) || id < 0)
          return { ok: false, error: 'InvalidValue', state, message: 'A touch contact must be a nonnegative safe integer.' };
        if (value.input !== 'touchDown' && !contacts.has(id))
          return { ok: false, error: 'Refused', state, message: 'This touch contact is not active.' };
        const next = new Map(contacts);
        if (value.input === 'touchCancel') next.clear();
        else if (value.input === 'touchUp') next.delete(id);
        else next.set(id, { x, y, id });
        await cdp.send('Input.dispatchTouchEvent', { type: value.input === 'touchDown' ? 'touchStart' :
          value.input === 'touchMove' ? 'touchMove' : value.input === 'touchCancel' ? 'touchCancel' : 'touchEnd',
          touchPoints: [...next.values()] });
        contacts.clear();
        for (const [contact, point] of next) contacts.set(contact, point);
        break;
      }
      default: return { ok: false, error: 'Unavailable', message: 'Unsupported real browser input.' };
    }
    await evaluate('new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))');
    const retired = () => ({ ok: true, session: before.session, path: 'browser-input', state: { ...state, retired: true } });
    if (!await evaluate("typeof globalThis.soloUIInspector === 'function'")) return retired();
    const after = await request({ operation: 'inspect', target: state.target, session: before.session });
    if (!after.ok && ['StaleTarget', 'StaleSession', 'TargetNotFound'].includes(after.error)) return retired();
    return { ...after, path: 'browser-input' };
  }
  async function capture(value) {
    const current = await request({ operation: 'inspect', ...selector(value) });
    if (!current.ok) return current;
    const state = current.state, page = state.pageBounds;
    if (!page || !state.presentedFrame) return { ok: false, error: 'NotPresented', state, message: 'No presented browser surface.' };
    const tree = await request({ operation: 'tree' });
    if (!tree.ok) return tree;
    const masks = tree.nodes.filter(node => node.sensitive && node.visible && node.pageBounds).map(node => {
      const surface = node.pageBounds, bounds = node.bounds;
      return { x: surface.x + bounds.x * surface.width / node.viewport.width,
        y: surface.y + bounds.y * surface.height / node.viewport.height,
        width: bounds.width * surface.width / node.viewport.width, height: bounds.height * surface.height / node.viewport.height };
    });
    const token = 'soloUIInspectorCaptureMasks';
    await evaluate(`(() => { const layer=document.createElement('div'); layer.id=${JSON.stringify(token)};
      for (const b of ${JSON.stringify(masks)}) { const mask=document.createElement('div');
        Object.assign(mask.style,{position:'absolute',left:b.x+'px',top:b.y+'px',width:b.width+'px',height:b.height+'px',
          background:'#000',zIndex:'2147483647',pointerEvents:'none'});layer.append(mask); } document.body.append(layer); })()`);
    try {
      const bounds = value.region ?? state.bounds;
      const clip = { x: page.x + bounds.x * page.width / state.viewport.width,
        y: page.y + bounds.y * page.height / state.viewport.height,
        width: bounds.width * page.width / state.viewport.width, height: bounds.height * page.height / state.viewport.height, scale: 1 };
      if (clip.width <= 0 || clip.height <= 0) return { ok: false, error: 'EmptyCapture', state };
      const image = await cdp.send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: true, clip });
      return { ok: true, path: 'browser-capture', state, captureBounds: bounds, png: image.data };
    } finally { await evaluate(`document.getElementById(${JSON.stringify(token)})?.remove()`); }
  }
  return { execute, cdp, request, evaluate, close: () => cdp.close() };
}

function selector(value) {
  return value.target !== undefined ? { target: value.target, session: value.session } : { name: value.name };
}

function browserKey(logical) {
  if (/^[A-Z]$/.test(logical)) return { key: logical.toLowerCase(), code: 'Key' + logical };
  if (/^Digit[0-9]$/.test(logical)) return { key: logical.slice(-1), code: logical };
  if (/^F[1-9][0-9]?$/.test(logical)) return { key: logical, code: logical };
  if (/^(Left|Up|Right|Down)$/.test(logical)) return { key: 'Arrow' + logical, code: 'Arrow' + logical };
  const modifier = /^(Left|Right)(Shift|Control|Alt|Meta)$/.exec(logical);
  if (modifier) return { key: modifier[2], code: modifier[2] + modifier[1], location: modifier[1] === 'Left' ? 1 : 2 };
  const keypad = /^Numpad([0-9]|Add|Subtract|Multiply|Divide|Decimal|Enter)$/.exec(logical);
  if (keypad) return { key: ({ Add: '+', Subtract: '-', Multiply: '*', Divide: '/', Decimal: '.', Enter: 'Enter' })[keypad[1]] ?? keypad[1],
    code: logical, location: 3 };
  const symbols = { Space: ' ', Minus: '-', Equal: '=', LeftBracket: '[', RightBracket: ']', Backslash: '\\',
    Semicolon: ';', Apostrophe: "'", Grave: '`', Comma: ',', Period: '.', Slash: '/' };
  if (symbols[logical] !== undefined) return { key: symbols[logical], code: ({ LeftBracket: 'BracketLeft', RightBracket: 'BracketRight',
    Apostrophe: 'Quote', Grave: 'Backquote' })[logical] ?? logical };
  const media = { VolumeMute: 'AudioVolumeMute', VolumeDown: 'AudioVolumeDown', VolumeUp: 'AudioVolumeUp',
    MediaNextTrack: 'MediaTrackNext', MediaPreviousTrack: 'MediaTrackPrevious' };
  if (media[logical]) return { key: media[logical], code: media[logical] };
  if (['Escape', 'Tab', 'CapsLock', 'ContextMenu', 'Enter', 'Backspace', 'Insert', 'Delete', 'Home', 'End',
    'PageUp', 'PageDown', 'PrintScreen', 'ScrollLock', 'Pause', 'NumLock', 'MediaPlayPause', 'MediaStop',
    'BrowserBack', 'BrowserForward'].includes(logical)) return { key: logical, code: logical };
  return null;
}

export function stdioInspector(executable, args = []) {
  const child = spawn(executable, args, { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
  const pending = [];
  const lines = createInterface({ input: child.stdout });
  lines.on('line', line => {
    const waiter = pending.shift();
    if (!waiter) return;
    clearTimeout(waiter.timer);
    try { waiter.resolve(JSON.parse(line)); } catch (error) { waiter.reject(error); }
  });
  child.stderr.on('data', data => process.stderr.write(data));
  child.on('error', fail);
  child.on('close', code => fail(new Error(`Inspector process exited with ${code}.`)));
  function fail(error) { for (const waiter of pending.splice(0)) { clearTimeout(waiter.timer); waiter.reject(error); } }
  return {
    execute(value) {
      return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { reject(new Error('Inspector process did not reply within 65 seconds.')); }, 65000);
        pending.push({ resolve, reject, timer });
        child.stdin.write(JSON.stringify(value) + '\n');
      });
    },
    close() { child.stdin.end(); }
  };
}

async function main(args) {
  const options = new Map();
  for (let i = 0; i < args.length; i += 2) options.set(args[i], args[i + 1]);
  if (!options.has('--cdp') && !options.has('--stdio'))
    throw new Error('Usage: node soloui-inspect.mjs --cdp URL | --stdio EXECUTABLE [--args JSON_ARRAY] [--request JSON] [--out PNG]');
  const client = options.has('--stdio') ? stdioInspector(options.get('--stdio'), JSON.parse(options.get('--args') ?? '[]')) :
    await connectInspector(options.get('--cdp'), options.get('--page'));
  let failed = false;
  async function run(text) {
    const result = await client.execute(JSON.parse(text));
    if (result.png && options.has('--out')) {
      await writeFile(options.get('--out'), Buffer.from(result.png, 'base64'));
      delete result.png; result.file = options.get('--out');
    }
    process.stdout.write(JSON.stringify(result) + '\n');
    failed ||= !result.ok;
  }
  try {
    if (options.has('--request')) await run(options.get('--request'));
    else if (options.has('--file')) await run(await readFile(options.get('--file'), 'utf8'));
    else for await (const line of createInterface({ input: process.stdin, terminal: false })) if (line.trim()) await run(line);
  } finally { client.close(); }
  if (failed) process.exitCode = 1;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main(process.argv.slice(2)).catch(error => {
    process.stderr.write(JSON.stringify({ ok: false, error: 'Transport', message: error.message }) + '\n');
    process.exitCode = 2;
  });
}
