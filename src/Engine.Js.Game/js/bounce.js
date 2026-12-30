// Light that surfaces give to each other: a red wall reddens the floor beside it, a room is lit by its window, under a roof it is dark.
//
//   import {Bounce} from '../js/engine/bounce.js';
//   const bounce = new Bounce(renderer, scene);      // when the scene has been built
//   each frame, before renderer.render(scene, camera):   bounce.update(camera);
//
// AmbientLight, HemisphereLight, LightProbe and scene.environment stay in the scene and become the sky: their light comes only from where there is no wall.
// All else is worked out: a grid of points looks around with rays and takes the light of lamps, sun, sky and glowing surfaces; every lit material of the scene, moving things too, takes its
// indirect light from the points around it. When a lamp, the sun or a wall changes, the light follows, in the exe within about a second. The materials stay as they are.
// WebGLRenderer; plain three.js: the same in a browser. Docs: spec/js-bounce-v1.md.
import {BackSide, BufferAttribute, BufferGeometry, Camera, Color, CubeCamera, DataArrayTexture, DataUtils, DoubleSide, FloatType, HalfFloatType, LinearFilter, Matrix4, Mesh, NoBlending, NoToneMapping, RGBAFormat, Scene, ShaderChunk, ShaderLib, ShaderMaterial, UniformsLib, Vector3, Vector4, WebGLCubeRenderTarget, WebGLRenderTarget} from 'three';
import {takesLight} from './light.js';
import {BounceSolve, TRI, ROOT, SIDE, COLOR, GLOW, MAP, GLOWMAP, UV, CUT, CAST, LOW, TINTED, THING, KIND, PLACE, TOWARDS, POWER, REACH, DECAY, CONE, INNER, SHADE, LIGHT, FOUND, SETS, RAYS, EDGE, FACES, WIDE, SPOTS, NEAR, POINT, STATE, AGE, NX, NY, NZ, STEP, SHIFTED, CX, CY, CZ, MIX, SIDEP} from './bounce-solve.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const DEFAULTS = {spacing: null, strength: 1, keep: 0, points: 4608, budget: null, workers: null}, LIMITS = {spacing: [.1, 100], strength: [0, 10], keep: [0, 1], points: [64, 32768], budget: [1, 32768], workers: [0, 16]};
const OPENING = [1, 1, .5, .34]; // how much of the new, in the rounds before the first picture
const SHIFT = .381; // of a cell: walls and floors stand at round numbers, the points must not
const LAYER = 256, ACROSS = 16, TALL = 20, W = ACROSS * WIDE, H = ACROSS * TALL, MIXES = [.3, .3, .3, .3, .3, .3, .3, .3, ...Array.from({length: SETS}, (_, i) => 1 / (i + 4))], LOOK = 10, REST = 30; // a layer of the texture: 16 x 16 points, each 12 x 20 texels: distances over irradiance and place
const _m = new Matrix4(), _c = new Color(), _v = new Vector3(), _p = new Vector3();

// ---------------------------------------------------------------- the shader
const same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
const AT = [0, 1, 2, 3].map(() => same(new Vector4())), map = same(new DataArrayTexture(new Uint16Array(4), 1, 1, 1)); map.format = RGBAFormat; map.type = HalfFloatType; map.magFilter = map.minFilter = LinearFilter; map.generateMipmaps = false; map.needsUpdate = true;
const PARS = `
#ifdef ENGINE_BOUNCE
uniform highp sampler2DArray bounceMap; uniform vec4 bounceAt[4]; // corner, metres between | points each way, strength | cell of the corner (round the grid), fade | how much of the flat light stays, 0..1: how far it has come in
vec2 bounceOcta(vec3 n) { n /= abs(n.x) + abs(n.y) + abs(n.z); vec2 p = n.y >= 0. ? n.xz : (1. - abs(n.zx)) * vec2(n.x >= 0. ? 1. : -1., n.z >= 0. ? 1. : -1.); return p * .5 + .5; }
/** Irradiance at a place, and how much of it there is: 0 outside the grid. */
vec4 bounceLight(vec3 p, vec3 n, vec3 eye) {
  vec3 many = bounceAt[1].xyz, g = (p - bounceAt[0].xyz) / bounceAt[0].w, room = min(g, many - 1. - g); float part = clamp(min(room.x, min(room.y, room.z)) + bounceAt[2].w, 0., 1.); if (part <= 0. || bounceAt[1].w <= 0.) return vec4(0.);
  vec3 q = clamp(g + n * .2 + eye * .08, vec3(0.), many - 1.), first = min(floor(q), many - 2.), f = q - first; g = clamp(g, vec3(0.), many - 1.); vec2 face = bounceOcta(n) * ${EDGE - 2}. + 1.; vec4 sum = vec4(0.);
  for (int k = 0; k < 8; k++) {
    vec3 o = vec3(float(k & 1), float((k >> 1) & 1), float(k >> 2)); ivec3 c = ivec3(mod(first + o + bounceAt[2].xyz, many) + .5), size = ivec3(many); int i = c.x + size.x * (c.z + size.z * c.y); ivec2 tile = ivec2((i & 15) * ${WIDE}, ((i >> 4) & 15) * ${TALL}); int layer = i >> 8;
    vec4 place = texelFetch(bounceMap, ivec3(tile + ivec2(${EDGE}, ${WIDE}), layer), 0); if (place.w < .5) continue;
    vec3 at = first + o + place.xyz, d = at - g, t = mix(1. - f, f, o), r = q - at; float l = length(d), turned = l > 1e-5 ? dot(d, n) / l * .5 + .5 : 1., w = t.x * t.y * t.z * (turned * turned + .2), far = length(r);
    if (far > 1e-5) { vec2 m = textureLod(bounceMap, vec3((vec2(tile) + bounceOcta(r / far) * ${WIDE - 2}. + 1.) / vec2(${W}., ${H}.), float(layer)), 0.).rg; if (far > m.x) { float spread = abs(m.y - m.x * m.x), s = spread / (spread + (far - m.x) * (far - m.x)); w *= max(s * s * s, .02); } }
    w = max(w, 1e-6); if (w < .2) w *= w * w * 25.;
    sum += vec4(textureLod(bounceMap, vec3((vec2(tile) + vec2(0., ${WIDE}.) + face) / vec2(${W}., ${H}.), float(layer)), 0.).rgb, 1.) * w;
  }
  return sum.w > 0. ? vec4(sum.rgb / sum.w * bounceAt[1].w, part) : vec4(0.);
}
#endif
`, BEFORE = `
#if defined( ENGINE_BOUNCE ) && defined( RE_IndirectDiffuse )
  vec3 bounceFlat = irradiance; vec4 bounced = bounceLight( ( vec4( geometryPosition - viewMatrix[ 3 ].xyz, 0. ) * viewMatrix ).xyz, inverseTransformDirection( geometryNormal, viewMatrix ), inverseTransformDirection( geometryViewDir, viewMatrix ) ); bounced.a *= bounceAt[ 3 ].y;
  irradiance = mix( irradiance, bounced.rgb + irradiance * bounceAt[3].x, bounced.a );
#endif
`, AFTER = `
#if defined( ENGINE_BOUNCE ) && defined( RE_IndirectDiffuse )
  #if defined( RE_IndirectSpecular )
    float bounceOpen = mix( 1., min( 1., dot( bounced.rgb, vec3( .3333 ) ) / max( 1e-4, dot( bounceFlat + iblIrradiance, vec3( .3333 ) ) ) + bounceAt[3].x ), bounced.a ); radiance *= bounceOpen; // what is dark has no bright sky in its reflections either
    #ifdef USE_CLEARCOAT
      clearcoatRadiance *= bounceOpen;
    #endif
    iblIrradiance *= mix( 1., bounceAt[3].x, bounced.a );
  #endif
#endif
`;
let patched = false; function patch() {
  if (patched) return; patched = true;
  for (const k of ['lights_physical_pars_fragment', 'lights_phong_pars_fragment', 'lights_lambert_pars_fragment', 'lights_toon_pars_fragment']) ShaderChunk[k] += PARS; ShaderChunk.lights_fragment_maps = BEFORE + ShaderChunk.lights_fragment_maps + AFTER;
  for (const u of [UniformsLib.lights, ...['standard', 'physical', 'phong', 'lambert', 'toon'].map(k => ShaderLib[k].uniforms)]) Object.assign(u, {bounceAt: {value: AT}, bounceMap: {value: map}});
}

// ---------------------------------------------------------------- directions
const unocta = (u, v) => { let x = u * 2 - 1, z = v * 2 - 1; const y = 1 - Math.abs(x) - Math.abs(z); if (y < 0) { const w = x; x = (1 - Math.abs(z)) * (w >= 0 ? 1 : -1); z = (1 - Math.abs(w)) * (z >= 0 ? 1 : -1); } const l = Math.hypot(x, y, z); return [x / l, y / l, z / l]; };
/** The texel inside an n x n square that a texel of its border (or itself) shows: the square folds round a ball. */
const folded = (i, j, n) => { let x = i - 1, y = j - 1; if (x < 0 || x >= n) { x = x < 0 ? 0 : n - 1; y = n - 1 - y; } if (y < 0 || y >= n) { y = y < 0 ? 0 : n - 1; x = n - 1 - x; } return [Math.min(n - 1, Math.max(0, x)), Math.min(n - 1, Math.max(0, y))]; };
let tables = null; function directions() {
  if (tables) return tables; const n = WIDE - 2, all = [], D = new Float64Array(SETS * RAYS * 3), weight = new Float64Array(SETS * FACES * RAYS), K = new Int32Array(SETS * SPOTS * NEAR), G = new Float64Array(SETS * SPOTS * NEAR), dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  for (let set = 0; set < SETS; set++) {
    const rays = [], size = [], a = (set & 1) * 2 + (set >> 2 & 1), b = ((set ^ set >> 1) & 1) * 2 + ((set >> 2 ^ set >> 3) & 1); // sixteen places inside a cell, the first four far from each other
    for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) { const u = (i + (a + .5) / 4) / n, v = (j + (b + .5) / 4) / n, d = unocta(u, v), k = Math.abs(d[0]) + Math.abs(d[1]) + Math.abs(d[2]); rays.push(d); size.push(k ** 3); D.set(d, 3 * (set * RAYS + j * n + i)); } // size: a cell seen from the middle of the ball
    for (let j = 0; j < EDGE; j++) for (let i = 0; i < EDGE; i++) { const [x, y] = folded(i, j, EDGE - 2), d = unocta((x + .5) / (EDGE - 2), (y + .5) / (EDGE - 2)), at = (set * FACES + j * EDGE + i) * RAYS; let sum = 0; rays.forEach((r, k) => { sum += weight[at + k] = Math.max(0, dot(d, r)) * size[k]; }); for (let k = 0; k < RAYS; k++) weight[at + k] *= Math.PI / sum; }
    for (let j = 0; j < WIDE; j++) for (let i = 0; i < WIDE; i++) { const [x, y] = folded(i, j, n), d = unocta((x + .5) / n, (y + .5) / n), at = (set * SPOTS + j * WIDE + i) * NEAR, near = rays.map((r, k) => [Math.max(0, dot(d, r)) ** 60 * size[k], k]).sort((a, b) => b[0] - a[0] || a[1] - b[1]).slice(0, NEAR), sum = near.reduce((a, b) => a + b[0], 0); near.forEach(([e, k], m) => { K[at + m] = k; G[at + m] = e / sum; }); }
    all.push(...rays);
  }
  return tables = {rays: all, D, weight, K, G};
}

// ---------------------------------------------------------------- what a thing looks like to a ray
const LIT = m => m.isMeshStandardMaterial || m.isMeshPhongMaterial || m.isMeshLambertMaterial || m.isMeshToonMaterial, ready = t => t && t.version > 0 && !t.isVideoTexture && t.image ? t : null, BLACK = [0, 0, 0];
/** {color, glow, map, glowMap, cut, side}, or null: rays go through. */
function lookOf(m, own) {
  if (!m || m.visible === false || m.colorWrite === false || m.depthWrite === false || m.opacity < .9 || m.transmission > .5 || m.alphaHash) return null; const lit = LIT(m); if (!lit && m.side === BackSide && !own) return null; // a dome with a sky on it
  const map = ready(m.map), side = m.side === DoubleSide ? 2 : m.side === BackSide ? 1 : 0, cut = map && (m.alphaTest > 0 || m.transparent) ? .5 : 0, look = {color: BLACK, glow: BLACK, map, glowMap: null, cut, side, tinted: !!m.vertexColors};
  if (lit) { look.color = m.color.toArray().map(v => Math.min(.95, v)); const e = m.emissive, k = m.emissiveIntensity; if (e && k > 0 && e.r + e.g + e.b > 0) { look.glow = [e.r * k, e.g * k, e.b * k]; look.glowMap = ready(m.emissiveMap); } } else if (m.isMeshBasicMaterial) { look.glow = m.color.toArray(); look.glowMap = map; } else look.color = [.4, .4, .4];
  if (own?.color !== undefined) { look.color = _c.set(own.color).toArray(); if (!lit) look.glow = BLACK; look.map = cut ? map : null; } if (own?.glow !== undefined) { look.glow = _c.set(own.glow).toArray(); look.glowMap = null; } return look;
}
/** The ground of terrain.js, whose real shape is made on the graphics card: [geometry with colours]. */
function ground(land) {
  const n = Math.min(257, land.points), g = new BufferGeometry(), position = new Float32Array(n * n * 3), color = new Float32Array(n * n * 3), index = new Uint32Array((n - 1) ** 2 * 6), last = land.points - 1;
  for (let j = 0, o = 0; j < n; j++) for (let i = 0; i < n; i++, o += 3) { const a = Math.round(i / (n - 1) * last), b = Math.round(j / (n - 1) * last), x = a * land.spacing - land.half, z = b * land.spacing - land.half; position[o] = x; position[o + 1] = land.heights[b * land.points + a]; position[o + 2] = z; _v.set(x, 0, z).applyMatrix4(land.matrixWorld); land.kinds.forEach((l, k) => { const w = land.layerAt(k, _v.x, _v.z); if (w > 0) for (let c = 0; c < 3; c++) color[o + c] += w * (l.map ? .3 : (l.color.toArray()[c] + l.other.toArray()[c]) / 2); }); }
  for (let j = 0, o = 0; j < n - 1; j++) for (let i = 0; i < n - 1; i++, o += 6) { const a = j * n + i; index.set([a, a + n, a + 1, a + 1, a + n, a + n + 1], o); } g.setAttribute('position', new BufferAttribute(position, 3)); g.setAttribute('color', new BufferAttribute(color, 3)); g.setIndex(new BufferAttribute(index, 1)); return g;
}
/** The triangles of a geometry, group by group, into T from triangle `at`. */
function triangles(g, from, count, T, at) {
  const p = g.attributes.position, uv = g.attributes.uv, color = g.attributes.color, index = g.index, corner = [0, 0, 0];
  for (let k = 0, o = at * TRI; k < count; k++, o += TRI) {
    for (let c = 0; c < 3; c++) corner[c] = index ? index.getX(from + 3 * k + c) : from + 3 * k + c; const [a, b, c] = corner, x = p.getX(a), y = p.getY(a), z = p.getZ(a); T[o] = x; T[o + 1] = y; T[o + 2] = z; T[o + 3] = p.getX(b) - x; T[o + 4] = p.getY(b) - y; T[o + 5] = p.getZ(b) - z; T[o + 6] = p.getX(c) - x; T[o + 7] = p.getY(c) - y; T[o + 8] = p.getZ(c) - z;
    if (uv) for (let c = 0; c < 3; c++) { T[o + 9 + 2 * c] = uv.getX(corner[c]); T[o + 10 + 2 * c] = uv.getY(corner[c]); } for (let c = 0; c < 3; c++) T[o + 15 + c] = color ? (color.getComponent(corner[0], c) + color.getComponent(corner[1], c) + color.getComponent(corner[2], c)) / 3 : 1;
  }
}
/** [first corner, corners, number of the material] of each part of a geometry. */
const partsOf = (g, many) => { const all = g.index ? g.index.count : g.attributes.position?.count ?? 0, a = Math.max(0, g.drawRange.start), z = Math.min(all, a + g.drawRange.count); return (many && g.groups.length ? g.groups.map(p => [Math.max(a, p.start), Math.min(z, p.start + p.count), p.materialIndex]) : [[a, z, 0]]).map(([s, e, m]) => [s, Math.floor((e - s) / 3), m]).filter(p => p[1] > 0); };

// ---------------------------------------------------------------- pictures and the sky, read from the graphics card
const own = {}; function draw(renderer, how) { const target = renderer.getRenderTarget(), face = renderer.getActiveCubeFace(), level = renderer.getActiveMipmapLevel(), clear = renderer.autoClear, xr = renderer.xr?.enabled, shadows = renderer.shadowMap.autoUpdate, tone = renderer.toneMapping; try { renderer.autoClear = true; renderer.toneMapping = NoToneMapping; if (renderer.xr) renderer.xr.enabled = false; renderer.shadowMap.autoUpdate = false; return how(); } finally { renderer.autoClear = clear; renderer.toneMapping = tone; if (renderer.xr) renderer.xr.enabled = xr; renderer.shadowMap.autoUpdate = shadows; renderer.setRenderTarget(target, face, level); } }
const small = (renderer, texture) => draw(renderer, () => {
  own.target ??= new WebGLRenderTarget(SIDEP, SIDEP, {type: FloatType, depthBuffer: false}); if (!own.quad) { const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 3, -1, 0, -1, 3, 0]), 3)); own.quad = new Mesh(g, new ShaderMaterial({uniforms: {map: {value: null}}, vertexShader: 'varying vec2 at; void main() { at = position.xy * .5 + .5; gl_Position = vec4(position.xy, 0., 1.); }', fragmentShader: 'varying vec2 at; uniform sampler2D map; void main() { gl_FragColor = texture2D(map, at); }', depthTest: false, depthWrite: false, blending: NoBlending})); own.quad.frustumCulled = false; own.eye = new Camera(); }
  own.quad.material.uniforms.map.value = texture; renderer.setRenderTarget(own.target); renderer.render(own.quad, own.eye); const out = new Float32Array(SIDEP * SIDEP * 4); renderer.readRenderTargetPixels(own.target, 0, 0, SIDEP, SIDEP, out); own.quad.material.uniforms.map.value = null; return out;
});
/** What scene.environment sends along each ray. */
const surroundings = (renderer, scene) => draw(renderer, () => {
  const n = 64, few = 16, {rays} = directions(), pixels = new Float32Array(n * n * 4), out = new Float64Array(rays.length * 3); if (!own.cube) { own.cube = new CubeCamera(.1, 10, new WebGLCubeRenderTarget(n, {type: FloatType, generateMipmaps: false})); own.stage = new Scene(); } own.stage.background = scene.environment; own.stage.backgroundRotation.copy(scene.environmentRotation); own.cube.update(renderer, own.stage); own.stage.background = null; own.cube.updateMatrixWorld(true);
  for (let f = 0; f < 6; f++) {
    renderer.readRenderTargetPixels(own.cube.renderTarget, 0, 0, n, n, pixels, f); const eye = own.cube.children[f], mean = new Float64Array(few * few * 3), part = n / few; for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) for (let c = 0; c < 3; c++) mean[(Math.floor(j / part) * few + Math.floor(i / part)) * 3 + c] += pixels[(j * n + i) * 4 + c] / part ** 2;
    rays.forEach((d, k) => { _v.set(...d).applyMatrix4(eye.matrixWorldInverse); if (_v.z > -.5) return; _v.set(...d).project(eye); if (Math.abs(_v.x) > 1.0001 || Math.abs(_v.y) > 1.0001) return; const i = Math.min(few - 1, Math.max(0, Math.floor((_v.x + 1) / 2 * few))), j = Math.min(few - 1, Math.max(0, Math.floor((_v.y + 1) / 2 * few))); for (let c = 0; c < 3; c++) out[k * 3 + c] = mean[(j * few + i) * 3 + c]; });
  } return out;
});

// ---------------------------------------------------------------- workers, in a browser
/** Several workers look at the points, and tell each other what they have found; nothing waits for them. The page keeps the scene, the places of the points and the texture: `old` says what must be told again. */
class Crew {
  constructor(solve, many, table) {
    this.solve = solve; this.turn = 0; this.waiting = 0; this.dead = false; this.old = {scene: true}; this.parts = []; this.list = null; const url = new URL('./bounce-worker.js', import.meta.url), ports = Array.from({length: many}, () => []); for (let a = 0; a < many; a++) for (let b = 0; b < a; b++) { const c = new MessageChannel(); ports[a].push(c.port1); ports[b].push(c.port2); }
    this.workers = ports.map(p => { const w = new Worker(url, {type: 'module'}); w.onmessage = e => this.back(e.data); w.onerror = e => { e.preventDefault?.(); this.dead = true; }; w.postMessage({table}, p); return w; });
  }
  /** show: the texels are wanted too. */
  send(count, show) {
    const s = this.solve, old = this.old, list = this.list = s.batch.slice(0, count), many = Math.min(this.workers.length, Math.ceil(count / 8)), turn = ++this.turn, news = {turn, many, show}; this.waiting = many; this.parts = []; this.old = {};
    if (old.scene) news.scene = {T: s.T, I: s.I, B: s.B, M: s.M, U: s.U, J: s.J, P: s.P, things: s.things, over: s.over}; if (old.scene || old.light) news.light = {L: s.L, lights: s.lights, Y: s.Y}; if (old.points) news.points = s.O.length / POINT; if (old.all) news.all = {O: s.O, R: s.R, V: s.V}; if (old.places) news.O = s.O;
    this.workers.forEach((w, k) => { w.postMessage(k < many ? {...news, S: s.S, part: k, list: list.slice(Math.floor(count * k / many), Math.floor(count * (k + 1) / many))} : news); });
  }
  back({turn, part, H, O}) { if (turn !== this.turn || !this.waiting) return; this.parts[part] = {H, O}; this.waiting--; }
  /** Forgets a batch: what it was made from is no more. */
  drop() { this.waiting = 0; this.list = null; this.parts = []; }
  dispose() { this.drop(); for (const w of this.workers) w.terminate(); }
}

// ---------------------------------------------------------------- a scene
let active = null, anew = false; map.onUpdate = () => { anew = false; }; // a new texture is sent whole, later only the layers that have changed
export class Bounce {
  /** spacing: metres between the points (null: chosen); strength: 1 is as it is; keep: 0..1 of the flat light of AmbientLight and the like that stays everywhere; points: at most; budget: points looked at in one update; workers: in a browser; 0: all on the page's own thread, and everywhere the first light is worked out before update() returns. */
  constructor(renderer, scene, options = {}) {
    if (!renderer?.isWebGLRenderer) fail('BOUNCE_RENDERER', 'new Bounce(renderer, scene): the WebGLRenderer'); if (!scene?.isScene) fail('BOUNCE_SCENE', 'new Bounce(renderer, scene): the Scene');
    for (const k in options) if (!Object.hasOwn(DEFAULTS, k)) fail('BOUNCE_SETTING', `Bounce has no '${k}'. It has ${Object.keys(DEFAULTS).join(', ')}`); const o = this.settings = {...DEFAULTS, ...options}; for (const k in LIMITS) if (o[k] !== null && !(o[k] >= LIMITS[k][0] && o[k] <= LIMITS[k][1])) fail('BOUNCE_SETTING', `${k} is ${o[k]}; it is a number from ${LIMITS[k][0]} to ${LIMITS[k][1]}`);
    active?.dispose(); active = this; patch(); this.renderer = renderer; this.scene = scene; this.points = 0; this.spacing = 0; this.updates = 0; const native = globalThis.__engineBounce, s = this._solve = native ? native.create() : new BounceSolve(); this._batch = native ? n => { s.begin(n); } : n => { s.run(n); }; this._wait = native ? () => { s.finish(); } : () => {}; this._crew = null; this._opening = -1; this._shown = 0; this._hide = false; this._behind = !!native && o.workers !== 0 && !native.deterministic;
    if (!native && o.workers !== 0 && typeof Worker === 'function') try { this._crew = new Crew(s, o.workers ?? Math.min(6, Math.max(1, (globalThis.navigator?.hardwareConcurrency ?? 4) - 2)), {D: directions().D, W: directions().weight, K: directions().K, G: directions().G}); } catch { /* where there are none the page does it */ } this._budget = o.budget ?? (native ? 256 : this._crew ? 32 * this._crew.workers.length : 24);
    const t = directions(); s.D.set(t.D); s.W.set(t.weight); s.K.set(t.K); s.G.set(t.G); this._known = new Map(); this._shapes = new Map(); this._grounds = new WeakMap(); this._pictures = new Map(); this._sent = 0; this._cursor = 0; this._rounds = 0; this._young = false; this._lights = []; this._lit = []; this._first = true; this._full = true; this._dress();
  }
  /** Whether light is still being worked out. */
  get busy() { return this._first || this._opening >= 0 || this._rounds > 0 || this._young; }
  /** await bounce.prepare(camera): everything worked out before the first picture. The page goes on meanwhile; without it the flat light is seen until they have done. */
  async prepare(camera) { this.update(camera); while (active === this && this._opening >= 0) { await new Promise(go => setTimeout(go, 3)); if (active === this) this.update(camera); } this._shown = 1; if (active === this) this._tell(); return this; }
  /** Something has changed that cannot be seen from outside: a texture painted anew, a shape bent by the game. */
  changed() { this._full = true; this._shapes.clear(); this._pictures.clear(); this._env = null; return this; }
  update(camera) {
    if (active !== this) fail('BOUNCE_DISPOSED', 'update() after dispose(), or after another Bounce has been made: there is one at a time'); if (!camera?.isCamera) fail('BOUNCE_CAMERA', 'update(camera): the camera of the picture');
    if (this._crew?.dead) { this._crew.dispose(); this._crew = null; this._budget = this.settings.budget ?? 24; this._O?.fill(0); this._first = true; this._opening = -1; }
    if (this._behind && this._opening >= 0 && this._sent && !this._solve.ready()) { this._dress(); this._fade(); return this; } // C# is at the first light: nothing of the solver may be touched
    this._take(this._hide); this._hide = false; this._dress(); if (this._full || this.updates % LOOK === 0) this._scan(); this._lamps(); this.updates++; this._window(camera); if (this._first) { this._first = false; if (this._crew || this._behind) { this._opening = 0; this._shown = 0; this._open(); } else this.settle(); } else if (this._opening >= 0) this._open(); else this._send(); this._fade(); return this;
  }
  /** After the second of the first rounds the light is good enough to come in. */
  _fade() { if (this._opening < 0 || this._opening > 2) this._shown = Math.min(1, this._shown + 1 / 24); this._tell(); }
  /** Works everything out now: for a picture right after a change. */
  settle() { const s = this._solve; this._crew?.drop(); this._take(); this._opening = -1; this._shown = 1; if (!this.points) return this; if (this._crew) { this._O.fill(0); this._R.fill(0); this._V.fill(0); } for (let r = 0; r < 4; r++) { s.S[MIX] = OPENING[r]; let n = 0; for (let i = 0; i < this.points; i++) if (r === 0 || this._O[i * POINT + STATE] > 0) this._list[n++] = i; this._sent = n; if (this._crew) { s.run(n); this._down(r < 3 ? 0 : n, this._list); } else { this._batch(n); this._take(r < 3); } } if (this._crew) { this._sent = 0; this._crew.old.all = true; } this._young = false; this._begin(); return this; }
  /** The same four rounds behind the picture, by the workers or by C#. What the camera has come to meanwhile is left for _send. */
  _open() { const crew = this._crew; if (crew?.list) return; if (this._opening === OPENING.length) { this._opening = -1; this._young = false; for (let i = 0; i < this.points && !this._young; i++) this._young = this._O[i * POINT + STATE] === 0; this._begin(); return; } const r = this._opening++; this._solve.S[MIX] = OPENING[r]; let n = 0; for (let i = 0; i < this.points; i++) if (r === 0 || this._O[i * POINT + STATE] > 0) this._list[n++] = i; const show = r === 1 || r === 3; if (n && crew) crew.send(n, show); else if (n) { this._sent = n; this._hide = !show; this._batch(n); } }
  dispose() { if (active === this) { this._wait(); this._crew?.dispose(); active = null; AT[1].w = 0; map.dispose(); map.image = {data: new Uint16Array(4), width: 1, height: 1, depth: 1}; map.clearLayerUpdates(); map.needsUpdate = true; this._known.clear(); this._shapes.clear(); this._pictures.clear(); } }

  /** Every lit material takes part; one that is new does so before it is drawn for the first time. */
  _dress() { this.scene.traverse(o => { const m = o.material; if (!m) return; if (Array.isArray(m)) for (const one of m) this._dressed(one); else this._dressed(m); }); }
  _dressed(m) { if ((LIT(m) || takesLight(m)) && m.defines?.ENGINE_BOUNCE === undefined) { m.defines = {...m.defines, ENGINE_BOUNCE: ''}; m.needsUpdate = true; } }
  _walk(o, see, light) {
    if (!o.visible) return; const own = o.userData.bounce; if (o.isLight) { if (own !== false) light(o); } else if (own === false || o.isInstancedLod || o.isOcean) return; else if (o.isTerrain) { let g = this._grounds.get(o); if (g?.version !== o.version) { g = {version: o.version, geometry: ground(o)}; this._grounds.set(o, g); } see(o, g.geometry, GROUND); return; }
    else if (o.isMesh && !o.isSkinnedMesh && !o.isBatchedMesh && o.geometry?.attributes?.position) see(o, o.geometry, o.material); if (o.isLOD) { for (const c of o.children) if (!o.levels.some((l, i) => i && l.object === c)) { const was = c.visible; if (c === o.levels[0]?.object) c.visible = true; this._walk(c, see, light); c.visible = was; } } else for (const c of o.children) this._walk(c, see, light);
  }
  /** What stands in the scene. What has just moved is left out until it has rested: a door counts again, a ball in the air never does. */
  _scan() {
    const known = this._known, turn = this._turn = (this._turn ?? 0) + 1; let change = this._full; this._full = false; this.scene.updateMatrixWorld(); this._lights.length = 0;
    this._walk(this.scene, (mesh, geometry, material) => {
      let key = `${geometry.id} ${geometry.attributes.position.version} ${geometry.drawRange.count} ${mesh.castShadow}`; const looks = [material].flat().map(m => lookOf(m, mesh.userData.bounce)); for (const l of looks) key += l ? ` ${l.color} ${l.glow} ${l.map?.uuid}${l.map?.version} ${l.glowMap?.uuid}${l.glowMap?.version} ${l.cut} ${l.side} ${l.tinted}` : ' -'; const e = mesh.matrixWorld.elements, moves = mesh.isInstancedMesh ? mesh.instanceMatrix.version * 1e6 + mesh.count : 0; let r = known.get(mesh);
      if (!r) { known.set(mesh, r = {matrix: e.slice(), moves, key: '', out: false, still: 0}); change = true; } else if (r.moves !== moves || r.matrix.some((v, i) => Math.abs(v - e[i]) > 1e-5)) { r.matrix = e.slice(); r.moves = moves; r.still = 0; if (!r.out) { r.out = true; change = true; } } else if (r.out && ++r.still * LOOK >= REST) { r.out = false; change = true; }
      if (r.key !== key) { r.key = key; if (!r.out) change = true; } r.geometry = geometry; r.looks = looks; r.turn = turn;
    }, l => this._lights.push(l)); for (const [mesh, r] of known) if (r.turn !== turn) { known.delete(mesh); change = true; } if (change) this._build();
  }
  _picture(t) { if (!t) return -1; const key = `${t.uuid} ${t.version}`; let p = this._pictures.get(key); if (!p) this._pictures.set(key, p = {data: small(this.renderer, t), at: -1}); if (p.at < 0) { p.at = this._wanted.length; this._wanted.push(p); } return p.at; }
  _build() {
    const s = this._solve, things = [], used = []; let fresh = false, total = 0; this._wanted = []; for (const p of this._pictures.values()) p.at = -1;
    for (const [mesh, r] of this._known) if (!r.out) for (const [from, count, number] of partsOf(r.geometry, r.looks.length > 1)) { const look = r.looks[Math.min(number, r.looks.length - 1)]; if (!look) continue; const key = `${r.geometry.id} ${r.geometry.attributes.position.version} ${from} ${count}`; let shape = this._shapes.get(key); if (!shape) { this._shapes.set(key, shape = {geometry: r.geometry, from, count, root: -1}); fresh = true; } used.push(shape); things.push([mesh, shape, look]); }
    if (fresh) { const live = new Set(used); for (const [k, v] of this._shapes) if (!live.has(v)) this._shapes.delete(k); else total += v.count; const {T} = s.shapes(total); let at = 0; for (const v of this._shapes.values()) { triangles(v.geometry, v.from, v.count, T, at); v.first = at; at += v.count; if (!v.geometry.boundingBox) v.geometry.computeBoundingBox(); v.box = v.geometry.boundingBox; } for (const v of this._shapes.values()) v.root = s.shape(v.first, v.count); this.triangles = total; }
    let n = 0; for (const [mesh] of things) n += mesh.isInstancedMesh ? mesh.count : 1; const {M, L} = s.scenery(n, this._lit.length), box = this._bounds = [1e30, 1e30, 1e30, -1e30, -1e30, -1e30]; this._L = L; this._was = null; let o = 0;
    for (const [mesh, shape, look] of things) {
      const map = this._picture(look.map), glowMap = this._picture(look.glowMap), t = look.map ?? look.glowMap; if (t?.matrixAutoUpdate) t.updateMatrix(); const uv = t ? t.matrix.elements : [1, 0, 0, 0, 1, 0, 0, 0, 1], b = shape.box;
      for (let i = 0, many = mesh.isInstancedMesh ? mesh.count : 1; i < many; i++, o += THING) {
        if (mesh.isInstancedMesh) { mesh.getMatrixAt(i, _m); _m.premultiply(mesh.matrixWorld); } else _m.copy(mesh.matrixWorld); for (let k = 0; k < 3; k++) { M[o + LOW + k] = 1e30; M[o + LOW + 3 + k] = -1e30; } for (let k = 0; k < 8; k++) { _v.set(k & 1 ? b.max.x : b.min.x, k & 2 ? b.max.y : b.min.y, k & 4 ? b.max.z : b.min.z).applyMatrix4(_m); for (let c = 0; c < 3; c++) { const v = _v.getComponent(c); M[o + LOW + c] = Math.min(M[o + LOW + c], v); M[o + LOW + 3 + c] = Math.max(M[o + LOW + 3 + c], v); } }
        for (let c = 0; c < 3; c++) { const pad = 1e-5 * (1 + Math.abs(M[o + LOW + c]) + Math.abs(M[o + LOW + 3 + c])); M[o + LOW + c] -= pad; M[o + LOW + 3 + c] += pad; box[c] = Math.min(box[c], M[o + LOW + c]); box[c + 3] = Math.max(box[c + 3], M[o + LOW + 3 + c]); }
        const flat = Math.abs(_m.determinant()) < 1e-18, e = _m.invert().elements; for (let r = 0; r < 3; r++) for (let c = 0; c < 4; c++) M[o + r * 4 + c] = e[c * 4 + r]; if (flat) for (let c = 0; c < 6; c++) M[o + LOW + c] = 1e29; let tint = [1, 1, 1]; if (mesh.isInstancedMesh && mesh.instanceColor) { mesh.getColorAt(i, _c); tint = _c.toArray(); }
        M[o + ROOT] = shape.root; M[o + SIDE] = look.side; for (let c = 0; c < 3; c++) { M[o + COLOR + c] = look.color[c] * tint[c]; M[o + GLOW + c] = look.glow[c] * tint[c]; } M[o + MAP] = map; M[o + GLOWMAP] = glowMap; for (let k = 0; k < 6; k++) M[o + UV + k] = uv[(k % 3) * 3 + (k > 2 ? 1 : 0)]; M[o + CUT] = look.cut; M[o + CAST] = mesh.castShadow ? 1 : 0; M[o + TINTED] = look.tinted ? 1 : 0;
      }
    }
    if (this._crew) { this._crew.old.scene = true; this._crew.old.places = true; } const {P} = s.pictures(this._wanted.length); this._wanted.forEach((p, i) => P.set(p.data, i * SIDEP * SIDEP * 4)); s.over_(); this.things = n; if (!n) box.fill(0); if (this._O) for (let i = 0; i < this.points; i++) if (this._O[i * POINT + STATE] < 0) { this._O.fill(0, i * POINT, i * POINT + POINT); this._young = true; } this._begin();
  }
  _begin() { this._rounds = MIXES.length; this._cursor = 0; }
  /** Lamps, sun and sky, every time: they may flicker. */
  _lamps() {
    const s = this._solve, lit = this._lit, was = this._was, now = [], scene = this.scene; lit.length = 0; const flat = [0, 0, 0], skies = []; const shadows = this.renderer.shadowMap.enabled;
    for (const l of this._lights) {
      if (!l.visible || !l.parent) continue; const k = l.intensity; if (l.isAmbientLight) { flat[0] += l.color.r * k; flat[1] += l.color.g * k; flat[2] += l.color.b * k; now.push(0, l.color.r * k, l.color.g * k, l.color.b * k); continue; } l.updateWorldMatrix(true, false); const e = l.matrixWorld.elements;
      if (l.isHemisphereLight) { _v.set(e[12], e[13], e[14]).normalize(); if (_v.lengthSq() < .5) _v.set(0, 1, 0); const sky = [_v.x, _v.y, _v.z, l.color.r * k, l.color.g * k, l.color.b * k, l.groundColor.r * k, l.groundColor.g * k, l.groundColor.b * k]; skies.push(sky); now.push(1, ...sky); continue; } if (l.isLightProbe) { const sh = l.sh.coefficients.flatMap(c => [c.x * k, c.y * k, c.z * k]); skies.push(l); now.push(2, k, ...sh); continue; }
      const kind = l.isDirectionalLight ? 0 : l.isPointLight ? 1 : l.isSpotLight ? 2 : -1; if (kind < 0 || !(k > 0)) continue; const v = Array(LIGHT).fill(0); v[KIND] = kind; v[PLACE] = e[12]; v[PLACE + 1] = e[13]; v[PLACE + 2] = e[14]; if (kind !== 1) { l.target.updateWorldMatrix(true, false); _v.set(e[12], e[13], e[14]).sub(_p.setFromMatrixPosition(l.target.matrixWorld)).normalize(); v[TOWARDS] = _v.x; v[TOWARDS + 1] = _v.y; v[TOWARDS + 2] = _v.z; } if (kind === 0) v[PLACE] = v[PLACE + 1] = v[PLACE + 2] = 0;
      v[POWER] = l.color.r * k; v[POWER + 1] = l.color.g * k; v[POWER + 2] = l.color.b * k; if (kind) { v[REACH] = l.distance; v[DECAY] = l.decay; } if (kind === 2) { v[CONE] = Math.cos(l.angle); v[INNER] = Math.cos(l.angle * (1 - l.penumbra)); } v[SHADE] = l.castShadow && shadows ? 1 : 0; if (kind === 0 && lit.some(o => o.every((a, i) => Math.abs(a - v[i]) < 1e-6))) continue; lit.push(v); now.push(...v); // the same sun twice: the cascades of three.js's CSM
    }
    const t = scene.environment, env = t ? `${t.uuid} ${t.version} ${scene.environmentRotation.toArray()}` : ''; if (this._env !== env) { this._env = env; this._round = t && (t.version > 0 || t.isRenderTargetTexture) ? surroundings(this.renderer, scene) : null; now.push(NaN); } now.push(this._round ? scene.environmentIntensity : 0);
    if (was && was.length === now.length && now.every((v, i) => Math.abs(v - was[i]) <= 1e-4 * (1 + Math.abs(v)))) return; this._was = now; if (this._L.length !== lit.length * LIGHT) this._L = s.lamps(lit.length).L; lit.forEach((v, i) => this._L.set(v, i * LIGHT));
    directions().rays.forEach((d, i) => { // radiance that gives, over a half ball, the irradiance three.js has for these lights
      const c = flat.map(v => v / Math.PI); for (const q of skies) if (q.isLightProbe) { q.sh.getAt(_v.set(...d), _p); c[0] += _p.x * q.intensity; c[1] += _p.y * q.intensity; c[2] += _p.z * q.intensity; } else { const up = d[0] * q[0] + d[1] * q[1] + d[2] * q[2]; for (let k = 0; k < 3; k++) c[k] += ((q[3 + k] + q[6 + k]) / 2 + .75 * (q[3 + k] - q[6 + k]) * up) / Math.PI; } for (let k = 0; k < 3; k++) s.Y[i * 3 + k] = Math.max(0, c[k] + (this._round ? this._round[i * 3 + k] * scene.environmentIntensity : 0));
    }); if (this._crew) this._crew.old.light = true; this._begin();
  }
  /** Where the grid is: over the whole scene when that is small enough, otherwise around the camera. */
  _window(camera) {
    const b = this._bounds, o = this.settings, S = this._solve.S; let step = o.spacing ?? .5; const fits = s => [0, 1, 2].map(c => Math.max(2, Math.ceil(b[c + 3] / s - SHIFT) - Math.floor(b[c] / s - SHIFT) + 1)), many = n => n[0] * n[1] * n[2]; let n = fits(step); if (o.spacing === null) while (many(n) > o.points && step < 2) n = fits(step = Math.min(2, step * 1.12)); const whole = many(n) <= o.points;
    if (!whole) { const y = Math.min(n[1], Math.max(4, Math.round(Math.cbrt(o.points / 9)))), side = Math.floor(Math.sqrt(o.points / y)); n = [side, y, side]; } let corner = [0, 1, 2].map(c => Math.floor(b[c] / step - SHIFT));
    if (!whole) { camera.updateWorldMatrix(true, false); _v.setFromMatrixPosition(camera.matrixWorld); const wish = [0, 1, 2].map(c => Math.floor(_v.getComponent(c) / step - SHIFT) - Math.floor(n[c] * (c === 1 ? .35 : .5)) + (c === 1 ? 0 : 1)); wish[1] = Math.max(corner[1], Math.min(wish[1], corner[1] + fits(step)[1] - n[1])); corner = this._corner && this._step === step && wish.every((v, i) => Math.abs(v - this._corner[i]) < 2) ? this._corner : wish; }
    const same = this.points === many(n) && this._step === step && this._n.every((v, i) => v === n[i]); if (same && corner.every((v, i) => v === this._corner[i])) { this._whole = whole; return; }
    const crew = this._crew; if (crew) { crew.drop(); crew.old.places = true; } if (!same) { if (crew) { crew.old.points = true; this._opening = 0; this._shown = 0; } this.points = many(n); const g = this._solve.grid(this.points); this._O = g.O; this._R = g.R; this._V = g.V; this._list = g.batch; this._n = n; this._step = this.spacing = step; map.dispose(); const depth = Math.ceil(this.points / LAYER); this._data = g.texels ?? new Uint16Array(W * H * depth * 4); this._done = !!g.texels; map.image = {data: this._data, width: W, height: H, depth}; anew = true; this._begin(); if (this.updates > 1) this._young = true; }
    else { const [ox, oy, oz] = this._corner, at = (i, c, k) => { const m = c === 0 ? i % n[0] : c === 2 ? Math.floor(i / n[0]) % n[2] : Math.floor(i / (n[0] * n[2])); return k + ((m - k) % n[c] + n[c]) % n[c]; }; for (let i = 0; i < this.points; i++) if (at(i, 0, corner[0]) !== at(i, 0, ox) || at(i, 1, corner[1]) !== at(i, 1, oy) || at(i, 2, corner[2]) !== at(i, 2, oz)) { this._O.fill(0, i * POINT, i * POINT + POINT); this._place(i); } this._young = true; map.needsUpdate = true; }
    this._corner = corner; this._whole = whole; S[NX] = n[0]; S[NY] = n[1]; S[NZ] = n[2]; S[STEP] = step; S[SHIFTED] = SHIFT; S[CX] = corner[0]; S[CY] = corner[1]; S[CZ] = corner[2];
  }
  _place(i) { const o = ((i >> 8) * H + ((i >> 4) & 15) * TALL + WIDE) * W * 4 + ((i & 15) * WIDE + EDGE) * 4, O = this._O, half = DataUtils.toHalfFloat; for (let k = 0; k < 3; k++) this._data[o + k] = half(O[i * POINT + k]); this._data[o + 3] = half(O[i * POINT + STATE] > 0 ? 1 : 0); map.addLayerUpdate(i >> 8); }
  /** What the last batch has found goes into the texture. */
  _take(hidden = false) {
    const crew = this._crew; if (crew) { if (!crew.list || crew.waiting) return; const {list, parts} = crew, O = this._O; let k = 0; for (const p of parts) for (let i = 0; i * POINT < p.O.length; i++, k++) { for (let c = 0; c < POINT; c++) O[list[k] * POINT + c] = p.O[i * POINT + c]; if (p.H) this._texels(list[k], p.H, i * (SPOTS * 2 + FACES * 3)); } if (parts[0]?.H) map.needsUpdate = true; crew.drop(); return; }
    this._wait(); const n = this._sent; this._sent = 0; if (n && !hidden) this._down(n, this._list);
  }
  _down(n, list) {
    if (!n) return; if (this._done) { for (let k = 0; k < n; k++) this._place(list[k]); map.needsUpdate = true; return; } const half = DataUtils.toHalfFloat, data = this._data, R = this._R, V = this._V;
    for (let k = 0; k < n; k++) { const i = list[k], at = ((i >> 8) * H + ((i >> 4) & 15) * TALL) * W * 4 + (i & 15) * WIDE * 4; for (let y = 0, q = i * SPOTS * 2; y < WIDE; y++) for (let x = 0, o = at + y * W * 4; x < WIDE; x++, o += 4, q += 2) { data[o] = half(V[q]); data[o + 1] = half(V[q + 1]); } for (let y = 0, q = i * FACES * 3; y < EDGE; y++) for (let x = 0, o = at + (WIDE + y) * W * 4; x < EDGE; x++, o += 4, q += 3) { data[o] = half(Math.min(65000, R[q])); data[o + 1] = half(Math.min(65000, R[q + 1])); data[o + 2] = half(Math.min(65000, R[q + 2])); } this._place(i); } map.needsUpdate = true;
  }
  /** The texels a worker has made of a point. */
  _texels(i, T, q) { const at = ((i >> 8) * H + ((i >> 4) & 15) * TALL) * W * 4 + (i & 15) * WIDE * 4, data = this._data; for (let y = 0; y < WIDE; y++) for (let x = 0, o = at + y * W * 4; x < WIDE; x++, o += 4) { data[o] = T[q++]; data[o + 1] = T[q++]; } for (let y = 0; y < EDGE; y++) for (let x = 0, o = at + (WIDE + y) * W * 4; x < EDGE; x++, o += 4) { data[o] = T[q++]; data[o + 1] = T[q++]; data[o + 2] = T[q++]; } this._place(i); }
  _send() {
    if (this._crew?.list) return; const O = this._O, list = this._list, most = Math.min(this._budget, this.points); let n = 0; if (this._young) { for (let i = 0; i < this.points && n < most; i++) if (O[i * POINT + STATE] === 0) list[n++] = i; for (let i = 0; i < this.points && n < most; i++) if (O[i * POINT + STATE] > 0 && O[i * POINT + AGE] < 5) list[n++] = i; if (n < most) this._young = n > 0; }
    this._solve.S[MIX] = MIXES[MIXES.length - Math.max(1, this._rounds)]; if (!n && this._rounds > 0) { while (n < most && this._cursor < this.points) { const i = this._cursor++; if (O[i * POINT + STATE] > 0) list[n++] = i; } if (this._cursor >= this.points) { this._cursor = 0; this._rounds--; } } if (n && this._crew) this._crew.send(n, true); else if (n) { this._sent = n; this._batch(n); }
  }
  _tell() { if (anew) { map.clearLayerUpdates(); map.needsUpdate = true; } const c = this._corner, n = this._n, s = this._step; AT[0].set((c[0] + SHIFT) * s, (c[1] + SHIFT) * s, (c[2] + SHIFT) * s, s); AT[1].set(...n, this.settings.strength); AT[2].set(...c.map((v, i) => (v % n[i] + n[i]) % n[i]), this._whole ? 1 : 0); AT[3].set(this.settings.keep, this._shown, 0, 0); }
}
const GROUND = {isMeshStandardMaterial: true, visible: true, opacity: 1, color: new Color(1, 1, 1), side: 0, vertexColors: true};
