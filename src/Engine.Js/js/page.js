// Engine.Js (J4): a page's DOM without rendering it. The page's HTML is parsed into a tree of elements (tags,
// attributes, text); <script> and <style> are kept as text and never run. Nothing is laid out or drawn except the
// canvases, which are WebGL2 (the engine) or the Canvas 2D subset. Events from C# (GameWindow values) go through
// the tree with capture and bubble phases and on<type> handlers, like a browser. What differs from a browser is
// listed in spec/js-backend-browser-surface-v1.md ("黙って違う所").
import {Target} from './dom.js';
import {Context2D} from './canvas2d.js';

const VOID = new Set(['area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'source', 'track', 'wbr']);
const RAW = new Set(['script', 'style', 'textarea', 'title']);
const NO_BUBBLE = new Set(['focus', 'blur', 'load', 'resize', 'pointerenter', 'pointerleave', 'mouseenter', 'mouseleave', 'gotpointercapture', 'lostpointercapture']);
const ENTITIES = {amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' '};
const decode = s => s.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (m, e) => e[0] === '#'
  ? String.fromCodePoint(e[1] === 'x' || e[1] === 'X' ? parseInt(e.slice(2), 16) : +e.slice(1)) : ENTITIES[e] ?? m);

class Text {
  constructor(data) { this.data = data; this.parentNode = null; this.nodeType = 3; this.nodeName = '#text'; }
  get textContent() { return this.data; } set textContent(v) { this.data = String(v); }
  remove() { if (this.parentNode) this.parentNode.removeChild(this); }
}

class ClassList {
  constructor(el) { this.el = el; }
  _get() { return (this.el.getAttribute('class') || '').split(/\s+/).filter(Boolean); }
  _set(list) { this.el.setAttribute('class', list.join(' ')); }
  add(...c) { const l = this._get(); for (const x of c) if (!l.includes(x)) l.push(x); this._set(l); }
  remove(...c) { this._set(this._get().filter(x => !c.includes(x))); }
  contains(c) { return this._get().includes(c); }
  toggle(c, force) { const has = this.contains(c), want = force === undefined ? !has : !!force; if (want !== has) want ? this.add(c) : this.remove(c); return want; }
  get length() { return this._get().length; }
  get value() { return this.el.getAttribute('class') || ''; }
  toString() { return this.value; }
}

// Simple selectors only: tag, #id, .class, [attr], [attr=value], :hover (never: nothing is laid out), comma lists.
function compile(selector) {
  return selector.split(',').map(s => s.trim()).map(s => {
    if (/[\s>+~]/.test(s)) throw Error('selector "' + s + '" (combinators) is not in the Engine.Js browser surface');
    const parts = s.match(/(^[a-z][\w-]*|\*|#[\w-]+|\.[\w-]+|\[[^\]]+\]|:[\w-]+)/gi) || [];
    if (parts.join('') !== s) throw Error('selector "' + s + '" is not in the Engine.Js browser surface');
    return el => parts.every(p => {
      if (p === '*') return true;
      if (p[0] === '#') return el.id === p.slice(1);
      if (p[0] === '.') return el.classList.contains(p.slice(1));
      if (p[0] === '[') { const [n, v] = p.slice(1, -1).split('='); return v === undefined ? el.hasAttribute(n) : el.getAttribute(n) === v.replace(/^["']|["']$/g, ''); }
      if (p === ':hover') { const h = el.ownerDocument._hover; if (h) return h(el); el.ownerDocument._notes.add(':hover is always false (no layout, no pointer position over elements)'); return false; }
      if (p[0] === ':') throw Error('selector ' + p + ' is not in the Engine.Js browser surface');
      return el.localName === p.toLowerCase();
    });
  });
}

export class Element extends Target {
  constructor(doc, tag) {
    super();
    this.ownerDocument = doc; this.localName = tag.toLowerCase(); this.tagName = this.nodeName = tag.toUpperCase();
    this.nodeType = 1; this._attrs = new Map(); this.childNodes = []; this.parentNode = null; this.style = {};
    this.classList = new ClassList(this);
  }
  get id() { return this.getAttribute('id') || ''; } set id(v) { this.setAttribute('id', v); }
  get className() { return this.getAttribute('class') || ''; } set className(v) { this.setAttribute('class', v); }
  getAttribute(n) { return this._attrs.has(n) ? this._attrs.get(n) : null; }
  setAttribute(n, v) { this._attrs.set(n, String(v)); }
  hasAttribute(n) { return this._attrs.has(n); }
  removeAttribute(n) { this._attrs.delete(n); }
  toggleAttribute(n, force) { const want = force === undefined ? !this.hasAttribute(n) : !!force; want ? this.setAttribute(n, '') : this.removeAttribute(n); return want; }
  get hidden() { return this.hasAttribute('hidden'); } set hidden(v) { v ? this.setAttribute('hidden', '') : this.removeAttribute('hidden'); }
  get title() { return this.getAttribute('title') || ''; }
  get children() { return this.childNodes.filter(n => n instanceof Element); }
  get firstChild() { return this.childNodes[0] || null; }
  get parentElement() { return this.parentNode instanceof Element ? this.parentNode : null; }
  get isConnected() { let n = this; while (n.parentNode) n = n.parentNode; return n === this.ownerDocument; }
  getRootNode() { let n = this; while (n.parentNode) n = n.parentNode; return n; }
  append(...nodes) { for (const n of nodes) this.appendChild(typeof n === 'string' ? new Text(n) : n); }
  appendChild(n) { if (n.parentNode) n.parentNode.removeChild(n); n.parentNode = this; this.childNodes.push(n); return n; }
  insertBefore(n, ref) { if (!ref) return this.appendChild(n); if (n.parentNode) n.parentNode.removeChild(n); n.parentNode = this; this.childNodes.splice(this.childNodes.indexOf(ref), 0, n); return n; }
  removeChild(n) { const i = this.childNodes.indexOf(n); if (i >= 0) this.childNodes.splice(i, 1); n.parentNode = null; return n; }
  remove() { if (this.parentNode) this.parentNode.removeChild(this); }
  get textContent() { return this.childNodes.map(n => n.textContent).join(''); }
  set textContent(v) { for (const n of this.childNodes) n.parentNode = null; this.childNodes = []; if (v !== '' && v != null) this.appendChild(new Text(String(v))); }
  get innerText() { return this.textContent; } set innerText(v) { this.textContent = v; }
  matches(selector) { return compile(selector).some(f => f(this)); }
  closest(selector) { const fs = compile(selector); for (let e = this; e instanceof Element; e = e.parentNode) if (fs.some(f => f(e))) return e; return null; }
  *_walk() { for (const c of this.childNodes) if (c instanceof Element) { yield c; yield* c._walk(); } }
  querySelectorAll(selector) { const fs = compile(selector); return [...this._walk()].filter(e => fs.some(f => f(e))); }
  querySelector(selector) { return this.querySelectorAll(selector)[0] || null; }
  getElementsByTagName(tag) { return [...this._walk()].filter(e => tag === '*' || e.localName === tag.toLowerCase()); }
  focus() { this.ownerDocument.activeElement = this; }
  blur() { const d = this.ownerDocument; if (d.activeElement === this) d.activeElement = d.body; }
  click() { this.dispatchEvent(d => d.makeEvent('click', {})); }
  // No layout: an element has no box. Canvases report their CSS size at the window origin.
  getBoundingClientRect() { return {left: 0, top: 0, x: 0, y: 0, width: 0, height: 0, right: 0, bottom: 0}; }
  dispatchEvent(ev) { const d = this.ownerDocument; if (typeof ev === 'function') ev = ev(d); return d._dispatch(ev, this); }
}

class Input extends Element {
  constructor(doc, tag) { super(doc, tag); this._value = null; }
  get type() { return (this.getAttribute('type') || 'text').toLowerCase(); }
  get min() { return this.getAttribute('min') ?? ''; } get max() { return this.getAttribute('max') ?? ''; } get step() { return this.getAttribute('step') ?? ''; }
  get value() {
    const raw = this._value ?? this.getAttribute('value');
    return this.type === 'range' ? this._range(raw) : raw ?? '';
  }
  set value(v) { this._value = String(v); }
  get valueAsNumber() { return +this.value; }
  // HTML range sanitization: a number clamped to [min, max] and to a multiple of step from min (default 0, 100, 1).
  _range(raw) {
    const min = Number.isFinite(parseFloat(this.min)) ? parseFloat(this.min) : 0;
    let max = Number.isFinite(parseFloat(this.max)) ? parseFloat(this.max) : 100; if (max < min) max = min;
    const st = this.step === 'any' ? 0 : parseFloat(this.step) > 0 ? parseFloat(this.step) : 1;
    let v = parseFloat(raw); if (!Number.isFinite(v)) v = max < min ? min : min + (max - min) / 2;
    if (st) v = min + Math.round((v - min) / st) * st;
    if (v > max) v = st ? min + Math.floor((max - min) / st) * st : max; if (v < min) v = min;
    const digits = st ? Math.max(0, (String(st).split('.')[1] || '').length, (String(min).split('.')[1] || '').length) : 17;
    return String(+v.toFixed(Math.min(digits, 17)));
  }
}
class OptionElement extends Element {
  get value() { return this.getAttribute('value') ?? this.textContent; } set value(v) { this.setAttribute('value', v); }
  get text() { return this.textContent; } set text(v) { this.textContent = v; }
  get selected() { const s = this.closest('select'); return !!s && s.selectedIndex >= 0 && s.options[s.selectedIndex] === this; }
}
class Select extends Element {
  constructor(doc, tag) { super(doc, tag); this._selected = null; }
  get options() { return this.getElementsByTagName('option'); }
  get selectedIndex() {
    const o = this.options;
    if (this._selected === null) return o.length ? 0 : -1; // a single-select shows its first option by default
    return o.indexOf(this._selected);
  }
  set selectedIndex(i) { this._selected = this.options[i] || null; if (!this._selected) this._selected = undefined; }
  get value() { const i = this.selectedIndex; return i >= 0 ? this.options[i].value : ''; }
  set value(v) { this._selected = this.options.find(o => o.value === String(v)) || undefined; }
  add(option, before) { if (before == null) this.appendChild(option); else this.insertBefore(option, typeof before === 'number' ? this.options[before] : before); }
  get length() { return this.options.length; }
}
export class Canvas extends Element {
  constructor(doc, tag) { super(doc, tag); this._ctx = null; this._kind = null; this.resizeDrawingBuffer = null; }
  get width() { const v = parseInt(this.getAttribute('width')); return v >= 0 ? v : 300; }
  set width(v) { this.setAttribute('width', Math.max(0, v | 0)); this._resized(); }
  get height() { const v = parseInt(this.getAttribute('height')); return v >= 0 ? v : 150; }
  set height(v) { this.setAttribute('height', Math.max(0, v | 0)); this._resized(); }
  _resized() {
    if (this._kind === '2d') this._ctx._resize();
    else if (this.resizeDrawingBuffer) this.resizeDrawingBuffer(this.width, this.height);
  }
  // CSS size: style width/height in px when set, else the bitmap size.
  get clientWidth() { return parseFloat(this.style.width) || this.width; } get clientHeight() { return parseFloat(this.style.height) || this.height; }
  get offsetWidth() { return this.clientWidth; } get offsetHeight() { return this.clientHeight; }
  getBoundingClientRect() { const w = this.clientWidth, h = this.clientHeight; return {left: 0, top: 0, x: 0, y: 0, width: w, height: h, right: w, bottom: h}; }
  getContext(kind, attrs) {
    if (this._kind && this._kind !== kind) return null;
    if (this._ctx) return this._ctx;
    if (kind === '2d') { this._kind = kind; this._ctx = new Context2D(this); return this._ctx; }
    if (kind === 'webgl2') { this._kind = kind; this._ctx = this.ownerDocument._makeGl(this, attrs); return this._ctx; }
    throw Error('canvas.getContext("' + kind + '") is not in the Engine.Js browser surface (webgl2, 2d)');
  }
  // Un-premultiplied RGBA, top row first: what texImage2D receives from a 2D canvas.
  __pixels() { if (this._kind !== '2d') throw Error('texImage2D from a canvas without a 2D context is not in the Engine.Js browser surface'); return this._ctx.pixels(); }
  setPointerCapture(id) { this.ownerDocument._capture.set(id, this); }
  releasePointerCapture(id) { if (this.ownerDocument._capture.get(id) === this) this.ownerDocument._capture.delete(id); }
  hasPointerCapture(id) { return this.ownerDocument._capture.get(id) === this; }
}
// <img>: src is read and decoded off the current call (the engine's WIC decoder, js/../JsWebGl2Host decodeImage), then
// 'load' (or 'error') fires as in a browser. As a texImage2D source it gives RGBA8, not premultiplied, top row first, like
// a canvas; UNPACK_FLIP_Y / UNPACK_PREMULTIPLY_ALPHA then apply as to array data. file: and data: URLs only (J16c).
class ImageElement extends Element {
  constructor(doc, tag) { super(doc, tag); this._src = ''; this._data = null; this._w = 0; this._h = 0; this._done = true; this._gen = 0; this.crossOrigin = null; this.decoding = 'auto'; }
  get src() { return this._src; }
  set src(v) {
    const gen = ++this._gen, doc = this.ownerDocument;
    let url; try { url = new URL(String(v), doc._baseUrl); } catch { url = null; }
    this._src = url ? url.href : String(v); this._done = false; this._data = null; this._w = this._h = 0;
    setTimeout(() => {
      if (gen !== this._gen) return;
      let error = null;
      try {
        let bytes;
        if (!url) throw Error('not a URL');
        if (url.protocol === 'file:') bytes = process.getBuiltinModule('node:fs').readFileSync(url);
        else if (url.protocol === 'data:') { const m = /^data:[^,]*?(;base64)?,(.*)$/s.exec(url.href); bytes = m[1] ? Buffer.from(m[2], 'base64') : Buffer.from(decodeURIComponent(m[2]), 'latin1'); }
        else throw Error(url.protocol + ' URLs are not in the Engine.Js browser surface (file: and data: only)');
        const r = globalThis.__host.decodeImage(new Uint8Array(bytes.buffer, bytes.byteOffset, bytes.byteLength));
        if (r.error) throw Error(r.error);
        this._data = new Uint8Array(r.data); this._w = r.width; this._h = r.height;
      } catch (e) { error = e; }
      if (gen !== this._gen) return;
      this._done = true;
      if (error) console.error('JS_IMAGE_LOAD_FAILED: ' + this._src + ': ' + (error.message || error));
      this.dispatchEvent(d => d.makeEvent(error ? 'error' : 'load', {}));
    }, 0);
  }
  get complete() { return this._done; }
  get naturalWidth() { return this._w; } get naturalHeight() { return this._h; }
  get width() { return this.hasAttribute('width') ? +this.getAttribute('width') : this._w; } set width(v) { this.setAttribute('width', v); }
  get height() { return this.hasAttribute('height') ? +this.getAttribute('height') : this._h; } set height(v) { this.setAttribute('height', v); }
  decode() { return this._done ? (this._data ? Promise.resolve() : Promise.reject(Error('EncodingError'))) : new Promise((ok, no) => {
    const f = ev => { this.removeEventListener('load', f); this.removeEventListener('error', f); ev.type === 'load' ? ok() : no(Error('EncodingError')); };
    this.addEventListener('load', f); this.addEventListener('error', f); }); }
  __pixels() { if (!this._data) throw Error('texImage2D from an <img> that has not loaded (' + this._src + ')'); return this._data; }
}
const CLASSES = {input: Input, option: OptionElement, select: Select, canvas: Canvas, img: ImageElement};

class Document extends Target {
  constructor(makeGl) {
    super();
    this._makeGl = makeGl; this._capture = new Map(); this._notes = new Set();
    this.nodeType = 9; this.nodeName = '#document'; this.childNodes = []; this.parentNode = null;
    this.documentElement = this.createElement('html'); this.documentElement.parentNode = this; this.childNodes.push(this.documentElement);
    this.head = this.documentElement.appendChild(this.createElement('head'));
    this.body = this.documentElement.appendChild(this.createElement('body'));
    this.activeElement = this.body; this.hidden = false; this.visibilityState = 'visible'; this.readyState = 'loading'; this.title = '';
  }
  createElement(tag) { const C = CLASSES[tag.toLowerCase()] || Element; return new C(this, tag); }
  createElementNS(ns, tag) { return this.createElement(tag); }
  createTextNode(t) { return new Text(String(t)); }
  getElementById(id) { for (const e of this.documentElement._walk()) if (e.id === id) return e; return null; }
  querySelectorAll(s) { const fs = compile(s); return [this.documentElement, ...this.documentElement._walk()].filter(e => fs.some(f => f(e))); }
  querySelector(s) { return this.querySelectorAll(s)[0] || null; }
  getElementsByTagName(t) { return [this.documentElement, ...this.documentElement.getElementsByTagName(t)].filter(e => t === '*' || e.localName === t); }
  get defaultView() { return globalThis; }
  makeEvent(type, props) {
    return Object.assign({type, bubbles: !NO_BUBBLE.has(type), cancelable: true, defaultPrevented: false, _stopped: false, _immediate: false, timeStamp: performance.now(), isTrusted: true,
      preventDefault() { if (this.cancelable) this.defaultPrevented = true; }, stopPropagation() { this._stopped = true; }, stopImmediatePropagation() { this._stopped = this._immediate = true; },
      composedPath() { return this._path || []; },
      pointerId: 1, pointerType: 'mouse', isPrimary: true, button: 0, buttons: 0, clientX: 0, clientY: 0, offsetX: 0, offsetY: 0, pageX: 0, pageY: 0, screenX: 0, screenY: 0,
      movementX: 0, movementY: 0, deltaX: 0, deltaY: 0, deltaZ: 0, deltaMode: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
      key: '', code: '', repeat: false, location: 0}, props);
  }
  // window -> document -> ancestors -> target (capture), the target, then back up (bubble). on<type> handlers run
  // with the listeners of their object (at the target and while bubbling).
  _dispatch(ev, target) {
    const win = globalThis.__pageWindow, path = [];
    for (let n = target; n; n = n.parentNode) path.push(n);
    if (path[path.length - 1] === this) path.push(win);
    ev.target = target === win ? globalThis : target; ev._path = path.map(n => n === win ? globalThis : n);
    const fire = (node, phase) => {
      ev.currentTarget = node === win ? globalThis : node;
      ev.eventPhase = phase;
      node._fire(ev, phase === 1 ? true : phase === 3 ? false : null);
      if (ev._immediate || phase === 1) return;
      const h = (node === win ? globalThis : node)['on' + ev.type];
      if (typeof h === 'function' && h.call(ev.currentTarget, ev) === false) ev.preventDefault();
    };
    for (let k = path.length - 1; k > 0 && !ev._stopped; k--) fire(path[k], 1);
    if (!ev._stopped) fire(path[0], 2);
    if (ev.bubbles) for (let k = 1; k < path.length && !ev._stopped; k++) fire(path[k], 3);
    return !ev.defaultPrevented;
  }
}

// Minimal HTML parser: start/end tags with attributes, text, comments, doctype, void and raw-text elements.
// html/head/body tags merge into the document's own. No implied end tags beyond the end-tag search.
function parse(html, doc) {
  const stack = [doc.documentElement];
  const top = () => stack[stack.length - 1];
  let i = 0;
  while (i < html.length) {
    if (html.startsWith('<!--', i)) { const e = html.indexOf('-->', i + 4); i = e < 0 ? html.length : e + 3; continue; }
    if (html.startsWith('<!', i)) { const e = html.indexOf('>', i); i = e < 0 ? html.length : e + 1; continue; }
    if (html[i] === '<' && html[i + 1] === '/') {
      const e = html.indexOf('>', i), name = html.slice(i + 2, e).trim().toLowerCase(); i = e + 1;
      const k = stack.map(n => n.localName).lastIndexOf(name);
      if (k > 0) stack.length = k;
      continue;
    }
    if (html[i] === '<' && /[a-z]/i.test(html[i + 1] || '')) {
      const m = /^<([a-z][\w-]*)/i.exec(html.slice(i)); const name = m[1].toLowerCase(); i += m[0].length;
      const attrs = [];
      const re = /\s*([^\s=\/>]+)(?:\s*=\s*("[^"]*"|'[^']*'|[^\s>]+))?|\s*(\/?>)/y;
      for (;;) {
        re.lastIndex = i; const a = re.exec(html); if (!a) throw Error('HTML: cannot read the tag <' + name + '> at ' + i);
        i = re.lastIndex;
        if (a[3]) break;
        attrs.push([a[1].toLowerCase(), a[2] === undefined ? '' : decode(a[2].replace(/^["']|["']$/g, ''))]);
      }
      let el = name === 'html' ? doc.documentElement : name === 'head' ? doc.head : name === 'body' ? doc.body : null;
      if (!el) { el = doc.createElement(name); (name === 'meta' || name === 'title' || name === 'style' || name === 'link') && top() === doc.documentElement ? doc.head.appendChild(el) : top().appendChild(el); }
      for (const [n, v] of attrs) el.setAttribute(n, v);
      if (RAW.has(name)) {
        const e = html.toLowerCase().indexOf('</' + name, i), text = html.slice(i, e < 0 ? html.length : e);
        if (text) el.appendChild(new Text(name === 'title' || name === 'textarea' ? decode(text) : text));
        if (name === 'title') doc.title = el.textContent;
        i = e < 0 ? html.length : html.indexOf('>', e) + 1;
        continue;
      }
      if (!VOID.has(name)) { if (name === 'html') stack.length = 1; else stack.push(el); }
      continue;
    }
    const e = html.indexOf('<', i + 1), text = html.slice(i, e < 0 ? html.length : e); i = e < 0 ? html.length : e;
    if (top() === doc.documentElement || top() === doc.head) { if (!text.trim()) continue; }
    top().appendChild(new Text(decode(text)));
  }
}

// The page: document from HTML, the window globals a page script reads, and the inputs C# sends.
export function page({html, url, width, height, devicePixelRatio = 1, makeGl}) {
  const win = globalThis;
  const winTarget = new Target();
  globalThis.__pageWindow = winTarget;
  const document = new Document(makeGl);
  parse(html, document);
  document.readyState = 'complete';
  let cssW = width, cssH = height, rafId = 0, rafs = new Map();
  const u = new URL(url);
  document._baseUrl = u.href;
  Object.assign(win, {window: win, self: win, document, devicePixelRatio, top: win, parent: win,
    location: {href: u.href, protocol: u.protocol, host: u.host, hostname: u.hostname, port: u.port, pathname: u.pathname, search: u.search, hash: u.hash, origin: u.origin, toString: () => u.href},
    HTMLElement: Element, Element, HTMLCanvasElement: Canvas, HTMLInputElement: Input, HTMLSelectElement: Select, HTMLOptionElement: OptionElement,
    HTMLImageElement: ImageElement,
    Image: function Image(width, height) { const i = document.createElement('img'); if (width !== undefined) i.width = width; if (height !== undefined) i.height = height; return i; },
    Option: function Option(text = '', value, defaultSelected = false, selected = false) {
      const o = document.createElement('option'); if (text !== '') o.textContent = String(text); if (value !== undefined) o.setAttribute('value', value);
      if (defaultSelected) o.setAttribute('selected', ''); return o;
    },
    requestAnimationFrame: fn => { rafs.set(++rafId, fn); return rafId; },
    cancelAnimationFrame: id => { rafs.delete(id); },
    getComputedStyle: () => { throw Error('getComputedStyle is not in the Engine.Js browser surface (no CSS)'); },
  });
  win.addEventListener = winTarget.addEventListener.bind(winTarget);
  win.removeEventListener = winTarget.removeEventListener.bind(winTarget);
  win.dispatchEvent = ev => document._dispatch(ev, winTarget);
  Object.defineProperty(win, 'innerWidth', {get: () => cssW, configurable: true});
  Object.defineProperty(win, 'innerHeight', {get: () => cssH, configurable: true});
  if (!win.navigator) win.navigator = {userAgent: 'LLMGameEngine Engine.Js'};

  const mods = new Set(), last = new Map();
  const modProps = () => ({shiftKey: mods.has('ShiftLeft') || mods.has('ShiftRight'), ctrlKey: mods.has('ControlLeft') || mods.has('ControlRight'),
    altKey: mods.has('AltLeft') || mods.has('AltRight'), metaKey: mods.has('MetaLeft') || mods.has('MetaRight')});
  // The element under the pointer: no layout, so the last canvas in the body (the page's full-window canvas).
  const pointed = () => { const c = document.body.getElementsByTagName('canvas'); return c[c.length - 1] || document.body; };
  // An optional visible UI (Engine.Js.Game ui.js): it hit-tests its boxes, may take the pointer (an open select list)
  // and runs the default actions of its controls after the event went through the DOM.
  let ui = null;
  function dispatch(type, targetName, props) {
    props = {...props};
    if (ui && targetName === 'canvas' && ui.intercept(type, props)) return false;
    let target;
    if (targetName === 'document') {
      target = document.activeElement || document.body;
      if (type === 'keydown') mods.add(props.code); else if (type === 'keyup') mods.delete(props.code);
    } else if (targetName === 'window') target = winTarget;
    else {
      const id = props.pointerId ?? 1;
      target = document._capture.get(id) || (ui && 'clientX' in props && ui.hit(props.clientX, props.clientY)) || pointed();
      if ('clientX' in props) {
        const p = last.get(id);
        if (type === 'pointermove' && p) { props.movementX = props.clientX - p[0]; props.movementY = props.clientY - p[1]; }
        last.set(id, [props.clientX, props.clientY]);
        props.offsetX = props.pageX = props.screenX = props.clientX; props.offsetY = props.pageY = props.screenY = props.clientY;
      }
    }
    const ev = document.makeEvent(type, {...modProps(), ...props});
    const result = document._dispatch(ev, target);
    if (ui && targetName === 'canvas') ui.after(type, target, ev, props);
    // After pointerup the capture is released (implicit release), as browsers do.
    if (type === 'pointerup' || type === 'pointercancel') document._capture.delete(props.pointerId ?? 1);
    return !result;
  }
  return {
    document,
    canvases: () => document.getElementsByTagName('canvas'),
    notes: () => [...document._notes],
    setUi(u) { ui = u; document._hover = u ? el => u.hovered(el) : null; },
    dispatch: (type, target, json) => dispatch(type, target, json ? JSON.parse(json) : {}),
    resize(w, h, dpr) { cssW = w; cssH = h; if (dpr !== undefined) win.devicePixelRatio = dpr; document._dispatch(document.makeEvent('resize', {}), winTarget); },
    // With globalThis.__pageError (Engine.Js.Game), an exception in one callback is reported and the others still run.
    runAnimationFrame(t) {
      const list = [...rafs.values()]; rafs = new Map();
      for (const fn of list) { if (!globalThis.__pageError) fn(t); else try { fn(t); } catch (e) { globalThis.__pageError(e); } }
    },
  };
}
