// What terrain.js, plants.js, sky.js and river.js share: options, chance, noise, the rules of where something is, and shader code for the ground.
import {DataTexture, LinearFilter, LinearMipmapLinearFilter, RepeatWrapping, RGBAFormat, UnsignedByteType} from 'three';

export const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
export const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least && v <= most ? v : fail('TERRAIN_NUMBER', `${what} is ${v}; it is a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);
export const known = (options, defaults, who) => { for (const k in options) if (!Object.hasOwn(defaults, k)) fail('TERRAIN_SETTING', `${who} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`); return {...defaults, ...options}; };
export const dice = seed => () => { seed = seed + 0x6d2b79f5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
export const clamp = (v, a, b) => Math.min(b, Math.max(a, v)), smooth = (a, b, v) => { const t = clamp((v - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }, DEGREES = 180 / Math.PI;

// ---------------------------------------------------------------- one picture of noise for every ground
let grain = null;
/** r: wide clouds, g: fine grains, b a: the slope of the grains. It goes round without a seam. */
export function grains() {
  if (grain) return grain; const n = 256, wide = new Float32Array(n * n), fine = new Float32Array(n * n), random = dice(5);
  const add = (to, cells, weight) => {
    const g = Float32Array.from({length: cells * cells}, random), s = cells / n; for (let j = 0; j < n; j++) { const y = j * s, J = Math.floor(y), v = y - J, V = v * v * (3 - 2 * v), p = J * cells, q = (J + 1) % cells * cells; for (let i = 0; i < n; i++) { const x = i * s, I = Math.floor(x), u = x - I, U = u * u * (3 - 2 * u), K = (I + 1) % cells, a = g[p + I] + (g[p + K] - g[p + I]) * U, b = g[q + I] + (g[q + K] - g[q + I]) * U; to[j * n + i] += (a + (b - a) * V - .5) * weight; } }
  };
  for (const [c, w] of [[4, 1], [8, .6], [16, .4], [32, .25], [64, .15]]) add(wide, c, w); for (const [c, w] of [[16, .5], [32, .8], [64, 1], [128, .8], [256, .5]]) add(fine, c, w);
  const data = new Uint8Array(n * n * 4), byte = v => clamp(Math.round(v), 0, 255); for (let j = 0, o = 0; j < n; j++) for (let i = 0; i < n; i++, o += 4) { const at = (a, b) => fine[(b + n) % n * n + (a + n) % n]; data[o] = byte(127.5 + 190 * wide[j * n + i]); data[o + 1] = byte(127.5 + 120 * fine[j * n + i]); data[o + 2] = byte(127.5 + 110 * (at(i + 1, j) - at(i - 1, j))); data[o + 3] = byte(127.5 + 110 * (at(i, j + 1) - at(i, j - 1))); }
  const t = new DataTexture(data, n, n, RGBAFormat, UnsignedByteType); t.wrapS = t.wrapT = RepeatWrapping; t.magFilter = LinearFilter; t.minFilter = LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 8; t.needsUpdate = true; return grain = t;
}

/** Where something is: the same words for a layer of the ground and for plants. A number, or [begins, is full]. */
export const RULES = {steeper: null, flatter: null, above: null, below: null, where: null};
/** [begins, is full] of a rule; `soft` is how wide it is when one number is given. */
const span = (v, what, soft, down) => { if (v === null) return null; const s = Array.isArray(v) ? v : down ? [v + soft, v - soft] : [v - soft, v + soft]; if (s.length !== 2) fail('TERRAIN_NUMBER', `${what} is a number or [begins, is full]`); number(s[0], what); number(s[1], what); return s[0] === s[1] ? [s[0], s[1] + (down ? -1e-3 : 1e-3)] : down ? [Math.max(...s), Math.min(...s)] : [Math.min(...s), Math.max(...s)]; };
export const rulesOf = (o, who) => { if (o.where !== null && typeof o.where !== 'function') fail('TERRAIN_NUMBER', `${who}: where is a function (x, z, height, slope) => 0..1`); return {steeper: span(o.steeper, 'steeper', 4), flatter: span(o.flatter, 'flatter', 4, true), above: span(o.above, 'above', 1), below: span(o.below, 'below', 1, true)}; };
/** 0..1: how true the rules are at a place. */
export const ruled = (r, height, slope) => { let a = 1; for (const [s, v] of [[r.steeper, slope], [r.flatter, slope], [r.above, height], [r.below, height]]) if (s) a *= s[0] < s[1] ? smooth(s[0], s[1], v) : 1 - smooth(s[1], s[0], v); return a; };

export const HEIGHTS = `
uniform highp sampler2D heights; uniform sampler2D slopes; uniform vec4 land; // land: metres from the middle to the edge, between two points, points on a side, 1 / size
float heightOf(ivec2 q) { return texelFetch(heights, clamp(q, ivec2(0), ivec2(int(land.z) - 1)), 0).x; }
/** The height as the triangles near the camera have it. */
float heightAt(vec2 p) { vec2 g = clamp((p + land.x) / land.y, vec2(0.), vec2(land.z - 1.001)), f = fract(g); ivec2 i = ivec2(g); float b = heightOf(i + ivec2(1, 0)), c = heightOf(i + ivec2(0, 1)); bool near = f.x + f.y < 1.; float a = heightOf(near ? i : i + 1); return near ? a + (b - a) * f.x + (c - a) * f.y : a + (c - a) * (1. - f.x) + (b - a) * (1. - f.y); }
vec4 slopeAt(vec2 p) { return texture2D(slopes, ((p + land.x) / land.y + .5) / land.z); }
vec3 normalAt(vec2 s) { return normalize(vec3(-s.x, 1., -s.y)); }`;
/** The code that says how much of each layer is at a place: float cover[LAYERS]. */
export function coverCode(layers) {
  const f = v => { const s = String(v); return /[.e]/.test(s) ? s : s + '.'; }, step = ([a, b], v) => `smoothstep(${f(Math.min(a, b))}, ${f(Math.max(a, b))}, ${v})`, rule = (s, v, spread) => s && (s[0] < s[1] ? step(s, `${v} + edge * ${f(spread)}`) : `(1. - ${step(s, `${v} + edge * ${f(spread)}`)})`);
  return `
#define LAYERS ${layers.length}
uniform sampler2D grains, painted; float cover[LAYERS];
void coverAt(vec2 p, float height, vec3 n) {
  float edge = (texture2D(grains, p * .021).x + texture2D(grains, p * .13).y * .6 - .8) * 2., slope = degrees(acos(clamp(n.y, 0., 1.))); vec4 paint = texture2D(painted, ((p + land.x) / land.y + .5) / land.z); float a;
  cover[0] = 1.;
${layers.map((l, i) => { if (!i) return ''; const r = l.rules, parts = [rule(r.steeper, 'slope', 5), rule(r.flatter, 'slope', 5), r.above && rule(r.above, 'height', Math.abs(r.above[1] - r.above[0]) * .5), r.below && rule(r.below, 'height', Math.abs(r.below[1] - r.below[0]) * .5), l.channel >= 0 ? `smoothstep(.3, .7, paint[${l.channel}] + edge * .18 * step(.004, paint[${l.channel}]))` : null].filter(Boolean);
    return `  a = ${parts.length ? parts.join(' * ') : '1.'}; for (int i = 0; i < ${i}; i++) cover[i] *= 1. - a; cover[${i}] = a;`; }).join('\n')}
}`;
}
/** A material with shader code of its own that stays when somebody else (CSM of three.js) sets onBeforeCompile too. */
export function hooked(material, change, key, before = null) {
  let other = null; const run = function (shader, renderer) { before?.call(material, shader, renderer); change(shader); other?.call(material, shader, renderer); };
  Object.defineProperty(material, 'onBeforeCompile', {configurable: true, get: () => run, set: f => { other = f === run ? null : f; }}); material.customProgramCacheKey = () => key + (other ? other.toString() : ''); return material;
}

/** A smooth line through points [x, z]: [x, z] about every `step` metres. */
export function curve(p, step) {
  const out = []; for (let i = 0; i + 1 < p.length; i++) { const a = p[Math.max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.min(p.length - 1, i + 2)], n = Math.max(1, Math.ceil(Math.hypot(c[0] - b[0], c[1] - b[1]) / step)); for (let k = 0; k < n; k++) { const t = k / n, f = q => .5 * (2 * b[q] + (c[q] - a[q]) * t + (2 * a[q] - 5 * b[q] + 4 * c[q] - d[q]) * t * t + (3 * b[q] - a[q] - 3 * c[q] + d[q]) * t * t * t); out.push([f(0), f(1)]); } } out.push([...p.at(-1)]); return out;
}

/** Wet and white: `up` is how much a surface looks upwards (-1..1), `grain` a noise 0..1. */
export const WEATHERED = `
uniform float wet, snowed; uniform vec3 skylight;
void weathered(inout vec3 color, inout float rough, float up, float grain) {
  float w = wet * smoothstep(-.4, .5, up); color *= 1. - .42 * w; rough = mix(rough, min(rough, .36), w * .8);
  float s = smoothstep(.0, .3, snowed * 1.35 - (1. - clamp(up, 0., 1.)) * 1.5 - grain * .45) * smoothstep(0., .08, snowed); color = mix(color, vec3(.82, .86, .92), s); rough = mix(rough, .7, s);
}`;
/** Rain and snow in the shader of a MeshStandardMaterial. */
export const soaked = (shader, uniforms, leaves = false) => { Object.assign(shader.uniforms, {wet: uniforms.wet, snowed: uniforms.snowed, skylight: uniforms.skylight}); shader.fragmentShader = shader.fragmentShader.replace('#include <common>', `#include <common>\n${WEATHERED}`).replace('#include <normal_fragment_maps>', '#include <normal_fragment_maps>\n  weathered(diffuseColor.rgb, roughnessFactor, ' + (leaves ? '.5 + .36 * dot(normal, viewMatrix[1].xyz), clamp(1.2 + 6. * (.1 - diffuseColor.g), .7, 1.8)' : 'dot(normal, viewMatrix[1].xyz), .5') + ');'); };
