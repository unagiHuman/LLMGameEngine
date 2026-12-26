// A game in several languages: the texts in one table, the player's language found, changed while the game runs, and texts that do not fit found.
//
//   import {Language} from '../js/engine/language.js';
//   const language = new Language({
//     en: {start: 'Start', found: {one: '{n} shell', other: '{n} shells'}},
//     ja: {start: 'はじめる', found: '貝 {n} 個'},
//   }), t = language.t;
//   button.textContent = t('start');  label.textContent = t('found', {n: 3});   // or <button data-text="start"> in the HTML
//   language.put(label, 'found', {n: 3});                                       // stays right when the language changes
//   language.use('ja');                                                         // remembered for the next start
//
// `engine languages` shows the game in each of them and names the texts that do not fit. The same steps run in a browser. Docs: spec/js-language-v1.md.

const PLURALS = new Set(['zero', 'one', 'two', 'few', 'many', 'other']), BACKWARDS = new Set(['Arab', 'Hebr', 'Syrc', 'Thaa', 'Nkoo', 'Adlm', 'Rohg']);
const plain = v => v !== null && typeof v === 'object' && !Array.isArray(v);
const isPlural = v => plain(v) && 'other' in v && Object.keys(v).every(k => PLURALS.has(k));
const localeOf = code => { try { return new Intl.Locale(String(code).replace(/_/g, '-')).maximize(); } catch { return null; } };
const NAMES = /\{\s*([\w$.]+)\s*\}/g, namesIn = v => new Set((typeof v === 'string' ? [v] : isPlural(v) ? Object.values(v) : []).flatMap(s => [...String(s).matchAll(NAMES)].map(m => m[1])));

/** The one of the languages `have` that is nearest to what the player `wants` (in order), or null. zh-TW finds zh-Hant, pt-BR finds pt, en-GB finds en-US. */
export function nearest(wants, have) {
  const all = have.map(code => ({code, l: localeOf(code)}));
  for (const w of wants) {
    const l = localeOf(w); if (!l) continue; const same = all.filter(h => h.l?.language === l.language);
    const hit = all.find(h => h.code.toLowerCase() === String(w).replace(/_/g, '-').toLowerCase()) ?? same.find(h => h.l.script === l.script && h.l.region === l.region) ?? same.find(h => h.l.script === l.script) ?? same[0]; if (hit) return hit.code;
  }
  return null;
}

export class Language {
  /**
   * texts: {en: {...}, ja: {...}}: per language its texts, also in groups (t('menu.start')). A text is a string with {name} places, {one, other, ...} by the
   * number n or count, a function (its arguments are those of t after the key), or anything else, which is given back as it is.
   * options: language: this one, whatever the player has; name: of the game, for what is remembered (default: one for the page); storage.
   */
  constructor(texts, {language = null, name = '', storage = globalThis.localStorage} = {}) {
    this.codes = Object.keys(texts ?? {}); if (!this.codes.length || !this.codes.every(c => plain(texts[c]))) throw Error('LANGUAGE_TEXTS: {en: {start: \'Start\'}, ja: {start: \'はじめる\'}} is wanted');
    const wrong = this.codes.filter(c => !localeOf(c)); if (wrong.length) throw Error(`LANGUAGE_CODE: ${wrong.join(', ')}: codes as en, ja, pt-BR, zh-Hans are wanted`);
    this.texts = texts; this._storage = storage; this._key = (name ? name + '/' : '') + 'language'; this._places = new Map(); this._called = new Set(); this._said = new Set(); this.t = this.t.bind(this);
    const query = new URLSearchParams(globalThis.location?.search ?? ''), kept = () => { try { return storage?.getItem(this._key); } catch { return null; } };
    this.current = nearest([language, query.get('lang'), kept(), ...(globalThis.navigator?.languages ?? [globalThis.navigator?.language])].filter(Boolean), this.codes) ?? this.codes[0];
    this._apply(); if (query.has('language-check') && globalThis.document) checkPage(this, query.get('language-check'));
  }

  /** The languages for a menu: [{code, name: in the language itself, current}]. */
  get list() { return this.codes.map(code => { let name = code; try { name = new Intl.DisplayNames([code], {type: 'language', languageDisplay: 'standard'}).of(code); name = name.charAt(0).toLocaleUpperCase(code) + name.slice(1); } catch {} return {code, name, current: code === this.current}; }); }
  /** 'rtl' for Arabic, Hebrew and the like. */
  get direction() { return BACKWARDS.has(localeOf(this.current).script) ? 'rtl' : 'ltr'; }

  /** Changes the language, and with it every text that `put` or data-text has set. It is remembered. */
  use(code) {
    const c = nearest([code], this.codes); if (!c) throw Error(`LANGUAGE_UNKNOWN: ${code}; there are ${this.codes.join(', ')}`);
    try { this._storage?.setItem(this._key, c); } catch {} if (c === this.current) return this; this.current = c; this._apply(); for (const f of [...this._called]) f(c); return this;
  }
  /** f(code) after each change: for texts in pictures, on a canvas or in the 3D scene. Returns a function that ends it. */
  onChange(f) { this._called.add(f); return () => this._called.delete(f); }

  /** The text of a key in the current language, with its places filled: {n} from {n: 3}; numbers and dates as the language writes them. */
  t(key, ...values) {
    let code = this.current, v = this._find(code, key);
    if (v === undefined) { // the first language stands in
      code = this.codes[0]; v = this._find(code, key); const none = v === undefined;
      this._say(key, none ? `LANGUAGE_MISSING: no language has the text '${key}'` : `LANGUAGE_MISSING: ${this.current} has no text '${key}'; the one of ${code} is shown`); if (none) return String(key);
    }
    if (typeof v === 'function') return v(...values); const given = values[0];
    if (isPlural(v)) { const n = typeof given === 'number' ? given : given?.n ?? given?.count, form = typeof n === 'number' ? v[new Intl.PluralRules(code).select(n)] ?? v.other : v.other; if (typeof n !== 'number') this._say(key, `LANGUAGE_NUMBER: '${key}' has a text for each number: t('${key}', {n: 3})`); v = form; }
    if (typeof v !== 'string') return v; const from = typeof given === 'number' || typeof given === 'string' ? {n: given, count: given} : given ?? {};
    return v.replace(NAMES, (all, name) => { const x = from[name]; if (x === undefined) { this._say(key + name, `LANGUAGE_VALUE: '${key}' has a place {${name}}, and t() was given no ${name}`); return all; } return typeof x === 'number' ? new Intl.NumberFormat(code).format(x) : x instanceof Date ? new Intl.DateTimeFormat(code).format(x) : String(x); });
  }
  /** Sets the text of an element (or of anything with textContent) and keeps it right when the language changes. attribute: 'placeholder', 'title', ... instead of its text. */
  put(element, key, values, attribute = null) {
    let m = null; for (const [ref, places] of this._places) { const e = ref.deref(); if (!e) this._places.delete(ref); else if (e === element) m = places; } if (!m) this._places.set(new WeakRef(element), m = new Map());
    m.set(attribute, [key, values]); if (attribute === null && element.dataset?.text !== undefined) element.dataset.text = key; this._write(element, attribute, key, values); return element;
  }
  /** Sets the texts of data-text="key" and data-text-placeholder="key" (title, alt, aria-label ...) in what the game has added to the page since. */
  fill(root = globalThis.document) {
    const mine = new Set(); for (const [ref, m] of this._places) if (m.has(null)) mine.add(ref.deref());
    const one = e => { for (const {name, value} of [...e.attributes]) if (name === 'data-text') { if (!mine.has(e)) this._write(e, null, value); } else if (name.startsWith('data-text-')) this._write(e, name.slice(10), value); };
    if (root?.attributes) one(root); for (const e of root?.querySelectorAll?.('*') ?? []) if (e.attributes?.length) one(e); return this;
  }

  /** What is wrong in the tables: [{language, key, problem}]: 'missing', 'extra', 'places' (another {name} than in the first language), 'plural' (a form this language needs). */
  check() {
    const out = [], first = this.codes[0], flat = (o, at = '', l = new Map()) => { for (const [k, v] of Object.entries(o)) if (plain(v) && !isPlural(v)) flat(v, at + k + '.', l); else l.set(at + k, v); return l; }, base = flat(this.texts[first]);
    for (const language of this.codes) {
      const own = flat(this.texts[language]), forms = new Intl.PluralRules(language).resolvedOptions().pluralCategories;
      for (const [key, v] of base) {
        const w = own.get(key); if (w === undefined) { out.push({language, key, problem: 'missing'}); continue; }
        if (isPlural(w)) { const no = forms.filter(f => !(f in w) && !(f === 'many' && /^(es|fr|it|pt|ca)\b/.test(language))); if (no.length) out.push({language, key, problem: 'plural', forms: no}); } // 'many' of French: a million and more
        if (typeof v === 'function' || typeof w === 'function') continue; const a = namesIn(v), b = namesIn(w), off = [...a].filter(n => !b.has(n) && !(isPlural(w) || isPlural(v) ? n === 'n' || n === 'count' : false)).concat([...b].filter(n => !a.has(n))); if (off.length) out.push({language, key, problem: 'places', names: off});
      }
      for (const key of own.keys()) if (!base.has(key)) out.push({language, key, problem: 'extra'});
    }
    return out;
  }

  _find(code, key) { const t = this.texts[code]; if (Object.hasOwn(t, key)) return t[key]; let v = t; for (const k of String(key).split('.')) { if (!plain(v) && !Array.isArray(v) || !Object.hasOwn(v, k)) return undefined; v = v[k]; } return v; }
  _say(key, text) { const k = this.current + key + text.slice(0, 14); if (!this._said.has(k)) { this._said.add(k); console.warn(text); } }
  _write(e, attribute, key, values) { const v = this.t(key, ...values === undefined ? [] : [values]); if (attribute === null) { if (e.textContent !== v) e.textContent = v; } else e.setAttribute(attribute, v); }
  _apply() {
    const html = globalThis.document?.documentElement; if (html) { html.lang = this.current; html.dir = this.direction; this.fill(); }
    for (const [ref, m] of this._places) { const e = ref.deref(); if (!e) this._places.delete(ref); else for (const [attribute, [key, values]] of m) this._write(e, attribute, key, values); }
  }
}

// ---- texts that do not fit ----

/** The texts of the page as they are drawn now: [{element, text, left, top, right, bottom}], a line each. */
function drawnTexts() {
  if (document._texts) return document._texts(); const out = [], walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n; n = walk.nextNode();) { if (!n.data.trim() || /^(script|style)$/i.test(n.parentElement.localName)) continue; const r = document.createRange(); r.selectNodeContents(n); for (const q of r.getClientRects()) if (q.width) out.push({element: n.parentElement, text: n.data.trim(), left: q.left, top: q.top, right: q.right, bottom: q.bottom}); }
  return out;
}
/**
 * The texts on the screen now that do not fit: [{element, text, problem, by}], by: pixels. problem: 'cut' (a box hides a part of it), 'out' (over the edge of its
 * button or panel), 'window' (over the edge of the window), 'over' (on another text). A box that scrolls is no problem.
 */
export function misfits() {
  const out = [], seen = new Map(), styles = new Map(), style = e => { let s = styles.get(e); if (!s) styles.set(e, s = getComputedStyle(e)); return s; }, clear = c => !c || c === 'transparent' || /,\s*0\)$/.test(c);
  const put = (d, problem, by, other) => { if (by <= 1.5) return; const k = seen.get(d.element); if (k) { if (by > k.by) Object.assign(k, {problem, by}); return; } const m = {element: d.element, text: (d.element.textContent || d.text).trim().replace(/\s+/g, ' '), problem, by, ...other}; seen.set(d.element, m); out.push(m); };
  const shown = drawnTexts().filter(d => { for (let e = d.element; e && e.nodeType === 1; e = e.parentElement) { const s = style(e); if (s.display === 'none' || +s.opacity === 0) return false; } return style(d.element).visibility !== 'hidden'; });
  for (const d of shown) {
    let rolls = false; d.on = null; // on: the positioned box it stands in
    for (let e = d.element, framed = false; e && e !== document.body && e.nodeType === 1; e = e.parentElement) {
      const s = style(e), ways = [s.overflowX, s.overflowY]; if (s.position !== 'static' && !d.on) d.on = e; if (ways.some(w => w === 'auto' || w === 'scroll')) { rolls = true; break; } if (s.display === 'inline') continue;
      const r = e.getBoundingClientRect(), by = Math.max(d.right - r.right, r.left - d.left, d.bottom - r.bottom - 1, r.top - d.top - 1), hides = ways.some(w => w === 'hidden' || w === 'clip');
      if (hides) { put(d, 'cut', by); break; }
      const frame = e.localName === 'button' || !clear(s.backgroundColor) || s.backgroundImage && s.backgroundImage !== 'none' || ['Top', 'Right', 'Bottom', 'Left'].some(k => parseFloat(s[`border${k}Width`]) > 0 && s[`border${k}Style`] !== 'none');
      if (frame && !framed) { framed = true; put(d, 'out', by); } if (s.position === 'fixed') break;
    }
    if (!rolls) put(d, 'window', Math.max(d.right - innerWidth, -d.left, d.bottom - innerHeight, -d.top)); d.rolls = rolls;
  }
  // Texts of one layer that lie on each other: more than a few pixels both ways (lines may touch).
  for (let i = 0; i < shown.length; i++) for (let j = i + 1; j < shown.length; j++) { const a = shown[i], b = shown[j]; if (a.rolls || b.rolls || a.on !== b.on || a.element === b.element || a.element.contains(b.element) || b.element.contains(a.element)) continue; const w = Math.min(a.right, b.right) - Math.max(a.left, b.left), h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top); if (w > 2 && h > (Math.min(a.bottom - a.top, b.bottom - b.top)) * .3) put(b, 'over', w, {other: a.element.textContent.trim().replace(/\s+/g, ' ')}); }
  return out;
}

// What `engine languages` asks for: ?language-check=[selectors to click, in order]. The lines it reads.
const nameOf = e => e.id ? '#' + e.id : e.localName + (e.classList?.length ? '.' + [...e.classList].join('.') : '');
async function checkPage(language, clicks) {
  const frames = n => new Promise(done => { const go = () => n-- > 0 ? requestAnimationFrame(go) : done(); go(); }), say = (kind, v) => console.log(`${kind} ${JSON.stringify(v)}`);
  try {
    say('LANGUAGE_IS', {language: language.current, all: language.codes, first: language.codes[0]}); if (language.current === language.codes[0]) for (const p of language.check()) say('LANGUAGE_TABLE', p);
    await frames(10); for (const s of JSON.parse(clicks || '[]')) { const e = document.querySelector(s); if (!e) throw Error(`-Click ${s}: there is no such element`); e.click(); await frames(5); }
    for (const m of misfits()) say('LANGUAGE_FIT', {language: language.current, element: nameOf(m.element), problem: m.problem, by: Math.round(m.by), text: m.text.slice(0, 80), ...m.other ? {other: m.other.slice(0, 40)} : {}});
    say('LANGUAGE_DONE', {language: language.current});
  } catch (e) { console.error('LANGUAGE_CHECK ' + e.message); }
}
