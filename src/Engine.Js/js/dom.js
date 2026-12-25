// Engine.Js (J3): the minimum browser surface three.js and its examples touch: window, document, one canvas,
// requestAnimationFrame (driven by the C# frame loop), and DOM-shaped input events fed from GameWindow by C#.
import {readied} from './events.js';
export class Target {
  constructor() { this._l = new Map(); }
  addEventListener(type, fn, opts) {
    if (!fn) return;
    const capture = typeof opts === 'boolean' ? opts : !!(opts && opts.capture);
    const signal = typeof opts === 'object' && opts ? opts.signal : null; if (signal?.aborted) return;
    const list = this._l.get(type) || []; if (list.some(e => e.fn === fn && e.capture === capture)) return;
    list.push({fn, capture, once: typeof opts === 'object' && !!opts?.once}); this._l.set(type, list);
    signal?.addEventListener('abort', () => this.removeEventListener(type, fn, capture), {once: true});
  }
  removeEventListener(type, fn, opts) {
    const capture = typeof opts === 'boolean' ? opts : !!(opts && opts.capture);
    const list = this._l.get(type); if (!list) return;
    const i = list.findIndex(e => e.fn === fn && e.capture === capture); if (i >= 0) list.splice(i, 1)[0].gone = true;
  }
  // capturePhase: true / false for those phases, null at the target (every listener).
  _fire(ev, capturePhase) {
    const list = this._l.get(ev.type); if (!list) return;
    for (const e of [...list]) {
      if (capturePhase !== null && e.capture !== capturePhase) continue;
      if (e.gone) continue; if (e.once) { e.gone = true; const l = this._l.get(ev.type), k = l.indexOf(e); if (k >= 0) l.splice(k, 1); }
      ev.currentTarget = this;
      // With globalThis.__pageError (Engine.Js.Game) a listener's exception is reported and dispatch goes on (a browser's way).
      if (!globalThis.__pageError) { if (typeof e.fn === 'function') e.fn.call(this, ev); else e.fn.handleEvent(ev); }
      else try { if (typeof e.fn === 'function') e.fn.call(this, ev); else e.fn.handleEvent(ev); } catch (err) { globalThis.__pageError(err); }
      if (ev._immediate) return; // stopPropagation() lets the others of this object still hear it
    }
  }
  dispatchEvent(ev) { ev = readied(ev); ev.target = ev.target || this; ev.currentTarget = this; this._fire(ev, null); return !ev.defaultPrevented; }
}

export function browser({width, height}) {
  const win = globalThis;
  const document = new Target();
  const canvas = new Target();
  let cw = width, ch = height, cssW = width, cssH = height;
  Object.assign(canvas, {
    tagName: 'CANVAS', nodeName: 'CANVAS', style: {}, ownerDocument: document,
    getRootNode: () => document,
    getBoundingClientRect: () => ({left: 0, top: 0, x: 0, y: 0, width: cssW, height: cssH, right: cssW, bottom: cssH}),
    setPointerCapture() {}, releasePointerCapture() {}, hasPointerCapture: () => false, focus() {},
    resizeDrawingBuffer: null, // set by the gl
  });
  Object.defineProperties(canvas, {
    width: {get: () => cw, set: v => { cw = Math.max(1, v | 0); canvas.resizeDrawingBuffer && canvas.resizeDrawingBuffer(cw, ch); }},
    height: {get: () => ch, set: v => { ch = Math.max(1, v | 0); canvas.resizeDrawingBuffer && canvas.resizeDrawingBuffer(cw, ch); }},
    clientWidth: {get: () => cssW}, clientHeight: {get: () => cssH},
    offsetWidth: {get: () => cssW}, offsetHeight: {get: () => cssH},
  });
  Object.assign(document, {
    body: {appendChild() {}, style: {}}, documentElement: {style: {}},
    createElement(name) { if (name === 'canvas') return canvas; throw Error('document.createElement ' + name + ' is not in the Engine.Js browser surface'); },
    createElementNS(ns, name) { return this.createElement(name); },
    getElementById: () => null, hidden: false, visibilityState: 'visible',
  });
  const winTarget = new Target();
  win.window = win;
  win.self = win;
  win.document = document;
  win.addEventListener = winTarget.addEventListener.bind(winTarget);
  win.removeEventListener = winTarget.removeEventListener.bind(winTarget);
  win.devicePixelRatio = 1;
  Object.defineProperty(win, 'innerWidth', {get: () => cssW, configurable: true});
  Object.defineProperty(win, 'innerHeight', {get: () => cssH, configurable: true});
  if (!win.navigator) win.navigator = {userAgent: 'LLMGameEngine Engine.Js'}; // Node 21+ has a getter-only navigator
  let rafId = 0, rafs = new Map();
  win.requestAnimationFrame = fn => { rafs.set(++rafId, fn); return rafId; };
  win.cancelAnimationFrame = id => { rafs.delete(id); };

  function makeEvent(type, props) {
    return Object.assign({type, bubbles: true, cancelable: true, defaultPrevented: false, _stopped: false, _immediate: false, timeStamp: performance.now(),
      preventDefault() { this.defaultPrevented = true; }, stopPropagation() { this._stopped = true; }, stopImmediatePropagation() { this._stopped = this._immediate = true; },
      pointerId: 1, pointerType: 'mouse', isPrimary: true, button: 0, buttons: 0, clientX: 0, clientY: 0, offsetX: 0, offsetY: 0, pageX: 0, pageY: 0,
      movementX: 0, movementY: 0, deltaX: 0, deltaY: 0, deltaZ: 0, deltaMode: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
      key: '', code: '', repeat: false}, props);
  }
  // Capture phase window -> document -> target, then bubble target -> document -> window.
  function dispatch(type, targetName, props) {
    const target = targetName === 'canvas' ? canvas : targetName === 'document' ? document : winTarget;
    const path = target === canvas ? [winTarget, document, canvas] : target === document ? [winTarget, document] : [winTarget];
    const ev = makeEvent(type, props);
    if (props && 'clientX' in props) { ev.offsetX = ev.pageX = props.clientX; ev.offsetY = ev.pageY = props.clientY; }
    ev.target = target === winTarget ? win : target;
    for (const t of path.slice(0, -1)) { ev.currentTarget = t; t._fire(ev, true); if (ev._stopped) return ev.defaultPrevented; }
    ev.currentTarget = target; target._fire(ev, null);
    if (ev._stopped) return ev.defaultPrevented;
    for (const t of path.slice(0, -1).reverse()) { ev.currentTarget = t; t._fire(ev, false); if (ev._stopped) break; }
    return ev.defaultPrevented;
  }
  return {
    canvas, document,
    // From C#: one DOM event (props as JSON). Returns whether preventDefault was called.
    dispatch: (type, target, json) => dispatch(type, target, json ? JSON.parse(json) : {}),
    // From C#: the window client size changed (CSS pixels); fires 'resize' like a browser.
    resize(w, h, dpr) { cssW = w; cssH = h; if (dpr !== undefined) win.devicePixelRatio = dpr; dispatch('resize', 'window', {}); },
    // From C#: run the requestAnimationFrame callbacks queued for this frame.
    runAnimationFrame(t) { const list = [...rafs.values()]; rafs = new Map(); for (const fn of list) fn(t); },
  };
}
