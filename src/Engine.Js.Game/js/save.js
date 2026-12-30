// Saved games: what the game already has (meshes, Maps, vectors, its own classes) is written as it is and put back into the same objects.
//
//   import {Save} from '../js/engine/save.js';
//   const save = new Save('tea-shop');                       // the game's name; the slots are in localStorage
//   save.keep('player', player);                             // an object: read() fills this one again
//   save.keep('score', () => score, v => { score = v; });    // a variable
//   save.keep('enemies', enemies, {make: d => spawn(d.kind), drop: e => scene.remove(e.mesh)});  // a list that grows and shrinks
//   save.write('slot 1', {day: 3});  if (!save.read('slot 1')) save.reset();  save.list();
//
// The same steps run in a browser. Docs: spec/js-save-v1.md.
import * as THREE from 'three';

const FORMAT = 1, DEEP = 200, MANY = 200000;
const PART = Symbol.for('engine.part'); // on a prototype: made by the game's code and left as it is
class SaveError extends Error { constructor(code, text) { super(`${code}: ${text}`); this.name = 'SaveError'; this.code = code; } }
const fail = (code, text) => { throw new SaveError(code, text); };

// ---- what a value is ----

const ARRAYS = ['Vector2', 'Vector3', 'Vector4', 'Quaternion', 'Euler', 'Color', 'Matrix2', 'Matrix3', 'Matrix4'].filter(n => THREE[n]);
const FIELDS = ['Box2', 'Box3', 'Sphere', 'Plane', 'Ray', 'Line3', 'Triangle', 'Spherical', 'Cylindrical'].filter(n => THREE[n]);
const mathName = new Map([...ARRAYS, ...FIELDS].map(n => [THREE[n].prototype, n])), fieldTypes = new Set(FIELDS);
const threeClasses = new Set(Object.values(THREE).filter(v => typeof v === 'function' && v.prototype).map(v => v.prototype));
const TYPED = Object.fromEntries([Int8Array, Uint8Array, Uint8ClampedArray, Int16Array, Uint16Array, Int32Array, Uint32Array, Float32Array, Float64Array, BigInt64Array, BigUint64Array].map(c => [c.name, c]));
const typedName = v => Object.prototype.toString.call(v).slice(8, -1);
const protoOf = Object.getPrototypeOf, privates = new WeakMap(), ownKeys = new WeakMap();
const threeBase = v => { for (let p = protoOf(v); p; p = protoOf(p)) if (threeClasses.has(p)) return p; return null; };
const isBody = v => typeof v.velocity?.set === 'function' && typeof v.angularVelocity?.set === 'function' && typeof v.position?.set === 'function' && typeof v.quaternion?.set === 'function' && typeof v.mass === 'number';

/** null, 'plain', 'array', 'map', 'set', 'date', 'typed', 'math', 'fields' (Box3 ...): can be made again. 'object' (Object3D), 'body', 'own' (toJSON and fromJSON), 'class': filled only. 'part': left alone. */
function kindOf(v) {
  if (typeof v === 'function' || typeof v === 'symbol') return 'part'; if (typeof v !== 'object' || v === null) return null;
  if (Array.isArray(v)) return 'array'; const p = protoOf(v); if (p === Object.prototype || p === null) return 'plain';
  if (v[PART]) return v.isObject3D ? 'object' : 'part'; if (v instanceof Map) return 'map'; if (v instanceof Set) return 'set'; if (v instanceof Date) return 'date';
  if (ArrayBuffer.isView(v)) return TYPED[typedName(v)] ? 'typed' : 'part';
  const math = mathName.get(p); if (math) return fieldTypes.has(math) ? 'fields' : 'math';
  if (typeof v.toJSON === 'function' && typeof v.fromJSON === 'function') return 'own';
  if (v.isObject3D) return 'object'; if (isBody(v)) return 'body';
  // Of three.js (materials, mixers, controls), the page, sound, workers, a physics world.
  if (threeBase(v) || typeof v.nodeType === 'number' || v === globalThis || typeof v.postMessage === 'function' || (typeof v.connect === 'function' && 'context' in v) || typeof v.createGain === 'function' || (Array.isArray(v.bodies) && typeof v.step === 'function')
    || v instanceof Promise || v instanceof WeakMap || v instanceof WeakSet || v instanceof WeakRef || v instanceof ArrayBuffer || v instanceof Error || v instanceof RegExp) return 'part';
  return 'class';
}
const SOLID = new Set(['object', 'body', 'own', 'class']);
const KINDS = {list: 'array', plain: 'plain', class: 'class', object: 'object', body: 'body', own: 'own', map: 'map', set: 'set', date: 'date', typed: 'typed'};
const isList = v => Array.isArray(v) || v instanceof Map || v instanceof Set;
/** The fields of an object; for one of three.js only those the game added. */
function fieldsOf(v, kind) {
  const all = Object.keys(v).filter(k => k !== '__proto__' && 'value' in Object.getOwnPropertyDescriptor(v, k)); if (kind !== 'object') return all;
  if (v[PART]) return []; const base = threeBase(v); let known = ownKeys.get(base);
  if (!known) { const sample = [new THREE.Object3D()]; try { sample.push(new base.constructor(undefined, undefined, 0)); } catch { sample.push(v); } known = new Set(sample.flatMap(o => Object.keys(o))); sample[1] !== v && sample[1].dispose?.(); ownKeys.set(base, known); }
  return all.filter(k => !known.has(k) && !/^is[A-Z]/.test(k) && k !== 'boundingBox' && k !== 'boundingSphere');
}
function checkClass(v, where) {
  for (let p = protoOf(v); p && p !== Object.prototype && !threeClasses.has(p); p = protoOf(p)) {
    let hidden = privates.get(p); if (hidden === undefined) { try { hidden = /\bthis\.#[\w$]/.test(Function.prototype.toString.call(p.constructor)); } catch { hidden = false; } privates.set(p, hidden); }
    if (hidden) fail('SAVE_PRIVATE', `${where}: the #fields of ${p.constructor.name} can only be seen by itself; give the class toJSON() and fromJSON(data)`);
  }
  if ('__wbg_ptr' in v || fieldsOf(v, 'class').some(k => v[k] && typeof v[k] === 'object' && '__wbg_ptr' in v[k])) fail('SAVE_CLASS', `${where} lives in WebAssembly; keep its values with a function that gives them and one that sets them`);
}

const step = (path, key) => (path ? path + '/' : '') + encodeURIComponent(String(key));
const wordsOf = (name, path) => path ? path.split('/').reduce((s, k) => { k = decodeURIComponent(k); return /^\d+$/.test(k) ? `${s}[${k}]` : `${s}.${k}`; }, name) : name;
const base64 = b => { let s = ''; for (let i = 0; i < b.length; i += 8192) s += String.fromCharCode(...b.subarray(i, i + 8192)); return btoa(s); }, bytes = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const special = n => n && typeof n === 'object' && !Array.isArray(n) && typeof n.$ === 'string' ? n.$ : null;

export class Save {
  /**
   * @param name the game's: other games of the same web server do not see its slots. Do not change it.
   * @param settings version: of the game's data, a whole number from 1. upgrade: {1: data => {...}}: from version 1 to 2, changes or returns `data`, {name: what was kept}.
   * tables: {ITEMS}: constants that kept things point to; saved by name, never written. skip: names of fields to leave alone, wherever they are. storage: instead of localStorage.
   */
  constructor(name, {version = 1, upgrade = {}, tables = {}, skip = [], storage = null} = {}) {
    if (typeof name !== 'string' || !name) fail('SAVE_NAME', 'new Save needs the name of the game'); if (!Number.isInteger(version) || version < 1) fail('SAVE_VERSION', 'version is a whole number from 1');
    this.name = name; this.version = version; this.upgrade = upgrade; this.skip = new Set(skip); this.storage = storage;
    this.kept = new Map(); this.waiting = null; this.homes = new WeakMap(); this.tables = new Map(); this.bad = new Set(); this.ids = new Map(); this.fixes = []; this.fills = []; this.told = new Set();
    /** Why the last write or read was not done: a code (SAVE_...), or null. */
    this.problem = null;
    this.known = {}; for (const [t, table] of Object.entries(tables)) this._table(table, t, '', 0);
  }
  // A table, its entries and what they hold, two levels deep.
  _table(v, name, path, depth) {
    if (!v || typeof v !== 'object' || this.tables.has(v)) return; const id = name + ':' + path; this.tables.set(v, id); this.known[id] = v; if (depth < 2) { if (v instanceof Map) for (const [k, x] of v) this._table(x, name, step(path, k), depth + 1); else for (const k of Object.keys(v)) this._table(v[k], name, step(path, k), depth + 1); }
  }

  /**
   * Something that belongs to a saved game. An object: read() fills the same one. Two functions: one gives the value, the other sets it.
   * make and drop: for an array, Map or Set whose things come and go, or for a variable that holds such a thing or null; read() drops all that are there and makes the saved ones. make(data, key) returns a new thing, which then gets everything that was saved.
   * How things are now is the start of the game: reset() goes back to it. After a read() it gets its saved value at once; returns whether it did.
   */
  keep(name, value, set = null, options = null) {
    if (typeof name !== 'string' || !name) fail('SAVE_KEEP', 'keep needs a name'); if (this.kept.has(name)) fail('SAVE_KEEP', `'${name}' is kept already`);
    if (set && typeof set === 'object') { options = set; set = null; }
    const {make = null, drop = null, ...other} = options ?? {}; for (const k in other) fail('SAVE_KEEP', `'${name}': there is no option '${k}'; there are make and drop`);
    if (typeof value === 'function') { if (typeof set !== 'function') fail('SAVE_KEEP', `'${name}': a function that gives the value needs one that sets it: keep('${name}', () => value, v => { value = v; })`); }
    else { const k = kindOf(value); if (!k) fail('SAVE_KEEP', `'${name}' is ${value === null ? 'null' : 'a ' + typeof value}, which cannot be filled: keep('${name}', () => value, v => { value = v; })`); if (k === 'part') fail('SAVE_KEEP', `'${name}': ${value.constructor?.name} is a part of the page or of three.js, not of a saved game; keep the values it is made from`); if (set) fail('SAVE_KEEP', `'${name}': the value itself, or two functions`); }
    if (!make !== !drop) fail('SAVE_KEEP', `'${name}': make and drop belong together`);
    const root = {name, get: typeof value === 'function' ? value : () => value, set: set ?? null, make, drop, home: new Map(), first: new Map(), start: null}, now = root.get();
    if (make && !set && !isList(now)) fail('SAVE_KEEP', `'${name}': make and drop are for an array, a Map, a Set, or a variable (two functions)`);
    this._settle(root, now, '', 0); this.kept.set(name, root);
    try { root.start = this._encode([root], true)[name]; } catch (e) { this.kept.delete(name); for (const v of root.home.values()) this.homes.delete(v); throw e; }
    this._firsts(root, root.start, '');
    if (!this.waiting || !(name in this.waiting)) return false;
    const node = this.waiting[name], {fixes, fills} = this; delete this.waiting[name];
    try { this._apply({[name]: node}, [root], this.ids); this.fixes.push(...fixes.filter(f => !f())); this.fills = [...fills, ...this.fills]; for (const f of fills) f(); return true; }
    catch (e) { this.fixes = fixes; this.fills = fills; this.problem = e.code ?? 'SAVE_READ'; console.error(`'${name}' does not get what was saved. ${e?.stack ?? e}`); this._apply({}, [root], new Map()); return false; }
  }
  /** It does not belong to the saved game any more. */
  forget(name) { const r = this.kept.get(name); if (!r) return; for (const v of r.home.values()) this.homes.delete(v); this.kept.delete(name); }

  /** Writes a slot. info: a little for list(), such as {day: 3}. false: there is no room or no storage, and the slot is as before (`problem` says which). */
  write(slot = 'auto', info = null) {
    this.problem = null; const text = this._text(info), key = this._key(slot);
    try {
      const s = this._storage(), old = s.getItem(key);
      if (old !== null && (this.bad.has(slot) || this._head(old).broken)) { s.setItem(key + '/aside', old); this.bad.delete(slot); } // never lost because the game could not read it
      s.setItem(key, text); return true;
    } catch (e) { return this._no(e?.name === 'QuotaExceededError' ? 'SAVE_FULL' : 'SAVE_CLOSED', `'${slot}' is not written: ${e?.message ?? e}`); }
  }
  /** Reads a slot into what is kept. false: there is none (`problem` is null), or it cannot be used (`problem`; everything is as before, and the slot stays). */
  read(slot = 'auto') {
    this.problem = null; let text; try { text = this._storage().getItem(this._key(slot)); } catch (e) { return this._no('SAVE_CLOSED', e?.message ?? e); } if (text === null || text === undefined) return false;
    const no = (code, why) => { this.bad.add(slot); return this._no(code, `'${slot}' ${why}`); }, head = this._head(text); if (head.broken) return no(head.broken, head.broken === 'SAVE_NEWER' ? 'is from a newer version of the game' : 'is damaged');
    let all; try { all = JSON.parse(text.slice(text.indexOf('\n') + 1)); } catch { return no('SAVE_DAMAGED', 'is damaged'); }
    for (let v = head.version; v < this.version; v++) {
      const f = this.upgrade[v]; if (typeof f !== 'function') return no('SAVE_UPGRADE', `is of version ${v}, and there is no upgrade[${v}]`);
      try { all = f(all) ?? all; } catch (e) { return no('SAVE_UPGRADE', `upgrade[${v}] failed: ${e?.stack ?? e}`); }
    }
    let before = null; try { before = this._encode([...this.kept.values()]); } catch {} const waiting = this.waiting, ids = this.ids;
    try {
      this.waiting = {}; for (const k in all) if (!this.kept.has(k)) this.waiting[k] = all[k];
      this.ids = new Map(); return this._apply(all, [...this.kept.values()], this.ids);
    } catch (e) {
      this.waiting = waiting; this.ids = ids; let back = ''; try { if (before) this._apply(before, [...this.kept.values()], new Map()); else back = ' (and what was there before could not be put back)'; } catch (e2) { back = ` (and what was there before could not be put back: ${e2.message})`; }
      this.bad.add(slot); this.problem = e.code ?? 'SAVE_READ'; console.error(`${e.code ? '' : 'SAVE_READ: '}'${slot}' is not read${back}. ${e?.stack ?? e}`); return false;
    }
  }
  /** Everything kept as it was when keep() was called: a new game. */
  reset() { this.waiting = null; this.problem = null; return this._apply({}, [...this.kept.values()], this.ids = new Map()); }
  /** The slots, the newest first: {slot, at (Date), version, info, broken: null or why it cannot be read}. */
  list() {
    const found = [], start = this._key(''); let s; try { s = this._storage(); for (let i = 0; i < s.length; i++) { const k = s.key(i); if (k.startsWith(start) && !k.slice(start.length).includes('/')) found.push(k); } } catch { return []; }
    return found.map(k => { const h = this._head(s.getItem(k)); return {slot: decodeURIComponent(k.slice(start.length)), at: new Date(h.at ?? 0), version: h.version ?? null, info: h.info ?? null, broken: h.broken}; }).sort((a, b) => b.at - a.at);
  }
  has(slot = 'auto') { try { return this._storage().getItem(this._key(slot)) !== null; } catch { return false; } }
  remove(slot = 'auto') { try { this._storage().removeItem(this._key(slot)); } catch {} this.bad.delete(slot); }

  _no(code, text) { this.problem = code; console.warn(`${code}: ${text}`); return false; }
  _storage() { return this.storage ?? globalThis.localStorage ?? fail('SAVE_CLOSED', 'there is no localStorage here'); }
  _key(slot) { if (typeof slot !== 'string') fail('SAVE_SLOT', 'a slot is a text'); return `${this.name}/save/${encodeURIComponent(slot)}`; }
  _text(info) {
    const all = {...this.waiting, ...this._encode([...this.kept.values()])}; // what no keep() has asked for yet is not lost
    const body = JSON.stringify(all); return JSON.stringify({save: FORMAT, version: this.version, at: Date.now(), size: body.length, info}) + '\n' + body;
  }
  _head(text) {
    let h = null; const end = text.indexOf('\n'); try { h = JSON.parse(text.slice(0, end)); } catch {} if (end < 0 || !Number.isInteger(h?.save) || !Number.isInteger(h.version)) return {broken: 'SAVE_DAMAGED'};
    return {...h, broken: h.save > FORMAT || h.version > this.version ? 'SAVE_NEWER' : text.length - end - 1 !== h.size ? 'SAVE_DAMAGED' : null};
  }

  // ---- where things are at home: at the place where keep() found them ----

  /** What an object holds: [key, value, step of the path]. */
  _inside(v, kind) {
    const all = [], add = (k, x, p = k) => all.push([k, x, p]), named = k => !this.skip.has(k);
    if (kind === 'array') for (let i = 0; i < v.length; i++) add(i, v[i]);
    else if (kind === 'map') { let i = 0; for (const [k, x] of v) { const o = typeof k === 'object' && k !== null; if (o) add('key', k, `~key ${i}`); add(k, x, o ? `~${i}` : typeof k === 'string' ? k : `~${typeof k} ${String(k)}`); i++; } }
    else if (kind === 'set') { let i = 0; for (const x of v) add(i, x, i++); }
    else if (kind === 'object') { if (Object.keys(v.userData).length) add('userData', v.userData); for (const k of fieldsOf(v, kind)) if (named(k)) add(k, v[k], '.' + k); }
    else if (kind === 'plain' || kind === 'class' || kind === 'fields') for (const k of fieldsOf(v, kind)) if (named(k)) add(k, v[k]);
    return all;
  }
  _settle(root, v, path, depth) {
    const kind = kindOf(v); if (!kind || kind === 'part' || this.homes.has(v) || this.tables.has(v) || (root.make && depth === 0 && !isList(v))) return;
    if (depth > DEEP) fail('SAVE_LARGE', `${wordsOf(root.name, path).slice(0, 200)}... goes more than ${DEEP} levels down`); if (root.home.size > MANY) fail('SAVE_LARGE', `'${root.name}' holds more than ${MANY} things; at ${wordsOf(root.name, path).slice(0, 200)}. Leave a field out with new Save(name, {skip: ['field']})`);
    this.homes.set(v, {root, path, parent: kind === 'object' ? v.parent : null, world: kind === 'body' ? v.world ?? null : null}); root.home.set(path, v);
    if (depth === 0 && root.make) return; for (const [, x, p] of this._inside(v, kind)) this._settle(root, x, step(path, p), depth + 1);
  }
  // The nodes of the start by their place: what a save does not know yet is taken from there.
  _firsts(root, node, path) {
    root.first.set(path, node); if (root.make) return; const type = special(node), all = type === 'list' ? node.v : Array.isArray(node) ? node : null; if (all) { all.forEach((n, i) => this._firsts(root, n, step(path, i))); return; }
    if (node === null || typeof node !== 'object') return; if (type === 'object') { if (node.userData) this._firsts(root, node.userData, step(path, 'userData')); for (const k in node.fields ?? {}) this._firsts(root, node.fields[k], step(path, '.' + k)); return; }
    if (type === 'plain' || type === 'class' || fieldTypes.has(type)) { for (const k in node.v) this._firsts(root, node.v[k], step(path, k)); return; } if (!type) for (const k in node) if (k[0] !== '$') this._firsts(root, node[k], step(path, k));
  }

  // ---- writing ----

  // A new thing that cannot be made again (an enemy that was shot and is still somebody's target) is written as null, and named; the rest is written.
  _encode(roots, start = false) { const lost = new Set(); for (;;) { const n = lost.size, result = this._encodeOnce(roots, start, lost); if (lost.size === n) return result; } }
  _tell(e) { const text = e.message.replace(/\[\d+\]/g, '[]'); if (!this.told.has(text)) { this.told.add(text); console.error(e.message + ' It is null in the saved game.'); } }
  _encodeOnce(roots, start, lost) {
    // First everything is found, with all places that hold it. One of them owns it, the others point there: a root; its home; a thing of a list with make; the first.
    const before = lost.size, seen = new Set(), edges = [], tops = new Map(), values = roots.map(r => [r, r.get()]), made = new Map(), things = new Set(); let count = 0;
    const inside = v => { let l = made.get(v); if (!l) { l = kindOf(v) === 'own' ? [['v', v.toJSON(), '']] : this._inside(v, kindOf(v)); made.set(v, l); } return l; };
    const elsewhere = (v, root) => start && this.homes.get(v) && this.homes.get(v).root !== root, counts = (v, root) => { const kind = kindOf(v); return kind && kind !== 'part' && !this.tables.has(v) && !lost.has(v) && !elsewhere(v, root); };
    const look = (v, root, path, parent, p, depth) => {
      if (!counts(v, root)) return; if (parent) edges.push([v, parent, p]); if (seen.has(v)) return; seen.add(v);
      if (depth > DEEP || ++count > MANY) fail('SAVE_LARGE', `${wordsOf(root.name, path).slice(0, 200)}: ${depth > DEEP ? `more than ${DEEP} levels down` : `more than ${MANY} things`}. Leave a field out with new Save(name, {skip: ['field']})`);
      const kind = kindOf(v); if ((kind === 'class' || kind === 'object') && (root.make || this.homes.has(v))) checkClass(v, wordsOf(root.name, path)); for (const [, x, q] of inside(v)) { if (depth === 0 && root.make && isList(v)) things.add(x); look(x, root, step(path, q), v, q, depth + 1); }
    };
    for (const [r, v] of values) if (counts(v, r) && !tops.has(v)) tops.set(v, r); for (const [r, v] of values) { if (r.make && !isList(v)) things.add(v); look(v, r, '', null, '', 0); }
    const owner = new Map(), held = new Map(), reached = new Set(), add = (v, parent) => { const l = held.get(parent); if (l) l.push(v); else held.set(parent, [v]); };
    for (const v of seen.keys()) owner.set(v, {parent: null, p: '', score: tops.has(v) ? 0 : 5});
    for (const [v, parent, p] of edges) { const o = owner.get(v), h = this.homes.get(v), g = this.homes.get(parent), score = h && g && h.root === g.root && h.path === step(g.path, p) ? 1 : things.has(v) && tops.get(parent)?.make ? 2 : things.has(parent) ? 3 : 4; if (score < o.score) Object.assign(o, {parent, p, score}); }
    for (const [v, o] of owner) if (o.parent) add(v, o.parent);
    const reach = v => { const next = [v]; reached.add(v); while (next.length) for (const w of held.get(next.pop()) ?? []) if (!reached.has(w)) { reached.add(w); next.push(w); } }; for (const v of tops.keys()) reach(v);
    while (reached.size < seen.size) for (const [v, parent, p] of edges) if (!reached.has(v) && reached.has(parent)) { Object.assign(owner.get(v), {parent, p}); reach(v); } // a ring that only owned itself: opened where something else points to it

    // Waiting roots still use the numbers in the file. Reserve them and keep their
    // incoming edges, even when nothing in the loaded half points back.
    const nodes = new Map(), ids = new Map(), lists = [], pending = new Map();
    let next = 1;
    if (!start && this.waiting && Object.keys(this.waiting).length) {
      for (const [id, v] of this.ids) {
        next = Math.max(next, id + 1);
        if (seen.has(v)) ids.set(v, id);
      }
      for (const fix of this.fixes) {
        if (!pending.has(fix.root)) pending.set(fix.root, new Map());
        pending.get(fix.root).set(fix.path, fix.node);
      }
      const reserve = n => {
        if (!n || typeof n !== 'object') return;
        if (Number.isInteger(n.$id)) next = Math.max(next, n.$id + 1);
        for (const child of Object.values(n)) reserve(child);
      };
      reserve(this.waiting);
    }
    const refTo = v => { if (!ids.has(v)) ids.set(v, next++); return {$: 'ref', v: ids.get(v)}; };
    const encode = (v, root, path, parent, p, mode) => {
      if (mode !== 'home' || start || v === null || typeof v !== 'object' || this.homes.has(v) || !kindOf(v) || kindOf(v) === 'part') return write(v, root, path, parent, p, mode);
      try { return write(v, root, path, parent, p, mode); } catch (e) { if (e.code !== 'SAVE_NEW' && e.code !== 'SAVE_FUNCTION') throw e; lost.add(v); this._tell(e); return null; }
    };
    const write = (v, root, path, parent, p, mode) => {
      switch (typeof v) {
        case 'undefined': return {$: 'undefined'}; case 'bigint': return {$: 'bigint', v: String(v)}; case 'number': return Number.isFinite(v) && !Object.is(v, -0) ? v : {$: 'number', v: Object.is(v, -0) ? '-0' : String(v)}; case 'string': case 'boolean': return v;
      }
      if (v === null) return pending.get(root)?.get(path) ?? null;
      if (lost.has(v)) return null; const where = () => wordsOf(root.name, path), kind = kindOf(v), table = this.tables.get(v); if (table !== undefined) return {$: 'table', v: table};
      if (kind === 'part') { if (mode === 'new') fail('SAVE_FUNCTION', `${where()} is ${typeof v === 'function' ? 'a function' : `a ${v.constructor?.name}`} in something that came after keep(), so it cannot be made again when the game is read.`); return mode === 'made' && kindOf(parent) === 'plain' ? {$: 'part'} : undefined; }
      if (elsewhere(v, root)) { const h = this.homes.get(v); return {$: 'home', v: [h.root.name, h.path]}; }
      const place = owner.get(v); if (place.parent !== parent || (parent ? place.p !== p : tops.get(v) !== root)) return refTo(v);
      const h = this.homes.get(v), mark = {}; let inner = mode;
      if (h && !(mode === 'home' && h.root === root && h.path === path)) { mark.$at = [h.root.name, h.path]; inner = 'home'; } else if (h) inner = 'home';
      else if (mode !== 'made') {
        if (SOLID.has(kind)) fail('SAVE_NEW', `${where()} is a ${v.constructor?.name || kind} that was not there when keep() was called, so it cannot be made again when the game is read. ${root.make ? 'Keep it under a name of its own.' : `For things that come and go: keep('${root.name}', ..., {make: data => new thing, drop: thing => take it away}); for something it only points to: keep that under a name of its own.`}`);
        if (mode === 'home') mark.$new = true; inner = 'new';
      }
      if (h && root.make && path === '') inner = 'home';
      const child = (x, q) => encode(x, root, step(path, q), v, q, root.make && path === '' ? 'made' : inner);
      const fields = () => { const o = {}; for (const [k, x, p] of inside(v)) { const n = child(x, p); if (n !== undefined) o[k] = n; } if (h && kind !== 'object') this._gone(h, o, k => k); return o; };
      let node; const simple = !Object.keys(mark).length;
      switch (kind) {
        case 'array': node = {$: 'list', v: inside(v).map(([, x, p]) => { const n = child(x, p); return n === undefined ? {$: 'part'} : n; }), ...mark}; lists.push([node, simple]); break;
        case 'plain': { const o = fields(); node = simple && !Object.keys(o).some(k => k[0] === '$') ? o : {$: 'plain', v: o, ...mark}; break; }
        case 'class': node = {$: 'class', v: fields(), ...mark}; break; case 'fields': node = {$: mathName.get(protoOf(v)), v: fields(), ...mark}; break;
        case 'math': node = {$: mathName.get(protoOf(v)), v: v.toArray().map(x => typeof x === 'number' ? encode(x) : x), ...mark}; break;
        case 'date': node = {$: 'date', v: v.getTime(), ...mark}; break; case 'typed': node = {$: 'typed', type: typedName(v), v: base64(new Uint8Array(v.buffer, v.byteOffset, v.byteLength)), ...mark}; break;
        case 'set': node = {$: 'set', v: inside(v).map(([, x, p]) => { const n = child(x, p); return n === undefined ? fail('SAVE_FUNCTION', `${where()} holds a function or a part of the page`) : n; }), ...mark}; break;
        case 'map': { const l = inside(v), all = []; for (let i = 0; i < l.length; i++) { const o = l[i][0] === 'key' && l[i][2] === `~key ${all.length}`, k = o ? child(l[i][1], l[i++][2]) : encode(l[i][0]), x = child(l[i][1], l[i][2]); if (k === undefined || x === undefined) fail('SAVE_FUNCTION', `${where()} holds a function or a part of the page`); all.push([k, x]); } node = {$: 'map', v: all, ...mark}; break; }
        case 'own': node = {$: 'own', v: encode(inside(v)[0][1], root, step(path, ''), v, '', 'new'), ...mark}; break;
        case 'body': { const a = q => [q.x, q.y, q.z, ...(q.w === undefined ? [] : [q.w])].map(x => encode(x)); node = {$: 'body', position: a(v.position), quaternion: a(v.quaternion), velocity: a(v.velocity), angularVelocity: a(v.angularVelocity), ...mark}; break; }
        case 'object': {
          node = {$: 'object', position: v.position.toArray().map(x => encode(x)), quaternion: v.quaternion.toArray().map(x => encode(x)), scale: v.scale.toArray().map(x => encode(x)), visible: v.visible, ...mark}; const f = {};
          for (const [k, x, p] of inside(v)) { const n = child(x, p); if (n === undefined) continue; if (k === 'userData' && p === 'userData') node.userData = n; else f[k] = n; } if (h) this._gone(h, f, k => '.' + k); if (Object.keys(f).length) node.fields = f;
          if (h && v.parent !== h.parent) { if (!v.parent) node.parent = null; else if (seen.has(v.parent)) node.parent = refTo(v.parent); else if (!start) console.warn(`SAVE_PARENT: ${where()} is in another group than when keep() was called, one that is not kept; it will be read into its first one`); }
        }
      }
      nodes.set(v, node); return node;
    };
    const result = {}; for (const [r, v] of values) { const n = encode(v, r, '', null, '', r.make && !isList(v) ? 'made' : 'home'); result[r.name] = n === undefined ? null : n; }
    if (lost.size > before) return null;
    for (const [v, id] of ids) { let n = nodes.get(v); if (!n.$) { const o = {...n}; for (const k in n) delete n[k]; n.$ = 'plain'; n.v = o; } n.$id = id; }
    // A list that nothing points to is written as a plain one.
    const plain = new Set(lists.filter(([n, simple]) => simple && !n.$id).map(l => l[0])), tidy = n => { if (n === null || typeof n !== 'object') return n; if (plain.has(n)) n = n.v; for (const k in n) n[k] = tidy(n[k]); return n; };
    return tidy(result);
  }
  // What was there at the start and has been taken away since.
  _gone(home, fields, name) { const first = home.root.first.get(home.path), old = !first ? null : special(first) === 'object' ? first.fields : special(first) ? first.v : first; for (const k in old ?? {}) if (!(k in fields) && k[0] !== '$' && !this.skip.has(k)) fields[k] = {$: 'gone'}; }

  // ---- reading ----

  _apply(all, roots, ids) {
    const run = new Reading(this, ids, all);
    try {
      for (const r of roots) if (r.make) run.empty(r);
      for (const r of roots) { const saved = r.name in all, node = saved ? all[r.name] : r.start, at = {root: r, path: '', mode: 'home', live: null, space: saved ? run.saved : run.start(r)}; if (r.make && isThing(node) && !['array', 'map', 'set'].includes(KINDS[special(node) ?? 'plain'])) r.set(run.thing(node, at, null)); else run.put(node, at, v => r.set?.(v)); }
      run.finish(); return true;
    } catch (e) { run.undo(); throw e; }
  }
}

const isThing = n => n !== null && typeof n === 'object' && !Array.isArray(n) && !n.$at && !!KINDS[special(n) ?? 'plain'];
/** One read. Where a node goes (`at`): {root, path, mode, live, space}. mode: 'home': into the object that was at this place at keep(); 'new': made here;
 * 'made': into what make() gave (`live`); 'copy': the data for make(). space: what the numbers of the pointers mean. */
class Reading {
  constructor(save, ids, all) { this.save = save; this.saved = {ids, all}; this.starts = new Map(); this.used = new Set(); this.fixes = []; this.fills = []; this.late = []; this.things = []; this.missing = false; }
  /** The pointers in the start of a root: to its own things, which are at home unless make() gives them. */
  start(root) { let s = this.starts.get(root); if (!s) { const homes = new Map(); for (const [path, n] of root.first) if (n?.$id) homes.set(n.$id, path); this.starts.set(root, s = {ids: new Map(), all: root.start, find: id => root.home.get(homes.get(id))}); } return s; }
  empty(root) { const c = root.get(); if (!isList(c)) { if (c) root.drop(c, null); return; } const all = c instanceof Map ? [...c] : [...c].map((v, i) => [i, v]); if (Array.isArray(c)) c.length = 0; else c.clear(); for (const [k, v] of all) if (v && typeof v === 'object') root.drop(v, k); }
  finish() {
    const {save} = this, rest = [];
    for (const f of this.fixes) if (!f()) { if (!save.waiting || !Object.keys(save.waiting).length) fail('SAVE_GONE', 'something points to a thing that is not in the save'); rest.push(f); } // kept later: keep() goes on
    save.fixes = rest; save.fills = rest.length ? this.fills : []; for (const f of this.fills) f(); for (const f of this.late) f();
  }
  undo() { for (const [root, v, k] of this.things) { const c = root.get(); if (!isList(c) ? c !== v : c instanceof Map ? c.get(k) !== v : Array.isArray(c) ? !c.includes(v) : !c.has(v)) try { root.drop(v, k); } catch {} } }

  put(n, at, set) {
    if (special(n) !== 'ref') return set(this.make(n, at)); const {ids, find} = at.space, get = () => ids.get(n.v) ?? find?.(n.v); if (at.mode === 'copy') return set(this.copyOf(n.v, at) ?? get()); const v = get(); if (v !== undefined) return set(v); set(null); const resolve = () => { const w = get(); if (w === undefined) return this.missing; set(w); return true; };
    this.fixes.push(Object.assign(resolve, {root: at.root, path: at.path, node: n})); // missing: it was inside of something that make() did not give
  }
  // The data for make() may point to a vector or a list that belongs to another thing: it gets a copy too.
  copyOf(id, at) {
    const {space, copies} = at; if (copies.has(id)) return copies.get(id);
    if (!space.nodes) { space.nodes = new Map(); const look = n => { if (n === null || typeof n !== 'object') return; if (n.$id) space.nodes.set(n.$id, n); for (const k in n) look(n[k]); }; look(space.all); }
    const n = space.nodes.get(id); return n && !SOLID.has(KINDS[special(n)]) ? this.make(n, at) : undefined;
  }
  home(name, path) { return this.save.kept.get(name)?.home.get(path); }

  /** given: the thing make() gave for this node. What make() does not give is null, and named; everything else is read. */
  make(n, at, given = null) {
    if (at.mode !== 'made' || given || !n || typeof n !== 'object') return this.fit(n, at, given);
    try { return this.fit(n, at, null); } catch (e) { if (e.code !== 'SAVE_MADE') throw e; this.missing = true; this.save._tell(e); return null; }
  }
  fit(n, at, given) {
    if (n === null || typeof n !== 'object') return n; const {save} = this, {root, path, mode, space} = at, where = () => wordsOf(root.name, path), type = special(n) ?? (Array.isArray(n) ? 'list' : 'plain'), body = special(n) ? n.v : n;
    switch (type) {
      case 'undefined': return undefined; case 'bigint': return BigInt(body); case 'number': return Number(body);
      case 'part': return kindOf(at.live) === 'part' ? at.live : mode === 'copy' ? undefined : fail(mode === 'made' ? 'SAVE_MADE' : 'SAVE_GONE', `${where()} was a function or a part of the page, and there is none now${mode === 'made' ? '; make() has to give it.' : ''}`);
      case 'table': return save.known[body] ?? fail('SAVE_GONE', `${where()}: there is no '${body}' in the tables any more`);
      case 'home': return this.home(...body) ?? fail('SAVE_GONE', `${where()}: ${wordsOf(...body)} is not kept`);
    }
    const kind = KINDS[type] ?? (fieldTypes.has(type) ? 'fields' : ARRAYS.includes(type) ? 'math' : fail('SAVE_DAMAGED', `${where()} is a '${type}'`)), solid = SOLID.has(kind); if (solid && mode === 'copy' && kind !== 'class') return undefined;
    // The object to fill, if there is one, and the place its fields belong to.
    let target = given, own = at;
    if (!given && mode !== 'copy') {
      if (n.$at) { target = this.home(...n.$at); own = {...at, root: save.kept.get(n.$at[0]) ?? root, path: n.$at[1], mode: 'home'}; } else if (mode === 'home' && !n.$new) target = root.home.get(path); else if (mode === 'made' && solid) target = at.live; // the rest of a made thing is replaced: it may be a constant of the game
      const there = target; if (target && (this.used.has(target) || !this.fits(target, kind, type, n))) target = null;
      if (solid && !target) fail(mode === 'made' && !n.$at ? 'SAVE_MADE' : 'SAVE_GONE', `${where()} was ${kind === 'object' ? 'an Object3D' : kind === 'body' ? 'a body' : 'an object of a class'} and is ${!there ? 'not there' : this.used.has(there) ? 'the same as another one' : `a ${there.constructor?.name}`} now${mode === 'made' ? '; make() has to give it.' : ''}`);
      if (!target && own.mode === 'home') own = {...own, mode: 'new'};
    }
    const old = target ?? (mode === 'made' && kindOf(at.live) === kind ? at.live : null), took = v => { if (mode !== 'copy') this.used.add(v); if (n.$id) (mode === 'copy' ? at.copies : space.ids).set(n.$id, v); return v; };
    const sub = (x, key, live, set) => this.put(x, {root: own.root, path: step(own.path, key), mode: own.mode, live, space, copies: at.copies}, set), numbers = l => l.map(x => typeof x === 'object' ? Number(x.v) : x);
    switch (kind) {
      case 'math': return took(target ?? new THREE[type]()).fromArray(body.map(x => x && typeof x === 'object' ? Number(x.v) : x));
      case 'date': { const v = took(target ?? new Date()); v.setTime(body); return v; }
      case 'typed': { const b = bytes(body); if (!target) return took(new TYPED[n.type](b.buffer)); new Uint8Array(target.buffer, target.byteOffset, target.byteLength).set(b); return took(target); }
      case 'plain': case 'class': case 'fields': { const v = took(target ?? (kind === 'fields' ? new THREE[type]() : {})); this.fill(v, body, k => k, own, old, sub); return v; }
      case 'array': case 'set': case 'map': return this.collect(kind, body, took(target ?? (kind === 'array' ? [] : kind === 'set' ? new Set() : new Map())), own, old, sub, space);
      case 'own': took(target); this.put(body, {root: own.root, path: step(own.path, ''), mode: 'new', live: null, space}, data => this.late.push(() => target.fromJSON(data))); return target;
      case 'body':
        took(target); for (const k of ['position', 'quaternion', 'velocity', 'angularVelocity']) target[k].set(...numbers(n[k]));
        for (const [k, from] of [['previousPosition', 'position'], ['interpolatedPosition', 'position'], ['previousQuaternion', 'quaternion'], ['interpolatedQuaternion', 'quaternion']]) target[k]?.set?.(...numbers(n[from]));
        target.force?.set?.(0, 0, 0); target.torque?.set?.(0, 0, 0); target.wakeUp?.(); return target;
      case 'object': {
        took(target); for (const k of ['position', 'quaternion', 'scale']) target[k].fromArray(numbers(n[k])); target.visible = n.visible; if (!target.matrixAutoUpdate) target.updateMatrix(); target.matrixWorldNeedsUpdate = true;
        this.fill(target, {...(n.userData && {userData: n.userData}), ...n.fields}, k => k === 'userData' ? k : '.' + k, own, target, sub); if (!n.userData && (own.mode !== 'home' || !own.root.first.has(step(own.path, 'userData')))) target.userData = {};
        if (own.mode === 'home') { const go = p => { if (target.parent !== p) { if (p) p.add(target); else target.removeFromParent(); } }; if ('parent' in n) this.put(n.parent, {root, path, mode: 'home', live: null, space}, go); else go(save.homes.get(target).parent); }
        return target;
      }
    }
  }
  fits(v, kind, type, n) { const k = kindOf(v); return (k === kind || (k === 'class' && kind === 'plain')) && (kind !== 'math' && kind !== 'fields' || mathName.get(protoOf(v)) === type) && (kind !== 'typed' || typedName(v) === n.type && v.byteLength === bytes(n.v).length); }

  fill(v, data, name, at, old, sub) {
    const {skip} = this.save, kind = kindOf(v), write = (k, x) => { if (!(k in v) || !Object.is(v[k], x)) v[k] = x; };
    for (const k in data) { if (k === '__proto__' || skip.has(k)) continue; if (special(data[k]) === 'gone') { if (kindOf(v[k]) !== 'part') delete v[k]; } else sub(data[k], name(k), old?.[k], x => write(k, x)); }
    if (old && old !== v) for (const k of fieldsOf(old, 'plain')) if (!(k in data) && kindOf(old[k]) === 'part') v[k] = old[k]; // functions of what was replaced
    if (at.mode !== 'home') return;
    // Not in the save: as at the start (the field is newer than the save), or not there at all.
    for (const k of new Set([...fieldsOf(v, kind), ...this.startKeys(at, kind)])) {
      if (k in data || skip.has(k) || kindOf(v[k]) === 'part') continue; const path = step(at.path, name(k)); if (at.root.first.has(path)) this.put(at.root.first.get(path), {root: at.root, path, mode: 'home', live: v[k], space: this.start(at.root)}, x => write(k, x)); else delete v[k];
    }
  }
  startKeys(at, kind) { const n = at.root.first.get(at.path); return !n ? [] : kind === 'object' ? [...(n.userData ? ['userData'] : []), ...Object.keys(n.fields ?? {})] : Object.keys((special(n) ? n.v : n) ?? {}); }

  collect(kind, body, v, at, old, sub, space) {
    const {root} = at, makes = root.make && at.path === '' && at.mode !== 'copy', items = body.map(() => [undefined, undefined]), was = kind === 'array' && old ? [...old] : [];
    body.forEach((x, i) => {
      const item = items[i], set = y => { item[1] = y; }; let y = x, p = i;
      if (kind === 'map') { y = x[1]; const k = x[0], object = k && typeof k === 'object' && !['number', 'bigint', 'undefined'].includes(special(k)); sub(k, `~key ${i}`, null, z => { item[0] = z; }); p = object ? `~${i}` : typeof item[0] === 'string' ? item[0] : `~${typeof item[0]} ${String(item[0])}`; }
      if (!makes) return sub(y, p, was[i], set);
      if (!isThing(y) && !Array.isArray(y) || y.$at) return sub(y, p, null, set); set(this.thing(y, {root, path: step(at.path, p), space}, kind === 'map' ? item[0] : i));
    });
    const fill = () => { if (kind === 'array') { v.length = 0; for (const x of items) v.push(x[1]); } else { v.clear(); for (const x of items) kind === 'set' ? v.add(x[1]) : v.set(x[0], x[1]); } };
    fill(); this.fills.push(fill); return v;
  }
  /** What make() gives for a node, with everything that was saved. */
  thing(n, {root, path, space}, key) {
    const place = {root, path, live: null, space, copies: new Map()}, thing = root.make(this.make(n, {...place, mode: 'copy'}), key), words = () => `make of '${root.name}', for ${wordsOf(root.name, path)},`;
    if (thing instanceof Promise) fail('SAVE_MAKE', `${words()} gave a promise; load what it needs before read()`); if (!thing || typeof thing !== 'object') fail('SAVE_MAKE', `${words()} gave ${thing === null ? 'null' : typeof thing}`);
    this.things.push([root, thing, key]); const type = special(n) ?? (Array.isArray(n) ? 'list' : 'plain'); if (!this.fits(thing, KINDS[type], type, n)) fail('SAVE_MAKE', `${words()} gave a ${thing.constructor?.name}, which is not what was saved`);
    return this.make(n, {...place, mode: 'made'}, thing);
  }
}
