import {displayUrl, displayError, offlineReason} from './network.js';
// Engine.Js (J23): the page's Worker, as in a browser, each on its own thread (Node's worker_threads). Classic and module
// workers from file:, data: and blob: URLs (three's DRACOLoader and KTX2Loader build theirs from a Blob); postMessage with
// a transfer list (an array or {transfer}), onmessage / addEventListener, onerror / onmessageerror, terminate(). In the
// worker: self, postMessage, onmessage / addEventListener, close(), importScripts (file: and data:), location, navigator,
// fetch (file:, data:, blob:), WebAssembly, and the page's console. Node's own globals (process, require, global, ...) are
// hidden before the worker's script runs (Buffer stays), so code that looks for Node (Emscripten's decoders) takes its browser path.
// Messages reach the worker after its script has run (a module worker: after it is evaluated), as in Chrome.
// An uncaught error in the worker goes to self.onerror, then to the Worker's 'error' event, then to the page's console
// ("Uncaught ..."); the worker keeps running. The page's reload and close end every worker (__engineShutdown).
// Blob URLs made on the page are read through the page thread (Node keeps object URLs per thread): fetch asks it, and
// importScripts waits for it (Atomics.wait), so a worker's blob: script or data reads as in a browser.
// fetch of http(s) and WebSocket are Node's own (network.js has the page's). Stops, named: http(s) scripts (JS_FETCH_NETWORK); SharedWorker / ServiceWorker are absent.
import {resource, loads} from './resources.js';

const {Worker: NodeWorker, MessageChannel} = process.getBuiltinModule('node:worker_threads');
const {resolveObjectURL} = process.getBuiltinModule('node:buffer');

class ErrorEventShim extends Event {
  constructor(type, init = {}) {
    super(type, init);
    this.message = init.message ?? ''; this.filename = init.filename ?? ''; this.lineno = init.lineno ?? 0; this.colno = init.colno ?? 0; this.error = init.error ?? null;
  }
}
const ErrorEventClass = globalThis.ErrorEvent ?? ErrorEventShim;

const live = new Set();
const counts = {started: 0, terminated: 0, scriptErrors: 0, uncaught: 0};

// The worker thread's first script (CommonJS, eval). d = {port, source, url, type, name}.
const BOOT = String.raw`
${displayUrl.toString()}
const displayError = ${displayError.toString()};
const {workerData: d, parentPort, MessageChannel: Channel, receiveMessageOnPort} = require('node:worker_threads');
const vm = require('node:vm'), fs = require('node:fs'), util = require('node:util'), {fileURLToPath} = require('node:url'), {registerHooks} = require('node:module');
const {resolveObjectURL} = require('node:buffer'); const Buf = Buffer, proc = process;
if (d.seed) { let s = Math.imul(d.seed, 0x9e3779b1); Math.random = () => { s = s + 0x6d2b79f5 | 0; let t = Math.imul(s ^ s >>> 15, 1 | s); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; }; } // as the page's (game.js)
const port = d.port, g = globalThis, send = (m, t) => { try { parentPort.postMessage(m, t); } catch { } };
for (const level of ['log', 'info', 'warn', 'error', 'debug', 'trace'])
  console[level] = (...a) => send({console: level === 'trace' ? 'log' : level, text: util.format(...a)});
const target = new EventTarget(), handlers = {};
for (const m of ['addEventListener', 'removeEventListener', 'dispatchEvent']) g[m] = target[m].bind(target);
const ErrorEventClass = g.ErrorEvent ?? class ErrorEvent extends Event {
  constructor(type, init = {}) { super(type, init); Object.assign(this, {message: init.message ?? '', filename: init.filename ?? '', lineno: init.lineno ?? 0, colno: init.colno ?? 0, error: init.error ?? null}); }
};
for (const type of ['message', 'messageerror', 'error']) {
  Object.defineProperty(g, 'on' + type, {configurable: true, enumerable: true, get: () => handlers[type] ?? null, set(v) {
    if (!(type in handlers)) target.addEventListener(type, e => {
      const h = handlers[type];
      if (typeof h !== 'function') return;
      const r = type === 'error' ? h.call(g, e.message, e.filename, e.lineno, e.colno, e.error) : h.call(g, e);
      if (type === 'error' && r === true) e.preventDefault();
    });
    handlers[type] = typeof v === 'function' ? v : null;
  }});
}
const where = e => { const m = /\((.*):(\d+):(\d+)\)|at (.*):(\d+):(\d+)/.exec(e?.stack ?? ''); return m ? {filename: m[1] ?? m[4], lineno: +(m[2] ?? m[5]), colno: +(m[3] ?? m[6])} : {filename: d.url, lineno: 0, colno: 0}; };
function uncaught(e) {
  const message = 'Uncaught ' + (e instanceof Error ? e.name + ': ' + e.message : String(e)), at = where(e);
  const ev = new ErrorEventClass('error', {cancelable: true, message, error: e, ...at});
  target.dispatchEvent(ev);
  if (!ev.defaultPrevented) send({error: {message, ...at, stack: e?.stack ?? ''}});
}
proc.on('uncaughtException', uncaught);
proc.on('unhandledRejection', e => send({console: 'error', text: 'Uncaught (in promise) ' + (e?.stack ?? String(e))}));
const u = new URL(d.url);
g.self = g;
Object.defineProperty(g, 'name', {configurable: true, enumerable: true, value: d.name});
g.location = Object.freeze({href: u.href, protocol: u.protocol, host: u.host, hostname: u.hostname, port: u.port, pathname: u.pathname, search: u.search, hash: u.hash, origin: u.origin, toString: () => u.href});
g.postMessage = (m, t) => port.postMessage(m, Array.isArray(t) ? t : t?.transfer ?? []);
// close(): the current task (and its promise jobs) finishes, its messages still go out; no further message comes in.
let closing = false;
g.close = () => { if (closing) return; closing = true; setImmediate(() => { port.close(); proc.exit(0); }); };
// A blob: URL of this thread, else the page thread's: {bytes, type} or null. sync: wait for the page thread (importScripts).
function pageBlob(url, sync) {
  const {port1, port2} = new Channel(), flag = new Int32Array(new SharedArrayBuffer(4));
  send({blob: {url: url.href, port: port2, flag}}, [port2]);
  const take = () => { const m = receiveMessageOnPort(port1)?.message; port1.close(); return m?.bytes ? {bytes: new Uint8Array(m.bytes), type: m.type} : null; };
  if (sync) { Atomics.wait(flag, 0, 0, 30000); return take(); }
  return new Promise(r => { port1.once('message', m => { port1.close(); r(m?.bytes ? {bytes: new Uint8Array(m.bytes), type: m.type} : null); }); });
}
function readSync(url) {
  if (url.protocol === 'file:') return fs.readFileSync(fileURLToPath(url), 'utf8');
  if (url.protocol === 'data:') { const [, , b64, body] = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href); return b64 ? Buf.from(body, 'base64').toString('utf8') : decodeURIComponent(body); }
  if (url.protocol === 'blob:') { const b = pageBlob(url, true); if (b) return new TextDecoder().decode(b.bytes); }
  console.error('JS_FETCH_NETWORK ' + displayUrl(url) + ' (Engine.Js reads file:, data: and blob: URLs only)');
  throw new DOMException("Failed to execute 'importScripts' on 'WorkerGlobalScope': The script at '" + displayUrl(url) + "' failed to load.", 'NetworkError');
}
g.importScripts = (...urls) => { for (const s of urls) { const url = new URL(String(s), u); vm.runInThisContext(readSync(url), {filename: url.href}); } };
if (d.offlineReason && g.WebSocket) g.WebSocket = class WebSocket extends g.WebSocket {
  constructor() { console.error(d.offlineReason); throw new DOMException(d.offlineReason, 'SecurityError'); }
};
const nodeFetch = g.fetch, tls = process.getBuiltinModule('node:tls'); let trusted = false;
const trust = () => { if (trusted) return; trusted = true; try { tls.setDefaultCACertificates([...new Set([...tls.getCACertificates('default'), ...tls.getCACertificates('system')])]); } catch { } };
g.fetch = async (input, init) => {
  const url = new URL(input instanceof Request ? input.url : String(input), u); url.hash = '';
  if (d.offlineReason && /^https?:$/.test(url.protocol)) { console.error(d.offlineReason); throw TypeError(d.offlineReason); }
  if (/^https?:$/.test(url.protocol)) { trust(); try { return await nodeFetch(input instanceof Request ? input : url, init); } catch (e) { if (e?.name === 'AbortError' || e?.name === 'TimeoutError') throw e; console.error('JS_FETCH_NETWORK ' + url.origin + url.pathname + ' (' + displayError(e.cause?.code ?? e.cause?.message ?? e.message) + ')'); throw TypeError('Failed to fetch', {cause: e}); } }
  let bytes, type = 'application/octet-stream';
  if (url.protocol === 'blob:') {
    const own = resolveObjectURL(url.href), b = own ? {bytes: new Uint8Array(await own.arrayBuffer()), type: own.type} : await pageBlob(url, false);
    if (!b) { console.error('JS_FETCH_NOT_FOUND ' + displayUrl(url) + ' (unknown or revoked object URL)'); throw TypeError('Failed to fetch'); }
    bytes = b.bytes; type = b.type;
  }
  else if (url.protocol === 'data:') { const [, t, b64, body] = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href); bytes = b64 ? Buf.from(body, 'base64') : Buf.from(decodeURIComponent(body)); type = t || 'text/plain'; }
  else if (url.protocol === 'file:' && !url.host) { try { bytes = await fs.promises.readFile(url); } catch (e) { console.error('JS_FETCH_NOT_FOUND ' + displayUrl(url)); throw TypeError('Failed to fetch', {cause: e}); } if (/\.wasm$/i.test(url.pathname)) type = 'application/wasm'; }
  else { console.error('JS_FETCH_NETWORK ' + displayUrl(url) + ' (Engine.Js reads file:, data: and blob: URLs only)'); throw TypeError('Failed to fetch'); }
  const r = new Response(bytes, {status: 200, statusText: 'OK', headers: {'content-type': type}}); Object.defineProperty(r, 'url', {value: url.href}); return r;
};
// Resolve Node's lazy undici globals while its bootstrap can still see global.
void g.MessageEvent; void g.Response;
// Buffer stays: Node's own fetch / Response use it.
// localStorage: a browser's workers have none either (J28).
for (const k of ['localStorage', 'sessionStorage', 'Storage', 'process', 'require', 'module', 'exports', '__filename', '__dirname', 'global']) { try { delete g[k]; } catch { } }
function listen() { port.on('message', data => { if (!closing) target.dispatchEvent(new MessageEvent('message', {data})); }); port.on('messageerror', data => { if (!closing) target.dispatchEvent(new MessageEvent('messageerror', {data})); }); }
// npm packages, as in the page (scripts.js): the names the game's scripts import, and files that are all ES modules.
registerHooks({resolve(specifier, context, next) {
  const m = /^engine\/([a-z][a-z0-9-]*)(?:\.js)?$/.exec(specifier);
  return m && m[1] !== 'physics' ? {url: d.engine + m[1] + '.js', format:'module', shortCircuit:true} : next(specifier, context);
}});
if (d.packages) {
  const {root, imports} = d.packages, dir = root + 'node_modules/';
  registerHooks({resolve(specifier, context, next) {
    const r = Object.hasOwn(imports, specifier) ? {url: new URL(imports[specifier], root).href, shortCircuit: true} : next(specifier, context);
    return r.url.startsWith(dir) && r.url.endsWith('.js') && !r.url.startsWith(dir + 'three/') ? {...r, format: 'module'} : r;
  }});
}
if (d.type === 'module') {
  const src = u.protocol === 'file:' ? u.href : 'data:text/javascript;base64,' + Buf.from(d.source).toString('base64');
  import(src).then(listen, e => { send({scriptError: String(e?.stack ?? e)}); listen(); });
} else {
  try { vm.runInThisContext(d.source, {filename: u.href}); } catch (e) { uncaught(e); }
  listen();
}
`;

function handler(proto, type) {
  const key = Symbol('on' + type);
  Object.defineProperty(proto, 'on' + type, {configurable: true, enumerable: true,
    get() { return this[key]?.h ?? null; },
    set(v) {
      if (!this[key]) { const box = this[key] = {h: null}; this.addEventListener(type, e => { if (typeof box.h === 'function') box.h.call(this, e); }); }
      this[key].h = typeof v === 'function' ? v : null;
    }});
}

export class Worker extends EventTarget {
  #port; #node = null; #closed = false; #waits = false;
  #wait(on) { if (this.#waits !== on) { this.#waits = on; loads.workers += on ? 1 : -1; } } // for an answer
  constructor(scriptURL, options = {}) {
    super();
    if (arguments.length === 0) throw TypeError("Failed to construct 'Worker': 1 argument required, but only 0 present.");
    let url;
    try { url = new URL(String(scriptURL), globalThis.location?.href); }
    catch { throw new DOMException(`Failed to construct 'Worker': The URL '${displayUrl(scriptURL)}' is invalid.`, 'SyntaxError'); }
    const type = options?.type ?? 'classic';
    if (type !== 'classic' && type !== 'module') throw TypeError(`Failed to construct 'Worker': The provided value '${type}' is not a valid enum value of type WorkerType.`);
    const name = String(options?.name ?? '');
    const {port1, port2} = new MessageChannel();
    this.#port = port1;
    port1.on('message', data => { this.#wait(false); this.dispatchEvent(new MessageEvent('message', {data})); });
    port1.on('messageerror', data => this.dispatchEvent(new MessageEvent('messageerror', {data})));
    port1.unref();
    counts.started++; live.add(this);
    resource(url).then(({bytes}) => {
      if (this.#closed) return;
      const node = this.#node = new NodeWorker(BOOT, {eval: true, name, stdout: false, stderr: false,
        workerData: {offlineReason, engine: new URL('./', import.meta.url).href, port: port2, source: bytes.toString('utf8'), url: url.href, type, name, packages: globalThis.__npmPackages, seed: globalThis.__randomSeed ? globalThis.__randomSeed + counts.started : 0}, transferList: [port2]});
      node.unref();
      node.on('message', m => this.#control(m));
      node.on('error', e => this.#control({error: {message: 'Uncaught ' + (e?.message ?? e), filename: url.href, lineno: 0, colno: 0, stack: e?.stack ?? ''}}));
      node.on('exit', () => { this.#wait(false); live.delete(this); });
    }, () => {
      // The script did not load: an 'error' Event (not an ErrorEvent), as Chrome fires it.
      counts.scriptErrors++; live.delete(this); this.#closed = true; this.#wait(false); port1.close();
      this.dispatchEvent(new Event('error'));
    });
  }
  #control(m) {
    if (m.blob) {
      // A worker reads a page blob: URL (fetch, importScripts): the bytes, or nothing when it is unknown or revoked.
      const {url, port, flag} = m.blob, blob = resolveObjectURL(url);
      const reply = v => { try { port.postMessage(v, v.bytes ? [v.bytes] : []); } catch { } port.close(); Atomics.store(flag, 0, 1); Atomics.notify(flag, 0); };
      if (!blob) reply({}); else blob.arrayBuffer().then(bytes => reply({bytes, type: blob.type}), () => reply({}));
      return;
    }
    if (m.console) { (console[m.console] ?? console.log)(m.text); return; }
    if (m.scriptError) { counts.scriptErrors++; console.error(m.scriptError); this.dispatchEvent(new Event('error')); return; }
    if (m.error) {
      counts.uncaught++; this.#wait(false);
      const ev = new ErrorEventClass('error', {cancelable: true, message: m.error.message, filename: m.error.filename, lineno: m.error.lineno, colno: m.error.colno});
      this.dispatchEvent(ev);
      if (!ev.defaultPrevented) console.error(m.error.stack ? m.error.message + '\n' + m.error.stack.split('\n').slice(1).join('\n') : m.error.message);
    }
  }
  postMessage(message, transfer) {
    if (arguments.length === 0) throw TypeError("Failed to execute 'postMessage' on 'Worker': 1 argument required, but only 0 present.");
    if (this.#closed) return;
    this.#wait(true); this.#port.postMessage(message, Array.isArray(transfer) ? transfer : transfer?.transfer ?? []);
  }
  terminate() {
    if (this.#closed) return;
    this.#closed = true; counts.terminated++; live.delete(this); this.#wait(false);
    this.#port.close();
    this.#node?.terminate();
  }
}
for (const type of ['message', 'messageerror', 'error']) handler(Worker.prototype, type);

export function installWorkers() {
  globalThis.Worker = Worker;
  if (!globalThis.ErrorEvent) globalThis.ErrorEvent = ErrorEventShim;
}
/** The page's workers so far: started, still running, terminated by the page, script load errors, uncaught errors. */
export function workerStats() { return {...counts, live: live.size}; }
/** The page ends (reload, close): every worker stops. */
export function shutdownWorkers() { for (const w of [...live]) w.terminate(); }
