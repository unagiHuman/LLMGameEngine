// Engine.Js on JavaScriptCore (iOS stage 6): what the engine's page scripts and three.js take from Node and the browser,
// for a context that has the language only. A classic script, run before the page's bundle (bundle.mjs). C# gives
// globalThis.__native: read(path) -> ArrayBuffer | null, exists, write(path, bytes), now() ms, evaluate(code, url),
// utf8(bytes) -> string, encode(string) -> ArrayBuffer, base64(string) -> ArrayBuffer | null, deflate(bytes), crc32(bytes), random(bytes), network (JscNetwork.cs).
// Not here, named when used: Worker (JS_WORKER_UNSUPPORTED). WebAssembly is removed on every platform: iPhone apps have none.
(function () {
'use strict';
const g = globalThis, native = () => g.__native;
const define = (o) => { for (const k of Object.keys(o)) Object.defineProperty(g, k, {value: o[k], writable: true, configurable: true, enumerable: false}); };
delete g.WebAssembly;

// ---- bytes and text ----
const bytesOf = v => v instanceof ArrayBuffer ? new Uint8Array(v) : new Uint8Array(v.buffer, v.byteOffset, v.byteLength);
const encodeText = s => new Uint8Array(native().encode(String(s)));
const labels = {'utf-8': 'utf-8', utf8: 'utf-8', 'unicode-1-1-utf-8': 'utf-8', 'utf-16le': 'utf-16le', 'utf-16': 'utf-16le', latin1: 'windows-1252', 'iso-8859-1': 'windows-1252', ascii: 'windows-1252', 'us-ascii': 'windows-1252', 'windows-1252': 'windows-1252'};
class TextDecoder {
  constructor(label = 'utf-8', {fatal = false, ignoreBOM = false} = {}) {
    this.encoding = labels[String(label).trim().toLowerCase()];
    if (!this.encoding) throw RangeError(`TextDecoder: the encoding '${label}' is not supported`);
    if (this.encoding === 'windows-1252' || fatal) this._slow = true;
    this.fatal = fatal; this.ignoreBOM = ignoreBOM;
  }
  decode(input, options) {
    // Pieces of one text ({stream: true}): a character cut in two waits for its rest.
    const more = !!options?.stream, going = this._rest !== undefined; let b = input === undefined ? new Uint8Array(0) : bytesOf(input), s = '';
    if (this._rest?.length) { const j = new Uint8Array(this._rest.length + b.length); j.set(this._rest); j.set(b, this._rest.length); b = j; }
    if (more) { const n = this.encoding === 'utf-8' ? cutText(b) : this.encoding === 'utf-16le' ? b.length & ~1 : b.length; this._rest = b.slice(n); b = b.subarray(0, n); } else this._rest = undefined;
    const first = !going || this._start; this._start = more && first && !b.length;
    if (this.encoding === 'utf-8') {
      s = b.length ? native().utf8(b) : '';
      if (this.fatal && s.includes('\ufffd') && !same(encodeText(s), b)) throw TypeError('The encoded data was not valid.');
    } else if (this.encoding === 'utf-16le') { for (let i = 0; i + 1 < b.length; i += 2) s += String.fromCharCode(b[i] | b[i + 1] << 8); }
    else for (let i = 0; i < b.length; i++) s += b[i] >= 0x80 && b[i] < 0xa0 ? CP1252[b[i] - 0x80] : String.fromCharCode(b[i]);
    return first && !this.ignoreBOM && s.charCodeAt(0) === 0xfeff ? s.slice(1) : s;
  }
}
const CP1252 = '\u20ac\x81\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\x8d\u017d\x8f\x90\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\x9d\u017e\u0178';
// How much of b is whole UTF-8 characters.
const cutText = b => { for (let i = b.length - 1; i >= 0 && i > b.length - 4; i--) { const c = b[i]; if (c < 0x80) break; if (c >= 0xc0) return i + (c >= 0xf0 ? 4 : c >= 0xe0 ? 3 : 2) > b.length ? i : b.length; } return b.length; };
const same = (a, b) => a.length === b.length && a.every((v, i) => v === b[i]);
class TextEncoder { get encoding() { return 'utf-8'; } encode(s = '') { return encodeText(s); } }
const B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
const atob = s => {
  const b = native().base64(String(s).replace(/[\t\n\f\r ]/g, ''));
  if (!b) throw new DOMException('The string to be decoded is not correctly encoded.', 'InvalidCharacterError');
  const u = new Uint8Array(b); let r = ''; for (let i = 0; i < u.length; i++) r += String.fromCharCode(u[i]); return r;
};
const btoa = s => {
  s = String(s); let r = '';
  for (let i = 0; i < s.length; i += 3) {
    const a = s.charCodeAt(i), b = s.charCodeAt(i + 1), c = s.charCodeAt(i + 2);
    if (a > 255 || b > 255 || c > 255) throw new DOMException('The string contains characters outside of the Latin1 range.', 'InvalidCharacterError');
    r += B64[a >> 2] + B64[(a & 3) << 4 | b >> 4] + (i + 1 < s.length ? B64[(b & 15) << 2 | c >> 6] : '=') + (i + 2 < s.length ? B64[c & 63] : '=');
  }
  return r;
};
// The part of Node's Buffer the engine's scripts use.
class Buffer extends Uint8Array {
  static from(v, a, b) {
    if (typeof v === 'string') {
      if (a === 'base64') return Buffer.from(native().base64(v.replace(/\s/g, '').replace(/-/g, '+').replace(/_/g, '/')) ?? new ArrayBuffer(0));
      if (a === 'latin1') { const r = new Buffer(v.length); for (let i = 0; i < v.length; i++) r[i] = v.charCodeAt(i); return r; }
      return Buffer.from(encodeText(v).buffer);
    }
    if (v instanceof ArrayBuffer) return new Buffer(v, a, b);
    const r = new Buffer(v.length); r.set(v); return r;
  }
  static alloc(n) { return new Buffer(n); }
  static concat(list) { const r = new Buffer(list.reduce((n, x) => n + x.length, 0)); let at = 0; for (const x of list) { r.set(x, at); at += x.length; } return r; }
  static isBuffer(v) { return v instanceof Buffer; }
  writeUInt32BE(v, at) { new DataView(this.buffer, this.byteOffset, this.byteLength).setUint32(at, v); return at + 4; }
  copy(to, at = 0) { to.set(this, at); return this.length; }
  toString(encoding = 'utf8') { return new TextDecoder(encoding === 'latin1' ? 'latin1' : 'utf-8', {ignoreBOM: true}).decode(this); }
}

// ---- errors, events ----
const CODES = {IndexSizeError: 1, NotFoundError: 8, NotSupportedError: 9, InvalidStateError: 11, SyntaxError: 12, InvalidAccessError: 15, SecurityError: 18, NetworkError: 19, AbortError: 20, TimeoutError: 23, DataCloneError: 25};
class DOMException extends Error {
  constructor(message = '', name = 'Error') {
    super(message);
    Object.defineProperty(this, 'name', {value: typeof name === 'object' ? name.name ?? 'Error' : String(name), configurable: true});
  }
  get code() { return CODES[this.name] ?? 0; }
}
class Event {
  constructor(type, {bubbles = false, cancelable = false, composed = false} = {}) {
    if (!arguments.length) throw TypeError('Event: the type is missing');
    this.type = String(type); this.bubbles = !!bubbles; this.cancelable = !!cancelable; this.composed = !!composed;
    this.defaultPrevented = false; this.target = this.currentTarget = null; this.eventPhase = 0; this.timeStamp = performance.now(); this.isTrusted = false;
    this._stopped = this._immediate = false;
  }
  preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
  stopPropagation() { this._stopped = true; }
  stopImmediatePropagation() { this._stopped = this._immediate = true; }
  composedPath() { return this._path ?? (this.currentTarget ? [this.currentTarget] : []); }
}
class CustomEvent extends Event { constructor(type, init = {}) { super(type, init); this.detail = init.detail ?? null; } }
class MessageEvent extends Event { constructor(type, init = {}) { super(type, init); this.data = init.data ?? null; this.origin = init.origin ?? ''; this.lastEventId = init.lastEventId ?? ''; this.source = init.source ?? null; this.ports = init.ports ?? []; } }
class CloseEvent extends Event { constructor(type, init = {}) { super(type, init); this.wasClean = !!init.wasClean; this.code = init.code ?? 0; this.reason = init.reason ?? ''; } }
class ErrorEvent extends Event { constructor(type, init = {}) { super(type, init); this.message = init.message ?? ''; this.filename = init.filename ?? ''; this.lineno = init.lineno ?? 0; this.colno = init.colno ?? 0; this.error = init.error ?? null; } }
const report = e => { if (g.__pageError) g.__pageError(e); else console.error(g.__engineDescribe(e)); };
const lists = new WeakMap();
class EventTarget {
  addEventListener(type, fn, options) {
    if (!fn) return;
    const o = typeof options === 'object' && options ? options : {capture: !!options}, signal = o.signal;
    if (signal?.aborted) return;
    let m = lists.get(this); if (!m) lists.set(this, m = new Map());
    const l = m.get(type) ?? []; m.set(type, l);
    if (l.some(e => e.fn === fn && e.capture === !!o.capture)) return;
    l.push({fn, capture: !!o.capture, once: !!o.once});
    signal?.addEventListener('abort', () => this.removeEventListener(type, fn, o), {once: true});
  }
  removeEventListener(type, fn, options) {
    const l = lists.get(this)?.get(type), capture = typeof options === 'object' && options ? !!options.capture : !!options;
    const i = l ? l.findIndex(e => e.fn === fn && e.capture === capture) : -1;
    if (i >= 0) l.splice(i, 1);
  }
  dispatchEvent(ev) {
    ev.target ??= this; ev.currentTarget = this; ev.eventPhase = 2;
    for (const e of [...lists.get(this)?.get(ev.type) ?? []]) {
      if (e.once) this.removeEventListener(ev.type, e.fn, e.capture);
      try { typeof e.fn === 'function' ? e.fn.call(this, ev) : e.fn.handleEvent(ev); } catch (err) { report(err); }
      if (ev._immediate) break;
    }
    ev.eventPhase = 0; ev.currentTarget = null;
    return !ev.defaultPrevented;
  }
}
class AbortSignal extends EventTarget {
  constructor() { super(); this.aborted = false; this.reason = undefined; this.onabort = null; }
  throwIfAborted() { if (this.aborted) throw this.reason; }
  static abort(reason) { const c = new AbortController(); c.abort(reason); return c.signal; }
  // Listens to the others only while somebody listens to it: a signal that lives as long as the page does not gather listeners.
  static any(list) {
    const s = new AbortSignal(), all = [...list]; let gone = null, on = false, call = null, told = false; const {addEventListener, removeEventListener} = EventTarget.prototype;
    const look = () => gone ??= all.find(x => x.aborted) ?? null, fire = () => { if (told) return; told = true; look(); const ev = new Event('abort'); s.dispatchEvent(ev); call?.call(s, ev); listen(); };
    const listen = () => { const want = !told && !!(call || lists.get(s)?.get('abort')?.length); if (want !== on) { on = want; for (const x of all) on ? x.addEventListener('abort', fire) : x.removeEventListener('abort', fire); } };
    Object.defineProperties(s, {aborted: {get: () => !!look()}, reason: {get: () => look()?.reason}, onabort: {get: () => call, set(f) { call = f; if (!look()) listen(); }}});
    s.addEventListener = function (...a) { addEventListener.apply(s, a); if (!look()) listen(); }; s.removeEventListener = function (...a) { removeEventListener.apply(s, a); listen(); }; return s;
  }
  static timeout(ms) { const c = new AbortController(); setTimeout(() => c.abort(new DOMException('The operation timed out.', 'TimeoutError')), ms); return c.signal; }
}
class AbortController {
  constructor() { this.signal = new AbortSignal(); }
  abort(reason = new DOMException('This operation was aborted', 'AbortError')) {
    const s = this.signal; if (s.aborted) return;
    s.aborted = true; s.reason = reason;
    const ev = new Event('abort'); s.dispatchEvent(ev); s.onabort?.call(s, ev);
  }
}

// ---- time ----
const t0 = {v: null}, performance = {
  now() { const n = native().now(); return n - (t0.v ??= n); },
  get timeOrigin() { return Date.now() - performance.now(); },
  mark() { }, measure() { }, clearMarks() { }, clearMeasures() { }, getEntriesByName: () => [], getEntriesByType: () => [], getEntries: () => [],
};
let timerId = 0; const timers = new Map();
const add = (fn, ms, args, every) => {
  if (typeof fn !== 'function') throw TypeError('setTimeout: the callback is not a function');
  ms = Math.max(every ? 1 : 0, Number(ms) || 0); timers.set(++timerId, {at: performance.now() + ms, fn, args, every: every ? ms : 0, id: timerId}); return timerId;
};
const setTimeout = (fn, ms, ...a) => add(fn, ms, a, false), setInterval = (fn, ms, ...a) => add(fn, ms, a, true), clear = id => { timers.delete(Number(id)); };
const queueMicrotask = fn => { if (typeof fn !== 'function') throw TypeError('queueMicrotask: not a function'); Promise.resolve().then(() => { try { fn(); } catch (e) { report(e); } }); };
// C#: the due timers, in the order of their times. Returns whether any ran. Promise jobs run after each callback (JavaScriptCore
// runs them when the outermost call from C# returns; here they are let through between callbacks by C# calling once per timer).
g.__engineTimer = () => {
  const now = performance.now(); let next = null;
  for (const t of timers.values()) if (t.at <= now && (!next || t.at < next.at)) next = t;
  if (!next) return false;
  if (next.every) next.at = now + next.every; else timers.delete(next.id);
  try { next.fn(...next.args); } catch (e) { report(e); }
  return true;
};

// ---- URL ----
const hex = c => '%' + (c < 16 ? '0' : '') + c.toString(16).toUpperCase();
const quote = (s, set) => { let r = ''; for (const ch of s) { const c = ch.codePointAt(0); if (c > 0x7e) for (const b of encodeText(ch)) r += hex(b); else r += c < 0x20 || set.includes(ch) ? hex(c) : ch; } return r; };
const unquote = s => { if (!s.includes('%')) return s; const b = []; for (let i = 0; i < s.length; i++) { const m = s[i] === '%' && /^[0-9a-f]{2}/i.exec(s.slice(i + 1, i + 3)); if (m) { b.push(parseInt(m[0], 16)); i += 2; } else if (s.charCodeAt(i) < 0x80) b.push(s.charCodeAt(i)); else { const ch = String.fromCodePoint(s.codePointAt(i)); b.push(...encodeText(ch)); i += ch.length - 1; } } return native().utf8(new Uint8Array(b)); };
const PORTS = {'http:': '80', 'https:': '443', 'ws:': '80', 'wss:': '443', 'ftp:': '21', 'file:': ''};
const PATH = ' "#<>?`{}^', QUERY = ' "#<>\'', PLAINQUERY = ' "#<>', HASH = ' "<>`';
const form = s => { let r = ''; for (const b of encodeText(s)) { const ch = String.fromCharCode(b); r += b === 32 ? '+' : /[\w*.-]/.test(ch) ? ch : hex(b); } return r; };
class URLSearchParams {
  constructor(init = '') {
    this._l = []; Object.defineProperty(this, '_u', {value: null, writable: true, enumerable: false});
    if (typeof init === 'string') this._parse(init); else if (init?.[Symbol.iterator]) for (const [k, v] of init) this._l.push([String(k), String(v)]); else for (const k in init) this._l.push([k, String(init[k])]);
  }
  _parse(s) { this._l = s.replace(/^\?/, '').split('&').filter(Boolean).map(p => { const i = p.indexOf('='), d = t => unquote(t.replace(/\+/g, ' ')); return i < 0 ? [d(p), ''] : [d(p.slice(0, i)), d(p.slice(i + 1))]; }); }
  _changed() { if (this._u) { const s = this.toString(); this._u._search = s ? '?' + s : ''; } }
  get size() { return this._l.length; }
  get(k) { return this._l.find(e => e[0] === String(k))?.[1] ?? null; }
  getAll(k) { return this._l.filter(e => e[0] === String(k)).map(e => e[1]); }
  has(k, v) { return this._l.some(e => e[0] === String(k) && (v === undefined || e[1] === String(v))); }
  append(k, v) { this._l.push([String(k), String(v)]); this._changed(); }
  delete(k, v) { this._l = this._l.filter(e => e[0] !== String(k) || v !== undefined && e[1] !== String(v)); this._changed(); }
  set(k, v) { const e = this._l.find(e => e[0] === String(k)); if (e) { e[1] = String(v); this._l = this._l.filter(x => x === e || x[0] !== e[0]); } else this._l.push([String(k), String(v)]); this._changed(); }
  sort() { this._l.sort((a, b) => a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0); this._changed(); }
  forEach(fn, self) { for (const [k, v] of this._l) fn.call(self, v, k, this); }
  *entries() { for (const e of this._l) yield [...e]; } *keys() { for (const e of this._l) yield e[0]; } *values() { for (const e of this._l) yield e[1]; }
  [Symbol.iterator]() { return this.entries(); }
  toString() { return this._l.map(([k, v]) => form(k) + '=' + form(v)).join('&'); }
}
const blobs = new Map(); let blobId = 0;
class URL {
  constructor(input, base) {
    const bad = () => { const e = TypeError('Invalid URL'); e.code = 'ERR_INVALID_URL'; e.input = String(input); throw e; };
    let s = String(input).replace(/^[\0- ]+|[\0- ]+$/g, '').replace(/[\t\n\r]/g, '');
    const m = /^([a-z][a-z0-9+.-]*):/i.exec(s), scheme = m && m[1].toLowerCase() + ':';
    const b = base === undefined ? null : base instanceof URL ? base : new URL(base);
    this._user = this._pass = this._host = this._port = this._search = this._hash = ''; this._opaque = false;
    const cut = c => { const i = s.indexOf(c); if (i < 0) return null; const r = s.slice(i); s = s.slice(0, i); return r; };
    const hash = cut('#');
    if (hash !== null) this._hash = '#' + quote(hash.slice(1), HASH); // a lone '#' or '?' stays in href only
    if (scheme && !(scheme in PORTS)) {
      this._p = scheme; s = s.slice(m[0].length);
      const q = cut('?'); if (q !== null) this._search = '?' + quote(q.slice(1), PLAINQUERY);
      if (s.startsWith('//')) { const h = /^\/\/([^/]*)(.*)$/s.exec(s); this._authority(h[1], bad, false); this._path = this._dots(h[2], false); }
      else if (s.startsWith('/')) this._path = this._dots(s, false);
      else { this._opaque = true; this._path = quote(s, ''); }
      return;
    }
    const q = cut('?'), query = q === null ? null : '?' + quote(q.slice(1), QUERY);
    if (!scheme && b?._opaque && !(s === '' && q === null && hash !== null)) bad();
    if (!scheme && !b) bad();
    this._p = scheme || b._p;
    if (scheme) s = s.slice(m[0].length);
    if (this._p in PORTS) s = s.replace(/\\/g, '/');
    const relative = !scheme || b && scheme === b._p && !s.startsWith('/');
    if (scheme && !relative || s.startsWith('//')) {
      if (this._p === 'file:') { const f = /^\/\/([^/]*)(.*)$/s.exec(s); if (f) { this._host = f[1].toLowerCase() === 'localhost' ? '' : f[1].toLowerCase(); s = f[2]; } }
      else { const f = /^\/*([^/]*)(.*)$/s.exec(s); this._authority(f[1], bad, true); s = f[2]; }
      this._path = this._dots(s, true); this._search = query ?? '';
      return;
    }
    Object.assign(this, {_user: b._user, _pass: b._pass, _host: b._host, _port: b._port});
    if (s === '') { this._path = b._path; this._opaque = b._opaque; this._search = query ?? b._search; return; }
    this._path = this._dots(s.startsWith('/') ? s : b._path.replace(/[^/]*$/, '') + s, this._p in PORTS); this._search = query ?? '';
  }
  _authority(a, bad, special) {
    const at = a.lastIndexOf('@');
    if (at >= 0) { const [, u, p] = /^([^:]*):?(.*)$/s.exec(a.slice(0, at)); this._user = quote(u, PATH + '/:;=@[\\]|'); this._pass = quote(p, PATH + '/:;=@[\\]|'); a = a.slice(at + 1); }
    const m = /^(\[[0-9a-f:.]+\]|[^:]*)(?::(\d*))?$/i.exec(a);
    if (!m || special && !m[1] || /[\s#%<>\[\]^|]/.test(m[1].replace(/^\[.*\]$/, '')) || +m[2] > 65535) bad();
    if (/[^\0-\x7f]/.test(m[1])) throw TypeError('JS_URL_HOST_UNSUPPORTED: a host name outside ASCII: ' + m[1]);
    this._host = special ? m[1].toLowerCase() : m[1]; this._port = m[2] && String(+m[2]) !== PORTS[this._p] ? String(+m[2]) : '';
  }
  _dots(path, special) {
    const out = [], parts = path.split('/'); if (path.startsWith('/')) parts.shift();
    if (path === '' && !special) return '';
    parts.forEach((x, i) => {
      const last = i === parts.length - 1, d = x.replace(/%2e/gi, '.');
      if (d === '..') { if (!(this._p === 'file:' && out.length === 1 && /^[a-z]:$/i.test(out[0]))) out.pop(); if (last) out.push(''); } else if (d === '.') { if (last) out.push(''); } else out.push(quote(x, PATH));
    });
    return '/' + out.join('/');
  }
  get protocol() { return this._p; }
  set protocol(v) { const p = /^([a-z][a-z0-9+.-]*)(:|$)/i.exec(String(v))?.[1].toLowerCase(); if (!p || p + ':' in PORTS !== this._p in PORTS || p === 'file' && (this._port || this._user || this._pass) || this._p === 'file:' && !this._host) return; this._p = p + ':'; if (this._port === PORTS[this._p]) this._port = ''; }
  get username() { return this._user; } set username(v) { if (this._host) this._user = quote(String(v), PATH + '/:;=@[\\]|'); } get password() { return this._pass; } set password(v) { if (this._host) this._pass = quote(String(v), PATH + '/:;=@[\\]|'); }
  get hostname() { return this._host; } set hostname(v) { this._host = String(v).toLowerCase(); }
  get port() { return this._port; } set port(v) { v = String(v); this._port = v === PORTS[this._p] ? '' : v; }
  get host() { return this._host + (this._port ? ':' + this._port : ''); } set host(v) { const m = /^(\[[^\]]*\]|[^:\/?#\\]+)(?::(\d*))?/.exec(String(v)); if (m && !this._opaque && !(this._p === 'file:' && m[2] !== undefined)) { this._host = m[1].toLowerCase(); if (m[2]) this.port = m[2]; } }
  get origin() { return this._p === 'blob:' ? (() => { try { return new URL(this._path).origin; } catch { return 'null'; } })() : this._p in PORTS && this._p !== 'file:' ? this._p + '//' + this.host : 'null'; }
  get pathname() { return this._path; } set pathname(v) { if (!this._opaque) { v = String(v); this._path = this._dots(v.startsWith('/') ? v : '/' + v, this._p in PORTS); } }
  get search() { return this._search.length > 1 ? this._search : ''; } set search(v) { v = String(v).replace(/^\?/, ''); this._search = v ? '?' + quote(v, this._p in PORTS ? QUERY : PLAINQUERY) : ''; if (this._params) this._params._parse(this._search); }
  get hash() { return this._hash.length > 1 ? this._hash : ''; } set hash(v) { v = String(v).replace(/^#/, ''); this._hash = v ? '#' + quote(v, HASH) : ''; }
  get searchParams() { if (!this._params) { this._params = new URLSearchParams(this._search); this._params._u = this; } return this._params; }
  get href() {
    const user = this._user || this._pass ? this._user + (this._pass ? ':' + this._pass : '') + '@' : '';
    return this._p + (this._host || this._p === 'file:' ? '//' + user + this.host : '') + this._path + this._search + this._hash;
  }
  set href(v) { const u = new URL(v); for (const k of ['_p', '_user', '_pass', '_host', '_port', '_path', '_search', '_hash', '_opaque']) this[k] = u[k]; if (this._params) this._params._parse(this._search); }
  toString() { return this.href; } toJSON() { return this.href; }
  static canParse(u, b) { try { new URL(u, b); return true; } catch { return false; } }
  static parse(u, b) { try { return new URL(u, b); } catch { return null; } }
  static createObjectURL(blob) { if (!(blob instanceof Blob)) throw TypeError('URL.createObjectURL: not a Blob'); const u = 'blob:engine:' + ++blobId; blobs.set(u, blob); return u; }
  static revokeObjectURL(u) { blobs.delete(String(u)); }
}

// ---- Blob, streams, fetch's objects ----
class ReadableStream {
  constructor(source = {}) {
    const s = this._s = {queue: [], waiting: [], closed: false, error: null, source, pulling: false}, st = this; this.locked = false;
    const settle = () => { while (s.waiting.length && (s.queue.length || s.closed || s.error)) { const w = s.waiting.shift(); if (s.queue.length) w.resolve({done: false, value: s.queue.shift()}); else if (s.error) w.reject(s.error.e); else w.resolve({done: true, value: undefined}); } };
    this._c = {enqueue(v) { if (s.closed) throw TypeError('The stream is closed'); s.queue.push(v); settle(); }, close() { s.closed = true; settle(); }, error(e) { s.error ??= {e}; settle(); }, get desiredSize() { return s.closed ? 0 : 1 - s.queue.length; }};
    s.start = Promise.resolve(source.start?.(this._c)).catch(e => this._c.error(e));
  }
  _pull() { // again while a reader still waits: it may have asked while the last pull was ending
    const s = this._s; if (!s.source.pull || s.pulling || !s.waiting.length || s.closed || s.error) return;
    s.pulling = true; s.start.then(() => s.source.pull(this._c)).then(() => { s.pulling = false; this._pull(); }, e => { s.pulling = false; this._c.error(e); });
  }
  _read() {
    const s = this._s;
    return new Promise((resolve, reject) => {
      if (s.queue.length) return resolve({done: false, value: s.queue.shift()});
      if (s.error) return reject(s.error.e);
      if (s.closed) return resolve({done: true, value: undefined});
      s.waiting.push({resolve, reject});
      this._pull();
    });
  }
  getReader(options) {
    if (options?.mode) throw TypeError('ReadableStream: byte readers are not supported');
    if (this.locked) throw TypeError('ReadableStream is locked');
    this.locked = true; const st = this;
    return {read: () => st._read(), releaseLock() { st.locked = false; }, cancel: async r => { if (st._s.closed) return; st._s.queue.length = 0; st._c.close(); await st._s.source.cancel?.(r); }};
  }
  async cancel(reason) { if (this.locked) throw TypeError('ReadableStream is locked'); await this.getReader().cancel(reason); }
  /** Two streams of the same pieces; each is read at its own pace. */
  tee() {
    const from = this.getReader(), to = []; let asked = null, left = 2;
    const pull = () => asked ??= from.read().then(({done, value}) => { asked = null; for (const c of to) if (done) c.close(); else c.enqueue(value); }, e => { asked = null; for (const c of to) c.error(e); });
    const one = () => new ReadableStream({start(c) { to.push(c); }, pull, cancel(r) { if (!--left) return from.cancel(r); }}); return [one(), one()];
  }
  async *[Symbol.asyncIterator]() { const r = this.getReader(); for (;;) { const {done, value} = await r.read(); if (done) return; yield value; } }
}
class Blob {
  constructor(parts = [], {type = ''} = {}) {
    const list = [...parts].map(p => p instanceof Blob ? p._b : p instanceof ArrayBuffer || ArrayBuffer.isView(p) ? bytesOf(p) : encodeText(p));
    const b = new Uint8Array(list.reduce((n, x) => n + x.length, 0)); let at = 0; for (const x of list) { b.set(x, at); at += x.length; }
    Object.defineProperty(this, '_b', {value: b}); this.type = String(type).toLowerCase();
  }
  get size() { return this._b.length; }
  async arrayBuffer() { return this._b.slice().buffer; } async bytes() { return this._b.slice(); }
  async text() { return new TextDecoder().decode(this._b); }
  slice(a, b, type = '') { return new Blob([this._b.slice(a, b)], {type}); }
  stream() { const b = this._b; return new ReadableStream({start(c) { if (b.length) c.enqueue(b.slice()); c.close(); }}); }
}
class File extends Blob { constructor(parts, name, options = {}) { super(parts, options); this.name = String(name); this.lastModified = options.lastModified ?? Date.now(); } }
class Headers {
  constructor(init) { this._m = new Map(); if (init) for (const [k, v] of init[Symbol.iterator] ? init : Object.entries(init)) this.append(k, v); }
  get(k) { return this._m.get(String(k).toLowerCase()) ?? null; } has(k) { return this._m.has(String(k).toLowerCase()); }
  set(k, v) { this._m.set(String(k).toLowerCase(), String(v).trim()); } delete(k) { this._m.delete(String(k).toLowerCase()); }
  append(k, v) { const old = this.get(k); this.set(k, old === null ? v : old + ', ' + v); }
  forEach(fn, self) { for (const [k, v] of this) fn.call(self, v, k, this); }
  *entries() { yield* [...this._m].sort((a, b) => a[0] < b[0] ? -1 : 1); } *keys() { for (const e of this) yield e[0]; } *values() { for (const e of this) yield e[1]; }
  [Symbol.iterator]() { return this.entries(); }
}
// The fields of a form; as a request's body they go as multipart/form-data.
class FormData {
  constructor() { Object.defineProperty(this, '_f', {value: [], writable: true}); }
  _entry(k, v, name) { return [String(k), v instanceof Blob ? v instanceof File && name === undefined ? v : new File([v], name ?? 'blob', {type: v.type}) : String(v)]; }
  append(k, v, name) { this._f.push(this._entry(k, v, name)); } delete(k) { this._f = this._f.filter(e => e[0] !== String(k)); }
  get(k) { return this._f.find(e => e[0] === String(k))?.[1] ?? null; } getAll(k) { return this._f.filter(e => e[0] === String(k)).map(e => e[1]); } has(k) { return this._f.some(e => e[0] === String(k)); }
  set(k, v, name) { const e = this._entry(k, v, name), i = this._f.findIndex(x => x[0] === e[0]); if (i < 0) this._f.push(e); else { this._f = this._f.filter((x, n) => n <= i || x[0] !== e[0]); this._f[i] = e; } }
  forEach(fn, self) { for (const [k, v] of this) fn.call(self, v, k, this); }
  *entries() { for (const e of this._f) yield [...e]; } *keys() { for (const e of this._f) yield e[0]; } *values() { for (const e of this._f) yield e[1]; } [Symbol.iterator]() { return this.entries(); }
  _encode() {
    const line = '----engine' + crypto.randomUUID().replace(/-/g, ''), name = s => s.replace(/\r?\n|\r/g, '%0D%0A').replace(/"/g, '%22'), parts = [];
    for (const [k, v] of this._f) if (typeof v === 'string') parts.push(`--${line}\r\nContent-Disposition: form-data; name="${name(k)}"\r\n\r\n${v.replace(/\r?\n|\r/g, '\r\n')}\r\n`); else parts.push(`--${line}\r\nContent-Disposition: form-data; name="${name(k)}"; filename="${name(v.name)}"\r\nContent-Type: ${v.type || 'application/octet-stream'}\r\n\r\n`, v, '\r\n');
    return new Blob([...parts, `--${line}--\r\n`], {type: 'multipart/form-data; boundary=' + line});
  }
}
class Body {
  /** The body, and the content type it has by itself. */
  _take(body) {
    let type = null; if (body instanceof FormData) { body = body._encode(); type = body.type; } else if (body instanceof URLSearchParams) { body = body.toString(); type = 'application/x-www-form-urlencoded;charset=UTF-8'; }
    else if (body instanceof Blob) type = body.type || null; else if (body !== undefined && body !== null && !(body instanceof ArrayBuffer) && !ArrayBuffer.isView(body) && !(body instanceof ReadableStream)) type = 'text/plain;charset=UTF-8';
    this._init(body); if (type && !this.headers.has('content-type')) this.headers.set('content-type', type);
  }
  _init(body) { this._body = body === undefined || body === null ? null : body; this._used = false; this._stream = null; }
  get body() { return this._stream ??= this._body === null ? null : this._body instanceof ReadableStream ? this._body : new Blob([this._body]).stream(); }
  get bodyUsed() { return this._used || !!this._stream?.locked; }
  async bytes() {
    if (this.bodyUsed) throw TypeError('Body is unusable: Body has already been read');
    this._used = true;
    if (this._body === null) return new Uint8Array(0);
    if (!this._stream && !(this._body instanceof ReadableStream)) return new Blob([this._body])._b;
    const list = []; for await (const c of this.body) list.push(c);
    return new Blob(list)._b;
  }
  async arrayBuffer() { return (await this.bytes()).buffer; }
  async text() { return new TextDecoder().decode(await this.bytes()); }
  async json() { return JSON.parse(await this.text()); }
  async blob() { return new Blob([await this.bytes()], {type: this.headers.get('content-type') ?? ''}); }
}
class Response extends Body {
  constructor(body, {status = 200, statusText = '', headers} = {}) {
    super(); this.headers = new Headers(headers); this._take(body); this.status = status; this.statusText = statusText; this.type = 'default'; this.redirected = false; this.url = '';
  }
  get ok() { return this.status >= 200 && this.status < 300; }
  clone() {
    if (this.bodyUsed) throw TypeError('Response.clone: the body is used'); let body = this._body; if (body instanceof ReadableStream) { [this._body, body] = body.tee(); this._stream = null; }
    const r = new Response(body, this); r.type = this.type; r.redirected = this.redirected; r.url = this.url; return r;
  }
  static json(v, init) { const r = new Response(JSON.stringify(v), init); if (!r.headers.has('content-type')) r.headers.set('content-type', 'application/json'); return r; }
  static error() { const r = new Response(null, {status: 200}); r.status = 0; r.type = 'error'; return r; }
}
class Request extends Body {
  constructor(input, init = {}) {
    super(); const from = input instanceof Request ? input : null;
    this.url = from ? from.url : new URL(input).href; this.method = String(init.method ?? from?.method ?? 'GET').toUpperCase(); this.headers = new Headers(init.headers ?? from?.headers);
    this.signal = init.signal ?? from?.signal ?? new AbortController().signal; this.credentials = init.credentials ?? from?.credentials ?? 'same-origin'; this.mode = init.mode ?? from?.mode ?? 'cors'; this.cache = init.cache ?? 'default';
    this.redirect = init.redirect ?? from?.redirect ?? 'follow'; this.keepalive = !!(init.keepalive ?? from?.keepalive); if (init.body !== undefined && init.body !== null) this._take(init.body); else this._init(from?._body);
    if (this._body !== null && (this.method === 'GET' || this.method === 'HEAD')) throw TypeError('Request with GET/HEAD method cannot have body.');
  }
}

// ---- the network: .NET's client (JscNetwork.cs); network.js gives the page its fetch and WebSocket from these ----
const net = () => native().network, asked = new Map(); // id -> (kind, value, more)
g.__engineNetwork = (id, kind, value, more) => { try { asked.get(id)?.(kind, value, more); } catch (e) { report(e); } };
async function fetch(input, init) {
  const r = new Request(input, init), {signal} = r; signal.throwIfAborted(); const body = r._body === null ? null : await r.bytes(); signal.throwIfAborted();
  if (!r.headers.has('accept')) r.headers.set('accept', '*/*');
  return new Promise((resolve, reject) => {
    const id = net().request(r.method, r.url, [...r.headers].flat(), body, r.redirect); let to = null, waits = 0; // waits: pieces the page has not read, which hold the next ones back
    const done = () => { asked.delete(id); signal.removeEventListener('abort', stop); }, stop = () => { done(); net().stop(id); if (to) to.error(signal.reason); else reject(signal.reason); }; signal.addEventListener('abort', stop);
    asked.set(id, (kind, value, more) => {
      if (kind === 'head') {
        const headers = new Headers(); for (let i = 3; i < more.length; i += 2) headers.append(more[i], more[i + 1]);
        const none = r.method === 'HEAD' || value === 204 || value === 304, stream = none ? null : new ReadableStream({start(c) { to = c; }, cancel() { done(); net().stop(id); }}), read = stream?._read;
        if (stream) stream._read = async function () { const v = await read.call(this); if (!v.done && waits) { waits--; net().taken(id); } return v; };
        const answer = new Response(stream, {status: value, statusText: more[0], headers}); answer.url = more[1]; answer.redirected = more[2]; answer.type = 'basic'; if (none) { done(); net().stop(id); } resolve(answer);
      } else if (kind === 'data') { waits++; to.enqueue(new Uint8Array(value)); } else if (kind === 'end') { done(); to.close(); }
      else { done(); const e = TypeError('fetch failed', {cause: Error(value)}); if (to) to.error(e); else reject(e); }
    });
  });
}
class WebSocket extends EventTarget {
  static CONNECTING = 0; static OPEN = 1; static CLOSING = 2; static CLOSED = 3;
  constructor(address, protocols = []) {
    super(); const list = typeof protocols === 'string' ? [protocols] : [...protocols].map(String);
    if (list.some(p => !/^[!#$%&'*+.^_`|~\w-]+$/.test(p)) || new Set(list).size !== list.length) throw new DOMException("Failed to construct 'WebSocket': The subprotocol '" + list + "' is invalid.", 'SyntaxError');
    this._u = new URL(address); this._u.hash = ''; this._state = 0; this._type = 'blob'; this._protocol = ''; this._on = {}; const id = this._id = net().socket(this._u.href, list);
    asked.set(id, (kind, value, more) => {
      if (kind === 'open') { this._state = 1; this._protocol = value; this.dispatchEvent(new Event('open')); }
      else if (kind === 'message') { if (this._state === 1) this.dispatchEvent(new MessageEvent('message', {data: typeof value === 'string' ? value : this._type === 'blob' ? new Blob([value]) : value, origin: this._u.origin})); }
      else if (kind === 'error') { this._state = 3; this.dispatchEvent(new ErrorEvent('error', {message: value, error: Error(value)})); }
      else this._end(value, more[0], more[1]);
    });
  }
  _end(code, reason, wasClean) { asked.delete(this._id); this._state = 3; this.dispatchEvent(new CloseEvent('close', {code, reason, wasClean})); }
  get url() { return this._u.href; } get readyState() { return this._state; } get protocol() { return this._protocol; } get extensions() { return ''; }
  get bufferedAmount() { return (this._lost ?? 0) + net().buffered(this._id); }
  get binaryType() { return this._type; } set binaryType(v) { if (v === 'blob' || v === 'arraybuffer') this._type = v; }
  send(data) {
    if (this._state === 0) throw new DOMException("Failed to execute 'send' on 'WebSocket': Still in CONNECTING state.", 'InvalidStateError');
    const binary = data instanceof Blob ? data._b : data instanceof ArrayBuffer || ArrayBuffer.isView(data) ? bytesOf(data) : null, b = binary ?? encodeText(data);
    if (this._state === 1) net().send(this._id, b, !binary); else this._lost = (this._lost ?? 0) + b.length;
  }
  close(code, reason = '') {
    if (code !== undefined && code !== 1000 && !(code >= 3000 && code <= 4999)) throw new DOMException(`Failed to execute 'close' on 'WebSocket': The close code must be either 1000, or between 3000 and 4999. ${code} is neither.`, 'InvalidAccessError');
    if (encodeText(reason).length > 123) throw new DOMException("Failed to execute 'close' on 'WebSocket': The close reason must not be greater than 123 UTF-8 bytes.", 'SyntaxError');
    if (this._state === 0) { this._state = 2; asked.delete(this._id); net().stop(this._id); setTimeout(() => { this._state = 3; this.dispatchEvent(new ErrorEvent('error', {message: 'closed before it was open', error: Error('closed before it was open')})); this._end(1006, '', false); }, 0); }
    else if (this._state === 1) { this._state = 2; net().close(this._id, code ?? 1005, String(reason)); }
  }
}
for (const [k, value] of [['CONNECTING', 0], ['OPEN', 1], ['CLOSING', 2], ['CLOSED', 3]]) Object.defineProperty(WebSocket.prototype, k, {value});
// onopen = f: called in the place where it was first set, as a browser does.
for (const k of ['open', 'message', 'error', 'close']) Object.defineProperty(WebSocket.prototype, 'on' + k, {configurable: true, get() { return this._on[k]?.f ?? null; }, set(f) {
  f = typeof f === 'function' ? f : null; let o = this._on[k]; if (o) { if (f) { o.f = f; return; } this.removeEventListener(k, o.call); delete this._on[k]; } else if (f) { o = this._on[k] = {f, call: e => o.f.call(this, e)}; this.addEventListener(k, o.call); }
}});

function structuredClone(value, {transfer = []} = {}) {
  const seen = new Map();
  const no = v => { throw new DOMException(`${typeof v === 'function' ? 'A function' : String(v)} could not be cloned.`, 'DataCloneError'); };
  const buffer = b => { if (seen.has(b)) return seen.get(b); const c = transfer.includes(b) && b.transfer ? b.transfer() : b.slice(0); seen.set(b, c); return c; };
  const copy = v => {
    if (typeof v === 'function' || typeof v === 'symbol') no(v);
    if (typeof v !== 'object' || v === null) return v;
    if (seen.has(v)) return seen.get(v);
    if (v instanceof ArrayBuffer) return buffer(v);
    let c;
    if (ArrayBuffer.isView(v)) { const offset = v.byteOffset, n = v instanceof DataView ? v.byteLength : v.length, C = v.constructor === Buffer ? Uint8Array : v.constructor; c = new C(buffer(v.buffer), offset, n); seen.set(v, c); return c; }
    if (v instanceof Date) c = new Date(v); else if (v instanceof RegExp) c = new RegExp(v.source, v.flags); else if (v instanceof Blob) c = v;
    if (c) { seen.set(v, c); return c; }
    if (v instanceof Map) { seen.set(v, c = new Map()); for (const [k, x] of [...v]) c.set(copy(k), copy(x)); return c; }
    if (v instanceof Set) { seen.set(v, c = new Set()); for (const x of [...v]) c.add(copy(x)); return c; }
    if (v instanceof Error) { const C = g[v.name]; c = typeof C === 'function' && C.prototype instanceof Error ? new C(v.message) : Error(v.message); seen.set(v, c); c.stack = v.stack; return c; }
    if (v instanceof Promise || v instanceof WeakMap || v instanceof WeakSet || v instanceof WeakRef) no(v);
    seen.set(v, c = Array.isArray(v) ? new Array(v.length) : {}); for (const k of Object.keys(v)) c[k] = copy(v[k]); return c;
  };
  const r = copy(value);
  for (const b of transfer) if (!seen.has(b)) buffer(b);
  return r;
}
const fill = a => { if (a.byteLength > 65536) throw new DOMException('The requested length exceeds 65536 bytes', 'QuotaExceededError'); bytesOf(a).set(new Uint8Array(native().random(a.byteLength))); return a; };
const crypto = {getRandomValues: fill, randomUUID() { const b = fill(new Uint8Array(16)); b[6] = b[6] & 15 | 64; b[8] = b[8] & 63 | 128; const h = [...b].map(x => (x < 16 ? '0' : '') + x.toString(16)).join(''); return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`; }};
define({TextDecoder, TextEncoder, atob, btoa, Buffer, DOMException, Event, CustomEvent, ErrorEvent, MessageEvent, CloseEvent, EventTarget, AbortSignal, AbortController, performance, setTimeout, setInterval, clearTimeout: clear, clearInterval: clear,
  setImmediate: (fn, ...a) => setTimeout(fn, 0, ...a), queueMicrotask, URL, URLSearchParams, ReadableStream, Blob, File, Headers, Response, Request, FormData, fetch, WebSocket, structuredClone, crypto,
  navigator: {userAgent: 'LLMGameEngine Engine.Js (JavaScriptCore)', hardwareConcurrency: 4, language: 'en-US', languages: ['en-US']}});

// ---- the Node modules the engine's own scripts ask for (process.getBuiltinModule) ----
const missing = f => { const e = Error(`ENOENT: no such file or directory, open '${f}'`); e.code = 'ENOENT'; return e; };
const toPath = u => u instanceof URL || /^file:/.test(String(u)) ? unquote(new URL(u).pathname) : String(u);
const toUrl = p => new URL('file://' + quote(p, '%\\ "#<>?`{}^'));
const readBytes = f => { const b = native().read(toPath(f)); if (!b) throw missing(toPath(f)); return Buffer.from(b); };
const dirname = p => { const i = p.replace(/\/+$/, '').lastIndexOf('/'); return i < 0 ? '.' : i === 0 ? '/' : p.slice(0, i); };
const unsupported = (code, what) => () => { throw Error(code + ': ' + what); };
class NoWorker { constructor() { throw Error('JS_WORKER_UNSUPPORTED: Worker is not in the JavaScriptCore host (iPhone); run this work on the page or in C#'); } }
const builtin = {
  'node:fs': {readFileSync: (f, e) => { const b = readBytes(f); return e ? new TextDecoder().decode(b) : b; }, existsSync: f => native().exists(toPath(f)), promises: {readFile: async f => readBytes(f)},
    mkdirSync() { }, writeFileSync: (f, b) => native().write(toPath(f), typeof b === 'string' ? encodeText(b) : b), readdirSync: () => []}, // write makes the folder
  'node:path': {dirname, join: (...a) => a.filter(Boolean).join('/').replace(/\/+/g, '/')},
  'node:url': {fileURLToPath: toPath, pathToFileURL: toUrl},
  'node:buffer': {Buffer, resolveObjectURL: u => blobs.get(String(u))},
  'node:zlib': {crc32: b => native().crc32(b), deflateSync: b => Buffer.from(native().deflate(b))},
  'node:vm': {constants: {}, Script: class { constructor(code, {filename}) { this.code = code; this.filename = filename; } runInThisContext() { return native().evaluate(this.code, this.filename); } }},
  'node:tls': {getCACertificates: () => [], setDefaultCACertificates() { }}, // .NET trusts what the system trusts
  'node:worker_threads': {Worker: NoWorker, MessageChannel: NoWorker},
  // The bundle was resolved with the page's import map already (bundle.mjs); the loader hooks have nothing left to do.
  'node:module': {registerHooks() { return {deregister() { }}; }},
};
const node = name => builtin[name] ?? unsupported('JS_BUILTIN_UNSUPPORTED', name)();
define({process: {version: 'JavaScriptCore', versions: {}, platform: 'engine', env: {}, argv: [], getBuiltinModule: node, on() { }}});

// ---- modules (bundle.mjs) ----
const modules = new Map(), byUrl = new Map(), spaces = new Map();
const evaluate = (m, above = []) => {
  if (m.error) throw m.error.e;
  if (m.state) return above.includes(m) ? undefined : m.promise; // done, or an import cycle (which does not wait for itself)
  m.state = 1;
  const failed = e => { m.error = {e}; throw e; };
  if (!m.async) { try { for (const d of m.deps) evaluate(modules.get(d), [...above, m]); const {run} = m; run(); } catch (e) { failed(e); } return undefined; }
  return m.promise = (async () => { for (const d of m.deps) await evaluate(modules.get(d), [...above, m]); const {run} = m; await run(); })().catch(failed);
};
const absolute = u => /^[a-z][a-z0-9+.-]*:/i.test(u) ? u : bundle.root + u; // a module's name is its URL after the root
const bundle = g.__bundle = {
  root: null, lines: [], name: 'page.bundle.js',
  add(id, url, deps, async, run) { const m = {id, url, deps, async, run, state: 0, promise: undefined, error: null}; modules.set(id, m); byUrl.set(url, m); },
  namespace(id, getters) { const o = Object.create(null); for (const k in getters) Object.defineProperty(o, k, {get: getters[k], enumerable: true}); Object.defineProperty(o, Symbol.toStringTag, {value: 'Module'}); spaces.set(id, Object.preventExtensions(o)); return o; },
  meta: id => ({url: absolute(modules.get(id).url)}),
  // import(): a module of the bundle by its number, or by a URL known only when it runs.
  async import(what, from) {
    let m = modules.get(what);
    if (typeof what !== 'number') {
      const u = /^(\/|\.\.?\/)/.test(what) ? new URL(what, absolute(modules.get(from).url)).href : String(what).replace(/\?[^#]*(?=#inline-module-)/, ''); // the page's own query
      m = byUrl.get(u) ?? byUrl.get(u.startsWith(bundle.root) ? u.slice(bundle.root.length) : u);
      if (!m) throw TypeError(`JS_IMPORT_NOT_BUNDLED: '${what}' is not in the page's bundle; import it with a literal path, or name it with --module when bundling`);
    }
    await evaluate(m);
    const ns = spaces.get(m.id); if (!ns) throw Error('JS_IMPORT_NOT_BUNDLED: ' + m.url + ' was bundled without its exports; name it with --module');
    return ns;
  },
};
// An error with its message first (JavaScriptCore's stack has the calls only) and the bundle's lines as the modules' own.
g.__engineDescribe = e => {
  if (!e || typeof e !== 'object' || typeof e.stack !== 'string') return String(e);
  const at = (n) => { let a = 0, b = bundle.lines.length; while (a < b) { const m = (a + b) >> 1; if (bundle.lines[m][0] <= n) a = m + 1; else b = m; } const l = bundle.lines[a - 1]; return l && modules.get(l[1]) ? modules.get(l[1]).url + ':' + (l[2] + n - l[0]) : null; };
  const calls = e.stack.split('\n').filter(l => l && !l.startsWith('[native code]')).map(l => '    at ' + l.replace(/^([^@]*)@/, (m, f) => f ? f + ' ' : '').replace(new RegExp(bundle.name.replace(/\./g, '\\.') + ':(\\d+)'), (m, n) => at(+n) ?? m));
  const head = String(e); return head + (calls.length ? '\n' + calls.join('\n') : '');
};
g.__engineStart = (root, entry) => {
  bundle.root = root; g.__engineLoad = undefined;
  bundle.import(root + entry).then(() => { g.__engineLoad = 'ok'; }, e => { g.__engineLoad = 'failed: ' + g.__engineDescribe(e); });
};
})();
