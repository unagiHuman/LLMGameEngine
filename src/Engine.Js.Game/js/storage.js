// Engine.Js.Game (J28): localStorage and sessionStorage as in a browser. The values and the file are C#'s (JsStorage): this
// is only the Storage object. Node has getters of the same names; they are replaced, never called (Node warns when its
// localStorage is read). One page, so no 'storage' event: a browser sends it only to other documents.
const hosts = new WeakMap();
const host = s => { const h = hosts.get(s); if (!h) throw TypeError('Illegal invocation'); return h; };
const need = (args, n, name) => { if (args.length < n) throw TypeError(`Failed to execute '${name}' on 'Storage': ${n} argument${n > 1 ? 's' : ''} required, but only ${args.length} present.`); };
const store = (h, k, v) => {
  k = `${k}`; v = `${v}`;
  if (!h.set(k, v)) throw new DOMException(`Failed to execute 'setItem' on 'Storage': Setting the value of '${k}' exceeded the quota.`, 'QuotaExceededError');
};
class Storage {
  constructor() { throw TypeError('Illegal constructor'); }
  get length() { return host(this).length(); }
  key(index) { need(arguments, 1, 'key'); const h = host(this), i = index >>> 0; return i < h.length() ? h.key(i) : null; }
  getItem(key) { need(arguments, 1, 'getItem'); return host(this).get(`${key}`); }
  setItem(key, value) { need(arguments, 2, 'setItem'); store(host(this), key, value); }
  removeItem(key) { need(arguments, 1, 'removeItem'); host(this).remove(`${key}`); }
  clear() { host(this).clear(); }
}
for (const name of ['length', 'key', 'getItem', 'setItem', 'removeItem', 'clear'])
  Object.defineProperty(Storage.prototype, name, {enumerable: true});
Object.defineProperty(Storage.prototype, Symbol.toStringTag, {value: 'Storage', configurable: true});

// localStorage.name, localStorage['name'], delete, in, Object.keys: the stored names; the methods' names stay the methods'.
function storage(h) {
  const own = k => typeof k === 'string' && !(k in Storage.prototype);
  const proxy = new Proxy(Object.create(Storage.prototype), {
    get: (t, k, r) => own(k) ? h.get(k) ?? undefined : Reflect.get(t, k, r),
    has: (t, k) => own(k) ? h.get(k) !== null : Reflect.has(t, k),
    set: (t, k, v) => { if (typeof k === 'string') { store(h, k, v); return true; } return Reflect.set(t, k, v); },
    deleteProperty: (t, k) => { if (own(k)) { h.remove(k); return true; } return Reflect.deleteProperty(t, k); },
    ownKeys: t => [...Array.from({length: h.length()}, (_, i) => h.key(i)), ...Reflect.ownKeys(t).filter(k => typeof k === 'symbol')],
    getOwnPropertyDescriptor(t, k) {
      if (typeof k !== 'string') return Reflect.getOwnPropertyDescriptor(t, k);
      const value = h.get(k); // also a stored 'getItem': listed, as in Chrome, while s.getItem stays the method
      return value === null ? undefined : {value, writable: true, enumerable: true, configurable: true};
    },
    defineProperty(t, k, d) { if (typeof k !== 'string') return Reflect.defineProperty(t, k, d); if (!('value' in d)) return false; store(h, k, d.value); return true; },
    preventExtensions: () => false,
  });
  hosts.set(proxy, h);
  return proxy;
}
export function installStorage(win, local, session) {
  Object.defineProperty(win, 'Storage', {value: Storage, writable: true, configurable: true, enumerable: false});
  for (const [name, h] of [['localStorage', local], ['sessionStorage', session]]) {
    const s = storage(h);
    Object.defineProperty(win, name, {get: () => s, configurable: true, enumerable: true});
  }
}
