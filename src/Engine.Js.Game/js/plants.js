// What grows and lies on a Terrain (terrain.js): grass by the hundred thousand, and copies of any model that stand where they may.
//
//   land.plant(pine, {spacing: 6, above: 10, flatter: 30});            // any Object3D or a list of them; a THREE.LOD brings its own simple forms
//   import {tree, bush, stone} from '../js/engine/plants.js';          // when there is no model: made of numbers
//   land.plant([tree({kind: 'pine', seed: 1}), tree({kind: 'pine', seed: 2})], {spacing: 7});
//
// Far copies are drawn with fewer triangles, which are made here when the model has only one form. Leaves and grass move in land.wind.
// Trunks and stones stand in the way of a Character by themselves. Plain three.js: the same in a browser. Docs: spec/js-terrain-v1.md.
import {BufferAttribute, BufferGeometry, Color, DataTexture, DoubleSide, Group, IcosahedronGeometry, InstancedBufferAttribute, InstancedBufferGeometry, LinearFilter, LinearMipmapLinearFilter, LOD, Matrix4, Mesh, MeshDepthMaterial, MeshStandardMaterial, Object3D, Quaternion, RGBADepthPacking, RGBAFormat, Sphere, SRGBColorSpace, UnsignedByteType, Vector3, Vector4} from 'three';
import {InstancedLod} from './instances.js';
import {LYING} from './lying.js';
import {clamp, coverCode, dice, fail, HEIGHTS, hooked, known, number, ruled, RULES, rulesOf, soaked} from './outdoor.js';

const up = new Vector3(0, 1, 0), _p = new Vector3(), _n = new Vector3(), _s = new Vector3(), _q = new Quaternion(), _t = new Quaternion(), _m = new Matrix4(), _c = new Color();
/** How strongly the air pushes at a place: gusts that travel with the wind. */
const GUST = `
uniform sampler2D grains; uniform vec3 wind; uniform float landTime; // wind: direction x, z, metres a second
float gustAt(vec2 p) { vec2 q = p - wind.xy * landTime * max(1., wind.z) * .8; return (textureLod(grains, q * .011, 0.).x * .65 + textureLod(grains, q * .043, 0.).x * .35) * min(wind.z * .16, 1.4); }`;

// ---------------------------------------------------------------- grass
const GRASS = {height: .38, width: .026, density: 120, distance: 90, color: null, tip: null, dry: .25}, TILE = 6, STEPS = [[3, 1], [2, .42], [1, .16]];
export class Grass extends Object3D {
  constructor(land, index, options) {
    super(); this.type = 'Grass'; this.land = land; const o = this.settings = known(options === true ? {} : options, GRASS, `grass of layer ${index}`), layer = land.kinds[index]; for (const k of ['height', 'width', 'density', 'distance']) number(o[k], `grass: ${k}`, .001); number(o.dry, 'grass: dry', 0, 1); this.name = 'grass';
    const blades = Math.min(12000, Math.round(o.density * TILE * TILE)), full = 9, u = {...land.uniforms, fade: {value: new Vector4(full, o.distance, o.height, o.width)}, root: {value: new Color(o.color ?? layer.color)}, tip: {value: new Color(o.tip ?? o.color ?? layer.color)}, straw: {value: layer.other}, dry: {value: o.dry}}; this.uniforms = u;
    const random = dice(31 + index), at = Float32Array.from({length: blades * 4}, random), code = `${HEIGHTS}${coverCode(land.kinds).replace('uniform sampler2D grains, painted;', 'uniform sampler2D painted;')}`;
    const material = this.material = hooked(new MeshStandardMaterial({roughness: .75, metalness: 0, side: DoubleSide}), s => {
      Object.assign(s.uniforms, u); s.vertexShader = s.vertexShader.replace('#include <common>', `#include <common>
attribute vec4 blade; attribute vec4 tile; uniform vec4 fade; uniform vec3 looker, treads[8]; varying vec3 vBlade; ${GUST} ${code}${LYING}`).replace('#include <beginnormal_vertex>', `
  vec2 turn = tile.w < 1. ? vec2(1., 0.) : tile.w < 2. ? vec2(0., 1.) : tile.w < 3. ? vec2(-1., 0.) : vec2(0., -1.), c = blade.xy - .5; vec2 root = tile.xy + (vec2(c.x * turn.x - c.y * turn.y, c.x * turn.y + c.y * turn.x) + .5) * ${TILE}.;
  float ground = heightAt(root), far = distance(vec3(root.x, ground, root.y), looker), part = min(1., fade.x / far), rank = tile.z * position.z; // part: how many of the blades are left here
  vec4 lie = slopeAt(root); vec3 land3 = normalAt(lie.xy); coverAt(root, ground, land3); float lot = blade.z, much = cover[${index}], wide = textureLod(grains, root * .0043, 0.).x, clump = textureLod(grains, root * .09, 0.).x;
  float grown = smoothstep(.45, .8, much) * (1. - smoothstep(.02, .3, lie.z)) * (1. - smoothstep(part * .8, part, rank)) * (1. - smoothstep(fade.y * .75, fade.y, far)) * step(max(abs(root.x), abs(root.y)), land.x);
#ifdef ENGINE_LYING
  grown *= 1. - lyingHere(root, far).x;
#endif
  float tall = fade.z * (.55 + .6 * lot) * (.45 + 1.1 * clump) * grown, h = position.y, angle = blade.w * 6.2832;
  vec2 face = vec2(cos(angle), sin(angle)), lean = vec2(-face.y, face.x) * (.25 + .35 * lot), air = wind.xy * (gustAt(root) * 1.1 - .05) + vec2(sin(landTime * (2.4 + lot * 2.) + angle), cos(landTime * 2.1 + angle * 2.)) * .05 * min(1., wind.z * .3); float low = 1.;
  for (int i = 0; i < 8; i++) { vec2 d = root - treads[i].xy; float r = abs(treads[i].z), k = r > 0. ? 1. - smoothstep(r * .4, r, length(d)) : 0.; air += normalize(d + 1e-4) * k * 1.4; low = min(low, 1. - .55 * k); }
  vec2 bend = (lean + air) * h * h; float drop = 1. / sqrt(1. + dot(bend, bend)); float across = fade.w * min(5., pow(1. / part, .85)) * (1. - h * .85) * step(.02, grown);
  vec3 spot = vec3(root.x, ground, root.y) + vec3(bend.x, h, bend.y) * drop * tall * low + vec3(face.x, 0., face.y) * position.x * across; spot.y -= .02;
  vec3 objectNormal = normalize(land3 + vec3(bend.x, 0., bend.y) * .25 + vec3(-face.y, 0., face.x) * .18); vBlade = vec3(h, (wide + textureLod(grains, root * .037, 0.).x - 1.) * 1.3 + .4 + (lot - .5) * .5, smoothstep(.35, 1., far / fade.y));`).replace('#include <begin_vertex>', 'vec3 transformed = spot;');
      s.fragmentShader = s.fragmentShader.replace('#include <common>', '#include <common>\nuniform vec3 root, tip, straw; uniform float dry; varying vec3 vBlade;').replace('#include <map_fragment>', 'diffuseColor.rgb = mix(mix(root, tip, vBlade.x), straw, clamp(vBlade.y + dry - .25, 0., 1.)) * mix(mix(.38, 1.45, vBlade.x), 1.05, vBlade.z * .8);').replace('#include <normal_fragment_begin>', 'vec3 normal = normalize(vNormal); vec3 nonPerturbedNormal = normal;');
    soaked(s, u); }, `engine-grass-${index}-` + coverCode(land.kinds));
    // The same blades in every step, fewer of them the farther away: which ones are left is decided above, so nothing is seen of the change.
    this.steps = STEPS.map(([bends, share], k) => {
      const n = Math.max(1, Math.round(blades * share)), points = bends * 2 + 1, p = new Float32Array(n * points * 3), b = new Float32Array(n * points * 4), index3 = []; for (let i = 0; i < n; i++) { const a = i * points; for (let j = 0; j < points; j++) { const o = (a + j) * 3; p[o] = j === points - 1 ? 0 : j % 2 ? .5 : -.5; p[o + 1] = j === points - 1 ? 1 : (j >> 1) / bends; p[o + 2] = (i + .5) / blades; b.set(at.subarray(i * 4, i * 4 + 4), (a + j) * 4); } for (let j = 0; j < bends; j++) { const q = a + j * 2; index3.push(q, q + 1, q + 2); if (j < bends - 1) index3.push(q + 1, q + 3, q + 2); } }
      const g = new InstancedBufferGeometry(); g.setAttribute('position', new BufferAttribute(p, 3)); g.setAttribute('normal', new BufferAttribute(new Float32Array(p.length), 3)); g.setAttribute('blade', new BufferAttribute(b, 4)); g.setIndex(index3); g.boundingSphere = new Sphere(new Vector3(), Infinity); g.instanceCount = 0; const m = new Mesh(g, material); m.frustumCulled = false; m.receiveShadow = true; m.raycast = () => {}; m.name = 'grass'; m.userData.ownShape = true; this.add(m); this._room(m, 64); return {mesh: m, to: k < 2 ? full / STEPS[k + 1][1] : o.distance, list: []};
    }); this.userData.solid = this.userData.navigation = false;
  }
  _room(m, n) { const a = new InstancedBufferAttribute(new Float32Array(n * 4), 4); a.setUsage(35048); m.geometry.setAttribute('tile', a); m.geometry._maxInstanceCount = undefined; }
  update(camera, seconds, eye, frustum) {
    const {distance: d, height} = this.settings, l = this.land, half = l.half, f = v => Math.floor(v / TILE), box = l._box; for (const s of this.steps) s.list.length = 0;
    for (let j = f(Math.max(-half, eye.z - d)); j * TILE < Math.min(half, eye.z + d); j++) for (let i = f(Math.max(-half, eye.x - d)); i * TILE < Math.min(half, eye.x + d); i++) {
      const x = i * TILE, z = j * TILE, way = Math.hypot(Math.max(x - eye.x, eye.x - x - TILE, 0), Math.max(z - eye.z, eye.z - z - TILE, 0)); if (way > d) continue; const [low, high] = l._between(x, z, TILE), away = Math.hypot(way, Math.max(low - eye.y, eye.y - high - height, 0)); if (away > d) continue; box.min.set(x - .5, low - .1, z - .5); box.max.set(x + TILE + .5, high + height * 1.6, z + TILE + .5); if (!frustum.intersectsBox(box)) continue;
      // the step whose blades are all that is left at the nearest point of the tile
      const s = this.steps[away < this.steps[0].to ? 0 : away < this.steps[1].to ? 1 : 2]; s.list.push(x, z, 1, (Math.imul(i, 73856093) ^ Math.imul(j, 19349663)) >>> 3 & 3);
    }
    for (const s of this.steps) { const n = s.list.length / 4, g = s.mesh.geometry; if (n > g.attributes.tile.count) this._room(s.mesh, Math.ceil(n * 1.5)); g.attributes.tile.array.set(s.list); g.attributes.tile.needsUpdate = true; g.instanceCount = n; s.mesh.visible = n > 0; }
  }
  get isGrass() { return true; }
  /** Blades sent to the GPU for the last picture. */
  get blades() { return this.steps.reduce((a, s) => a + s.mesh.geometry.instanceCount * s.mesh.geometry.attributes.position.count / (2 * STEPS[this.steps.indexOf(s)][0] + 1), 0); }
  changed() {}
  dispose() { for (const s of this.steps) s.mesh.geometry.dispose(); this.material.dispose(); }
}

// ---------------------------------------------------------------- fewer triangles for a thing that is far away
/** The same thing with about `share` of its triangles. Leaves (many small separate pieces) become fewer and larger, the rest gets coarser. */
export function simpler(geometry, share) {
  const p = geometry.attributes.position, index = geometry.index, n = Math.floor((index ? index.count : p.count) / 3), get = i => index ? index.getX(i) : i, weld = new Map(), same = new Uint32Array(p.count); geometry.boundingBox ?? geometry.computeBoundingBox(); const size = geometry.boundingBox.getSize(new Vector3()), fine = Math.max(size.x, size.y, size.z, 1e-6) / 4096;
  for (let i = 0; i < p.count; i++) { const k = `${Math.round(p.getX(i) / fine)},${Math.round(p.getY(i) / fine)},${Math.round(p.getZ(i) / fine)}`; let w = weld.get(k); if (w === undefined) weld.set(k, w = i); same[i] = w; }
  const up2 = Uint32Array.from({length: p.count}, (_, i) => i), top = i => { while (up2[i] !== i) i = up2[i] = up2[up2[i]]; return i; }; for (let t = 0; t < n; t++) { const a = top(same[get(t * 3)]); for (const k of [1, 2]) up2[top(same[get(t * 3 + k)])] = a; }
  const parts = new Map(); for (let t = 0; t < n; t++) { const r = top(same[get(t * 3)]); (parts.get(r) ?? parts.set(r, []).get(r)).push(t); } const pieces = [...parts.values()], leaves = pieces.filter(q => q.length <= 12), rest = pieces.filter(q => q.length > 12).flat(), out = [], moved = new Map(); if (leaves.length < 24) { rest.push(...leaves.flat()); leaves.length = 0; }
  const random = dice(3), lots = leaves.map(q => [random(), q]).sort((a, b) => a[0] - b[0]), kept = lots.slice(0, Math.max(6, Math.round(lots.length * share))), grow = kept.length ? Math.min(2.6, Math.sqrt(lots.length / kept.length)) : 1;
  for (const [, q] of kept) { const mid = new Vector3(), all = new Set(q.flatMap(t => [0, 1, 2].map(k => get(t * 3 + k)))); for (const i of all) mid.add(_p.fromBufferAttribute(p, i)); mid.divideScalar(all.size); for (const i of all) moved.set(i, _p.fromBufferAttribute(p, i).sub(mid).multiplyScalar(grow).add(mid).toArray()); for (const t of q) out.push(get(t * 3), get(t * 3 + 1), get(t * 3 + 2)); }
  if (rest.length) {
    const want = Math.max(12, rest.length * share), box = geometry.boundingBox, tall = size.y > 2.5 * Math.max(size.x, size.z) ? 4 : 1, high = Math.max(size.x, size.y / tall, size.z); let lo = 2, hi = 64, best = null;
    while (lo <= hi) { const cells = lo + hi >> 1, cell = high / cells, first = new Map(), to = i => { const k = Math.floor((p.getX(i) - box.min.x) / cell + .5) + 256 * (Math.floor((p.getY(i) - box.min.y) / cell / tall + .5) + 256 * Math.floor((p.getZ(i) - box.min.z) / cell + .5)); let f = first.get(k); if (f === undefined) first.set(k, f = i); return f; }, list = [], seen = new Set(); for (const t of rest) { const a = to(get(t * 3)), b = to(get(t * 3 + 1)), c = to(get(t * 3 + 2)); if (a === b || b === c || a === c) continue; const k = [a, b, c].sort((x, y) => x - y).join(); if (seen.has(k)) continue; seen.add(k); list.push(a, b, c); } if (list.length / 3 <= want) { best = list; lo = cells + 1; } else { best ??= list; hi = cells - 1; } } out.push(...best);
  }
  const names = Object.keys(geometry.attributes), g = new BufferGeometry(), fresh = new Map(), order = [], list = out.map(i => { let k = fresh.get(i); if (k === undefined) { fresh.set(i, k = order.length); order.push(i); } return k; }); for (const name of names) { const a = geometry.attributes[name], data = new Float32Array(order.length * a.itemSize); order.forEach((i, k) => { for (let c = 0; c < a.itemSize; c++) data[k * a.itemSize + c] = name === 'position' && moved.has(i) ? moved.get(i)[c] : a.getComponent(i, c); }); g.setAttribute(name, new BufferAttribute(data, a.itemSize)); } g.setIndex(list); return g;
}

// ---------------------------------------------------------------- copies that stand on the land
const PLANT = {spacing: 8, ...RULES, on: null, scale: [.8, 1.25], distance: 0, pixels: null, shadow: 120, sway: null, solid: null, lean: 0, sink: 0, tint: .12, clear: 0, water: false, seed: 1, max: 60000};
/** The meshes of a thing as [geometry in its space, material]. */
function meshesOf(thing) {
  const out = []; thing.updateMatrixWorld(true); const back = thing.matrixWorld.clone().invert(); thing.traverse(o => {
    if (!o.isMesh) return; if (o.isSkinnedMesh || o.isInstancedMesh || o.isBatchedMesh) fail('PLANT_OBJECT', `'${o.name || thing.name}': plant() copies plain meshes, not a ${o.type}`); const m = _m.multiplyMatrices(back, o.matrixWorld), many = Array.isArray(o.material) ? o.material : null;
    const cut = (from, count, material) => { const g = new BufferGeometry(); for (const [k, a] of Object.entries(o.geometry.attributes)) g.setAttribute(k, a.isInterleavedBufferAttribute ? a.clone() : a.clone()); const i = o.geometry.index; if (i) g.setIndex(new BufferAttribute(i.array.slice(from, from + count), 1)); else if (from || count < o.geometry.attributes.position.count) g.setIndex(Array.from({length: count}, (_, k) => from + k)); if (!g.attributes.normal) g.computeVertexNormals(); g.applyMatrix4(m); out.push([g, material]); };
    const all = (o.geometry.index ?? o.geometry.attributes.position).count; if (many) for (const q of o.geometry.groups) cut(q.start, Math.min(q.count, all - q.start), many[q.materialIndex]); else cut(0, all, o.material);
  }); return out;
}
const swayed = (shader, uniforms, high, sway) => { Object.assign(shader.uniforms, uniforms); shader.vertexShader = shader.vertexShader.replace('#include <common>', `#include <common>\n${GUST}`).replace('#include <begin_vertex>', `#include <begin_vertex>
#ifdef USE_INSTANCING
  { vec2 at = vec2(instanceMatrix[3].x, instanceMatrix[3].z); float h = clamp(transformed.y / ${high.toFixed(3)}, 0., 1.2), size = length(instanceMatrix[0].xyz), t = landTime, push = gustAt(at) * h * h * ${(high * .09 * sway).toFixed(4)}; vec3 air = vec3(wind.x, 0., wind.y) * push; float leaf = min(1., wind.z * .2) * h * ${(.035 * sway).toFixed(4)};
    air += leaf * vec3(sin(t * 3.1 + transformed.y * 3. + at.x + transformed.x * 2.), sin(t * 3.9 + transformed.x * 4. + at.y) * .7, sin(t * 2.7 + transformed.z * 3. + at.y)); air.y -= push * push / ${high.toFixed(3)}; transformed += transpose(mat3(instanceMatrix)) * air / (size * size) * size; }
#endif`); };
/** Leaves that hide somebody (land.reveal): each tuft has its turn, by where it is on the tree, so that nothing of a pattern on the screen is seen. Only the picture: shadows stay whole. */
const revealed = (shader, uniforms) => {
  Object.assign(shader.uniforms, {shown: uniforms.shown, grains: uniforms.grains}); shader.vertexShader = shader.vertexShader.replace('#include <common>', '#include <common>\n#ifdef ENGINE_REVEAL\nvarying vec3 vTuft, vSeen;\n#endif').replace('#include <fog_vertex>', '#include <fog_vertex>\n#ifdef ENGINE_REVEAL\n  vTuft = position; vSeen = mvPosition.xyz;\n#endif');
  shader.fragmentShader = shader.fragmentShader.replace('#include <common>', '#include <common>\n#ifdef ENGINE_REVEAL\nuniform vec4 shown; uniform sampler2D grains; varying vec3 vTuft, vSeen;\n#endif').replace('#include <alphatest_fragment>', `
#ifdef ENGINE_REVEAL
  if (shown.w > 0.) {
    vec3 body = (viewMatrix * vec4(shown.xyz, 1.)).xyz; float along = dot(vSeen, body) / max(dot(body, body), .01), off = length(vSeen - body * along) / max(along, .02) / shown.w, keep = max(smoothstep(.55, 1.6, off), smoothstep(.88, 1., along)) * smoothstep(1.07, 2., length(vSeen) / shown.w);
    if (keep < 1.) { vec4 g = texture2D(grains, vec2(vTuft.x + vTuft.z * .73, vTuft.y - vTuft.z * .41) * .9); float turn = clamp((g.x - .5) * 1.5 + .5 + (g.y - .5) * .5, .04, .96); diffuseColor.a *= smoothstep(turn - .12, turn + .12, keep * 1.24 - .12); }
  }
#endif
  #include <alphatest_fragment>`);
};
const TINY = new BufferGeometry().setAttribute('position', new BufferAttribute(new Float32Array(9), 3)); for (const [k, n] of [['normal', 3], ['uv', 2], ['color', 3]]) TINY.setAttribute(k, new BufferAttribute(new Float32Array(3 * n).fill(1), n));

export class Plants extends Object3D {
  constructor(land, things, options = {}) {
    super(); this.type = 'Plants'; this.name = 'plants'; this.land = land; this.userData.solid = this.userData.navigation = false; const o = this.settings = known(options, PLANT, 'plant()'), list = (Array.isArray(things) ? things : [things]); if (!list.length || list.some(t => !t?.isObject3D)) fail('PLANT_OBJECT', 'plant(object, options): an Object3D or a list of them');
    number(o.spacing, 'spacing', .05); number(o.distance, 'distance', 0); number(o.shadow, 'shadow', 0); number(o.lean, 'lean', 0, 1); number(o.sink, 'sink'); number(o.tint, 'tint', 0, 1); number(o.clear, 'clear', 0); this.rules = rulesOf(o, 'plant()'); const scale = this.scales = Array.isArray(o.scale) ? o.scale : [o.scale, o.scale]; scale.forEach(v => number(v, 'scale', .001)); if (o.on !== null) for (const n of [o.on].flat()) if (!land.kinds.some(k => k.name === n)) fail('TERRAIN_LAYER', `plant(): on: there is no layer '${n}'. There are ${land.kinds.map(l => l.name).join(', ')}`);
    this.kinds = list.map(t => this._kind(t)); this._place(); this.kinds.forEach((k, n) => { const mine = this.copies.filter(c => c.kind === n); k.count = mine.length; mine.forEach((c, i) => { c.i = i; }); if (mine.length) this._fill(k, mine); }); this._grid = new Map(); const cell = this._cell = Math.max(2, ...this.kinds.map(k => k.solid ? k.reach * scale[1] * 2 : 0)); this.highest = -Infinity;
    for (const c of this.copies) { const k = this.kinds[c.kind]; if (!k.solid) continue; const key = `${Math.floor(c.x / cell)},${Math.floor(c.z / cell)}`; (this._grid.get(key) ?? this._grid.set(key, []).get(key)).push(c); this.highest = Math.max(this.highest, c.y + k.high * c.size); } this.solid = this.kinds.some(k => k.solid);
  }
  get isPlants() { return true; }
  /** How many stand on the land. */
  get count() { return this.copies.reduce((n, c) => n + (c.shown ? 1 : 0), 0); }
  _kind(thing) {
    const o = this.settings, forms = (thing.isLOD ? thing.levels.map(l => l.object) : [thing]).map(meshesOf); if (!forms[0].length) fail('PLANT_OBJECT', `'${thing.name}' has no mesh`); const whole = new Sphere(), low = new Vector3(Infinity, Infinity, Infinity), high = low.clone().negate(); for (const [g] of forms[0]) { g.computeBoundingBox(); low.min(g.boundingBox.min); high.max(g.boundingBox.max); } whole.center.addVectors(low, high).multiplyScalar(.5); whole.radius = high.distanceTo(low) / 2; const tall = high.y;
    // How wide it is where people walk into it, and how wide in all: a post, or its own shape.
    const hard = forms[0].filter(([, m]) => !(m.alphaTest > 0 || m.transparent || m.alphaHash)); let foot = 0, wide = 0; for (const [g] of hard) { const p = g.attributes.position; for (let i = 0; i < p.count; i++) { const r = Math.hypot(p.getX(i), p.getZ(i)); wide = Math.max(wide, r); if (p.getY(i) < Math.min(1.2, tall * .15)) foot = Math.max(foot, r); } }
    const solid = o.solid ?? thing.userData.plantDefaults?.solid ?? (tall < .5 ? false : foot > wide * .55 ? 'shape' : foot > 0 ? 'post' : false); if (![false, true, 'post', 'shape'].includes(solid) && !(typeof solid === 'number' && solid > 0)) fail('PLANT_OBJECT', "solid is false, 'post', 'shape' or the radius of a post"); const post = solid === true ? 'post' : solid, sway = o.sway ?? (post === 'shape' ? 0 : 1); number(sway, 'sway', 0, 10);
    let shape = null; if (post === 'shape') { shape = []; for (const [g] of hard) { const s = (g.index?.count ?? g.attributes.position.count) / 3 > 160 ? simpler(g, 160 / ((g.index?.count ?? g.attributes.position.count) / 3)) : g, p = s.attributes.position; for (let i = 0; i < (s.index ?? p).count; i++) { const k = s.index ? s.index.getX(i) : i; shape.push(p.getX(k), p.getY(k), p.getZ(k)); } } }
    else if (post) { const r = typeof post === 'number' ? post : Math.min(foot, wide * .5); shape = []; for (let i = 0; i < 8; i++) { const a = i * Math.PI / 4, b = a + Math.PI / 4, A = [Math.cos(a) * r, Math.sin(a) * r], B = [Math.cos(b) * r, Math.sin(b) * r], y = -.5; shape.push(A[0], y, A[1], A[0], tall, A[1], B[0], y, B[1], B[0], y, B[1], A[0], tall, A[1], B[0], tall, B[1]); shape.push(0, tall, 0, B[0], tall, B[1], A[0], tall, A[1]); } foot = r; }
    return {thing, forms, whole, tall, high: tall, sway, solid: shape, reach: post === 'shape' ? wide : foot, lods: []};
  }
  _allowed(x, z, y, slope, random) {
    const o = this.settings, l = this.land; let a = ruled(this.rules, y, slope); if (a > 0 && o.where) { const w = o.where(x, z, y, slope); if (!Number.isFinite(+w)) fail('TERRAIN_NUMBER', `plant(): where gave ${w}`); a *= clamp(+w, 0, 1); } if (!(a > random)) return false; const e = l.matrixWorld.elements, X = x + e[12], Z = z + e[14]; if (!o.water) for (const r of l._rivers) if (r.heightAt(X, Z) > -Infinity) return false;
    if (o.on !== null) { let most = 0; for (const n of [o.on].flat()) most = Math.max(most, l.layerAt(n, X, Z)); return most > .5; } for (let i = 1; i < l.kinds.length; i++) if (l.kinds[i].painted) { const r = o.clear; for (const [dx, dz] of r ? [[0, 0], [r, 0], [-r, 0], [0, r], [0, -r]] : [[0, 0]]) if (l.layerAt(i, X + dx, Z + dz) > .3) return false; } return true; // not on a painted road
  }
  _place() {
    const {land: l, settings: o, scales} = this, n = Math.ceil(l.size / o.spacing), d = l.size / n, random = dice(o.seed * 7919 + 13); this.copies = []; if (n * n > 4e6) fail('PLANT_COUNT', `spacing ${o.spacing} on ${l.size} m asks at ${n * n} places; at most 4 million: use the grass of a layer for what is that small`); l.updateWorldMatrix(true, false);
    for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) { const a = random(), b = random(), lot = random(), turn = random(), size = random(), kind = random(), tint = random(), x = (i + .1 + .8 * a) * d - l.half, z = (j + .1 + .8 * b) * d - l.half, y = l._height(x, z), slope = l._slope(x, z); if (!this._allowed(x, z, y, slope, lot)) continue; this.copies.push({x, y, z, turn: turn * 2 * Math.PI, size: scales[0] + (scales[1] - scales[0]) * size, kind: Math.min(this.kinds.length - 1, Math.floor(kind * this.kinds.length)), tint, lot, shown: true, i: 0}); if (this.copies.length > o.max) fail('PLANT_COUNT', `more than ${o.max} copies; make spacing larger, the rules narrower, or max higher`); }
  }
  _matrix(c) { const l = this.land, e = l.matrixWorld.elements; _q.setFromAxisAngle(up, c.turn); if (this.settings.lean) { l.normalAt(c.x + e[12], c.z + e[14], _n); _q.premultiply(_t.identity().slerp(new Quaternion().setFromUnitVectors(up, _n), this.settings.lean)); } return _m.compose(_p.set(c.x, c.y - this.settings.sink * c.size, c.z), _q, _s.setScalar(c.size)); }
  _fill(kind, mine) {
    const o = this.settings, u = this.land.uniforms, own = kind.forms, count = Math.max(...own.map(f => f.length)), needed = o.pixels ?? kind.thing.userData.plantDefaults?.pixels ?? (own.length > 1 ? null : [70, 24, 1.5]), forms = own.length > 1 ? own : [own[0], own[0].map(([g, m]) => [simpler(g, .25), m]), own[0].map(([g, m]) => [simpler(g, .05), m])], pixels = needed ?? forms.map((_, i) => i === forms.length - 1 ? 1.5 : 90 * .36 ** i); if (!Array.isArray(pixels) || pixels.length !== forms.length) fail('PLANT_OBJECT', `pixels has one number for each of the ${forms.length} forms`);
    for (let k = 0; k < count; k++) {
      const material = own.find(f => f[k])[k][1], key = `engine-sway-${kind.tall.toFixed(3)}-${kind.sway}-`, windy = kind.sway > 0 && !material.isShaderMaterial, weather = material.isMeshStandardMaterial, leaves = material.alphaTest > 0 && !material.isShaderMaterial, look = windy || weather || leaves ? hooked(material.clone(), s => { if (windy) swayed(s, u, kind.tall, kind.sway); if (weather) soaked(s, u, material.alphaTest > 0); if (leaves) revealed(s, u); }, key + material.customProgramCacheKey(), material.onBeforeCompile) : material;
      const cut = material.alphaTest > 0 ? {alphaTest: material.alphaTest, map: material.map, alphaMap: material.alphaMap} : {}, depth = () => { const d = new MeshDepthMaterial({depthPacking: RGBADepthPacking, side: material.side, ...cut}); return windy ? hooked(d, s => swayed(s, u, kind.tall, kind.sway), key) : d; };
      const levels = forms.map((f, i) => { const g = f[k]?.[0] ?? TINY.clone(); g.boundingSphere = kind.whole.clone(); return {geometry: g, material: look, pixels: pixels[i]}; }), cast = o.shadow > 0;
      const lod = new InstancedLod(mine.length, levels, {maxDistance: o.distance || Infinity, colors: o.tint > 0, margin: kind.tall * .1 * kind.sway, shadow: cast ? {level: kind.thing.userData.plantDefaults?.shadowLevel ?? Math.min(1, levels.length - 1), distance: o.shadow, depthMaterial: depth()} : false}); for (const m of lod.meshes) m.receiveShadow = true; lod.name = kind.thing.name || 'plant'; this.add(lod); kind.lods.push(lod); if (look !== material) (this._own ??= []).push(look); if (leaves) (this._leaves ??= []).push(look); if (cast) (this._own ??= []).push(lod.shadowMesh.customDepthMaterial); (this._shapes ??= []).push(...levels.map(l => l.geometry));
      for (const c of mine) { lod.setMatrixAt(c.i, this._matrix(c)); if (o.tint) { const t = 1 + (c.tint - .5) * 2 * o.tint; lod.setColorAt(c.i, _c.setRGB(t * (1 + (c.lot - .5) * o.tint * .5), t, t * (1 - o.tint * .3))); } }
    }
  }
  /** From now on its leaves look at land.uniforms.shown. */
  revealed() { for (const m of this._leaves ?? []) if (!m.defines?.ENGINE_REVEAL) { m.defines = {...m.defines, ENGINE_REVEAL: 1}; m.needsUpdate = true; } }
  /** The ground has changed near (x, z) of the world: what stands there follows it, or goes. */
  changed(x, z, radius) {
    const l = this.land, e = l.matrixWorld.elements; for (const c of this.copies) { if (Math.hypot(c.x + e[12] - x, c.z + e[14] - z) > radius + 1) continue; const y = l._height(c.x, c.z), shown = !c.gone && this._allowed(c.x, c.z, y, l._slope(c.x, c.z), c.lot); if (y !== c.y) { c.y = y; const m = this._matrix(c); for (const lod of this.kinds[c.kind].lods) lod.setMatrixAt(c.i, m); this.highest = Math.max(this.highest, y + this.kinds[c.kind].high * c.size); } if (shown !== c.shown) { c.shown = shown; for (const lod of this.kinds[c.kind].lods) lod.setVisibleAt(c.i, shown); } }
  }
  /** The copies within `radius` of (x, z) of the world: [{x, y, z, size, turn, thing}]. remove(copy) takes one away: a felled tree. */
  near(x, z, radius) { const e = this.land.matrixWorld.elements; return this.copies.filter(c => c.shown && Math.hypot(c.x + e[12] - x, c.z + e[14] - z) <= radius).map(c => ({x: c.x + e[12], y: c.y + e[13], z: c.z + e[14], size: c.size, turn: c.turn, thing: this.kinds[c.kind].thing, copy: c})); }
  remove(found) { const c = found?.copy; if (!this.copies.includes(c)) fail('PLANT_OBJECT', 'remove(): give one that near() gave'); c.gone = true; c.shown = false; for (const lod of this.kinds[c.kind].lods) lod.setVisibleAt(c.i, false); this.land._shape = null; return this; }
  update(camera) { const height = this.land._renderer ?? globalThis.innerHeight ?? 720; for (const k of this.kinds) for (const l of k.lods) l.update(camera, height); }
  /** Metres along a ray of the land's space, at most `far`, to the first trunk or stone (as an upright post). */
  cut(ox, oy, oz, d, far) {
    const g = this._cell, flat = Math.hypot(d.x, d.z), seen = new Set(); if (flat < 1e-6) return far; const n = Math.ceil(far * flat / g); for (let k = 0; k <= n; k++) { const t = Math.min(far, k * g / flat), i = Math.floor((ox + d.x * t) / g), j = Math.floor((oz + d.z * t) / g); if (t > far) break; for (let q = -1; q <= 1; q++) for (let p = -1; p <= 1; p++) { const key = `${i + p},${j + q}`; if (seen.has(key)) continue; seen.add(key); for (const c of this._grid.get(key) ?? none) { if (!c.shown) continue; const kind = this.kinds[c.kind], r = kind.reach * c.size * .9, x = ox - c.x, z = oz - c.z, b = (x * d.x + z * d.z) / flat, e = x * x + z * z - r * r, w = b * b - e; if (w < 0 || e < 0) continue; const s = (-b - Math.sqrt(w)) / flat; if (s < 0 || s >= far) continue; const y = oy + d.y * s - c.y; if (y > -1 && y < kind.high * c.size) far = s; } } } return far;
  }
  /** Triangles of the trunks and stones that touch a box of the land's space. */
  solidsIn(box, call) {
    const d = this._cell, r = d / 2; for (let j = Math.floor((box.min.z - r) / d); j <= Math.floor((box.max.z + r) / d); j++) for (let i = Math.floor((box.min.x - r) / d); i <= Math.floor((box.max.x + r) / d); i++) for (const c of this._grid.get(`${i},${j}`) ?? none) {
      const k = this.kinds[c.kind], w = k.reach * c.size; if (!c.shown || c.x - w > box.max.x || c.x + w < box.min.x || c.z - w > box.max.z || c.z + w < box.min.z || c.y > box.max.y + 1 || c.y + k.high * c.size < box.min.y) continue; const m = this._matrix(c).elements, s = k.solid; for (let t = 0; t < s.length; t += 9) { const v = []; for (let q = t; q < t + 9; q += 3) v.push(m[0] * s[q] + m[4] * s[q + 1] + m[8] * s[q + 2] + m[12], m[1] * s[q] + m[5] * s[q + 1] + m[9] * s[q + 2] + m[13], m[2] * s[q] + m[6] * s[q + 1] + m[10] * s[q + 2] + m[14]); call(...v); }
    }
  }
  dispose() { for (const k of this.kinds) for (const l of k.lods) l.dispose(); for (const m of this._own ?? []) m.dispose(); for (const g of this._shapes ?? []) g.dispose(); }
}
const none = [];

// ---------------------------------------------------------------- trees, bushes and stones made of numbers
const pictures = {};
/** A twig with leaves, or a spray of needles: colour and alpha. */
function twig(kind) {
  if (pictures[kind]) return pictures[kind]; const n = 256, data = new Uint8Array(n * n * 4), random = dice(kind === 'pine' ? 5 : 9), put = (x, y, r, g, b) => { x = Math.round(x); y = Math.round(y); if (x < 0 || y < 0 || x >= n || y >= n) return; const o = (y * n + x) * 4; data[o] = r; data[o + 1] = g; data[o + 2] = b; data[o + 3] = 255; };
  const line = (x, y, a, l, w, c) => { for (let t = 0; t <= l; t += .4) for (let s = -w * (1 - t / l * .7); s <= w * (1 - t / l * .7); s += .5) put(x + Math.cos(a) * t - Math.sin(a) * s, y + Math.sin(a) * t + Math.cos(a) * s, ...c); };
  const leaf = (x, y, a, l, w) => { const v = .75 + .4 * random(), warm = random() * 14; for (let t = 0; t <= l; t += .45) { const h = w * Math.sin(Math.PI * Math.min(1, t / l) ** .8); for (let s = -h; s <= h; s += .45) { const vein = Math.abs(s) < .8 ? 1.12 : 1 - .12 * (s > 0 ? 1 : 0); put(x + Math.cos(a) * t - Math.sin(a) * s, y + Math.sin(a) * t + Math.cos(a) * s, (100 + warm) * v * vein, 128 * v * vein, 58 * v * vein); } } };
  if (kind === 'pine') { const spray = (x, y, a, l, d) => { line(x, y, a, l, 1.6, [84, 66, 46]); for (let t = 3; t < l; t += 2.6) for (const s of [-1, 1]) { const v = .75 + .55 * random(), q = a + s * (.6 + .35 * random()), g = (12 + 6 * random()) * (1 - .4 * t / l); line(x + Math.cos(a) * t, y + Math.sin(a) * t, q, g, .8, [88 * v, 118 * v, 70 * v]); } if (d) for (let t = l * .1; t < l * .92; t += l * .125) for (const s of [-1, 1]) spray(x + Math.cos(a) * t, y + Math.sin(a) * t, a + s * (.8 + .15 * random()), (l - t) * .5 + 14, 0); }; spray(128, 6, Math.PI / 2, 238, 1); }
  else { const grow = (x, y, a, l, d) => { line(x, y, a, l, d + .6, [92, 74, 52]); for (let t = l * .2; t <= l; t += l / 7) for (const s of [-1, 1]) leaf(x + Math.cos(a) * t, y + Math.sin(a) * t, a + s * (.5 + random() * .7), 30 + 14 * random(), 8 + 3 * random()); leaf(x + Math.cos(a) * l, y + Math.sin(a) * l, a, 34, 10); if (d) for (const s of [-1, 1, -.5, .5]) grow(x + Math.cos(a) * l * .35, y + Math.sin(a) * l * .35, a + s * (.75 + .2 * random()), l * .62, d - 1); }; grow(128, 14, Math.PI / 2, 150, 1); }
  // the colour of the leaves also where nothing is: else their edges would become dark far away
  const mean = [0, 0, 0, 0]; for (let i = 0; i < data.length; i += 4) if (data[i + 3]) { for (let c = 0; c < 3; c++) mean[c] += data[i + c]; mean[3]++; } for (let i = 0; i < data.length; i += 4) if (!data[i + 3]) for (let c = 0; c < 3; c++) data[i + c] = mean[c] / mean[3];
  // smaller pictures keep as much leaf as the large one, so that far trees do not become thin
  const mips = [{data, width: n, height: n}], full = mean[3] / n / n; for (let w = n / 2; w >= 1; w /= 2) { const p = mips.at(-1), d = new Uint8Array(w * w * 4); for (let j = 0; j < w; j++) for (let i = 0; i < w; i++) for (let c = 0; c < 4; c++) { const a = (2 * j * p.width + 2 * i) * 4 + c; d[(j * w + i) * 4 + c] = (p.raw ?? p.data)[a] / 4 + (p.raw ?? p.data)[a + 4] / 4 + (p.raw ?? p.data)[a + p.width * 4] / 4 + (p.raw ?? p.data)[a + p.width * 4 + 4] / 4; } const alpha = Array.from({length: w * w}, (_, i) => d[i * 4 + 3]).sort((a, b) => b - a), edge = Math.max(4, alpha[Math.min(w * w - 1, Math.floor(full * w * w))]), out = d.slice(); for (let i = 3; i < out.length; i += 4) out[i] = Math.min(255, d[i] * 115 / edge); mips.push({data: out, raw: d, width: w, height: w}); }
  const t = new DataTexture(data, n, n, RGBAFormat, UnsignedByteType); t.colorSpace = SRGBColorSpace; t.mipmaps = mips.map(({data, width, height}) => ({data, width, height})); t.generateMipmaps = false; t.magFilter = LinearFilter; t.minFilter = LinearMipmapLinearFilter; t.anisotropy = 4; t.needsUpdate = true; return pictures[kind] = t;
}
class Shape { // triangles as they are added
  constructor() { this.p = []; this.n = []; this.u = []; this.c = []; this.i = []; }
  get next() { return this.p.length / 3; }
  add(p, n, u, v, c = [1, 1, 1]) { this.p.push(p.x, p.y, p.z); this.n.push(n.x, n.y, n.z); this.u.push(u, v); this.c.push(...c); }
  tube(points, radii, sides) { let from = this.next; const x = new Vector3(), z = new Vector3(), d = new Vector3(), v = new Vector3(), n = new Vector3(); points.forEach((p, k) => { d.subVectors(points[Math.min(points.length - 1, k + 1)], points[Math.max(0, k - 1)]).normalize(); if (!k) x.set(1, 0, 0).addScaledVector(d, -d.x).normalize(); else x.addScaledVector(d, -x.dot(d)).normalize(); z.crossVectors(x, d); for (let s = 0; s <= sides; s++) { const a = s / sides * 2 * Math.PI, shade = .8 + .25 * Math.sin(a * 5 + k * 1.7) * Math.sin(k * 2.3 + a); n.copy(x).multiplyScalar(Math.cos(a)).addScaledVector(z, Math.sin(a)); this.add(v.copy(p).addScaledVector(n, radii[k]), n, s / sides, k, [shade, shade, shade]); } }); for (let k = 0; k + 1 < points.length; k++) for (let s = 0; s < sides; s++) { const a = from + k * (sides + 1) + s, b = a + sides + 1; this.i.push(a, a + 1, b, a + 1, b + 1, b); } }
  card(at, along, across, l, w, middle, shade, fold = 0) { const from = this.next, v = new Vector3(), n = new Vector3(); for (const [s, t] of [[-1, 0], [1, 0], [-1, 1], [1, 1]]) { v.copy(at).addScaledVector(along, l * t).addScaledVector(across, w / 2 * s); v.y -= fold * t * t * l; n.subVectors(v, middle).normalize(); this.add(v, n, (s + 1) / 2, t, [shade, shade, shade]); } this.i.push(from, from + 1, from + 2, from + 1, from + 3, from + 2); }
  geometry() { const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array(this.p), 3)); g.setAttribute('normal', new BufferAttribute(new Float32Array(this.n), 3)); g.setAttribute('uv', new BufferAttribute(new Float32Array(this.u), 2)); g.setAttribute('color', new BufferAttribute(new Float32Array(this.c), 3)); g.setIndex(this.i); return g; }
}
/** Leaves take their light from the shape of the crown, on both sides alike, and let some through. */
const leafy = (map, color) => hooked(new MeshStandardMaterial({map, color, vertexColors: true, alphaTest: .45, side: DoubleSide, roughness: .8, metalness: 0}), s => { s.fragmentShader = s.fragmentShader.replace('#include <normal_fragment_begin>', 'vec3 normal = normalize(normalize(vNormal) + viewMatrix[1].xyz * .35); vec3 nonPerturbedNormal = normal;').replace('#include <lights_fragment_end>', '#include <lights_fragment_end>\n  reflectedLight.indirectDiffuse += diffuseColor.rgb * vec3(.05, .06, .02) * dot(reflectedLight.directDiffuse + reflectedLight.indirectDiffuse, vec3(1.));'); }, 'engine-leaves');
const bark = color => new MeshStandardMaterial({color, vertexColors: true, roughness: .95, metalness: 0});
const TREES = {pine: {height: 13, bark: '#6a5240', leaves: '#c4d2b4'}, oak: {height: 9, bark: '#6b5c4b', leaves: '#dfe6c8'}, birch: {height: 10, bark: '#d8d2c6', leaves: '#e6e8b4'}}, TREE = {kind: 'oak', height: null, seed: 1, color: null, full: 1};
/** A tree as a THREE.LOD with three forms: kind pine, oak or birch; height in metres; color of the leaves; full: how thick the crown is. */
export function tree(options = {}) {
  const o = known(options, TREE, 'tree()'), k = TREES[o.kind] ?? fail('PLANT_KIND', `tree(): kind is one of ${Object.keys(TREES).join(', ')}`), high = number(o.height ?? k.height, 'height', .1), leaves = leafy(twig(o.kind === 'pine' ? 'pine' : 'leaf'), o.color ?? k.leaves), wood = bark(k.bark), lod = new LOD(); number(o.full, 'full', .1, 4); lod.name = o.kind;
  [[1, 7, 1], [.46, 5, 1.35], [.18, 3, 1.9]].forEach(([share, sides, grow], form) => {
    const random = dice(o.seed * 131 + 7), W = new Shape(), L = new Shape(), V = (x, y, z) => new Vector3(x, y, z), middle = V(0, 0, 0), d = V(0, 0, 0), a3 = V(0, 0, 0); let lot = 0; const keep = () => { lot += share; if (lot >= 1) { lot -= 1; return true; } return false; };
    if (o.kind === 'pine') {
      const bend = random() * 6, trunk = Array.from({length: 7}, (_, i) => V(Math.cos(bend) * .012 * high * Math.sin(i), high * i / 6, Math.sin(bend) * .012 * high * Math.sin(i * 1.3))), r = high * .016; W.tube(trunk, trunk.map((_, i) => r * (1.25 - i / 6 * 1.15) * (i ? 1 : 1.3)), sides);
      const rings = Math.round(24 * o.full ** .5); for (let i = 0; i < rings; i++) { const t = i / (rings - 1), y = high * (.1 + .86 * t), l = high * .23 * (1 - t) ** .75 * (.8 + .35 * random()) + high * .045, n = Math.round((9 - 4 * t) * o.full ** .5), turn = random() * 6; for (let j = 0; j < n; j++) { const a = turn + j / n * 2 * Math.PI + random() * .4, tilt = 1.1 * t ** 3 + .12 - .3 * (1 - t) + random() * .15, s = .8 + .35 * random(); if (!keep()) continue; d.set(Math.cos(a), tilt, Math.sin(a)).normalize(); a3.set(-Math.sin(a), 0, Math.cos(a)).applyAxisAngle(d, (j % 2 ? 1 : -1) * (.35 + .5 * random())); middle.set(0, y - l * .7, 0); L.card(V(0, y, 0), d, a3, l * s, l * s * .8 * grow, middle, .62 + .3 * t + .2 * random(), .2); } }
    } else {
      const slim = o.kind === 'birch', tips = [], branch = (from, dir, l, r, depth) => { const p = [from.clone()], q = [r], e = dir.clone(), at = from.clone(); const n = depth ? 3 : 5; for (let i = 1; i <= n; i++) { e.x += (random() - .5) * .3; e.z += (random() - .5) * .3; e.y += depth ? .08 : .12; e.normalize(); at.addScaledVector(e, l / n); p.push(at.clone()); q.push(r * (1 - .62 * i / n)); } if (depth < (form === 2 ? 1 : form ? 2 : 3)) W.tube(p, q, Math.max(3, sides - depth * 2)); if (depth >= 1) for (let i = depth === 1 ? 2 : 1; i <= n; i++) tips.push([p[i], e.clone()]); if (depth >= 2) return; const m = depth ? 3 : slim ? 8 : 7, turn = random() * 6; for (let i = 0; i < m; i++) { const t = depth ? .4 + .6 * i / m : (slim ? .3 : .38) + .62 * (i / m), k2 = Math.min(n - 1, Math.floor(t * n)), s = p[k2].clone().lerp(p[k2 + 1], t * n - k2), a = turn + i * 2.4, out = slim ? .75 : 1.05; branch(s, V(Math.cos(a) * out, .5 + .5 * t, Math.sin(a) * out).normalize(), l * (depth ? .55 : (slim ? .3 : .42) * (1.15 - .5 * t)), r * (depth ? .5 : .42), depth + 1); } };
      branch(V(0, -.05 * high, 0), V(0, 1, 0), high * .74, high * (slim ? .014 : .026), 0); middle.set(0, high * .5, 0); const box = tips.reduce((m, [p]) => Math.max(m, Math.hypot(p.x, p.z)), .1);
      for (const [p, e] of tips) for (let j = 0; j < Math.round(7 * o.full); j++) { const a = random() * 6.283, b = random() * 1.8 - .7, s = high * (slim ? .12 : .16) * (.75 + .5 * random()), r = random(), q = random() * 3.14, x = random() - .5, y = random() - .5, z = random() - .5; if (!keep()) continue; d.set(Math.cos(a), b, Math.sin(a)).addScaledVector(e, .4).normalize(); a3.set(-Math.sin(a), 0, Math.cos(a)).applyAxisAngle(d, q); const at = p.clone().add(V(x, y, z).multiplyScalar(s * .9)); at.sub(middle).multiplyScalar(1 - (grow - 1) * .22).add(middle); const deep = clamp(.66 + .36 * Math.hypot(at.x, (at.y - middle.y) * .8, at.z) / box, .5, 1.05); L.card(at, d, a3, s * grow, s * grow, middle, deep * (.88 + .2 * r), slim ? .35 : .08); }
    }
    const g = new Group(); for (const [s, m] of [[W, wood], [L, leaves]]) { const mesh = new Mesh(s.geometry(), m); mesh.castShadow = mesh.receiveShadow = true; g.add(mesh); } lod.addLevel(g, form ? high * (form === 1 ? 5 : 16) : 0);
  }); return lod;
}
const BUSH = {height: 1.2, seed: 1, color: '#d3dcb6', full: 1};
/** A bush, `height` metres high. */
export function bush(options = {}) {
  const o = known(options, BUSH, 'bush()'), h = number(o.height, 'height', .05), m = leafy(twig('leaf'), o.color), lod = new LOD(); lod.name = 'bush'; number(o.full, 'full', .1, 4);
  [[1, 1], [.45, 1.35], [.2, 1.8]].forEach(([share, grow], form) => { const random = dice(o.seed * 57 + 3), L = new Shape(), middle = new Vector3(0, h * .1, 0), n = Math.round(70 * o.full); let lot = 0; for (let i = 0; i < n; i++) { const a = random() * 6.283, e = Math.acos(random()), r = h * .55 * random() ** .4, q = random() * 3.14, s = h * .5 * (.7 + .5 * random()), v = random(); lot += share; if (lot < 1) continue; lot -= 1; const d = new Vector3(Math.sin(e) * Math.cos(a), Math.cos(e) * .9 + .15, Math.sin(e) * Math.sin(a)).normalize(), x = new Vector3(-Math.sin(a), 0, Math.cos(a)).applyAxisAngle(d, q); L.card(d.clone().multiplyScalar(r * (1 - (grow - 1) * .4)).setY(d.y * r * .9 * (1 - (grow - 1) * .4)), d, x, s * grow, s * grow, middle, .55 + .4 * r / h + .15 * v, .1); } const mesh = new Mesh(L.geometry(), m); mesh.castShadow = mesh.receiveShadow = true; const g = new Group(); g.add(mesh); lod.addLevel(g, form ? h * (form === 1 ? 10 : 30) : 0); }); return lod;
}
const STONE = {size: 1, seed: 1, color: '#7d7871', flat: .65};
/** A stone about `size` metres wide. */
export function stone(options = {}) {
  const o = known(options, STONE, 'stone()'), s = number(o.size, 'size', .01), random = dice(o.seed * 91 + 5), cuts = Array.from({length: 11}, () => [new Vector3(random() - .5, (random() - .4) * .9, random() - .5).normalize(), .62 + .3 * random()]), waves = Array.from({length: 9}, (_, i) => [new Vector3(random() - .5, random() - .5, random() - .5).normalize().multiplyScalar(3 + i * 2.6), random() * 6, .05 / (1 + i * .55)]), material = new MeshStandardMaterial({color: o.color, vertexColors: true, roughness: .92, metalness: 0}), lod = new LOD(), c = new Color(), v = new Vector3(), stretch = new Vector3(1, number(o.flat, 'flat', .1, 2), .75 + .35 * random()); lod.name = 'stone';
  [9, 3, 1].forEach((detail, form) => { const g = new IcosahedronGeometry(1, detail), p = g.attributes.position, shade = new Float32Array(p.count * 3); for (let i = 0; i < p.count; i++) { v.fromBufferAttribute(p, i).normalize(); let r = 1; for (const [n, d] of cuts) { const k = v.dot(n); if (k > .05) r = Math.min(r, d / k); } let w = 0; for (const [k, a, b] of waves) w += Math.sin(k.dot(v) + a) * b; r *= 1 + w * .8; const a = clamp(.82 + w * 2.4 + .14 * v.y, .5, 1.15); c.setRGB(a, a * (1 + .03 * v.y), a * .97); c.toArray(shade, i * 3); v.multiplyScalar(r * s / 2 * 1.15).multiply(stretch); p.setXYZ(i, v.x, v.y + s * .18 * stretch.y, v.z); } g.setAttribute('color', new BufferAttribute(shade, 3)); smoothed(g); const m = new Mesh(g, material); m.castShadow = m.receiveShadow = true; const q = new Group(); q.add(m); lod.addLevel(q, form ? s * (form === 1 ? 12 : 40) : 0); }); return lod;
}
/** Normals over the seams of a geometry without an index, kept hard where faces turn more than about 40 degrees. */
function smoothed(g) { const p = g.attributes.position, n = new Float32Array(p.count * 3), at = new Map(), a = new Vector3(), b = new Vector3(), c = new Vector3(), faces = []; for (let i = 0; i < p.count; i += 3) { a.fromBufferAttribute(p, i); b.fromBufferAttribute(p, i + 1).sub(a); c.fromBufferAttribute(p, i + 2).sub(a); faces.push(b.clone().cross(c)); } const key = i => `${p.getX(i).toFixed(4)},${p.getY(i).toFixed(4)},${p.getZ(i).toFixed(4)}`; for (let i = 0; i < p.count; i++) { const k = key(i); (at.get(k) ?? at.set(k, []).get(k)).push(Math.floor(i / 3)); } for (let i = 0; i < p.count; i++) { const f = faces[Math.floor(i / 3)], u = f.clone().normalize(); a.set(0, 0, 0); for (const j of at.get(key(i))) if (_n.copy(faces[j]).normalize().dot(u) > .76) a.add(faces[j]); a.normalize().toArray(n, i * 3); } g.setAttribute('normal', new BufferAttribute(n, 3)); }
for (const c of [Plants, Grass]) c.prototype[Symbol.for('engine.part')] = true;
