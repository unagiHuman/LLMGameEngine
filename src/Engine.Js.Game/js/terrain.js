// A wide piece of land: hills, ground that changes with height and slope, grass, trees and stones by the thousand.
//
//   import {Terrain, hills} from '../js/engine/terrain.js';
//   const land = new Terrain({size: 1000, height: hills({height: 60}), layers: [
//     {kind: 'grass', grass: true}, {kind: 'rock', steeper: [32, 42]}, {kind: 'sand', below: [2, 4]}]}); scene.add(land);
//   land.plant(tree, {spacing: 7, flatter: 25, above: 5});            // any Object3D, or a list of them: it stands wherever that is true
//   hero.position.y = land.heightAt(x, z);   new Character(hero, {level: land});
//   each frame, after the camera moved: land.update(camera, seconds);
//
// One grid of heights is what is seen, walked on and asked for. Near the camera every point of it is drawn, farther away every second, fourth ...
// Plain three.js (WebGLRenderer): the same in a browser. Docs: spec/js-terrain-v1.md.
import {Box3, BufferAttribute, BufferGeometry, Color, DataTexture, DataUtils, FloatType, Frustum, HalfFloatType, InstancedBufferAttribute, InstancedBufferGeometry, LinearFilter, LinearMipmapLinearFilter, Matrix4, Mesh, MeshDepthMaterial, MeshDistanceMaterial, MeshStandardMaterial, NearestFilter, Object3D, RedFormat, RepeatWrapping, RGBADepthPacking, RGBAFormat, Sphere, UnsignedByteType, Vector3, Vector4} from 'three';
import {Grass, Plants} from './plants.js';
import {LYING, Lying, lyingUniforms} from './lying.js';
import {WEATHERED, clamp, coverCode, curve, DEGREES, dice, fail, grains, HEIGHTS, hooked, known, number, ruled, RULES, rulesOf, smooth} from './outdoor.js';

// How far a point is, for the choice of the net: the larger of its way along x, along z and the height of the eye above the ground. With this
// measure a piece beside a coarser one has always gone over to it (.98 of its reach), and the coarser one has not begun to change (.8): no gap on any land.
const PATCH = 32, NEAR = 120, _v = new Vector3(), _eye = new Vector3(), _m = new Matrix4(), _frustum = new Frustum(), _box = new Box3();

// ---------------------------------------------------------------- hills out of numbers
/** Smooth noise, -1..1, at (x, y); whole numbers are 1 apart. */
function noiseOf(seed) {
  const random = dice(seed), order = Uint8Array.from({length: 256}, (_, i) => i); for (let i = 255; i > 0; i--) { const j = Math.floor(random() * (i + 1)), t = order[i]; order[i] = order[j]; order[j] = t; }
  const gx = new Float32Array(256), gy = new Float32Array(256); for (let i = 0; i < 256; i++) { const a = random() * 2 * Math.PI; gx[i] = Math.cos(a); gy[i] = Math.sin(a); }
  return (x, y) => {
    const i = Math.floor(x), j = Math.floor(y), u = x - i, v = y - j, a = order[i & 255], b = order[i + 1 & 255], p = order[a + j & 255], q = order[b + j & 255], r = order[a + j + 1 & 255], s = order[b + j + 1 & 255];
    const f = u * u * u * (u * (u * 6 - 15) + 10), g = v * v * v * (v * (v * 6 - 15) + 10), e = gx[p] * u + gy[p] * v, h = gx[r] * u + gy[r] * (v - 1);
    const top = e + f * (gx[q] * (u - 1) + gy[q] * v - e), low = h + f * (gx[s] * (u - 1) + gy[s] * (v - 1) - h); return (top + g * (low - top)) * 1.5;
  };
}
const HILLS = {height: 60, width: 500, seed: 1, rough: .5, ridges: .4, flat: .35};
/** A height for every (x, z): from 0 up to about `height` metres, hills about `width` metres apart. ridges 0..1: round to sharp; rough 0..1: fine shapes; flat 0..1: how much of the land is low and level. */
export function hills(options = {}) {
  const o = known(options, HILLS, 'hills()'); number(o.height, 'height', 0); number(o.width, 'width', .01); for (const k of ['rough', 'ridges', 'flat']) number(o[k], k, 0, 1);
  const a = noiseOf(o.seed), b = noiseOf(o.seed + 101), gain = .34 + .2 * o.rough;
  return (x, z) => {
    let X = x / o.width, Y = z / o.width; const wx = b(X * 1.3 + 7.1, Y * 1.3), wy = b(X * 1.3, Y * 1.3 + 3.7); X += .28 * wx; Y += .28 * wy;
    let sum = 0, all = 0, w = 1, f = 1, under = 1; for (let k = 0; k < 8; k++, f *= 2.03, w *= gain) { const n = a(X * f + k * 17.3, Y * f - k * 9.1), sharp = (1 - Math.abs(n)) ** 2 * under, soft = .5 + .5 * n, v = soft + (sharp - soft) * o.ridges; sum += v * w; all += w; if (k < 5) under = clamp(v * 1.6, 0, 1); }
    const h = sum / all, low = .18 + .42 * o.flat; return o.height * clamp((h - low) / (.86 - low), 0, 1.4) ** (1 + o.flat) + o.height * .02 * (h - .3);
  };
}

// ---------------------------------------------------------------- what the ground is made of
const KINDS = {
  grass: {color: '#4a5a2c', other: '#6d6a3c', roughness: .95, bump: .5, tile: 2.2}, rock: {color: '#77716a', other: '#4f4b47', roughness: .88, bump: 1.6, tile: 5}, sand: {color: '#c2aa7c', other: '#a88f66', roughness: .92, bump: .35, tile: 1.6},
  snow: {color: '#eef2f7', other: '#d5deea', roughness: .6, bump: .25, tile: 4}, soil: {color: '#5d4732', other: '#7a6348', roughness: .96, bump: .9, tile: 1.8}, gravel: {color: '#85807a', other: '#5b5750', roughness: .92, bump: 1.8, tile: .9}, forest: {color: '#4a4024', other: '#4c5230', roughness: .97, bump: 1, tile: 1.4},
};
const LAYER = {kind: 'grass', name: null, color: null, other: null, map: null, normalMap: null, tile: null, roughness: null, bump: null, ...RULES, painted: false, grass: null};
const LOOK = layers => `
uniform vec3 looker; uniform vec3 colors[LAYERS], others[LAYERS]; uniform vec4 manners[LAYERS]; // roughness, bump, 1 / tile, strength of the normal map
${layers.map((l, i) => `${l.map ? `uniform sampler2D map${i};` : ''}${l.normalMap ? `uniform sampler2D bump${i};` : ''}`).join('\n')}
varying vec3 vLand; vec3 landNormal; float landRough, landPool;
${LYING}
${WEATHERED}
/** A picture laid so that its repeating is not seen (after I. Quilez). */
vec4 strewn(sampler2D s, vec2 uv) { float k = texture2D(grains, uv * .031).x * 8., i = floor(k), f = fract(k); vec2 dx = dFdx(uv), dy = dFdy(uv); vec4 a = textureGrad(s, uv + sin(vec2(3., 7.) * i), dx, dy), b = textureGrad(s, uv + sin(vec2(3., 7.) * (i + 1.)), dx, dy); return mix(a, b, smoothstep(.2, .8, f - .1 * dot(a.xyz - b.xyz, vec3(1.)))); }
void landLook(inout vec3 color) {
  vec4 lie = slopeAt(vLand.xz); vec3 n = normalAt(lie.xy); coverAt(vLand.xz, vLand.y, n); vec2 p = vLand.xz; vec3 sum = vec3(0.), bend = vec3(0.); float rough = 0., wide = texture2D(grains, p * .0043).x, middle = texture2D(grains, p * .037).x;
  vec3 side = pow(abs(n), vec3(5.)); side /= side.x + side.y + side.z; vec3 t = vec3(0., 0., 1.), s = vec3(1., 0., 0.); vec2 uv; vec3 c; vec2 b; vec4 g;
${layers.map((l, i) => { const steep = !!l.rules.steeper, planes = steep ? [['p.zy * vec2(1., 1.)', 'side.x', 'vec3(0., b.y, b.x)', 'vLand.zy'], ['p', 'side.y', 'vec3(b.x, 0., b.y)', 'vLand.xz'], ['p', 'side.z', 'vec3(b.x, b.y, 0.)', 'vLand.xy']] : [['p', '1.', 'vec3(b.x, 0., b.y)', 'vLand.xz']];
    return `  if (cover[${i}] > .003) { vec3 seen = vec3(0.), turn = vec3(0.); ${planes.map(([, w, to, at]) => `if (${w} > .02) { uv = ${at} * manners[${i}].z; ${l.normalMap ? `b = -(strewn(bump${i}, uv).xy * 2. - 1.) * manners[${i}].w;` : `b = (texture2D(grains, uv * .31).ba + texture2D(grains, uv * 1.7 + .37).ba - 1.) * -manners[${i}].y;`}
      ${l.map ? `c = strewn(map${i}, uv).rgb * (.72 + .56 * wide) * colors[${i}];` : `g = texture2D(grains, uv * .31); c = mix(colors[${i}], others[${i}], clamp((wide + middle - 1.) * 1.3 + .4 + (g.y - .5) * .9, 0., 1.)) * (.7 + .6 * texture2D(grains, uv * 1.7 + .37).y);`} seen += c * ${w}; turn += ${to} * ${w}; }`).join(' ')}
    sum += seen * cover[${i}]; bend += turn * cover[${i}]; rough += manners[${i}].x * cover[${i}]; }`; }).join('\n')}
  if (lie.z > .003) { vec4 s1 = texture2D(grains, p * .33), s2 = texture2D(grains, p * .9 + .3); float edge = smoothstep(.25, .75, lie.z + (s1.y - .5) * .5); sum = mix(sum, mix(vec3(.16, .15, .13), vec3(.34, .32, .28), smoothstep(.35, .7, s1.y * .6 + s2.y * .4)), edge); bend = mix(bend, vec3(s1.z + s2.z - 1., 0., s1.w + s2.w - 1.) * -1.3, edge); } // the bed of a river (river.js)
  sum *= 1. - .38 * lie.w; rough = mix(rough, .45, lie.w * .8);
#ifdef ENGINE_LYING
  sum *= 1. - lyingHere(p, distance(vLand, looker)).y;
#endif
  color *= sum; landNormal = normalize(n + bend * .55); weathered(color, rough, landNormal.y, (wide + middle) * .5);
  landPool = wet > .3 ? smoothstep(.0, .06, (wet - .3) * .32 + .26 - texture2D(grains, p * .031 + .2).x) * smoothstep(.985, .998, n.y) * (1. - snowed)${layers.map((l, i) => l.grass ? ` * (1. - cover[${i}])` : '').join('')} : 0.; color *= 1. - .55 * landPool; landRough = mix(rough, .05, landPool); landNormal = normalize(mix(landNormal, vec3(0., 1., 0.), landPool)); // water stands where it is level
}`;

// Only the points of the drawn net: where they are, and how far they have gone over to the coarser net.
const NET = `
attribute vec4 node; uniform vec3 centre; uniform float nearest; varying vec3 vLand;
vec3 landAt(vec2 g) {
  float step = node.w; ivec2 q = ivec2(node.xy + g * step + .5); vec2 p = vec2(q) * land.y - land.x; float h = heightOf(q), far = max(max(abs(p.x - centre.x), abs(p.y - centre.z)), centre.y) / (nearest * step), k = clamp((far - .8) / .18, 0., 1.);
  ivec2 odd = ivec2(mod(g + .5, 2.)) * int(step + .5); if (k > 0. && (odd.x | odd.y) != 0) h = mix(h, .5 * (heightOf(q + ivec2(odd.x, -odd.y)) + heightOf(q + ivec2(-odd.x, odd.y))), k); return vec3(p.x, h, p.y);
}`;
/** A material whose vertices follow the net. */
function follow(shader, uniforms) {
  Object.assign(shader.uniforms, uniforms); shader.vertexShader = shader.vertexShader.replace('#include <common>', `#include <common>\n${HEIGHTS}${NET}`).replace('#include <beginnormal_vertex>', 'vec3 spot = landAt(position.xz); vec3 objectNormal = normalAt(textureLod(slopes, ((spot.xz + land.x) / land.y + .5) / land.z, 0.).xy);').replace('#include <begin_vertex>', `${shader.vertexShader.includes('<beginnormal_vertex>') && !/USE_DISPLACEMENTMAP[\s\S]*<beginnormal_vertex>/.test(shader.vertexShader) ? '' : 'vec3 spot = landAt(position.xz);'} vec3 transformed = spot; vLand = spot;`);
}

const PLAN = {size: 1000, height: 0, spacing: null, layers: null, detail: 1, erosion: 0, seed: 1, shadow: true};
export class Terrain extends Object3D {
  /**
   * size: metres of a side (its middle is the object's place) or [width along x and z]; height: (x, z) => metres, a number, or {data, width}: a square of heights read row by row; spacing: metres between two points (null: size / 1024, at least half a metre).
   * layers: what the ground is, each over the ones before it: {kind: ${Object.keys(KINDS).join(' ')}, or color / map / normalMap / tile (metres of a picture) / roughness / bump; steeper, flatter (degrees), above, below (metres): a number or [begins, is full]; where: (x, z, height, slope) => 0..1; painted: true for paint(); grass: true or {height, width, density, color, distance}}.
   * detail: times as many triangles far away; erosion: 0..1: what rain does to hills in a long time; shadow: whether hills cast shadows.
   */
  constructor(options = {}) {
    super(); this.type = 'Terrain'; const o = this.settings = known(options, PLAN, 'Terrain'); number(o.size, 'size', 1, 16384); number(o.detail, 'detail', .25, 8); number(o.erosion, 'erosion', 0, 1);
    // A whole number of the largest pieces fits on a side.
    const wanted = o.size / (o.spacing === null ? Math.max(.5, o.size / 1024) : number(o.spacing, 'spacing', .05)); if (wanted > 4096) fail('TERRAIN_NUMBER', `size ${o.size} with spacing ${o.spacing} makes ${Math.round(wanted)} points on a side; at most 4096: make spacing larger`);
    this.top = Math.max(0, Math.floor(Math.log2(Math.max(1, wanted / PATCH / 4)))); const unit = PATCH << this.top, cells = this.cells = Math.max(unit, Math.round(wanted / unit) * unit), n = this.points = cells + 1; this.spacing = o.size / cells; this.half = o.size / 2; this.size = o.size;
    this.heights = new Float32Array(n * n); this.version = 0; this._eye = new Vector3(); this._box = _box; this._plants = []; this._listeners = []; this._rivers = [];
    const layers = (o.layers ?? [{kind: 'grass'}, {kind: 'rock', steeper: [30, 42]}]); if (!Array.isArray(layers) || !layers.length || layers.length > 8) fail('TERRAIN_LAYER', 'layers is a list of 1 to 8 layers'); let channels = 0, maps = 0;
    this.kinds = layers.map((given, i) => {
      const l = known(given, LAYER, `layer ${i}`), kind = KINDS[l.kind] ?? fail('TERRAIN_LAYER', `layer ${i}: kind is one of ${Object.keys(KINDS).join(', ')}`), who = `layer ${i}`; for (const k of ['map', 'normalMap']) if (l[k] && !l[k].isTexture) fail('TERRAIN_LAYER', `${who}: ${k} is a Texture`);
      const rules = rulesOf(l, who), channel = l.where || l.painted ? channels++ : -1; if (!i && (channel >= 0 || Object.values(rules).some(Boolean))) fail('TERRAIN_LAYER', 'the first layer lies everywhere: give the rules to the ones after it'); if (channels > 4) fail('TERRAIN_LAYER', 'at most 4 layers have where or painted'); maps += !!l.map + !!l.normalMap; if (maps > 8) fail('TERRAIN_LAYER', 'at most 8 pictures (map and normalMap) in all layers together');
      for (const k of ['map', 'normalMap']) if (l[k]) { l[k].wrapS = l[k].wrapT = RepeatWrapping; if (l[k].anisotropy < 4) l[k].anisotropy = 8; }
      const plain = !!l.map && l.color === null; return {name: l.name ?? l.kind, kind: l.kind, map: l.map, normalMap: l.normalMap, color: new Color(plain ? '#ffffff' : l.color ?? kind.color), other: new Color(l.other ?? (l.color ? new Color(l.color).multiplyScalar(.72) : kind.other)), manner: new Vector4(number(l.roughness ?? kind.roughness, `${who}: roughness`, 0, 1), number(l.bump ?? kind.bump, `${who}: bump`, 0) * 1, 1 / number(l.tile ?? kind.tile, `${who}: tile`, .01), number(l.bump ?? 1, `${who}: bump`, 0)), rules, where: l.where, painted: l.painted, channel, grass: l.grass};
    });
    this.paintings = new Uint8Array(n * n * 4); this._fill(o.height); if (o.erosion) erode(this.heights, n, this.spacing, o.erosion, o.seed);
    const texture = (data, format, type, linear) => { const t = new DataTexture(data, n, n, format, type); if (linear) { t.magFilter = LinearFilter; t.minFilter = LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 4; } else t.magFilter = t.minFilter = NearestFilter; return t; };
    this._slopes = new Uint16Array(n * n * 4); const u = this.uniforms = {heights: {value: texture(this.heights, RedFormat, FloatType)}, slopes: {value: texture(this._slopes, RGBAFormat, HalfFloatType, true)}, painted: {value: texture(this.paintings, RGBAFormat, UnsignedByteType, true)}, grains: {value: grains()}, land: {value: new Vector4(this.half, this.spacing, n, 1 / o.size)}, centre: {value: new Vector3()}, nearest: {value: NEAR * this.spacing * o.detail}, landTime: {value: 0}, wind: {value: new Vector3(.94, .34, 3)}, treads: {value: Array.from({length: 8}, () => new Vector3())}, wet: {value: 0}, snowed: {value: 0}, skylight: {value: new Color(.35, .45, .6)}, looker: {value: new Vector3()}, shown: {value: new Vector4()}, ...lyingUniforms()}; // wet, snowed, skylight: sky.js
    const look = {colors: {value: this.kinds.map(l => l.color)}, others: {value: this.kinds.map(l => l.other)}, manners: {value: this.kinds.map(l => l.manner)}}; this.kinds.forEach((l, i) => { if (l.map) look[`map${i}`] = {value: l.map}; if (l.normalMap) look[`bump${i}`] = {value: l.normalMap}; });
    this._cover = HEIGHTS + coverCode(this.kinds); this._look = look; this._measure();
    // The net: one square piece, drawn in many places and sizes.
    const g = this._geometry = new InstancedBufferGeometry(), side = PATCH + 1, at = new Float32Array(side * side * 3), index = []; for (let j = 0, k = 0; j < side; j++) for (let i = 0; i < side; i++, k += 3) { at[k] = i; at[k + 2] = j; } for (let j = 0; j < PATCH; j++) for (let i = 0; i < PATCH; i++) { const a = j * side + i; index.push(a, a + side, a + 1, a + 1, a + side, a + side + 1); }
    g.setAttribute('position', new BufferAttribute(at, 3)); g.setAttribute('normal', new BufferAttribute(new Float32Array(at.length).fill(1), 3)); g.setIndex(index); this._nodes = new InstancedBufferAttribute(new Float32Array(4 * 1024), 4); this._nodes.setUsage(35048); g.setAttribute('node', this._nodes); g.instanceCount = 0; g.boundingSphere = new Sphere(new Vector3(), Infinity);
    const material = this.material = hooked(new MeshStandardMaterial({roughness: 1, metalness: 0}), shader => {
      follow(shader, {...u, ...look}); shader.fragmentShader = shader.fragmentShader.replace('#include <common>', `#include <common>\n${this._cover}${LOOK(this.kinds)}`).replace('#include <map_fragment>', 'landLook(diffuseColor.rgb);').replace('#include <roughnessmap_fragment>', 'float roughnessFactor = landRough;').replace('#include <normal_fragment_begin>', 'vec3 normal = normalize((viewMatrix * vec4(landNormal, 0.)).xyz); vec3 nonPerturbedNormal = normal;').replace('#include <emissivemap_fragment>', '#include <emissivemap_fragment>\n  { float away = 1. - max(dot(normal, normalize(vViewPosition)), 0.); totalEmissiveRadiance += skylight * (landPool * (.03 + .8 * pow(away, 4.)) + wet * .06 * pow(away, 3.)); }');
    }, 'engine-terrain-' + coverCode(this.kinds) + this.kinds.map(l => `${!!l.map}${!!l.normalMap}`));
    const mesh = this.mesh = new Mesh(g, material); mesh.name = 'ground'; mesh.frustumCulled = false; mesh.receiveShadow = true; mesh.castShadow = !!o.shadow; mesh.userData.solid = false; mesh.userData.navigation = false; mesh.raycast = () => {}; this.add(mesh); this.castShadow = !!o.shadow;
    mesh.customDepthMaterial = hooked(new MeshDepthMaterial({depthPacking: RGBADepthPacking}), s => follow(s, u), 'engine-terrain-depth'); mesh.customDistanceMaterial = hooked(new MeshDistanceMaterial(), s => follow(s, u), 'engine-terrain-distance');
    this._treads = []; this._inView = 0; this._drawn = 0; mesh.onBeforeRender = (renderer, scene, camera) => { this._renderer = renderer; g.instanceCount = camera === this._camera ? this._inView : this._drawn; }; mesh.userData.ownShape = true; mesh.onBeforeShadow = () => { g.instanceCount = this._drawn; };
    this.kinds.forEach((l, i) => { if (l.grass) this._grow(new Grass(this, i, l.grass)); });
  }
  get isTerrain() { return true; }
  _fill(height) {
    const {points: n, spacing: s, half, heights: h} = this;
    if (typeof height === 'number') { h.fill(number(height, 'height')); return; }
    if (typeof height === 'function') { for (let j = 0, k = 0; j < n; j++) for (let i = 0; i < n; i++, k++) { const y = height(i * s - half, j * s - half); if (!Number.isFinite(y)) fail('TERRAIN_HEIGHT', `height(${(i * s - half).toFixed(1)}, ${(j * s - half).toFixed(1)}) gave ${y}`); h[k] = y; } return; }
    const {data, width} = height ?? {}; if (!data?.length || !(width >= 2) || data.length < width * width) fail('TERRAIN_HEIGHT', 'height is (x, z) => metres, a number, or {data, width}: width x width heights in metres');
    for (let j = 0, k = 0; j < n; j++) for (let i = 0; i < n; i++, k++) { const x = i / (n - 1) * (width - 1), y = j / (n - 1) * (width - 1), I = Math.min(width - 2, Math.floor(x)), J = Math.min(width - 2, Math.floor(y)), a = x - I, b = y - J, at = (p, q) => data[q * width + p]; h[k] = (at(I, J) * (1 - a) + at(I + 1, J) * a) * (1 - b) + (at(I, J + 1) * (1 - a) + at(I + 1, J + 1) * a) * b; if (!Number.isFinite(h[k])) fail('TERRAIN_HEIGHT', `data gave ${h[k]}`); }
  }
  /** Slopes, what the layers ask for with where, and the lowest and highest point of every piece: of the points i0..i1, j0..j1. */
  _measure(i0 = 0, j0 = 0, i1 = this.points - 1, j1 = this.points - 1) {
    const {points: n, spacing: s, half, heights: h, _slopes: to, paintings: paint} = this, asked = this.kinds.filter(l => l.where); i0 = Math.max(0, i0 - 1); j0 = Math.max(0, j0 - 1); i1 = Math.min(n - 1, i1 + 1); j1 = Math.min(n - 1, j1 + 1);
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) {
      const k = j * n + i, l = i ? k - 1 : k, r = i < n - 1 ? k + 1 : k, u = j ? k - n : k, d = j < n - 1 ? k + n : k, x = (h[r] - h[l]) / ((r - l) * s), z = (h[d] - h[u]) / ((d - u) / n * s); to[k * 4] = DataUtils.toHalfFloat(clamp(x, -60, 60)); to[k * 4 + 1] = DataUtils.toHalfFloat(clamp(z, -60, 60));
      for (const l of asked) paint[k * 4 + l.channel] = 255 * clamp(l.where(i * s - half, j * s - half, h[k], Math.atan(Math.hypot(x, z)) * DEGREES), 0, 1);
    }
    // lowest and highest: level 0 has a pair for each piece of PATCH cells, each next level for 2 x 2 of them
    const levels = this._bounds ??= Array.from({length: this.top + 1}, (_, l) => { const w = this.cells / (PATCH << l); return {w, low: new Float32Array(w * w), high: new Float32Array(w * w)}; });
    { const {w, low, high} = levels[0]; for (let b = Math.floor(Math.max(0, j0 - 1) / PATCH); b <= Math.min(w - 1, Math.floor(j1 / PATCH)); b++) for (let a = Math.floor(Math.max(0, i0 - 1) / PATCH); a <= Math.min(w - 1, Math.floor(i1 / PATCH)); a++) { let min = Infinity, max = -Infinity; for (let j = b * PATCH; j <= (b + 1) * PATCH; j++) for (let i = a * PATCH; i <= (a + 1) * PATCH; i++) { const v = h[j * n + i]; if (v < min) min = v; if (v > max) max = v; } low[b * w + a] = min; high[b * w + a] = max; } }
    for (let l = 1; l < levels.length; l++) { const {w, low, high} = levels[l], p = levels[l - 1]; for (let b = 0; b < w; b++) for (let a = 0; a < w; a++) { const k = 2 * b * p.w + 2 * a, all = [k, k + 1, k + p.w, k + p.w + 1]; low[b * w + a] = Math.min(...all.map(i => p.low[i])); high[b * w + a] = Math.max(...all.map(i => p.high[i])); } }
    const last = levels.at(-1); this.lowest = last.low.reduce((a, b) => Math.min(a, b)); this.highest = last.high.reduce((a, b) => Math.max(a, b)); this.version++; this._shape = null; for (const k of ['heights', 'slopes', 'painted']) this.uniforms[k].value.needsUpdate = true;
  }
  _grow(p) { this._plants.push(p); if (this._shown) p.revealed?.(); this.add(p); this._shape = null; if (p.solid) for (const r of this._rivers) r.refresh(); return p; }
  /** Copies of an Object3D, or of a list of them, `spacing` metres apart wherever the rules hold (the words of a layer: steeper, flatter, above, below, where; on: names of layers). See PLANT in plants.js. */
  plant(things, options) { return this._grow(new Plants(this, things, options)); }
  /** Grass gives way to this Object3D, `radius` metres round it. At most 8 of them; radius 0 ends it. */
  tread(object, radius = .5) { number(radius, 'radius', 0); this._treads = this._treads.filter(t => t.object !== object); if (radius) { if (this._treads.length === 8) fail('TERRAIN_NUMBER', 'tread: at most 8 objects'); this._treads.push({object, radius}); } return this; }
  /** This lies on the ground: something to pick up, a bench, a box. Grass gives way round it (clear: metres), along its longer side, and the ground beneath it is dark (shadow: 0..1).
   * Lifted, hidden or taken out of the scene it has no shadow any more, by itself; laid down elsewhere it has its place there. Both 0 ends it. For what walks about: tread. */
  lay(object, options = {}) { const l = this._lying ??= new Lying(this); for (const o of [object].flat()) l.set(o, options); if (!this.material.defines.ENGINE_LYING) for (const m of [this.material, ...this._plants.filter(p => p.isGrass).map(p => p.material)]) { m.defines.ENGINE_LYING = 1; m.needsUpdate = true; } return this; }
  /** Leaves between the camera and this Object3D go, tuft by tuft, and those right before the camera too; trunks stay. height: metres of it, its middle is kept in sight; radius: metres round that. null ends it. */
  reveal(object, options = {}) {
    if (object === null) { this._shown = null; this.uniforms.shown.value.w = 0; return this; } if (!object?.isObject3D) fail('TERRAIN_OBJECT', 'reveal(object, {radius, height}): an Object3D, or null'); const o = known(options, {radius: 1.1, height: 1.7}, 'reveal()'); number(o.radius, 'reveal: radius', .01); number(o.height, 'reveal: height', 0); this._shown = {object, ...o}; for (const p of this._plants) p.revealed?.(); return this;
  }
  /** Where the wind blows to, [x, z], and metres a second: for grass and leaves. */
  setWind(direction, speed) { const l = Math.hypot(direction[0], direction[1]) || 1; this.uniforms.wind.value.set(direction[0] / l, direction[1] / l, number(speed, 'speed', 0, 60)); return this; }
  _tell(x, z, r) { for (const p of this._plants) p.changed(x, z, r); for (const l of this._listeners) l(x, z, r); }
  /** Lowest and highest ground of a square of the land's space. */
  _between(x, z, size) { const {w, low, high} = this._bounds[0], d = PATCH * this.spacing, f = v => clamp(Math.floor((v + this.half) / d), 0, w - 1); let a = Infinity, b = -Infinity; for (let j = f(z); j <= f(z + size); j++) for (let i = f(x); i <= f(x + size); i++) { a = Math.min(a, low[j * w + i]); b = Math.max(b, high[j * w + i]); } return [a, b]; }
  _slope(x, z) { const s = this.spacing; return Math.atan(Math.hypot(this._height(x + s, z) - this._height(x - s, z), this._height(x, z + s) - this._height(x, z - s)) / (2 * s)) * DEGREES; }
  // ---- asking ----
  _cell(x, z) { const g = this.points - 1.0001, a = clamp((x + this.half) / this.spacing, 0, g), b = clamp((z + this.half) / this.spacing, 0, g); return [Math.floor(a), Math.floor(b), a % 1, b % 1]; }
  /** Whether (x, z) of the world lies on this land. */
  contains(x, z) { const p = this._in(x, z); return Math.abs(p.x) <= this.half && Math.abs(p.z) <= this.half; }
  _in(x, z) { this.updateWorldMatrix(true, false); const e = this.matrixWorld.elements; return _v.set(x - e[12], 0, z - e[14]); }
  /** Height of the ground at (x, z) of the world, as it is seen near the camera and walked on. Beyond the edge: that of the edge. */
  heightAt(x, z) { const p = this._in(x, z); return this._height(p.x, p.z) + this.matrixWorld.elements[13]; }
  _height(x, z) { const [i, j, u, v] = this._cell(x, z), n = this.points, h = this.heights, k = j * n + i, b = h[k + 1], c = h[k + n]; if (u + v < 1) return h[k] + (b - h[k]) * u + (c - h[k]) * v; const d = h[k + n + 1]; return d + (c - d) * (1 - u) + (b - d) * (1 - v); }
  /** The way up from the ground at (x, z). */
  normalAt(x, z, target = new Vector3()) { const p = this._in(x, z), s = this.spacing, X = p.x, Z = p.z; return target.set(this._height(X - s, Z) - this._height(X + s, Z), 2 * s, this._height(X, Z - s) - this._height(X, Z + s)).normalize(); }
  /** Degrees. */
  slopeAt(x, z) { return Math.acos(clamp(this.normalAt(x, z, _eye).y, -1, 1)) * DEGREES; }
  /** 0..1: how much of a layer (its name or number) is at (x, z), without the ragged edge that is drawn. */
  layerAt(layer, x, z) {
    const at = typeof layer === 'number' ? layer : this.kinds.findIndex(l => l.name === layer); if (!this.kinds[at]) fail('TERRAIN_LAYER', `there is no layer '${layer}'. There are ${this.kinds.map(l => l.name).join(', ')}`); const y = this.heightAt(x, z) - this.matrixWorld.elements[13], slope = this.slopeAt(x, z), p = this._in(x, z), [i, j] = this._cell(p.x, p.z), k = (j * this.points + i) * 4; let part = 0;
    this.kinds.forEach((l, n) => { const a = n ? ruled(l.rules, y, slope) * (l.channel >= 0 ? smooth(.3, .7, this.paintings[k + l.channel] / 255) : 1) : 1; part = n === at ? a : part * (1 - a); }); return part;
  }
  raycast(raycaster, hits) { const {origin: o, direction: d} = raycaster.ray, e = this.matrixWorld.elements, t = this._cut(o.x - e[12], o.y - e[13], o.z - e[14], d, raycaster.near, Math.min(raycaster.far, 1e5)); if (t === Infinity) return; const point = raycaster.ray.at(t, new Vector3()); hits.push({distance: t, point, object: this, normal: this.normalAt(point.x, point.z), face: null}); }
  /** 0..1: how far one sees from (x, y, z) of the world along (dx, dy, dz) before the ground, a trunk or a stone is in the way. */
  sight(x, y, z, dx, dy, dz) { this.updateWorldMatrix(true, false); const e = this.matrixWorld.elements, l = Math.hypot(dx, dy, dz); if (!l) return 1; const ox = x - e[12], oy = y - e[13], oz = z - e[14], d = new Vector3(dx / l, dy / l, dz / l); let t = Math.min(l, this._cut(ox, oy, oz, d, 0, l)); for (const p of this._plants) if (p.solid) t = p.cut(ox, oy, oz, d, t); return t / l; }
  /** Metres along a ray of the land's space to the ground, or Infinity. */
  _cut(ox, oy, oz, direction, from, far) {
    const h = this.half; let t = from, end = far;
    for (const [o, d] of [[ox, direction.x], [oz, direction.z]]) { if (Math.abs(d) < 1e-9) { if (Math.abs(o) > h) return Infinity; continue; } const a = (-h - o) / d, b = (h - o) / d; t = Math.max(t, Math.min(a, b)); end = Math.min(end, Math.max(a, b)); }
    if (Math.abs(direction.y) > 1e-9) { const a = (this.lowest - .01 - oy) / direction.y, b = (this.highest + .01 - oy) / direction.y; t = Math.max(t, Math.min(a, b)); end = Math.min(end, Math.max(a, b)); } if (!(t <= end)) return Infinity;
    const over = s => oy + direction.y * s - this._height(ox + direction.x * s, oz + direction.z * s), flat = Math.hypot(direction.x, direction.z); let was = over(t), a = t; if (was < 0) return Infinity; // from below nothing is hit, as with a mesh seen from behind
    while (a < end) { const b = Math.min(end, a + Math.max(this.spacing * .5 / Math.max(flat, .05), was * .3 / (1 + 4 * flat))), now = over(b); if (now <= 0) { let lo = a, hi = b; for (let k = 0; k < 30; k++) { const m = (lo + hi) / 2; if (over(m) > 0) lo = m; else hi = m; } return hi; } if (b >= end) break; a = b; was = now; } return Infinity;
  }
  // ---- changing ----
  _area(x, z, r) { const p = this._in(x, z), s = this.spacing, f = v => Math.ceil((v + this.half) / s), g = v => Math.floor((v + this.half) / s), n = this.points - 1; return {x: p.x, z: p.z, i0: Math.max(0, f(p.x - r)), i1: Math.min(n, g(p.x + r)), j0: Math.max(0, f(p.z - r)), j1: Math.min(n, g(p.z + r))}; }
  /** Changes the ground within `radius` of (x, z): change(height, distance, x, z) gives the new height. Everything that stands on it follows. */
  shape(x, z, radius, change) {
    number(radius, 'radius', 0); if (typeof change !== 'function') fail('TERRAIN_HEIGHT', 'shape(x, z, radius, change): change is (height, distance, x, z) => height'); const a = this._area(x, z, radius), n = this.points, s = this.spacing, h = this.heights; if (a.i1 < a.i0 || a.j1 < a.j0) return this;
    for (let j = a.j0; j <= a.j1; j++) for (let i = a.i0; i <= a.i1; i++) { const X = i * s - this.half, Z = j * s - this.half, d = Math.hypot(X - a.x, Z - a.z); if (d > radius) continue; const y = change(h[j * n + i], d, x + X - a.x, z + Z - a.z); if (!Number.isFinite(y)) fail('TERRAIN_HEIGHT', `change gave ${y}`); h[j * n + i] = y; }
    this._measure(a.i0, a.j0, a.i1, a.j1); this._tell(x, z, radius); return this;
  }
  /** A level place for a house: flat within `radius`, then `edge` metres down or up to what was there. */
  flatten(x, z, radius, {height = this.heightAt(x, z) - this.matrixWorld.elements[13], edge = radius} = {}) { number(height, 'height'); number(edge, 'edge', 0); return this.shape(x, z, radius + edge, (y, d) => y + (height - y) * (d <= radius ? 1 : 1 - smooth(radius, radius + edge, d))); }
  /** Lays a painted layer (painted: true) within `radius` of (x, z); amount 1 lays it, 0 takes it away. */
  paint(layer, x, z, radius, amount = 1) {
    const l = this.kinds.find((l, i) => l.name === layer || i === layer); if (!l?.painted) fail('TERRAIN_LAYER', `paint: no layer '${layer}' with painted: true`); number(radius, 'radius', 0); number(amount, 'amount', 0, 1); const a = this._area(x, z, radius * 1.25), n = this.points, s = this.spacing;
    for (let j = a.j0; j <= a.j1; j++) for (let i = a.i0; i <= a.i1; i++) { const k = (j * n + i) * 4 + l.channel, w = 1 - smooth(radius * .75, radius * 1.25, Math.hypot(i * s - this.half - a.x, j * s - this.half - a.z)), v = this.paintings[k]; this.paintings[k] = amount > v / 255 ? Math.max(v, 255 * amount * w) : v + (255 * amount - v) * w; }
    this.uniforms.painted.value.needsUpdate = true; this.version++; this._shape = null; this._tell(x, z, radius * 1.25); return this;
  }
  /** A road or a dry bed along points ([x, z] or Vector3): the ground beside it becomes level across, and a painted layer is laid. */
  road(points, {width = 4, edge = width, layer = null, depth = 0} = {}) {
    const p = points.map(q => q.isVector3 ? [q.x, q.z] : q); if (p.length < 2) fail('TERRAIN_NUMBER', 'road: at least 2 points'); number(width, 'width', .01); const way = curve(p, Math.max(this.spacing, width / 3)), y = way.map(([x, z]) => this.heightAt(x, z) - this.matrixWorld.elements[13]);
    for (let k = 0; k < 6; k++) for (let i = 1; i < y.length - 1; i++) y[i] = (y[i - 1] + 2 * y[i] + y[i + 1]) / 4; const reach = width / 2 + edge, n = this.points, s = this.spacing, best = new Map(), {x: ox, z: oz} = this._in(0, 0);
    for (let q = 0; q + 1 < way.length; q++) { const [ax, az] = way[q], [bx, bz] = way[q + 1], dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz || 1, a = this._area((ax + bx) / 2, (az + bz) / 2, reach + Math.sqrt(l) / 2); for (let j = a.j0; j <= a.j1; j++) for (let i = a.i0; i <= a.i1; i++) { const X = i * s - this.half - ox, Z = j * s - this.half - oz, t = clamp(((X - ax) * dx + (Z - az) * dz) / l, 0, 1), d = Math.hypot(X - ax - t * dx, Z - az - t * dz), k = j * n + i, w = best.get(k); if (d <= reach && !(w && w[0] <= d)) best.set(k, [d, y[q] + (y[q + 1] - y[q]) * t]); } }
    for (const [k, [d, at]] of best) this.heights[k] += (at - depth * (1 - smooth(width * .15, width * .55, d)) - this.heights[k]) * (1 - smooth(width / 2, reach, d)); this._measure(); if (layer !== null) for (const [x, z] of way) this.paint(layer, x, z, width / 2); this._tell(0, 0, Infinity); return this;
  }
  // ---- drawing ----
  /** Every frame, after the camera moved. seconds: for the wind in the grass and leaves. */
  update(camera, seconds = 1 / 60) {
    if (!camera?.isCamera) fail('TERRAIN_CAMERA', 'update(camera, seconds): the camera that is rendered with'); this._camera = camera; this.updateWorldMatrix(true, false); camera.updateWorldMatrix(true, false); const u = this.uniforms, eye = this._eye.setFromMatrixPosition(camera.matrixWorld).applyMatrix4(_m.copy(this.matrixWorld).invert()); u.landTime.value += seconds; const above = Math.max(0, eye.y - this._height(eye.x, eye.z)); u.centre.value.set(eye.x, above, eye.z); u.looker.value.copy(eye); this._lying?.update(eye); if (this._shown) { const {object, radius, height} = this._shown; object.getWorldPosition(_v); u.shown.value.set(_v.x, _v.y + height * .55, _v.z, radius); }
    _frustum.setFromProjectionMatrix(_m.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse).multiply(this.matrixWorld)); const near = u.nearest.value, s = this.spacing, half = this.half, seen = [], rest = [];
    const visit = (l, a, b) => {
      const {w, low, high} = this._bounds[l], size = (PATCH << l) * s, k = b * w + a, x = a * size - half, z = b * size - half; _box.min.set(x, low[k], z); _box.max.set(x + size, high[k], z + size);
      if (l > 0 && Math.max(x - eye.x, eye.x - x - size, z - eye.z, eye.z - z - size, above) < near * 2 ** (l - 1)) { for (let q = 0; q < 4; q++) visit(l - 1, 2 * a + (q & 1), 2 * b + (q >> 1)); return; } (_frustum.intersectsBox(_box) ? seen : rest).push(a * (PATCH << l), b * (PATCH << l), 0, 1 << l);
    };
    const {w} = this._bounds[this.top]; for (let b = 0; b < w; b++) for (let a = 0; a < w; a++) visit(this.top, a, b); this._inView = seen.length / 4; this._drawn = this._inView + rest.length / 4;
    if (this._drawn * 4 > this._nodes.array.length) { this._nodes = new InstancedBufferAttribute(new Float32Array(this._drawn * 8), 4); this._nodes.setUsage(35048); this._geometry.setAttribute('node', this._nodes); this._geometry._maxInstanceCount = undefined; } this._nodes.array.set(seen); this._nodes.array.set(rest, seen.length); this._nodes.needsUpdate = true; this._geometry.instanceCount = this._drawn;
    const e = this.matrixWorld.elements; u.treads.value.forEach((v, i) => { const t = this._treads[i]; if (!t) { v.z = 0; return; } t.object.getWorldPosition(_v); v.set(_v.x - e[12], _v.z - e[14], Math.abs(_v.y - e[13] - this._height(_v.x - e[12], _v.z - e[14])) < 1.2 ? t.radius : 0); });
    for (const p of this._plants) p.update(camera, seconds, eye, _frustum);
  }
  /** Triangles of the ground in the picture, and all that shadows may need. */
  get triangles() { return [this._inView, this._drawn].map(n => n * PATCH * PATCH * 2); }
  /** What Character, Legs, Limbs and FollowCamera ask: the triangles under a box, made when they are asked for. */
  get solid() { return this._shape ??= new Under(this); }
  /** A plain Mesh of a part of the ground, not in any scene: for NavMesh (trunks and stones are in it as things in the way) or other libraries. Its size is `size` metres round (x, z). */
  part(x = 0, z = 0, size = this.size, step = this.spacing, {solids = true, lower = false} = {}) {
    const n = Math.max(1, Math.round(size / Math.max(step, this.spacing))); if (n > 1500) fail('TERRAIN_NUMBER', `part: ${n} x ${n} squares; give a smaller size or a larger step`); const p = this._in(x, z).clone(), at = new Float32Array((n + 1) ** 2 * 3), index = new Uint32Array(n * n * 6); for (let j = 0, k = 0; j <= n; j++) for (let i = 0; i <= n; i++, k += 3) { const X = clamp(p.x + (i / n - .5) * size, -this.half, this.half), Z = clamp(p.z + (j / n - .5) * size, -this.half, this.half); at[k] = X; at[k + 1] = lower ? this._least(X, Z, size / n) : this._height(X, Z); at[k + 2] = Z; } for (let j = 0, k = 0; j < n; j++) for (let i = 0; i < n; i++) { const a = j * (n + 1) + i, b = a + n + 1; index.set([a, b, a + 1, a + 1, b, b + 1], k); k += 6; }
    const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(at, 3)); g.setIndex(new BufferAttribute(index, 1)); g.computeVertexNormals(); const m = new Mesh(g, new MeshStandardMaterial()); m.name = 'part of the ground'; this.matrixWorld.decompose(m.position, m.quaternion, m.scale); m.updateMatrixWorld(true);
    if (solids) { const box = new Box3(new Vector3(p.x - size / 2, -Infinity, p.z - size / 2), new Vector3(p.x + size / 2, Infinity, p.z + size / 2)), all = []; for (const q of this._plants) if (q.solid) q.solidsIn(box, (...v) => all.push(...v)); if (all.length) { const s = new Mesh(new BufferGeometry().setAttribute('position', new BufferAttribute(new Float32Array(all), 3)), m.material); s.name = 'trunks and stones'; s.userData.navigation = 'block'; m.add(s); s.updateMatrixWorld(true); } } return m;
  }
  /** The lowest ground within `r` metres along x and z: a coarse net of these lies under the fine one everywhere. */
  _least(x, z, r) { const s = this.spacing, n = this.points - 1, f = v => clamp(Math.floor((v + this.half) / s), 0, n), g = v => clamp(Math.ceil((v + this.half) / s), 0, n); let y = Infinity; for (let j = f(z - r); j <= g(z + r); j++) for (let i = f(x - r); i <= g(x + r); i++) y = Math.min(y, this.heights[j * this.points + i]); return y; }
  /** What hides things behind hills (Occlusion asks for it): few triangles, all of them under the ground. */
  get hider() { if (this._hides !== this.version) { this._hides = this.version; const m = this.part(this.matrixWorld.elements[12], this.matrixWorld.elements[14], this.size, this.size / 64, {solids: false, lower: true}); m.material.dispose(); this._hider = m.geometry; } return this._hider; }
  /** A standing body of cannon-es for the ground: world.addBody(land.body(CANNON)). */
  body(CANNON, {x = 0, z = 0, size = this.size, step = this.spacing} = {}) {
    if (!CANNON?.Heightfield) fail('TERRAIN_BODY', "body(CANNON): give the whole module of cannon-es, as import * as CANNON makes it"); const n = Math.max(1, Math.round(size / step)), d = size / n, p = this._in(x, z).clone(), data = Array.from({length: n + 1}, (_, i) => Array.from({length: n + 1}, (_, j) => this._height(p.x - size / 2 + i * d, p.z + size / 2 - j * d)));
    const body = new CANNON.Body({mass: 0, shape: new CANNON.Heightfield(data, {elementSize: d})}), e = this.matrixWorld.elements; body.quaternion.setFromEuler(-Math.PI / 2, 0, 0); body.position.set(e[12] + p.x - size / 2, e[13], e[14] + p.z + size / 2); return body;
  }
  dispose() { this._lying?.dispose(); for (const p of this._plants) p.dispose(); this._geometry.dispose(); this.material.dispose(); this.mesh.customDepthMaterial.dispose(); this.mesh.customDistanceMaterial.dispose(); for (const k of ['heights', 'slopes', 'painted']) this.uniforms[k].value.dispose(); }
}

/** The ground as character.js knows its shapes: `count`, `box`, `at` (nine numbers a triangle) and find(box, call). A triangle is written when it is asked for. */
class Under {
  constructor(land) { this.land = land; this.count = land.cells ** 2 * 2; this.at = new Float32Array(9 * 64); this.next = 0; this.box = new Box3(new Vector3(-land.half, land.lowest, -land.half), new Vector3(land.half, land.highest, land.half)); this.solids = land._plants.filter(p => p.solid); for (const p of this.solids) this.box.max.y = Math.max(this.box.max.y, p.highest); }
  give(call, ...v) { const k = this.next = (this.next + 1) % 64; this.at.set(v, 9 * k); call(k); }
  find(box, call) {
    if (!box.intersectsBox(this.box)) return; const l = this.land, {spacing: s, half: d, cells, points: n, heights: h} = l, f = v => clamp(Math.floor((v + d) / s), 0, cells - 1), i1 = f(box.max.x), j1 = f(box.max.z);
    for (let j = f(box.min.z); j <= j1; j++) for (let i = f(box.min.x); i <= i1; i++) { const k = j * n + i, a = h[k], b = h[k + 1], c = h[k + n], e = h[k + n + 1]; if (Math.min(a, b, c, e) > box.max.y || Math.max(a, b, c, e) < box.min.y) continue; const x = i * s - d, z = j * s - d; this.give(call, x, a, z, x, c, z + s, x + s, b, z); this.give(call, x + s, b, z, x, c, z + s, x + s, e, z + s); }
    for (const p of this.solids) p.solidsIn(box, (...v) => this.give(call, ...v));
  }
}

/** Rain: drops run down, take soil where they are fast and leave it where they are slow (after H. T. Beyer). */
function erode(h, n, spacing, amount, seed) {
  const random = dice(seed + 77), drops = Math.round(n * n * .35 * amount), hs = 1 / spacing, at = new Float32Array(n * n); for (let i = 0; i < h.length; i++) at[i] = h[i] * hs; const brush = []; for (let y = -2; y <= 2; y++) for (let x = -2; x <= 2; x++) { const w = 2.6 - Math.hypot(x, y); if (w > 0) brush.push([x, y, w]); } const all = brush.reduce((a, b) => a + b[2], 0); for (const b of brush) b[2] /= all;
  for (let d = 0; d < drops; d++) {
    let x = 3 + random() * (n - 7), y = 3 + random() * (n - 7), dx = 0, dy = 0, speed = 1, water = 1, load = 0;
    for (let step = 0; step < 40; step++) {
      const i = Math.floor(x), j = Math.floor(y), u = x - i, v = y - j, k = j * n + i, a = at[k], b = at[k + 1], c = at[k + n], e = at[k + n + 1], gx = (b - a) * (1 - v) + (e - c) * v, gy = (c - a) * (1 - u) + (e - b) * u, was = a * (1 - u) * (1 - v) + b * u * (1 - v) + c * (1 - u) * v + e * u * v;
      dx = dx * .08 - gx * .92; dy = dy * .08 - gy * .92; const l = Math.hypot(dx, dy); if (l < 1e-7) break; dx /= l; dy /= l; x += dx; y += dy; if (x < 3 || y < 3 || x > n - 5 || y > n - 5) break;
      const I = Math.floor(x), J = Math.floor(y), U = x - I, V = y - J, K = J * n + I, fall = at[K] * (1 - U) * (1 - V) + at[K + 1] * U * (1 - V) + at[K + n] * (1 - U) * V + at[K + n + 1] * U * V - was, can = Math.max(-fall, .008) * speed * water * 4;
      if (load > can || fall > 0) { const put = fall > 0 ? Math.min(fall, load) : (load - can) * .3; load -= put; for (const [p, q, w] of brush) at[k + q * n + p] += put * w; }
      else { const take = Math.min((can - load) * .3, -fall); load += take; for (const [p, q, w] of brush) at[k + q * n + p] -= take * w; }
      speed = Math.sqrt(Math.max(0, speed * speed - fall * 4)); water *= .985; if (speed === 0) break;
    }
  }
  for (let r = 0; r < 2; r++) for (let j = 1; j < n - 1; j++) for (let i = 1; i < n - 1; i++) { const k = j * n + i, mean = (at[k - 1] + at[k + 1] + at[k - n] + at[k + n]) / 4; at[k] += (mean - at[k]) * .5; } // rubs off needles of one point
  for (let i = 0; i < h.length; i++) h[i] = at[i] * spacing;
}
