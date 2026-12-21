mergeInto(LibraryManager.library, {
  fish_get__deps: ['$UTF16ToString'],
  fish_get: (h, p) => Module.fish.add(Module.fish.table[h][UTF16ToString(p)]),
  fish_index: (h, i) => Module.fish.add(Module.fish.table[h][i]),
  fish_put__deps: ['$UTF16ToString'],
  fish_put: (h, p, v) => { Module.fish.table[h][UTF16ToString(p)] = Module.fish.table[v] },
  fish_invoke__deps: ['$UTF16ToString'],
  fish_invoke: (h, p, a, b, c) => {
    const f = Module.fish, t = f.table
    f.flush()
    const name = UTF16ToString(p)
    if (b === 0) t[h][name](t[a])
    else t[h][name](t[a], t[b], t[c])
  },
  fish_number: v => Module.fish.add(v),
  fish_num: h => Number(Module.fish.table[h]),
  fish_kind: h => {
    const x = Module.fish.table[h]
    return x === undefined ? 0 : x === null ? 1 : typeof x === 'number' ? 2 :
      Array.isArray(x) ? 4 : typeof x === 'object' ? 3 : 5
  },
  fish_array_type: h => Module.fish.type(h),
  fish_length: h => Module.fish.table[h].length,
  fish_pointer: (h, type) => Module.fish.pointer(h, type)
})
