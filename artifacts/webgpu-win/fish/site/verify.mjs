// Match Engine.Js.Offload/js/offload.js. Reuse snapshot storage.
const view = ArrayBuffer.isView
const object = v => v && typeof v === 'object' && !Array.isArray(v) && !view(v)
const axes = ['x', 'y', 'z', 'w']
function snap(o, s) {
  for (const k of Object.keys(o)) {
    const v = o[k]
    if (view(v)) (s[k] ??= new v.constructor(v.length)).set(v)
    else if (typeof v === 'number') s[k] = v
    else if (object(v) && typeof v.x === 'number' && typeof v.y === 'number')
      s[k] = {x:v.x, y:v.y, z:v.z, w:v.w}
  }
}
function restore(o, s) {
  for (const k in s) {
    const v = s[k]
    if (view(v)) o[k].set(v)
    else if (typeof v === 'number') o[k] = v
    else for (const c of axes) if (v[c] !== undefined) o[k][c] = v[c]
  }
}
function bits(v, a) {
  const b = new DataView(new ArrayBuffer(8))
  if (a instanceof Float32Array) b.setFloat32(0,v)
  else if (a instanceof Int32Array) b.setInt32(0,v)
  else { b.setFloat64(0,v); return '0x' + b.getBigUint64(0).toString(16).padStart(16,'0') }
  return '0x' + b.getUint32(0).toString(16).padStart(8,'0')
}
export function verifier() {
  const cache = new WeakMap()
  const result = {calls:0, failedCalls:0, pass:true, first:null, entries:{}}
  function check(method, tick, self, args, original, native) {
    const st = result.entries[method] ??= {calls:0, failedCalls:0, fields:{}}
    const list = []
    function save(name, o) {
      let pair = cache.get(o)
      if (!pair) cache.set(o, pair = [{}, {}])
      snap(o, pair[0])
      list.push([name, o, ...pair])
    }
    save('this', self)
    args.forEach((v,i) => { if (object(v)) save('arg'+i, v) })
    const js = original.apply(self,args)
    for (const [,o,before,after] of list) { snap(o,after); restore(o,before) }
    let failed = false
    function compare(name, a, b) {
      const field = st.fields[name] ??= {values:0, maxAbs:0, maxRel:0, over:0}
      function diff(x,y,i) {
        const d = Math.abs(x-y)
        if (Number.isFinite(d)) {
          field.maxAbs = Math.max(field.maxAbs,d)
          if (x !== 0) field.maxRel = Math.max(field.maxRel,d/Math.abs(x))
        }
        if (x === y || (Number.isNaN(x) && Number.isNaN(y)) || d <= Math.max(1e-6,1e-6*Math.abs(x))) return
        field.over++
        failed = true
        field.first ??= {tick, method, count:self.n, name, index:i, js:x, wasm:y, jsHex:bits(x,a), wasmHex:bits(y,a)}
        result.first ??= field.first
      }
      if (view(a)) {
        field.values += a.length
        for (let i=0;i<a.length;i++) if (a[i] !== b[i]) diff(a[i],b[i],i)
      } else if (typeof a === 'number') {
        field.values++
        diff(a,b,-1)
      } else for (const c of axes) if (a[c] !== undefined) { field.values++; diff(a[c],b[c],c) }
    }
    try {
      const cs = native()
      for (const [label,o,,after] of list)
        for (const key in after) compare(label+'.'+key, after[key],o[key])
      compare('return',js ?? 0,cs ?? 0)
      st.calls++
      result.calls++
      if (failed) { st.failedCalls++; result.failedCalls++; result.pass = false }
    } finally {
      for (const [,o,,after] of list) restore(o,after)
    }
    return js
  }
  return {check,result}
}
