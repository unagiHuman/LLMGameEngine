// MutationObserver for the page's DOM (page.js), whose nodes report here what changes in them. Nothing is recorded, and next to
// nothing is spent, while no observer is at work (watching is 0).
export let watching = 0;
// Counts every change that can move a box or its look: the visible UI (ui.js) lays the page out again when a script asks for one after it.
export const tree = {version: 0};
let styles = 0, queued = false, made = 0;
const pending = new Set(), marks = [];

// A node list with item(), for the records and the documents of DOMParser.
export class Nodes extends Array { static get [Symbol.species]() { return Array; } item(i) { return this[i] ?? null; } }
const nodes = list => { const n = new Nodes(); for (const x of list) n.push(x); return n; };

function queue(record, name, old) {
  const {type, target} = record, found = new Map();
  for (let n = target; n; n = n.parentNode) for (const {observer, options: o} of n._watch ?? []) {
    if (n !== target && !o.subtree || !o[type] || type === 'attributes' && o.attributeFilter && !o.attributeFilter.includes(name)) continue;
    found.set(observer, found.get(observer) || !!o[type === 'attributes' ? 'attributeOldValue' : 'characterDataOldValue']);
  }
  for (const [observer, wants] of found) { observer._records.push(Object.assign(new MutationRecord(), record, {oldValue: wants && type !== 'childList' ? old : null})); pending.add(observer); }
  if (pending.size && !queued) { queued = true; queueMicrotask(tell); }
}
function tell() {
  queued = false;
  const list = [...pending].sort((a, b) => a._made - b._made); pending.clear();
  for (const observer of list) {
    unmark(observer); const records = observer.takeRecords(); if (!records.length) continue;
    try { observer._fn.call(observer, records, observer); } catch (e) { if (!globalThis.__pageError) throw e; globalThis.__pageError(e); }
  }
}
// What leaves a watched tree is watched until the observers have been told (the marks).
function unmark(observer) { for (let k = marks.length - 1; k >= 0; k--) if (marks[k][1].observer === observer) { const [n, r] = marks[k]; n._watch.splice(n._watch.indexOf(r), 1); marks.splice(k, 1); } }

export function childrenChanged(target, added, removed, previousSibling, nextSibling) {
  for (const n of removed) for (let a = target; a; a = a.parentNode) for (const r of a._watch ?? []) if (r.options.subtree) { const mark = {observer: r.observer, options: r.options}; (n._watch ??= []).push(mark); marks.push([n, mark]); pending.add(r.observer); }
  if (styles) for (const n of added) watchStyles(n);
  queue({type: 'childList', target, addedNodes: nodes(added), removedNodes: nodes(removed), previousSibling, nextSibling, attributeName: null, attributeNamespace: null});
}
const single = (type, target, attributeName) => ({type, target, addedNodes: nodes([]), removedNodes: nodes([]), previousSibling: null, nextSibling: null, attributeName, attributeNamespace: null});
export function attributeChanged(target, name, old) { queue(single('attributes', target, name), name, old); }
export function textChanged(target, old) { queue(single('characterData', target, null), null, old); }

// element.style holds plain properties: where a style attribute is watched, a proxy in its place tells of what is set.
const watched = new WeakSet();
const cssName = k => k.startsWith('--') || k === 'cssText' ? k : k.replace(/[A-Z]/g, c => '-' + c.toLowerCase());
const written = el => { const own = Object.entries(el.style).filter(([, v]) => v !== '' && v != null && typeof v !== 'function').map(([k, v]) => k === 'cssText' ? v : `${cssName(k)}: ${v};`), a = el._attrs.get('style'); return a === undefined && !own.length ? null : [a, ...own].filter(Boolean).join(' '); };
function watchStyles(n, deep = true) {
  if (n.nodeType !== 1) return;
  if (!watched.has(n)) {
    watched.add(n);
    const change = (t, k, act) => { if (!watching || typeof k !== 'string') return act(); const old = written(n), before = t[k] ?? '', done = act(); if ((t[k] ?? '') !== before) attributeChanged(n, 'style', old); return done; };
    n._style = new Proxy(n.style, {set: (t, k, v) => change(t, k, () => { t[k] = v; return true; }), deleteProperty: (t, k) => change(t, k, () => delete t[k])});
  }
  if (deep) for (const c of n.childNodes) watchStyles(c);
}

export class MutationRecord { get [Symbol.toStringTag]() { return 'MutationRecord'; } }
export class MutationObserver {
  constructor(fn) { if (typeof fn !== 'function') throw new TypeError("MutationObserver: parameter 1 is not of type 'Function'."); this._fn = fn; this._made = ++made; this._records = []; this._at = new Set(); this._styles = 0; }
  observe(target, options = {}) {
    const wrong = what => new TypeError("Failed to execute 'observe' on 'MutationObserver': " + what);
    if (!target?.nodeType) throw wrong("parameter 1 is not of type 'Node'.");
    const o = {childList: !!options.childList, subtree: !!options.subtree, attributes: options.attributes, characterData: options.characterData, attributeOldValue: options.attributeOldValue, characterDataOldValue: options.characterDataOldValue,
      attributeFilter: options.attributeFilter && [...options.attributeFilter].map(String)};
    if (o.attributes === undefined && (o.attributeOldValue !== undefined || o.attributeFilter)) o.attributes = true;
    if (o.characterData === undefined && o.characterDataOldValue !== undefined) o.characterData = true;
    if (!o.childList && !o.attributes && !o.characterData) throw wrong("The options object must set at least one of 'attributes', 'characterData', or 'childList' to true.");
    if (!o.attributes && (o.attributeOldValue || o.attributeFilter)) throw wrong("The options object may only set 'attributeOldValue' or 'attributeFilter' to true when 'attributes' is true or not present.");
    if (!o.characterData && o.characterDataOldValue) throw wrong("The options object may only set 'characterDataOldValue' to true when 'characterData' is true or not present.");
    unmark(this);
    const list = target._watch ??= [], own = list.find(r => r.observer === this);
    if (own) own.options = o; else { list.push({observer: this, options: o}); this._at.add(target); watching++; }
    if (o.attributes && (!o.attributeFilter || o.attributeFilter.includes('style'))) {
      if (o.subtree && !this._styles) { this._styles = 1; styles++; }
      if (o.subtree) watchStyles(target.nodeType === 9 ? target.documentElement : target); else watchStyles(target, false);
    }
  }
  disconnect() { unmark(this); for (const n of this._at) n._watch = n._watch.filter(r => r.observer !== this); watching -= this._at.size; this._at.clear(); this._records = []; pending.delete(this); styles -= this._styles; this._styles = 0; }
  takeRecords() { return this._records.splice(0); }
}
