// A world larger than the memory: only the squares around the camera exist.
//
//   import {World} from '../js/engine/world.js';
//   const world = new World(scene, {size: 64, distance: 200});
//   world.build = async (x, z, saved) => group;    // square (x, z), made with plain three.js, its middle at (0, 0, 0)
//   await world.load(camera.position);             // before the game starts
// or, of one large file cut by `engine split town.glb src/town`: await world.open('./town/', new GLTFLoader());
//   each frame: world.update(camera);
//
// A new square is sent to the GPU in parts of a few ms and seen when all of it is there; one that is left gives its memory back.
// The same steps run in a browser. Docs: spec/js-world-v1.md.
import * as THREE from 'three';

const fail = (code, text) => { throw Error(`${code}: ${text}`); }, keyOf = (x, z) => x + ',' + z;
export const defaults = {
  size: 64, distance: 200,  // m: of a square; squares nearer than this exist
  farDistance: 0,           // m: up to here world.far(x, z) is seen instead
  budget: 3,                // ms of each update for new and old squares
  builds: 2,                // squares made at the same time
  nav: null, occlusion: null, // NavMesh (navigation.js), Occlusion (occlusion.js): squares are added and taken out
  renderer: null,           // found by itself at the first picture; given: also load() sends everything to the GPU
};
const TRIES = 3, eye = new THREE.Vector3(), way = new THREE.Vector3();

// Everything of an object that holds memory of the GPU.
function resourcesOf(root) {
  const found = new Set(), texture = v => { if (v?.isTexture && !v.isRenderTargetTexture) found.add(v); };
  root.traverse(o => {
    if (o.geometry) found.add(o.geometry); if (o.isInstancedMesh || o.isBatchedMesh || o.isInstancedLod) found.add(o); if (o.isInstancedLod) for (const l of o.levels) found.add(l.geometry); if (o.skeleton) found.add(o.skeleton); if (o.isLight && o.shadow) found.add(o);
    for (const m of [o.material, o.customDepthMaterial, o.customDistanceMaterial].flat()) if (m) { found.add(m); for (const k in m) texture(m[k]); for (const k in m.uniforms ?? {}) [m.uniforms[k]?.value].flat().forEach(texture); }
  });
  return found;
}

// Squares of one file name their materials, pictures and shapes: a loader makes each once, for as long as a square uses it.
const sharing = new WeakSet();
function share(loader) {
  if (sharing.has(loader)) return; sharing.add(loader); const cache = new Map();
  loader.register(parser => {
    const names = parser.json.asset?.extras?.engineWorld, base = parser.options.path; if (!names) return {name: 'ENGINE_world'};
    const once = (kind, index, make, parts) => { const name = names[kind][index]; if (!name) return null; const key = base + '|' + name; let p = cache.get(key); if (!p) { cache.set(key, p = make()); const drop = () => { if (cache.get(key) === p) cache.delete(key); }; p.then(made => { if (!made) return drop(); for (const r of parts(made)) r.addEventListener('dispose', drop); }, drop); } return p; };
    const self = {
      name: 'ENGINE_world',
      loadTexture: i => once('textures', i, () => { for (const p of Object.values(parser.plugins)) { const r = p !== self && p.loadTexture?.(i); if (r) return r; } return parser.loadTexture(i); }, t => [t]),
      loadMaterial: i => once('materials', i, () => parser.loadMaterial(i), m => [m, ...Object.values(m).filter(v => v?.isTexture)]),
      loadMesh: i => { if (parser.json.meshes[i].isSkinnedMesh) return null; const p = once('meshes', i, () => parser.loadMesh(i), m => { const r = new Set(); m.traverse(o => { if (o.geometry) r.add(o.geometry); }); return r; }); return p && p.then(m => m.clone()); },
    };
    return self;
  });
  loader.pluginCallbacks.unshift(loader.pluginCallbacks.pop()); // before the loaders of KTX2 and WebP pictures
}

export class World {
  constructor(scene, settings = {}) {
    if (!scene?.isObject3D) fail('JS_WORLD_SCENE', 'needs the scene (or a Group in it)');
    for (const k in settings) if (!(k in defaults)) fail('JS_WORLD_SETTING', `there is no '${k}'; there are ${Object.keys(defaults).join(', ')}`);
    Object.assign(this, defaults, settings); this.scene = scene;
    if (!(this.size > 0 && this.distance > 0)) fail('JS_WORLD_SETTING', 'size and distance must be over 0'); if (Math.max(this.distance, this.farDistance) / this.size > 64) fail('JS_WORLD_SETTING', 'more than 64 squares to one side; use a larger size');
    /** (x, z, saved) => Object3D or null, or a promise of it. */
    this.build = null;
    /** (x, z) => Object3D or null: a cheap stand-in for a square far away. */
    this.far = null;
    /** (group, x, z) => something for JSON: called when a square goes; its build gets it as `saved` the next time. */
    this.save = null;
    /** (group, x, z): a square is there, with its floor to walk on; it goes away. */
    this.entered = null; this.left = null;
    this.squares = new Map(); this.saved = new Map(); this.uses = new Map(); this.sent = new WeakMap(); this.jobs = []; this.trash = []; this.building = 0; this.ended = false; this.lods = new Map(); this.slow = false;
    this.stats = {near: 0, far: 0, waiting: 0, failed: 0, ms: 0, worst: 0};
    if (!this.renderer) this._find();
  }
  // The renderer is told to every mesh that is drawn.
  _find() { const m = this.probe = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial()); m.name = 'engine-world'; m.frustumCulled = false; m.userData.navigation = false; m.onBeforeRender = renderer => { this.renderer ??= renderer; m.visible = false; }; this.scene.add(m); }

  /** Each frame, before the picture. */
  update(camera) {
    if (this.ended) return;
    camera.updateWorldMatrix(true, false); eye.setFromMatrixPosition(camera.matrixWorld); way.set(0, 0, -1).transformDirection(camera.matrixWorld); this.camera = camera;
    if (this.probe && this.renderer) { this.probe.removeFromParent(); this.probe.geometry.dispose(); this.probe.material.dispose(); this.probe = null; }
    this._step(eye, way, this.budget, 1); for (const [l, group] of this.lods) if (group.visible) l.update(camera, this.renderer ?? globalThis.innerHeight ?? 720);
  }
  /** Makes everything around a place at once; for a loading screen, or before a jump there. progress: (done, all) => {}. */
  async load(place, progress = null) {
    const at = new THREE.Vector3().copy(place.isObject3D ? place.getWorldPosition(new THREE.Vector3()) : place);
    for (;;) { if (this.ended) return this; this._step(at, null, 25, 16); let all = 0, done = 0; for (const s of this.squares.values()) for (const p of [s.near, s.far]) if (p && p.wanted) { all++; if (p.state === 'there' || p.state === 'failed') done++; } progress?.(done, all); if (done === all && !this.nav?.pending.size) return this; await new Promise(r => setTimeout(r, 0)); }
  }
  /** Geometries, materials, textures or objects that squares share and that are never given back. */
  keep(...things) { for (const t of things) for (const r of t.isObject3D ? resourcesOf(t) : [t]) this.uses.set(r, (this.uses.get(r) ?? 0) + 1); return this; }
  /** A folder that `engine split <file.glb> <folder>` made of one large file: sets size, build and far. loader: a GLTFLoader (with its DRACOLoader or KTX2Loader when the file needs them). */
  async open(folder, loader) {
    if (typeof loader?.register !== 'function') fail('JS_WORLD_LOADER', 'open(folder, loader) needs a GLTFLoader'); const base = String(folder).replace(/\/?$/, '/'), answer = await fetch(base + 'world.json'); if (!answer.ok) fail('JS_WORLD_OPEN', `${base}world.json: ${answer.status}`);
    const info = await answer.json(); if (this.ended) return this; if (info.engineWorld !== 1) fail('JS_WORLD_OPEN', `${base}world.json is not a world of this version; run engine split again`); if (Math.max(this.distance, this.farDistance) / info.size > 64) fail('JS_WORLD_SETTING', `more than 64 squares of ${info.size} m to one side; split with a larger --size`);
    this.rebuild(); this.size = info.size; share(loader); const plain = {}; const get = async file => { const gltf = await loader.loadAsync(base + file), g = gltf.scene; g.animations = gltf.animations; return g; };
    this.build = (x, z) => info.squares[keyOf(x, z)] ? get(`${x}_${z}.glb`) : null;
    this.far = Object.values(info.squares).includes(2) ? async (x, z) => { if (info.squares[keyOf(x, z)] !== 2) return null; const g = await get(`far/${x}_${z}.glb`); g.traverse(o => { if (o.isMesh) { const {side} = o.material; if (!plain[side]) this.keep(plain[side] = new THREE.MeshStandardMaterial({vertexColors: true, flatShading: true, roughness: 1, side})); o.material = plain[side]; } }); return g; } : null;
    /** What belongs to no square (the sun, cameras), in the scene already; null when there is none. */
    const common = info.common ? await get(info.common) : null; if (this.ended) { this.common = common; this._common(); return this; } this._common(); this.common = common; if (common) this.scene.add(common); return this;
  }
  /** The square of a place: {x, z, group (null when it is not there), local: the place seen from its middle}. */
  at(place) { const x = Math.round(place.x / this.size), z = Math.round(place.z / this.size), n = this.squares.get(keyOf(x, z))?.near; return {x, z, group: n?.state === 'there' ? n.group : null, local: new THREE.Vector3(place.x - x * this.size, place.y, place.z - z * this.size)}; }
  /** What save returned of all squares, also of those that are there now; for a saved game. */
  toJSON() { if (this.save) for (const s of this.squares.values()) if (s.near?.group && s.near.shown) this._save(s, s.near.group); return Object.fromEntries(this.saved); }
  /** What toJSON gave. Before load; or later: the squares that are there and were saved otherwise are made again by the next updates (or await load). */
  fromJSON(data) {
    const now = this.squares.size ? this.toJSON() : {}; this.saved = new Map(Object.entries(data ?? {})); const {save} = this; this.save = null; // what they are now is not saved any more
    try { for (const s of [...this.squares.values()]) { const k = keyOf(s.x, s.z); if (s.near && JSON.stringify(now[k]) !== JSON.stringify(this.saved.get(k))) this._drop(s, 'near'); } } finally { this.save = save; } return this;
  }
  /** Makes a square again (all: without x and z), with what was saved. */
  rebuild(x = null, z = null) { for (const s of [...this.squares.values()]) if (x === null || s.x === x && s.z === z) for (const kind of ['near', 'far']) this._drop(s, kind); }
  /** The end of this world, also in the middle of load, open or a build: what they still bring is given back at once, load and open return. update does nothing any more. */
  dispose() { if (this.ended) return; this.ended = true; this.rebuild(); this._common(); this._empty(); this._unpin(); this.nav?.work(Infinity); this.squares.clear(); if (this.probe) { this.probe.removeFromParent(); this.probe = null; } this.target?.dispose(); this.plain?.dispose(); }

  // What open brought for no square goes with the next open or the end.
  _common() { const c = this.common; this.common = null; if (!c) return; this.scene.remove(c); for (const r of resourcesOf(c)) if (!this.uses.has(r)) r.dispose?.(); }
  // The shaders kept for the next square (_free) are given up as three.js does it with the last material (WebGLPrograms.releaseProgram).
  _unpin() { const all = this.renderer?.info?.programs; for (const q of this.pinned ?? []) if (--q.usedTimes === 0 && all) { const k = all.indexOf(q); if (k >= 0) { all[k] = all[all.length - 1]; all.pop(); } q.destroy?.(); } this.pinned = null; }
  _empty() { while (this.trash.length) this.trash.shift()(); }

  _step(at, look, budget, starts) {
    const start = performance.now(), {size, distance} = this, farthest = this.far && this.farDistance > 0 ? this.farDistance : -Infinity, reach = Math.max(distance, farthest); if (!this.build) fail('JS_WORLD_BUILD', 'set world.build = async (x, z, saved) => group');
    // Which squares are wanted: a little farther out before they go than before they come.
    const slack = size * .4, away = (x, z) => { const dx = Math.max(0, Math.abs(at.x - x * size) - size / 2), dz = Math.max(0, Math.abs(at.z - z * size) - size / 2); return Math.sqrt(dx * dx + dz * dz); };
    for (let x = Math.round((at.x - reach) / size); x <= Math.round((at.x + reach) / size); x++) for (let z = Math.round((at.z - reach) / size); z <= Math.round((at.z + reach) / size); z++) {
      const d = away(x, z); if (d > reach) continue; const k = keyOf(x, z); let s = this.squares.get(k); if (!s) this.squares.set(k, s = {x, z, near: null, far: null, d});
      if (d <= distance) s.near ??= this._part(s, 'near'); if (d <= farthest) s.far ??= this._part(s, 'far');
    }
    const waiting = []; let near = 0, far = 0, failed = 0, begun = 0;
    for (const [k, s] of this.squares) {
      s.d = away(s.x, s.z); if (s.near && s.d > distance + slack) this._drop(s, 'near'); if (s.far && s.d > farthest + slack) this._drop(s, 'far'); if (!s.near && !s.far) { this.squares.delete(k); continue; }
      for (const p of [s.near, s.far]) if (p) {
        p.wanted = true; if (p.state === 'failed') { failed++; if (p.tries < TRIES && start > p.retry) p.state = 'waiting'; } if (p.state === 'there') p === s.near ? near++ : far++;
        // Near ones first, those in front of the camera before those behind it; stand-ins after them.
        if (p.state !== 'there' && p.state !== 'failed') { const dx = s.x * size - at.x, dz = s.z * size - at.z, l = Math.sqrt(dx * dx + dz * dz); p.order = s.d + (look && l > size ? .5 * size * (1 - (dx * look.x + dz * look.z) / l) * 2 : 0) + (p === s.far ? distance : 0); waiting.push(p); }
      }
    }
    waiting.sort((a, b) => a.order - b.order); for (const p of waiting) { if (this.building >= Math.max(this.builds, starts) || begun >= starts) break; if (p.state === 'waiting') { begun++; this._start(p); } }
    // Work in small parts: what is made already goes to the GPU and into the scene; what is gone gives its memory back.
    const until = start + budget; let first = true;
    for (const p of waiting) { if (p.state !== 'sending') continue; while (p.jobs.length && (first || performance.now() < until)) { first = false; p.jobs.shift()(); } if (performance.now() >= until) break; }
    while (this.trash.length && (first || performance.now() < until)) { first = false; this.trash.shift()(); }
    if (this.nav?.pending.size && (first || performance.now() < until)) this.nav.work(Math.max(.5, until - performance.now()));
    if (!this.nav?.pending.size) for (const s of this.squares.values()) if (s.near?.state === 'there' && !s.near.told) { s.near.told = true; if (s.near.group) this.entered?.(s.near.group, s.x, s.z); }
    const ms = performance.now() - start; Object.assign(this.stats, {near, far, failed, waiting: waiting.length, ms}); if (budget === this.budget) this.stats.worst = Math.max(this.stats.worst, ms);
  }
  _part(square, kind) { return {square, kind, state: 'waiting', group: null, jobs: [], tries: 0, retry: 0, gone: false, shown: false, told: false, wanted: true, order: 0}; }

  _start(p) {
    const {x, z} = p.square, near = p.kind === 'near'; p.state = 'building'; p.tries++; this.building++; p.counted = true; const start = performance.now(); let result;
    const over = () => { if (p.counted) { p.counted = false; this.building--; } }, bad = e => { over(); if (p.gone) return; p.state = 'failed'; p.retry = performance.now() + 3000; console.error(`JS_WORLD_BUILD: ${near ? 'build' : 'far'}(${x}, ${z}) failed (${p.tries} of ${TRIES}): ${e?.stack ?? e}`); };
    const made = group => {
      over(); if (group && !group.isObject3D) return bad(Error('it must return an Object3D or null')); if (group?.parent) return bad(Error('the object it returned is in the scene already; leave that to the world'));
      if (p.gone) { if (group) this._free(group, this._hold(group)); if (this.ended) this._empty(); return; } if (!group) { p.state = 'there'; return; }
      p.group = group; p.held = this._hold(group); p.state = 'sending'; p.jobs = this._jobs(p);
    };
    try { result = near ? this.build(x, z, this.saved.get(keyOf(x, z))) : this.far(x, z); } catch (e) { return bad(e); }
    const ms = performance.now() - start; if (this.renderer && ms > 30 && !this.slow) { this.slow = true; console.warn(`JS_WORLD_SLOW_BUILD: ${near ? 'build' : 'far'}(${x}, ${z}) kept the picture waiting for ${ms.toFixed(0)} ms; put awaits between its parts, or use a Worker`); }
    if (typeof result?.then === 'function') result.then(g => { try { made(g); } catch (e) { bad(e); } }, bad); else made(result);
  }
  _hold(group) { const r = resourcesOf(group); for (const t of r) this.uses.set(t, (this.uses.get(t) ?? 0) + 1); return r; }

  // What is to be done until a square is seen.
  _jobs(p) {
    const {group, square: {x, z}} = p, {size, renderer} = this, jobs = [], near = p.kind === 'near'; group.position.x += x * size; group.position.z += z * size;
    jobs.push(() => group.updateMatrixWorld(true));
    if (renderer?.isWebGLRenderer) {
      for (const r of p.held) if (r.isTexture && (r.image || r.source?.data) && r.version > 0 && this.sent.get(r) !== r.version) jobs.push(() => { renderer.initTexture(r); this.sent.set(r, r.version); });
      p.stands = []; const seen = new Set();
      group.traverse(o => { const g = o.geometry; if (!g?.attributes?.position || seen.has(g) && !o.isInstancedMesh || !o.isInstancedMesh && this.sent.get(g) === true) return; seen.add(g); jobs.push(() => { this._send(p, o, g); this.sent.set(g, true); }); });
      // The shapes an InstancedLod shares: three.js gives back only what it has drawn itself.
      group.traverse(o => { if (o.isInstancedLod) for (const {geometry: g} of o.levels) if (!seen.has(g) && this.sent.get(g) !== true) { seen.add(g); jobs.push(() => { this._send(p, new THREE.Mesh(g), g); this.sent.set(g, true); }); } });
      let fresh = false; for (const r of p.held) if (r.isMaterial && !this.sent.has(r)) { this.sent.set(r, true); fresh = true; }
      if (fresh && this.camera) jobs.push(() => { renderer.compile(group, this.camera, this.scene); });
    }
    jobs.push(() => {
      this.scene.add(group); p.shown = true; p.state = 'there'; p.hiders = [];
      if (near) { if (p.square.far?.group) p.square.far.group.visible = false; } else if (p.square.near?.state === 'there') group.visible = false;
      group.traverse(o => { if (o.isInstancedLod) this.lods.set(o, group); const h = o.userData.occluder; if (h && this.occlusion && near) { this.occlusion.add(o, h === true ? {} : {geometry: h}); p.hiders.push(o); } });
      if (this.nav && near) this.nav.addLater(group);
    });
    return jobs;
  }
  // Draws a geometry, as nothing, on a picture of one pixel: that is when three.js sends it.
  _send(p, object, geometry) {
    const {renderer} = this; this.target ??= new THREE.WebGLRenderTarget(1, 1, {depthBuffer: false}); this.plain ??= new THREE.MeshBasicMaterial({colorWrite: false, depthTest: false, depthWrite: false}); this.stage ??= new THREE.Scene(); this.lens ??= new THREE.Camera();
    let stand; if (object.isInstancedMesh) { stand = new THREE.InstancedMesh(geometry, this.plain, 0); stand.instanceMatrix = object.instanceMatrix; stand.instanceColor = object.instanceColor; stand.count = 1; p.stands.push(stand); } else stand = new THREE.Mesh(geometry, this.plain);
    stand.frustumCulled = false; stand.matrixAutoUpdate = false; stand.matrix.makeScale(0, 0, 0); this.stage.add(stand);
    const target = renderer.getRenderTarget(), face = renderer.getActiveCubeFace(), level = renderer.getActiveMipmapLevel(), xr = renderer.xr?.enabled; if (xr) renderer.xr.enabled = false; renderer.setRenderTarget(this.target); try { renderer.render(this.stage, this.lens); } finally { renderer.setRenderTarget(target, face, level); if (xr) renderer.xr.enabled = true; this.stage.remove(stand); }
  }

  _save(s, group) { const data = this.save(group, s.x, s.z); if (data === undefined || data === null) this.saved.delete(keyOf(s.x, s.z)); else this.saved.set(keyOf(s.x, s.z), data); }
  _drop(s, kind) {
    const p = s[kind]; if (!p) return; if (p.counted) { p.counted = false; this.building--; }
    s[kind] = null; p.gone = true; p.jobs = []; const near = kind === 'near', {group} = p; if (near && s.far?.group) s.far.group.visible = true; if (!group) return;
    if (p.shown) { if (near && this.save) this._save(s, group); if (p.told) this.left?.(group, s.x, s.z); this.scene.remove(group); for (const h of p.hiders) this.occlusion.remove(h); if (this.nav && near) this.nav.removeLater(group); group.traverse(o => this.lods.delete(o)); }
    // The stand-ins too: a mesh that was never drawn gives nothing back itself.
    for (const i of p.stands ?? []) this.trash.push(() => i.dispose()); this._free(group, p.held);
  }
  // Gives back what no other square uses.
  _free(group, held) {
    // three.js would throw away a shader with its last material, and make it again for the next square: each is counted once more.
    this.trash.push(() => { const {properties} = this.renderer ?? {}; if (this.ended || !properties) return; this.pinned ??= new Set(); for (const r of held) if (r.isMaterial) for (const q of properties.get(r).programs?.values() ?? []) if (!this.pinned.has(q)) { this.pinned.add(q); q.usedTimes++; } });
    for (const r of held) this.trash.push(() => { const n = this.uses.get(r) - 1; if (n > 0) { this.uses.set(r, n); return; } this.uses.delete(r); this.sent.delete(r); r.dispose?.(); });
  }
}
