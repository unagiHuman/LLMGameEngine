// The trail of a sword or a bullet, what is seen where something hits, the marks that stay, the shaking of the camera.
//
//   import {Trail, Impacts, Shake} from '../js/engine/impact.js';
//   const slash = new Trail(sword, {from: [0, .2, 0], to: [0, 1.1, 0]}); scene.add(slash);      // two points of the sword; slash.playing = false between the blows
//   const tail = new Trail(bullet, {width: .05}); scene.add(tail);                              // one point: a line behind it
//   const impacts = new Impacts({ground: 0, shake: new Shake(camera)}); scene.add(impacts); wall.userData.surface = 'metal';
//   const hit = raycaster.intersectObject(level)[0]; if (hit) impacts.strike(hit);              // or impacts.strike({point, normal}, 'explosion', {power: 2})
//   each frame, after everything has moved: slash.update(seconds); tail.update(seconds); impacts.update(seconds, camera);
//
// Plain three.js: the same in a browser. Docs: spec/js-impact-v1.md.
import {AddEquation, BufferAttribute, BufferGeometry, Color, CustomBlending, DoubleSide, DstColorFactor, DynamicDrawUsage, Group, InterleavedBuffer, InterleavedBufferAttribute, Matrix3, Matrix4, Mesh, OneFactor, OneMinusSrcAlphaFactor, PointLight, ShaderMaterial, Sphere, SrcColorFactor, UniformsLib, UniformsUtils, Vector3} from 'three';
import {Particles, looks} from './particles.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity) => typeof v === 'number' && !Number.isNaN(v) && v >= least ? v : fail('IMPACT_NUMBER', `${what} is ${v}${typeof v === 'number' && v < least ? `, less than ${least}` : ', not a number'}`);
const vector = (v, what) => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite) ? new Vector3().fromArray(v) : v?.isVector3 ? v.clone() : v && [v.x, v.y, v.z].every(Number.isFinite) ? new Vector3(v.x, v.y, v.z) : fail('IMPACT_VECTOR', `${what} needs [x, y, z] or a Vector3`);
const known = (options, all, who) => { for (const k in options) if (!Object.hasOwn(all, k)) fail('IMPACT_SETTING', `${who} has no '${k}'. It has ${Object.keys(all).join(', ')}`); return {...all, ...options}; };
const seconds_ = v => Number.isFinite(v) && v >= 0 ? v : fail('IMPACT_NUMBER', `update() needs the seconds since the last frame, not ${v}`);
const part = mesh => { mesh.frustumCulled = mesh.castShadow = mesh.receiveShadow = false; Object.assign(mesh.userData, {sight: false, navigation: false}); };

const STOPS = 16;
/** One value, or several evenly over the life, as STOPS values. */
function over(stops, what, read, mix) {
  const list = (Array.isArray(stops) ? stops : [stops]).map(read); if (!list.length) fail('IMPACT_SETTING', `${what} is empty`);
  return Array.from({length: STOPS}, (_, i) => { const at = i / (STOPS - 1) * (list.length - 1), n = Math.min(Math.floor(at), list.length - 1), next = list[Math.min(n + 1, list.length - 1)]; return mix(list[n], next, at - n); });
}
const lerp = (a, b, k) => a + (b - a) * k;

const NOISE = `
float chance(vec2 p) { p = fract(p * vec2(.1031, .1030)); p += dot(p, p.yx + 33.33); return fract((p.x + p.y) * p.x); }
float noise(vec2 p) { vec2 i = floor(p), f = fract(p); f = f * f * (3. - 2. * f); return mix(mix(chance(i), chance(i + vec2(1., 0.)), f.x), mix(chance(i + vec2(0., 1.)), chance(i + 1.), f.x), f.y); }`;
const FOG = `
uniform vec3 fogColor; uniform float fogNear, fogFar, fogDensity;
float hazeAt(float far) {
#ifndef USE_FOG
  return 0.;
#elif defined(FOG_EXP2)
  return 1. - exp(-fogDensity * fogDensity * far * far);
#else
  return smoothstep(fogNear, fogFar, far);
#endif
}`;
/** color and its alpha to the screen: glow 1 adds light, 0 covers. */
const SHOW = `
  gl_FragColor = vec4(mix(color.rgb * brightness, fogColor * (1. - glow), hazeAt(vFar)), color.a);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  gl_FragColor = vec4(gl_FragColor.rgb * gl_FragColor.a, gl_FragColor.a * (1. - glow));`;
const LIGHT = {transparent: true, depthWrite: false, side: DoubleSide, forceSinglePass: true, fog: true, premultipliedAlpha: true, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneMinusSrcAlphaFactor};

// ================================================================ Trail
const TRAIL = {from: null, to: null, width: undefined, life: .2, color: ['#ffffff', '#a8d0ff', '#4080ff'], opacity: [.9, .5, 0], brightness: 1.4, glow: 1, map: null, playing: true};
const ROW = 8, SECTION = 16, FINEST = 10; // a row: when, one end, the other end, its piece. A section: two corners of place 3, side 1, way 3, age 1

const TRAIL_VERTEX = `
#include <common>
#include <logdepthbuf_pars_vertex>
attribute vec4 a, b; uniform vec4 shades[${STOPS}]; uniform float widths[${STOPS}];
varying vec4 vColor; varying vec2 vAt; varying float vFar;
void main() {
  float at = clamp(b.w, 0., 1.) * ${(STOPS - 1).toFixed(1)}; int i = int(min(at, ${(STOPS - 2).toFixed(1)})); float part = at - float(i); vColor = mix(shades[i], shades[i + 1], part); vColor.a *= length(b.xyz); vec3 place = a.xyz; // the way is as long as it is to be seen: a piece fades in
#ifdef LINE
  vec3 eye = projectionMatrix[2][3] == 0. ? vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]) : cameraPosition - place, across = cross(b.xyz, eye); float l = length(across); if (l > 1e-9) place += across / l * (a.w - .5) * mix(widths[i], widths[i + 1], part);
#endif
  vec4 view = viewMatrix * vec4(place, 1.); gl_Position = projectionMatrix * view; vAt = vec2(b.w, a.w); vFar = -view.z;
  #include <logdepthbuf_vertex>
}`;
const TRAIL_FRAGMENT = `
#include <common>
#include <logdepthbuf_pars_fragment>
uniform float brightness, glow; uniform sampler2D map; varying vec4 vColor; varying vec2 vAt; varying float vFar;
${NOISE}${FOG}
void main() {
  #include <logdepthbuf_fragment>
  if (vAt.x > 1.) discard; vec4 color = vColor; float s = vAt.y;
#ifdef PICTURE
  color *= texture2D(map, vec2(1. - vAt.x, s));
#elif defined(LINE)
  float p = 2. * s - 1.; p = 1. - p * p; color.a *= p * p;
#else
  color.a *= s * s * smoothstep(1., .97, s) * (.55 + .45 * noise(vec2(s * 23., 3.))) + .5 * smoothstep(.86, .95, s) * smoothstep(1., .97, s); // the point is the fastest: brightest there, streaks along the way
#endif
  if (color.a < .002) discard; ${SHOW}
}`;

const _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _m = new Matrix4(), _n = new Matrix3(), _up = new Vector3(0, 1, 0);

export class Trail extends Mesh {
  /**
   * @param target the thing that moves: any Object3D, also a bone.
   * @param options from and to: two points in the space of the target, as the foot and the point of a blade. Or width (m; several: over the life) for a line behind one point (from, or its origin).
   */
  constructor(target, options = {}) {
    if (!target?.isObject3D) fail('TRAIL_TARGET', 'new Trail(target, options): target is the Object3D that moves'); const o = known(options, TRAIL, 'Trail'), blade = o.to !== null; if (blade && o.width !== undefined) fail('IMPACT_SETTING', 'Trail: either to (as wide as from here to there) or width (a line)');
    super(new BufferGeometry()); this.type = 'Trail'; part(this); this.target = target; this.from = o.from ? vector(o.from, 'from') : new Vector3(); this.to = blade ? vector(o.to, 'to') : null; this.life = number(o.life, 'life', .001); if (this.life > 60) fail('IMPACT_NUMBER', 'life is at most 60 s');
    /** false: nothing new; what there is fades. True again begins a new piece. */
    this.playing = o.playing; this.time = 0; this._rows = new Float64Array(32 * ROW); this._count = 0; this._piece = 0; this._open = false; this._ending = false; this._sections = 0;
    if (o.map && !o.map.isTexture) fail('IMPACT_SETTING', 'map needs a Texture'); const colors = over(o.color, 'color', c => new Color(c), (a, b, k) => a.clone().lerp(b, k)), alphas = over(o.opacity, 'opacity', v => number(v, 'opacity', 0), lerp);
    this.material = new ShaderMaterial({...LIGHT, defines: {...(blade ? {} : {LINE: 1}), ...(o.map ? {PICTURE: 1} : {})}, vertexShader: TRAIL_VERTEX, fragmentShader: TRAIL_FRAGMENT, uniforms: {...UniformsUtils.clone(UniformsLib.fog), shades: {value: colors.flatMap((c, i) => [c.r, c.g, c.b, alphas[i]])}, widths: {value: over(o.width ?? [.05, 0], 'width', v => number(v, 'width', 0), lerp)}, brightness: {value: number(o.brightness, 'brightness', 0)}, glow: {value: number(o.glow, 'glow', 0)}, map: {value: o.map}}});
    this._room(32);
  }
  raycast() { }
  /** Whether anything of it is still to be seen. */
  get alive() { return this._count > 0; }
  /** The target jumped to another place: no line from there to here. */
  cut() { this._open = false; return this; }
  /** No more of it: what there is fades, then it takes itself out of the scene and frees its memory. */
  end() { this.playing = false; this._ending = true; return this; }
  clear() { this._count = 0; this._open = false; this.geometry.setDrawRange(0, 0); return this; }
  dispose() { this.geometry.dispose(); this.material.dispose(); }

  /** After the target has moved. */
  update(seconds) {
    this.time += seconds_(seconds); if (this._ending && !this._count) { if (this.parent) { this.removeFromParent(); this.dispose(); } return this; }
    if (this.time > 3600) { for (let i = 0; i < this._count; i++) this._rows[i * ROW] -= this.time; this.time = 0; }
    if (this.playing && this._there()) this._add(); else this._open = false; let old = 0; while (old < this._count && this._gone(old)) old++; if (old) { this._rows.copyWithin(0, old * ROW, this._count * ROW); this._count -= old; } this._build(); return this;
  }
  /** A target that is hidden or not in the scene leaves nothing: bullets that are used again need no more than visible = false. */
  _there() { let o = this.target; for (; ; o = o.parent) { if (!o.visible) return false; if (!o.parent) break; } let mine = this; while (mine.parent) mine = mine.parent; return mine === o; }
  _gone(i) { const r = this._rows, old = k => this.time - r[k * ROW] >= this.life; return old(i) && (i + 1 >= this._count || r[(i + 1) * ROW + 7] !== r[i * ROW + 7] || old(i + 1)); }
  _add() {
    const step = Math.max(1 / 125, this.life / 240), n = this._count, r = this._rows; if (!this._open) this._piece++; const fresh = !this._open; this._open = true;
    // The newest row goes with the target; it stays where it is once it is far enough from the one before.
    let i = n; if (!fresh && n >= 2 && r[(n - 2) * ROW + 7] === this._piece && r[(n - 1) * ROW] - r[(n - 2) * ROW] < step - 1e-6) i = n - 1;
    if ((i + 1) * ROW > r.length) { this._rows = new Float64Array(r.length * 2); this._rows.set(r); } const w = this.target; w.updateWorldMatrix(true, false); _a.copy(this.from).applyMatrix4(w.matrixWorld); _b.copy(this.to ?? this.from).applyMatrix4(w.matrixWorld);
    const q = this._rows, o = i * ROW; q[o] = this.time; q[o + 1] = _a.x; q[o + 2] = _a.y; q[o + 3] = _a.z; q[o + 4] = _b.x; q[o + 5] = _b.y; q[o + 6] = _b.z; q[o + 7] = this._piece; this._count = i + 1;
  }
  _room(sections) {
    this._size = sections; this.geometry.dispose(); const g = this.geometry = new BufferGeometry(); g.boundingSphere = new Sphere(new Vector3(), Infinity); const b = this._buffer = new InterleavedBuffer(new Float32Array(sections * SECTION), 8); b.setUsage(DynamicDrawUsage); g.setAttribute('a', new InterleavedBufferAttribute(b, 4, 0)); g.setAttribute('b', new InterleavedBufferAttribute(b, 4, 4)); g.setAttribute('position', new InterleavedBufferAttribute(b, 3, 0));
    const index = new (sections * 2 > 65535 ? Uint32Array : Uint16Array)(6 * (sections - 1)); for (let i = 0; i < sections - 1; i++) index.set([2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 2, 2 * i + 1, 2 * i + 3], 6 * i); g.setIndex(new BufferAttribute(index, 1)); g.setDrawRange(0, 0);
  }
  /** How fast the place k (1: one end, 4: the other) goes at the row i, from its neighbours in the same piece; at the ends as a curve that goes on bending. */
  _way(i, k, out) {
    const r = this._rows, same = j => j >= 0 && j < this._count && r[j * ROW + 7] === r[i * ROW + 7], slope = (p, q, v) => { const t = Math.max(r[q * ROW] - r[p * ROW], 1e-6), x = p * ROW + k, y = q * ROW + k; return v.set((r[y] - r[x]) / t, (r[y + 1] - r[x + 1]) / t, (r[y + 2] - r[x + 2]) / t); }, before = same(i - 1), after = same(i + 1);
    if (before && after) { const s = r[i * ROW] - r[(i - 1) * ROW], t = r[(i + 1) * ROW] - r[i * ROW]; slope(i - 1, i, out); return out.multiplyScalar(t).addScaledVector(slope(i, i + 1, _d), s).divideScalar(Math.max(s + t, 1e-6)); }
    if (!before && !after) return out.set(0, 0, 0); const near = before ? i - 1 : i, far = before ? i - 2 : i + 1; slope(near, near + 1, out); if (!same(before ? i - 2 : i + 2)) return out;
    const s = r[(near + 1) * ROW] - r[near * ROW], t = r[(far + 1) * ROW] - r[far * ROW]; slope(far, far + 1, _d); return out.addScaledVector(_d.sub(out).multiplyScalar(-1), s / Math.max(s + t, 1e-6));
  }
  /** Curves through the rows: a blade that turns by 40 degrees within a frame still draws an arc. */
  _build() {
    const r = this._rows, n = this._count, life = this.life; let at = 0, began = 0; if (this._size < (n + 1) * (FINEST + 2)) this._room(Math.max(this._size * 2, (n + 1) * (FINEST + 2))); const d = this._buffer.array;
    const put = (p, q, v, age, shown) => { if (v.lengthSq() < 1e-12) v.copy(_up); v.setLength(Math.max(shown, 1e-3)); d[at] = p.x; d[at + 1] = p.y; d[at + 2] = p.z; d[at + 3] = 0; d[at + 8] = q.x; d[at + 9] = q.y; d[at + 10] = q.z; d[at + 11] = 1; d[at + 4] = d[at + 12] = v.x; d[at + 5] = d[at + 13] = v.y; d[at + 6] = d[at + 14] = v.z; d[at + 7] = d[at + 15] = age; at += SECTION; };
    const again = age => { if (!at) return; d.copyWithin(at, at - SECTION, at); d[at + 7] = d[at + 15] = age; at += SECTION; }, blade = this.to !== null, p0 = T[0], p1 = T[1], v0 = T[2], v1 = T[3], q0 = T[4], q1 = T[5], w0 = T[6], w1 = T[7], p = T[8], q = T[9], v = T[10];
    for (let i = 0; i + 1 < n; i++) {
      const o = i * ROW, e = o + ROW; if (r[o + 7] !== r[e + 7]) continue; const long = r[e] - r[o], first = i === 0 || r[o - 1] !== r[o + 7]; if (first) began = r[o]; p0.fromArray(r, o + 1); p1.fromArray(r, e + 1); this._way(i, 1, v0); this._way(i + 1, 1, v1); if (blade) { q0.fromArray(r, o + 4); q1.fromArray(r, e + 4); this._way(i, 4, w0); this._way(i + 1, 4, w1); }
      const bend = Math.max(v0.lengthSq() && v1.lengthSq() ? v0.angleTo(v1) : 0, blade && w0.lengthSq() && w1.lengthSq() ? w0.angleTo(w1) : 0), parts = Math.min(FINEST, Math.max(1, Math.ceil(bend / .07)));
      for (let k = first ? 0 : 1; k <= parts; k++) {
        const s = k / parts; curveAt(p0, v0, p1, v1, long, s, p, v); if (blade) curveAt(q0, w0, q1, w1, long, s, q, _c); else q.copy(p); const age = (this.time - r[o] - long * s) / life, x = Math.min(1, (r[o] + long * s - began) / (.3 * life)), shown = x * x * (3 - 2 * x);
        if (first && k === 0 && at) { again(2); put(p, q, v, 2, shown); } put(p, q, v, age, shown); // between two pieces nothing is drawn: too old
      }
    }
    const sections = at / SECTION; this.geometry.setDrawRange(0, sections > 1 ? 6 * (sections - 1) : 0); this._sections = sections; if (sections > 1) { const b = this._buffer; b.clearUpdateRanges(); b.addUpdateRange(0, at); b.needsUpdate = true; }
  }
}
const T = Array.from({length: 11}, () => new Vector3());
/** Hermite: the place and the way at s (0..1) between two rows. */
function curveAt(p0, v0, p1, v1, long, s, p, v) {
  const s2 = s * s, s3 = s2 * s; p.copy(p0).multiplyScalar(2 * s3 - 3 * s2 + 1).addScaledVector(v0, (s3 - 2 * s2 + s) * long).addScaledVector(p1, 3 * s2 - 2 * s3).addScaledVector(v1, (s3 - s2) * long);
  v.copy(p1).sub(p0).multiplyScalar(6 * (s - s2)).addScaledVector(v0, (3 * s2 - 4 * s + 1) * long).addScaledVector(v1, (3 * s2 - 2 * s) * long);
}

// ================================================================ Marks
const MARKS = {shape: 'hole', size: .1, life: Infinity, color: '#1a1714', opacity: 1, brightness: 1, glow: 0, map: null, vary: .25, max: 200};
const SHAPES = ['hole', 'dent', 'scorch', 'splat', 'cut', 'ring'], FADE = 1, CORNER = 16, TRIANGLE = 3 * CORNER, DEEP = .35; // a corner: place 3, when 1, on the mark 2 (-1..1), life 1, chance 1, normal 3, how large at first 1, tint 3, how large at the end 1

const MARK_VERTEX = `
#include <common>
#include <logdepthbuf_pars_vertex>
attribute vec4 a, b, c, d; uniform float now, still; varying vec2 vAt; varying vec4 vColor; varying float vFar, vChance, vAge;
void main() {
  float age = now - a.w, t = clamp(age / b.z, 0., 1.), grow = 1. - (1. - t) * (1. - t) * (1. - t); vAge = t; vChance = b.w; vAt = b.xy / max(mix(c.w, d.w, grow), 1e-3);
  vColor = vec4(d.rgb, still > .5 ? 1. - smoothstep(b.z - ${FADE.toFixed(1)}, b.z, age) : (1. - t) * (1. - t));
  vec4 view = viewMatrix * vec4(a.xyz + c.xyz * (.001 + .001 * b.w + .0006 * length(cameraPosition - a.xyz)), 1.); vFar = -view.z; gl_Position = projectionMatrix * view; if (age >= b.z) gl_Position = vec4(2., 2., 2., 1.);
  #include <logdepthbuf_vertex>
}`;
const MARK_FRAGMENT = `
#include <common>
#include <logdepthbuf_pars_fragment>
uniform float opacity, brightness, glow; uniform sampler2D map; varying vec2 vAt; varying vec4 vColor; varying float vFar, vChance, vAge;
${NOISE}${FOG}
void main() {
  #include <logdepthbuf_fragment>
  vec2 p = vAt; float r = length(p), turn = atan(p.y, p.x), seed = vChance * 71., lighter = 0.; vec4 color = vec4(vColor.rgb, vColor.a * opacity); if (r >= 1.) discard;
#ifdef PICTURE
  color *= texture2D(map, p * .5 + .5);
#elif SHAPE == 0
  float torn = noise(vec2(cos(turn), sin(turn)) * 2.6 + seed), hole = 1. - smoothstep(.16, .27, r + (torn - .5) * .16), chip = 1. - smoothstep(.0, .12, r - .34 - .42 * torn), crack = smoothstep(.93, 1., 1. - abs(noise(vec2(cos(turn), sin(turn)) * 4.3 + seed + r * .6) - .5) * 2.) * (1. - smoothstep(.45, .98, r)); color.a *= max(max(hole, .8 * crack), .34 * chip * (.5 + .5 * noise(p * 9. + seed))); lighter = chip * (1. - hole) * (1. - crack);
#elif SHAPE == 1
  float bowl = 1. - smoothstep(.2, .42, r), rim = smoothstep(.3, .46, r) * (1. - smoothstep(.46, .66, r)); lighter = rim * (.35 + .65 * smoothstep(-.4, .6, p.y)); color.a *= max(bowl * (.55 + .45 * smoothstep(.3, -.3, p.y)), .75 * rim);
#elif SHAPE == 2
  float n = noise(p * 2.6 + seed) * .6 + noise(p * 7. + seed) * .4, rays = noise(vec2(cos(turn), sin(turn)) * 5. + seed); color.a *= smoothstep(0., .6, (1. - r) * (.55 + .5 * n + .5 * rays));
#elif SHAPE == 3
  vec2 q = p * 3.2 + seed; float drops = noise(q * 1.9) * .6 + noise(q * 4.) * .4; color.a *= smoothstep(.46, .54, (1. - r) * 1.15 + (drops - .5) * 1.1 - .12);
#elif SHAPE == 4
  float w = .11 * (1. - p.y * p.y) * (.75 + .5 * noise(vec2(p.y * 6., seed))); color.a *= 1. - smoothstep(w * .45, w, abs(p.x)); lighter = smoothstep(w * .35, w * .9, p.x);
#else
  float inner = mix(.25, .8, vAge); color.a *= smoothstep(inner, .93, r) * smoothstep(1., .95, r) * (.75 + .25 * noise(vec2(cos(turn), sin(turn)) * 6. + seed));
#endif
  if (color.a < .004) discard;
#ifdef DARKEN
  // Twice what is there times this: a half leaves it as it is. So a mark lies in the light and the shadow of its wall.
  gl_FragColor = vec4(mix(vec3(.5), mix(sRGBTransferOETF(vec4(color.rgb, 1.)).rgb * .5, vec3(.68), lighter), min(1., color.a) * (1. - hazeAt(vFar))), 1.);
#else
${SHOW}
#endif
}`;

export class Marks extends Mesh {
  /** What stays on a wall: holes, dents, scorches, splashes, cuts; or a map of your own. They lie on the triangles of what was hit, round a post too, and go with it. More than max: the oldest fade away. */
  constructor(options = {}) {
    const o = known(options, MARKS, 'Marks'); super(new BufferGeometry()); this.type = 'Marks'; part(this); this.renderOrder = -1; if (!SHAPES.includes(o.shape)) fail('IMPACT_SETTING', `Marks: shape is one of ${SHAPES.join(', ')}, or give a map`); if (o.map && !o.map.isTexture) fail('IMPACT_SETTING', 'map needs a Texture');
    this.size = (Array.isArray(o.size) ? o.size : [o.size, o.size]).map(v => number(v, 'size', 0)); if (this.size.length !== 2) fail('IMPACT_NUMBER', 'Marks: size is one number, or [at first, at the end]'); this.life = number(o.life, 'life', .001); this.color = new Color(o.color); this.vary = number(o.vary, 'vary', 0); this.max = Math.floor(number(o.max, 'max', 1));
    this.time = 0; this._marks = []; this._free = []; this._used = 0; this._random = 1; this._low = Infinity; this._high = -1; this._grow(64);
    const dark = !(o.glow > 0); this.material = new ShaderMaterial({...LIGHT, ...(dark ? {blendSrc: DstColorFactor, blendDst: SrcColorFactor, toneMapped: false} : {}), polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2, defines: {SHAPE: SHAPES.indexOf(o.shape), ...(dark ? {DARKEN: 1} : {}), ...(o.map ? {PICTURE: 1} : {})}, vertexShader: MARK_VERTEX, fragmentShader: MARK_FRAGMENT,
      uniforms: {...UniformsUtils.clone(UniformsLib.fog), now: {value: 0}, still: {value: this.size[0] === this.size[1] ? 1 : 0}, opacity: {value: number(o.opacity, 'opacity', 0)}, brightness: {value: number(o.brightness, 'brightness', 0)}, glow: {value: number(o.glow, 'glow', 0)}, map: {value: o.map}}});
  }
  raycast() { }
  get alive() { return this._marks.length; }
  _chance() { this._random = this._random * 16807 % 2147483647; return this._random / 2147483647; }
  /** hit: what a Raycaster gives, or {point, normal, object}. more: size (times), color, along (a direction in the world: that of a cut). */
  add(hit, more = {}) {
    known(more, {size: 1, color: null, along: null}, 'add()'); const {point, normal, object, instance, skin} = placeOf(hit); if (!normal) fail('IMPACT_HIT', 'a mark needs a normal: that of a Raycaster hit, or {point, normal}'); if (this._marks.length >= this.max) this._drop(0); if (this._marks.filter(m => !m.leaves).length >= Math.max(1, Math.floor(this.max * .9))) this._retire();
    const along = more.along ? vector(more.along, 'along') : new Vector3(this._chance() - .5, this._chance() - .5, this._chance() - .5); along.addScaledVector(normal, -along.dot(normal)); if (along.lengthSq() < 1e-8) along.set(1, 0, 0).addScaledVector(normal, -normal.x); if (along.lengthSq() < 1e-8) along.set(0, 1, 0); along.normalize();
    const color = more.color ? new Color(more.color) : this.color, most = Math.max(...this.size, 1e-6), whole = most * number(more.size ?? 1, 'size', 0) * (1 + this.vary * (2 * this._chance() - 1)), right = new Vector3().crossVectors(along, normal); if (!(whole > 0)) return this;
    // The mark's own space: x and y -1..1 on it, z along the normal.
    const box = new Matrix4().makeBasis(right, along, normal).scale(_a.setScalar(whole / 2)).setPosition(point), back = box.clone().invert(), pieces = [], mark = {born: this.time, life: Math.min(this.life, 1e9), chance: this._chance(), color, sizes: this.size.map(s => s / most), pieces};
    const piece = (corners, on, at) => { if (corners.length) pieces.push({corners, on, instance: at, was: on ? matrixOf(on, at).clone() : null, back: on ? matrixOf(on, at).clone().invert() : null, root: on && rootOf(on), normal, slots: null}); };
    if (object && this.size[0] === this.size[1]) {
      const found = {area: 0}; if (skin) piece(cutSkin(skin, back, box, found), object, undefined); else if (object.isMesh && !object.isBatchedMesh) {
        piece(cutMesh(object, instance, back, box, found), object, instance);
        if (found.area < 3.96) for (const near of object.parent?.children ?? [object]) { // over its edge: the next tile of the floor, the next stone of the wall
          if (!near.isMesh || near.isSkinnedMesh || near.isBatchedMesh || !near.visible || near.userData.sight === false || near.material?.transparent || !near.geometry.attributes.position) continue; const n = near.isInstancedMesh ? near.count : 1; near.geometry.boundingSphere ?? near.geometry.computeBoundingSphere();
          for (let i = 0; i < n; i++) { const at = near.isInstancedMesh ? i : undefined; if (near === object && at === instance) continue; const m = matrixOf(near, at); _a.copy(near.geometry.boundingSphere.center).applyMatrix4(m); if (_a.distanceTo(point) > near.geometry.boundingSphere.radius * m.getMaxScaleOnAxis() + whole * .75) continue; piece(cutMesh(near, at, back, box, found), near, at); }
        }
      }
    }
    if (!pieces.length) piece([-1, -1, 1, -1, 1, 1, -1, -1, 1, 1, -1, 1].flatMap((v, i, all) => i % 2 ? [] : [..._a.set(v, all[i + 1], 0).applyMatrix4(box), v, all[i + 1]]), object, instance);
    for (const p of pieces) this._place(mark, p, true); this._marks.push(mark); this._send(); return this;
  }
  /** Writes the corners of a piece (in the world: x, y, z, and where on the mark) where its triangles have their room. */
  _place(mark, p, fresh) {
    const n = p.corners.length / 15; if (fresh) { p.slots = []; for (let i = 0; i < n; i++) { if (!this._free.length && this._used === this._room) this._grow(this._room * 2); p.slots.push(this._free.pop() ?? this._used++); } }
    const d = this._data, m = fresh ? null : _p.multiplyMatrices(p.was, p.back); if (m) _b.copy(p.normal).transformDirection(m); else _b.copy(p.normal);
    for (let i = 0; i < n; i++) { const slot = p.slots[i]; this._low = Math.min(this._low, slot); this._high = Math.max(this._high, slot); for (let k = 0; k < 3; k++) { const f = (i * 3 + k) * 5, o = slot * TRIANGLE + k * CORNER; _a.fromArray(p.corners, f); if (m) _a.applyMatrix4(m); _a.toArray(d, o); _b.toArray(d, o + 8); if (fresh) { d[o + 3] = mark.born; d[o + 4] = p.corners[f + 3]; d[o + 5] = p.corners[f + 4]; d[o + 6] = mark.life; d[o + 7] = mark.chance; d[o + 11] = mark.sizes[0]; mark.color.toArray(d, o + 12); d[o + 15] = mark.sizes[1]; } } }
  }
  /** Puts a number of each corner of a mark anew. */
  _tell(mark, field, v) { for (const p of mark.pieces) for (const slot of p.slots) { for (let k = 0; k < 3; k++) this._data[slot * TRIANGLE + k * CORNER + field] = v; this._low = Math.min(this._low, slot); this._high = Math.max(this._high, slot); } }
  clear() { while (this._marks.length) this._drop(this._marks.length - 1); this._send(); return this; }
  dispose() { this.geometry.dispose(); this.material.dispose(); }
  _drop(at) { const [mark] = this._marks.splice(at, 1); for (const p of mark.pieces) this._leave(p); }
  _leave(p) { for (const slot of p.slots) { this._data.fill(0, slot * TRIANGLE, (slot + 1) * TRIANGLE); this._free.push(slot); this._low = Math.min(this._low, slot); this._high = Math.max(this._high, slot); } }
  /** The oldest that is not on its way out yet fades within FADE seconds. */
  _retire() { for (const mark of this._marks) if (!mark.leaves) { mark.leaves = true; const end = this.time - mark.born + FADE; if (mark.life > end) { mark.life = end; this._tell(mark, 6, end); } return; } }
  update(seconds) {
    this.time += seconds_(seconds); if (this.time > 3600) { for (const mark of this._marks) { mark.born -= this.time; this._tell(mark, 3, mark.born); } this.time = 0; }
    for (let n = 0; n < this._marks.length; n++) {
      const mark = this._marks[n]; if (this.time - mark.born >= mark.life) { this._drop(n--); continue; }
      for (let i = 0; i < mark.pieces.length; i++) { const p = mark.pieces[i]; if (!p.on) continue; if (rootOf(p.on) !== p.root) { this._leave(p); mark.pieces.splice(i--, 1); continue; } const m = matrixOf(p.on, p.instance); if (m.equals(p.was)) continue; p.was.copy(m); this._place(mark, p, false); }
      if (!mark.pieces.length) this._drop(n--);
    }
    this._send(); return this;
  }
  _grow(room) {
    const data = new Float32Array(room * TRIANGLE); if (this._data) data.set(this._data); this._data = data; this._room = room; this.geometry.dispose(); const g = this.geometry = new BufferGeometry(); g.boundingSphere = new Sphere(new Vector3(), Infinity); const b = this._buffer = new InterleavedBuffer(data, CORNER); b.setUsage(DynamicDrawUsage); ['a', 'b', 'c', 'd'].forEach((name, i) => g.setAttribute(name, new InterleavedBufferAttribute(b, 4, 4 * i))); g.setAttribute('position', new InterleavedBufferAttribute(b, 3, 0)); g.setDrawRange(0, 0);
  }
  _send() {
    this.material.uniforms.now.value = this.time; if (!this._marks.length) { this._used = 0; this._free.length = 0; } this.geometry.setDrawRange(0, 3 * this._used); const b = this._buffer, high = Math.min(this._high, this._used - 1); if (high >= this._low) { b.addUpdateRange(this._low * TRIANGLE, (high - this._low + 1) * TRIANGLE); b.needsUpdate = true; } this._low = Infinity; this._high = -1;
  }
}

/** One triangle in the mark's space (three Vector3), cut to the mark and put into the world: x, y, z, and where on the mark, for each corner. */
function cut(t, box, found, out) {
  _e1.copy(t[1]).sub(t[0]); _e2.copy(t[2]).sub(t[0]); _e1.cross(_e2); const long = _e1.length(); if (long < 1e-12 || _e1.z < .25 * long) return; // away from the blow, or so steep that the picture would be drawn out
  let list = [t[0].clone(), t[1].clone(), t[2].clone()]; for (const [axis, sign, end] of SIDES) { const next = []; for (let i = 0; i < list.length; i++) { const p = list[i], q = list[(i + 1) % list.length], x = end - sign * p[axis], y = end - sign * q[axis]; if (x >= 0) next.push(p); if (x * y < 0) next.push(p.clone().lerp(q, x / (x - y))); } list = next; if (list.length < 3) return; }
  for (let i = 1; i + 1 < list.length; i++) { const [p, q, r] = [list[0], list[i], list[i + 1]]; found.area += Math.abs((q.x - p.x) * (r.y - p.y) - (r.x - p.x) * (q.y - p.y)) / 2; for (const v of [p, q, r]) { const {x, y} = v; _a.copy(v).applyMatrix4(box); out.push(_a.x, _a.y, _a.z, x, y); } }
}
const SIDES = [['x', 1, 1], ['x', -1, 1], ['y', 1, 1], ['y', -1, 1], ['z', 1, 2 * DEEP], ['z', -1, 2 * DEEP]], _e1 = new Vector3(), _e2 = new Vector3(), _p = new Matrix4(), _t = [new Vector3(), new Vector3(), new Vector3()];
function cutMesh(mesh, instance, back, box, found) {
  const out = [], g = mesh.geometry, at = g.attributes.position, index = g.index, m = _p.multiplyMatrices(back, matrixOf(mesh, instance)).elements, from = Math.max(0, g.drawRange.start), to = Math.min((index ?? at).count, from + g.drawRange.count), bent = mesh.morphTargetInfluences?.length > 0, flip = _p.determinant() < 0, v = _t;
  const raw = !bent && !at.isInterleavedBufferAttribute && !at.normalized && at.itemSize === 3 ? at.array : null, list = index?.array, off = (n, o, row) => { const q = 3 * n; return m[row] * raw[q] + m[4 + row] * raw[q + 1] + m[8 + row] * raw[q + 2] + o; };
  for (let i = from; i + 2 < to; i += 3) {
    if (raw) { // most of a level is beside the mark: seen from two of its numbers
      const p = list ? list[i] : i, q = list ? list[i + 1] : i + 1, r = list ? list[i + 2] : i + 2, x = off(p, m[12], 0); if (x > 1) { if (off(q, m[12], 0) > 1 && off(r, m[12], 0) > 1) continue; } else if (x < -1 && off(q, m[12], 0) < -1 && off(r, m[12], 0) < -1) continue;
      const y = off(p, m[13], 1); if (y > 1) { if (off(q, m[13], 1) > 1 && off(r, m[13], 1) > 1) continue; } else if (y < -1 && off(q, m[13], 1) < -1 && off(r, m[13], 1) < -1) continue;
    }
    for (let k = 0; k < 3; k++) { const n = index ? index.getX(i + k) : i + k, w = v[flip ? 2 - k : k]; if (bent) mesh.getVertexPosition(n, w); else w.set(at.getX(n), at.getY(n), at.getZ(n)); const {x, y, z} = w; w.set(m[0] * x + m[4] * y + m[8] * z + m[12], m[1] * x + m[5] * y + m[9] * z + m[13], m[2] * x + m[6] * y + m[10] * z + m[14]); }
    const [a, b, c] = v; if (a.x > 1 && b.x > 1 && c.x > 1 || a.x < -1 && b.x < -1 && c.x < -1 || a.y > 1 && b.y > 1 && c.y > 1 || a.y < -1 && b.y < -1 && c.y < -1) continue; cut(v, box, found, out);
  } return out;
}
/** A skinned mesh: only the triangles near the one that was hit, as they are bent at this moment. They go on with its bone. */
function cutSkin({mesh, face}, back, box, found) {
  const out = [], g = mesh.geometry, at = g.attributes.position, index = g.index, n = (index ?? at).count, m = _p.multiplyMatrices(back, mesh.matrixWorld).clone(), corner = i => index ? index.getX(i) : i, middle = new Vector3(), v = _t, w = new Vector3(); for (const k of [face.a, face.b, face.c]) middle.add(w.fromBufferAttribute(at, k)); middle.divideScalar(3);
  // How far the mark reaches, in the mesh at rest: the size of the hit triangle there and now.
  const rest = w.fromBufferAttribute(at, face.a).distanceTo(_c.fromBufferAttribute(at, face.b)), now = mesh.getVertexPosition(face.a, v[0]).applyMatrix4(m).distanceTo(mesh.getVertexPosition(face.b, v[1]).applyMatrix4(m)), reach = (2.2 * rest / Math.max(now, 1e-9)) ** 2;
  for (let i = 0; i + 2 < n; i += 3) { let near = false; for (let k = 0; k < 3 && !near; k++) near = w.fromBufferAttribute(at, corner(i + k)).distanceToSquared(middle) < reach; if (!near) continue; for (let k = 0; k < 3; k++) mesh.getVertexPosition(corner(i + k), v[k]).applyMatrix4(m); cut(v, box, found, out); } return out;
}
const rootOf = o => { while (o.parent) o = o.parent; return o; }, _w = new Matrix4();
const matrixOf = (object, instance) => { object.updateWorldMatrix(true, false); if (instance === undefined) return _w.copy(object.matrixWorld); object.getMatrixAt(instance, _w); return _w.premultiply(object.matrixWorld); };

/** From what a Raycaster gives, or {point, normal, object} with the normal in the world: place, normal in the world, and the thing (a bone, when it is a skinned mesh). */
function placeOf(hit) {
  if (Array.isArray(hit)) fail('IMPACT_HIT', hit.length === 3 && hit.every(Number.isFinite) ? 'give {point: [x, y, z]}, with a normal if there is one' : 'this is a list; give one hit of it: raycaster.intersectObject(level)[0]'); if (!hit?.point) fail('IMPACT_HIT', `needs what a Raycaster gives, or {point, normal}, not ${hit?.isVector3 ? 'a Vector3: {point: it}' : hit === undefined ? 'undefined: nothing was hit' : JSON.stringify(hit)?.slice(0, 80)}`);
  const point = vector(hit.point, 'point'), instance = hit.instanceId ?? undefined; let object = hit.object ?? null, normal = null;
  if (hit.face?.normal && object) { const m = matrixOf(object, instance); normal = hit.face.normal.clone().applyNormalMatrix(_n.getNormalMatrix(m)).normalize(); } else if (hit.normal) { normal = vector(hit.normal, 'normal'); if (normal.lengthSq() < 1e-12) fail('IMPACT_VECTOR', 'the normal has no length'); normal.normalize(); }
  const skin = object?.isSkinnedMesh && hit.face ? {mesh: object, face: hit.face} : null; if (skin) { const g = object.geometry.attributes, w = g.skinWeight, s = g.skinIndex; let most = -1, bone = 0; for (let k = 0; k < 4; k++) if (w.getComponent(hit.face.a, k) > most) { most = w.getComponent(hit.face.a, k); bone = s.getComponent(hit.face.a, k); } object = object.skeleton.bones[bone]; }
  return {point, normal, object, instance, skin};
}

// ================================================================ Shake
/** Shakes the picture, not the numbers: camera.position and rotation stay as the game (or its controls) set them. */
export class Shake {
  constructor(camera, options = {}) {
    if (!camera?.isCamera) fail('SHAKE_CAMERA', 'new Shake(camera)'); if (!camera.matrixAutoUpdate) fail('SHAKE_CAMERA', 'the camera has matrixAutoUpdate = false; Shake needs it to be true'); const o = known(options, {strength: 1, turn: .05, move: .12, speed: 11, calm: 1.5}, 'Shake');
    /** Times all of it: 0 switches it off (a setting for players who get sick of it). */
    this.strength = number(o.strength, 'strength', 0); this.turn = number(o.turn, 'turn', 0); this.move = number(o.move, 'move', 0); this.speed = number(o.speed, 'speed', 0); this.calm = number(o.calm, 'calm', .01); this.camera = camera; this.amount = 0; this.time = 0; this._matrix = new Matrix4(); this._still = true;
    const before = this._own = camera.updateMatrix, self = this; Object.defineProperty(camera, 'updateMatrix', {configurable: true, writable: true, enumerable: false, value: this._hook = function () { before.call(this); if (!self._still) this.matrix.multiply(self._matrix); }});
  }
  /** amount: .2 a blow, .5 a heavy one, 1 as much as there is. With a place it is weaker the farther away, nothing from reach (m) on. */
  add(amount, place = null, {reach = 25} = {}) { number(amount, 'amount', 0); if (place) amount *= Math.max(0, 1 - _a.copy(vector(place, 'place')).distanceTo(_b.setFromMatrixPosition(this.camera.matrixWorld)) / number(reach, 'reach', 1e-6)); this.amount = Math.min(1, this.amount + amount); return this; }
  update(seconds) {
    this.time += seconds_(seconds) * this.speed; this.amount = Math.max(0, this.amount - this.calm * seconds * (.35 + .65 * this.amount)); const k = this.amount * this.amount * this.strength; this._still = k === 0; if (this._still) return this;
    const t = this.time, wave = n => (Math.sin(t * (2.1 + .37 * n) + n * 1.9) + .6 * Math.sin(t * (4.7 + .53 * n) + n * 4.1) + .3 * Math.sin(t * (9.3 - .41 * n) + n * 2.3)) / 1.9; const x = k * this.turn * wave(0), y = k * this.turn * wave(1), z = k * this.turn * 1.4 * wave(2);
    this._matrix.makeRotationFromEuler({isEuler: true, x, y, z, order: 'XYZ'}).setPosition(k * this.move * wave(3), k * this.move * wave(4), 0); return this;
  }
  dispose() { this._still = true; if (this.camera.updateMatrix === this._hook) delete this.camera.updateMatrix; }
}

// ================================================================ Impacts
const flash = (color, size, life = .09) => ({count: 1, rate: 0, life, speed: 0, size: [size, size * .7, 0], color, opacity: [1, .8, 0], brightness: 2.2, glow: 1, shape: 'soft'});
const bits = (color, count, size, speed) => ({count, rate: 0, life: [.6, 1.2], spread: .9, speed, gravity: 9.8, drag: .3, size, color, opacity: [1, 1, 1, 0], shape: 'dot', vary: .6, lit: true, bounce: .3, sort: false});
const cloud = (color, count, size, opacity = .45) => ({...looks.dust, count, direction: [0, 1, 0], spread: .8, color, size: [size * .35, size * .8, size], opacity: [0, opacity, opacity * .4, 0]});
/**
 * What is seen where something hits. particles: a list of options of Particles with `count` (how many) and `back: true` (they fly off as the blow bounces), `away` (m from the wall); mark, wave: options of Marks; light: [colour, strength, seconds]; shake: 0..1.
 * Your own: new Impacts({kinds: {ice: {...kinds.stone, mark: {...}}}}).
 */
export const kinds = {
  metal: {particles: [{...looks.sparks, count: 24, back: true}, flash('#ffd8a0', .32)], mark: {shape: 'dent', size: .09, color: '#2a2a2c'}, light: ['#ffb060', 1.5, .08], shake: 0},
  stone: {particles: [bits('#8d877c', 14, .028, [1.2, 3.8]), cloud('#aaa294', 7, .5), {...flash('#ffe0b0', .16, .05)}], mark: {shape: 'hole', size: .2, color: '#17140f'}, shake: 0},
  wood: {particles: [{...bits('#b98a55', 14, .02, [1.2, 3.6]), shape: 'streak', stretch: .02}, cloud('#a98f6c', 3, .3, .3)], mark: {shape: 'hole', size: .13, color: '#1d1208'}, shake: 0},
  dirt: {particles: [bits('#4d3b28', 26, .035, [1.4, 4.2]), cloud('#7d6a50', 9, .8, .5)], mark: {shape: 'scorch', size: .35, color: '#2a2018', opacity: .7}, shake: 0},
  water: {particles: [{...looks.splash, count: 40}, {...looks.ripple, count: 3, size: [.05, .5, .8]}], mark: null, shake: 0},
  body: {particles: [{...bits('#7a0d0a', 16, .022, [1, 3.2]), dies: true}, cloud('#6a1512', 3, .3, .3)], mark: {shape: 'splat', size: .09, color: '#5a0806', opacity: .85, max: 60}, shake: 0},
  slash: {particles: [{...looks.sparks, count: 14, speed: [2, 6], back: true}, flash('#e8f2ff', .5)], mark: {shape: 'cut', size: .5, color: '#14110e'}, light: ['#d0e4ff', 1.5, .08], shake: .22},
  energy: {particles: [{...looks.sparks, count: 26, gravity: 0, drag: 3, color: ['#ffffff', '#60c8ff', '#2050ff']}, flash('#80d0ff', .9, .14)], wave: {size: [.15, 1.7], life: .32, color: '#60c0ff', brightness: 1.6}, mark: {shape: 'scorch', size: .35, color: '#0c1018', opacity: .8}, light: ['#60b0ff', 12, .18], shake: .15},
  muzzle: {particles: [{...flash('#ffc878', .4, .05)}, {...looks.sparks, count: 5, life: [.05, .14], spread: .35, speed: [4, 11]}, cloud('#b8b4ac', 2, .35, .2)], mark: null, light: ['#ffb060', 6, .05], shake: .06},
  explosion: {particles: [{...flash('#ffe0b0', 5, .14), brightness: .8, away: .8}, {...looks.fire, rate: 0, count: 22, away: .7, glow: .15, color: ['#ffb478', '#ff7028', '#b83410', '#241008'], life: [.3, .75], from: {ball: .5}, spread: 1.7, speed: [1, 4.5], drag: 3.5, size: [.6, 1.5, 1.3, .4], opacity: [0, .75, .5, 0], facing: 'camera', shape: 'smoke', spin: [-1, 1], brightness: 1, soft: .4, sort: false}, {...looks.smoke, rate: 0, count: 20, away: .7, life: [1.4, 3.2], from: {ball: .7}, spread: 1.6, speed: [1, 3.6], drag: 2, size: [.9, 2.2, 3.2], color: ['#2c2825', '#4a4643', '#6c6864'], opacity: [0, .5, .35, 0], soft: .6}, {...looks.sparks, count: 60, speed: [6, 17], size: .04, spread: 1.4}], wave: {size: [.6, 9], life: .4, color: '#ffd0a0', brightness: .6, opacity: .5}, mark: {shape: 'scorch', size: 3.4, color: '#0d0b09', opacity: .9, max: 40}, light: ['#ffa050', 90, .45], shake: .9},
};
const KIND = {particles: [], mark: null, wave: null, light: null, shake: 0}, IMPACTS = {kinds: null, kind: 'stone', ground: null, shake: null, lights: 1, marks: true, film: null, distort: false};

export class Impacts extends Group {
  /** kinds: a list of names (only these are made ready), or {name: a kind of your own} beside the ready ones. kind: for things without userData.surface. */
  constructor(options = {}) {
    super(); this.type = 'Impacts'; const o = known(options, IMPACTS, 'Impacts'), own = o.kinds && !Array.isArray(o.kinds) ? o.kinds : {}; this.kinds = Array.isArray(o.kinds) ? Object.fromEntries(o.kinds.map(k => [k, kinds[k] ?? fail('IMPACT_KIND', `there is no '${k}'. There are ${Object.keys(kinds).join(', ')}`)])) : {...kinds, ...own};
    this.kind = o.kind in this.kinds ? o.kind : Object.hasOwn(options, 'kind') ? fail('IMPACT_KIND', `there is no '${o.kind}'. There are ${Object.keys(this.kinds).join(', ')}`) : Object.keys(this.kinds)[0]; this.shake = o.shake; if (o.shake && !(o.shake instanceof Shake)) fail('IMPACT_SETTING', 'shake needs new Shake(camera)'); this._sets = {}; this._lights = [];
    if (o.film && this.kinds.explosion) { // the ball of fire and its smoke, computed as a fluid (engine bake explosion), instead of dots
      if (!o.film.isFilm || o.film.loop) fail('IMPACT_SETTING', 'film needs `await loadFilm(url)` of an explosion'); const k = this.kinds.explosion, tall = 6.5, long = o.film.count / o.film.fps * Math.sqrt(tall / o.film.height); // a large one moves more slowly, as Film does
      this.kinds.explosion = {...k, particles: [k.particles[0], {film: o.film, count: 1, life: long, speed: 0, size: tall, away: tall * .47, facing: 'upright', opacity: [1, 1, 1, .8, 0], lit: true, color: '#8a8480'}, k.particles.at(-1)]};
    }
    if (o.distort) for (const [name, size] of [['explosion', 1], ['energy', .22]]) if (this.kinds[name]) this.kinds[name] = {...this.kinds[name], particles: [...this.kinds[name].particles, {...looks.shock, scale: size, life: looks.shock.life * Math.sqrt(size), distort: looks.shock.distort * (o.distort === true ? 1 : number(o.distort, 'distort', 0)), count: 1}]}; // the picture bent by the wave
    // All of it is in the scene from the first picture on, so the first blow does not wait for shaders.
    for (const [name, given] of Object.entries(this.kinds)) {
      const k = known(given, KIND, `the kind '${name}'`), set = this._sets[name] = {particles: [], mark: null, wave: null, light: k.light && {color: new Color(k.light[0]), strength: number(k.light[1], 'light', 0), life: number(k.light[2], 'light', .001)}, shake: number(k.shake, 'shake', 0)};
      for (const {count = 1, back = false, away = 0, ...rest} of k.particles) { const p = new Particles({...(o.ground !== null ? {ground: o.ground} : {}), rate: 0, ...rest}); this.add(p); set.particles.push({p, count: number(count, 'count', 0), back, away: number(away, 'away')}); }
      if (k.mark && o.marks) this.add(set.mark = new Marks(k.mark)); if (k.wave) this.add(set.wave = new Marks({shape: 'ring', glow: 1, vary: 0, max: 24, ...k.wave}));
    }
    for (let i = 0; i < number(o.lights, 'lights', 0); i++) { const light = new PointLight(0xffffff, 0, 0, 2); this.add(light); this._lights.push({light, left: 0, life: 1, strength: 0}); }
  }
  /**
   * @param hit what a Raycaster gives, or {point, normal, object} (normal in the world; without one, as in the air: upwards, no mark).
   * @param kind a name; else userData.surface of what was hit or of what it is in; else `kind` of the options.
   * @param more power (1), direction (that of the bullet or the blade: sparks fly off it), along (of a cut), color (of the particles), mark: false.
   */
  strike(hit, kind = undefined, more = {}) {
    if (kind && typeof kind === 'object') { more = kind; kind = undefined; } const {power, direction, along, color, mark} = known(more, {power: 1, direction: null, along: null, color: null, mark: true}, 'strike()'); number(power, 'power', 0); const place = placeOf(hit); if (!kind) for (let t = hit.object; t && !kind; t = t.parent) kind = t.userData.surface; kind ??= this.kind;
    const set = this._sets[kind] ?? fail('IMPACT_KIND', `there is no '${kind}'. There are ${Object.keys(this._sets).join(', ')}`), way = direction ? vector(direction, 'direction').normalize() : null, normal = place.normal ?? _up.clone(); if (way && place.normal && way.dot(normal) > 0) normal.negate(); // the inner side of a wall
    const off = way ? way.clone().reflect(normal).lerp(normal, .5).normalize() : normal, at = place.point.clone().addScaledVector(normal, .01), size = Math.sqrt(power), here = {...place, normal: place.normal && normal};
    for (const {p, count, back, away} of set.particles) p.burst(count === 1 ? 1 : Math.max(1, Math.round(count * power)), away ? at.clone().addScaledVector(normal, away * size) : at, {direction: back ? off : normal, size, ...(color ? {color} : {})});
    if (set.mark && mark && place.normal) set.mark.add(here, {size, along: along ?? (set.mark.material.defines.SHAPE === 4 ? way : null)}); if (set.wave) set.wave.add({point: at, normal}, {size, ...(color ? {color} : {})});
    if (set.light && this._lights.length) { let l = this._lights[0]; for (const other of this._lights) if (this._glow(other) < this._glow(l)) l = other; const strength = set.light.strength * power; if (strength >= this._glow(l)) { l.light.position.copy(this.worldToLocal(at.clone().addScaledVector(normal, .5 * size))); l.light.color.copy(set.light.color); l.strength = strength; l.life = l.left = set.light.life; l.light.intensity = strength; } }
    if (set.shake) this.shake?.add(Math.min(1, set.shake * size), place.point); return this;
  }
  _glow(l) { const k = Math.max(0, l.left / l.life); return l.strength * k * k; }
  update(seconds, camera = null) {
    seconds_(seconds); for (const c of this.children) if (c.isMesh && c.update) c.update(seconds, camera); for (const l of this._lights) { l.left -= seconds; l.light.intensity = this._glow(l); } this.shake?.update(seconds); return this;
  }
  /** Nothing to be seen, no marks. (`clear()` of a Group takes its children out.) */
  reset() { for (const c of this.children) if (c.isMesh) c.clear(); for (const l of this._lights) l.left = l.light.intensity = 0; return this; }
  dispose() { for (const c of this.children) c.dispose?.(); }
}
for (const c of [Trail, Marks, Impacts]) c.prototype[Symbol.for('engine.part')] = true; // of a saved game only its place is a part
