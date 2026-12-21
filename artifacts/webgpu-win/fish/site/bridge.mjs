// The generated frames read these views before the first callback.
const outputs = {
  deposit: ['acc'],
  step: 'cnt start cur cellOf sid sx sy sz svx svy svz ax ay az vx vy vz px py pz fx fy fz bank phase amp'.split(' '),
  write: ['inst', 'shade']
}
const inputs = {
  deposit: ['px', 'py', 'pz', 'len'],
  step: ['len', 'rnd', 'grid'],
  write: 'px py pz fx fy fz bank phase amp len rnd acc'.split(' ')
}
export const methods = ['deposit', 'step', 'write']

export function bridge(m, threads, school, world) {
  function check(rc) {
    if (rc < 0) throw Error(m.UTF8ToString(m._fish_error()))
    return rc
  }
  if (check(m._fish_init(threads)) !== threads) throw Error('スレッド数の不一致')
  const table = [undefined, null, null, {'src/school.js': school, 'src/world.js': world}]
  const instances = new WeakMap()
  let nextId = 0, current, writeMs
  function layout(name, self, args) {
    const pointers = new Map(), reads = [], writes = []
    const keys = [...outputs[name], ...inputs[name]]
    for (const k of keys) {
      const v = k === 'acc' ? args[0].acc : k === 'grid' ? world.grid : self[k]
      if (!(v instanceof Float32Array || v instanceof Int32Array) || pointers.has(v))
        throw Error('配列の型または重複 ' + k)
      const p = m._fish_alloc(v.byteLength)
      if (!p) throw Error('wasm メモリ不足')
      pointers.set(v, p)
      const row = {p, data: new Uint8Array(v.buffer, v.byteOffset, v.byteLength)}
      reads.push(row)
      if (outputs[name].includes(k)) writes.push(row)
    }
    return {pointers, reads, writes}
  }
  function type(h) {
    const v = table[h]
    return v instanceof Float32Array ? 1 : v instanceof Int32Array ? 2 : v instanceof Float64Array ? 3 : 0
  }
  function flush() {
    const t = performance.now()
    const heap = m.HEAPU8
    for (const {p, data} of current.writes) data.set(heap.subarray(p, p + data.length))
    writeMs += performance.now() - t
  }
  m.fish = {
    table, add: v => table.push(v) - 1, type, flush,
    pointer(h, expected) {
      const p = current.pointers.get(table[h])
      if (!p || type(h) !== expected) throw Error('配列の参照が変わりました')
      return p
    }
  }
  return (index, self, args, sample) => {
    let obj = instances.get(self)
    if (!obj) instances.set(self, obj = {id: ++nextId, layouts: []})
    current = obj.layouts[index] ??= layout(methods[index], self, args)
    table.length = 4
    table[1] = self
    table[2] = args
    writeMs = 0
    const start = performance.now()
    const heap = m.HEAPU8
    for (const {p, data} of current.reads) heap.set(data, p)
    sample.copy = performance.now() - start
    check(m._fish_call(index, obj.id))
    flush()
    sample.writeback = writeMs
  }
}
