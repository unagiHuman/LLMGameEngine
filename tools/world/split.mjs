// One large .glb or .gltf into a folder of squares for `World` (js/engine/world.js, world.open). Node 22 or later, nothing to install.
//   node split.mjs <file.glb> <new folder> [--size 64] [--far 2.5] [--three <folder of three>]
// --size: metres of a square. --far: metres; what is smaller is lost in the shape seen from far away (0: none is made).
// Docs: spec/js-world-split-v1.md.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath, pathToFileURL} from 'node:url';
import {createRequire} from 'node:module';
import {colours} from './images.mjs';

const fail = (code, text) => { throw Error(`${code}: ${text}`); }, WIDTH = {SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT2: 4, MAT3: 9, MAT4: 16};
const KIND = {5120: Int8Array, 5121: Uint8Array, 5122: Int16Array, 5123: Uint16Array, 5125: Uint32Array, 5126: Float32Array}, FULL = {5120: 127, 5121: 255, 5122: 32767, 5123: 65535, 5125: 4294967295};
const IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
const times = (a, b) => { const r = Array(16); for (let c = 0; c < 4; c++) for (let i = 0; i < 4; i++) r[4 * c + i] = a[i] * b[4 * c] + a[4 + i] * b[4 * c + 1] + a[8 + i] * b[4 * c + 2] + a[12 + i] * b[4 * c + 3]; return r; };
const apply = (m, x, y, z) => [m[0] * x + m[4] * y + m[8] * z + m[12], m[1] * x + m[5] * y + m[9] * z + m[13], m[2] * x + m[6] * y + m[10] * z + m[14]];
const compose = (t = [0, 0, 0], q = [0, 0, 0, 1], s = [1, 1, 1]) => { const [x, y, z, w] = q; return [(1 - 2 * (y * y + z * z)) * s[0], 2 * (x * y + z * w) * s[0], 2 * (x * z - y * w) * s[0], 0, 2 * (x * y - z * w) * s[1], (1 - 2 * (x * x + z * z)) * s[1], 2 * (y * z + x * w) * s[1], 0, 2 * (x * z + y * w) * s[2], 2 * (y * z - x * w) * s[2], (1 - 2 * (x * x + y * y)) * s[2], 0, t[0], t[1], t[2], 1]; };
const determinant = m => m[0] * (m[5] * m[10] - m[6] * m[9]) - m[4] * (m[1] * m[10] - m[2] * m[9]) + m[8] * (m[1] * m[6] - m[2] * m[5]);
// A node of three.js keeps a move, a turn and a scale only: whether this matrix is more than that.
const skewed = m => { const c = [m.slice(0, 3), m.slice(4, 7), m.slice(8, 11)], l = c.map(v => Math.hypot(...v)); if (l.some(v => v < 1e-12)) return false; return [[0, 1], [0, 2], [1, 2]].some(([a, b]) => Math.abs(c[a][0] * c[b][0] + c[a][1] * c[b][1] + c[a][2] * c[b][2]) > 1e-4 * l[a] * l[b]); };

export async function readGltf(file, three = null) {
  const bytes = fs.readFileSync(file), folder = path.dirname(file); let json, chunk = null;
  if (bytes.length > 12 && bytes.readUInt32LE(0) === 0x46546c67) { if (bytes.readUInt32LE(4) !== 2) fail('JS_SPLIT_FILE', `${file} is glTF ${bytes.readUInt32LE(4)}; 2 is needed`); for (let p = 12; p + 8 <= bytes.length;) { const n = bytes.readUInt32LE(p), k = bytes.readUInt32LE(p + 4), d = bytes.subarray(p + 8, p + 8 + n); if (k === 0x4e4f534a) json = JSON.parse(d.toString('utf8')); else if (k === 0x4e4942) chunk ??= d; p += 8 + n; } }
  else try { json = JSON.parse(bytes.toString('utf8')); } catch { fail('JS_SPLIT_FILE', `${file} is neither .glb nor .gltf`); }
  if (!json?.asset) fail('JS_SPLIT_FILE', `${file} is not glTF 2`);
  const load = uri => { const m = /^data:([^,;]*)[^,]*?(;base64)?,/.exec(uri); if (m) return Buffer.from(m[2] ? uri.slice(m[0].length) : decodeURIComponent(uri.slice(m[0].length)), m[2] ? 'base64' : 'utf8'); const f = path.resolve(folder, decodeURIComponent(uri)); if (!fs.existsSync(f)) fail('JS_SPLIT_FILE', `${file} needs ${f}, which is missing`); return fs.readFileSync(f); };
  const buffers = (json.buffers ?? []).map(b => b.uri === undefined ? chunk : load(b.uri)), jsm = [three && path.join(three, 'examples/jsm'), '../../third_party/three/r174/examples/jsm', '../../js/three/r174/examples/jsm'].filter(Boolean).map(p => path.resolve(path.dirname(fileURLToPath(import.meta.url)), p)).find(p => fs.existsSync(p));
  const helper = name => { if (!jsm) fail('JS_SPLIT_THREE', `the file is compressed and three.js is not beside the tool; pass --three <node_modules/three>`); return path.join(jsm, 'libs', name); };
  const views = []; let meshopt = null;
  for (const v of json.bufferViews ?? []) {
    const packed = v.extensions?.EXT_meshopt_compression; if (!packed) { views.push(buffers[v.buffer]?.subarray(v.byteOffset ?? 0, (v.byteOffset ?? 0) + v.byteLength)); continue; }
    meshopt ??= (await import(pathToFileURL(helper('meshopt_decoder.module.js')))).MeshoptDecoder; await meshopt.ready; const out = new Uint8Array(packed.count * packed.byteStride); meshopt.decodeGltfBuffer(out, packed.count, packed.byteStride, buffers[packed.buffer].subarray(packed.byteOffset ?? 0, (packed.byteOffset ?? 0) + packed.byteLength), packed.mode, packed.filter ?? 'NONE'); views.push(Buffer.from(out.buffer)); v.byteStride ??= packed.byteStride;
  }
  const known = new Map(), g = {json, load, views, file};
  // {array, width, type, componentType, normalized, count}: packed, in the numbers of the file.
  g.read = i => {
    if (known.has(i)) return known.get(i); const a = json.accessors[i], width = WIDTH[a.type], T = KIND[a.componentType], size = T.BYTES_PER_ELEMENT, array = new T(a.count * width);
    const copy = (view, offset, stride, count, to) => { const b = views[view], d = new DataView(b.buffer, b.byteOffset, b.byteLength), get = {5120: 'getInt8', 5121: 'getUint8', 5122: 'getInt16', 5123: 'getUint16', 5125: 'getUint32', 5126: 'getFloat32'}; return (n, w, type) => { for (let k = 0; k < count; k++) for (let c = 0; c < w; c++) n(k, c, d[get[type]](offset + k * stride + c * KIND[type].BYTES_PER_ELEMENT, true)); }; };
    if (a.bufferView !== undefined) copy(a.bufferView, a.byteOffset ?? 0, json.bufferViews[a.bufferView].byteStride || width * size, a.count)((k, c, v) => { array[k * width + c] = v; }, width, a.componentType);
    if (a.sparse) { const s = a.sparse, at = []; copy(s.indices.bufferView, s.indices.byteOffset ?? 0, KIND[s.indices.componentType].BYTES_PER_ELEMENT, s.count)((k, c, v) => { at[k] = v; }, 1, s.indices.componentType); copy(s.values.bufferView, s.values.byteOffset ?? 0, width * size, s.count)((k, c, v) => { array[at[k] * width + c] = v; }, width, a.componentType); }
    const r = {array, width, type: a.type, componentType: a.componentType, normalized: !!a.normalized, count: a.count}; known.set(i, r); return r;
  };
  // Draco: its primitives are unpacked once, into accessors like the others.
  let draco = null; g.primitive = p => p.unpacked ??= {mode: p.mode ?? 4, material: p.material, extras: p.extras, index: p.indices === undefined ? null : g.read(p.indices), attributes: Object.fromEntries(Object.entries(p.attributes).map(([k, i]) => [k, g.read(i)])), targets: p.targets?.map(t => Object.fromEntries(Object.entries(t).map(([k, i]) => [k, g.read(i)])))};
  for (const m of json.meshes ?? []) for (const p of m.primitives) {
    const packed = p.extensions?.KHR_draco_mesh_compression; if (!packed) continue; if (!draco) { const f = helper('draco/gltf/draco_wasm_wrapper.js'), make = createRequire(import.meta.url), code = fs.readFileSync(f, 'utf8'), module = {exports: {}}; new Function('module', 'exports', 'require', '__filename', '__dirname', code + '\nmodule.exports = DracoDecoderModule;')(module, module.exports, make, f, path.dirname(f)); draco = await new Promise(r => { const o = {wasmBinary: fs.readFileSync(helper('draco/gltf/draco_decoder.wasm')), onModuleLoaded: d => r({d})}; module.exports(o); }); }
    const {d} = draco, raw = views[packed.bufferView], decoder = new d.Decoder(), buffer = new d.DecoderBuffer(), mesh = new d.Mesh(); buffer.Init(new Int8Array(raw.buffer, raw.byteOffset, raw.byteLength), raw.byteLength); const ok = decoder.DecodeBufferToMesh(buffer, mesh); if (!ok.ok()) fail('JS_SPLIT_DRACO', ok.error_msg());
    const n = mesh.num_faces() * 3, at = d._malloc(4 * n); decoder.GetTrianglesUInt32Array(mesh, 4 * n, at); const index = {array: new Uint32Array(d.HEAPF32.buffer, at, n).slice(), width: 1, type: 'SCALAR', componentType: 5125, normalized: false, count: n}; d._free(at); const attributes = {};
    for (const [name, i] of Object.entries(p.attributes)) { const id = packed.attributes[name], a = json.accessors[i]; if (id === undefined) { attributes[name] = g.read(i); continue; } const T = KIND[a.componentType], w = WIDTH[a.type], count = mesh.num_points(), size = count * w * T.BYTES_PER_ELEMENT, to = d._malloc(size), type = {5120: d.DT_INT8, 5121: d.DT_UINT8, 5122: d.DT_INT16, 5123: d.DT_UINT16, 5125: d.DT_UINT32, 5126: d.DT_FLOAT32}[a.componentType]; decoder.GetAttributeDataArrayForAllPoints(mesh, decoder.GetAttributeByUniqueId(mesh, id), type, size, to); attributes[name] = {array: new T(d.HEAPF32.buffer, to, count * w).slice(), width: w, type: a.type, componentType: a.componentType, normalized: !!a.normalized, count}; d._free(to); }
    p.unpacked = {mode: 4, material: p.material, extras: p.extras, index, attributes, targets: undefined}; d.destroy(mesh); d.destroy(buffer); d.destroy(decoder);
  }
  return g;
}

// Writes one .glb: only what is used of the source's materials and pictures comes along.
class Glb {
  constructor(world) { this.world = world; this.json = {asset: {version: '2.0', generator: 'LLMGameEngine world split', extras: {engineWorld: {materials: [], textures: [], meshes: []}}}, scene: 0, scenes: [{nodes: []}], nodes: [], buffers: [{byteLength: 0}], bufferViews: [], accessors: []}; this.shared = this.json.asset.extras.engineWorld; this.data = [[]]; this.sizes = [0]; this.maps = {}; }
  list(name) { return this.json[name] ??= []; }
  once(kind, key, make) { const m = this.maps[kind] ??= new Map(); if (!m.has(key)) m.set(key, make()); return m.get(key); }
  accessor(a, target = undefined, buffer = 0) {
    return this.once('accessor' + buffer, a, () => {
      const T = a.array.constructor, size = T.BYTES_PER_ELEMENT, row = a.width * size, stride = target === 34962 ? Math.ceil(row / 4) * 4 : row, bytes = Buffer.alloc(Math.ceil(a.count * stride / 4) * 4), from = Buffer.from(a.array.buffer, a.array.byteOffset, a.array.byteLength); if (stride === row) from.copy(bytes); else for (let i = 0; i < a.count; i++) from.copy(bytes, i * stride, i * row, i * row + row);
      const view = {buffer, byteOffset: this.sizes[buffer], byteLength: a.count * stride}; if (target) view.target = target; if (stride !== row) view.byteStride = stride; this.data[buffer].push(bytes); this.sizes[buffer] += bytes.length; this.json.bufferViews.push(view);
      const min = Array(a.width).fill(Infinity), max = Array(a.width).fill(-Infinity); for (let i = 0; i < a.array.length; i++) { const c = i % a.width, v = a.array[i]; if (v < min[c]) min[c] = v; if (v > max[c]) max[c] = v; }
      this.json.accessors.push({bufferView: this.json.bufferViews.length - 1, componentType: a.componentType, ...a.normalized && {normalized: true}, count: a.count, type: a.type, ...a.count && {min, max}}); return this.json.accessors.length - 1;
    });
  }
  use(name) { if (!(this.json.extensionsUsed ??= []).includes(name)) this.json.extensionsUsed.push(name); if (this.world.g.json.extensionsRequired?.includes(name) && !(this.json.extensionsRequired ??= []).includes(name)) this.json.extensionsRequired.push(name); }
  extensions(o) { for (const k in o?.extensions ?? {}) this.use(k); return o; }
  material(i) {
    if (i === undefined) return undefined; const src = this.world.g.json;
    return this.once('material', i, () => { const walk = o => { if (Array.isArray(o)) return o.map(walk); if (!o || typeof o !== 'object') return o; const r = {}; for (const k in o) { r[k] = k === 'extras' ? o[k] : walk(o[k]); if (/texture$/i.test(k) && Number.isInteger(o[k]?.index)) r[k].index = this.texture(o[k].index); if (k === 'extensions') this.extensions(o); } return r; }; this.list('materials').push(walk(src.materials[i])); this.shared.materials.push('m' + i); return this.json.materials.length - 1; });
  }
  texture(i) {
    const src = this.world.g.json, image = k => this.once('image', k, () => { const from = src.images[k], to = {uri: this.world.image(k)}; if (from.name) to.name = from.name; if (from.mimeType) to.mimeType = from.mimeType; this.list('images').push(to); return this.json.images.length - 1; });
    return this.once('texture', i, () => { const t = structuredClone(src.textures[i]); if (t.source !== undefined) t.source = image(t.source); for (const k in t.extensions ?? {}) if (Number.isInteger(t.extensions[k].source)) t.extensions[k].source = image(t.extensions[k].source); this.extensions(t); if (t.sampler !== undefined) t.sampler = this.once('sampler', t.sampler, () => { this.list('samplers').push(src.samplers[src.textures[i].sampler]); return this.json.samplers.length - 1; }); this.list('textures').push(t); this.shared.textures.push('t' + i); return this.json.textures.length - 1; });
  }
  // def: {primitives: [unpacked], name, weights, extras}; key: the same one in other squares is loaded once.
  mesh(def, key, file = null) {
    return this.once('mesh', def, () => {
      let buffer = 0; if (file) { buffer = this.json.buffers.length; this.json.buffers.push({uri: file, byteLength: 0}); this.data.push([]); this.sizes.push(0); }
      const attributes = o => Object.fromEntries(Object.entries(o).map(([k, a]) => { if (a.componentType !== 5126 && !/^(COLOR|JOINTS|WEIGHTS|TEXCOORD)/.test(k) || /^TEXCOORD/.test(k) && a.componentType !== 5126 && !(a.normalized && a.componentType !== 5120 && a.componentType !== 5122)) this.use('KHR_mesh_quantization'); return [k, this.accessor(a, 34962, buffer)]; }));
      const mesh = {...def.name && {name: def.name}, ...def.weights && {weights: def.weights}, ...def.extras && {extras: def.extras}, primitives: def.primitives.map(p => ({attributes: attributes(p.attributes), ...p.index && {indices: this.accessor(p.index, 34963, buffer)}, ...p.material !== undefined && {material: p.own ? this.own(p.own) : this.material(p.material)}, ...p.mode !== 4 && {mode: p.mode}, ...p.extras && {extras: p.extras}, ...p.targets && {targets: p.targets.map(attributes)}}))};
      this.list('meshes').push(mesh); this.shared.meshes.push(key); return this.json.meshes.length - 1;
    });
  }
  own(m) { return this.once('own', m, () => { this.list('materials').push(m); this.shared.materials.push(null); return this.json.materials.length - 1; }); }
  node(n, top = true) { this.extensions(n); this.json.nodes.push(n); if (top) this.json.scenes[0].nodes.push(this.json.nodes.length - 1); return this.json.nodes.length - 1; }
  write(file) {
    this.data.forEach((d, i) => { this.json.buffers[i].byteLength = this.sizes[i]; if (i) this.world.put(this.json.buffers[i].uri, Buffer.concat(d)); });
    if (!this.sizes[0]) { if (this.json.buffers.length > 1) this.json.buffers[0].byteLength = 4, this.data[0].push(Buffer.alloc(4)), this.sizes[0] = 4; else delete this.json.buffers; } for (const k of ['nodes', 'bufferViews', 'accessors']) if (!this.json[k].length) delete this.json[k]; if (!this.json.scenes[0].nodes.length) delete this.json.scenes[0].nodes;
    let text = Buffer.from(JSON.stringify(this.json)); text = Buffer.concat([text, Buffer.alloc(-text.length & 3, 32)]); const bin = Buffer.concat(this.data[0]), head = Buffer.alloc(20), mid = Buffer.alloc(8), all = 20 + text.length + (bin.length ? 8 + bin.length : 0);
    head.writeUInt32LE(0x46546c67, 0); head.writeUInt32LE(2, 4); head.writeUInt32LE(all, 8); head.writeUInt32LE(text.length, 12); head.writeUInt32LE(0x4e4f534a, 16); mid.writeUInt32LE(bin.length, 0); mid.writeUInt32LE(0x4e4942, 4); const out = Buffer.concat(bin.length ? [head, text, mid, bin] : [head, text]); this.world.put(file, out); return out.length;
  }
}

const triangles = p => { // of a primitive, as corners
  const n = p.index ? p.index.count : p.attributes.POSITION.count, at = p.index ? i => p.index.array[i] : i => i, out = []; if (p.mode === 4) for (let i = 0; i + 2 < n; i += 3) out.push(at(i), at(i + 1), at(i + 2)); else if (p.mode === 5) for (let i = 0; i + 2 < n; i++) i & 1 ? out.push(at(i + 1), at(i), at(i + 2)) : out.push(at(i), at(i + 1), at(i + 2)); else if (p.mode === 6) for (let i = 1; i + 1 < n; i++) out.push(at(0), at(i), at(i + 1)); return out; };
const value = (a, i) => { const v = a.array[i]; return a.normalized ? Math.max(-1, v / FULL[a.componentType]) : v; };

export async function split(file, folder, {size = 64, far = 2.5, three = null, log = console.log} = {}) {
  if (!(size > 0)) fail('JS_SPLIT_SIZE', '--size must be over 0'); if (!(far >= 0)) fail('JS_SPLIT_FAR', '--far must be 0 or more'); if (!fs.existsSync(file)) fail('JS_SPLIT_FILE', `${file} is missing`);
  const listing = path.join(folder, 'world.json'); let before = [];
  if (fs.existsSync(folder) && fs.readdirSync(folder).length) { let old = null; try { old = JSON.parse(fs.readFileSync(listing, 'utf8')); } catch {} if (old?.engineWorld !== 1) fail('JS_SPLIT_FOLDER', `${folder} holds something else; name a new folder`); before = old.files; }
  const g = await readGltf(file, three), {json} = g, said = new Set(), warn = t => { if (!said.has(t)) { said.add(t); log('JS_SPLIT_NOTE: ' + t); } }, files = new Map(), nodes = json.nodes ?? [], sum = {cut: 0, shared: 0};
  const world = {g, put(name, bytes) { files.set(name, bytes); }, image: k => world.images[k] ??= (() => { const i = json.images[k], b = i.uri === undefined ? g.views[i.bufferView] : g.load(i.uri), kind = b[0] === 0x89 ? 'png' : b[0] === 0xff ? 'jpg' : b.toString('latin1', 8, 12) === 'WEBP' ? 'webp' : b[0] === 0xab ? 'ktx2' : 'avif', name = `images/${crypto.createHash('sha1').update(b).digest('hex').slice(0, 12)}.${kind}`; world.put(name, b); return name; })(), images: []};
  // Where every node is, as three.js would place it.
  const parent = Array(nodes.length).fill(-1), at = Array(nodes.length), order = [], roots = json.scenes?.[json.scene ?? 0]?.nodes ?? nodes.map((_, i) => i).filter(i => !nodes.some(n => n.children?.includes(i)));
  const walk = (i, m, from) => { const n = nodes[i]; parent[i] = from; at[i] = times(m, n.matrix ?? compose(n.translation, n.rotation, n.scale)); order.push(i); for (const c of n.children ?? []) walk(c, at[i], i); }; for (const r of roots) walk(r, IDENTITY, -1);
  if ((json.scenes?.length ?? 1) > 1) warn('only the first (default) scene is used');
  // What moves stays whole: the topmost animated node with all below it; the bones of a skin with its mesh.
  const tops = new Map(), up = i => { const p = [i]; while (parent[i] >= 0) p.push(i = parent[i]); return p; };
  for (const a of json.animations ?? []) for (const c of a.channels) if (at[c.target.node]) tops.set(c.target.node, new Set([c.target.node]));
  nodes.forEach((n, i) => { if (n.skin === undefined || !at[i]) return; const s = json.skins[n.skin], paths = s.joints.map(up); let root = paths[0].find(k => paths.every(p => p.includes(k))) ?? s.joints[0]; const team = new Set([root, i]); for (const k of team) { for (const m of tops.get(k) ?? []) team.add(m); } for (const k of team) tops.set(k, team); });
  for (const i of [...tops.keys()]) { const above = up(i).slice(1).filter(k => tops.has(k)); if (above.length) { const top = tops.get(above[above.length - 1]), mine = tops.get(i); for (const m of mine) { top.add(m); tops.set(m, top); } } }
  const inside = Array(nodes.length).fill(null); for (const [i, team] of tops) if (!up(i).slice(1).some(k => tops.has(k))) { const mark = k => { inside[k] = team; for (const c of nodes[k].children ?? []) mark(c); }; mark(i); }
  const box = () => [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity], grow = (b, x, y, z) => { if (x < b[0]) b[0] = x; if (y < b[1]) b[1] = y; if (z < b[2]) b[2] = z; if (x > b[3]) b[3] = x; if (y > b[4]) b[4] = y; if (z > b[5]) b[5] = z; };
  const local = new Map(), bounds = (mesh, m, b = box()) => { if (!local.has(mesh)) { const l = box(); for (const p of json.meshes[mesh].primitives) { const a = g.primitive(p).attributes.POSITION; for (let i = 0; i < a.count; i++) grow(l, value(a, 3 * i), value(a, 3 * i + 1), value(a, 3 * i + 2)); } local.set(mesh, l); } const l = local.get(mesh); for (let k = 0; k < 8; k++) grow(b, ...apply(m, l[k & 1 ? 3 : 0], l[k & 2 ? 4 : 1], l[k & 4 ? 5 : 2])); return b; };
  // A tight one, for deciding: a turned mesh has a box around its box otherwise.
  const tight = (mesh, m) => { const b = box(); for (const p of json.meshes[mesh].primitives) { const a = g.primitive(p).attributes.POSITION; for (let i = 0; i < a.count; i++) grow(b, ...apply(m, value(a, 3 * i), value(a, 3 * i + 1), value(a, 3 * i + 2))); } return b; };
  const squares = new Map(), square = (x, z) => { const k = x + ',' + z; if (!squares.has(k)) squares.set(k, {x, z, items: [], far: []}); return squares.get(k); }, cell = v => Math.round(v / size), ofBox = b => square(cell((b[0] + b[3]) / 2), cell((b[2] + b[5]) / 2)), common = [], users = new Map();
  const count = (mesh, s) => { if (!users.has(mesh)) users.set(mesh, new Set()); users.get(mesh).add(s); }, lights = json.extensions?.KHR_lights_punctual?.lights ?? [];
  const label = n => ({...n.name !== undefined && {name: n.name}, ...n.extras && {extras: n.extras}});

  // Cuts triangles at the borders of squares. Both sides of a border get the same corners.
  const cut = (i, mesh, m) => {
    const parts = new Map(), n = [m[5] * m[10] - m[6] * m[9], m[6] * m[8] - m[4] * m[10], m[4] * m[9] - m[5] * m[8], m[2] * m[9] - m[1] * m[10], m[0] * m[10] - m[2] * m[8], m[1] * m[8] - m[0] * m[9], m[1] * m[6] - m[2] * m[5], m[2] * m[4] - m[0] * m[6], m[0] * m[5] - m[1] * m[4]], turned = determinant(m) < 0 ? -1 : 1;
    json.meshes[mesh].primitives.forEach((raw, pi) => {
      const p = g.primitive(raw), names = Object.keys(p.attributes), offset = {}; let width = 0; for (const k of names) { offset[k] = width; width += p.attributes[k].width; } const N = p.attributes.POSITION.count, all = new Float64Array(N * width);
      for (const k of names) { const a = p.attributes[k], o = offset[k], w = a.width; for (let v = 0; v < N; v++) { for (let c = 0; c < w; c++) all[v * width + o + c] = value(a, v * w + c); if (k === 'POSITION') { const q = apply(m, all[v * width + o], all[v * width + o + 1], all[v * width + o + 2]); for (let c = 0; c < 3; c++) all[v * width + o + c] = q[c]; } else if (k === 'NORMAL' || k === 'TANGENT') { const x = all[v * width + o], y = all[v * width + o + 1], z = all[v * width + o + 2], q = k === 'NORMAL' ? [n[0] * x + n[3] * y + n[6] * z, n[1] * x + n[4] * y + n[7] * z, n[2] * x + n[5] * y + n[8] * z].map(e => e * turned) : [m[0] * x + m[4] * y + m[8] * z, m[1] * x + m[5] * y + m[9] * z, m[2] * x + m[6] * y + m[10] * z], l = Math.hypot(...q) || 1; for (let c = 0; c < 3; c++) all[v * width + o + c] = q[c] / l; if (k === 'TANGENT') all[v * width + o + 3] *= turned; } } }
      const P = offset.POSITION, row = v => all.subarray(v * width, v * width + width), tri = triangles(p);
      const part = (x, z) => { const k = x + ',' + z; if (!parts.has(k)) parts.set(k, {x, z, list: new Map()}); const l = parts.get(k).list; if (!l.has(pi)) l.set(pi, {rows: [], index: [], seen: new Map(), p, names, offset, width}); return l.get(pi); };
      const cross = (a, b, axis, line) => { if (a[P] > b[P] || a[P] === b[P] && (a[P + 1] > b[P + 1] || a[P + 1] === b[P + 1] && a[P + 2] > b[P + 2])) [a, b] = [b, a]; const t = (line - a[axis]) / (b[axis] - a[axis]), r = new Float64Array(width); for (let c = 0; c < width; c++) r[c] = a[c] + (b[c] - a[c]) * t; r[axis] = line; if (offset.TANGENT !== undefined) r[offset.TANGENT + 3] = a[offset.TANGENT + 3]; return r; };
      const clip = (poly, axis, line, sign) => { const out = []; for (let k = 0; k < poly.length; k++) { const a = poly[k], b = poly[(k + 1) % poly.length], ina = sign * (a[axis] - line) >= 0, inb = sign * (b[axis] - line) >= 0; if (ina) out.push(a); if (ina !== inb && a[axis] !== line && b[axis] !== line) out.push(cross(a, b, axis, line)); } return out; };
      const put = (part, r, key) => { let k = part.seen.get(key); if (k === undefined) { k = part.rows.length; part.rows.push(r); part.seen.set(key, k); } return k; };
      for (let t = 0; t < tri.length; t += 3) {
        const c = [tri[t], tri[t + (turned < 0 ? 2 : 1)], tri[t + (turned < 0 ? 1 : 2)]], r = c.map(row), xs = r.map(v => v[P]), zs = r.map(v => v[P + 2]); let x0 = cell(Math.min(...xs)), x1 = cell(Math.max(...xs)), z0 = cell(Math.min(...zs)), z1 = cell(Math.max(...zs));
        if (x1 > x0 && Math.max(...xs) === (x1 - .5) * size) x1--; if (z1 > z0 && Math.max(...zs) === (z1 - .5) * size) z1--; // touches the border only
        if (x0 === x1 && z0 === z1) { const q = part(x0, z0); for (let k = 0; k < 3; k++) q.index.push(put(q, r[k], c[k])); continue; }
        for (let x = x0; x <= x1; x++) { let strip = r; if (x > x0) strip = clip(strip, P, (x - .5) * size, 1); if (x < x1) strip = clip(strip, P, (x + .5) * size, -1); if (strip.length < 3) continue; for (let z = z0; z <= z1; z++) { let poly = strip; if (z > z0) poly = clip(poly, P + 2, (z - .5) * size, 1); if (z < z1) poly = clip(poly, P + 2, (z + .5) * size, -1); if (poly.length < 3) continue; const q = part(x, z), ks = poly.map(v => { const k = r.indexOf(v); return put(q, v, k >= 0 ? c[k] : v.join()); }); for (let k = 1; k + 1 < ks.length; k++) if (ks[0] !== ks[k] && ks[k] !== ks[k + 1] && ks[0] !== ks[k + 1]) q.index.push(ks[0], ks[k], ks[k + 1]); } }
      }
    });
    sum.cut++;
    for (const {x, z, list} of parts.values()) {
      const primitives = []; for (const {rows, index, p, names, offset, width: w} of list.values()) { if (!index.length) continue; const attributes = {}; for (const k of names) { const a = p.attributes[k], array = new Float32Array(rows.length * a.width); rows.forEach((r, v) => { for (let c = 0; c < a.width; c++) array[v * a.width + c] = r[offset[k] + c] - (k === 'POSITION' ? c === 0 ? x * size : c === 2 ? z * size : 0 : 0); }); if (k === 'NORMAL' || k === 'TANGENT') for (let v = 0; v < rows.length; v++) { const l = Math.hypot(array[v * a.width], array[v * a.width + 1], array[v * a.width + 2]) || 1; for (let c = 0; c < 3; c++) array[v * a.width + c] /= l; } attributes[k] = {array, width: a.width, type: a.type, componentType: 5126, normalized: false, count: rows.length}; }
        const T = rows.length < 65535 ? Uint16Array : Uint32Array; primitives.push({mode: 4, material: p.material, extras: p.extras, attributes, index: {array: T.from(index), width: 1, type: 'SCALAR', componentType: T === Uint16Array ? 5123 : 5125, normalized: false, count: index.length}}); }
      if (primitives.length) { const s = square(x, z), def = {name: json.meshes[mesh].name, extras: json.meshes[mesh].extras, primitives}; s.items.push({node: label(nodes[i]), def, matrix: null}); s.far.push({def, matrix: IDENTITY}); }
    }
  };

  const whole = mesh => json.meshes[mesh].whole ??= {name: json.meshes[mesh].name, weights: json.meshes[mesh].weights, extras: json.meshes[mesh].extras, primitives: json.meshes[mesh].primitives.map(g.primitive), mesh};
  for (const m of json.meshes ?? []) for (const p of m.primitives) if (p.extensions?.KHR_materials_variants) warn('the variants of materials are left out; the first is used');
  const drawn = new Set();
  for (const i of order) {
    const n = nodes[i], m = at[i], light = n.extensions?.KHR_lights_punctual?.light, team = inside[i];
    if (team) {
      if (drawn.has(team)) continue; drawn.add(team); const b = box(); let skinned = false; const look = k => { const q = nodes[k]; if (q.mesh !== undefined && q.skin === undefined) bounds(q.mesh, at[k], b); if (q.skin !== undefined) { skinned = true; for (const j of json.skins[q.skin].joints) grow(b, ...at[j].slice(12, 15)); } for (const c of q.children ?? []) look(c); }; const heads = [...team].filter(k => !up(k).slice(1).some(a => inside[a])); heads.forEach(look); if (b[0] === Infinity) heads.forEach(k => grow(b, ...at[k].slice(12, 15)));
      if (Math.max(b[3] - b[0], b[5] - b[2]) > size) warn(`"${n.name ?? 'node ' + i}" moves and is larger than a square; it stays whole, in the square of its middle`);
      const s = ofBox(b); s.items.push({team: heads}); const show = k => { const q = nodes[k]; if (q.mesh !== undefined) { if (q.skin === undefined) { count(q.mesh, s); s.far.push({def: whole(q.mesh), matrix: at[k], world: true}); } } for (const c of q.children ?? []) show(c); }; heads.forEach(show); continue;
    }
    const lit = light !== undefined, everywhere = lit && lights[light].type === 'directional' || n.camera !== undefined;
    if (everywhere) common.push(i);
    if (n.mesh !== undefined) {
      const set = json.meshes[n.mesh], many = n.extensions?.EXT_mesh_gpu_instancing;
      if (many) {
        const a = Object.fromEntries(Object.entries(many.attributes).map(([k, v]) => [k, g.read(v)])), total = Object.values(a)[0].count, groups = new Map(), get = (k, v) => a[k] && Array.from({length: a[k].width}, (_, c) => value(a[k], v * a[k].width + c));
        for (let v = 0; v < total; v++) { const w = times(m, compose(get('TRANSLATION', v), get('ROTATION', v), get('SCALE', v))), s = ofBox(bounds(n.mesh, w)); if (!groups.has(s)) groups.set(s, []); groups.get(s).push(v); s.far.push({def: whole(n.mesh), matrix: w, world: true}); }
        for (const [s, list] of groups) { count(n.mesh, s); s.items.push({node: label(n), def: whole(n.mesh), matrix: m, many: Object.fromEntries(Object.entries(a).map(([k, q]) => { const array = new q.array.constructor(list.length * q.width); list.forEach((v, j) => { for (let c = 0; c < q.width; c++) array[j * q.width + c] = q.array[v * q.width + c]; }); return [k, {...q, array, count: list.length}]; }))}); }
      } else {
        const morphs = set.primitives.some(p => p.targets), flat = set.primitives.every(p => (p.mode ?? 4) >= 4), rough = bounds(n.mesh, m), b = Math.max(rough[3] - rough[0], rough[5] - rough[2]) > size ? tight(n.mesh, m) : rough, big = Math.max(b[3] - b[0], b[5] - b[2]) > size;
        if (!morphs && flat && (big || skewed(m))) cut(i, n.mesh, m); else { if (big) warn(`"${n.name ?? set.name ?? 'node ' + i}" is larger than a square and ${morphs ? 'changes its shape' : 'has lines or points'}; it stays whole`); const s = ofBox(b); count(n.mesh, s); s.items.push({node: label(n), def: whole(n.mesh), matrix: m, weights: n.weights}); s.far.push({def: whole(n.mesh), matrix: m, world: true}); }
      }
    }
    // Lamps, and empty nodes that mark a place.
    if (lit && !everywhere || n.mesh === undefined && !lit && n.camera === undefined && (n.extras || !n.children?.length)) square(cell(m[12]), cell(m[14])).items.push({node: label(n), matrix: m, light: lit && !everywhere ? light : undefined});
  }

  // Files.
  const moved = (m, x, z) => { const r = [...m]; r[12] -= x * size; r[14] -= z * size; return r; }, bytesOf = def => def.primitives.reduce((s, p) => s + (p.index?.array.byteLength ?? 0) + Object.values(p.attributes).reduce((t, a) => t + a.array.byteLength, 0), 0);
  const place = (out, def) => { if (def.mesh === undefined) return out.mesh(def, null); const apart = users.get(def.mesh)?.size > 1 && bytesOf(def) > 2048; if (apart && !def.counted) { def.counted = true; sum.shared++; } return out.mesh(def, 'g' + def.mesh, apart ? `shared/${def.mesh}.bin` : null); };
  const lamp = (out, light) => { const list = ((out.json.extensions ??= {}).KHR_lights_punctual ??= {lights: []}).lights; return {KHR_lights_punctual: {light: out.once('light', light, () => { list.push(lights[light]); return list.length - 1; })}}; };
  const tree = (out, k, ids, m = null) => { const q = nodes[k], n = {...label(q)}; if (m) n.matrix = m; else for (const e of ['matrix', 'translation', 'rotation', 'scale']) if (q[e]) n[e] = q[e]; if (q.weights) n.weights = q.weights; if (q.mesh !== undefined) n.mesh = q.skin === undefined ? place(out, whole(q.mesh)) : out.mesh(whole(q.mesh), null); if (q.extensions?.KHR_lights_punctual) n.extensions = lamp(out, q.extensions.KHR_lights_punctual.light); if (q.camera !== undefined) n.camera = out.once('camera', q.camera, () => { out.list('cameras').push(json.cameras[q.camera]); return out.json.cameras.length - 1; }); const id = out.node(n, false); ids.set(k, id); if (q.children?.length) n.children = q.children.map(c => tree(out, c, ids)); return id; };
  const table = {}; let made = 0;
  for (const s of [...squares.values()].sort((a, b) => a.z - b.z || a.x - b.x)) {
    if (!s.items.length) continue; const out = new Glb(world), ids = new Map();
    for (const t of s.items) {
      if (t.team) { for (const k of t.team) { const id = tree(out, k, ids), above = parent[k] < 0 ? IDENTITY : at[parent[k]]; out.node({matrix: moved(above, s.x, s.z), children: [id]}); } continue; }
      const n = {...t.node}; if (t.matrix) n.matrix = moved(t.matrix, s.x, s.z); if (t.weights) n.weights = t.weights; if (t.def) n.mesh = place(out, t.def); if (t.light !== undefined) n.extensions = lamp(out, t.light); if (t.many) n.extensions = {EXT_mesh_gpu_instancing: {attributes: Object.fromEntries(Object.entries(t.many).map(([k, a]) => [k, out.accessor(a)]))}}; out.node(n);
    }
    for (const [k] of ids) { const q = nodes[k]; if (q.skin !== undefined) out.json.nodes[ids.get(k)].skin = out.once('skin', q.skin, () => { const from = json.skins[q.skin]; out.list('skins').push({...from.name && {name: from.name}, joints: from.joints.map(j => ids.get(j)), ...ids.has(from.skeleton) && {skeleton: ids.get(from.skeleton)}, ...from.inverseBindMatrices !== undefined && {inverseBindMatrices: out.accessor(g.read(from.inverseBindMatrices))}}); return out.json.skins.length - 1; }); }
    if (ids.size) for (const a of json.animations ?? []) { const channels = a.channels.filter(c => ids.has(c.target.node)); if (!channels.length) continue; const samplers = [], map = new Map(); for (const c of channels) if (!map.has(c.sampler)) { const q = a.samplers[c.sampler]; map.set(c.sampler, samplers.length); samplers.push({...q, input: out.accessor(g.read(q.input)), output: out.accessor(g.read(q.output))}); } out.list('animations').push({...a.name && {name: a.name}, samplers, channels: channels.map(c => ({sampler: map.get(c.sampler), target: {...c.target, node: ids.get(c.target.node)}}))}); }
    table[s.x + ',' + s.z] = 1; out.write(`${s.x}_${s.z}.glb`); made++;
  }
  // From far away: corners closer than `far` become one, in flat colours.
  if (far > 0) {
    const looks = new Map(), look = i => { if (looks.has(i)) return looks.get(i); const m = i === undefined ? {} : json.materials[i], pbr = m.pbrMetallicRoughness ?? {}, f = pbr.baseColorFactor ?? [1, 1, 1, 1], t = pbr.baseColorTexture, tex = t && json.textures[t.index], source = tex && (tex.source ?? Object.values(tex.extensions ?? {}).find(e => Number.isInteger(e.source))?.source); let picture = null; if (source !== undefined) { const im = json.images[source]; picture = colours(im.uri === undefined ? g.views[im.bufferView] : g.load(im.uri)); if (!picture) warn(`the colours of the picture "${im.name ?? source}" cannot be read (only PNG and JPEG); far away only the colour of its material is seen`); }
      const tr = t?.extensions?.KHR_texture_transform, glow = m.emissiveTexture ? [0, 0, 0] : (m.emissiveFactor ?? [0, 0, 0]); const r = {both: !!m.doubleSided, skip: m.alphaMode === 'BLEND', f, picture, set: 'TEXCOORD_' + (tr?.texCoord ?? t?.texCoord ?? 0), uv: (u, v) => { if (!tr) return [u, v]; const [sx, sy] = tr.scale ?? [1, 1], q = tr.rotation ?? 0, c = Math.cos(q), s = Math.sin(q), [ox, oy] = tr.offset ?? [0, 0]; return [c * u * sx + s * v * sy + ox, -s * u * sx + c * v * sy + oy]; }, glow}; looks.set(i, r); return r; };
    for (const s of squares.values()) {
      const corners = new Map(), faces = new Map(), half = size / 2, eps = size * 1e-6;
      for (const {def, matrix, world: placed} of s.far) { const m = placed ? moved(matrix, s.x, s.z) : matrix, turned = determinant(m) < 0;
        for (const p of def.primitives) { if (p.mode < 4) continue; const l = look(p.material); if (l.skip) continue; const a = p.attributes.POSITION, uv = p.attributes[l.set], col = p.attributes.COLOR_0, ids = new Array(a.count), tri = triangles(p);
          for (let v = 0; v < a.count; v++) { const [x, y, z] = apply(m, value(a, 3 * v), value(a, 3 * v + 1), value(a, 3 * v + 2)), edge = (c) => Math.abs(c - half) < eps ? 'r' : Math.abs(c + half) < eps ? 'l' : Math.floor((c + half) / far), key = edge(x) + ',' + Math.floor(y / far) + ',' + edge(z); let c = corners.get(key); if (!c) corners.set(key, c = {x: 0, y: 0, z: 0, n: 0, id: corners.size, seen: new Set()}); const same = Math.round(x * 512) + ',' + Math.round(y * 512) + ',' + Math.round(z * 512); if (!c.seen.has(same)) { c.seen.add(same); c.x += x; c.y += y; c.z += z; c.n++; } ids[v] = c; }
          for (let t = 0; t < tri.length; t += 3) { const v = [tri[t], tri[t + (turned ? 2 : 1)], tri[t + (turned ? 1 : 2)]], c = v.map(k => ids[k]); if (c[0] === c[1] || c[1] === c[2] || c[0] === c[2]) continue; let r = l.f.slice(0, 3); if (l.picture) { const q = uv ? l.picture.sample(...l.uv((value(uv, 2 * v[0]) + value(uv, 2 * v[1]) + value(uv, 2 * v[2])) / 3, (value(uv, 2 * v[0] + 1) + value(uv, 2 * v[1] + 1) + value(uv, 2 * v[2] + 1)) / 3)) : l.picture.mean; r = r.map((e, k) => e * q[k]); } if (col) r = r.map((e, k) => e * v.reduce((q, w) => q + value(col, w * col.width + k), 0) / 3); r = r.map((e, k) => Math.min(1, e + l.glow[k]));
            const low = c.reduce((q, e) => e.id < q.id ? e : q), k0 = c.indexOf(low), o = [c[k0], c[(k0 + 1) % 3], c[(k0 + 2) % 3]], key = o.map(e => e.id).join() + l.both; let f = faces.get(key); if (!f) faces.set(key, f = {o, r: [0, 0, 0], n: 0, both: l.both}); f.r = f.r.map((e, k) => e + r[k]); f.n++; } } }
      // One mesh for what is seen from both sides, one for the rest (an outline's shell must stay unseen from outside).
      if (!faces.size) continue; const out = new Glb(world);
      for (const both of [false, true]) { const seen = new Map(), pos = [], tint = [], index = []; for (const f of faces.values()) { if (f.both !== both) continue; const r = f.r.map(e => Math.round(e / f.n * 63) / 63); for (const c of f.o) { const key = c.id + ',' + r.join(); let k = seen.get(key); if (k === undefined) { seen.set(key, k = seen.size); const e = c.n; pos.push(c.x / e, c.y / e, c.z / e); tint.push(...r.map(q => Math.round(q * 65535)), 65535); } index.push(k); } }
      if (!index.length) continue; const T = seen.size < 65535 ? Uint16Array : Uint32Array; out.node({mesh: out.mesh({primitives: [{mode: 4, material: 0, own: {name: 'far', pbrMetallicRoughness: {metallicFactor: 0, roughnessFactor: 1}, ...both && {doubleSided: true}}, attributes: {POSITION: {array: Float32Array.from(pos), width: 3, type: 'VEC3', componentType: 5126, count: seen.size}, COLOR_0: {array: Uint16Array.from(tint), width: 4, type: 'VEC4', componentType: 5123, normalized: true, count: seen.size}}, index: {array: T.from(index), width: 1, type: 'SCALAR', componentType: T === Uint16Array ? 5123 : 5125, count: index.length}}]}, null)}); sum.far = (sum.far ?? 0) + index.length / 3; }
      out.write(`far/${s.x}_${s.z}.glb`); table[s.x + ',' + s.z] = 2;
    }
  }
  if (common.length) { const out = new Glb(world); for (const i of common) { const n = nodes[i], o = {...label(n), matrix: at[i]}; if (n.extensions?.KHR_lights_punctual && lights[n.extensions.KHR_lights_punctual.light].type === 'directional') o.extensions = lamp(out, n.extensions.KHR_lights_punctual.light); if (n.camera !== undefined) { out.list('cameras').push(json.cameras[n.camera]); o.camera = out.json.cameras.length - 1; } out.node(o); } out.write('common.glb'); }
  const result = {engineWorld: 1, id: crypto.createHash('sha1').update([...files].map(([k, b]) => k + crypto.createHash('sha1').update(b).digest('hex')).sort().join()).digest('hex').slice(0, 12), size, ...common.length && {common: 'common.glb'}, squares: table, files: [...files.keys()].sort()};
  for (const f of before) if (!files.has(f) && !f.includes('..') && !path.isAbsolute(f)) fs.rmSync(path.join(folder, f), {force: true});
  for (const [name, b] of files) { const to = path.join(folder, name); fs.mkdirSync(path.dirname(to), {recursive: true}); fs.writeFileSync(to, b); } fs.mkdirSync(folder, {recursive: true}); fs.writeFileSync(listing, JSON.stringify(result));
  const total = [...files.values()].reduce((s, b) => s + b.length, 0), largest = Math.max(0, ...[...files].filter(([k]) => /^-?\d+_-?\d+\.glb$/.test(k)).map(([, b]) => b.length)); if (made && Math.max(...[...squares.values()].map(s => Math.abs(s.x))) * size > 4000) warn('the world reaches farther than 4 km from the middle; places are less exact out there');
  log(`JS_SPLIT_DONE: ${made} squares of ${size} m, ${files.size} files, ${(total / 1e6).toFixed(1)} MB (largest square ${(largest / 1e6).toFixed(2)} MB), ${sum.cut} large meshes cut, ${sum.shared} meshes shared${far > 0 ? `, ${sum.far ?? 0} triangles far away` : ''}: ${folder}`); return result;
}

if (process.argv[1] && import.meta.url === pathToFileURL(fs.realpathSync(process.argv[1])).href) {
  const words = [], options = {}; for (let i = 2; i < process.argv.length; i++) { const a = process.argv[i]; if (a.startsWith('--')) { if (!['size', 'far', 'three'].includes(a.slice(2)) || process.argv[i + 1] === undefined) { console.error(`JS_SPLIT_OPTION: ${a}; there are --size <m>, --far <m>, --three <folder>`); process.exit(2); } options[a.slice(2)] = a === '--three' ? process.argv[++i] : Number(process.argv[++i]); } else words.push(a); }
  if (words.length !== 2) { console.error('node split.mjs <file.glb> <new folder> [--size 64] [--far 2.5]'); process.exit(2); }
  try { await split(path.resolve(words[0]), path.resolve(words[1]), options); } catch (e) { console.error(/^JS_/.test(e.message) ? e.message : e.stack); process.exit(1); }
}
