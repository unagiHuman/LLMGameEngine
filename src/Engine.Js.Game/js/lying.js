// What lies on a Terrain (terrain.js, land.lay): grass gives way round it, and the ground beneath it is dark. Pages do not import this.
//
// One picture of the ground round the camera, WIDE metres on a side: how much grass is gone, how dark it is. It is written again when something was laid down or
// taken away, or when the camera has gone STEP metres, and only the grass and the ground of a land that has such things look at it. Docs: spec/js-terrain-v1.md.
import {Box3, DataTexture, LinearFilter, Matrix4, RGFormat, UnsignedByteType, Vector3, Vector4} from 'three';
import {clamp, fail, known, number, smooth} from './outdoor.js';

const N = 1024, WIDE = 48, STEP = 4, FAR = 20, SCALE = N / WIDE, LAY = {clear: .25, shadow: .7}; // FAR: up to here it is seen; WIDE / 2 - STEP / 2 reaches it in every direction
const _m = new Matrix4(), _b = new Box3(), _v = new Vector3(), _w = new Vector3();
/** For both shaders, behind ENGINE_LYING: x how much grass is gone, y how dark the ground is. p: x and z of the land, far: metres to the camera. */
export const LYING = `
#ifdef ENGINE_LYING
uniform sampler2D lying; uniform vec3 lyingAt; // the middle of the picture, 1 / its size
vec2 lyingHere(vec2 p, float far) { return far > ${FAR}. ? vec2(0.) : textureLod(lying, (p - lyingAt.xy) * lyingAt.z + .5, 0.).xy * (1. - smoothstep(${(FAR * .75).toFixed(1)}, ${FAR}., far)); }
#endif`;
export const lyingUniforms = () => ({lying: {value: null}, lyingAt: {value: new Vector3(0, 0, 1 / WIDE)}});

/** The box of an object in its own space: how long, wide and high it is however it lies. */
function boxOf(object) {
  object.updateWorldMatrix(true, true); const back = object.matrixWorld.clone().invert(), box = new Box3(); object.traverse(o => { if (!o.geometry || o.isSprite) return; o.geometry.boundingBox ?? o.geometry.computeBoundingBox(); box.union(_b.copy(o.geometry.boundingBox).applyMatrix4(_m.multiplyMatrices(back, o.matrixWorld))); }); return box;
}
export class Lying {
  constructor(land) { this.land = land; this.list = []; this.data = new Uint8Array(N * N * 2); const t = this.texture = new DataTexture(this.data, N, N, RGFormat, UnsignedByteType); t.magFilter = t.minFilter = LinearFilter; t.needsUpdate = true; this.middle = new Vector4(NaN); this.dirty = true; this.made = 0; land.uniforms.lying.value = t; }
  set(object, options) {
    if (!object?.isObject3D) fail('TERRAIN_OBJECT', 'lay(object, {clear, shadow}): an Object3D or a list of them'); const o = known(options, LAY, 'lay()'); number(o.clear, 'lay: clear', 0); number(o.shadow, 'lay: shadow', 0, 1);
    this.list = this.list.filter(l => l.object !== object); this.dirty = true; if (!o.clear && !o.shadow) return; const box = boxOf(object); if (box.isEmpty()) fail('TERRAIN_OBJECT', `lay(): '${object.name || object.type}' has no mesh`); this.list.push({object, ...o, box, seen: new Float32Array(17).fill(NaN), grass: null, dark: null});
  }
  /** Where it lies now: a rectangle on the ground along its longer side. What was picked up leaves no shadow, but the grass stays down where it lay. */
  _look(l) {
    const {object, seen, box} = l, land = this.land; let there = true, top = object; for (;;) { there &&= top.visible; if (!top.parent) break; top = top.parent; } if (there) { let t = land; while (t.parent) t = t.parent; there = t === top; } object.updateWorldMatrix(true, false); const e = object.matrixWorld.elements;
    let same = seen[16] === +there; for (let i = 0; same && i < 16; i++) same = seen[i] === Math.fround(e[i]); if (same && l.version === land.version) return; for (let i = 0; i < 16; i++) seen[i] = e[i]; seen[16] = +there; l.version = land.version; const before = l.dark; l.dark = null;
    if (there) {
      const m = land.matrixWorld.elements, mid = box.getCenter(_v).applyMatrix4(object.matrixWorld), half = box.getSize(_w).multiplyScalar(.5), a = [half.x, half.y, half.z].map((h, i) => [e[i * 4] * h, e[i * 4 + 1] * h, e[i * 4 + 2] * h]), x = mid.x - m[12], z = mid.z - m[14];
      let xx = 0, zz = 0, xz = 0; for (const [u, , w] of a) { xx += u * u; zz += w * w; xz += u * w; } const turn = .5 * Math.atan2(2 * xz, xx - zz), c = Math.cos(turn), s = Math.sin(turn), long = a.reduce((n, v) => n + Math.abs(v[0] * c + v[2] * s), 0), wide = a.reduce((n, v) => n + Math.abs(v[2] * c - v[0] * s), 0), low = mid.y - m[13] - a.reduce((n, v) => n + Math.abs(v[1]), 0);
      // on a slope the lowest corner is in the ground: what counts is the gap under the middle, less what the slope takes away along it
      const ground = land._height(x, z), lean = Math.max(...[[c * long, s * long], [-s * wide, c * wide]].map(([p, q]) => Math.abs(land._height(x + p, z + q) - land._height(x - p, z - q)) / 2)), near = Math.abs(x) <= land.half && Math.abs(z) <= land.half ? 1 - smooth(.04, .22, low - ground - lean) : 0, below = ground - low > 2 * Math.max(long, wide) + lean;
      if (near > 0 && !below) { l.dark = {x, z, c, s, long, wide, much: l.shadow * near, soft: clamp(.5 * Math.min(long, wide) + .1, .12, .5)}; if (near > .8) l.grass = l.dark; }
    }
    if (l.dark || before) this.dirty = true; // carried about it changes nothing
  }
  _stamp(r, channel, more, soft, much) {
    const X = r.x - this.middle.x, Z = r.z - this.middle.y, a = r.long + more, b = r.wide + more, reach = Math.hypot(a, b) + soft, f = v => clamp(Math.floor((v + WIDE / 2) * SCALE), 1, N - 2), round = Math.min(a, b) * .6, d = this.data; if (Math.abs(X) - reach > WIDE / 2 || Math.abs(Z) - reach > WIDE / 2) return;
    for (let j = f(Z - reach), j1 = f(Z + reach); j <= j1; j++) for (let i = f(X - reach), i1 = f(X + reach); i <= i1; i++) { const u = (i + .5) / SCALE - WIDE / 2 - X, v = (j + .5) / SCALE - WIDE / 2 - Z, p = Math.abs(u * r.c + v * r.s) - a + round, q = Math.abs(v * r.c - u * r.s) - b + round, away = Math.hypot(Math.max(p, 0), Math.max(q, 0)) + Math.min(Math.max(p, q), 0) - round; if (away >= soft) continue; const k = 2 * (j * N + i) + channel, w = 1 - smooth(-.5 * soft, soft, away); d[k] = 255 - (255 - d[k]) * (1 - much * w); }
  }
  /** Every frame, from Terrain.update; eye: the camera in the space of the land. */
  update(eye) {
    for (const l of this.list) this._look(l); const x = Math.round(eye.x / STEP) * STEP, z = Math.round(eye.z / STEP) * STEP; if (!this.dirty && x === this.middle.x && z === this.middle.y) return; this.dirty = false; this.middle.set(x, z, 0, 0); this.land.uniforms.lyingAt.value.set(x, z, 1 / WIDE);
    this.data.fill(0); for (const l of this.list) { if (l.grass && l.clear) this._stamp(l.grass, 0, l.clear * .6, l.clear * .6, 1); if (l.dark && l.shadow) this._stamp(l.dark, 1, 0, l.dark.soft, l.dark.much); } this.texture.needsUpdate = true; this.made++;
  }
  dispose() { this.texture.dispose(); }
}
