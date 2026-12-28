// Leaves out what is completely behind walls, hills and houses, for the camera of each picture.
//
//   import {Occlusion} from '../js/engine/occlusion.js';
//   const occlusion = new Occlusion(scene);
//   occlusion.add(terrain); occlusion.add(house, {geometry: box});   // what hides: a simple shape inside the real one
//
// The shapes that hide are drawn on the CPU into a small picture of depths for the very camera that is rendered, so nothing appears
// late when the camera turns. Meshes that three.js would test against the view are tested against it, and so are the copies of an
// InstancedLod (instances.js). Shadows are still cast by what is left out. The same steps run in a browser.
// Docs: spec/js-occlusion-v1.md.
import * as THREE from 'three';

export const WIDTH = 256, HEIGHT = 128, LEVELS = 8, EMPTY = -1;
const FIRST = 24, OFFSETS = [], KEY = Symbol.for('engine.occlusion'); let SIZE = 0, pictures = 0; // counted over all scenes: an InstancedLod may move from one to another
for (let l = 0; l < LEVELS; l++) { OFFSETS.push(SIZE); SIZE += (WIDTH >> l) * (HEIGHT >> l); }

/** Depths as (w - z) / w: larger is nearer, and straight across the screen. Each level holds the farthest of 2 x 2 of the one before.
 * The outermost pixels lie outside the screen, so that every point of the screen has pixel centres around it. */
export class DepthPicture {
  constructor() { this.data = new Float32Array(SIZE); this.triangles = 0; this.poly = new Float64Array(16); this.cut = new Float64Array(16); }
  clear() { this.data.fill(EMPTY, 0, WIDTH * HEIGHT); this.triangles = 0; }
  /** A triangle of clip space points (x, y, z, w at a, b, c in p). near: z >= -near * w is in front of the near plane. sides: 1 front, -1 back, 0 both. */
  triangle(p, a, b, c, near, sides) {
    const q = this.poly, o = this.cut; let n = 0, out = 0;
    for (let k = 0; k < 4; k++) { q[k] = p[a + k]; q[4 + k] = p[b + k]; q[8 + k] = p[c + k]; }
    const da = q[2] + near * q[3], db = q[6] + near * q[7], dc = q[10] + near * q[11];
    if (da <= 0) out++; if (db <= 0) out++; if (dc <= 0) out++;
    if (out === 3) return;
    if (out === 0) { for (let k = 0; k < 12; k++) o[k] = q[k]; n = 3; }
    else for (let k = 0; k < 3; k++) {
      const i = 4 * k, j = 4 * ((k + 1) % 3), d = k === 0 ? da : k === 1 ? db : dc, e = k === 0 ? db : k === 1 ? dc : da;
      if (d > 0) { for (let m = 0; m < 4; m++) o[4 * n + m] = q[i + m]; n++; }
      if (d > 0 !== e > 0) { const t = d / (d - e); for (let m = 0; m < 4; m++) o[4 * n + m] = q[i + m] + t * (q[j + m] - q[i + m]); n++; }
    }
    for (let k = 0; k < n; k++) {
      const i = 4 * k, w = o[i + 3]; if (!(w > 0)) return;
      const z = (w - o[i + 2]) / w; o[i] = 1 + (o[i] / w * .5 + .5) * (WIDTH - 2); o[i + 1] = 1 + (o[i + 1] / w * .5 + .5) * (HEIGHT - 2); o[i + 2] = z;
    }
    for (let k = 1; k < n - 1; k++) this.fill(o, 0, 4 * k, 4 * k + 4, sides);
  }
  fill(o, a, b, c, sides) {
    const ax = o[a], ay = o[a + 1], az = o[a + 2], bx = o[b], by = o[b + 1], cx = o[c], cy = o[c + 1];
    const area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax); if (area === 0 || area * sides < 0 || !Number.isFinite(area)) return;
    const y0 = Math.max(0, Math.ceil(Math.min(ay, by, cy) - .5)), y1 = Math.min(HEIGHT - 1, Math.floor(Math.max(ay, by, cy) - .5)); if (y0 > y1) return;
    const bz = o[b + 2] - az, cz = o[c + 2] - az, zx = (bz * (cy - ay) - cz * (by - ay)) / area, zy = (cz * (bx - ax) - bz * (cx - ax)) / area, data = this.data;
    this.triangles++;
    // The long edge of the three, and the two it stands against.
    let lx = ax, ly = ay, mx = bx, my = by, hx = cx, hy = cy, t; if (ly > my) { t = lx; lx = mx; mx = t; t = ly; ly = my; my = t; } if (my > hy) { t = mx; mx = hx; hx = t; t = my; my = hy; hy = t; } if (ly > my) { t = lx; lx = mx; mx = t; t = ly; ly = my; my = t; }
    const long = (hx - lx) / (hy - ly), low = (mx - lx) / (my - ly), high = (hx - mx) / (hy - my);
    for (let y = y0; y <= y1; y++) {
      const v = y + .5, p = lx + (v - ly) * long, q = v < my ? lx + (v - ly) * low : v > my || my === ly ? mx + (v - my) * (hy > my ? high : 0) : mx, from = p < q ? p : q, to = p < q ? q : p;
      const x0 = Math.max(0, Math.ceil(from - .5)), x1 = Math.min(WIDTH - 1, Math.floor(to - .5)), row = y * WIDTH; let z = az + zx * (x0 + .5 - ax) + zy * (v - ay);
      for (let x = x0; x <= x1; x++, z += zx) if (z > data[row + x]) data[row + x] = z;
    }
  }
  finish() {
    const d = this.data;
    for (let l = 1; l < LEVELS; l++) {
      const w = WIDTH >> l, h = HEIGHT >> l, from = OFFSETS[l - 1], to = OFFSETS[l], up = 2 * w;
      for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const i = from + 2 * y * up + 2 * x; let m = d[i]; if (d[i + 1] < m) m = d[i + 1]; if (d[i + up] < m) m = d[i + up]; if (d[i + up + 1] < m) m = d[i + up + 1]; d[to + y * w + x] = m; }
    }
  }
  /** Whether everything in a rectangle of the screen (-1 to 1) from `nearest` on is hidden. Same steps as Hidden in JsInstances.cs. */
  hides(left, bottom, right, top, nearest) {
    const x0 = Math.max(0, Math.min(WIDTH - 1, Math.floor(.5 + (left * .5 + .5) * (WIDTH - 2)))), x1 = Math.max(0, Math.min(WIDTH - 1, Math.ceil(.5 + (right * .5 + .5) * (WIDTH - 2))));
    const y0 = Math.max(0, Math.min(HEIGHT - 1, Math.floor(.5 + (bottom * .5 + .5) * (HEIGHT - 2)))), y1 = Math.max(0, Math.min(HEIGHT - 1, Math.ceil(.5 + (top * .5 + .5) * (HEIGHT - 2))));
    const limit = nearest + Math.abs(nearest) * 1e-4, d = this.data; let l = 0;
    while (l < LEVELS - 1 && ((x1 >> l) - (x0 >> l) > 1 || (y1 >> l) - (y0 >> l) > 1)) l++;
    // Coarse first; a finer look twice, for what stands near an edge.
    for (let k = 0; k < 3 && l >= 0; k++, l--) {
      const w = WIDTH >> l, o = OFFSETS[l], xe = x1 >> l, ye = y1 >> l; let hidden = true;
      for (let y = y0 >> l; y <= ye && hidden; y++) for (let x = x0 >> l; x <= xe; x++) if (!(d[o + y * w + x] > limit)) { hidden = false; break; }
      if (hidden) return true;
    }
    return false;
  }
  /** Lengths of the rows of a matrix to clip space, for `ball`. */
  static norms(m, to) { for (let r = 0; r < 4; r++) to[r] = Math.sqrt(m[r] * m[r] + m[4 + r] * m[4 + r] + m[8 + r] * m[8 + r]); const x = m[3] - m[2], y = m[7] - m[6], z = m[11] - m[10]; to[4] = Math.sqrt(x * x + y * y + z * z); return to; }
  /** Whether a ball is hidden. m: from its space to clip space; n: norms(m). Same steps as Hidden in JsInstances.cs. */
  ball(m, n, x, y, z, r) {
    const cw = m[3] * x + m[7] * y + m[11] * z + m[15], w0 = cw - n[3] * r, w1 = cw + n[3] * r; if (!(w0 > 0)) return false;
    const cz = m[2] * x + m[6] * y + m[10] * z + m[14]; if (cz - n[2] * r <= -w0) return false; // it reaches the near plane
    const cx = m[0] * x + m[4] * y + m[8] * z + m[12], cy = m[1] * x + m[5] * y + m[9] * z + m[13], a = cx - n[0] * r, b = cx + n[0] * r, c = cy - n[1] * r, d = cy + n[1] * r, e = cw - cz + n[4] * r;
    return this.hides(a / (a < 0 ? w0 : w1), c / (c < 0 ? w0 : w1), b / (b > 0 ? w0 : w1), d / (d > 0 ? w0 : w1), e / (e > 0 ? w0 : w1));
  }
  /** Whether a box is hidden: its corners through m. */
  box(m, min, max) {
    let left = Infinity, bottom = Infinity, right = -Infinity, top = -Infinity, nearest = -Infinity;
    for (let k = 0; k < 8; k++) {
      const x = k & 1 ? max.x : min.x, y = k & 2 ? max.y : min.y, z = k & 4 ? max.z : min.z, w = m[3] * x + m[7] * y + m[11] * z + m[15], cz = m[2] * x + m[6] * y + m[10] * z + m[14];
      if (!(w > 0) || cz <= -w) return false;
      const sx = (m[0] * x + m[4] * y + m[8] * z + m[12]) / w, sy = (m[1] * x + m[5] * y + m[9] * z + m[13]) / w, d = (w - cz) / w;
      if (sx < left) left = sx; if (sx > right) right = sx; if (sy < bottom) bottom = sy; if (sy > top) top = sy; if (d > nearest) nearest = d;
    }
    return this.hides(left, bottom, right, top, nearest);
  }
}

const versionOf = a => (a.isInterleavedBufferAttribute ? a.data : a).version, numbers = new WeakMap(); let lastNumber = 0;
const numberOf = a => { if (!a) return 0; let n = numbers.get(a); if (!n) numbers.set(a, n = ++lastNumber); return n; }; // an attribute put in the place of another has the same version
/** Whether nothing shows through a material, and it is drawn at all. */
const solid = m => m.visible !== false && !(m.transparent || m.alphaTest > 0 || m.alphaHash || m.wireframe || m.transmission > 0 || m.depthWrite === false || m.colorWrite === false);
const solidAll = m => { if (!Array.isArray(m)) return solid(m); for (const x of m) if (!solid(x)) return false; return true; }, anyDrawn = m => !m || (Array.isArray(m) ? m.some(x => x.visible !== false) : m.visible !== false);
const shapes = new WeakMap(); // geometry -> what is read of it: {version, min, max, half, center}, and once it hides something points and index
function shapeOf(g) {
  const p = g.attributes.position, index = g.index, version = versionOf(p); let s = shapes.get(g); if (s && s.position === p && s.version === version && s.count === p.count && s.from === index && s.indexVersion === (index?.version ?? 0)) return s;
  const v = new THREE.Vector3(), w = new THREE.Vector3(), min = new THREE.Vector3(Infinity, Infinity, Infinity), max = min.clone().negate();
  for (let i = 0; i < p.count; i++) { v.fromBufferAttribute(p, i); min.min(v); max.max(v); }
  for (const m of g.morphAttributes?.position ?? []) for (let i = 0; i < m.count; i++) { v.fromBufferAttribute(m, i); if (g.morphTargetsRelative) { w.fromBufferAttribute(p, i).add(v); min.min(w); max.max(w); } else { min.min(v); max.max(v); } }
  s = {position: p, version, count: p.count, from: index, indexVersion: index?.version ?? 0, points: null, index: null, min, max, half: min.distanceTo(max) / 2, center: min.clone().add(max).multiplyScalar(.5)}; shapes.set(g, s); return s;
}
// The triangles too: only what hides needs them, not what is looked for behind it.
function trianglesOf(g) {
  const s = shapeOf(g); if (s.points) return s; const p = g.attributes.position, points = new Float32Array(3 * p.count), v = new THREE.Vector3();
  for (let i = 0; i < p.count; i++) v.fromBufferAttribute(p, i).toArray(points, 3 * i); s.index = g.index ? g.index.array.slice(0, g.index.count) : null; s.points = points; return s;
}
const local = new THREE.Matrix4(), projection = new THREE.Matrix4(), instance = new THREE.Matrix4(), norms = new Float64Array(5);

export class Occlusion {
  /** @param options maxTriangles: of the shapes that hide, the ones largest on the screen first. camera: only its pictures (null: all). */
  constructor(scene, {maxTriangles = 20000, camera = null} = {}) {
    if (!scene?.isScene) throw Error('JS_OCCLUSION_SCENE: needs the THREE.Scene that is rendered');
    if (scene[KEY]) throw Error('JS_OCCLUSION_TWICE: this scene has an Occlusion already');
    this.scene = scene; this.maxTriangles = maxTriangles; this.camera = camera; this.enabled = true;
    this.depth = new DepthPicture(); this.version = ++pictures; this.early = 0; // ms spent for InstancedLod since the last picture
    this.hiders = []; this.seen = []; this.left = []; this.points = new Float64Array(0); this.candidates = [];
    /** Of the last picture: meshes tested, meshes left out, triangles that hide, ms (with the picture of depths, without the copies of InstancedLod). */
    this.stats = {tested: 0, hidden: 0, triangles: 0, ms: 0};
    // three.js calls onBeforeRender before it looks through the scene, and update of an LOD while it does: the last object of the scene
    // puts everything back, before shadows are drawn.
    let before = Object.getOwnPropertyDescriptor(scene, 'onBeforeRender')?.value ?? null;
    const mine = (renderer, s, view, target) => { (before ?? THREE.Object3D.prototype.onBeforeRender).call(scene, renderer, s, view, target); this._leave(view); };
    Object.defineProperty(scene, 'onBeforeRender', {configurable: true, enumerable: true, get: () => mine, set: f => { before = f; }});
    this._unhook = () => { delete scene.onBeforeRender; if (before) scene.onBeforeRender = before; };
    const last = this.last = new THREE.LOD(); last.name = 'engine-occlusion'; last.layers.mask = -1; last.raycast = () => {}; last.update = () => this._restore();
    scene.add(last); Object.defineProperty(scene, KEY, {value: this, configurable: true, enumerable: false});
  }
  /** What hides: a Mesh or InstancedMesh, or a simpler shape for it that lies inside it (geometry, in the space of the object). */
  add(object, {geometry = null} = {}) {
    if (object?.isTerrain) geometry ??= object.hider;
    if (!object?.isObject3D || !geometry && !object.isMesh) throw Error('JS_OCCLUSION_OBJECT: a Mesh or InstancedMesh, or any object with {geometry}');
    if (!geometry) {
      if (object.isSkinnedMesh || object.isBatchedMesh) throw Error('JS_OCCLUSION_OBJECT: a SkinnedMesh or BatchedMesh needs {geometry}');
      for (const m of [object.material].flat()) if (m.transparent || m.alphaTest > 0 || m.alphaHash || m.wireframe || m.transmission > 0 || m.depthWrite === false) throw Error('JS_OCCLUSION_SEE_THROUGH: the material lets the back show through; give {geometry} of what does not');
    }
    this.remove(object); this.hiders.push({object, geometry, shown: false, matrix: new Float64Array(16)}); this.version = ++pictures; this.known = null; return this;
  }
  remove(object) { const k = this.hiders.findIndex(h => h.object === object); if (k >= 0) { this.hiders.splice(k, 1); this.version = ++pictures; this.known = null; } return this; }

  /** Draws the shapes that hide for a camera, unless that is what the picture shows already. */
  look(camera) {
    projection.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse); const now = this.seen; let n = 0, same = this.known === true;
    const put = v => { if (now[n] !== v) { now[n] = v; same = false; } n++; };
    for (let k = 0; k < 16; k++) put(projection.elements[k]); put(camera.layers.mask); put(camera.coordinateSystem);
    for (const h of this.hiders) {
      const o = h.object; let shown = o.layers.test(camera.layers), top = o; for (let p = o; p; p = p.parent) { if (!p.visible) shown = false; top = p; } shown = shown && top === this.scene && (h.geometry ? !o.isMesh || anyDrawn(o.material) : solidAll(o.material)); h.shown = shown; put(shown); if (!shown) continue;
      o.updateWorldMatrix(true, false); const e = o.matrixWorld.elements, was = h.matrix; for (let k = 0; k < 16; k++) if (was[k] !== e[k]) { was[k] = e[k]; same = false; }
      const g = h.geometry ?? o.geometry; put(g.id); put(numberOf(g.attributes.position)); put(versionOf(g.attributes.position)); put(numberOf(g.index)); put(g.index?.version ?? 0); put(g.drawRange.start); put(g.drawRange.count);
      if (o.isInstancedMesh) { put(o.count); put(o.instanceMatrix.version); }
    }
    if (now.length !== n) { now.length = n; same = false; } if (same) return this; this.known = true; this.version = ++pictures;
    const depth = this.depth, all = this.candidates; let used = 0; depth.clear();
    const offer = (h, s, matrix, i) => { // how large it is on the screen
      const m = local.multiplyMatrices(projection, matrix).elements, c = s.center; DepthPicture.norms(m, norms);
      const x = m[0] * c.x + m[4] * c.y + m[8] * c.z + m[12], y = m[1] * c.x + m[5] * c.y + m[9] * c.z + m[13], w = m[3] * c.x + m[7] * c.y + m[11] * c.z + m[15], r = s.half, reach = w + norms[3] * r;
      if (reach <= 0 || x - norms[0] * r > reach || -x - norms[0] * r > reach || y - norms[1] * r > reach || -y - norms[1] * r > reach) return;
      const near = w - norms[3] * r, size = near > 0 ? Math.max(norms[0], norms[1]) * r / near : Infinity; if (size < .03) return; // under 4 pixels
      const e = all[used] ??= {}; e.h = h; e.s = s; e.i = i; e.size = size; used++;
    };
    for (const h of this.hiders) if (h.shown) {
      const o = h.object, s = trianglesOf(h.geometry ?? o.geometry);
      if (o.isInstancedMesh) for (let i = 0; i < o.count; i++) { o.getMatrixAt(i, instance); offer(h, s, instance.premultiply(o.matrixWorld), i); } else offer(h, s, o.matrixWorld, -1);
    }
    for (let i = used; i < all.length; i++) { const e = all[i]; e.size = -1; e.h = e.s = null; } all.sort((a, b) => b.size - a.size); if (all.length > 2 * used + 64) all.length = used;
    let room = this.maxTriangles, drawnFor = 0; const near = camera.coordinateSystem === THREE.WebGPUCoordinateSystem ? 0 : 1;
    for (let k = 0; k < used; k++) {
      const {h, s, i} = all[k], o = h.object, g = h.geometry ?? o.geometry, index = s.index, end = Math.min(index ? index.length : s.points.length / 3, g.drawRange.start + g.drawRange.count), cost = Math.max(0, end - g.drawRange.start) / 3;
      if (cost > room) continue;
      if (i >= 0) { o.getMatrixAt(i, instance); instance.premultiply(o.matrixWorld); } else instance.copy(o.matrixWorld);
      // Behind the large ones already drawn it would hide nothing more.
      if (k === FIRST) { depth.finish(); drawnFor = k; }
      const m = local.multiplyMatrices(projection, instance).elements; if (drawnFor && depth.box(m, s.min, s.max)) continue; room -= cost;
      const p = s.points, count = p.length / 3; if (this.points.length < 4 * count) this.points = new Float64Array(4 * count);
      const q = this.points; for (let a = 0; a < count; a++) { const x = p[3 * a], y = p[3 * a + 1], z = p[3 * a + 2]; for (let r = 0; r < 4; r++) q[4 * a + r] = m[r] * x + m[4 + r] * y + m[8 + r] * z + m[12 + r]; }
      // The faces that are drawn for sure; of a shape given for it, the front.
      const flip = instance.determinant() < 0 ? -1 : 1, drawn = h.geometry ? [THREE.FrontSide] : [o.material].flat().map(x => x.side); if (drawn.includes(THREE.FrontSide) && drawn.includes(THREE.BackSide)) continue;
      const sides = drawn.includes(THREE.FrontSide) ? flip : drawn.includes(THREE.BackSide) ? -flip : 0;
      for (let a = g.drawRange.start; a + 2 < end; a += 3) depth.triangle(q, 4 * (index ? index[a] : a), 4 * (index ? index[a + 1] : a + 1), 4 * (index ? index[a + 2] : a + 2), near, sides);
    }
    depth.finish(); return this;
  }
  /** Whether a box of the world (THREE.Box3) is hidden from a camera: for a game's own things. */
  hides(camera, box) { camera.updateWorldMatrix(true, false); this.look(camera); return this.depth.box(projection.elements, box.min, box.max); }

  _leave(camera) {
    this._restore(); const stats = this.stats; stats.tested = stats.hidden = 0; stats.triangles = 0; stats.ms = 0;
    if (!this.enabled || !this.hiders.length || camera.isArrayCamera || this.camera && this.camera !== camera || !camera.layers.mask) return;
    const start = performance.now(), scene = this.scene; if (scene.children.at(-1) !== this.last) { const c = scene.children, k = c.indexOf(this.last); if (k < 0) return; c.splice(k, 1); c.push(this.last); }
    this.look(camera); stats.triangles = this.depth.triangles; if (stats.triangles) this._walk(scene, camera); stats.ms = performance.now() - start + this.early; this.early = 0;
  }
  _walk(o, camera) {
    if (!o.visible) return;
    if (o.isMesh && o.frustumCulled && o.layers.test(camera.layers) && this._tests(o.material)) {
      this.stats.tested++; const m = local.multiplyMatrices(projection, o.matrixWorld).elements, g = o.geometry; let hidden = false;
      if (o.boundingSphere !== undefined) { if (o.boundingSphere === null) o.computeBoundingSphere(); const s = o.boundingSphere; hidden = this.depth.ball(m, DepthPicture.norms(m, norms), s.center.x, s.center.y, s.center.z, s.radius); }
      else if (g.attributes.position) {
        const s = shapeOf(g); if (!g.boundingSphere) g.computeBoundingSphere(); const b = g.boundingSphere;
        // A sphere the game made larger than the shape is room for a shader that moves the points.
        hidden = b.radius > s.half * 1.001 ? this.depth.ball(m, DepthPicture.norms(m, norms), b.center.x, b.center.y, b.center.z, b.radius) : this.depth.box(m, s.min, s.max);
      }
      if (hidden) { this.left.push(o, o.layers.mask); o.layers.mask = 0; this.stats.hidden++; }
    }
    for (const c of o.children) this._walk(c, camera);
  }
  _tests(material) { if (Array.isArray(material)) return material.every(m => this._tests(m)); return material.depthTest !== false && [THREE.LessEqualDepth, THREE.LessDepth, THREE.EqualDepth].includes(material.depthFunc); }
  _restore() { const l = this.left; for (let i = 0; i < l.length; i += 2) l[i].layers.mask = l[i + 1]; l.length = 0; }
  dispose() { this._restore(); this._unhook(); this.scene.remove(this.last); delete this.scene[KEY]; this.hiders.length = 0; }
}

// save.js: made by the game's code, not by a saved game.
Occlusion.prototype[Symbol.for('engine.part')] = true;
