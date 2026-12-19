// Engine.Js.Offload (J18): the page side. Evaluated by C# before the page's scripts; returns the installer.
// - Each page module that converted code needs gets lines added to its end (game.js's __pageModuleAppend hook): they hand
//   the module's own bindings (classes, module-level arrays) to __offload.modules, and swap the converted methods of its
//   classes for a call into C#. The module itself runs unchanged.
// - verify: each call runs the JavaScript method and the C# one from the same state and compares every typed array,
//   number and vector of `this` and of the object arguments (tolerance: absolute or relative 1e-6, the larger). The
//   page continues from the JavaScript result.
// - scan: every method of the page modules' classes is timed (self and inclusive ms, calls).
(function (native, configJson) {
  const config = JSON.parse(configJson);
  const g = globalThis;
  const now = () => performance.now();
  const off = g.__offload = {modules: Object.create(null), original: [], instances: new Set()};
  const ids = new WeakMap();
  let nextId = 0;
  const idOf = o => { let id = ids.get(o); if (id === undefined) { ids.set(o, id = ++nextId); off.instances.add(o); } return id; };
  const rootUrl = config.root.endsWith('/') ? config.root : config.root + '/';
  const rel = u => {
    const clean = u.replace(/[?#].*$/, '');
    if (!clean.toLowerCase().startsWith(rootUrl.toLowerCase())) return null;
    return decodeURIComponent(clean.slice(rootUrl.length));
  };
  const byModule = new Map();
  for (const e of config.entries) { if (!byModule.has(e.module)) byModule.set(e.module, []); byModule.get(e.module).push(e); }
  const names = config.modules || {};

  g.__pageModuleAppend = (u, source) => {
    const r = rel(u);
    if (r == null) return null;
    const want = new Set(names[r] || []);
    for (const e of byModule.get(r) || []) want.add(e.class);
    let classes = [];
    if (config.scan && source) classes = [...String(source).matchAll(/^(?:export\s+)?class\s+([A-Za-z_$][\w$]*)/gm)].map(m => m[1]);
    for (const c of classes) want.add(c);
    if (!want.size) return null;
    const list = [...want].map(n => `get ${n}() { return ${n}; }`).join(', ');
    return `\n;globalThis.__offloadModule(${JSON.stringify(r)}, {${list}}, ${JSON.stringify(classes)});\n`;
  };

  // ---- per entry statistics (calls and time of the installed method, C# or JavaScript)
  const stats = config.entries.map(e => ({key: e.key, calls: 0, ms: 0}));
  const verify = {pass: true, calls: 0, tolerance: 'abs or rel 1e-6 (the larger)', entries: config.entries.map(e => ({key: e.key, calls: 0, failedCalls: 0, fields: {}}))};

  g.__offloadModule = (r, bindings, scanClasses) => {
    const mod = off.modules[r] = bindings;
    for (const e of byModule.get(r) || []) {
      const C = mod[e.class];
      if (typeof C !== 'function' || typeof C.prototype[e.method] !== 'function') { console.warn(`JS_OFFLOAD_MISSING ${e.key}: ${r} has no ${e.class}.prototype.${e.method} (runs as JavaScript)`); continue; }
      const orig = C.prototype[e.method];
      off.original[e.index] = orig;
      const st = stats[e.index];
      const call = e.js ? function (...a) {   // --offload-mode off: the JavaScript, timed, its objects tracked for the state hash
        const t0 = now(); idOf(this);
        try { return orig.apply(this, a); } finally { st.calls++; st.ms += now() - t0; }
      } : config.mode === 'verify' ? verifying(e, orig) : function (...a) {
        const t0 = now();
        try { return native(e.native, idOf(this), this, a); } finally { st.calls++; st.ms += now() - t0; }
      };
      Object.defineProperty(call, 'name', {value: e.method});
      C.prototype[e.method] = call;
    }
    if (config.scan) for (const c of scanClasses) scanClass(r, c, mod[c]);
  };

  // ---- verify
  const isVec = v => v && typeof v === 'object' && !Array.isArray(v) && !ArrayBuffer.isView(v) && typeof v.x === 'number' && typeof v.y === 'number';
  function snap(o) {
    const s = {};
    for (const k of Object.keys(o)) {
      const v = o[k];
      if (ArrayBuffer.isView(v)) s[k] = v.slice();
      else if (typeof v === 'number') s[k] = v;
      else if (isVec(v)) s[k] = {x: v.x, y: v.y, z: v.z, w: v.w};
    }
    return s;
  }
  function restore(o, s) {
    for (const k in s) {
      const v = s[k];
      if (ArrayBuffer.isView(v)) o[k].set(v);
      else if (typeof v === 'number') o[k] = v;
      else { const c = o[k]; c.x = v.x; c.y = v.y; if (v.z !== undefined) c.z = v.z; if (v.w !== undefined) c.w = v.w; }
    }
  }
  const objs = (self, a) => [['this', self], ...a.map((v, i) => ['arg' + i, v]).filter(([, v]) => v && typeof v === 'object' && !Array.isArray(v) && !ArrayBuffer.isView(v))];
  const close = (x, y) => x === y || (Number.isNaN(x) && Number.isNaN(y)) || Math.abs(x - y) <= Math.max(1e-6, 1e-6 * Math.abs(x));
  function compare(ve, where, js, cs) {
    let bad = 0;
    for (const k in js) {
      const name = where + '.' + k, a = js[k], b = cs[k];
      const f = ve.fields[name] ??= {maxAbs: 0, maxRel: 0, over: 0, values: 0};
      const one = (x, y, i) => {
        f.values++;
        const d = Math.abs(x - y);
        if (Number.isFinite(d)) { if (d > f.maxAbs) f.maxAbs = d; const rr = x !== 0 ? d / Math.abs(x) : 0; if (rr > f.maxRel) f.maxRel = rr; }
        if (!close(x, y)) { f.over++; bad++; f.first ??= {index: i, js: x, cs: y, call: ve.calls}; }
      };
      if (ArrayBuffer.isView(a)) for (let i = 0; i < a.length; i++) one(a[i], b[i], i);
      else if (typeof a === 'number') one(a, b, -1);
      else for (const c of ['x', 'y', 'z', 'w']) if (a[c] !== undefined) one(a[c], b[c], c);
    }
    return bad;
  }
  function verifying(e, orig) {
    const ve = verify.entries[e.index], st = stats[e.index];
    return function (...a) {
      const list = objs(this, a);
      const before = list.map(([, o]) => snap(o));
      const rJs = orig.apply(this, a);
      const afterJs = list.map(([, o]) => snap(o));
      list.forEach(([, o], i) => restore(o, before[i]));
      const t0 = now();
      const rCs = native(e.native, idOf(this), this, a);
      st.calls++; st.ms += now() - t0;
      const afterCs = list.map(([, o]) => snap(o));
      let bad = 0;
      list.forEach(([w], i) => { bad += compare(ve, w, afterJs[i], afterCs[i]); });
      if (!close(rJs ?? 0, rCs ?? 0)) bad++;
      ve.calls++; verify.calls++;
      if (bad) { ve.failedCalls++; verify.pass = false; }
      list.forEach(([, o], i) => restore(o, afterJs[i]));
      return rJs;
    };
  }

  // ---- scan: self and inclusive time of every method of the page modules' classes
  const scan = Object.create(null);
  const stack = [];
  function scanClass(r, cname, C) {
    if (typeof C !== 'function' || !C.prototype) return;
    for (const m of Object.getOwnPropertyNames(C.prototype)) {
      if (m === 'constructor') continue;
      const d = Object.getOwnPropertyDescriptor(C.prototype, m);
      if (!d || typeof d.value !== 'function') continue;
      const key = r + ':' + cname + '.' + m, f = d.value;
      const s = scan[key] = {calls: 0, selfMs: 0, totalMs: 0};
      C.prototype[m] = function (...a) {
        const t0 = now();
        stack.push(0);
        try { return f.apply(this, a); }
        finally {
          const dt = now() - t0, child = stack.pop();
          s.calls++; s.totalMs += dt; s.selfMs += dt - child;
          if (stack.length) stack[stack.length - 1] += dt;
        }
      };
    }
  }

  // ---- end of the run: statistics, the verify result, the scan, and a hash of the converted objects' state
  off.finish = () => {
    let h = 0x811c9dc5 >>> 0;
    const mix = b => { h ^= b; h = Math.imul(h, 0x01000193) >>> 0; };
    for (const o of off.instances) for (const k of Object.keys(o).sort()) {
      const v = o[k];
      if (ArrayBuffer.isView(v)) { const u = new Uint8Array(v.buffer, v.byteOffset, v.byteLength); for (let i = 0; i < u.length; i++) mix(u[i]); }
    }
    return JSON.stringify({mode: config.mode, entries: stats.map(s => ({...s, msPerCall: s.calls ? s.ms / s.calls : 0})),
      stateHash: h.toString(16).padStart(8, '0'), instances: off.instances.size,
      verify: config.mode === 'verify' ? verify : undefined, scan: config.scan ? scan : undefined});
  };
})
