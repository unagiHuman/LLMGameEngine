// Many copies of a thing, each drawn with the detail its size on the screen needs, for a camera that moves.
// The choice runs in C# (JsInstances.cs) when the engine is there, and as the same steps in JavaScript when it is not (a browser).
//
//   import {InstancedLod} from '../js/engine/instances.js';
//   const trees = new InstancedLod(20000, [
//     {geometry: near, material, pixels: 60},     // from 60 CSS pixels of radius on the screen
//     {geometry: middle, material, pixels: 15},
//     {geometry: far, material: plain, pixels: 1}, // smaller than the last one: not drawn
//   ], {maxDistance: 300, shadow: {level: 2, distance: 40}});
//   trees.setMatrixAt(i, matrix); trees.setColorAt(i, color);       // as InstancedMesh; no needsUpdate
//   scene.add(trees);
//   each frame, after the camera moved and before renderer.render:  trees.update(camera, renderer);
//
// Docs: spec/js-instanced-lod-v1.md.
import * as THREE from 'three';

const KEYS = 256, KEEP = .87, FEW = 256;
// Of `input`: the matrix from the group to the screen 0..15, the eye in the group 16..18, pixels per radius at distance 1 19,
// orthographic 20, farthest distance 21, triangles 22, distance of shadows 23, which picture of what hides (0: none) 24, what changed 25 (1: places, 2: colours or attributes, 4: which are shown; added up).
const EYE = 16, FOCAL = 19, FLAT = 20, FARTHEST = 21, BUDGET = 22, SHADOWS = 23, OCCLUSION = 24, CHANGED = 25, INPUTS = 26, HIDING = Symbol.for('engine.occlusion');

/** The choice, step for step as LodChoice in JsInstances.cs. Change both. */
class Choice {
  constructor(count, sizes, costs, pixels, sphere, shadowLevel) {
    Object.assign(this, {count, sizes, costs, pixels, sphere, shadowLevel, levels: costs.length});
    this.input = new Float64Array(INPUTS); this.input[CHANGED] = 1;
    this.previous = new Float64Array(INPUTS);
    this.sources = Array.from(sizes, s => new Float32Array(count * s));
    this.shown = new Uint8Array(count).fill(1);
    const outputs = this.levels + (shadowLevel >= 0 ? 1 : 0);
    // For each level, then the shadows (matrices alone): one array per source.
    this.outputs = Array.from({length: outputs}, (_, l) => Array.from(l < this.levels ? sizes : [16], s => new Float32Array(count * s)));
    this.slots = Array.from({length: outputs}, () => new Int32Array(count).fill(-1));
    this.counts = new Int32Array(outputs); this.starts = new Int32Array(outputs); this.ends = new Int32Array(outputs);
    this.balls = new Float64Array(count * 4); this.whole = new Float64Array(4); this.reach = 1;
    this.wanted = new Uint8Array(count).fill(255);
    this.norms = new Float64Array(5); this.behind = null; this.hidden = new Int32Array(1);
    this.heads = new Int32Array(KEYS); this.next = new Int32Array(count); this.planes = new Float64Array(24);
  }
  measure() {
    const {count, balls, sphere, whole} = this, m = this.sources[0];
    let sum = 0, x0 = Infinity, y0 = Infinity, z0 = Infinity, x1 = -Infinity, y1 = -Infinity, z1 = -Infinity;
    const sx = sphere[0], sy = sphere[1], sz = sphere[2];
    for (let i = 0; i < count; i++) {
      const o = 16 * i, b = 4 * i;
      const x = m[o] * sx + m[o + 4] * sy + m[o + 8] * sz + m[o + 12], y = m[o + 1] * sx + m[o + 5] * sy + m[o + 9] * sz + m[o + 13], z = m[o + 2] * sx + m[o + 6] * sy + m[o + 10] * sz + m[o + 14];
      const a = m[o] * m[o] + m[o + 1] * m[o + 1] + m[o + 2] * m[o + 2], c = m[o + 4] * m[o + 4] + m[o + 5] * m[o + 5] + m[o + 6] * m[o + 6], d = m[o + 8] * m[o + 8] + m[o + 9] * m[o + 9] + m[o + 10] * m[o + 10];
      let s = a; if (c > s) s = c; if (d > s) s = d;
      const r = sphere[3] * Math.sqrt(s);
      balls[b] = x; balls[b + 1] = y; balls[b + 2] = z; balls[b + 3] = r; sum += r;
      if (x - r < x0) x0 = x - r; if (y - r < y0) y0 = y - r; if (z - r < z0) z0 = z - r;
      if (x + r > x1) x1 = x + r; if (y + r > y1) y1 = y + r; if (z + r > z1) z1 = z + r;
    }
    this.reach = sum > 0 ? 40 * sum / count : 1;
    const dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
    whole[0] = (x0 + x1) / 2; whole[1] = (y0 + y1) / 2; whole[2] = (z0 + z1) / 2; whole[3] = Math.sqrt(dx * dx + dy * dy + dz * dz) / 2;
  }
  add(l, i) {
    const n = this.counts[l]; this.counts[l] = n + 1;
    const slot = this.slots[l]; if (slot[n] === i) return;
    slot[n] = i; if (n < this.starts[l]) this.starts[l] = n; this.ends[l] = n + 1;
    const out = this.outputs[l];
    for (let k = 0; k < out.length; k++) { const s = this.sizes[k], from = this.sources[k], to = out[k]; for (let j = 0; j < s; j++) to[n * s + j] = from[i * s + j]; }
  }
  /** false: nothing changed since the last call. */
  update() {
    const {input, previous, balls, planes: p, heads, next, wanted, shown, costs, pixels, levels, count, shadowLevel} = this;
    const changed = input[CHANGED]; if (changed & 1) this.measure(); if (changed & 3) for (const s of this.slots) s.fill(-1);
    if (changed === 0) { let same = true; for (let k = 0; k < CHANGED && same; k++) if (input[k] !== previous[k]) same = false; if (same) return false; }
    input[CHANGED] = 0; for (let k = 0; k < INPUTS; k++) previous[k] = input[k];
    for (let k = 0; k < 6; k++) {
      const row = k >> 1, sign = (k & 1) === 0 ? 1 : -1;
      const x = input[3] + sign * input[row], y = input[7] + sign * input[4 + row], z = input[11] + sign * input[8 + row], w = input[15] + sign * input[12 + row], s = 1 / Math.sqrt(x * x + y * y + z * z);
      p[4 * k] = x * s; p[4 * k + 1] = y * s; p[4 * k + 2] = z * s; p[4 * k + 3] = w * s;
    }
    for (let l = 0; l < this.counts.length; l++) { this.counts[l] = 0; this.starts[l] = count; this.ends[l] = 0; }
    heads.fill(-1);
    const ex = input[EYE], ey = input[EYE + 1], ez = input[EYE + 2], focal = input[FOCAL], flat = input[FLAT] !== 0, farthest = input[FARTHEST], shadows = input[SHADOWS], reach = this.reach, last = costs[levels - 1], behind = input[OCCLUSION] !== 0 ? this.behind : null;
    if (behind) behind.constructor.norms(input, this.norms); this.hidden[0] = 0;
    let extra = input[BUDGET];
    for (let i = 0; i < count; i++) {
      if (shown[i] === 0) continue;
      const b = 4 * i, x = balls[b], y = balls[b + 1], z = balls[b + 2], r = balls[b + 3], dx = x - ex, dy = y - ey, dz = z - ez, d = Math.sqrt(dx * dx + dy * dy + dz * dz);
      if (shadowLevel >= 0 && d - r <= shadows) this.add(levels, i);
      if (d - r > farthest) continue;
      let seen = true;
      for (let k = 0; k < 24; k += 4) if (p[k] * x + p[k + 1] * y + p[k + 2] * z + p[k + 3] < -r) { seen = false; break; }
      if (!seen) continue;
      const size = flat ? r * focal : d > r ? r * focal / d : focal, was = wanted[i];
      let l = 0;
      while (l < levels && size < pixels[l] * (l === was ? KEEP : 1)) l++;
      wanted[i] = l;
      if (l === levels) continue;
      if (behind && behind.ball(input, this.norms, x, y, z, r)) { this.hidden[0]++; continue; }
      extra -= last;
      const key = Math.min(KEYS - 1, Math.floor(KEYS * d / (d + reach)));
      next[i] = heads[key]; heads[key] = i;
    }
    // Near ones first: they hide what is behind them, and they get the triangles when there are not enough.
    for (let key = 0; key < KEYS; key++) for (let i = heads[key]; i >= 0; i = next[i]) {
      let l = wanted[i];
      while (l < levels - 1 && costs[l] - last > extra) l++;
      extra -= costs[l] - last;
      this.add(l, i);
    }
    return true;
  }
}

const triangles = g => (g.index ? g.index.count : g.attributes.position.count) / 3;
const view = new THREE.Matrix4(), inverse = new THREE.Matrix4(), eye = new THREE.Vector3(), size = new THREE.Vector2();

export class InstancedLod extends THREE.Group {
  /**
   * @param count how many copies there are
   * @param levels from the most detailed to the least: {geometry, material, pixels}. pixels: the radius on the screen, in CSS pixels, from which the level is used
   * @param options maxDistance; maxTriangles (the far ones lose detail first); shadow {level, distance} (false: none; the copies outside the view cast too);
   *   attributes {name: values per copy}, geometry attributes of the material's own shader; margin: room around a copy for a shader that moves its vertices;
   *   native: false runs the JavaScript
   */
  constructor(count, levels, {maxDistance = Infinity, maxTriangles = Infinity, shadow = false, attributes = {}, colors = false, margin = 0, native = true} = {}) {
    super();
    if (!(Number.isInteger(count) && count > 0)) throw Error('JS_INSTANCED_LOD_COUNT: a whole number above 0, got ' + count);
    if (!Array.isArray(levels) || levels.length < 1 || levels.length > 8) throw Error('JS_INSTANCED_LOD_LEVELS: 1 to 8 levels');
    levels.forEach((l, i) => {
      if (!l.geometry?.isBufferGeometry || !l.material) throw Error(`JS_INSTANCED_LOD_LEVEL: level ${i} needs a geometry and a material`);
      if (!(l.pixels >= 0) || i > 0 && l.pixels >= levels[i - 1].pixels) throw Error(`JS_INSTANCED_LOD_PIXELS: level ${i}: pixels must be 0 or more and less than the level before it, got ${l.pixels}`);
    });
    const shadowLevel = shadow ? shadow.level ?? levels.length - 1 : -1;
    if (shadow && !levels[shadowLevel]) throw Error('JS_INSTANCED_LOD_SHADOW: there is no level ' + shadowLevel);
    // One sphere around every level.
    for (const l of levels) if (!l.geometry.boundingSphere) l.geometry.computeBoundingSphere();
    const {center} = levels[0].geometry.boundingSphere, radius = Math.max(...levels.map(l => center.distanceTo(l.geometry.boundingSphere.center) + l.geometry.boundingSphere.radius)) + margin;
    this.names = Object.keys(attributes);
    this.colorAt = colors ? 1 : 0;
    const sizes = [16, ...(colors ? [3] : []), ...this.names.map(n => attributes[n])];
    const args = [count, new Int32Array(sizes), new Float64Array(levels.map(l => triangles(l.geometry))), new Float64Array(levels.map(l => l.pixels)), new Float64Array([center.x, center.y, center.z, radius]), shadowLevel];
    const make = native ? globalThis.__engineInstances : null;
    /** Whether C# makes the choice. */
    this.native = !!make;
    const choice = this.choice = make ? make(...args) : new Choice(...args);
    const identity = new THREE.Matrix4();
    for (let i = 0; i < count; i++) identity.toArray(choice.sources[0], 16 * i);
    if (colors) choice.sources[1].fill(1);
    this.count = count; this.maxDistance = maxDistance; this.maxTriangles = maxTriangles; this.shadowDistance = shadow ? shadow.distance ?? maxDistance : 0;
    this.sphere = new THREE.Sphere(); this.levels = levels;
    const mesh = (level, arrays) => {
      // The geometry's own data stays shared; the attributes of the copies are this mesh's.
      let geometry = level.geometry;
      if (this.names.length && arrays.length > 1) {
        geometry = new THREE.BufferGeometry(); geometry.index = level.geometry.index; Object.assign(geometry.attributes, level.geometry.attributes);
        geometry.groups = level.geometry.groups; geometry.morphAttributes = level.geometry.morphAttributes; geometry.morphTargetsRelative = level.geometry.morphTargetsRelative; geometry.drawRange = level.geometry.drawRange;
      }
      const m = new THREE.InstancedMesh(geometry, level.material, 0);
      this._room(m, arrays, Math.min(count, FEW));
      // Chosen here, not by three.js; the sphere of all copies saves it measuring them for its sorting.
      m.frustumCulled = false; m.boundingSphere = this.sphere; m.visible = false;
      this.add(m); return m;
    };
    /** The InstancedMesh of each level: castShadow, receiveShadow, renderOrder and so on are set there. */
    this.meshes = levels.map((l, i) => mesh(l, choice.outputs[i]));
    if (shadow) {
      // Drawn into shadow maps only: no copies when the picture itself is drawn.
      const m = this.shadowMesh = mesh(levels[shadowLevel], choice.outputs[levels.length]); m.castShadow = true;
      m.onBeforeShadow = () => { m.count = choice.counts[levels.length]; }; m.onBeforeRender = () => { m.count = 0; }; m.raycast = () => {};
      if (shadow.depthMaterial) m.customDepthMaterial = shadow.depthMaterial;
      if (shadow.distanceMaterial) m.customDistanceMaterial = shadow.distanceMaterial;
    }
  }
  /** Room on the GPU for so many copies of a level. The arrays have room for all of them; what is never written takes no memory there. */
  _room(m, arrays, room) {
    const g = m.geometry, old = m.userData.copies, own = this.names.length && arrays.length > 1;
    if (old) { // the buffers of the copies alone: what the geometry shares with others stays
      m.dispose(); if (own) { const shared = {}, {index} = g; for (const n of Object.keys(g.attributes)) if (!this.names.includes(n)) { shared[n] = g.attributes[n]; delete g.attributes[n]; } g.index = null; g.dispose(); g.index = index; Object.assign(g.attributes, shared); }
    }
    const part = (k, size) => new THREE.InstancedBufferAttribute(room < this.count ? arrays[k].subarray(0, room * size) : arrays[k], size).setUsage(THREE.DynamicDrawUsage);
    m.instanceMatrix = part(0, 16); if (this.colorAt && arrays.length > 1) m.instanceColor = part(1, 3);
    const extra = own ? this.names.map((n, k) => { const a = part(1 + this.colorAt + k, arrays[1 + this.colorAt + k].length / this.count); g.setAttribute(n, a); return a; }) : [];
    m.userData.copies = [m.instanceMatrix, ...(m.instanceColor ? [m.instanceColor] : []), ...extra]; m.userData.room = room;
  }
  _index(i) { if (!(i >= 0 && i < this.count)) throw Error(`JS_INSTANCED_LOD_INDEX: ${i} of ${this.count}`); return i; }
  setMatrixAt(i, matrix) { matrix.toArray(this.choice.sources[0], 16 * this._index(i)); this.choice.input[CHANGED] |= 1; }
  getMatrixAt(i, matrix) { return matrix.fromArray(this.choice.sources[0], 16 * this._index(i)); }
  setColorAt(i, color) {
    if (!this.colorAt) throw Error('JS_INSTANCED_LOD_COLORS: make it with {colors: true}');
    color.toArray(this.choice.sources[1], 3 * this._index(i)); this.choice.input[CHANGED] |= 2;
  }
  /** The values of one of options.attributes for copy i. */
  setAttributeAt(i, name, ...values) {
    const k = this.names.indexOf(name); if (k < 0) throw Error('JS_INSTANCED_LOD_ATTRIBUTE: not in options.attributes: ' + name);
    const to = this.choice.sources[1 + this.colorAt + k], n = to.length / this.count;
    if (values.length !== n) throw Error(`JS_INSTANCED_LOD_ATTRIBUTE: ${name} has ${n} values per copy, got ${values.length}`);
    to.set(values, this._index(i) * n); this.choice.input[CHANGED] |= 2;
  }
  setVisibleAt(i, visible) { this.choice.shown[this._index(i)] = visible ? 1 : 0; this.choice.input[CHANGED] |= 4; }
  /** The copy a raycast hit: {object, instanceId} of the intersection. -1: not one of these. */
  indexOf(hit) { const l = this.meshes.indexOf(hit.object); return l < 0 ? -1 : this.choice.slots[l][hit.instanceId]; }
  /** How many copies in view were left out by the scene's Occlusion (occlusion.js) at the last update. */
  get hidden() { return this.choice.hidden[0]; }
  /** How many copies each level draws. */
  get drawn() { return this.meshes.map(m => m.visible ? m.count : 0); }

  /** Chooses for this camera. renderer (or a height in CSS pixels): what `pixels` of the levels are measured on. false: nothing changed. */
  update(camera, renderer) {
    const height = typeof renderer === 'number' ? renderer : renderer.getSize(size).y, c = this.choice, input = c.input, p = camera.projectionMatrix.elements;
    camera.updateWorldMatrix(true, false); this.updateWorldMatrix(true, false);
    view.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse).multiply(this.matrixWorld);
    for (let k = 0; k < 16; k++) input[k] = view.elements[k];
    eye.setFromMatrixPosition(camera.matrixWorld).applyMatrix4(inverse.copy(this.matrixWorld).invert());
    input[EYE] = eye.x; input[EYE + 1] = eye.y; input[EYE + 2] = eye.z;
    const flat = p[15] === 1, scale = this.matrixWorld.getMaxScaleOnAxis();
    // Distances are measured in the group: with a scale of the group, one of its units is `scale` of the world's.
    input[FOCAL] = p[5] * height / 2 * (flat ? scale : 1); input[FLAT] = flat ? 1 : 0;
    input[FARTHEST] = this.maxDistance / scale; input[BUDGET] = this.maxTriangles; input[SHADOWS] = this.shadowDistance / scale;
    // What stands behind the shapes of the scene's Occlusion is not drawn; its shadow is.
    let top = this; while (top.parent) top = top.parent; const hiding = top[HIDING]; input[OCCLUSION] = 0;
    if (hiding?.enabled && hiding.hiders.length && (!hiding.camera || hiding.camera === camera)) {
      const start = performance.now(); hiding.look(camera); hiding.early += performance.now() - start; if (hiding.depth.triangles) { input[OCCLUSION] = hiding.version; if (!c.occlude) c.behind = hiding.depth; else if (this.behind !== hiding.version) { this.behind = hiding.version; (this.depths ??= c.occlude()).set(hiding.depth.data); } }
    }
    if (!c.update()) return false;
    const w = c.whole; this.sphere.center.set(w[0], w[1], w[2]); this.sphere.radius = w[3];
    this.children.forEach((m, l) => {
      if (l >= c.counts.length) return;
      m.count = c.counts[l]; m.visible = m.count > 0;
      const start = c.starts[l], end = c.ends[l];
      // New buffers are sent whole. A quarter more than needed, so that a moving camera seldom asks again.
      if (m.count > m.userData.room) { this._room(m, c.outputs[l], Math.min(this.count, Math.ceil(m.count * 1.25))); return; }
      if (end > start) for (const a of m.userData.copies) {
        // A range three.js has not sent yet (the mesh was not drawn) stays part of the new one.
        let from = start * a.itemSize, to = end * a.itemSize;
        for (const r of a.updateRanges) { from = Math.min(from, r.start); to = Math.max(to, r.start + r.count); }
        a.clearUpdateRanges(); a.addUpdateRange(from, to - from); a.needsUpdate = true;
      }
    });
    return true;
  }
  /** Lets go of the GPU's instance data. The geometries and materials belong to the caller. */
  get isInstancedLod() { return true; }
  dispose() {
    for (const m of this.children) {
      m.dispose?.();
      const g = m.geometry;
      if (this.names.length && m !== this.shadowMesh) { // the wrapper: only the copies' attributes are its own
        g.index = null; for (const n of Object.keys(g.attributes)) if (!this.names.includes(n)) delete g.attributes[n];
        g.dispose();
      }
    }
    this.clear();
  }
}

// save.js: of an InstancedLod only its place; the copies are made by the game's code.
InstancedLod.prototype[Symbol.for('engine.part')] = true;
