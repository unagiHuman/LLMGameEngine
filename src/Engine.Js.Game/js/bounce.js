// Light that surfaces give to each other: a red wall reddens the floor beside it, a room is lit by its window, under a roof it is dark.
//
//   import {Bounce} from '../js/engine/bounce.js';
//   const bounce = new Bounce(renderer, scene);      // when the scene has been built
//   each frame, before renderer.render(scene, camera):   bounce.update(camera);
//
// AmbientLight, HemisphereLight, LightProbe and scene.environment stay in the scene and become the sky: their light comes only from where there is no wall.
// All else is worked out: a grid of points looks around with rays and takes the light of lamps, sun, sky and glowing surfaces; every lit material of the scene, moving things too, takes its
// indirect light from a matching surface or from the points around it. When a lamp, the sun or a wall changes, the light follows. The materials stay as they are.
// WebGLRenderer; plain three.js: the same in a browser. Docs: spec/js-bounce-v1.md.
import {BackSide, BufferAttribute, BufferGeometry, Camera, Color, CubeCamera, DataArrayTexture, DataUtils, DoubleSide, FloatType, HalfFloatType, LinearFilter, Matrix4, Mesh, NoBlending, NoToneMapping, RGBAFormat, Scene, ShaderChunk, ShaderLib, ShaderMaterial, UniformsLib, Vector3, Vector4, WebGLCubeRenderTarget, WebGLRenderTarget} from 'three';
import {takesLight} from './light.js';
import {SCATTER, RAY_EDGE, PANELS, PLANES, SLOTS, CHARTS, PATCHES, PASS, STRIDE, MAXCHARTS, ANGLES, BounceSolve, TRI, ROOT, SIDE, COLOR, GLOW, MAP, GLOWMAP, UV, CUT, CAST, LOW, TINTED, THING, KIND, PLACE, TOWARDS, POWER, REACH, DECAY, CONE, INNER, SHADE, LIGHT, FOUND, SETS, RAYS, EDGE, FACES, WIDE, SPOTS, NEAR, POINT, STATE, AGE, NX, NY, NZ, STEP, SHIFTED, CX, CY, CZ, MIX, SIDEP} from './bounce-solve.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const DEFAULTS = {spacing: null, strength: 1, keep: 0, points: 4608, budget: null, workers: null}, LIMITS = {spacing: [.1, 100], strength: [0, 10], keep: [0, 1], points: [64, 32768], budget: [1, 32768], workers: [0, 16]};
const OPENING = [1, 1, .5, .34]; // how much of the new, in the rounds before the first picture
const SHIFT = .381; // of a cell: walls and floors stand at round numbers, the points must not
const LAYER = 256, ACROSS = 16, TALL = 20, W = ACROSS * WIDE, H = ACROSS * TALL, MIXES = [.85, .85, .85, .85, .85, .85, .7, .55, ...Array.from({length: SETS}, (_, i) => 1 / (i + 2))], LOOK = 10, REST = 30; // a layer of the texture: 16 x 16 points, each 12 x 20 texels: distances over irradiance and place
const _m = new Matrix4(), _c = new Color(), _v = new Vector3(), _p = new Vector3();

// ---------------------------------------------------------------- the shader
const same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
const AT = [0, 1, 2, 3].map(() => same(new Vector4())), map = same(new DataArrayTexture(new Uint16Array(4), 1, 1, 1)); map.format = RGBAFormat; map.type = HalfFloatType; map.magFilter = map.minFilter = LinearFilter; map.generateMipmaps = false; map.needsUpdate = true;
const PARS = `
#ifdef ENGINE_BOUNCE
uniform highp sampler2DArray bounceMap; uniform vec4 bounceAt[4]; // corner, metres between | points each way, strength | cell of the corner (round the grid), fade | how much of the flat light stays, 0..1: how far it has come in
vec2 bounceOcta(vec3 n) { n /= abs(n.x) + abs(n.y) + abs(n.z); vec2 p = n.y >= 0. ? n.xz : (1. - abs(n.zx)) * vec2(n.x >= 0. ? 1. : -1., n.z >= 0. ? 1. : -1.); return p * .5 + .5; }
// Look up a receiver by plane and projected bounds. This also works with shared materials and instances.
vec4 bouncePlane(vec3 p, vec3 n) {
  if (bounceAt[3].w == 0.) return vec4(0.);
  int layer = int(bounceAt[3].z);
  int side = abs(n.x) > .7 ? (n.x > 0. ? 13 : -13) : abs(n.y) > .7 ? (n.y > 0. ? 37 : -37) : (n.z > 0. ? 79 : -79);
  int bucket = (int(floor(dot(n, p) * 4. + .413)) + side) & 255;
  int at = int(texelFetch(bounceMap, ivec3(bucket % 192, bucket / 192, layer), 0).r);
  for (int j = 0; j < 16 && at != 0; j++) {
    ivec3 base = ivec3(at % 192, at / 192, layer);
    vec4 plane = texelFetch(bounceMap, base, 0);
    at = int(plane.w);
    if (any(greaterThan(abs(plane.xyz - n), vec3(.001)))) continue;
    vec4 hi = texelFetch(bounceMap, base + ivec3(1,0,0), 0);
    vec4 lo = texelFetch(bounceMap, base + ivec3(2,0,0), 0);
    vec3 d = (p - hi.xyz) - lo.xyz;
    if (abs(dot(d, n)) > .003) continue;
    vec4 u = texelFetch(bounceMap, base + ivec3(3,0,0), 0);
    vec4 v = texelFetch(bounceMap, base + ivec3(4,0,0), 0);
    vec2 uv = vec2(dot(d, u.xyz), dot(d, v.xyz)), extent = vec2(u.w, v.w);
    if (any(lessThan(uv, vec2(-.002))) || any(greaterThan(uv, extent + .002))) continue;
    vec2 edge = max(1.5 - uv, 0.) - max(1.5 - (extent - uv), 0.);
    uv += step(vec2(3.), extent) * edge * (.42 / 1.42);
    vec2 sampleAt = vec2(hi.w, lo.w) + clamp(uv, vec2(.5), extent - .5);
    vec3 coord = vec3(sampleAt / vec2(192.,320.), float(layer));
    vec4 light = textureLod(bounceMap, coord, 0.); light.rgb *= light.rgb;
    if (bounceAt[3].w < 2.) {
      vec4 last = textureLod(bounceMap, coord + vec3(0.,0.,1.), 0.);
      last.rgb *= last.rgb;
      if (last.w > .99) light = mix(last, light, bounceAt[3].w - 1.);
    }
    return light;
  }
  return vec4(0.);
}

/** Irradiance at a place, and how much of it there is: 0 outside the grid. */
vec4 bounceLight(vec3 p, vec3 n) {
  if (bounceAt[1].w <= 0.) return vec4(0.);
  // The charts stay in world space. Only the volume scrolls. Fade before a row can be recycled.
  vec4 plane = bouncePlane(p, n); if (plane.w > .99) return vec4(plane.rgb * bounceAt[1].w, 1.);
  vec3 many = bounceAt[1].xyz, g = (p - bounceAt[0].xyz) / bounceAt[0].w, room = min(g, many - 1. - g);
  float part = clamp(min(room.x, min(room.y, room.z)) + bounceAt[2].w, 0., 1.);
  if (bounceAt[2].w < .5) {
    vec2 inside = many.xz * .5 - abs(p.xz - cameraPosition.xz) / bounceAt[0].w;
    part *= smoothstep(0., 2., min(inside.x, inside.y) - min(2., many.x * .25));
  }
  if (part <= 0.) return vec4(0.);
  vec3 q = clamp(g + n * .2, vec3(0.), many - 1.), first = min(floor(q), many - 2.), f = q - first; g = clamp(g, vec3(0.), many - 1.); vec2 face = bounceOcta(n) * ${EDGE - 2}. + 1.; vec4 sum = vec4(0.);
  // Cubic B-spline on the folded irradiance tile. Four filtered reads, including at the octahedral seam.
  vec2 cell = floor(face - .5), u = face - .5 - cell, v = 1. - u;
  vec2 w0 = v * v * v / 6., w3 = u * u * u / 6.;
  vec2 left = w0 + (4. - 6. * u * u + 3. * u * u * u) / 6.;
  vec2 a = max(vec2(.5), cell + .5 - w0 / left), b = min(vec2(7.5), cell + 1.5 + w3 / (1. - left));
  for (int k = 0; k < 8; k++) {
    vec3 o = vec3(float(k & 1), float((k >> 1) & 1), float(k >> 2)); ivec3 c = ivec3(mod(first + o + bounceAt[2].xyz, many) + .5), size = ivec3(many); int i = c.x + size.x * (c.z + size.z * c.y); ivec2 tile = ivec2((i & 15) * ${WIDE}, ((i >> 4) & 15) * ${TALL}); int layer = i >> 8;
    vec4 place = texelFetch(bounceMap, ivec3(tile + ivec2(${EDGE}, ${WIDE}), layer), 0); if (place.w < .5) continue;
    vec3 at = first + o + place.xyz, d = at - g, t = mix(1. - f, f, o), r = q - at; float l = length(d), turned = l > 1e-5 ? dot(d, n) / l * .5 + .5 : 1., w = turned * turned + .2, far = length(r);
    if (far > 1e-5) { vec2 m = textureLod(bounceMap, vec3((vec2(tile) + bounceOcta(r / far) * ${WIDE - 2}. + 1.) / vec2(${W}., ${H}.), float(layer)), 0.).rg; if (far > m.x) { float spread = abs(m.y - m.x * m.x), s = spread / (spread + (far - m.x) * (far - m.x)); w *= max(s * s * s, .02); } }
    if (w < .5) w *= w * w * 4.;
    w *= t.x * t.y * t.z;
    vec2 base = vec2(tile) + vec2(0., ${WIDE}.);
    // Horizontal ground always looks up. Its angular coordinates never cross a texel boundary.
    if (n.y > .9999999) {
      sum += vec4(textureLod(bounceMap, vec3((base + face) / vec2(192.,320.), float(layer)), 0.).rgb, 1.) * w;
      continue;
    }
    vec2 lo = (base + a) / vec2(${W}., ${H}.), hi = (base + b) / vec2(${W}., ${H}.);
    vec3 top = mix(textureLod(bounceMap, vec3(hi.x, lo.y, float(layer)), 0.).rgb, textureLod(bounceMap, vec3(lo, float(layer)), 0.).rgb, left.x);
    vec3 bottom = mix(textureLod(bounceMap, vec3(hi, float(layer)), 0.).rgb, textureLod(bounceMap, vec3(lo.x, hi.y, float(layer)), 0.).rgb, left.x);
    sum += vec4(mix(bottom, top, left.y), 1.) * w;
  }
  return sum.w > 0. ? vec4(sum.rgb / sum.w * bounceAt[1].w, part) : vec4(0.);
}
#endif
`, BEFORE = `
#if defined( ENGINE_BOUNCE ) && defined( RE_IndirectDiffuse )
  vec3 bounceFlat = irradiance; vec4 bounced = bounceLight( ( vec4( geometryPosition - viewMatrix[ 3 ].xyz, 0. ) * viewMatrix ).xyz, inverseTransformDirection( geometryNormal, viewMatrix ) ); bounced.a *= bounceAt[ 3 ].y;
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
// The last bit of sin, cos and pow varies between JS runtimes. Build the same
// tables with binary64 products in a fixed order, including in the embedded host.
function power60(x) {
  const x2 = x * x, x4 = x2 * x2, x8 = x4 * x4, x16 = x8 * x8, x32 = x16 * x16;
  return x32 * x16 * x8 * x4;
}
function angles(C) {
  const cos = .9996988186962042, sin = .024541228522912288; // one turn / 256
  let x = 1, y = 0;
  for (let i = 0; i < 64; i++) {
    const a = ANGLES + i * 2;
    C[a] = x; C[a + 1] = y; C[a + 128] = -y; C[a + 129] = x;
    C[a + 256] = -x; C[a + 257] = -y; C[a + 384] = y; C[a + 385] = -x;
    const nx = x * cos - y * sin; y = y * cos + x * sin; x = nx;
  }
}
let tables = null; function directions() {
  if (tables) return tables; const n = WIDE - 2, all = [], D = new Float64Array(SETS * RAYS * 3), weight = new Float64Array(SETS * FACES * RAYS), K = new Int32Array(SETS * SPOTS * NEAR), G = new Float64Array(SETS * SPOTS * NEAR), dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  for (let set = 0; set < SETS; set++) {
    const rays = [], size = [], a = (set & 1) * 2 + (set >> 2 & 1), b = ((set ^ set >> 1) & 1) * 2 + ((set >> 2 ^ set >> 3) & 1); // sixteen places inside a cell, the first four far from each other
    for (let j = 0; j < RAY_EDGE; j++) for (let i = 0; i < RAY_EDGE; i++) { const u = (i + (a + .5) / 4) / RAY_EDGE, v = (j + (b + .5) / 4) / RAY_EDGE, d = unocta(u, v), k = Math.abs(d[0]) + Math.abs(d[1]) + Math.abs(d[2]); rays.push(d); size.push(k * k * k); D.set(d, 3 * (set * RAYS + j * RAY_EDGE + i)); } // size: a cell seen from the middle of the ball
    for (let j = 0; j < EDGE; j++) for (let i = 0; i < EDGE; i++) { const [x, y] = folded(i, j, EDGE - 2), d = unocta((x + .5) / (EDGE - 2), (y + .5) / (EDGE - 2)), at = (set * FACES + j * EDGE + i) * RAYS; let sum = 0; rays.forEach((r, k) => { sum += weight[at + k] = Math.max(0, dot(d, r)) * size[k]; }); for (let k = 0; k < RAYS; k++) weight[at + k] *= Math.PI / sum; }
    for (let j = 0; j < WIDE; j++) for (let i = 0; i < WIDE; i++) { const [x, y] = folded(i, j, n), d = unocta((x + .5) / n, (y + .5) / n), at = (set * SPOTS + j * WIDE + i) * NEAR, near = rays.map((r, k) => [power60(Math.max(0, dot(d, r))) * size[k], k]).sort((a, b) => b[0] - a[0] || a[1] - b[1]).slice(0, NEAR), sum = near.reduce((a, b) => a + b[0], 0); near.forEach(([e, k], m) => { K[at + m] = k; G[at + m] = e / sum; }); }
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

// ---------------------------------------------------------------- rectangular receivers
// A pair of triangles that fills a face of the local bounding box can be sampled right on that face.
// Don't infer solid walls from bounds alone. Leave cutouts, bent faces and shears to the volume.
function rectangles(shape) {
  const {geometry: g, from, count, box} = shape, p = g.attributes.position, index = g.index;
  if (count > 12 || g.morphAttributes.position) return [];
  const result = [], size = box.getSize(new Vector3());
  for (let i = from; i + 5 < from + 3 * count; i += 6) {
    const v = Array.from({length: 6}, (_, j) => new Vector3().fromBufferAttribute(p, index ? index.getX(i + j) : i + j));
    const normal = j => v[j + 1].clone().sub(v[j]).cross(v[j + 2].clone().sub(v[j]));
    const n = normal(0); if (!n.lengthSq() || !n.equals(normal(3))) continue;
    const a = n.x ? 0 : n.y ? 1 : 2, b = (a + 1) % 3, c = (a + 2) % 3;
    if (n.getComponent(b) || n.getComponent(c) || !size.getComponent(b) || !size.getComponent(c)) continue;
    const corners = v.map(q => (q.getComponent(b) === box.max.getComponent(b) ? 1 : 0) | (q.getComponent(c) === box.max.getComponent(c) ? 2 : 0));
    if (new Set(corners).size !== 4 || !v.every(q => q.getComponent(a) === v[0].getComponent(a) && [b, c].every(k => q.getComponent(k) === box.min.getComponent(k) || q.getComponent(k) === box.max.getComponent(k)))) continue;
    const common = corners.slice(0, 3).filter(k => corners.slice(3).includes(k));
    if ((common[0] ^ common[1]) !== 3) continue;
    result.push({a, b, c, n: n.normalize(), start: v[corners.indexOf(0)]});
  }
  return result;
}
function faces(list, shape, look, m, matrix) {
  if (look.cut || look.color === BLACK || list.length >= MAXCHARTS || Math.abs(matrix.determinant()) < 1e-18) return;
  shape.faces ??= rectangles(shape);
  for (const {a, b, c, n, start} of shape.faces) {
    const axis = k => new Vector3().setFromMatrixColumn(matrix, k).multiplyScalar(shape.box.max.getComponent(k) - shape.box.min.getComponent(k));
    const u = axis(b), v = axis(c), width = u.length(), height = v.length(), normal = n.clone().transformDirection(matrix);
    if (Math.min(width, height) < .24 || Math.max(width, height) > 24 || Math.abs(u.dot(v)) > 1e-5 * width * height || Math.abs(normal.dot(u)) > 1e-5 || Math.abs(normal.dot(v)) > 1e-5) continue;
    for (const side of look.side === 2 ? [1, -1] : [look.side ? -1 : 1]) {
      if (list.length === MAXCHARTS) return;
      const origin = start.clone().applyMatrix4(matrix), facing = normal.clone().multiplyScalar(side);
      if (![...origin, ...normal, width, height].every(v => Math.abs(v) < 65000)) continue;
      list.push({origin, u, v, facing, width, height, m, link: m + PLANES + a * 2 + (n.getComponent(a) * side > 0 ? 1 : 0)});
    }
  }
}
// Two extra layers of the same texture, for consecutive sweeps. The first rows index planes by signed distance, followed by the rectangles.
const TOP = 6, BUCKETS = 256, RECORD = 6;
function layout(list, limit) {
  limit = Math.min(42000, limit);
  const area = list.reduce((s, a) => s + a.width * a.height, 0);
  for (let pitch = Math.max(.075, Math.sqrt(area / limit)); ; pitch *= 1.07) {
    let size = 0, x = 0, y = TOP, row = 0;
    for (const a of list) {
      a.w = Math.max(1, Math.round(a.width / pitch)); a.h = Math.max(1, Math.round(a.height / pitch));
      a.first = size; size += a.w * a.h;
    }
    for (const a of list.slice().sort((a, b) => b.h - a.h)) {
      if (x + a.w > W) { y += row; row = 0; x = 0; }
      a.x = x; a.y = y; row = Math.max(row, a.h); x += a.w;
    }
    if (size <= limit && y + row <= H && list.every(a => a.w <= W)) return size;
  }
}
function describe(list, C, data, M) {
  const heads = new Int32Array(BUCKETS), half = DataUtils.toHalfFloat;
  const put = (at, a) => { for (let i = 0; i < a.length; i++) data[4 * at + i] = half(a[i]); };
  list.forEach(({origin, u, v, facing, width, height, link, first, w, h, x, y}, i) => {
    const du = u.clone().divideScalar(w), dv = v.clone().divideScalar(h), iu = 1 / du.lengthSq(), iv = 1 / dv.lengthSq();
    M[link] = i + 1; C.set([...origin, ...du, ...dv, ...facing, first, w, h, iu, iv], i * STRIDE);
    const side = Math.abs(facing.x) > .7 ? (facing.x > 0 ? 13 : -13) : Math.abs(facing.y) > .7 ? (facing.y > 0 ? 37 : -37) : (facing.z > 0 ? 79 : -79);
    const bucket = (Math.floor(facing.dot(origin) * 4 + .413) + side) & 255, at = BUCKETS + 2 + i * RECORD;
    const hi = origin.toArray().map(a => DataUtils.fromHalfFloat(half(a)));
    put(at, [...facing, heads[bucket]]); put(at + 1, [...hi, x]); put(at + 2, [...origin.toArray().map((a, j) => a - hi[j]), y]);
    put(at + 3, [...du.multiplyScalar(iu), w]); put(at + 4, [...dv.multiplyScalar(iv), h]);
    heads[bucket] = at;
  });
  const sources = [];
  list.forEach(({m, width, height}, i) => {
    const flux = width * height * (M[m + GLOW] + M[m + GLOW + 1] + M[m + GLOW + 2]);
    if (flux > 0 && M[m + GLOWMAP] < 0) sources.push({i, m, flux});
  });
  C.fill(0, PANELS);
  sources.sort((a, b) => b.flux - a.flux).slice(0, 2).forEach(({i, m}, k) => C.set([i + 1, m], PANELS + k * 2));
  heads.forEach((v, k) => { data[k * 4] = half(v); });
}
function sameFace(a, b) { return a.origin.equals(b.origin) && a.u.equals(b.u) && a.v.equals(b.v) && a.facing.equals(b.facing); }
// Reconstruct along each tangent. Stop at covered samples and reduce support across changes in proximity.
// Pad a covered texel from its immediate neighbours so bilinear filtering is defined right up to a wall.
function resolve(list, F, data, temp, noise) {
  const half = DataUtils.toHalfFloat;
  for (const {first, w, h, x, y} of list) for (let pass = 0; pass < 2; pass++) {
    const src = pass ? temp : F, stride = pass ? w * 4 : 4;
    for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) {
      const p = (first + j * w + i) * 4, open = F[p + 3];
      // At first there are few rays. Use a wider footprint on unobstructed stretches
      // only, drawing it back as more samples arrive. Keep contacts and edges narrow.
      const wide = noise * Math.max(0, Math.min(1, (open - .6) * 3));
      const radius = open < 0 ? 1 : wide ? 4 : 2;
      let r = 0, g = 0, b = 0, weight = 0;
      if (open >= 0) { r = src[p]; g = src[p + 1]; b = src[p + 2]; weight = 1; }
      for (let sign = -1; sign <= 1; sign += 2) {
        const edge = pass ? (sign < 0 ? j : h - 1 - j) : (sign < 0 ? i : w - 1 - i);
        for (let d = 1; d <= Math.min(radius, edge); d++) {
          const q = p + sign * d * stride;
          if (F[q + 3] < 0) break;
          const delta = open < 0 ? 0 : open - F[q + 3], range = 1 + (45 - 28 * wide) * delta * delta;
          const k = (d === 1 ? .78 + .16 * wide : d === 2 ? .27 + .43 * wide : d === 3 ? .46 * wide : .26 * wide) / (range * range);
          weight += k; r += src[q] * k; g += src[q + 1] * k; b += src[q + 2] * k;
          if (open < 0 && edge > 1) {
            const next = q + sign * stride;
            if (F[next + 3] >= 0 && F[next + 3] > F[q + 3]) {
              const slope = .5 * k;
              r -= slope * Math.min(src[q], src[next] - src[q]); g -= slope * Math.min(src[q + 1], src[next + 1] - src[q + 1]); b -= slope * Math.min(src[q + 2], src[next + 2] - src[q + 2]);
            }
          }
        }
      }
      if (pass && open < 0 && temp[p + 3]) { r += temp[p]; g += temp[p + 1]; b += temp[p + 2]; weight++; }
      const k = weight ? 1 / weight : 0;
      if (!pass) {
        temp[p] = r * k; temp[p + 1] = g * k; temp[p + 2] = b * k; temp[p + 3] = weight;
      } else {
        const at = ((y + j) * W + x + i) * 4;
        data[at] = half(Math.sqrt(Math.max(0, Math.min(65000, r * k)))); data[at + 1] = half(Math.sqrt(Math.max(0, Math.min(65000, g * k)))); data[at + 2] = half(Math.sqrt(Math.max(0, Math.min(65000, b * k)))); data[at + 3] = half(weight ? 1 : 0);
      }
    }
  }
}


// ---------------------------------------------------------------- workers, in a browser
/** Several workers look at the points, and tell each other what they have found; nothing waits for them. The page keeps the scene, the places of the points and the texture: `old` says what must be told again. */
class Crew {
  constructor(solve, many, table) {
    this.solve = solve; this.turn = 0; this.waiting = 0; this.dead = false; this.old = {scene: true}; this.parts = []; this.list = null; const url = new URL('./bounce-worker.js', import.meta.url), ports = Array.from({length: many}, () => []); for (let a = 0; a < many; a++) for (let b = 0; b < a; b++) { const c = new MessageChannel(); ports[a].push(c.port1); ports[b].push(c.port2); }
    this.workers = ports.map(p => { const w = new Worker(url, {type: 'module'}); w.onmessage = e => this.back(e.data); w.onerror = e => { e.preventDefault?.(); this.dead = true; }; w.postMessage({table}, p); return w; });
  }
  /** show: the texels are wanted too. */
  send(count, show) {
    const s = this.solve, old = this.old, list = this.list = s.batch.slice(0, count), many = Math.min(this.workers.length, Math.ceil(count / 8)), turn = ++this.turn, news = {turn, many, show, S: s.S}; this.waiting = many; this.parts = []; this.old = {};
    if (old.faces) news.F = s.F; if (old.scene) news.scene = {C: s.C, T: s.T, I: s.I, B: s.B, M: s.M, U: s.U, J: s.J, P: s.P, things: s.things, over: s.over}; if (old.scene || old.light) news.light = {L: s.L, lights: s.lights, Y: s.Y}; if (old.points) news.points = s.O.length / POINT; if (old.all) news.all = {F: s.F, O: s.O, R: s.R, V: s.V}; if (old.places) news.O = s.O;
    this.workers.forEach((w, k) => { w.postMessage(k < many ? {...news, part: k, list: list.slice(Math.floor(count * k / many), Math.floor(count * (k + 1) / many))} : news); });
  }
  back({turn, part, H, O, F}) { if (turn !== this.turn || !this.waiting) return; this.parts[part] = {H, O, F}; this.waiting--; }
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
    angles(s.C);
    const t = directions(); s.D.set(t.D); s.W.set(t.weight); s.K.set(t.K); s.G.set(t.G); this._known = new Map(); this._shapes = new Map(); this._grounds = new WeakMap(); this._pictures = new Map(); this._sent = 0; this._cursor = 0; this._rounds = 0; this._young = false; this._lights = []; this._lit = []; this._blend = 1; this._first = true; this._full = true; this._dress();
  }
  /** Whether light is still being worked out. */
  get busy() { return this._first || this._opening >= 0 || this._rounds > 0 || this._young || !!this._sent || !!this._crew?.list || !!this._evening || this._blend < 1; }
  /** await bounce.prepare(camera): everything worked out before the first picture. The page goes on meanwhile; without it the flat light is seen until they have done. */
  async prepare(camera) { this.update(camera); while (active === this && this._opening >= 0) { await new Promise(go => setTimeout(go, 3)); if (active === this) this.update(camera); } this._even(true); this._blend = this._shown = 1; if (active === this) this._tell(); return this; }
  /** Something has changed that cannot be seen from outside: a texture painted anew, a shape bent by the game. */
  changed() { this._full = true; this._shapes.clear(); this._pictures.clear(); this._env = null; return this; }
  update(camera) {
    if (active !== this) fail('BOUNCE_DISPOSED', 'update() after dispose(), or after another Bounce has been made: there is one at a time'); if (!camera?.isCamera) fail('BOUNCE_CAMERA', 'update(camera): the camera of the picture');
    if (this._crew?.dead) { this._crew.dispose(); this._crew = null; this._preview = null; this._evening = null; this._budget = this.settings.budget ?? 24; this._O?.fill(0); this._first = true; this._opening = -1; }
    if (this._preview && !this._advancePreview()) { this._dress(); this._tell(); return this; }
    if (this._behind && this._opening >= 0 && this._sent && !this._solve.ready()) { this._dress(); this._fade(); return this; } // C# is at the first light: nothing of the solver may be touched
    this._take(this._hide); this._hide = false; this._even(); this._dress();
    if (this._full || this.updates % LOOK === 0) this._scan();
    this._lamps(); this.updates++; this._window(camera);
    if (this._layout) this._layoutFaces();
    if (this._first) {
      this._first = false;
      if (this._crew || this._behind) { this._opening = 0; this._shown = 0; this._open(); }
      else this.settle();
    } else if (this._opening >= 0) this._open();
    else this._send();
    this._fade(); return this;
  }
  /** After the second of the first rounds the light is good enough to come in. */
  _fade() {
    this._blend = Math.min(1, this._blend + 1 / Math.min(16, Math.ceil(this.points / this._budget)));
    if (this._opening < 0 || this._opening > 2) this._shown = Math.min(1, this._shown + 1 / 24); this._tell(); }
  // A point also carries an independent group of surface samples. Even a point inside
  // a solid must run its group. See look() and put() in bounce-solve.js.
  _openingBatch(r) {
    this._sweep = r + 1; this._solve.S[PASS] = r; this._solve.S[MIX] = OPENING[r]; this._finishFace = true;
    let n = 0;
    for (let i = 0; i < this.points; i++) if (this._charts.length || !r || this._O[i * POINT + STATE] > 0) this._list[n++] = i;
    return n;
  }
  /** Works everything out now: for a picture right after a change. */
  settle() {
    this._preview = null; this._crew?.drop(); this._take(); this._evening = null; this._opening = -1; this._shown = 1;
    if (!this.points) return this;
    if (this._crew) { this._O.fill(0); this._R.fill(0); this._V.fill(0); this._F.fill(0); }
    for (let r = 0; r < OPENING.length; r++) {
      const n = this._openingBatch(r);
      if (this._crew) {
        this._solve.run(n);
        if (r === 3) { this._down(n, this._list); this._resolve(); }
      } else { this._sent = n; this._batch(n); this._take(r < 3); }
      if (r === 1) this._resolve(); this._even(true); // also fill the previous layer as in the asynchronous path
    }
    if (this._crew) this._crew.old.all = true;
    this._blend = 1; this._young = false; this._begin(); return this;
  }
  /** The same four rounds behind the picture, by the workers or by C#. What the camera has come to meanwhile is left for _send. */
  _open() {
    const crew = this._crew; if (crew?.list) return;
    if (this._opening === OPENING.length) {
      this._opening = -1; this._young = false;
      for (let i = 0; i < this.points && !this._young; i++) this._young = this._O[i * POINT + STATE] === 0;
      this._begin(); return;
    }
    const r = this._opening++, n = this._openingBatch(r), show = r === 1 || r === 3;
    if (n && crew) crew.send(n, show);
    else if (n) { this._sent = n; this._hide = !show; this._batch(n); }
  }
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
    let n = 0; for (const [mesh] of things) n += mesh.isInstancedMesh ? mesh.count : 1; const {M, L} = s.scenery(n, this._lit.length), box = this._bounds = [1e30, 1e30, 1e30, -1e30, -1e30, -1e30]; this._M = M; this._layout = []; this._L = L; this._was = null; let o = 0;
    for (const [mesh, shape, look] of things) {
      const map = this._picture(look.map), glowMap = this._picture(look.glowMap), t = look.map ?? look.glowMap; if (t?.matrixAutoUpdate) t.updateMatrix(); const uv = t ? t.matrix.elements : [1, 0, 0, 0, 1, 0, 0, 0, 1], b = shape.box;
      for (let i = 0, many = mesh.isInstancedMesh ? mesh.count : 1; i < many; i++, o += THING) {
        if (mesh.isInstancedMesh) { mesh.getMatrixAt(i, _m); _m.premultiply(mesh.matrixWorld); } else _m.copy(mesh.matrixWorld); for (let k = 0; k < 3; k++) { M[o + LOW + k] = 1e30; M[o + LOW + 3 + k] = -1e30; } for (let k = 0; k < 8; k++) { _v.set(k & 1 ? b.max.x : b.min.x, k & 2 ? b.max.y : b.min.y, k & 4 ? b.max.z : b.min.z).applyMatrix4(_m); for (let c = 0; c < 3; c++) { const v = _v.getComponent(c); M[o + LOW + c] = Math.min(M[o + LOW + c], v); M[o + LOW + 3 + c] = Math.max(M[o + LOW + 3 + c], v); } }
        for (let c = 0; c < 3; c++) { const pad = 1e-5 * (1 + Math.abs(M[o + LOW + c]) + Math.abs(M[o + LOW + 3 + c])); M[o + LOW + c] -= pad; M[o + LOW + 3 + c] += pad; box[c] = Math.min(box[c], M[o + LOW + c]); box[c + 3] = Math.max(box[c + 3], M[o + LOW + 3 + c]); }
        faces(this._layout, shape, look, o, _m);
        const flat = Math.abs(_m.determinant()) < 1e-18, e = _m.invert().elements; for (let r = 0; r < 3; r++) for (let c = 0; c < 4; c++) M[o + r * 4 + c] = e[c * 4 + r]; if (flat) for (let c = 0; c < 6; c++) M[o + LOW + c] = 1e29; let tint = [1, 1, 1]; if (mesh.isInstancedMesh && mesh.instanceColor) { mesh.getColorAt(i, _c); tint = _c.toArray(); }
        M[o + ROOT] = shape.root; M[o + SIDE] = look.side; for (let c = 0; c < 3; c++) { M[o + COLOR + c] = look.color[c] * tint[c]; M[o + GLOW + c] = look.glow[c] * tint[c]; } M[o + MAP] = map; M[o + GLOWMAP] = glowMap; for (let k = 0; k < 6; k++) M[o + UV + k] = uv[(k % 3) * 3 + (k > 2 ? 1 : 0)]; M[o + CUT] = look.cut; M[o + CAST] = mesh.castShadow ? 1 : 0; M[o + TINTED] = look.tinted ? 1 : 0;
      }
    }
    if (this._crew) { this._crew.old.scene = true; this._crew.old.places = true; } const {P} = s.pictures(this._wanted.length); this._wanted.forEach((p, i) => P.set(p.data, i * SIDEP * SIDEP * 4)); s.over_(); this.things = n; if (!n) box.fill(0); if (this._O) for (let i = 0; i < this.points; i++) if (this._O[i * POINT + STATE] < 0) { this._O.fill(0, i * POINT, i * POINT + POINT); this._young = true; } this._begin();
  }
  _layoutFaces() {
    this._preview = null; this._evening = null;
    const s = this._solve, list = this._layout; this._layout = null;
    const limit = this.points * SLOTS;
    if (list.length > limit) list.length = limit;
    const size = layout(list, limit);
    // A coprime stride visits every point once and scatters a moving light over the whole face.
    let stride = Math.ceil(this.points * .381);
    for (;;) {
      let a = stride, b = this.points;
      while (b) [a, b] = [b, a % b];
      if (a === 1) break;
      stride++;
    }
    s.S[SCATTER] = stride;
    // A door can change atlas packing. Only retain samples from the very same world-space rectangle.
    const packed = (a, b) => b && a.first === b.first && a.w === b.w && a.h === b.h && a.x === b.x && a.y === b.y && sameFace(a, b);
    if (this._saved || (this._visible && !list.every((a, i) => packed(a, this._charts[i])))) {
      // Do not expose a partially computed sweep when a door moves. Repack both displayed
      // layers as well as the raw values, so the blend can continue without a jump.
      const old = this._saved ?? {samples: this._F.slice(), atlas: this._atlas.slice(), previous: this._previous.slice()};
      this._saved = null; this._visible = true;
      for (const a of list) {
        const b = this._charts.find(t => sameFace(a, t));
        for (let j = 0; j < a.h; j++) for (let i = 0; i < a.w; i++) {
          const p = (a.first + j * a.w + i) * 4, dest = ((a.y + j) * W + a.x + i) * 4;
          if (!b) {
            this._F.fill(0, p, p + 3); this._F[p + 3] = -1;
            this._atlas.fill(0, dest, dest + 4); this._previous.fill(0, dest, dest + 4);
            continue;
          }
          const x = Math.floor((i + .5) * b.w / a.w), y = Math.floor((j + .5) * b.h / a.h);
          const q = (b.first + y * b.w + x) * 4, src = ((b.y + y) * W + b.x + x) * 4;
          for (let k = 0; k < 4; k++) {
            this._F[p + k] = old.samples[q + k];
            this._atlas[dest + k] = old.atlas[src + k]; this._previous[dest + k] = old.previous[src + k];
          }
        }
      }
      if (this._crew) { this._crew.drop(); this._crew.old.faces = true; }
      this._finishFace = false;
      map.addLayerUpdate(this._layer + 1);
    }
    this._charts = list; s.S[CHARTS] = list.length; s.S[PATCHES] = size;
    describe(list, s.C, this._atlas, this._M);
    if (this._visible) { map.addLayerUpdate(this._layer); map.needsUpdate = true; }
    if (this._crew) this._crew.old.scene = true;
  }

  // Split the first (cold) reconstruction across frames while round three runs.
  // The snapshot is private: C# owns the solver arrays until ready().
  _advancePreview() {
    const p = this._preview, start = p.next;
    let samples = 0;
    do {
      const face = this._charts[p.next++];
      samples += face.w * face.h;
    } while (samples < 3000 && p.next < this._charts.length);
    resolve(this._charts.slice(start, p.next), p.samples, this._atlas, this._scratch, 1);
    if (p.next < this._charts.length) return false;
    this._preview = null; this._visible = true; map.addLayerUpdate(this._layer); map.needsUpdate = true;
    return true;
  }
  _resolve() {
    if (this._finishFace && this._charts.length && this._opening === 2 && !this._visible) {
      this._preview = {next: 0, samples: this._F.slice(0, this._solve.S[PATCHES] * 4)};
      this._finishFace = false; return;
    }
    if (this._finishFace && this._charts.length) {
      const noise = Math.min(1, Math.max(0, (this._rounds - 6) / 10));
      if (this._visible) {
        this._even(true); // a sweep in one or two updates: the last one is still being evened out
        const n = this._solve.S[PATCHES] * 4, parts = Math.max(1, Math.min(6, Math.ceil(this.points / this._budget) - 1));
        if (!(this._kept?.length >= n)) this._kept = new Float64Array(n);
        this._kept.set(this._F.subarray(0, n)); this._after ??= new Uint16Array(W * H * 4); this._after.set(this._atlas);
        this._evening = {next: 0, noise, each: Math.ceil(n / 4 / parts)};
      } else {
        resolve(this._charts, this._F, this._atlas, this._scratch, noise);
        this._blend = 1; this._visible = true; map.addLayerUpdate(this._layer); map.needsUpdate = true;
      }
    }
    this._finishFace = false;
  }
  // A lamp that flickers finishes a sweep several times a second. Even it out over a few updates,
  // from a copy (the solver goes on with its own), and show it when all of it is there.
  _even(all = false) {
    const e = this._evening; if (!e) return;
    const start = e.next;
    for (let samples = 0; e.next < this._charts.length && (all || samples < e.each);) { const face = this._charts[e.next++]; samples += face.w * face.h; }
    resolve(this._charts.slice(start, e.next), this._kept, this._after, this._scratch, e.noise);
    if (e.next < this._charts.length) return;
    this._evening = null; this._previous.set(this._atlas); this._atlas.set(this._after); this._blend = 0;
    map.addLayerUpdate(this._layer); map.addLayerUpdate(this._layer + 1); map.needsUpdate = true;
  }
  _begin() { this._sweep ??= 0; this._rounds = MIXES.length; this._cursor = 0; }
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
    }); if (this._crew) this._crew.old.light = true;
    this._rounds = MIXES.length; // a moving light must not restart at point zero each frame
  }
  /** Where the grid is: over the whole scene when that is small enough, otherwise around the camera. */
  _window(camera) {
    const b = this._bounds, o = this.settings, S = this._solve.S; let step = o.spacing ?? .5; const fits = s => [0, 1, 2].map(c => Math.max(2, Math.ceil(b[c + 3] / s - SHIFT) - Math.floor(b[c] / s - SHIFT) + 1)), many = n => n[0] * n[1] * n[2]; let n = fits(step); if (o.spacing === null) while (many(n) > o.points && step < 2) n = fits(step = Math.min(2, step * 1.12)); const whole = many(n) <= o.points;
    if (!whole) { const y = Math.min(n[1], Math.max(4, Math.round(Math.cbrt(o.points / 9)))), side = Math.floor(Math.sqrt(o.points / y)); n = [side, y, side]; } let corner = [0, 1, 2].map(c => Math.floor(b[c] / step - SHIFT));
    if (!whole) { camera.updateWorldMatrix(true, false); _v.setFromMatrixPosition(camera.matrixWorld); const wish = [0, 1, 2].map(c => Math.floor(_v.getComponent(c) / step - SHIFT) - Math.floor(n[c] * (c === 1 ? .35 : .5)) + (c === 1 ? 0 : 1)); wish[1] = Math.max(corner[1], Math.min(wish[1], corner[1] + fits(step)[1] - n[1])); corner = this._corner && this._step === step && wish.every((v, i) => Math.abs(v - this._corner[i]) < 2) ? this._corner : wish; }
    const same = this.points === many(n) && this._step === step && this._n.every((v, i) => v === n[i]); if (same && corner.every((v, i) => v === this._corner[i])) { this._whole = whole; return; }
    const crew = this._crew;
    if (crew) { crew.drop(); crew.old.places = true; }
    if (!same) {
      this._evening = null;
      if (this._visible && this._charts.length) this._saved = {samples: this._F, atlas: this._atlas, previous: this._previous}; // a changed grid need not black out the walls
      if (crew) { crew.old.points = true; this._opening = 0; if (!this._saved) this._shown = 0; }
      this.points = many(n); const g = this._solve.grid(this.points); this._O = g.O; this._R = g.R; this._V = g.V; this._F = g.F; this._visible = false; this._layout ??= this._charts?.map(a => ({...a})) ?? []; this._list = g.batch;
      this._n = n; this._step = this.spacing = step; map.dispose(); this._layer = Math.ceil(this.points / LAYER); const depth = this._layer + 2; this._data = g.texels ?? new Uint16Array(W * H * depth * 4);
      this._atlas = this._data.subarray(this._layer * W * H * 4, (this._layer + 1) * W * H * 4); this._previous = this._data.subarray((this._layer + 1) * W * H * 4);
      this._scratch = new Float32Array(Math.min(this._F.length, W * H * 4)); this._done = !!g.texels;
      map.image = {data: this._data, width: W, height: H, depth}; anew = true; this._begin(); if (this.updates > 1) this._young = true; }
    else { const [ox, oy, oz] = this._corner, at = (i, c, k) => { const m = c === 0 ? i % n[0] : c === 2 ? Math.floor(i / n[0]) % n[2] : Math.floor(i / (n[0] * n[2])); return k + ((m - k) % n[c] + n[c]) % n[c]; }; for (let i = 0; i < this.points; i++) if (at(i, 0, corner[0]) !== at(i, 0, ox) || at(i, 1, corner[1]) !== at(i, 1, oy) || at(i, 2, corner[2]) !== at(i, 2, oz)) { this._O.fill(0, i * POINT, i * POINT + POINT); this._place(i); } this._young = true; map.needsUpdate = true; }
    this._corner = corner; this._whole = whole; S[NX] = n[0]; S[NY] = n[1]; S[NZ] = n[2]; S[STEP] = step; S[SHIFTED] = SHIFT; S[CX] = corner[0]; S[CY] = corner[1]; S[CZ] = corner[2];
  }
  _place(i) { const o = ((i >> 8) * H + ((i >> 4) & 15) * TALL + WIDE) * W * 4 + ((i & 15) * WIDE + EDGE) * 4, O = this._O, half = DataUtils.toHalfFloat; for (let k = 0; k < 3; k++) this._data[o + k] = half(O[i * POINT + k]); this._data[o + 3] = half(O[i * POINT + STATE] > 0 ? 1 : 0); map.addLayerUpdate(i >> 8); }
  /** What the last batch has found goes into the texture. */
  _take(hidden = false) {
    const crew = this._crew;
    if (crew) {
      if (!crew.list || crew.waiting) return;
      const {list, parts} = crew, O = this._O;
      let k = 0;
      for (const p of parts) for (let i = 0; i * POINT < p.O.length; i++, k++) {
        for (let c = 0; c < POINT; c++) O[list[k] * POINT + c] = p.O[i * POINT + c];
        if (p.F) {
          for (let l = 0, j = list[k] * this._solve.S[SCATTER] % this.points; l < SLOTS && j < this._solve.S[PATCHES]; l++, j += this.points) {
            const at = (i * SLOTS + l) * 4; for (let z = 0; z < 4; z++) this._F[j * 4 + z] = p.F[at + z];
          }
        }
        if (p.H) this._texels(list[k], p.H, i * (SPOTS * 2 + FACES * 3));
      }
      if (parts[0]?.H) { map.needsUpdate = true; this._resolve(); }
      crew.drop(); return;
    }
    this._wait(); const n = this._sent; this._sent = 0; if (n && !hidden) { this._down(n, this._list); this._resolve(); }
  }
  _down(n, list) {
    if (!n) return; if (this._done) { for (let k = 0; k < n; k++) this._place(list[k]); map.needsUpdate = true; return; } const half = DataUtils.toHalfFloat, data = this._data, R = this._R, V = this._V;
    for (let k = 0; k < n; k++) { const i = list[k], at = ((i >> 8) * H + ((i >> 4) & 15) * TALL) * W * 4 + (i & 15) * WIDE * 4; for (let y = 0, q = i * SPOTS * 2; y < WIDE; y++) for (let x = 0, o = at + y * W * 4; x < WIDE; x++, o += 4, q += 2) { data[o] = half(V[q]); data[o + 1] = half(V[q + 1]); } for (let y = 0, q = i * FACES * 3; y < EDGE; y++) for (let x = 0, o = at + (WIDE + y) * W * 4; x < EDGE; x++, o += 4, q += 3) { data[o] = half(Math.min(65000, R[q])); data[o + 1] = half(Math.min(65000, R[q + 1])); data[o + 2] = half(Math.min(65000, R[q + 2])); } this._place(i); } map.needsUpdate = true;
  }
  /** The texels a worker has made of a point. */
  _texels(i, T, q) { const at = ((i >> 8) * H + ((i >> 4) & 15) * TALL) * W * 4 + (i & 15) * WIDE * 4, data = this._data; for (let y = 0; y < WIDE; y++) for (let x = 0, o = at + y * W * 4; x < WIDE; x++, o += 4) { data[o] = T[q++]; data[o + 1] = T[q++]; } for (let y = 0; y < EDGE; y++) for (let x = 0, o = at + (WIDE + y) * W * 4; x < EDGE; x++, o += 4) { data[o] = T[q++]; data[o + 1] = T[q++]; data[o + 2] = T[q++]; } this._place(i); }
  _send() {
    if (this._crew?.list) return; const O = this._O, list = this._list, most = Math.min(this._budget, this.points); let n = 0; if (this._young) { for (let i = 0; i < this.points && n < most; i++) if (O[i * POINT + STATE] === 0) list[n++] = i; for (let i = 0; i < this.points && n < most; i++) if (O[i * POINT + STATE] > 0 && O[i * POINT + AGE] < 5) list[n++] = i; if (n < most) this._young = n > 0; }
    this._solve.S[PASS] = n ? -1 : this._sweep;
    const round = MIXES.length - Math.max(1, this._rounds);
    this._solve.S[MIX] = MIXES[round];
    if (!n && this._rounds > 0) {
      while (n < most && this._cursor < this.points) {
        const i = this._cursor++;
        if (this._charts.length || O[i * POINT + STATE] > 0) list[n++] = i;
      }
      if (this._cursor >= this.points) { this._cursor = 0; this._rounds--; this._sweep++; this._finishFace = true; }
    }
    if (n && this._crew) this._crew.send(n, true);
    else if (n) { this._sent = n; this._batch(n); }
  }
  _tell() { if (anew) { map.clearLayerUpdates(); map.needsUpdate = true; } const c = this._corner, n = this._n, s = this._step; AT[0].set((c[0] + SHIFT) * s, (c[1] + SHIFT) * s, (c[2] + SHIFT) * s, s); AT[1].set(...n, this.settings.strength); AT[2].set(...c.map((v, i) => (v % n[i] + n[i]) % n[i]), this._whole ? 1 : 0); AT[3].set(this.settings.keep, this._shown, this._layer, this._visible && this._charts.length ? 1 + this._blend : 0); }
}
const GROUND = {isMeshStandardMaterial: true, visible: true, opacity: 1, color: new Color(1, 1, 1), side: 0, vertexColors: true};
