// Engine.Js: the page's network, written as in a browser: fetch (http, https; every method, streams, abort), WebSocket, XMLHttpRequest,
// EventSource, navigator.sendBeacon. Node's own client does the work, on the page's thread between the frames.
// A request that fails rejects with TypeError 'Failed to fetch' and JS_FETCH_NETWORK on the console with the reason (never the query of the address).
// Not as in a browser: nothing is refused for its origin. JS_NETWORK_BROWSER names once per server what a browser would refuse, so that the game's
// browser build does not fail there by surprise. No cookies are kept. The system's proxy settings are not used.
// The page's reload and close end every request and socket (__engineShutdown), and nothing of the old page is called after that.
// Only the offline Android packager writes this marker. Android itself enforces
// the manifest. Give the page and its workers the same actionable error before DNS.
export const offlineReason = ['android', 'linux'].includes(globalThis.process?.platform) &&
  process.getBuiltinModule('node:fs').existsSync(new URL('./android-offline.json', import.meta.url))
  ? 'JS_FETCH_NETWORK: This APK has no INTERNET permission. Set "internet": true in android.json and rebuild the APK.' : '';
const nativeFetch = globalThis.fetch, NativeWebSocket = globalThis.WebSocket;
const AGENT = 'Mozilla/5.0 (compatible; LLMGameEngine)';
let life = new AbortController(), trusted = false;
const sockets = new Set(), told = new Set(), counts = {requests: 0, failed: 0, sockets: 0};
export const networkStats = () => ({...counts, open: sockets.size});
export const isNetwork = url => url.protocol === 'http:' || url.protocol === 'https:';

// As browsers do, the certificates the system trusts count too (a company's own, an antivirus').
function trust(url) {
  if (trusted || !/^(https|wss):/.test(url.protocol)) return; trusted = true;
  try { const t = process.getBuiltinModule('node:tls'); t.setDefaultCACertificates([...new Set([...t.getCACertificates('default'), ...t.getCACertificates('system')])]); } catch (e) { console.warn('JS_NETWORK_CERTIFICATES: the certificates of the system could not be read (' + e.message + ')'); }
}
const local = url => /^(localhost|127\.\d+\.\d+\.\d+|\[::1\])$/.test(url.hostname) || url.hostname.endsWith('.localhost');
// Display only. Requests and DOM properties retain their original addresses.
export function displayUrl(value) {
  const s = String(value);
  if (/^data:/i.test(s)) return 'data:';
  return s.split(/[?#]/, 1)[0].replace(/^(.*?\/\/)[^/]*@/, '$1');
}
export const displayError = value => String(value).replace(/(?:[a-z][\w+.-]*:\/\/|\/\/)[^\s"'<>]+/gi, displayUrl);
const short = url => url.origin === 'null' ? url.protocol + '//' + url.host + url.pathname : url.origin + url.pathname;
const reason = e => { for (let c = e; c; c = c.cause) if (c.code) return c.code + (c.message && !c.message.includes(c.code) ? ': ' + c.message : ''); return e?.cause?.message || e?.message || String(e); };
function tell(url, text) { if (told.has(url.origin + text)) return; told.add(url.origin + text); console.warn('JS_NETWORK_BROWSER: ' + url.origin + ' ' + text); }

/** http(s) with Node's client; the answer is Node's Response. */
export async function networkFetch(request) {
  if (offlineReason) {
    counts.requests++; counts.failed++;
    console.error(offlineReason);
    throw TypeError(offlineReason);
  }
  const url = new URL(request.url); if (!nativeFetch) { console.error('JS_FETCH_NETWORK ' + short(url) + ' (no network on this platform)'); throw TypeError('Failed to fetch', {cause: Error('JS_FETCH_NETWORK: ' + short(url))}); }
  trust(url); const page = life; counts.requests++; if (!request.headers.has('user-agent')) request.headers.set('user-agent', AGENT);
  let r; try { r = await nativeFetch(request, {signal: AbortSignal.any([request.signal, page.signal])}); }
  catch (e) {
    if (page.signal.aborted) return new Promise(() => { }); if (request.signal.aborted) throw request.signal.reason;
    counts.failed++; console.error('JS_FETCH_NETWORK ' + request.method + ' ' + short(url) + ' (' + displayError(reason(e)) + ')'); throw TypeError('Failed to fetch', {cause: e});
  }
  if (page.signal.aborted) return new Promise(() => { });
  if (request.mode !== 'no-cors') {
    if (!r.headers.has('access-control-allow-origin')) tell(url, 'does not answer with Access-Control-Allow-Origin: the browser build may only ask it when the game is served from there too');
    if (url.protocol === 'http:' && !local(url)) tell(url, 'is asked with http: a browser build on an https page is refused; use https');
  }
  return r;
}

export function installNetwork(base) {
  const win = globalThis; if (!NativeWebSocket) return;
  win.WebSocket = class WebSocket extends NativeWebSocket {
    #page = life;
    dispatchEvent(e) { return this.#page.signal.aborted || super.dispatchEvent(e); } // Node's client gives its events here: none to a page that has gone
    constructor(address, protocols) {
      let url; try { url = new URL(address, base); if (url.protocol === 'http:') url.protocol = 'ws:'; if (url.protocol === 'https:') url.protocol = 'wss:'; } catch { throw new DOMException(`Failed to construct 'WebSocket': The URL '${address}' is invalid.`, 'SyntaxError'); }
      if (!/^wss?:$/.test(url.protocol)) throw new DOMException(`Failed to construct 'WebSocket': The URL's scheme must be either 'http', 'https', 'ws', or 'wss'. '${url.protocol.slice(0, -1)}' is not allowed.`, 'SyntaxError');
      if (offlineReason) {
        counts.failed++;
        console.error(offlineReason);
        throw new DOMException(offlineReason, 'SecurityError');
      }
      trust(url); super(url.href, protocols === undefined ? [] : protocols); sockets.add(this); counts.sockets++; if (url.protocol === 'ws:' && !local(url)) tell(url, 'is asked with ws: a browser build on an https page is refused; use wss');
      let opened = false; super.addEventListener('open', () => { opened = true; });
      super.addEventListener('close', e => { sockets.delete(this); if (!opened && !life.signal.aborted) { counts.failed++; console.error('JS_FETCH_NETWORK WebSocket ' + short(url) + ' (' + displayError(why ?? e.reason ?? '') + (e.code ? ' ' + e.code : '') + ')'); } });
      let why = null; super.addEventListener('error', e => { why ??= reason(e.error ?? e); });
    }
  };
  const fire = (o, type, more) => { const e = Object.assign(new Event(type), more); try { o['on' + type]?.call(o, e); } catch (x) { win.reportError ? win.reportError(x) : console.error(x); } o.dispatchEvent(e); };
  win.XMLHttpRequest = class XMLHttpRequest extends EventTarget {
    static UNSENT = 0; static OPENED = 1; static HEADERS_RECEIVED = 2; static LOADING = 3; static DONE = 4;
    UNSENT = 0; OPENED = 1; HEADERS_RECEIVED = 2; LOADING = 3; DONE = 4;
    readyState = 0; status = 0; statusText = ''; responseURL = ''; timeout = 0; withCredentials = false; upload = new EventTarget();
    onreadystatechange = null; onloadstart = null; onprogress = null; onload = null; onerror = null; ontimeout = null; onabort = null; onloadend = null;
    #type = ''; #asked = null; #headers = null; #answer = null; #bytes = null; #stop = null; #mime = null; #value; #sent = false;
    open(method, address, asynchronous = true) {
      if (asynchronous === false) throw new DOMException('JS_XHR_SYNC: a synchronous XMLHttpRequest is not supported; use fetch or leave out the third argument', 'InvalidAccessError');
      this.#stop?.abort(); this.#asked = {method: String(method).toUpperCase(), url: new URL(address, base).href}; this.#headers = new Headers(); this.#clear(); this.#sent = false; this.#state(1);
    }
    #clear() { this.status = 0; this.statusText = this.responseURL = ''; this.#answer = this.#bytes = null; this.#value = undefined; }
    #state(n) { this.readyState = n; fire(this, 'readystatechange'); }
    #need(sent) { if (this.readyState !== 1 || this.#sent !== sent) throw new DOMException("The object's state must be OPENED.", 'InvalidStateError'); }
    setRequestHeader(name, value) { this.#need(false); this.#headers.append(name, value); }
    overrideMimeType(type) { this.#mime = type; }
    get responseType() { return this.#type; }
    set responseType(v) { if (this.readyState >= 3) throw new DOMException("The response type cannot be set if the object's state is LOADING or DONE.", 'InvalidStateError'); if (['', 'text', 'json', 'arraybuffer', 'blob'].includes(v)) this.#type = v; else console.error(`JS_XHR_RESPONSE_TYPE: responseType '${v}' is not supported (text, json, arraybuffer, blob)`); }
    get #text() { const c = /charset=["']?([^;"']+)/i.exec(this.#mime ?? this.#answer?.headers.get('content-type') ?? '')?.[1]; return this.#bytes ? new TextDecoder(c ?? 'utf-8').decode(this.#bytes) : ''; }
    get responseText() { if (this.#type && this.#type !== 'text') throw new DOMException(`The value is only accessible if the object's 'responseType' is '' or 'text' (was '${this.#type}').`, 'InvalidStateError'); return this.#text; }
    get responseXML() { return null; }
    get response() {
      if (!this.#type || this.#type === 'text') return this.#text; if (this.readyState !== 4 || !this.#bytes) return null; if (this.#value !== undefined) return this.#value; const b = this.#bytes;
      if (this.#type === 'json') { try { return this.#value = JSON.parse(this.#text); } catch { return this.#value = null; } }
      return this.#value = this.#type === 'blob' ? new Blob([b], {type: this.#mime ?? this.#answer.headers.get('content-type') ?? ''}) : b.buffer.slice(b.byteOffset, b.byteOffset + b.byteLength);
    }
    getResponseHeader(name) { return this.#answer?.headers.get(name) ?? null; }
    getAllResponseHeaders() { return this.#answer ? [...this.#answer.headers].map(([k, v]) => k + ': ' + v + '\r\n').join('') : ''; }
    abort() { const busy = this.#sent && this.readyState < 4; this.#stop?.abort(); this.#stop = null; if (busy) { this.#clear(); this.#sent = false; this.#state(4); fire(this, 'abort'); fire(this, 'loadend'); } this.readyState = 0; this.#clear(); }
    send(body = null) {
      this.#need(false); this.#sent = true; const stop = this.#stop = new AbortController(), {method, url} = this.#asked, get = method === 'GET' || method === 'HEAD'; let late = false;
      const timer = this.timeout > 0 ? setTimeout(() => { late = true; stop.abort(); }, this.timeout) : 0, size = (loaded, total) => ({loaded, total, lengthComputable: total > 0});
      const run = async () => {
        fire(this, 'loadstart', size(0, 0));
        try {
          const r = await win.fetch(url, {method, headers: this.#headers, body: get ? undefined : body, signal: stop.signal, credentials: this.withCredentials ? 'include' : 'same-origin'}); if (this.#stop !== stop) return;
          if (!get && body != null) { fire(this.upload, 'load'); fire(this.upload, 'loadend'); } this.#answer = r; this.status = r.status; this.statusText = r.statusText; this.responseURL = r.url; this.#state(2);
          const total = r.headers.has('content-encoding') ? 0 : Number(r.headers.get('content-length')) || 0, parts = []; let n = 0;
          if (r.body) for (const reader = r.body.getReader(); ;) { const {done, value} = await reader.read(); if (this.#stop !== stop) return; if (done) break; parts.push(value); n += value.length; if (!this.#type || this.#type === 'text') this.#bytes = Buffer.concat(parts); this.#state(3); fire(this, 'progress', size(n, total)); if (this.#stop !== stop) return; }
          clearTimeout(timer); this.#bytes = Buffer.concat(parts); this.#stop = null; this.#sent = false; this.#state(4); fire(this, 'load', size(n, total)); fire(this, 'loadend', size(n, total));
        } catch (e) { clearTimeout(timer); if (this.#stop !== stop) return; this.#stop = null; this.#clear(); this.#sent = false; this.#state(4); fire(this, late ? 'timeout' : 'error', size(0, 0)); fire(this, 'loadend', size(0, 0)); }
      };
      run();
    }
  };
  win.EventSource = class EventSource extends EventTarget {
    static CONNECTING = 0; static OPEN = 1; static CLOSED = 2; CONNECTING = 0; OPEN = 1; CLOSED = 2; readyState = 0; onopen = null; onmessage = null; onerror = null; #stop = new AbortController(); #wait = 3000; #last = '';
    constructor(address, {withCredentials = false} = {}) { super(); try { this.url = new URL(address, base).href; } catch { throw new DOMException(`Failed to construct 'EventSource': Cannot open an EventSource to '${address}'. The URL is invalid.`, 'SyntaxError'); } this.withCredentials = withCredentials; this.#run(); }
    close() { this.readyState = 2; this.#stop.abort(); }
    async #run() {
      const page = life; while (this.readyState !== 2 && !page.signal.aborted) {
        try {
          const r = await win.fetch(this.url, {headers: {accept: 'text/event-stream', ...this.#last && {'last-event-id': this.#last}}, cache: 'no-store', signal: this.#stop.signal}); if (this.readyState === 2) return;
          if (r.status !== 200 || !/^text\/event-stream/i.test(r.headers.get('content-type') ?? '')) { r.body?.cancel(); console.error(`JS_EVENT_SOURCE ${short(new URL(this.url))} (${r.status} ${r.headers.get('content-type')}; needs 200 and text/event-stream)`); this.readyState = 2; fire(this, 'error'); return; }
          this.readyState = 1; fire(this, 'open'); const text = new TextDecoder(); let rest = '', data = [], type = '', id = this.#last;
          for (const reader = r.body.getReader(); ;) {
            const {done, value} = await reader.read(); if (this.readyState === 2) return; if (done) break; rest += text.decode(value, {stream: true}); const hold = rest.endsWith('\r') ? 1 : 0, lines = rest.slice(0, rest.length - hold).split(/\r\n|\n|\r/); rest = lines.pop() + (hold ? '\r' : '');
            for (const l of lines) {
              if (!l) { this.#last = id; if (data.length) fire(this, type || 'message', {data: data.join('\n'), lastEventId: id, origin: new URL(this.url).origin}); data = []; type = ''; if (this.readyState === 2) return; continue; }
              const k = l.indexOf(':'), name = k < 0 ? l : l.slice(0, k), v = k < 0 ? '' : l.slice(k + 1).replace(/^ /, ''); if (name === 'data') data.push(v); else if (name === 'event') type = v; else if (name === 'id' && !v.includes('\0')) id = v; else if (name === 'retry' && /^\d+$/.test(v)) this.#wait = Number(v);
            }
          }
        } catch { if (this.readyState === 2) return; }
        this.readyState = 0; fire(this, 'error'); await new Promise(go => setTimeout(go, this.#wait));
      }
    }
  };
  if (win.navigator) for (const [k, value] of [['sendBeacon', (address, data) => { win.fetch(address, {method: 'POST', body: data ?? null, keepalive: true, mode: 'no-cors'}).catch(() => { }); return true; }], ['onLine', true]]) try { Object.defineProperty(win.navigator, k, {value, configurable: true, writable: true}); } catch { }
}

let closing = [];
export function shutdownNetwork() { const old = life; life = new AbortController(); told.clear(); closing = [...sockets].filter(s => s.readyState === 1); old.abort(); for (const s of sockets) try { s.close(); } catch { } sockets.clear(); }
/** true while a server has not answered the good-bye. A process that ends before that may cut the line instead (data it has not read yet), and the others see it as lost. */
export const networkClosing = () => (closing = closing.filter(s => s.readyState !== 3)).length > 0;
