import {displayUrl, displayError} from './network.js';
// Engine.Js: the page's own fonts. @font-face of its <style> sheets, FontFace and document.fonts, for the visible HTML
// (Engine.Js.Game ui.js) and Canvas 2D text (canvas2d.js). C# reads the files (WebFonts, DirectWrite): TTF, OTF, WOFF, WOFF2.
// A font is read when a character first needs it, and at once, where a browser shows another font until the file is there.
import {pageSheets} from './sheets.js';
import {resource} from './resources.js';

const TOKEN = Symbol(), RESERVED = new Set(['serif', 'sans-serif', 'monospace', 'cursive', 'fantasy', 'system-ui', 'math', 'emoji', 'ui-serif', 'ui-sans-serif', 'ui-monospace', 'ui-rounded']);
const unquote = s => { s = s.trim(); return /^(["']).*\1$/s.test(s) ? s.slice(1, -1).replace(/\\(.)/g, '$1') : s.replace(/\s+/g, ' '); };
// A comma separated list; commas in quotes and brackets are part of an item.
function items(s, separator = ',') {
  const out = []; let depth = 0, quote = '', from = 0;
  for (let k = 0; k < s.length; k++) {
    const c = s[k];
    if (quote) { if (c === '\\') k++; else if (c === quote) quote = ''; } else if (c === '"' || c === "'") quote = c;
    else if (c === '(') depth++; else if (c === ')') depth--; else if (c === separator && !depth) { out.push(s.slice(from, k).trim()); from = k + 1; }
  }
  out.push(s.slice(from).trim()); return out.filter(Boolean);
}
export const familiesOf = value => items(value).map(unquote);

const NUMBER = {normal: 400, bold: 700};
function weights(v) { // [least, most] of a descriptor
  const n = v.trim().toLowerCase().split(/\s+/).map(w => NUMBER[w] ?? (/^\d+(\.\d+)?$/.test(w) ? +w : NaN));
  if (v.trim().toLowerCase() === 'auto') return [400, 400];
  if (n.length > 2 || n.some(x => !(x >= 1 && x <= 1000))) return null;
  return n.length === 2 ? [Math.min(...n), Math.max(...n)] : [n[0], n[0]];
}
function ranges(v) {
  const out = [];
  for (const part of v.split(',')) {
    const m = /^\s*u\+([0-9a-f]*)(\?*)(?:-([0-9a-f]+))?\s*$/i.exec(part); if (!m || !m[1] && !m[2] || m[2] && m[3]) return null;
    const a = parseInt(m[1] + m[2].replace(/\?/g, '0'), 16), b = m[3] ? parseInt(m[3], 16) : parseInt(m[1] + m[2].replace(/\?/g, 'f'), 16);
    if (a > b || b > 0x10ffff) return null; out.push([a, b]);
  }
  return out;
}
const TECH = /^(woff2?|truetype|opentype)(-variations)?$/i;
function sources(v, base) {
  const out = [];
  for (const s of items(v)) {
    const u = /^url\(\s*("(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[^)]*)\s*\)\s*(.*)$/is.exec(s), l = /^local\((.*)\)$/is.exec(s);
    if (u) { const f = /format\(\s*["']?([\w-]+)/i.exec(u[2])?.[1]; try { out.push({url: new URL(unquote(u[1]), base), usable: !f || TECH.test(f), text: s}); } catch { out.push({usable: false, text: s}); } }
    else if (l) out.push({local: unquote(l[1]), usable: false, text: s}); else return null;
  }
  return out;
}

let base = 'file:///';
const say = (code, text) => console.error(code + ': ' + displayError(text));
const invalid = (name, v) => new DOMException(`Failed to set '${name}' on 'FontFace': '${v}' is not a valid value`, 'SyntaxError');

export class FontFace {
  constructor(family, source, descriptors = {}, css) {
    this._family = unquote(String(family)); this._css = css === TOKEN; this._status = 'unloaded'; this._id = null; this._d = {style: 'normal', weight: 'normal', stretch: 'normal', unicodeRange: 'U+0-10FFFF', variant: 'normal', featureSettings: 'normal', display: 'auto', ascentOverride: 'normal', descentOverride: 'normal', lineGapOverride: 'normal'};
    this.loaded = new Promise((yes, no) => { this._yes = () => yes(this); this._no = no; }); this.loaded.catch(() => { });
    this._weights = [400, 400]; this._ranges = []; this._sources = [];
    for (const k in this._d) if (descriptors[k] !== undefined) this._set(k, String(descriptors[k]));
    if (source instanceof ArrayBuffer || ArrayBuffer.isView(source)) this._take(source instanceof ArrayBuffer ? new Uint8Array(source) : new Uint8Array(source.buffer, source.byteOffset, source.byteLength), 'the ArrayBuffer');
    else { const s = sources(String(source), base); if (!s) this._fail(new DOMException("The source provided ('" + source + "') could not be parsed as a value list.", 'SyntaxError')); else this._sources = s; }
  }
  _set(k, v) {
    if (k === 'weight') { const w = weights(v); if (!w) throw invalid(k, v); this._weights = w; }
    if (k === 'unicodeRange') { const r = ranges(v); if (!r) throw invalid(k, v); this._ranges = /^\s*u\+0+-10ffff\s*$/i.test(v) ? [] : r; }
    this._d[k] = v; pageFonts.version++;
  }
  get family() { return this._family; }
  set family(v) { this._family = unquote(String(v)); pageFonts.version++; }
  get status() { return this._status; }
  _covers(c) { return !this._ranges.length || this._ranges.some(r => c >= r[0] && c <= r[1]); }
  _fail(error) { this._status = 'error'; pageFonts.version++; this._no(error); }
  _take(bytes, name) {
    const add = globalThis.__host.fontAdd, r = add ? add(new Uint8Array(bytes.buffer, bytes.byteOffset, bytes.byteLength)) : 'UNSUPPORTED: this host reads no fonts';
    if (/^\d+s?$/.test(r)) { this._id = parseInt(r); this._sized = r.endsWith('s'); this._status = 'loaded'; pageFonts.version++; this._yes(); return true; }
    if (r.startsWith('UNSUPPORTED')) pageFonts.refuse(r.slice(13)); else say('JS_FONT_INVALID', name + ' for the font "' + this._family + '" (' + r.replace(/^INVALID: /, '') + ')');
    return false;
  }
  // Reads the first source that can be used. A blob: URL has no reading at once: the font is there some frames later.
  _open() {
    if (this._status !== 'unloaded') return;
    this._status = 'loading';
    const error = () => this._fail(new DOMException('A network error occurred.', 'NetworkError'));
    const next = k => {
      for (; k < this._sources.length; k++) {
        const s = this._sources[k], name = s.url?.protocol === 'data:' ? 'a data: URL' : displayUrl(s.url?.href); if (!s.usable) continue;
        if (/^(blob|https?):$/.test(s.url.protocol)) { resource(s.url).then(r => { if (!this._take(r.bytes, name)) next(k + 1); }, () => next(k + 1)); return; }
        const bytes = read(s.url); if (bytes && this._take(bytes, name)) return;
      }
      const passed = this._sources.filter(s => !s.usable).map(s => displayUrl(s.url?.href ?? s.text).slice(0, 80));
      if (passed.length) say('JS_FONT_SOURCE_UNSUPPORTED', passed.join(', ') + ' for the font "' + this._family + '" (url() of a TTF, OTF, WOFF or WOFF2 file is read)');
      error();
    };
    next(0);
  }
  load() { this._open(); return this.loaded; }
}
for (const k of ['style', 'weight', 'stretch', 'unicodeRange', 'variant', 'featureSettings', 'display', 'ascentOverride', 'descentOverride', 'lineGapOverride'])
  Object.defineProperty(FontFace.prototype, k, {get() { return this._d[k]; }, set(v) { this._set(k, String(v)); }, enumerable: true, configurable: true});

function read(url) {
  if (url.protocol === 'data:') {
    const m = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href); if (!m) return null;
    const raw = m[3].replace(/%([0-9a-f]{2})/gi, (_, h) => String.fromCharCode(parseInt(h, 16)));
    return m[2] ? Uint8Array.from(atob(raw), c => c.charCodeAt(0)) : Uint8Array.from(raw, c => c.charCodeAt(0));
  }
  if (url.protocol !== 'file:' || url.host) { say('JS_FETCH_NETWORK', displayUrl(url) + ' (a font; file:, data:, blob:, http: and https: are read)'); return null; }
  const file = new URL(url); file.search = file.hash = '';
  try { return process.getBuiltinModule('node:fs').readFileSync(process.getBuiltinModule('node:url').fileURLToPath(file)); }
  catch { say('JS_FETCH_NOT_FOUND', displayUrl(url) + ' (a font)'); return null; }
}

// The fonts of one family list, weight and slant, in the order a character tries them.
class Stack {
  constructor(parts) { this.parts = parts; this.number = 0; this.waiting = parts.filter(p => p.face._status === 'unloaded'); this.need(' '); }
  // Reads the fonts whose unicode-range has a character of t.
  need(t) {
    if (!this.waiting.length) return;
    this.waiting = this.waiting.filter(p => { if (p.face._ranges.length) { let hit = false; for (const c of t) if (p.face._covers(c.codePointAt(0))) { hit = true; break; } if (!hit) return true; } p.face._open(); return false; });
  }
  get ready() { return this.parts.filter(p => p.face._id !== null); }
  // The number C# knows the loaded ones by; 0: none is there.
  list(t) {
    this.need(t); const l = this.ready; if (l.length !== this.count) { this.count = l.length; this.number = l.length ? globalThis.__host.fontList(l.map(p => p.look + '/' + p.face._ranges.map(r => r[0] + '-' + r[1]).join(',')).join(';')) : 0; }
    return this.number;
  }
}

const slant = v => /^italic/i.test(v) ? 'italic' : /^oblique/i.test(v) ? 'oblique' : 'normal';
// CSS Fonts 4, 5.2: the nearest slant, then the nearest weight.
function nearest(faces, weight, style) {
  for (const s of style === 'normal' ? ['normal', 'oblique', 'italic'] : style === 'oblique' ? ['oblique', 'italic', 'normal'] : ['italic', 'oblique', 'normal']) { const l = faces.filter(f => slant(f._d.style) === s); if (l.length) { faces = l; break; } }
  const far = ([a, b]) => {
    if (weight >= a && weight <= b) return 0;
    if (weight >= 400 && weight <= 500) return a > weight && a <= 500 ? a - weight : b < weight ? 1000 + weight - b : 3000 + a;
    return weight < 400 ? b < weight ? weight - b : 2000 + a : a > weight ? a - weight : 2000 + weight - b;
  };
  const best = Math.min(...faces.map(f => far(f._weights))); return faces.filter(f => far(f._weights) === best);
}

const listeners = new Map();
class FontFaceSet {
  constructor() { this.version = 0; this._made = new Set(); this._sheet = []; this._sheets = null; this._text = ''; this._stacks = new Map(); this._refused = false; this.onloading = this.onloadingdone = this.onloadingerror = null; }
  _all() { this.sync(); return [...this._sheet, ...this._made]; }
  // The @font-face rules of the page's sheets (sheets.js), read again when their text changed.
  sync() {
    const doc = globalThis.document; if (!doc?.documentElement?._walk) return; const sheets = pageSheets(doc); if (sheets === this._sheets) return; this._sheets = sheets;
    let text = ''; for (const {text: t} of sheets) if (/@font-face/i.test(t)) text += t + '\n';
    if (text === this._text) return; this._text = text; this.version++;
    const old = new Map(this._sheet.map(f => [f._rule, f])); this._sheet = [];
    text = text.replace(/("(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')|\/\*[\s\S]*?\*\//g, (m, string) => string ?? '');
    for (const m of text.matchAll(/@font-face\s*\{((?:"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[^}"'])*)\}/gi)) {
      if (old.has(m[1])) { this._sheet.push(old.get(m[1])); continue; }
      const d = {}; for (const part of items(m[1], ';')) { const c = part.indexOf(':'); if (c > 0) d[part.slice(0, c).trim().toLowerCase()] = part.slice(c + 1).trim(); }
      if (!d['font-family'] || !d.src || !sources(d.src, base)) { say('JS_FONT_FACE_INVALID', '@font-face {' + m[1].trim().slice(0, 120) + '} (font-family and src are needed)'); continue; }
      const own = {style: d['font-style'], stretch: d['font-stretch'], display: d['font-display']};
      if (d['font-weight'] && weights(d['font-weight'])) own.weight = d['font-weight']; if (d['unicode-range'] && ranges(d['unicode-range'])) own.unicodeRange = d['unicode-range'];
      const f = new FontFace(d['font-family'], d.src, own, TOKEN); f._rule = m[1]; this._sheet.push(f);
      for (const p of ['size-adjust', 'ascent-override', 'descent-override', 'line-gap-override', 'font-feature-settings', 'font-variation-settings']) if (d[p] && !/^(normal|100%)$/.test(d[p])) doc._notes?.add('JS_UI_CSS_UNSUPPORTED: @font-face ' + p);
    }
  }
  // Said once: the engine's own font is used.
  refuse(why) { if (!this._refused) { this._refused = true; say('JS_FONT_UNSUPPORTED', why + ' (the engine\'s font is used)'); } }
  get used() { return this._sheet.length + this._made.size > 0; }
  // The page's fonts for a family list, or null. The list ends at the first family that is not the page's: known(name) says whether
  // the system has it (such text is in the font the caller uses without the page's).
  stack(families, weight, style, known) {
    if (!this.used) return null;
    if (this._at !== this.version) { this._stacks.clear(); this._at = this.version; }
    const key = weight + '|' + style + '|' + families; let s = this._stacks.get(key); if (s !== undefined) return s;
    const parts = [], all = [...this._sheet, ...this._made];
    for (const name of typeof families === 'string' ? familiesOf(families) : families) {
      const n = name.toLowerCase(), own = all.filter(f => f._family.toLowerCase() === n && f._status !== 'error');
      if (!own.length) { if (RESERVED.has(n) || known(name)) break; continue; }
      // Of rules for the same characters the last one counts. Bold and slant are simulated where the font has none, as in Chrome.
      for (const face of nearest(own, weight, slant(style)).reverse())
        parts.push({face, get look() { return this.face._id + '/' + Math.max(face._weights[0], Math.min(face._weights[1], weight)) + '/' + ((weight >= 600 && face._weights[1] < 600 ? 1 : 0) + (slant(style) !== 'normal' && slant(face._d.style) === 'normal' ? 2 : 0)); }});
    }
    s = parts.length ? new Stack(parts) : null;
    if (parts.some(p => p.face._status === 'error')) return this.stack(families, weight, style, known); // could not be read: without it
    if (this._at !== this.version) { this._stacks.clear(); this._at = this.version; } // the first font was read just now
    this._stacks.set(key, s); return s;
  }
  add(f) { if (!(f instanceof FontFace)) throw TypeError("Failed to execute 'add' on 'FontFaceSet': parameter 1 is not of type 'FontFace'."); if (f._css) throw new DOMException('Cannot add a CSS-connected FontFace.', 'InvalidModificationError'); if (!this._made.has(f)) { this._made.add(f); this.version++; } return this; }
  delete(f) { const had = this._made.delete(f); if (had) this.version++; return had; }
  clear() { this._made.clear(); this.version++; }
  has(f) { return this._all().includes(f); }
  get size() { return this._all().length; }
  forEach(fn, self) { for (const f of this._all()) fn.call(self, f, f, this); }
  values() { return this._all()[Symbol.iterator](); } keys() { return this.values(); } entries() { return this._all().map(f => [f, f])[Symbol.iterator](); }
  [Symbol.iterator]() { return this.values(); }
  get status() { return this._all().some(f => f._status === 'loading') ? 'loading' : 'loaded'; }
  get ready() { return Promise.allSettled(this._all().filter(f => f._status === 'loading').map(f => f.loaded)).then(() => this); }
  _named(font) {
    const m = /^(.*?)(?:[\d.]+(?:px|pt|em|rem|%|vw|vh))(?:\s*\/\s*\S+)?\s+(.+)$/is.exec(String(font).trim()); if (!m) throw new DOMException("Could not resolve '" + font + "' as a font.", 'SyntaxError');
    let weight = 400, style = 'normal'; for (const w of m[1].toLowerCase().split(/\s+/)) { if (w === 'italic' || w === 'oblique') style = w; else if (w in NUMBER) weight = w === 'normal' ? weight : NUMBER[w]; else if (/^\d+$/.test(w)) weight = +w; }
    const all = this._all(); return familiesOf(m[2]).flatMap(n => { const own = all.filter(f => f._family.toLowerCase() === n.toLowerCase()); return own.length ? nearest(own, weight, style) : []; });
  }
  async load(font, text = ' ') {
    const l = this._named(font).filter(f => [...String(text)].some(c => f._covers(c.codePointAt(0)))); if (!l.length) return [];
    const news = l.some(f => f._status === 'unloaded'); if (news) this._tell('loading', l);
    try { await Promise.all(l.map(f => f.load())); return l; }
    finally { if (news) { const bad = l.filter(f => f._status === 'error'); this._tell('loadingdone', l.filter(f => f._status === 'loaded')); if (bad.length) this._tell('loadingerror', bad); } }
  }
  check(font, text = ' ') { return this._named(font).filter(f => [...String(text)].some(c => f._covers(c.codePointAt(0)))).every(f => f._status === 'loaded'); }
  addEventListener(type, fn, o) { let l = listeners.get(type); if (!l) listeners.set(type, l = new Map()); l.set(fn, !!o?.once); }
  removeEventListener(type, fn) { listeners.get(type)?.delete(fn); }
  _tell(type, fontfaces) {
    const e = Object.assign(new Event(type), {fontfaces}); for (const fn of [this['on' + type], ...(listeners.get(type)?.keys() ?? [])]) { if (!fn) continue; if (listeners.get(type)?.get(fn)) listeners.get(type).delete(fn); try { (fn.handleEvent ?? fn).call(fn.handleEvent ? fn : this, e); } catch (x) { if (globalThis.__pageError) globalThis.__pageError(x); else throw x; } }
  }
}
export const pageFonts = new FontFaceSet();
// A new page starts without the fonts, listeners and handlers of the page before it.
export function installFonts(document, url) {
  base = url; listeners.clear(); const v = pageFonts.version + 1; Object.assign(pageFonts, new FontFaceSet(), {version: v});
  document.fonts = pageFonts; globalThis.FontFace = FontFace; globalThis.FontFaceSet = FontFaceSet;
}
