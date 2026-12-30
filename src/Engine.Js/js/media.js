import {displayUrl, displayError} from './network.js';
// <video> and <audio> as in a browser: the page's view of each element. The file is read in C# (globalThis.__media: Engine.Js.Game's MediaHost, one reading
// thread per element; Windows Media Foundation). Once a frame, before the frame's requestAnimationFrame callbacks, each element that loads, plays or seeks
// is asked for its time and its picture, and its events and requestVideoFrameCallback callbacks run. A <video> is a texImage2D / drawImage /
// createImageBitmap source and is drawn in the page (ui.js); its sound goes to the speakers, or through createMediaElementSource (audio.js).
// Differences from a browser: spec/js-backend-browser-surface-v1.md (Video and audio elements).
import {resource} from './resources.js';

const E = {stage: 0, width: 1, height: 2, buffer: 3, video: 4, audio: 5, seeking: 6, ended: 7, waiting: 8, duration: 9, position: 10, pictureTime: 11, pictures: 12};
const busy = new Set(), told = new Set();
const say = (code, text) => { if (!told.has(code + text)) { told.add(code + text); console.warn(code + ': ' + text); } };
const missing = (name, what) => { throw Object.assign(Error(`JS_MEDIA_UNSUPPORTED_${name}: ${what} is not in the Engine.Js browser surface`), {name: 'NotSupportedError'}); };
let clock = 0, live = false, ticked = 0, pump = null;
const freed = new FinalizationRegistry(id => globalThis.__media?.free(id));

export class TimeRanges {
  #r; constructor(r = []) { this.#r = r; }
  get length() { return this.#r.length; }
  #at(i, k) { if (!(i >= 0 && i < this.#r.length)) throw new DOMException(`the index ${i} is out of range`, 'IndexSizeError'); return this.#r[i][k]; }
  start(i) { return this.#at(i, 0); } end(i) { return this.#at(i, 1); }
}
export class MediaError { constructor(code, message) { this.code = code; this.message = message; } }
Object.assign(MediaError, {MEDIA_ERR_ABORTED: 1, MEDIA_ERR_NETWORK: 2, MEDIA_ERR_DECODE: 3, MEDIA_ERR_SRC_NOT_SUPPORTED: 4});
const CONSTANTS = {NETWORK_EMPTY: 0, NETWORK_IDLE: 1, NETWORK_LOADING: 2, NETWORK_NO_SOURCE: 3, HAVE_NOTHING: 0, HAVE_METADATA: 1, HAVE_CURRENT_DATA: 2, HAVE_FUTURE_DATA: 3, HAVE_ENOUGH_DATA: 4};

// What Windows reads: H.264 and AAC / MP3 always; HEVC, VP9 and AV1 with Windows' own extensions (so 'maybe').
const BOXES = {'video/mp4': 1, 'audio/mp4': 1, 'audio/x-m4a': 1, 'video/webm': 2, 'audio/webm': 2, 'audio/mpeg': 3, 'audio/mp3': 3, 'audio/wav': 4, 'audio/x-wav': 4, 'audio/wave': 4, 'audio/ogg': 5, 'audio/aac': 3, 'video/quicktime': 1};
function canPlay(type) {
  const [name, ...rest] = String(type).toLowerCase().split(';').map(v => v.trim()), box = BOXES[name]; if (!box) return '';
  const codecs = /codecs\s*=\s*"?([^"]*)"?/.exec(rest.join(';'))?.[1]; if (!codecs) return name === 'audio/mpeg' || name === 'audio/mp3' ? 'probably' : 'maybe';
  let sure = true;
  for (const c of codecs.split(',').map(v => v.trim())) {
    if (/^(avc1|avc3|mp4a\.40|mp3|mp4a\.6b)/.test(c) && box !== 2 && box < 4 || c === '1' && box === 4 || c === 'vorbis' && box === 5) continue;
    if (/^(hvc1|hev1|av01|vp09)/.test(c) && box === 1 || /^(vp8|vp9|vp09|av01|av1|opus|vorbis)/.test(c) && box === 2) { sure = false; continue; }
    return '';
  }
  return sure ? 'probably' : 'maybe';
}

export function mediaElements(Element) {
  class HTMLMediaElement extends Element {
    constructor(doc, tag) {
      super(doc, tag);
      Object.assign(this, {_id: 0, _out: null, _gen: 0, _network: 0, _ready: 0, _src: '', _paused: true, _seeking: false, _ended: false, _time: 0, _duration: NaN, _error: null, _volume: 1, _muted: null, _rate: 1, _defaultRate: 1,
        _events: [], _waiters: [], _auto: true, _start: null, _told: 0, _stuck: 0, _views: [], _calls: new Map(), _call: 0, _count: 0, _node: null, _poster: null, _posting: true, _placed: false, _played: [], _held: false, _select: false});
      this.crossOrigin = null;
    }
    // ---------- the address ----------
    get src() { const v = this.getAttribute('src'); if (v == null) return ''; try { return new URL(v, this.ownerDocument._baseUrl).href; } catch { return v; } }
    set src(v) { this.setAttribute('src', v); }
    get currentSrc() { return this._src; }
    get srcObject() { return null; } set srcObject(v) { if (v != null) missing('srcObject', 'srcObject (a MediaStream or MediaSource as the source)'); }
    setAttribute(n, v) {
      super.setAttribute(n, v); const k = String(n).toLowerCase();
      if (k === 'src') this.load(); else if (k === 'poster') this._setPoster(v); else if (k === 'muted' && this._muted == null) this._sound();
      else if (k === 'autoplay' && this._held) this.load();
    }
    insertBefore(...a) { const r = super.insertBefore(...a); this._sourced(); return r; }
    _replaceAll(nodes) { super._replaceAll(nodes); this._sourced(); }
    _sourced() { if (!this._network && !this._select && !this.hasAttribute('src') && this.childNodes.some(c => c.localName === 'source')) this.load(); }
    _moved() { if (!this.ownerDocument._inert && (this.hasAttribute('src') || this.childNodes.some(c => c.localName === 'source'))) this.load(); const p = this.getAttribute('poster'); if (p != null) this._setPoster(p); }
    _setPoster() { }
    load() {
      if (this.ownerDocument._inert) return;
      const gen = ++this._gen; if (this._id) __media.unload(this._id); this._fail('AbortError', 'The play() request was interrupted by a new load request.');
      this._events.length = 0; if (this._network) { if (this._network < 3) this._say('abort'); this._say('emptied'); this._paused = true; }
      Object.assign(this, {_ready: 0, _seeking: false, _ended: false, _time: 0, _duration: NaN, _error: null, _start: null, _views: [], _count: 0, _posting: true, _played: [], _auto: true, _held: false, _network: 3, _pw: 0, _ph: 0, _rate: this._defaultRate});
      if (this._out) this._out.fill(0); if (!this._select) { this._select = true; queueMicrotask(() => { this._select = false; this._begin(this._gen); }); }
    }
    async _begin(gen) {
      const own = this.getAttribute('src'), list = own != null ? [[own, null]] : this.childNodes.filter(c => c.localName === 'source').map(c => [c.getAttribute('src') ?? '', c]);
      if (!list.length) { this._network = 0; return; }
      if (this.getAttribute('preload') === 'none' && !this.hasAttribute('autoplay') && this._paused) { this._held = true; this._network = 1; return; }
      this._held = false; this._network = 2; this._say('loadstart'); busy.add(this); wake();
      let why = 'no source';
      for (const [v, el] of list) {
        try {
          if (el && el.getAttribute('type') && !canPlay(el.getAttribute('type'))) throw Error('the type ' + el.getAttribute('type') + ' is not played');
          if (!v) throw Error('the address is empty');
          const url = new URL(v, this.ownerDocument._baseUrl); this._src = url.href; await this._open(url, gen); if (gen !== this._gen) return;
          return;
        } catch (e) { if (gen !== this._gen) return; why = displayError(e.message || e); console.error('JS_MEDIA_LOAD_FAILED: ' + displayUrl(this._src || v) + ': ' + why); if (el) el.dispatchEvent(d => d.makeEvent('error', {bubbles: false, cancelable: false})); }
      }
      this._network = 3; this._error = own != null ? new MediaError(4, why) : null; if (own != null) this._say('error'); this._fail('NotSupportedError', 'Failed to load because no supported source was found.');
    }
    // Resolves when the file is open (stage 1), rejects when it cannot be.
    _prepare() {
      const M = globalThis.__media; if (!M) missing('host', '<' + this.localName + '> in this host');
      if (!this._id) { this._id = M.make(); this._out = new Float64Array(13); freed.register(this, this._id); } return M;
    }
    async _open(url, gen) {
      const M = this._prepare();
      if (url.protocol === 'file:' && !url.host) {
        const file = process.getBuiltinModule('node:url').fileURLToPath(Object.assign(new URL(url), {search: '', hash: ''}));
        try { await process.getBuiltinModule('node:fs').promises.access(file); } catch { throw Error('JS_FETCH_NOT_FOUND'); }
        if (gen !== this._gen) return; M.load(this._id, file);
      } else {
        const {bytes, type} = await resource(url); if (gen !== this._gen) return;
        M.load(this._id, null, new Uint8Array(bytes.buffer, bytes.byteOffset, bytes.byteLength), type.split(';')[0]);
      }
      this._volumeToHost(); busy.add(this); wake();
      return new Promise((ok, no) => { this._opened = [ok, no]; });
    }
    canPlayType(t) { return canPlay(t); }
    // ---------- playing ----------
    get paused() { return this._paused; } get ended() { return this._ended; } get seeking() { return this._seeking; } get error() { return this._error; }
    get readyState() { return this._ready; } get networkState() { return this._network; } get duration() { return this._duration; }
    get currentTime() { return this._start ?? this._time; }
    set currentTime(v) {
      v = Number(v); if (!Number.isFinite(v)) throw new TypeError('currentTime: the value is not a finite number');
      if (!this._ready) { this._start = Math.max(0, v); return; }
      this._seek(v);
    }
    fastSeek(v) { this.currentTime = v; }
    _seek(v) {
      this._time = Math.min(Math.max(0, v), this._duration); this._seeking = true; this._ended = false; this._posting = false; this._ready = Math.min(this._ready, 1); this._say('seeking'); if (!this._paused) this._say('waiting'); __media.seek(this._id, this._time); busy.add(this); wake();
    }
    play() {
      if (this._error?.code === 4) return Promise.reject(new DOMException('The element has no supported sources.', 'NotSupportedError'));
      this._auto = false; if (this._network === 0 && !this._select || this._held) { const p = this._paused; this._paused = false; const t = this._start; this.load(); this._start = t; this._auto = false; this._paused = p; }
      if (this._ended) this._seek(0);
      const promise = new Promise((ok, no) => this._waiters.push([ok, no])); promise.catch(() => { });
      if (this._paused) { this._paused = false; this._posting = false; this._say('play'); if (this._ready >= 3) this._say('playing'); else this._say('waiting'); this._run(); }
      if (this._ready >= 3) this._events.push(() => this._settle()); busy.add(this); wake(); return promise;
    }
    pause() {
      this._auto = false; if (this._held) { this._held = false; this.load(); } if (this._paused) return;
      this._paused = true; if (this._id) __media.play(this._id, false); this._say('timeupdate'); this._say('pause'); this._fail('AbortError', 'The play() request was interrupted by a call to pause().'); busy.add(this); wake();
    }
    _run() { if (!this._id || !this._ready) return; this._sound(); __media.play(this._id, !this._paused); }
    _settle() { for (const [ok] of this._waiters.splice(0)) ok(); }
    _fail(name, text) { for (const [, no] of this._waiters.splice(0)) no(new DOMException(text, name)); }
    // ---------- sound ----------
    get volume() { return this._volume; }
    set volume(v) { v = Number(v); if (!Number.isFinite(v)) throw new TypeError('volume: the value is not a finite number'); if (v < 0 || v > 1) throw new DOMException(`The volume provided (${v}) is outside the range [0, 1].`, 'IndexSizeError'); if (v !== this._volume) { this._volume = v; this._sound(); this._say('volumechange'); } }
    get muted() { return this._muted ?? this.hasAttribute('muted'); } set muted(v) { v = !!v; if (v === this.muted) { this._muted = v; return; } this._muted = v; this._sound(); this._say('volumechange'); }
    get playbackRate() { return this._rate; }
    set playbackRate(v) { v = Number(v); if (!Number.isFinite(v)) throw new TypeError('playbackRate: the value is not a finite number'); if (v !== 0 && (v < .0625 || v > 16)) throw new DOMException(`The provided playback rate (${v}) is not in the supported playback range.`, 'NotSupportedError'); if (v !== this._rate) { this._rate = v; this._sound(); this._say('ratechange'); } }
    get defaultPlaybackRate() { return this._defaultRate; } set defaultPlaybackRate(v) { if (v !== this._defaultRate) { this._defaultRate = Number(v); this._say('ratechange'); } }
    get preservesPitch() { return false; } set preservesPitch(v) { if (v) say('JS_MEDIA_PITCH', 'preservesPitch: the pitch follows playbackRate here'); }
    _volumeToHost() { if (this._id) __media.sound(this._id, this.muted ? 0 : this._volume, this._rate); }
    // The speakers are opened by the first sound that can be heard; an element whose sound a page's graph takes plays there.
    _sound() {
      this._volumeToHost(); if (this._rate !== 1 && this._out?.[E.audio] && !this.muted) say('JS_MEDIA_PITCH', 'playbackRate changes the pitch of the sound too (a browser keeps it)');
      if (!this._node && this._ready && this._out[E.audio] && !this._paused && !this.muted && this._volume > 0) this._node = globalThis.__mediaAudio?.speakers(this);
    }
    // ---------- state ----------
    get buffered() { return new TimeRanges(this._ready ? [[0, this._duration]] : []); } get seekable() { return this.buffered; }
    get played() { return new TimeRanges(this._played.map(r => [...r])); }
    _mark(from, to) {
      if (!(to > from)) return; const r = [...this._played, [from, to]].sort((a, b) => a[0] - b[0]), out = [];
      for (const q of r) { const l = out.at(-1); if (l && q[0] <= l[1] + 1e-6) l[1] = Math.max(l[1], q[1]); else out.push([...q]); } this._played = out;
    }
    get textTracks() { return []; }
    captureStream() { missing('captureStream', 'captureStream()'); }
    _say(type) { this._events.push(type); if (this._events.length === 1) { busy.add(this); wake(); } }
    // One after the other; what waits for one of them (await) goes on before the next, as between a browser's tasks.
    async _flush() {
      if (this._telling) return; this._telling = true;
      while (this._events.length) {
        const e = this._events.shift(); if (typeof e === 'function') e(); else { if (e === 'timeupdate') this._told = clock; this.dispatchEvent(d => d.makeEvent(e, {bubbles: false, cancelable: false})); }
        for (let k = 0; k < 8; k++) await null;
      }
      this._telling = false;
    }
    // Once a frame. Returns whether the element still needs it.
    _tick(now) {
      const gen = this._gen, o = this._out;
      if (o && this._network === 2 | this._ready > 0 | !!this._opened) {
        __media.tick(this._id, now, o);
        if (this._opened && o[E.stage]) {
          const [ok, no] = this._opened; this._opened = null; const m = __media.message(this._id);
          if (o[E.stage] === 2) no(Error(m)); else { if (m) say('JS_MEDIA_PARTLY', displayUrl(this._src) + ': ' + displayError(m)); ok(); this._loaded(); }
        } else if (o[E.stage] === 2 && !this._error) {
          this._error = new MediaError(3, __media.message(this._id)); this._network = 1; this._ready = 0; console.error('JS_MEDIA_DECODE_FAILED: ' + displayUrl(this._src) + ': ' + displayError(this._error.message)); this._say('error'); this._fail('AbortError', 'The media could not be decoded.');
        }
        if (o[E.stage] === 1 && this._ready) this._follow(now);
      }
      this._flush(); if (gen !== this._gen) return true;
      if (this._calls.size && o && o[E.pictures] > this._count) {
        const list = [...this._calls.values()]; this._calls.clear(); const info = {presentationTime: now, expectedDisplayTime: now, width: this._pw, height: this._ph, mediaTime: o[E.pictureTime], presentedFrames: o[E.pictures], processingDuration: 0};
        for (const f of list) try { f.call(this, now, info); } catch (e) { if (globalThis.__pageError) globalThis.__pageError(e); else throw e; }
      }
      if (o) this._count = o[E.pictures];
      const here = this.isConnected; if (this._placed && !here && !this._paused) this.pause(); this._placed = here;
      return this._events.length > 0 || this._telling || !!this._opened || this._seeking || this._network === 2 && !this._ready || this._ready > 0 && !this._paused;
    }
    _loaded() {
      const o = this._out; this._network = 1; this._ready = 4; this._pw = o[E.width]; this._ph = o[E.height]; this._duration = o[E.duration];
      this._say('durationchange'); if (this.localName === 'video' && this._pw) this._say('resize'); this._say('loadedmetadata'); this._say('loadeddata'); this._say('canplay'); this._say('canplaythrough');
      const s = this._start; this._start = null; if (s) this._seek(s);
      if (this._auto && this._paused && this.hasAttribute('autoplay')) { this._paused = false; this._posting = false; this._say('play'); this._say('playing'); } else if (!this._paused) this._say('playing');
      if (!this._paused) { this._run(); this._events.push(() => this._settle()); }
    }
    _follow(now) {
      const o = this._out;
      if (o[E.duration] !== this._duration) { this._duration = o[E.duration]; this._say('durationchange'); }
      if (this._seeking) {
        if (o[E.seeking]) return; this._seeking = false; this._time = o[E.position]; this._ready = 4; this._say('timeupdate'); this._say('seeked'); this._say('canplay'); if (!this._paused) this._say('playing'); this._say('canplaythrough'); this._events.push(() => this._settle()); return;
      }
      if (this._paused) return;
      this._mark(this._time, o[E.position]); this._time = o[E.position];
      if (o[E.waiting]) { if (++this._stuck === 6) { this._ready = 2; this._say('waiting'); } } else { if (this._stuck >= 6) { this._ready = 4; this._say('playing'); } this._stuck = 0; }
      if (o[E.ended]) {
        if (this.hasAttribute('loop')) { this._seek(0); return; }
        this._ended = true; this._paused = true; __media.play(this._id, false); this._say('timeupdate'); this._say('pause'); this._say('ended');
      } else if (now - this._told >= 250) { this._told = now; this._say('timeupdate'); }
    }
    _view(buffer) { return this._views[buffer] ??= new Uint8Array(__media.pixels(this._id, buffer)); }
  }
  for (const [k, value] of Object.entries(CONSTANTS)) for (const at of [HTMLMediaElement, HTMLMediaElement.prototype]) Object.defineProperty(at, k, {value, enumerable: true});
  const text = (C, p, a = p.toLowerCase()) => Object.defineProperty(C.prototype, p, {get() { return this.getAttribute(a) ?? ''; }, set(v) { this.setAttribute(a, String(v)); }, enumerable: true, configurable: true});
  const flag = (C, p, a = p.toLowerCase()) => Object.defineProperty(C.prototype, p, {get() { return this.hasAttribute(a); }, set(v) { v ? this.setAttribute(a, '') : this.removeAttribute(a); }, enumerable: true, configurable: true});
  for (const p of ['autoplay', 'loop', 'controls']) flag(HTMLMediaElement, p); flag(HTMLMediaElement, 'defaultMuted', 'muted');
  Object.defineProperty(HTMLMediaElement.prototype, 'preload', {get() { const v = this.getAttribute('preload'); return v === '' ? 'auto' : ['none', 'metadata', 'auto'].includes(v) ? v : 'metadata'; }, set(v) { this.setAttribute('preload', String(v)); }, enumerable: true, configurable: true});

  class HTMLVideoElement extends HTMLMediaElement {
    get videoWidth() { return this._ready ? this._pw : 0; } get videoHeight() { return this._ready ? this._ph : 0; }
    get width() { return parseInt(this.getAttribute('width')) || 0; } set width(v) { this.setAttribute('width', v); }
    get height() { return parseInt(this.getAttribute('height')) || 0; } set height(v) { this.setAttribute('height', v); }
    requestVideoFrameCallback(f) { if (typeof f !== 'function') throw new TypeError('requestVideoFrameCallback: not a function'); this._calls.set(++this._call, f); return this._call; }
    cancelVideoFrameCallback(id) { this._calls.delete(id); }
    getVideoPlaybackQuality() { return {creationTime: clock, totalVideoFrames: this._count, droppedVideoFrames: 0, corruptedVideoFrames: 0}; }
    requestPictureInPicture() { missing('pictureInPicture', 'requestPictureInPicture()'); }
    _setPoster(v) { if (this.ownerDocument._inert) return; this._poster = v ? this.ownerDocument.createElement('img') : null; if (v) this._poster.src = v; }
    // The picture shown now, RGBA8, top row first (null before the first one).
    get _shown() { return this._out && this._out[E.stage] === 1 && this._out[E.buffer] >= 0 && this._pw ? this._out[E.buffer] : -1; }
    __pixels() { const b = this._shown; if (b < 0) throw new DOMException('the <video> has no picture yet (' + displayUrl(this._src || 'no source') + ')', 'InvalidStateError'); return this._view(b); }
    // For ui.js: what the box shows (an <img>-like: the poster until it plays, then the picture) and the size it has of itself.
    _face() {
      const p = this._poster; if (p && this._posting && p.complete && p.naturalWidth) return p; if (this._shown < 0) return null;
      const f = this._own ??= new Face(this); f._gen = this._gen + ':' + this._out[E.pictures]; return f;
    }
    _natural() { const p = this._poster; return this._ready && this._pw ? [this._pw, this._ph] : p?.complete && p.naturalWidth ? [p.naturalWidth, p.naturalHeight] : [300, 150]; }
  }
  class Face {
    #v; constructor(v) { this.#v = v; } complete = true; film = true; isConnected = false; _gen = '';
    get naturalWidth() { return this.#v._pw; } get naturalHeight() { return this.#v._ph; } __pixels() { return this.#v.__pixels(); } __uploaded() { }
  }
  text(HTMLVideoElement, 'poster'); flag(HTMLVideoElement, 'playsInline');
  class HTMLAudioElement extends HTMLMediaElement { }
  class Source extends Element { }
  text(Source, 'src'); text(Source, 'type'); text(Source, 'media');
  return {HTMLMediaElement, HTMLVideoElement, HTMLAudioElement, HTMLSourceElement: Source};
}

function run(now) {
  clock = now; ticked = performance.now();
  for (const m of [...busy]) if (!m._tick(now)) busy.delete(m);
}
/** The page's frame (page.js), before its animation callbacks. */
export function mediaFrame(now) { live = true; if (busy.size) run(now); }
// A page may wait for a film before its first frame, and a hidden window may have no frames: then a timer does the same.
function wake() {
  if (pump || !globalThis.__media) return;
  pump = setTimeout(() => { pump = null; if (!busy.size) return; const real = !live || !globalThis.__media.stepped; if (real && performance.now() - ticked > 100 || !live) run(globalThis.__media.stepped ? clock : performance.now()); wake(); }, live ? 50 : 4);
}
