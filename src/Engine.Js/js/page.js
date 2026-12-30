import {displayUrl, displayError} from './network.js';
// Engine.Js (J4): a page's DOM without rendering it. The page's HTML is parsed into a tree of elements (tags,
// attributes, text); <script> and <style> are kept as text and never run. Nothing is laid out or drawn except the
// canvases, which are WebGL2 (the engine) or the Canvas 2D subset. Events from C# (GameWindow values) go through
// the tree with capture and bubble phases and on<type> handlers, like a browser. What differs from a browser is
// listed in spec/js-backend-browser-surface-v1.md ("黙って違う所").
import {Target} from './dom.js';
import {Context2D, ImageData, Path2D, CanvasGradient, CanvasPattern} from './canvas2d.js';
import {installResources, resource, decodeImage} from './resources.js';
import {installNetwork, networkClosing, networkStats, shutdownNetwork} from './network.js';
import {installFonts} from './fonts.js';
import {installWorkers, workerStats, shutdownWorkers} from './worker.js';
import {watching, tree, Nodes, childrenChanged, attributeChanged, textChanged, MutationObserver, MutationRecord} from './mutations.js';
import {observers} from './observers.js';
import {mediaElements, mediaFrame, TimeRanges, MediaError} from './media.js';
import {plainElements} from './elements.js';
import {eventClasses, dress, readied} from './events.js';
import {parseXml, XML_NS, XLINK_NS, XMLNS_NS} from './xml.js';

const VOID = new Set(['area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'source', 'track', 'wbr']);
const RAW = new Set(['script', 'style', 'textarea', 'title']);
// SVG names the HTML parser gives back their capitals.
const SVG_NS = 'http://www.w3.org/2000/svg', HTML_NS = 'http://www.w3.org/1999/xhtml';
const SVG_CASE = new Map(('viewBox preserveAspectRatio gradientUnits gradientTransform spreadMethod pathLength clipPathUnits maskUnits maskContentUnits patternUnits patternContentUnits ' +
  'patternTransform markerWidth markerHeight markerUnits refX refY stdDeviation textLength lengthAdjust startOffset attributeName repeatCount keyTimes calcMode ' +
  'linearGradient radialGradient clipPath textPath foreignObject animateTransform animateMotion').split(' ').map(n => [n.toLowerCase(), n]));
const NO_BUBBLE = new Set(['focus', 'blur', 'load', 'resize', 'pointerenter', 'pointerleave', 'mouseenter', 'mouseleave']);
const ENTITIES = {amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' '};
const decode = s => s.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (m, e) => e[0] === '#'
  ? String.fromCodePoint(e[1] === 'x' || e[1] === 'X' ? parseInt(e.slice(2), 16) : +e.slice(1)) : ENTITIES[e] ?? m);

class Text {
  hasChildNodes() { return false; }
  constructor(data) { this._data = data; this.parentNode = null; this.nodeType = 3; this.nodeName = '#text'; }
  get data() { return this._data; } set data(v) { const old = this._data; this._data = v === null ? '' : String(v); tree.version++; if (watching) textChanged(this, old); }
  get nodeValue() { return this._data; } set nodeValue(v) { this.data = v; } get length() { return this._data.length; }
  get textContent() { return this.data; } set textContent(v) { this.data = v; }
  cloneNode() { return new Text(this.data); }
}

// A CDATA section of an XML document: a text of its own kind.
class CData extends Text { constructor(data) { super(data); this.nodeType = 4; this.nodeName = '#cdata-section'; } cloneNode() { return new CData(this._data); } }

class ClassList {
  constructor(el) { this.el = el; }
  _get() { return (this.el.getAttribute('class') || '').split(/\s+/).filter(Boolean); }
  _set(list) { if (list.length || this.el.hasAttribute('class')) this.el.setAttribute('class', list.join(' ')); }
  add(...c) { const l = this._get(); for (const x of c) if (!l.includes(x)) l.push(x); this._set(l); }
  remove(...c) { this._set(this._get().filter(x => !c.includes(x))); }
  contains(c) { return this._get().includes(c); }
  replace(a, b) { const l = this._get(); if (!l.includes(a)) return false; this._set([...new Set(l.map(x => x === a ? b : x))]); return true; }
  item(i) { return this._get()[i] ?? null; }
  forEach(fn, self) { this._get().forEach((c, i) => fn.call(self, c, i, this)); }
  [Symbol.iterator]() { return this._get()[Symbol.iterator](); }
  toggle(c, force) { const has = this.contains(c), want = force === undefined ? !has : !!force; if (want !== has) want ? this.add(c) : this.remove(c); return want; }
  get length() { return this._get().length; }
  get value() { return this.el.getAttribute('class') || ''; } set value(v) { this.el.setAttribute('class', v); }
  toString() { return this.value; }
}

// Selectors: compound selectors of tag, #id, .class, [attr], [attr=value], :hover (never: nothing is laid out) and the
// structural pseudo-classes (J21b: :empty, :root, :first-child, :nth-child(an+b), ...; structuralPseudo), those with
// selectors in them (:is, :where, :not, :has, :nth-child(... of S); selectorFunction), joined by the
// descendant (space), child (>) and sibling (+ ~) combinators, in comma lists. Other pseudo-classes stop with a name.
function compound(s) {
  const parts = simples(s); if (!parts) throw Error('selector "' + s + '" is not in the Engine.Js browser surface');
  const functions = new Map(); for (const p of parts) if (p[0] === ':' && p.endsWith(')')) { const f = selectorFunction(nameOf(p), argumentOf(p), one => { try { return {test: compileOne(one), spec: [0, 0, 0]}; } catch { return null; } }); if (f) functions.set(p, f.test); }
  return el => parts.every(p => {
    if (p === '*') return true;
    if (p[0] === '#') return el.id === p.slice(1);
    if (p[0] === '.') return el.classList.contains(p.slice(1));
    if (p[0] === '[') {
      const [, n, how, q] = /^\[\s*([^\s~|^$*=\]]+)\s*(?:([~|^$*]?=)\s*(.*?)\s*)?\]$/s.exec(p) ?? []; if (!n) throw Error('selector ' + p + ' is not in the Engine.Js browser surface');
      const a = el.getAttribute(n), v = q?.replace(/^["']|["']$/g, ''); if (!how || a === null) return a !== null;
      return how === '=' ? a === v : how === '~=' ? !!v && a.split(/\s+/).includes(v) : how === '|=' ? a === v || a.startsWith(v + '-') : !!v && (how === '^=' ? a.startsWith(v) : how === '$=' ? a.endsWith(v) : a.includes(v));
    }
    if (p === ':hover') { const h = el.ownerDocument._hover; if (h) return h(el); el.ownerDocument._notes.add(':hover is always false (no layout, no pointer position over elements)'); return false; }
    if (STATES[p]) return STATES[p](el);
    if (functions.has(p)) return functions.get(p)(el);
    if (p[0] === ':') {
      const t = structuralPseudo(p.slice(1).replace(/\(.*$/, '').toLowerCase(), (/\((.*)\)$/.exec(p) || [])[1]);
      if (typeof t === 'function') return t(el);
      throw Error('selector ' + p + ' is not in the Engine.Js browser surface' + (t ? ' (' + t + ')' : ''));
    }
    return el._xml ? localOf(el.nodeName) === p : el.localName === p.toLowerCase();
  });
}

// The simple selectors of a compound one, null when something is left over.
const NESTED = '\\((?:[^()]|\\((?:[^()]|\\((?:[^()]|\\([^()]*\\))*\\))*\\))*\\)', SIMPLE = new RegExp('::?[\\w-]+(?:' + NESTED + ')?|^[a-z][\\w-]*|\\*|#[\\w-]+|\\.[\\w-]+|\\[[^\\]]+\\]', 'gi');
export const simples = s => { const l = s.match(SIMPLE); return l && l.join('') === s ? l : null; };
const nameOf = p => p.replace(/^:/, '').replace(/\([\s\S]*$/, '').toLowerCase(), argumentOf = p => /^[^(]*\(([\s\S]*)\)$/.exec(p)?.[1];
// The selectors of a list, at its commas outside of brackets and quotes.
export function selectorList(s) {
  const out = []; let depth = 0, quote = '', start = 0;
  for (let k = 0; k < s.length; k++) { const c = s[k]; if (quote) { if (c === quote) quote = ''; } else if (c === '"' || c === "'") quote = c; else if (c === '(' || c === '[') depth++; else if (c === ')' || c === ']') depth--; else if (c === ',' && !depth) { out.push(s.slice(start, k).trim()); start = k + 1; } }
  out.push(s.slice(start).trim()); return out;
}
// :is(), :where(), :not(), :has() and :nth-child(an+b of S). one(selector) gives {test, spec} of a selector without commas, or null
// when it is not one. Returns {test, spec}, or null for other names (or a selector in it that is not one).
const more = (a, b) => (a[0] - b[0] || a[1] - b[1] || a[2] - b[2]) > 0 ? a : b;
export function selectorFunction(name, arg, one) {
  if (arg === undefined) return null; const most = l => l.reduce((a, c) => more(a, c.spec), [0, 0, 0]);
  if (name === 'is' || name === 'where' || name === 'matches' || name === '-webkit-any') { const l = selectorList(arg).filter(Boolean).map(one).filter(Boolean); return {test: el => l.some(c => c.test(el)), spec: name === 'where' ? [0, 0, 0] : most(l)}; }
  if (name === 'not') { const l = selectorList(arg).map(s => s && one(s)); return l.every(Boolean) ? {test: el => !l.some(c => c.test(el)), spec: most(l)} : null; }
  if (name === 'has') {
    let at = null; const l = selectorList(arg).map(s => {
      const m = /^([>+~]?)\s*([\s\S]+)$/.exec(s), parts = m && selectorParts(m[2]); if (!parts) return null; const chain = [{test: e => e === at}], spec = [0, 0, 0];
      for (const p of parts) { const c = one(p.text); if (!c) return null; c.spec.forEach((v, k) => { spec[k] += v; }); chain.push({test: c.test, comb: p.comb ?? (m[1] || ' ')}); }
      return {beside: /[+~]/.test(m[1]), match: selectorMatch(chain), spec};
    });
    if (!l.length || !l.every(Boolean)) return null;
    const around = function* (el, beside) { if (!beside) { for (const e of el._walk()) if (e !== el) yield e; return; } const c = el.parentNode?.children ?? []; for (let k = c.indexOf(el) + 1; k < c.length; k++) { yield c[k]; yield* c[k]._walk(); } };
    return {spec: most(l), test: el => { const was = at; at = el; try { return l.some(c => { for (const e of around(el, c.beside)) if (c.match(e)) return true; return false; }); } finally { at = was; } }};
  }
  const of = /^(nth|nth-last)-child$/.test(name) && /^([\s\S]*?)\s+of\s+([\s\S]+)$/i.exec(arg);
  if (of) {
    const ab = anPlusB(of[1]), l = selectorList(of[2]).map(one); if (!ab || !l.every(Boolean)) return null; const on = el => l.some(c => c.test(el));
    return {spec: most(l), test: el => { if (!on(el)) return false; const c = (el.parentNode?.children ?? [el]).filter(on), k = c.indexOf(el); return nthMatch(ab[0], ab[1], name === 'nth-child' ? k + 1 : c.length - k); }};
  }
  return null;
}

// The states of a control, for querySelector and the visible UI's CSS.
const field = el => el.localName === 'textarea' || el.localName === 'input' && !['checkbox', 'radio', 'range', 'button', 'submit', 'reset', 'color', 'file', 'image', 'hidden'].includes(el.type);
export const STATES = {
  ':modal': el => !!el.ownerDocument._top?.includes(el), ':open': el => ['dialog', 'details'].includes(el.localName) && el.hasAttribute('open'),
  ':focus-within': el => { for (let n = el.ownerDocument.activeElement; n; n = n.parentElement) if (n === el) return el !== el.ownerDocument.body && el !== el.ownerDocument.documentElement || el.ownerDocument.activeElement !== el.ownerDocument.body; return false; },
  ':focus-visible': el => STATES[':focus'](el) && el._ring !== false, ':link': el => el.localName === 'a' && el.hasAttribute('href'), ':any-link': el => el.localName === 'a' && el.hasAttribute('href'), ':visited': () => false, ':active': el => !!el.ownerDocument._pressed?.(el),
  ':fullscreen': el => !!el.ownerDocument._full?.includes(el),
  ':checked': el => el.localName === 'option' ? el.selected : !!el.checked, ':disabled': el => el.hasAttribute('disabled'), ':enabled': el => ['input', 'button', 'select', 'textarea', 'option'].includes(el.localName) && !el.hasAttribute('disabled'),
  ':focus': el => el.ownerDocument.activeElement === el && el !== el.ownerDocument.body, ':required': el => el.hasAttribute('required'), ':optional': el => ['input', 'select', 'textarea'].includes(el.localName) && !el.hasAttribute('required'),
  ':read-write': el => field(el) && !el.hasAttribute('readonly') && !el.hasAttribute('disabled'), ':read-only': el => !STATES[':read-write'](el), ':placeholder-shown': el => field(el) && el.hasAttribute('placeholder') && !(el._value ?? el.value),
  ':valid': el => el.localName === 'form' ? el._controls().every(e => !e.validity || e.validity.valid) : !!el.validity && el.willValidate && el.validity.valid, ':invalid': el => el.localName === 'form' ? !STATES[':valid'](el) : !!el.validity && !el.validity.valid,
};

// J21b: the structural pseudo-classes as a browser matches them, for querySelector here and for the visible UI's CSS
// (ui.js). Returns a test, a reason (string) for a known name with an argument outside the subset, or null for other names.
// :empty: no element child and no text (comments are not kept in the tree; whitespace is text, as in Chrome).
// The language of an element, as its nearest lang attribute says, and its direction from dir.
export const langOf = el => { for (let e = el; e; e = e.parentElement) { const v = e.getAttribute?.('lang') ?? e.getAttribute?.('xml:lang'); if (v != null) return v.toLowerCase(); } return ''; };
const RTL = /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]|\ud802|\ud803|\ud83a|\ud83b/, LETTERS = /\p{L}/u;
export const directionIn = t => { for (const c of t) if (LETTERS.test(c)) return RTL.test(c) ? 'rtl' : 'ltr'; return 'ltr'; };
export function dirOf(el) { for (let e = el; e; e = e.parentElement) { const v = e.getAttribute?.('dir')?.toLowerCase(); if (v === 'ltr' || v === 'rtl') return v; if (v === 'auto') return directionIn(e.value ?? e.textContent ?? ''); } return 'ltr'; }
export function structuralPseudo(name, arg) {
  if (name === 'lang' && arg) { const l = arg.split(',').map(v => v.trim().replace(/^["']|["']$/g, '').toLowerCase()); return el => { const v = langOf(el); return l.some(q => q === '*' ? !!v : v === q || v.startsWith(q + '-')); }; }
  if (name === 'dir' && arg) { const v = arg.trim().toLowerCase(); return el => dirOf(el) === v; }
  const siblings = el => el.parentNode?.children ?? null;
  const ofType = el => { const c = siblings(el); return c && c.filter(x => x.localName === el.localName); };
  const nth = (list, back) => {
    const ab = anPlusB(arg);
    if (!ab) return 'an+b argument "' + (arg ?? '') + '" (odd, even, an+b)';
    return el => { const c = list(el); if (!c) return false; const i = back ? c.length - c.indexOf(el) : c.indexOf(el) + 1; return nthMatch(ab[0], ab[1], i); };
  };
  switch (name) {
    case 'empty': return el => !el.childNodes.some(n => n instanceof Element || (n.nodeType === 3 && n.data.length > 0));
    case 'root': return el => el === el.ownerDocument.documentElement;
    case 'first-child': return el => { const c = siblings(el); return !!c && c[0] === el; };
    case 'last-child': return el => { const c = siblings(el); return !!c && c[c.length - 1] === el; };
    case 'only-child': return el => { const c = siblings(el); return !!c && c.length === 1; };
    case 'first-of-type': return el => { const c = ofType(el); return !!c && c[0] === el; };
    case 'last-of-type': return el => { const c = ofType(el); return !!c && c[c.length - 1] === el; };
    case 'only-of-type': return el => { const c = ofType(el); return !!c && c.length === 1; };
    case 'nth-child': return nth(siblings, false);
    case 'nth-last-child': return nth(siblings, true);
    case 'nth-of-type': return nth(ofType, false);
    case 'nth-last-of-type': return nth(ofType, true);
  }
  return null;
}
function anPlusB(arg) {
  const s = String(arg ?? '').replace(/\s+/g, '').toLowerCase();
  if (s === 'odd') return [2, 1];
  if (s === 'even') return [2, 0];
  if (/^[+-]?\d+$/.test(s)) return [0, +s];
  const m = /^([+-]?\d*)n([+-]\d+)?$/.exec(s);
  if (!m) return null;
  return [m[1] === '' || m[1] === '+' ? 1 : m[1] === '-' ? -1 : +m[1], m[2] ? +m[2] : 0];
}
const nthMatch = (a, b, i) => a === 0 ? i === b : (i - b) / a >= 0 && (i - b) % a === 0;
// The compound selectors of a selector without commas, each with the combinator before it (' ', '>', '+', '~'; null for the
// first), or null when it is not one. Shared with the visible UI's CSS (ui.js), like selectorMatch.
export function selectorParts(s) {
  const out = []; let depth = 0, quote = '', text = '', comb = null;
  const end = () => { if (text) out.push({text, comb: comb || (out.length ? ' ' : null)}); if (text) comb = null; text = ''; };
  for (const c of s.trim()) {
    if (quote) { if (c === quote) quote = ''; }
    else if (c === '"' || c === "'") quote = c;
    else if (c === '(' || c === '[') depth++; else if (c === ')' || c === ']') depth--;
    else if (!depth && /[\s>+~]/.test(c)) { end(); if (/\s/.test(c)) continue; if (comb) return null; comb = c; continue; }
    text += c;
  }
  end();
  return out.length && !comb && !out[0].comb && !depth && !quote ? out : null;
}
// Whether an element matches a chain of {test, comb}, from the right.
export function selectorMatch(chain) {
  const at = (el, i) => {
    if (!chain[i].test(el)) return false;
    if (i === 0) return true;
    const comb = chain[i].comb;
    if (comb === '>') { const p = el.parentElement; return !!p && at(p, i - 1); }
    if (comb === ' ') { for (let p = el.parentElement; p; p = p.parentElement) if (at(p, i - 1)) return true; return false; }
    const l = el.parentNode?.childNodes ?? [];
    for (let k = l.indexOf(el) - 1; k >= 0; k--) if (l[k].nodeType === 1) { if (at(l[k], i - 1)) return true; if (comb === '+') return false; }
    return false;
  };
  return el => at(el, chain.length - 1);
}
const compiled = new Map(); // a page asks for the same few again and again
function compileOne(s) {
  let f = compiled.get(s); if (f) return f; const parts = selectorParts(s); if (!parts) throw Error('selector "' + s + '" is not in the Engine.Js browser surface');
  f = selectorMatch(parts.map(p => ({test: compound(p.text), comb: p.comb}))); if (compiled.size > 500) compiled.clear(); compiled.set(s, f); return f;
}
const compile = selector => selectorList(selector).map(compileOne);

// element.style: values are kept as own properties (camelCase, custom properties as "--name"), as J4 / J9a read them.
// setProperty / getPropertyValue / removeProperty (J9b-2, e.g. lil-gui) live on the prototype, so Object.keys sees values only.
const camelCase = p => p.startsWith('--') ? p : p.replace(/-([a-z])/g, (m, c) => c.toUpperCase());
// getElementsByClassName: the elements with every one of the names (none for no name).
function withClasses(elements, names) {
  const all = String(names).split(/\s+/).filter(Boolean);
  return all.length ? [...elements].filter(e => { const has = e.className.split(/\s+/); return all.every(n => has.includes(n)); }) : [];
}
const STYLE = {set(t, k, v) { if (t[k] !== v) { t[k] = v; tree.version++; } return true; }, deleteProperty(t, k) { tree.version++; return delete t[k]; }};
class Style {
  constructor() { return new Proxy(this, STYLE); }
  setProperty(name, value) { const k = camelCase(String(name)); if (value === null || value === '') delete this[k]; else this[k] = String(value); }
  getPropertyValue(name) { return this[camelCase(String(name))] ?? ''; }
  removeProperty(name) { const k = camelCase(String(name)), v = this[k] ?? ''; delete this[k]; return v; }
}

// A style property that is not set reads '' (undefined: no such property), by both of its names.
for (const p of ('align-content align-items align-self animation animation-delay animation-direction animation-duration animation-fill-mode animation-iteration-count animation-name animation-play-state animation-timing-function ' +
  'aspect-ratio backdrop-filter background background-clip background-color background-image background-origin background-position background-repeat background-size border border-bottom border-bottom-color border-bottom-left-radius border-bottom-right-radius ' +
  'border-bottom-style border-bottom-width border-color border-left border-left-color border-left-style border-left-width border-radius border-right border-right-color border-right-style border-right-width border-style border-top border-top-color border-top-left-radius ' +
  'border-top-right-radius border-top-style border-top-width border-width bottom box-shadow box-sizing clip clip-path clip-rule color column-gap content cursor direction display fill fill-opacity fill-rule filter flex flex-basis flex-direction flex-flow flex-grow flex-shrink ' +
  'flex-wrap font font-family font-feature-settings font-kerning font-size font-stretch font-style font-variant font-weight gap grid grid-area grid-auto-columns grid-auto-flow grid-auto-rows grid-column grid-row grid-template grid-template-areas grid-template-columns ' +
  'grid-template-rows height inset justify-content justify-items justify-self left letter-spacing line-height list-style margin margin-bottom margin-left margin-right margin-top mask mask-image max-height max-width min-height min-width mix-blend-mode object-fit ' +
  'object-position opacity order outline outline-color outline-offset outline-style outline-width overflow overflow-x overflow-y padding padding-bottom padding-left padding-right padding-top perspective pointer-events position resize right rotate row-gap scale stop-color ' +
  'stop-opacity stroke stroke-dasharray stroke-dashoffset stroke-linecap stroke-linejoin stroke-miterlimit stroke-opacity stroke-width text-align text-anchor text-decoration text-indent text-overflow text-shadow text-transform top touch-action transform transform-origin ' +
  'transform-style transition transition-delay transition-duration transition-property transition-timing-function translate user-select vertical-align visibility white-space width will-change word-break word-spacing z-index').split(' ')) {
  const k = camelCase(p); Object.defineProperty(Style.prototype, k, {value: '', writable: true, configurable: true});
  if (k !== p) Object.defineProperty(Style.prototype, p, {get() { return this[k]; }, set(v) { this[k] = v; }, configurable: true});
}
// The declarations of a style attribute or a rule, into a style: for SVG files (DOMParser), whose readers look at element.style.
function declare(style, text) {
  for (const [, name, value] of text.replace(/\/\*.*?\*\//gs, '').matchAll(/([\w-]+)\s*:\s*((?:"[^"]*"|'[^']*'|\([^)]*\)|[^;"'(])+)/g)) {
    const v = value.replace(/!\s*important\s*$/i, '').trim(); if (!v) continue;
    style[camelCase(name)] = v;
  }
  return style;
}

// What elements, fragments and texts have in common, copied into their classes (adopt, below).
const asNode = n => n?.nodeType ? n : new Text(String(n));
const missing = what => new DOMException(what + ': the node is not a child of this node', 'NotFoundError');
class ChildNode {
  get parentElement() { return this.parentNode instanceof Element ? this.parentNode : null; }
  get nextSibling() { const l = this.parentNode?.childNodes; return l?.[l.indexOf(this) + 1] ?? null; }
  get previousSibling() { const l = this.parentNode?.childNodes; return l?.[l.indexOf(this) - 1] ?? null; }
  getRootNode() { let n = this; while (n.parentNode) n = n.parentNode; return n; }
  get isConnected() { return this.getRootNode().nodeType === 9; }
  remove() { if (this.parentNode) this.parentNode.removeChild(this); }
  // The nodes may be neighbours of this one, or this one itself: the place is found among those that stay.
  before(...nodes) { const p = this.parentNode; if (!p) return; let at = this.previousSibling; while (nodes.includes(at)) at = at.previousSibling; const f = gather(nodes); p.insertBefore(f, at ? at.nextSibling : p.firstChild); }
  after(...nodes) { const p = this.parentNode; if (!p) return; let at = this.nextSibling; while (nodes.includes(at)) at = at.nextSibling; p.insertBefore(gather(nodes), at); }
  replaceWith(...nodes) { const p = this.parentNode; if (!p) return; let at = this.nextSibling; while (nodes.includes(at)) at = at.nextSibling; const f = gather(nodes); if (this.parentNode === p) p._swap(f, this, at); else p.insertBefore(f, at); }
}
class ParentNode {
  get children() { return this.childNodes.filter(n => n instanceof Element); }
  get childElementCount() { return this.children.length; }
  hasChildNodes() { return this.childNodes.length > 0; }
  get firstChild() { return this.childNodes[0] ?? null; }
  get lastChild() { return this.childNodes.at(-1) ?? null; }
  get firstElementChild() { return this.childNodes.find(n => n instanceof Element) ?? null; }
  get lastElementChild() { return this.childNodes.findLast(n => n instanceof Element) ?? null; }
  hasChildNodes() { return this.childNodes.length > 0; }
  append(...nodes) { if (nodes.length === 1) this.appendChild(asNode(nodes[0])); else if (nodes.length) this.appendChild(gather(nodes)); }
  prepend(...nodes) { const f = gather(nodes); this.insertBefore(f, this.firstChild); }
  replaceChildren(...nodes) { const f = gather(nodes), doc = this.ownerDocument; for (const n of f.childNodes) if (doc && n.ownerDocument && n.ownerDocument !== doc) moveTo(n, doc); this._replaceAll(f.childNodes.splice(0)); }
  appendChild(n) { return this.insertBefore(n, null); }
  insertBefore(n, ref, quiet = false) {
    if (ref && ref.parentNode !== this) throw missing('insertBefore');
    if (n === this || n.childNodes?.length && n.contains(this)) throw new DOMException('the new child contains this node', 'HierarchyRequestError');
    if (n === ref) ref = n.nextSibling;
    const whole = n.nodeType === 11, nodes = whole ? n.childNodes.splice(0) : [n]; if (whole) { if (watching && nodes.length) childrenChanged(n, [], nodes, null, null); } else if (n.parentNode) n.parentNode.removeChild(n);
    const doc = this.ownerDocument; for (const c of nodes) { c.parentNode = this; if (doc && c.ownerDocument && c.ownerDocument !== doc) moveTo(c, doc); }
    tree.version++; const before = watching ? ref ? ref.previousSibling : this.lastChild : null;
    if (ref) this.childNodes.splice(this.childNodes.indexOf(ref), 0, ...nodes); else for (const c of nodes) this.childNodes.push(c);
    if (watching && nodes.length && !quiet) childrenChanged(this, nodes, [], before, ref);
    return n;
  }
  replaceChild(n, old) { if (old.parentNode !== this) throw missing('replaceChild'); if (n !== old) { let at = old.nextSibling; if (at === n) at = n.nextSibling; this._swap(n, old, at); } return old; }
  // n (a node, or a fragment's) in the place of old, before at: one change to an observer.
  _swap(n, old, at) {
    if (!watching) { this.removeChild(old); this.insertBefore(n, at); return; }
    if (n === this || n.contains?.(this)) throw new DOMException('the new child contains this node', 'HierarchyRequestError'); if (n.nodeType !== 11 && n.parentNode) n.parentNode.removeChild(n);
    const before = old.previousSibling, nodes = n.nodeType === 11 ? [...n.childNodes] : [n]; this._cut(old, false); this.insertBefore(n, at, true); childrenChanged(this, nodes, [old], before, at);
  }
  removeChild(n) {
    if (n.parentNode !== this) throw missing('removeChild');
    this._cut(n, watching > 0);
    return n;
  }
  _cut(n, tell) {
    tree.version++; const doc = this.ownerDocument; if (doc?._active && doc._active !== doc.body && n.contains?.(doc._active) && n.isConnected) { doc._focus(doc.body); if (n.parentNode !== this) throw missing('removeChild'); } // its blur listeners may move it
    const at = this.childNodes.indexOf(n); this.childNodes.splice(at, 1); n.parentNode = null;
    if (tell) childrenChanged(this, [], [n], this.childNodes[at - 1] ?? null, this.childNodes[at] ?? null);
    const d = this.ownerDocument; if (d?._lockRemoved && d.pointerLockElement && n.contains?.(d.pointerLockElement)) d._lockRemoved(); // J23
    if (d?._full?.some(e => n.contains?.(e))) d._fullRemoved(n);
    if (d?._top?.length && !d._inert) for (const e of [...d._top]) if (n.contains?.(e)) e._gone();
  }
  contains(n) { for (; n; n = n.parentNode) if (n === this) return true; return false; }
  get textContent() { return this.childNodes.map(n => n.textContent).join(''); }
  set textContent(v) {
    const t = v == null ? '' : String(v); this._replaceAll(t ? [new Text(t)] : []);
  }
  // Other children in the place of all: one change to an observer.
  _replaceAll(nodes) {
    tree.version++; const old = [...this.childNodes]; for (const n of old) if (n.nodeType !== 1) n.parentNode = null; else if (n.parentNode === this) this._cut(n, false);
    this.childNodes = new this.childNodes.constructor(); for (const n of nodes) { n.parentNode = this; this.childNodes.push(n); }
    if (watching && (old.length || nodes.length)) childrenChanged(this, nodes, old, null, null);
  }
  *_walk() { for (const c of this.childNodes) if (c instanceof Element) { yield c; yield* c._walk(); } }
  querySelectorAll(selector) { const fs = compile(selector); return [...this._walk()].filter(e => fs.some(f => f(e))); }
  querySelector(selector) { return this.querySelectorAll(selector)[0] || null; }
}
// A node that goes to another document, with all in it: what a document of DOMParser does not load loads then.
function moveTo(n, doc) { if (!n.childNodes) return; n.ownerDocument = doc; n._moved?.(); for (const c of n.childNodes) moveTo(c, doc); }
const adopt = (cls, from) => { for (const [k, d] of Object.entries(Object.getOwnPropertyDescriptors(from.prototype))) if (k !== 'constructor' && !Object.hasOwn(cls.prototype, k)) Object.defineProperty(cls.prototype, k, d); };
// createDocumentFragment, <template>.content: its children move out of it when it is put somewhere.
class Fragment extends Target {
  constructor(doc) { super(); this.ownerDocument = doc; this.nodeType = 11; this.nodeName = '#document-fragment'; this.childNodes = []; this.parentNode = null; }
  get isConnected() { return false; } getRootNode() { return this; }
  getElementById(id) { for (const e of this._walk()) if (e.id === id) return e; return null; }
  cloneNode(deep = false) { const f = new Fragment(this.ownerDocument); if (deep) for (const n of this.childNodes) f.appendChild(n.cloneNode(true)); return f; }
}
adopt(Fragment, ParentNode); adopt(Text, ChildNode);
const gather = nodes => { const f = new Fragment(null); for (const n of nodes) f.appendChild(asNode(n)); return f; };

// el.dataset: the data-* attributes, fooBar for data-foo-bar.
const dataName = k => { if (/-[a-z]/.test(k)) throw new DOMException(`dataset: '${k}' is not a valid property name`, 'SyntaxError'); return 'data-' + k.replace(/[A-Z]/g, c => '-' + c.toLowerCase()); };
const dataKeys = el => [...el._attrs.keys()].filter(n => /^data-[^A-Z]*$/.test(n)).map(n => n.slice(5).replace(/-([a-z])/g, (m, c) => c.toUpperCase()));
const DATASET = {
  get: (t, k) => typeof k === 'string' && !/-[a-z]/.test(k) && t.el.hasAttribute(dataName(k)) ? t.el.getAttribute(dataName(k)) : Object.prototype[k],
  set: (t, k, v) => { t.el.setAttribute(dataName(String(k)), String(v)); return true; },
  has: (t, k) => typeof k === 'string' && dataKeys(t.el).includes(k) || k in Object.prototype,
  deleteProperty: (t, k) => { if (typeof k === 'string' && !/-[a-z]/.test(k)) t.el.removeAttribute(dataName(k)); return true; },
  ownKeys: t => dataKeys(t.el),
  getOwnPropertyDescriptor: (t, k) => typeof k === 'string' && dataKeys(t.el).includes(k) ? {value: t.el.getAttribute(dataName(k)), writable: true, enumerable: true, configurable: true} : undefined,
  defineProperty: (t, k, d) => { t.el.setAttribute(dataName(String(k)), String(d.value)); return true; },
};
class Dataset { constructor(el) { Object.defineProperty(this, 'el', {value: el, configurable: true, enumerable: false}); } }

export class Element extends Target {
  constructor(doc, tag) {
    super();
    this.ownerDocument = doc; this.localName = tag.toLowerCase(); this.tagName = this.nodeName = tag.toUpperCase();
    this.nodeType = 1; this._attrs = new Map(); this.childNodes = []; this.parentNode = null; this._style = new Style();
    this.classList = new ClassList(this);
  }
  get style() { return this._style; } set style(v) { this.setAttribute('style', String(v)); for (const k of Object.keys(this._style)) delete this._style[k]; }
  get id() { return this.getAttribute('id') || ''; } set id(v) { this.setAttribute('id', v); }
  get className() { return this.getAttribute('class') || ''; } set className(v) { this.setAttribute('class', v); }
  getAttribute(n) { return this._attrs.has(n) ? this._attrs.get(n) : null; }
  setAttribute(n, v) { tree.version++; if (!watching) { this._attrs.set(n, String(v)); return; } const old = this._attrs.get(n) ?? null; this._attrs.set(n, String(v)); attributeChanged(this, n, old); }
  hasAttribute(n) { return this._attrs.has(n); }
  removeAttribute(n) { tree.version++; const old = this._attrs.get(n); if (this._attrs.delete(n) && watching) attributeChanged(this, n, old); }
  getAttributeNames() { return [...this._attrs.keys()]; } hasAttributes() { return this._attrs.size > 0; }
  get attributes() { return new Attributes(this); } getAttributeNode(n) { return this._attrs.has(n) ? new Attr(this, n) : null; }
  // By namespace: the attribute with this local name whose prefix stands for it here.
  _named(ns, local) { if (!ns) return this._attrs.has(local) ? local : null; for (const n of this._attrs.keys()) if (n.includes(':') && localOf(n) === local && this.lookupNamespaceURI(n.slice(0, n.indexOf(':'))) === ns) return n; return null; }
  getAttributeNS(ns, local) { const n = this._named(ns, local); return n === null ? null : this.getAttribute(n); }
  hasAttributeNS(ns, local) { return this._named(ns, local) !== null; }
  setAttributeNS(ns, name, v) { this.setAttribute(this._named(ns, localOf(String(name))) ?? String(name), v); }
  removeAttributeNS(ns, local) { const n = this._named(ns, local); if (n !== null) this.removeAttribute(n); }
  lookupNamespaceURI(prefix) {
    if (prefix === 'xml') return XML_NS; if (prefix === 'xmlns') return XMLNS_NS; const key = prefix ? 'xmlns:' + prefix : 'xmlns';
    for (let e = this; e?.nodeType === 1; e = e.parentNode) if (e._attrs.has(key)) return e._attrs.get(key) || null;
    return prefix === 'xlink' && !this._xml ? XLINK_NS : prefix ? null : this.namespaceURI;
  }
  get namespaceURI() { return HTML_NS; } get prefix() { return null; } get nodeValue() { return null; }
  // Fullscreen: with a host whose window does it (page() below).
  requestFullscreen(options) { return this.ownerDocument._requestFull(this, options); }
  webkitRequestFullscreen() { this.requestFullscreen().catch(() => { }); }
  toggleAttribute(n, force) { const want = force === undefined ? !this.hasAttribute(n) : !!force; want ? this.setAttribute(n, '') : this.removeAttribute(n); return want; }
  setPointerCapture(id) { this.ownerDocument._capture.set(id, this); }
  releasePointerCapture(id) { const d = this.ownerDocument; if (d._capture.get(id) === this) { d._capture.delete(id); d._lost.push([id, this]); } }
  hasPointerCapture(id) { return this.ownerDocument._capture.get(id) === this; }
  get hidden() { return this.hasAttribute('hidden'); } set hidden(v) { v ? this.setAttribute('hidden', '') : this.removeAttribute('hidden'); }
  // Pointer lock (J23): with a host that locks the window's cursor (Engine.Js.Game), as in a browser (page() below).
  // Without one (J9b-2, Samples.ThreeJs) it is not in the surface: the request is named on the console and fails as a
  // denied lock does in a browser ('pointerlockerror' on the document, a rejected promise).
  requestPointerLock(options) {
    const d = this.ownerDocument;
    if (d._requestLock) return d._requestLock(this, options);
    console.error('JS_POINTER_LOCK_UNSUPPORTED: requestPointerLock() (the engine window does not lock the pointer; pointerLockElement stays null)');
    queueMicrotask(() => d._dispatch(d.makeEvent('pointerlockerror', {}), d));
    const p = Promise.reject(new DOMException('Pointer lock is not supported by Engine.Js', 'NotSupportedError'));
    p.catch(() => { });
    return p;
  }
  // A copy: attributes, style and what a control holds, not the listeners; deep: with everything in it.
  cloneNode(deep = false) {
    const c = this._same();
    for (const [n, v] of this._attrs) c.setAttribute(n, v);
    Object.assign(c.style, this.style); for (const k of ['_value', '_checked']) if (this[k] != null) c[k] = this[k];
    if (deep) for (const n of this.childNodes) c.appendChild(n.cloneNode(true));
    return c;
  }
  _same() { const c = new this.constructor(this.ownerDocument, this._svg ? this.tagName : this.localName); return this._xml ? Object.assign(c, {_xml: true, nodeName: this.nodeName, tagName: this.nodeName}) : c; }
  get dataset() { return this._dataset ??= new Proxy(new Dataset(this), DATASET); }
  get nextElementSibling() { let n = this.nextSibling; while (n && !(n instanceof Element)) n = n.nextSibling; return n; }
  get previousElementSibling() { let n = this.previousSibling; while (n && !(n instanceof Element)) n = n.previousSibling; return n; }
  get innerHTML() { return this.childNodes.map(n => serialize(n, RAW_TEXT.has(this.localName))).join(''); }
  set innerHTML(v) { v = v === null ? '' : String(v); if (RAW_TEXT.has(this.localName)) this.textContent = v; else this._replaceAll(this._parsed(v)); }
  _parsed(html) { if (!html) return []; const box = this._svg ? new SvgElement(this.ownerDocument, this.localName) : new Element(this.ownerDocument, this.localName); parse(html, this.ownerDocument, box); return box.childNodes; }
  get outerHTML() { return serialize(this); }
  insertAdjacentHTML(position, html) {
    const at = String(position).toLowerCase(), inside = at === 'afterbegin' || at === 'beforeend', to = inside ? this : this.parentNode;
    if (!inside && at !== 'beforebegin' && at !== 'afterend') throw new DOMException('insertAdjacentHTML: ' + position, 'SyntaxError');
    if (!(to instanceof Element)) throw new DOMException('insertAdjacentHTML: the element has no parent', 'NoModificationAllowedError');
    const before = at === 'beforebegin' ? this : at === 'afterbegin' ? this.firstChild : at === 'afterend' ? to.childNodes[to.childNodes.indexOf(this) + 1] ?? null : null;
    const f = new Fragment(this.ownerDocument); for (const n of to._parsed(String(html))) { n.parentNode = f; f.childNodes.push(n); }
    to.insertBefore(f, before);
  }
  get innerText() { return this.textContent; } set innerText(v) { this.textContent = v; }
  matches(selector) { return compile(selector).some(f => f(this)); }
  closest(selector) { const fs = compile(selector); for (let e = this; e instanceof Element; e = e.parentNode) if (fs.some(f => f(e))) return e; return null; }
  getElementsByClassName(names) { return withClasses(this._walk(), names); }
  getElementsByTagName(tag) { return tagged(this._walk(), tag); }
  getElementsByTagNameNS(ns, local) { return taggedNS(this._walk(), ns, local); }
  focus(options) { const d = this.ownerDocument; if (d._canFocus(this)) { d._focus(this); if (!options?.preventScroll) d._reveal?.(this); } }
  blur() { const d = this.ownerDocument; if (d.activeElement === this) d._focus(d.body); }
  // With the visible UI (ui.js) it also does what a press does: a box is ticked, a form sent, a summary opened.
  click() { if (this.hasAttribute('disabled') && FOCUSABLE.has(this.localName)) return; const d = this.ownerDocument; if (d._click && this.isConnected) d._click(this); else this.dispatchEvent(d => d.makeEvent('click', {pointerId: -1, pointerType: ''})); }
  // What scrolls is in the visible UI (ui.js, scroll.js); without it an element has no box.
  scrollIntoView() { } scrollTo() { } scroll() { } scrollBy() { }
  // No layout: an element has no box. Canvases report their CSS size at the window origin.
  getBoundingClientRect() { return {left: 0, top: 0, x: 0, y: 0, width: 0, height: 0, right: 0, bottom: 0}; }
  dispatchEvent(ev) { const d = this.ownerDocument; if (typeof ev === 'function') ev = ev(d); return d._dispatch(ev, this); }
}

adopt(Element, ParentNode); adopt(Element, ChildNode);
const localOf = name => name.slice(name.indexOf(':') + 1);
function tagged(list, tag) { tag = String(tag); const low = tag.toLowerCase(), out = []; for (const e of list) if (tag === '*' || (e._xml ? e.nodeName === tag : e.localName === low)) out.push(e); return out; }
function taggedNS(list, ns, local) { const out = []; for (const e of list) if ((ns === '*' || (e.namespaceURI ?? '') === (ns ?? '')) && (local === '*' || localOf(e._xml || e._svg ? e.nodeName : e.localName) === local)) out.push(e); return out; }
// element.attributes: as they are now, by number and by name.
class Attr {
  constructor(el, name) { this.ownerElement = el; this.name = this.nodeName = name; this.nodeType = 2; this.specified = true; }
  get value() { return this.ownerElement.getAttribute(this.name); } set value(v) { this.ownerElement.setAttribute(this.name, v); }
  get nodeValue() { return this.value; } get textContent() { return this.value; } get localName() { return localOf(this.name); }
  get prefix() { const k = this.name.indexOf(':'); return k > 0 ? this.name.slice(0, k) : null; }
}
class Attributes {
  constructor(el) {
    let i = 0; const hide = (k, value) => Object.defineProperty(this, k, {value, configurable: true}); hide('_el', el);
    for (const n of el._attrs.keys()) { const a = new Attr(el, n); this[i++] = a; if (!(n in this)) hide(n, a); } hide('length', i);
  }
  item(i) { return this[i] ?? null; } getNamedItem(n) { return this._el.getAttributeNode(n); }
  [Symbol.iterator]() { return Array.prototype[Symbol.iterator].call(this); }
}
// An element of an XML document (DOMParser) that is neither HTML nor SVG: its names are as written.
class XmlElement extends Element {
  constructor(doc, name, ns) { super(doc, name); this.tagName = this.nodeName = name; this.localName = localOf(name); this._ns = ns; this._xml = true; this.childNodes = new Nodes(); }
  get namespaceURI() { return this._ns; } get prefix() { const k = this.nodeName.indexOf(':'); return k > 0 ? this.nodeName.slice(0, k) : null; }
  _same() { return new XmlElement(this.ownerDocument, this.nodeName, this._ns); }
}
// <template>: what is written in it is in .content, not in the page.
class TemplateElement extends Element {
  constructor(doc, tag) { super(doc, tag); this.content = new Fragment(doc); }
  get innerHTML() { return this.content.childNodes.map(n => serialize(n)).join(''); }
  set innerHTML(v) { this.content.textContent = ''; for (const n of this._parsed(v === null ? '' : String(v))) { n.parentNode = null; this.content.appendChild(n); } }
  cloneNode(deep = false) { const c = super.cloneNode(deep); if (deep) c.content.appendChild(this.content.cloneNode(true)); return c; }
}

// An element in an <svg> (from the page's HTML, innerHTML or createElementNS): ui.js draws the shapes.
class SvgElement extends Element {
  constructor(doc, tag) { super(doc, tag); this.tagName = this.nodeName = SVG_CASE.get(this.localName) ?? tag; this._svg = true; }
  get namespaceURI() { return SVG_NS; }
  get ownerSVGElement() { for (let n = this.parentNode; n?._svg; n = n.parentNode) if (n.localName === 'svg') return n; return null; }
  get viewportElement() { return this.ownerSVGElement; }
  // The rules of a <style> in it, to read.
  get sheet() {
    if (this.localName !== 'style') return undefined;
    const cssRules = []; for (const [, name, body] of this.textContent.replace(/\/\*.*?\*\//gs, '').matchAll(/([^{}]+)\{([^{}]*)\}/g)) if (!name.trim().startsWith('@')) cssRules.push({type: 1, selectorText: name.trim(), style: declare(new Style(), body)});
    return {cssRules, ownerNode: this};
  }
}
const RAW_TEXT = new Set(['script', 'style']);
const escape = (s, quote) => { s = s.replace(/&/g, '&amp;').replace(/\u00a0/g, '&nbsp;'); return quote ? s.replace(/"/g, '&quot;') : s.replace(/</g, '&lt;').replace(/>/g, '&gt;'); };
function serialize(n, raw = false) {
  if (n.nodeType === 3) return raw ? n.data : escape(n.data); if (n.nodeType === 4) return `<![CDATA[${n.data}]]>`;
  const name = n._svg ? n.tagName : n.localName, attrs = [...n._attrs].map(([k, v]) => ` ${k}="${escape(v, true)}"`).join('');
  if (n.ownerDocument?._xml) return `<${n.nodeName}${attrs}` + (n.childNodes.length ? `>${n.childNodes.map(c => serialize(c)).join('')}</${n.nodeName}>` : '/>');
  return `<${name}${attrs}>` + (VOID.has(name) ? '' : n.innerHTML + `</${name}>`);
}

// What a text field has: its selection in UTF-16 units, _sel = [anchor, focus]. The visible UI (edit.js) edits and draws it.
const SELECTABLE = new Set(['text', 'search', 'tel', 'url', 'password', 'textarea']);
class TextField {
  _range2() { const n = this.value.length, [a, b] = this._sel ?? [0, 0]; return [Math.min(a, n), Math.min(b, n)]; }
  _selectable(what) { if (!SELECTABLE.has(this.type)) throw new DOMException(`${what}: the input element's type ('${this.type}') does not support selection.`, 'InvalidStateError'); }
  get selectionStart() { return SELECTABLE.has(this.type) ? Math.min(...this._range2()) : null; } set selectionStart(v) { this._selectable('selectionStart'); const e = Math.max(+v || 0, this.selectionEnd); this.setSelectionRange(v, e, this.selectionDirection); }
  get selectionEnd() { return SELECTABLE.has(this.type) ? Math.max(...this._range2()) : null; } set selectionEnd(v) { this._selectable('selectionEnd'); this.setSelectionRange(Math.min(this.selectionStart, +v || 0), v, this.selectionDirection); }
  get selectionDirection() { if (!SELECTABLE.has(this.type)) return null; const [a, b] = this._range2(); return b < a && !this._mouse ? 'backward' : 'forward'; } set selectionDirection(v) { this._selectable('selectionDirection'); this.setSelectionRange(this.selectionStart, this.selectionEnd, v); }
  setSelectionRange(a, b, direction) {
    this._selectable('setSelectionRange'); const n = this.value.length; b = Math.min(Math.max(0, Math.trunc(+b) || 0), n); a = Math.min(Math.max(0, Math.trunc(+a) || 0), b);
    this._select(...direction === 'backward' ? [b, a] : [a, b]);
  }
  // The selection changed by the page or the user: 'select' comes in a task of its own, for one that holds text.
  _select(a, b) {
    const [p, q] = this._range2(); this._mouse = false; this._sel = [a, b]; if (p === a && q === b) return;
    this.ownerDocument._selectionMoved?.(this);
    if (a !== b && !this._telling) { this._telling = true; setTimeout(() => { this._telling = false; this.dispatchEvent(d => d.makeEvent('select', {cancelable: false})); }, 0); }
  }
  select() { this._select(0, this.value.length); }
  setRangeText(text, start, end, mode = 'preserve') {
    this._selectable('setRangeText'); text = String(text); let a = this.selectionStart, b = this.selectionEnd; const n = this.value.length;
    if (start === undefined) { start = a; end = b; } start = Math.min(Math.max(0, start | 0), n); end = Math.min(Math.max(0, end | 0), n); if (start > end) throw new DOMException('setRangeText: the start is after the end', 'IndexSizeError');
    this._put(this.value.slice(0, start) + text + this.value.slice(end)); const to = start + text.length, d = text.length - (end - start);
    if (mode === 'select') [a, b] = [start, to]; else if (mode === 'start') a = b = start; else if (mode === 'end') a = b = to;
    else { if (a > end) a += d; else if (a > start) a = start; if (b > end) b += d; else if (b > start) b = to; }
    this._select(a, b);
  }
  // A value from the page: the cursor goes to its end when it is another one.
  _setValue(v) { const before = this.value; this._put(v); if (this.value !== before) { const n = this.value.length; this._sel = [n, n]; this._mouse = false; } }
  _put(v) { tree.version++; this._value = v; this._typed = false; this.ownerDocument._valueSet?.(this); }
  get textLength() { return this.value.length; }
}
// Constraint validation: what a form checks before it submits.
class Checked {
  get form() { const id = this.getAttribute('form'); return id ? this.ownerDocument.getElementById(id) : this.closest('form'); }
  get willValidate() { return !this.hasAttribute('disabled') && !this.hasAttribute('readonly') && !['hidden', 'button', 'reset'].includes(this.type); }
  setCustomValidity(m) { this._custom = String(m); }
  get validity() {
    const v = String(this.value ?? ''), t = this.type, n = parseFloat(v), at = k => this.getAttribute(k), one = k => { const x = parseFloat(at(k)); return Number.isFinite(x) ? x : null; }, box = t === 'checkbox' || t === 'radio', num = t === 'number' || t === 'range', r = {};
    r.valueMissing = this.hasAttribute('required') && (t === 'checkbox' ? !this.checked : t === 'radio' ? !(this.form ?? this.ownerDocument.body)._controls?.().some(e => e.type === 'radio' && e.getAttribute('name') === at('name') && e.checked) && !this.checked : v === '');
    r.badInput = t === 'number' && v === '' && !!this._value; if (r.badInput) r.valueMissing = false;
    r.typeMismatch = v !== '' && (t === 'email' ? !v.split(this.hasAttribute('multiple') ? ',' : '\0').every(x => /^[\w.!#$%&'*+\/=?^`{|}~-]+@[a-z\d](?:[a-z\d-]*[a-z\d])?(?:\.[a-z\d](?:[a-z\d-]*[a-z\d])?)*$/i.test(x.trim())) : t === 'url' && !URL.canParse(v));
    r.patternMismatch = false; if (v !== '' && at('pattern') !== null && (SELECTABLE.has(t) || t === 'email')) try { r.patternMismatch = !new RegExp('^(?:' + at('pattern') + ')$', 'v').test(v); } catch { }
    const text = SELECTABLE.has(t) || t === 'email'; r.tooShort = text && !!this._typed && v !== '' && v.length < (one('minlength') ?? 0); r.tooLong = text && !!this._typed && v.length > (one('maxlength') ?? Infinity);
    r.rangeUnderflow = num && v !== '' && n < (one('min') ?? -Infinity); r.rangeOverflow = num && v !== '' && n > (one('max') ?? Infinity);
    const step = at('step') === 'any' ? 0 : one('step') > 0 ? one('step') : 1, from = one('min') ?? 0; r.stepMismatch = t === 'number' && v !== '' && step > 0 && !box && Math.abs((n - from) / step - Math.round((n - from) / step)) > 1e-7;
    r.customError = !!this._custom; r.valid = !this.willValidate || !Object.values(r).some(Boolean); return r;
  }
  get validationMessage() { const v = this.validity; if (v.valid) return ''; return this._custom || Object.keys(v).find(k => v[k]); }
  checkValidity() { const ok = this.validity.valid; if (!ok) this.dispatchEvent(d => d.makeEvent('invalid', {bubbles: false})); return ok; }
  reportValidity() { const ok = this.checkValidity(); if (!ok) this.focus(); return ok; }
}
class TextArea extends Element {
  constructor(doc, tag) { super(doc, tag); this._value = null; }
  get type() { return 'textarea'; }
  get defaultValue() { return this.textContent.replace(/^\r?\n/, ''); } set defaultValue(v) { this.textContent = String(v); }
  get value() { return (this._value ?? this.defaultValue).replace(/\r\n?/g, '\n'); } set value(v) { this._setValue(v === null ? '' : String(v)); }
}
class Form extends Element {
  // The fields in the form and those that name it.
  _controls() { return [...this.ownerDocument.documentElement._walk()].filter(e => ['input', 'select', 'textarea', 'button'].includes(e.localName) && e.form === this); }
  get elements() { const l = this._controls().filter(e => e.type !== 'image'); for (const e of l) for (const k of [e.id, e.getAttribute('name')]) if (k && !(k in l)) l[k] = e; l.namedItem = k => l.find(e => e.id === k || e.getAttribute('name') === k) ?? null; l.item = i => l[i] ?? null; return l; }
  get length() { return this.elements.length; }
  checkValidity() { return this._controls().filter(e => e.validity && !e.checkValidity()).length === 0; }
  reportValidity() { const ok = this.checkValidity(); if (!ok) this._controls().find(e => e.validity && !e.validity.valid)?.focus(); return ok; }
  // As pressing its button does: the check, then 'submit'. There is no page to go to: a submit that no listener prevents is named.
  requestSubmit(submitter = null) {
    if (this._sending) return; this._sending = true;
    try {
      if (!this.hasAttribute('novalidate') && !submitter?.hasAttribute('formnovalidate') && !this.reportValidity()) { this.ownerDocument._notes.add('JS_FORM_INVALID: a form was not submitted because a field is not valid (no message is drawn; the first such field takes the focus)'); return; }
      if (this.dispatchEvent(d => d.makeEvent('submit', {submitter}))) {
        // <form method="dialog">: the dialog around it closes with the value of the button.
        if ((submitter?.getAttribute('formmethod') ?? this.getAttribute('method') ?? '').toLowerCase() === 'dialog') this.closest('dialog')?.close(submitter?.getAttribute('value') ?? undefined); else this.submit();
      }
    } finally { this._sending = false; }
  }
  submit() { if ((this.getAttribute('method') ?? '').toLowerCase() === 'dialog') { this.closest('dialog')?.close(); return; } this.ownerDocument._notes.add('JS_FORM_SUBMIT_UNSUPPORTED: a form was submitted without preventDefault() (a browser would load another page; nothing happens here)'); }
  reset() {
    if (!this.dispatchEvent(d => d.makeEvent('reset', {}))) return;
    tree.version++; for (const e of this._controls()) if (e.localName === 'select') { e._selected = null; } else if (e.localName !== 'button') { if (e._setValue) e._setValue(e.defaultValue); e._value = null; if (e.localName === 'input') e._checked = undefined; }
  }
}
class Input extends Element {
  constructor(doc, tag) { super(doc, tag); this._value = null; }
  get value() {
    const raw = this._value ?? this.getAttribute('value');
    // J21b: HTML value sanitization of range (below) and number (a valid floating-point number, else "").
    if (this.type === 'number') return /^-?(\d+(\.\d+)?|\.\d+)([eE][+-]?\d+)?$/.test(raw ?? '') ? raw : '';
    return this.type === 'range' ? this._range(raw) : raw ?? '';
  }
  set value(v) {
    v = v === null ? '' : String(v); if (this.type !== 'range' && this.type !== 'checkbox' && this.type !== 'radio') v = v.replace(/[\r\n]/g, '');
    if (this.type === 'number' && !/^-?(\d+(\.\d+)?|\.\d+)([eE][+-]?\d+)?$/.test(v)) v = '';
    this._setValue(v);
  }
  // J21b: a number input's or a range's value as a number (NaN when empty), and setting it sets the value.
  get valueAsNumber() { const v = this.value; return v === '' ? NaN : +v; }
  set valueAsNumber(v) { if (this.type !== 'number' && this.type !== 'range') throw new DOMException('valueAsNumber is not settable for type ' + this.type, 'InvalidStateError'); this.value = Number.isFinite(v) ? String(v) : ''; }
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
  // J21b: selecting an option selects it in its <select>; unselecting the selected one leaves the select's default (the first).
  set selected(v) { const s = this.closest('select'); if (!s) return; tree.version++; if (v) s._selected = this; else if (this.selected) s._selected = null; }
}
class Select extends Element {
  constructor(doc, tag) { super(doc, tag); this._selected = null; }
  get options() { return this.getElementsByTagName('option'); }
  get selectedIndex() {
    const o = this.options;
    if (this._selected === null) return o.length ? 0 : -1; // a single-select shows its first option by default
    return o.indexOf(this._selected);
  }
  set selectedIndex(i) { tree.version++; this._selected = this.options[i] || null; if (!this._selected) this._selected = undefined; }
  get value() { const i = this.selectedIndex; return i >= 0 ? this.options[i].value : ''; }
  set value(v) { tree.version++; this._selected = this.options.find(o => o.value === String(v)) || undefined; }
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
  // In fullscreen the window's; the visible UI (ui.js) gives the size of the page's CSS.
  get clientWidth() { return this.ownerDocument.fullscreenElement === this ? globalThis.innerWidth : this._cssSize?.(0) ?? (parseFloat(this.style.width) || this.width); }
  get clientHeight() { return this.ownerDocument.fullscreenElement === this ? globalThis.innerHeight : this._cssSize?.(1) ?? (parseFloat(this.style.height) || this.height); }
  get offsetWidth() { return this.clientWidth; } get offsetHeight() { return this.clientHeight; }
  getBoundingClientRect() { const w = this.clientWidth, h = this.clientHeight; return {left: 0, top: 0, x: 0, y: 0, width: w, height: h, right: w, bottom: h}; }
  getContext(kind, attrs) {
    if (this._kind && this._kind !== kind) return null;
    if (this._ctx) return this._ctx;
    if (kind === '2d') { this._kind = kind; tree.version++; this._ctx = new Context2D(this); return this._ctx; }
    if (kind === 'webgl2') { this._kind = kind; tree.version++; this._ctx = this.ownerDocument._makeGl(this, attrs); return this._ctx; }
    throw Error('canvas.getContext("' + kind + '") is not in the Engine.Js browser surface (webgl2, 2d)');
  }
  // Un-premultiplied RGBA, top row first: what texImage2D receives from a 2D canvas.
  __pixels() { if (this._kind !== '2d') throw Error('texImage2D from a canvas without a 2D context is not in the Engine.Js browser surface'); return this._ctx.pixels(); }
}
// <img>: src is read and decoded off the current call (the engine's WIC decoder, js/../JsWebGl2Host decodeImage), then
// 'load' (or 'error') fires as in a browser. As a texImage2D source it gives RGBA8, not premultiplied, top row first, like
// a canvas; UNPACK_FLIP_Y / UNPACK_PREMULTIPLY_ALPHA then apply as to array data.
class ImageElement extends Element {
  constructor(doc, tag) { super(doc, tag); this._src = ''; this._data = this._bytes = this._encoded = null; this._again = false; this._w = 0; this._h = 0; this._done = true; this._gen = 0; this.crossOrigin = null; this.decoding = 'auto'; }
  get src() { return this._src; }
  set src(v) { this.setAttribute('src', v); }
  // src in the page's HTML, setAttribute('src') and the property load alike.
  setAttribute(n, v) { super.setAttribute(n, v); if (String(n).toLowerCase() === 'src') this._load(v); }
  _load(v) {
    const gen = ++this._gen, doc = this.ownerDocument; if (doc._inert) { this._src = String(v); return; }
    let url; try { url = new URL(String(v), doc._baseUrl); } catch { url = null; }
    this._src = url ? url.href : String(v); this._done = false; this._vector = null; this._data = this._bytes = this._encoded = null; this._again = false; this._w = this._h = 0;
    const pending = url && resource(url);
    const load = async () => {
      let error = null;
      try {
        if (!pending) throw Error('not a URL');
        const {bytes, type} = await pending;
        if (gen !== this._gen) return;
        if (/^image\/svg\+xml/i.test(type)) this._draw(new TextDecoder().decode(bytes));
        else { const r = decodeImage(bytes); this._data = r.data; this._w = r.width; this._h = r.height; this._bytes = bytes; }
      } catch (e) { error = e; }
      if (gen !== this._gen) return;
      this._done = true; tree.version++;
      if (error) console.error('JS_IMAGE_LOAD_FAILED: ' + displayUrl(this._src) + ': ' + displayError(error.message || error));
      this.dispatchEvent(d => d.makeEvent(error ? 'error' : 'load', {}));
    };
    queueMicrotask(load);
  }
  // An SVG file: a document of its own, drawn by ui.js at the size it is shown, and at its natural one for a texture.
  _draw(text) {
    if (!this.ownerDocument._drawSvg) throw Error('an SVG file is drawn by the HTML screen (JsGameOptions.HtmlUi), which is off');
    const xml = new XmlDocument(text, 'image/svg+xml'), root = xml.documentElement; if (xml._error || !root._svg || root.localName !== 'svg') throw Error('not an SVG file: ' + (xml._error ?? 'its root is <' + root.nodeName + '>' + (root.localName === 'svg' ? ' without xmlns="http://www.w3.org/2000/svg"' : '')));
    this._vector = this.ownerDocument._drawSvg(root); this._w = this._vector.width; this._h = this._vector.height;
  }
  _moved() { if (this.hasAttribute('src') && !this.ownerDocument._inert) this._load(this.getAttribute('src')); }
  get complete() { return this._done; }
  get naturalWidth() { return this._w; } get naturalHeight() { return this._h; }
  get width() { return this.hasAttribute('width') ? +this.getAttribute('width') : this._w; } set width(v) { this.setAttribute('width', v); }
  get height() { return this.hasAttribute('height') ? +this.getAttribute('height') : this._h; } set height(v) { this.setAttribute('height', v); }
  decode() { return this._done ? (this._data || this._encoded || this._vector ? Promise.resolve() : Promise.reject(Error('EncodingError'))) : new Promise((ok, no) => {
    const f = ev => { this.removeEventListener('load', f); this.removeEventListener('error', f); ev.type === 'load' ? ok() : no(Error('EncodingError')); };
    this.addEventListener('load', f); this.addEventListener('error', f); }); }
  __pixels() {
    if (this._vector) return this._vector.pixels(this._w, this._h);
    if (!this._data && this._encoded) {
      const r = decodeImage(this._encoded);
      this._data = r.data; this._encoded = null; this._again = true; // used again: kept from now on
    }
    if (!this._data) throw Error('texImage2D from an <img> that has not loaded (' + displayUrl(this._src) + ')');
    return this._data;
  }
  // The GPU has the pixels now, and a page seldom needs them again: a large image goes back to its encoded bytes, as browsers do.
  // The upload has its own copy; transfer(0) frees the pixels now rather than at the next full garbage collection.
  __uploaded() { if (this._data && !this._again && this._bytes && this._data.length >= 1 << 18) { this._encoded = this._bytes; this._data.buffer.transfer?.(0); this._data = null; } }
}
for (const c of [Input, TextArea]) adopt(c, TextField); for (const c of [Input, TextArea, Select]) adopt(c, Checked);
// new FormData(form, submitter): the fields that have a name, as they would be sent.
const PlainFormData = globalThis.FormData;
const FormFields = PlainFormData && class FormData extends PlainFormData {
  constructor(form, submitter) {
    super(); if (!form) return;
    for (const e of form._controls()) {
      const name = e.getAttribute('name'), t = e.type; if (!name || e.hasAttribute('disabled') || (e.localName === 'button' || ['button', 'submit', 'reset', 'image'].includes(t)) && e !== submitter) continue;
      if (t === 'checkbox' || t === 'radio') { if (e.checked) this.append(name, e.getAttribute('value') ?? 'on'); } else if (t !== 'file') this.append(name, String(e.value).replace(/\n/g, e.localName === 'textarea' ? '\r\n' : ' '));
    }
  }
};
class Button extends Element { get form() { const id = this.getAttribute('form'); return id ? this.ownerDocument.getElementById(id) : this.closest('form'); } get value() { return this.getAttribute('value') ?? ''; } set value(v) { this.setAttribute('value', v); } }
const PLAIN = plainElements(Element);
const {HTMLMediaElement, HTMLVideoElement, HTMLAudioElement, HTMLSourceElement} = mediaElements(Element);
// Tables from a script: rows, cells, insertRow, insertCell, createTHead...
const kids = (el, ...names) => el.children.filter(c => names.includes(c.localName)), IndexError = () => new DOMException('The index is not in the table', 'IndexSizeError');
const insertAt = (el, list, tag, at) => { if (at < -1 || at > list.length) throw IndexError(); const n = el.ownerDocument.createElement(tag), to = at === -1 ? null : list[at]; if (to) to.parentNode.insertBefore(n, to); else (list.at(-1)?.parentNode ?? el).appendChild(n); return n; };
const deleteAt = (list, at) => { if (at < -1 || at >= list.length) throw IndexError(); list.at(at)?.remove(); };
const listed = a => Object.defineProperty(a, 'item', {value: i => a[i] ?? null});
class TableSection extends Element { get rows() { return listed(kids(this, 'tr')); } insertRow(at = -1) { return insertAt(this, this.rows, 'tr', at); } deleteRow(at) { deleteAt(this.rows, at); } }
class TableRow extends Element {
  get cells() { return listed(kids(this, 'td', 'th')); } insertCell(at = -1) { return insertAt(this, this.cells, 'td', at); } deleteCell(at) { deleteAt(this.cells, at); }
  get sectionRowIndex() { return this.parentNode?.rows?.indexOf(this) ?? -1; } get rowIndex() { const t = this.closest('table'); return t ? t.rows.indexOf(this) : -1; }
}
const spans = name => ({get() { const v = parseInt(this.getAttribute(name)); return v > 0 || v === 0 && name === 'rowspan' ? v : 1; }, set(v) { this.setAttribute(name, v); }, enumerable: true, configurable: true});
class TableCell extends Element { get cellIndex() { return this.parentNode?.cells?.indexOf(this) ?? -1; } }
Object.defineProperties(TableCell.prototype, {colSpan: spans('colspan'), rowSpan: spans('rowspan')});
class Table extends Element {
  get tBodies() { return listed(kids(this, 'tbody')); } get tHead() { return kids(this, 'thead')[0] ?? null; } get tFoot() { return kids(this, 'tfoot')[0] ?? null; } get caption() { return kids(this, 'caption')[0] ?? null; }
  get rows() { const own = l => l.flatMap(c => c.localName === 'tr' ? [c] : c.rows); return listed([...own(kids(this, 'thead')), ...own(kids(this, 'tbody', 'tr')), ...own(kids(this, 'tfoot'))]); }
  insertRow(at = -1) { const l = this.rows; return l.length || at > 0 || at < -1 ? insertAt(this, l, 'tr', at) : (this.tBodies.at(-1) ?? this.createTBody()).insertRow(); }
  deleteRow(at) { deleteAt(this.rows, at); }
  createCaption() { return this.caption ?? this.insertBefore(this.ownerDocument.createElement('caption'), this.firstChild); } deleteCaption() { this.caption?.remove(); }
  createTHead() { return this.tHead ?? this.insertBefore(this.ownerDocument.createElement('thead'), this.children.find(c => !['caption', 'colgroup'].includes(c.localName)) ?? null); } deleteTHead() { this.tHead?.remove(); }
  createTBody() { return this.insertBefore(this.ownerDocument.createElement('tbody'), this.tBodies.at(-1)?.nextSibling ?? null); }
  createTFoot() { return this.tFoot ?? this.appendChild(this.ownerDocument.createElement('tfoot')); } deleteTFoot() { this.tFoot?.remove(); }
}
const CLASSES = {...PLAIN.tags, table: Table, thead: TableSection, tbody: TableSection, tfoot: TableSection, tr: TableRow, td: TableCell, th: TableCell, video: HTMLVideoElement, audio: HTMLAudioElement, source: HTMLSourceElement, textarea: TextArea, form: Form, button: Button, input: Input, option: OptionElement, select: Select, canvas: Canvas, img: ImageElement, template: TemplateElement};

// J21b: reflected attributes (HTML's IDL attributes): each property reads and writes its content attribute, with the
// browser's name and conversion (a string, a boolean for presence, an enumerated or integer value with its default).
function reflect(cls, prop, get, set) { Object.defineProperty(cls.prototype, prop, {get, set, enumerable: true, configurable: true}); }
const reflectString = (cls, prop, attr = prop.toLowerCase()) =>
  reflect(cls, prop, function () { return this.getAttribute(attr) ?? ''; }, function (v) { this.setAttribute(attr, String(v)); });
const reflectBool = (cls, prop, attr = prop.toLowerCase()) =>
  reflect(cls, prop, function () { return this.hasAttribute(attr); }, function (v) { v ? this.setAttribute(attr, '') : this.removeAttribute(attr); });
for (const p of ['title', 'lang', 'accessKey']) reflectString(Element, p);
for (const p of ['autofocus', 'inert']) reflectBool(Element, p);
reflect(Element, 'dir', function () { const v = (this.getAttribute('dir') ?? '').toLowerCase(); return v === 'ltr' || v === 'rtl' || v === 'auto' ? v : ''; },
  function (v) { this.setAttribute('dir', String(v)); });
// tabIndex: the attribute as an integer, else 0 for the elements a browser focuses by default and -1 for others (Chrome).
const FOCUSABLE = new Set(['a', 'area', 'button', 'frame', 'iframe', 'input', 'object', 'select', 'textarea', 'summary']);
reflect(Element, 'tabIndex', function () { const v = /^\s*[+-]?\d+/.exec(this.getAttribute('tabindex') ?? ''); return v ? parseInt(v[0], 10) : FOCUSABLE.has(this.localName) ? 0 : -1; },
  function (v) { this.setAttribute('tabindex', String(Math.trunc(Number(v)) || 0)); });
// draggable: "true" / "false", else true for <img> and <a href>, false for others.
reflect(Element, 'draggable', function () { const v = (this.getAttribute('draggable') ?? '').toLowerCase(); return v === 'true' ? true : v === 'false' ? false : this.localName === 'img' || (this.localName === 'a' && this.hasAttribute('href')); },
  function (v) { this.setAttribute('draggable', v ? 'true' : 'false'); });
// <input>: type (an unknown or missing type reads "text", as in a browser), the string and boolean attributes, defaultValue.
const INPUT_TYPES = new Set(['text', 'search', 'tel', 'url', 'email', 'password', 'date', 'month', 'week', 'time', 'datetime-local', 'number', 'range', 'color', 'checkbox', 'radio', 'file', 'submit', 'image', 'reset', 'button', 'hidden']);
reflect(Input, 'type', function () { const v = (this.getAttribute('type') ?? '').toLowerCase(); return INPUT_TYPES.has(v) ? v : 'text'; }, function (v) { this.setAttribute('type', String(v)); });
for (const p of ['min', 'max', 'step', 'name', 'placeholder', 'pattern', 'autocomplete']) reflectString(Input, p);
for (const p of ['name', 'placeholder', 'autocomplete', 'wrap']) reflectString(TextArea, p);
for (const p of ['name', 'autocomplete', 'action']) reflectString(Form, p); reflectBool(Form, 'noValidate');
for (const p of ['inputMode', 'enterKeyHint']) reflectString(Element, p);
for (const p of ['disabled', 'readOnly', 'required']) reflectBool(TextArea, p);
reflectString(Button, 'name'); reflectBool(Button, 'disabled');
reflect(Button, 'type', function () { const v = (this.getAttribute('type') ?? '').toLowerCase(); return v === 'button' || v === 'reset' ? v : 'submit'; }, function (v) { this.setAttribute('type', String(v)); });
const reflectNumber = (cls, prop, initial, least = 0) => reflect(cls, prop, function () { const v = parseInt(this.getAttribute(prop.toLowerCase())); return v >= least ? v : initial; }, function (v) { this.setAttribute(prop.toLowerCase(), String(Math.trunc(+v) || 0)); });
for (const c of [Input, TextArea]) for (const p of ['maxLength', 'minLength']) reflectNumber(c, p, -1); reflectNumber(Input, 'size', 20, 1); reflectNumber(TextArea, 'rows', 2, 1); reflectNumber(TextArea, 'cols', 20, 1);
reflectString(Input, 'defaultValue', 'value');
for (const [p, a] of [['disabled', 'disabled'], ['readOnly', 'readonly'], ['required', 'required'], ['multiple', 'multiple'], ['defaultChecked', 'checked']]) reflectBool(Input, p, a);
for (const p of ['name']) reflectString(Select, p);
reflectBool(Select, 'disabled');
reflectBool(OptionElement, 'disabled');
reflectBool(OptionElement, 'defaultSelected', 'selected');
reflect(OptionElement, 'label', function () { return this.getAttribute('label') ?? this.textContent; }, function (v) { this.setAttribute('label', String(v)); });

class Document extends Target {
  constructor(makeGl) {
    super();
    this._makeGl = makeGl; this._capture = new Map(); this._lost = []; this._notes = new Set();
    this.nodeType = 9; this.nodeName = '#document'; this.childNodes = []; this.parentNode = null;
    this.documentElement = this.createElement('html'); this.documentElement.parentNode = this; this.childNodes.push(this.documentElement);
    this.head = this.documentElement.appendChild(this.createElement('head'));
    this.body = this.documentElement.appendChild(this.createElement('body'));
    this.pointerLockElement = null; this.exitPointerLock = () => { };
    this._full = []; // the elements in fullscreen, the last one on top
    this._top = []; // the open modal dialogs, the last one on top
    this.contentType = 'text/html';
    this._active = this.body; this.hidden = false; this.visibilityState = 'visible'; this.readyState = 'loading'; this.title = '';
    this.currentScript = null; // J21b: the classic <script> element while it runs (scripts.js), else null (as for modules)
  }
  createElement(tag) { const C = CLASSES[tag.toLowerCase()] || Element; return new C(this, tag); }
  // J21b: the page is parsed before its scripts run, so text written into the parser cannot land where a browser puts it.
  write() { throw Error('JS_DOCUMENT_WRITE_UNSUPPORTED: document.write() (the engine parses the whole page before its scripts run, so written text has no place in the parser; build the elements with createElement and appendChild)'); }
  writeln() { this.write(); }
  get activeElement() { return this._active?.isConnected ? this._active : this.body; }
  // What takes the focus: a control that is not disabled, a link, or anything with a tabindex, when it is shown (_shown: ui.js).
  _canFocus(el) { const t = el.localName; return el.isConnected && !this._isInert(el) && !el.hasAttribute('disabled') && el.type !== 'hidden' && (/^\s*[+-]?\d/.test(el.getAttribute('tabindex') ?? '') || (t === 'a' || t === 'area' ? el.hasAttribute('href') : FOCUSABLE.has(t))) && (!this._shown || this._shown(el)); }
  // Behind a modal dialog, or in an element with 'inert': it takes no focus and no pointer.
  _isInert(el) { const m = this._top.at(-1); if (m && !m.contains(el)) return true; for (; el?.nodeType === 1; el = el.parentNode) { if (el._attrs.has('inert')) return true; if (el === m) break; } return false; }
  _changed() { tree.version++; }
  // Moves the focus (to the body: takes it away) with Chrome's events; _leave: what the visible UI does first (change, an open composition).
  _focus(el) {
    const old = this._active; if (old === el) return; this._leave?.(old); if (this._active !== old) return;
    const body = this.body, tell = (type, to, other) => this._dispatch(this.makeEvent(type, {cancelable: false, relatedTarget: other === body ? null : other}), to), here = to => this._active === el && to !== body;
    this._active = el; tree.version++;
    if (old !== body && old) { tell('blur', old, el); if (this._active === el) tell('focusout', old, el); }
    if (here(el)) { this._entered?.(el); tell('focus', el, old); if (here(el)) tell('focusin', el, old); }
  }
  createElementNS(ns, tag) { return ns === SVG_NS ? new SvgElement(this, String(tag)) : this._xml && ns !== HTML_NS ? new XmlElement(this, String(tag), ns || null) : Document.prototype.createElement.call(this, tag); }
  get fullscreenElement() { return this._full.at(-1) ?? null; } get webkitFullscreenElement() { return this.fullscreenElement; }
  get fullscreenEnabled() { return !!this._fullHost; } get webkitFullscreenEnabled() { return this.fullscreenEnabled; }
  webkitExitFullscreen() { this.exitFullscreen().catch(() => { }); }
  exitFullscreen() { return this._exitFull ? this._exitFull() : Promise.reject(new TypeError('Document not active')); }
  _requestFull(el) {
    console.error('JS_FULLSCREEN_UNSUPPORTED: requestFullscreen() (this window does not go fullscreen; document.fullscreenEnabled is false)');
    queueMicrotask(() => this._dispatch(this.makeEvent('fullscreenerror', {cancelable: false}), el.isConnected ? el : this));
    const p = Promise.reject(new TypeError('Fullscreen is not supported by Engine.Js here')); p.catch(() => { }); return p;
  }
  dispatchEvent(ev) { return this._dispatch(typeof ev === 'function' ? ev(this) : ev, this); }
  createTextNode(t) { return new Text(String(t)); }
  createDocumentFragment() { return new Fragment(this); }
  importNode(n, deep = false) { const c = n.cloneNode(deep); moveTo(c, this); return c; }
  adoptNode(n) { n.remove?.(); moveTo(n, this); return n; }
  getElementById(id) { for (const e of this.documentElement._walk()) if (e.id === id) return e; return null; }
  querySelectorAll(s) { const fs = compile(s); return [this.documentElement, ...this.documentElement._walk()].filter(e => fs.some(f => f(e))); }
  querySelector(s) { return this.querySelectorAll(s)[0] || null; }
  getElementsByClassName(names) { return withClasses([this.documentElement, ...this.documentElement._walk()], names); }
  *_all() { yield this.documentElement; yield* this.documentElement._walk(); }
  getElementsByTagName(t) { return tagged(this._all(), t); }
  getElementsByTagNameNS(ns, local) { return taggedNS(this._all(), ns, local); }
  get defaultView() { return this._inert ? null : globalThis; }
  makeEvent(type, props) {
    return dress(Object.assign({type, bubbles: !NO_BUBBLE.has(type), cancelable: true, defaultPrevented: false, _stopped: false, _immediate: false, timeStamp: performance.now(), isTrusted: true, target: null, currentTarget: null, eventPhase: 0, _path: null,
      preventDefault() { if (this.cancelable) this.defaultPrevented = true; }, stopPropagation() { this._stopped = true; }, stopImmediatePropagation() { this._stopped = this._immediate = true; },
      composedPath() { return this._path || []; },
      pointerId: 1, pointerType: 'mouse', isPrimary: true, button: 0, buttons: 0, clientX: 0, clientY: 0, offsetX: 0, offsetY: 0, pageX: 0, pageY: 0, screenX: 0, screenY: 0,
      movementX: 0, movementY: 0, detail: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false,
      key: '', code: '', repeat: false, location: 0}, type === 'wheel' ? {deltaX: 0, deltaY: 0, deltaZ: 0, deltaMode: 0} : null, props));
  }
  // window -> document -> ancestors -> target (capture), the target, then back up (bubble). on<type> handlers run
  // with the listeners of their object (at the target and while bubbling).
  _dispatch(ev, target) {
    ev = readied(ev); const win = globalThis.__pageWindow, path = [];
    for (let n = target; n; n = n.parentNode) path.push(n);
    if (path[path.length - 1] === this && !this._inert) path.push(win);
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

// new DOMParser().parseFromString(text, type): a document of its own, where nothing runs, loads or is shown.
class DOMParser {
  parseFromString(text, type) {
    if (type === 'text/html') { const doc = new Document(null); doc._inert = true; parse(String(text), doc); doc.readyState = 'complete'; return doc; }
    if (!['text/xml', 'application/xml', 'application/xhtml+xml', 'image/svg+xml'].includes(type)) throw new TypeError(`Failed to execute 'parseFromString' on 'DOMParser': The provided value '${type}' is not a valid enum value of type SupportedType.`);
    return new XmlDocument(String(text), type);
  }
}
class XmlDocument extends Document {
  constructor(text, type) {
    super(null); this._inert = this._xml = true; this.contentType = type; this.readyState = 'complete'; this.head = this.body = this._active = null;
    const element = (name, attributes, ns) => {
      const el = ns === SVG_NS || ns === HTML_NS ? this.createElementNS(ns, localOf(name)) : new XmlElement(this, name, ns);
      if (el instanceof XmlElement === false) { el.nodeName = el.tagName = name; el.childNodes = new Nodes(); el._xml = true; }
      for (const [n, v] of attributes) el.setAttribute(n, v);
      if (ns === SVG_NS && el.hasAttribute('style')) declare(el.style, el.getAttribute('style'));
      return el;
    };
    let {root, error} = parseXml(text, {element, text: t => new Text(t), cdata: t => new CData(t)});
    this._error = error;
    if (error) { // Chrome's report: in the root as far as it was read, or in a page of its own
      const report = element('parsererror', [['style', 'display: block; white-space: pre; border: 2px solid #c77; padding: 0 1em 0 1em; margin: 1em; background-color: #fdd; color: black']], HTML_NS);
      for (const [tag, t] of [['h3', 'This page contains the following errors:'], ['div', error + '\n'], ['h3', 'Below is a rendering of the page up to the first error.']]) report.appendChild(element(tag, tag === 'div' ? [['style', 'font-family:monospace;font-size:12px']] : [], HTML_NS)).textContent = t;
      if (root) root.insertBefore(report, root.firstChild); else { root = element('html', [], HTML_NS); const body = root.appendChild(element('body', [], HTML_NS)); body.appendChild(report); }
    }
    this.documentElement = root; root.parentNode = this; this.childNodes = new Nodes(); this.childNodes.push(root);
  }
  get textContent() { return null; } hasChildNodes() { return !!this.documentElement; } get firstChild() { return this.documentElement; } get children() { return [this.documentElement]; } get firstElementChild() { return this.documentElement; }
  createElement(tag) { return this.contentType === 'application/xhtml+xml' ? super.createElement(tag) : new XmlElement(this, String(tag), null); }
}

// Minimal HTML parser: start/end tags with attributes, text, comments, doctype, void and raw-text elements.
// html/head/body tags merge into the document's own; without them <head> and <body> are implied, as in a browser. No implied end tags beyond the end-tag search.
// into: the element whose content it is (innerHTML), whose scripts do not run.
const TABLE_PARTS = new Set(['caption', 'colgroup', 'col', 'thead', 'tbody', 'tfoot', 'tr', 'td', 'th']);
const HEAD = new Set(['meta', 'title', 'style', 'link', 'script', 'base', 'template', 'noscript']);
function parse(html, doc, into) {
  const stack = [into ?? doc.documentElement];
  const top = () => stack[stack.length - 1], put = n => (top() instanceof TemplateElement ? top().content : top()).appendChild(n);
  let i = 0, inBody = false;
  // Where content outside <head> and <body> belongs: the body once it has begun, or with the first thing that is not for the head.
  const place = name => {
    if (into || top() !== doc.documentElement && top() !== doc.head || name === 'html' || name === 'head') return;
    if (name === 'body' || inBody || !HEAD.has(name)) { inBody = true; stack.length = 1; if (name !== 'body') stack.push(doc.body); } else if (top() !== doc.head) { stack.length = 1; stack.push(doc.head); }
  };
  // The parts of a table: a part ends the ones it cannot be in, gets the <tbody> and <tr> it needs, and is left out where there is no table.
  const part = name => {
    if (into?.localName === 'template' && stack.length === 1 || top() instanceof TemplateElement) return true;
    let k = stack.length - 1; while (k >= 0 && !(TABLE_PARTS.has(stack[k].localName) || stack[k].localName === 'table' || stack[k] instanceof TemplateElement)) k--;
    if (k < 0) return false;
    const cell = name === 'td' || name === 'th', home = cell ? ['tr'] : name === 'tr' ? ['tbody', 'thead', 'tfoot'] : name === 'col' ? ['colgroup', 'table'] : ['table'];
    let n = k; while (n > 0 && !home.includes(stack[n].localName) && stack[n].localName !== 'table' && !(cell && ['tbody', 'thead', 'tfoot'].includes(stack[n].localName)) && !(stack[n] instanceof TemplateElement)) n--;
    stack.length = n + 1;
    const add = tag => { const e = doc.createElement(tag); put(e); stack.push(e); };
    if ((cell || name === 'tr') && top().localName === 'table') add('tbody');
    if (cell && ['tbody', 'thead', 'tfoot'].includes(top().localName)) add('tr');
    return true;
  };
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
      const attrs = [], svg = name === 'svg' || top()._svg && !['foreignobject', 'title', 'desc'].includes(top().localName); let empty = false;
      const re = /\s*([^\s=\/>]+)(?:\s*=\s*("[^"]*"|'[^']*'|[^\s>]+))?|\s*(\/?>)/y;
      for (;;) {
        re.lastIndex = i; const a = re.exec(html); if (!a) throw Error('HTML: cannot read the tag <' + name + '> at ' + i);
        i = re.lastIndex;
        if (a[3]) { empty = svg && a[3] === '/>'; break; }
        attrs.push([svg ? SVG_CASE.get(a[1].toLowerCase()) ?? a[1].toLowerCase() : a[1].toLowerCase(), a[2] === undefined ? '' : decode(a[2].replace(/^["']|["']$/g, ''))]);
      }
      if (into && (name === 'html' || name === 'head' || name === 'body')) continue;
      if (!svg && TABLE_PARTS.has(name) && !part(name)) continue;
      place(name); let el = svg ? null : name === 'html' ? doc.documentElement : name === 'head' ? doc.head : name === 'body' ? doc.body : null;
      if (!el) { el = svg ? new SvgElement(doc, name) : doc.createElement(name); put(el); }
      for (const [n, v] of attrs) el.setAttribute(n, v);
      if (RAW.has(name) && !(svg && name === 'title')) {
        const e = html.toLowerCase().indexOf('</' + name, i), text = html.slice(i, e < 0 ? html.length : e);
        if (text) el.appendChild(new Text(name === 'title' || name === 'textarea' ? decode(text) : text));
        if (name === 'title') doc.title = el.textContent;
        i = e < 0 ? html.length : html.indexOf('>', e) + 1;
        continue;
      }
      if (svg ? !empty : !VOID.has(name)) { if (name === 'html') stack.length = 1; else stack.push(el); }
      continue;
    }
    const e = html.indexOf('<', i + 1), text = html.slice(i, e < 0 ? html.length : e); i = e < 0 ? html.length : e;
    if (top() === doc.documentElement || top() === doc.head) { if (!text.trim()) continue; place('#text'); }
    put(new Text(decode(text)));
  }
}

// KeyboardEvent.keyCode (Windows virtual keys of a US layout), which many pages still read.
const KEY_CODES = {Backspace: 8, Tab: 9, Enter: 13, NumpadEnter: 13, ShiftLeft: 16, ShiftRight: 16, ControlLeft: 17, ControlRight: 17, AltLeft: 18, AltRight: 18, Pause: 19, CapsLock: 20, Escape: 27, Space: 32, PageUp: 33, PageDown: 34, End: 35, Home: 36,
  ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, PrintScreen: 44, Insert: 45, Delete: 46, MetaLeft: 91, MetaRight: 92, ContextMenu: 93, NumpadMultiply: 106, NumpadAdd: 107, NumpadSubtract: 109, NumpadDecimal: 110, NumpadDivide: 111, NumLock: 144, ScrollLock: 145,
  Semicolon: 186, Equal: 187, Comma: 188, Minus: 189, Period: 190, Slash: 191, Backquote: 192, BracketLeft: 219, Backslash: 220, BracketRight: 221, Quote: 222, IntlBackslash: 226};
function keyCodeOf(code = '', key = '') {
  if (/^[a-z]$/i.test(key)) return key.toUpperCase().charCodeAt(0);
  const m = /^(Key|Digit|Numpad|F)([A-Z]|\d+)$/.exec(code); if (!m) return KEY_CODES[code] ?? 0;
  return m[1] === 'Numpad' ? 96 + +m[2] : m[1] === 'F' ? 111 + +m[2] : m[2].charCodeAt(0);
}

// The page: document from HTML, the window globals a page script reads, and the inputs C# sends.
export function page({html, url, width, height, devicePixelRatio = 1, makeGl}) {
  const win = globalThis;
  const winTarget = new Target();
  globalThis.__pageWindow = winTarget;
  const document = new Document(makeGl);
  // Before the page is read: its <img src> load as they are met.
  const u = new URL(url);
  document._baseUrl = u.href;
  installResources(u.href);
  installFonts(document, u.href);
  parse(html, document);
  document.readyState = 'complete';
  let cssW = width, cssH = height, rafId = 0, rafs = new Map();
  installWorkers(); // J23
  globalThis.__workerStats = () => JSON.stringify(workerStats());
  globalThis.__networkStats = networkStats;
  globalThis.__engineClosing = networkClosing;
  globalThis.__engineShutdown = () => { shutdownNetwork(); shutdownWorkers(); };
  Object.assign(win, {window: win, self: win, document, devicePixelRatio, top: win, parent: win,
    location: {href: u.href, protocol: u.protocol, host: u.host, hostname: u.hostname, port: u.port, pathname: u.pathname, search: u.search, hash: u.hash, origin: u.origin, toString: () => u.href},
    ...(FormFields ? {FormData: FormFields} : null),
    ...eventClasses, ...PLAIN.names,
    HTMLElement: Element, Element, SVGElement: SvgElement, DocumentFragment: Fragment, HTMLTemplateElement: TemplateElement, Text, HTMLCanvasElement: Canvas, HTMLInputElement: Input, HTMLTextAreaElement: TextArea, HTMLFormElement: Form, HTMLButtonElement: Button, HTMLSelectElement: Select, HTMLOptionElement: OptionElement,
    HTMLTableElement: Table, HTMLTableSectionElement: TableSection, HTMLTableRowElement: TableRow, HTMLTableCellElement: TableCell,
    HTMLImageElement: ImageElement, ImageData, Path2D, CanvasGradient, CanvasPattern, CanvasRenderingContext2D: Context2D, HTMLMediaElement, HTMLVideoElement, HTMLAudioElement, HTMLSourceElement, TimeRanges, MediaError,
    Audio: function Audio(src) { const a = document.createElement('audio'); a.setAttribute('preload', 'auto'); if (src !== undefined) a.src = src; return a; },
    DOMParser, MutationObserver, MutationRecord, Document, Attr,
    // three.js's WebGPURenderer asks `source instanceof OffscreenCanvas` without a typeof guard: the name exists, making one stops.
    OffscreenCanvas: class OffscreenCanvas { constructor() { throw Error('OffscreenCanvas is not in the Engine.Js browser surface (use a <canvas>)'); } },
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
  // After the frame, for as long as a task may take there.
  win.requestIdleCallback = (fn, options) => { const asked = performance.now(); return setTimeout(() => { const t = performance.now(), wait = options?.timeout ?? 0; fn({didTimeout: wait > 0 && t - asked > wait + 50, timeRemaining: () => Math.max(0, 8 - (performance.now() - t))}); }, 1); };
  win.cancelIdleCallback = id => clearTimeout(id);
  // The system's message box, which stops the page as in a browser, where the host has one (__messageHost(kind, text) -> OK was pressed).
  const ask = (kind, text) => { const f = globalThis.__messageHost; if (f) return f(kind, String(text ?? ''), document.title); console.log('JS_MESSAGE_BOX ' + kind + '(' + JSON.stringify(String(text ?? '')) + ') (not shown here' + (kind === 'confirm' ? '; answered false)' : ')')); return false; };
  Object.assign(win, {alert: t => { ask('alert', t); }, confirm: t => ask('confirm', t) === true, prompt: t => { console.error('JS_PROMPT_UNSUPPORTED: prompt(' + JSON.stringify(String(t ?? '')) + ') (answered null; use an <input> in a <dialog>)'); return null; },
    scrollTo() { }, scroll() { }, scrollBy() { }, scrollX: 0, scrollY: 0, pageXOffset: 0, pageYOffset: 0});
  if (!win.navigator) win.navigator = {userAgent: 'LLMGameEngine Engine.Js'};
  installNetwork(u.href);

  const mods = new Set(), last = new Map();
  const modProps = () => ({shiftKey: mods.has('ShiftLeft') || mods.has('ShiftRight'), ctrlKey: mods.has('ControlLeft') || mods.has('ControlRight'),
    altKey: mods.has('AltLeft') || mods.has('AltRight'), metaKey: mods.has('MetaLeft') || mods.has('MetaRight')});
  // Fullscreen through globalThis.__fullscreenHost(on) (Engine.Js.Game), whose answer comes back as fullscreen(on, error) once the window has
  // its new size. As in Chrome: a request needs the same user activation as the pointer lock, and uses it up; the promise, then with the next
  // frame fullscreenchange / fullscreenerror at the element, bubbling; an element asked for while another one is there goes on top of it; Escape and a reload leave it whole.
  const fullHost = globalThis.__fullscreenHost, soon = [];
  let fullAsked = [], fullLeft = [];
  const full = document._full, fullEvent = (type, el) => document._dispatch(document.makeEvent(type, {cancelable: false}), el?.isConnected ? el : document);
  if (typeof fullHost === 'function') {
    document._fullHost = fullHost;
    document._requestFull = el => {
      const active = performance.now() - lastActivation <= 5000;
      if (!el.isConnected || !active) {
        later('fullscreenerror', el);
        const p = Promise.reject(new TypeError(active ? 'Element is not connected' : 'Permissions check failed')); p.catch(() => { }); return p;
      }
      lastActivation = -Infinity; if (document.fullscreenElement === el) return Promise.resolve();
      return new Promise((resolve, reject) => {
        if (full.length) { enter(el); later('fullscreenchange', el); resolve(); } else { fullAsked.push({el, resolve, reject}); if (fullAsked.length === 1) fullHost(true); }
      });
    };
    document._exitFull = () => {
      if (!full.length) return Promise.reject(new TypeError('Document not active'));
      return new Promise(resolve => {
        if (full.length > 1) { later('fullscreenchange', full.pop()); resolve(); } else { fullLeft.push(resolve); if (fullLeft.length === 1) fullHost(false); }
      });
    };
    document._fullRemoved = n => {
      const top = document.fullscreenElement; for (let k = full.length - 1; k >= 0; k--) if (n.contains(full[k])) full.splice(k, 1);
      if (!full.length) fullHost(false); if (document.fullscreenElement !== top) later('fullscreenchange', document);
    };
  }
  const later = (type, el) => soon.push(() => fullEvent(type, el)), enter = el => { const k = full.indexOf(el); if (k >= 0) full.splice(k, 1); full.push(el); };
  function fullscreen(on, error) {
    const asked = fullAsked; fullAsked = [];
    if (error) { for (const {el, reject} of asked) { later('fullscreenerror', el); reject(new TypeError('Fullscreen request denied (' + error + ')')); } for (const f of fullLeft.splice(0)) f(); return; }
    if (on) {
      const there = asked.filter(a => a.el.isConnected); for (const a of there) enter(a.el);
      for (const a of asked) if (there.includes(a)) { later('fullscreenchange', a.el); a.resolve(); } else { later('fullscreenerror', a.el); a.reject(new TypeError('Element is not connected')); }
      if (!full.length) fullHost(false);
      return;
    }
    const top = full.at(-1); full.length = 0; if (top) later('fullscreenchange', top); for (const f of fullLeft.splice(0)) f();
    for (const {el, reject} of asked) { later('fullscreenerror', el); reject(new TypeError('Fullscreen request aborted')); }
  }
  // The element under the pointer: no layout, so the last canvas in the body (the page's full-window canvas).
  // The game's canvas: the last one, a 2D canvas (a picture on the page) only where there is no other.
  const pointed = () => { const c = document.body.getElementsByTagName('canvas'); return c.findLast(e => e._kind === 'webgl2') ?? c.findLast(e => e._kind !== '2d') ?? (ui ? null : c.at(-1)) ?? document.body; };
  const gameCanvas = el => el.localName === 'canvas' && !(ui && el._kind === '2d');
  // An optional visible UI (Engine.Js.Game ui.js): it hit-tests its boxes, may take the pointer (an open select list)
  // and runs the default actions of its controls after the event went through the DOM.
  let ui = null;
  const seenAt = (x, y) => !(x >= 0 && y >= 0 && x < cssW && y < cssH) ? [] : ui?.under ? ui.under(x, y) : [...new Set([pointed(), document.body, document.documentElement])];
  document.elementsFromPoint = (x, y) => seenAt(+x, +y); document.elementFromPoint = (x, y) => seenAt(+x, +y)[0] ?? null;
  // Mouse compatibility events from the pointer events, in Chrome's (Windows) order: pointermove, mousemove;
  // pointerdown, mousedown; pointerup, mouseup, then click (primary button) or auxclick (others), contextmenu after the
  // secondary button's auxclick, dblclick after the second click. preventDefault on pointerdown suppresses the mouse
  // events (not click) until the pointer is up. A second button pressed while one is down is a pointermove (chorded);
  // a button that had another pressed after it gives mouseup detail 0 and no click.
  // A finger (pointerType 'touch') has no mouse events of its own; a tap of the first finger gives mousemove, mousedown, mouseup
  // and click after its pointerup, as browsers do.
  let tap = null;
  let clicks = 0, lastDown = null, downTarget = null, suppress = false, focused = true;
  // J23: pointer lock through globalThis.__pointerLockHost(kind) ('lock', 'unadjusted', 'unlock'; Engine.Js.Game), whose
  // answer comes back as pointerLock(locked, error). As in Chrome: a request needs transient user activation (a keydown
  // other than Escape, a mouse button down, a touch up in the last 5 s) unless the page itself ended the last lock with
  // exitPointerLock(); pointerlockchange / pointerlockerror on the document; the promise resolves when the lock is in
  // place. While locked, mouse events go to the locked element, clientX/Y stay where the pointer was when it locked and
  // movementX/Y are the mouse's relative movement (pointermove and mousemove).
  const lockHost = globalThis.__pointerLockHost;
  let lockPending = null, lockAt = [0, 0], lastActivation = -Infinity, unlockedByPage = false, exitRequested = false;
  const lockEvent = type => document._dispatch(document.makeEvent(type, {bubbles: true, cancelable: false}), document);
  if (typeof lockHost === 'function') {
    // The locked element left the document: the lock ends (not counted as the page's own exitPointerLock).
    document._lockRemoved = () => lockHost('unlock');
    document.exitPointerLock = () => { if (document.pointerLockElement || lockPending) { exitRequested = true; lockHost('unlock'); } };
    document._requestLock = (el, options) => {
      const fail = (name, message) => {
        queueMicrotask(() => lockEvent('pointerlockerror'));
        const p = Promise.reject(new DOMException(message, name)); p.catch(() => { }); return p;
      };
      if (!el.isConnected || !focused) return fail('WrongDocumentError', 'The root document of this element is not valid for pointer lock.');
      if (lockPending) return fail('InvalidStateError', 'Pointer lock is pending.');
      if (!document.pointerLockElement && !unlockedByPage && !document._full.length && !fullAsked.length && !(performance.now() - lastActivation <= 5000))
        return fail('NotAllowedError', 'A user gesture is required to request Pointer Lock.');
      return new Promise((resolve, reject) => { lockPending = {el, resolve, reject}; lockHost(options?.unadjustedMovement ? 'unadjusted' : 'lock'); });
    };
  }
  function pointerLock(locked, error) {
    const p = lockPending; lockPending = null;
    if (error) {
      // macOS: named on the console (not built there); a window without the focus is a browser's ordinary denial.
      if (/UNSUPPORTED/.test(error)) console.error('JS_POINTER_LOCK_UNSUPPORTED: ' + error);
      lockEvent('pointerlockerror');
      p?.reject(new DOMException(/UNSUPPORTED/.test(error) ? 'Pointer lock is not supported here (' + error + ')' : 'The root document of this element is not valid for pointer lock.',
        /UNSUPPORTED/.test(error) ? 'NotSupportedError' : 'WrongDocumentError'));
      return;
    }
    if (locked) {
      const el = p ? p.el : document.pointerLockElement;
      if (!el || !el.isConnected) { lockHost('unlock'); p?.reject(new DOMException('The element is no longer in the document.', 'WrongDocumentError')); return; }
      if (!document.pointerLockElement) lockAt = last.get(1) ?? [cssW / 2, cssH / 2];
      document.pointerLockElement = el; unlockedByPage = false; exitRequested = false;
      lockEvent('pointerlockchange'); p?.resolve();
      return;
    }
    if (p) { p.reject(new DOMException('The user has exited the lock before this request was completed.', 'NotAllowedError')); lockEvent('pointerlockerror'); }
    if (document.pointerLockElement) {
      document.pointerLockElement = null; unlockedByPage = exitRequested; exitRequested = false;
      lockEvent('pointerlockchange');
    }
  }
  // ResizeObserver, IntersectionObserver: on the boxes of the visible UI (ui.js), else canvases have their size and <html> and <body> the window's.
  const whole = el => el.localName === 'canvas' ? [el.clientWidth, el.clientHeight] : el === document.documentElement || el === document.body ? [cssW, cssH] : null;
  const plain = el => { const s = el.isConnected && whole(el); return s ? {x: 0, y: 0, width: s[0], height: s[1], outerWidth: s[0], outerHeight: s[1], left: 0, top: 0} : null; };
  const seen = observers({
    layout: t => ui?.layout?.(t), box: el => ui?.box ? ui.box(el) : plain(el), ratio: () => win.devicePixelRatio, report: e => { if (!globalThis.__pageError) throw e; globalThis.__pageError(e); },
    rect: el => ui?.box ? ui.rect(el) : plain(el) && {left: 0, top: 0, width: whole(el)[0], height: whole(el)[1]},
    clips: (el, root) => ui?.clips?.(el, root) ?? [], rootRect: el => el && (ui?.box ? ui.inside(el) : plain(el)) || {left: 0, top: 0, width: cssW, height: cssH},
  });
  Object.assign(win, {ResizeObserver: seen.ResizeObserver, ResizeObserverEntry: seen.ResizeObserverEntry, IntersectionObserver: seen.IntersectionObserver, IntersectionObserverEntry: seen.IntersectionObserverEntry});
  const interrupted = new Set();
  const BIT = [1, 4, 2];
  function dispatch(type, targetName, props) {
    props = {...props};
    const locked = targetName === 'canvas' && document.pointerLockElement;
    const taken = ui && targetName === 'canvas' && !locked && ui.intercept(type, props); if (taken === 'cancel') { type = 'pointercancel'; props.buttons = 0; } else if (taken) return false; // a finger that begins to scroll
    let target;
    const mouse = targetName === 'canvas' && (props.pointerType ?? 'mouse') === 'mouse' && /^pointer(down|up|move)$/.test(type);
    if (targetName === 'document') {
      target = document.activeElement || document.body; props.keyCode = props.which = props.key === 'Process' ? 229 : keyCodeOf(props.code, props.key); props.isComposing = !!ui?.composing?.();
      if (type === 'keydown') mods.add(props.code); else if (type === 'keyup') mods.delete(props.code);
      if (type === 'keydown' && props.key !== 'Escape') lastActivation = performance.now();
    } else if (targetName === 'window') target = winTarget;
    else {
      const id = props.pointerId ?? 1;
      let owner = document._capture.get(id);
      if (owner && !owner.isConnected) { document._capture.delete(id); owner = null; }
      target = locked || owner || (ui && 'clientX' in props && ui.hit(props.clientX, props.clientY)) || pointed();
      if (locked) {
        // Locked: the position stays; movement only from the host's relative moves (movement()).
        if (!props._movement) { props.movementX = 0; props.movementY = 0; }
        delete props._movement;
        [props.clientX, props.clientY] = lockAt;
        props.offsetX = props.pageX = props.screenX = props.clientX; props.offsetY = props.pageY = props.screenY = props.clientY;
      } else if ('clientX' in props) {
        const p = last.get(id);
        if (type === 'pointermove' && p) { props.movementX = props.clientX - p[0]; props.movementY = props.clientY - p[1]; }
        last.set(id, [props.clientX, props.clientY]);
        props.offsetX = props.pageX = props.screenX = props.clientX; props.offsetY = props.pageY = props.screenY = props.clientY;
        const own = ui?.corner?.(target)?.(props); if (own) [props.offsetX, props.offsetY] = own;
      }
    }
    // What a finger goes down on receives its events until it is lifted, as in browsers (implicit capture).
    if (targetName === 'canvas' && type === 'pointerdown' && props.pointerType === 'touch') document._capture.set(props.pointerId, target);
    const mouseType = mouse ? 'mouse' + type.slice(7) : null;
    if (mouse && type !== 'pointermove') {
      const bit = BIT[props.button] ?? 0, others = (props.buttons ?? 0) & ~bit;
      if (others) type = 'pointermove'; // chorded button: Chrome sends pointermove (button set), not a second pointerdown/up
      if (mouseType === 'mousedown') {
        lastActivation = performance.now();
        for (let b = 0; b < 3; b++) if (b !== props.button && (others & BIT[b])) interrupted.add(b);
        interrupted.delete(props.button);
        const now = performance.now();
        const near = lastDown && now - lastDown.t < 500 && Math.abs(props.clientX - lastDown.x) <= 4 && Math.abs(props.clientY - lastDown.y) <= 4 && lastDown.button === props.button;
        clicks = near ? clicks + 1 : 1;
        lastDown = {t: now, x: props.clientX, y: props.clientY, button: props.button};
      }
      props.detail = mouseType === 'mouseup' && interrupted.has(props.button) ? 0 : clicks;
    }
    const ev = document.makeEvent(type, {...modProps(), ...props, detail: 0});
    const result = document._dispatch(ev, target);
    let prevented = !result;
    if (targetName === 'document') ui?.key?.(ev, prevented);
    if (type === 'keydown' && props.key === 'Escape' && !prevented && !document.fullscreenElement) document._top.at(-1)?.requestClose();
    if (mouse) {
      if (type === 'pointerdown') suppress = ev.defaultPrevented;
      if (!suppress) {
        const m = document.makeEvent(mouseType, {...modProps(), ...props, pointerId: undefined, pointerType: undefined, isPrimary: undefined,
          button: mouseType === 'mousemove' ? 0 : props.button, detail: mouseType === 'mousemove' ? 0 : props.detail});
        if (!document._dispatch(m, target)) { prevented = true; if (mouseType === 'mousedown') props.kept = true; } // a prevented mousedown moves no focus
      }
      if (mouseType === 'mousedown') downTarget = target;
    }
    if (type === 'pointerup' && (props.pointerType ?? 'mouse') !== 'mouse') lastActivation = performance.now();
    if (ui && targetName === 'canvas' && !locked) ui.after(type, target, ev, props);
    if (mouse && mouseType === 'mouseup') {
      // click on the common ancestor of the down and up targets; the visible UI (ui.js) clicks its own elements.
      let common = downTarget;
      while (common && !(common === target || common.contains?.(target))) common = common.parentElement;
      const canvasClick = common && (!ui || gameCanvas(common) || common === document.body);
      if (canvasClick && downTarget && !interrupted.has(props.button)) {
        const click = props.button === 0 ? 'click' : 'auxclick';
        document._dispatch(document.makeEvent(click, {...modProps(), ...props}), common);
        if (click === 'click' && clicks === 2) document._dispatch(document.makeEvent('dblclick', {...modProps(), ...props, detail: 2, pointerId: undefined, pointerType: undefined}), common);
      }
      if (props.button === 2) document._dispatch(document.makeEvent('contextmenu', {...modProps(), ...props, detail: 0}), target);
      interrupted.delete(props.button);
      if (!((props.buttons ?? 0))) { downTarget = null; suppress = false; interrupted.clear(); }
    }
    if (targetName === 'canvas' && props.pointerType === 'touch') {
      if (type === 'pointerdown') tap = props.isPrimary ? {id: props.pointerId, x: props.clientX, y: props.clientY, t: performance.now(), target, quiet: ev.defaultPrevented} : null;
      else if (tap && tap.id === props.pointerId) {
        if (type === 'pointercancel' || Math.hypot(props.clientX - tap.x, props.clientY - tap.y) > 15) tap = null;
        else if (type === 'pointerup') {
          const {target: at, quiet, t} = tap; tap = null;
          if (performance.now() - t < 700 && at === target && !(ui && ui.hit(props.clientX, props.clientY) && gameCanvas(target))) {
            const mouse = {...modProps(), ...props, pointerId: undefined, pointerType: undefined, isPrimary: undefined, button: 0};
            if (!quiet) for (const [name, buttons] of [['mousemove', 0], ['mousedown', 1], ['mouseup', 0]]) document._dispatch(document.makeEvent(name, {...mouse, buttons, detail: buttons || name === 'mouseup' ? 1 : 0}), target);
            // The visible UI (ui.js) clicks its own elements.
            if (!ui || gameCanvas(target) || target === document.body) document._dispatch(document.makeEvent('click', {...modProps(), ...props, buttons: 0, detail: 1}), target);
          }
        }
      }
    }
    // After pointerup the capture is released (implicit release), as browsers do.
    if (type === 'pointerup' || type === 'pointercancel') {
      const id = props.pointerId ?? 1, had = document._capture.get(id);
      if (had && !(props.buttons ?? 0)) { document._capture.delete(id); document._lost.push([id, had]); }
    }
    for (const [id, el] of document._lost.splice(0)) document._dispatch(document.makeEvent('lostpointercapture', {...modProps(), ...props, pointerId: id, button: 0, detail: 0}), el);
    if (type === 'pointercancel') { suppress = false; downTarget = null; }
    return prevented;
  }
  // The window's focus (GameWindow): window focus/blur (and blur/focus of the focused element), document.hasFocus().
  document.hasFocus = () => focused;
  function setFocus(on) {
    on = !!on;
    if (on === focused) return;
    if (!on) mods.clear();
    focused = on; ui?.windowFocus?.(on);
    const el = document.activeElement && document.activeElement !== document.body ? document.activeElement : null;
    if (!on && el) { document._leave?.(el, true); document._dispatch(document.makeEvent('blur', {cancelable: false}), el); }
    document._dispatch(document.makeEvent(on ? 'focus' : 'blur', {}), winTarget);
    if (on && el) document._dispatch(document.makeEvent('focus', {}), el);
  }
  return {
    document,
    canvases: () => document.getElementsByTagName('canvas'),
    notes: () => [...document._notes],
    setUi(u) { ui = u; document._hover = u ? el => u.hovered(el) : null; },
    dispatch: (type, target, json) => dispatch(type, target, json ? JSON.parse(json) : {}),
    focus: on => setFocus(on),
    // Text from the keyboard (what the key pressed just before types) and from the input method.
    text: t => ui?.text?.(String(t)),
    composition: json => ui?.composition?.(JSON.parse(json)),
    // J23: the host's pointer lock answer, and relative mouse movement while locked (CSS pixels).
    pointerLock: (locked, error) => pointerLock(!!locked, error || null),
    // The window's fullscreen answer, after its new size.
    fullscreen: (on, error) => fullscreen(!!on, error || null),
    movement: (dx, dy, buttons) => { if (document.pointerLockElement) dispatch('pointermove', 'canvas', {movementX: dx, movementY: dy, buttons, button: -1, pointerId: 1, pointerType: 'mouse', isPrimary: true, _movement: true}); },
    resize(w, h, dpr) { cssW = w; cssH = h; if (dpr !== undefined) win.devicePixelRatio = dpr; document._dispatch(document.makeEvent('resize', {}), winTarget); },
    // With globalThis.__pageError (Engine.Js.Game), an exception in one callback is reported and the others still run.
    // The observers run after them, inside the frame.
    waitsForFrame: () => rafs.size > 0,
    runAnimationFrame(t) {
      mediaFrame(t); ui?.scrolls?.(t);
      for (const f of soon.splice(0)) { if (!globalThis.__pageError) f(); else try { f(); } catch (e) { globalThis.__pageError(e); } }
      for (const id of [...rafs.keys()]) {
        if (!rafs.has(id)) continue;
        const fn = rafs.get(id); rafs.delete(id);
        if (!globalThis.__pageError) fn(t); else try { fn(t); } catch (e) { globalThis.__pageError(e); } }
      seen.run(t);
    },
  };
}
