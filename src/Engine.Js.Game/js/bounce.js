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
import {BackSide, Box3, DetachedBindMode, BufferAttribute, BufferGeometry, Camera, Color, CubeCamera, DataArrayTexture, DataUtils, DoubleSide, FloatType, HalfFloatType, LinearFilter, Matrix4, Mesh, NoBlending, NoToneMapping, RGBAFormat, Scene, ShaderChunk, ShaderLib, ShaderMaterial, UniformsLib, Vector3, Vector4, WebGLCubeRenderTarget, WebGLRenderTarget} from 'three';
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
// How many things that move are followed closely, how many more while they change places, bones in all, bones of one.
// A browser may allow a fragment shader only 224 vectors (WebGL2 promises no more): there the nearest few, and the rest as balls.
let MOVERS = 14, SPARE = 4, BONES = 40, OWN = 20;
let motion; // allocated with the first Bounce, shared by the lit materials
const crowd = same(new Vector4(0, 0, 0, 0));
const PARS = `
#ifdef ENGINE_BOUNCE
uniform highp sampler2DArray bounceMap; uniform vec4 bounceAt[4]; // corner, metres between | points each way, strength | cell of the corner (round the grid), fade | how much of the flat light stays, 0..1: how far it has come in
// Records in world space. The first two vectors bound the whole list. A group
// bounds the capsules of one skin (or one solid). Boxes follow the last group.
uniform vec4 bounceMotion[MOTION_SIZE];
uniform vec4 bounceCrowd;
vec4 bounceEntry(int i) {
  return texelFetch(bounceMap, ivec3(i%192, i/192, int(bounceAt[3].z)+1), 0);
}
// A low ball for each distant actor. Read only this world cell, including
// any ball centred in a neighbour that can reach this point.
float bounceDistant(vec3 p, vec3 n) {
  p -= bounceCrowd.xyz;
  ivec2 tile = ivec2(floor(p.xz * bounceCrowd.w) + 8.);
  if (any(lessThan(tile, ivec2(0))) || any(greaterThan(tile, ivec2(15)))) return 1.;
  float light = 1.;
  for (int i = 0; i < 2; i++) {
    ivec4 ids = ivec4(bounceEntry(32 * tile.y + 2 * tile.x + i));
    for (int j = 0; j < 4; j++) {
      int id = ids[j] - 1;
      if (id < 0) return light;
      vec4 ball = bounceEntry(512 + id);
      vec3 d = ball.xyz - p;
      float r = abs(ball.w), t = inversesqrt(max(r*r, dot(d,d))), s = r*t;
      float amount = ball.w < 0. ? bounceEntry(1024 + id/4)[id%4] : 1.;
      light *= 1. - .61 * max(0.,dot(n,d)*t) * s*s * smoothstep(.33334,.6,s) * amount;
    }
  }
  return light;
}
// The integral of a cosine over a sphere's projected disk is r²/d² times
// the cosine to its centre. Extend that disk along the visible part of a bone.
float bounceBone(vec3 p, vec3 n, vec4 a, vec4 b) {
  vec3 v = b.xyz - a.xyz, q = a.xyz - p;
  float len2 = max(1e-9, dot(v,v)), t = clamp(-dot(q,v) / len2, 0., 1.);
  q += t * v;
  float r = a.w, inv = inversesqrt(max(r*r, dot(q,q))), size = r * inv;
  float cosine = max(0., dot(q,n) * inv);
  float axial = dot(q,v) * inv;
  float along = sqrt(max(0., len2 - axial * axial)) * inv / (1. + abs(axial) * inv);
  float area = size * (size + (1. - size * size) * min(.82, .59 * along));
  return min(.985, cosine * area) * smoothstep(.042, .19, size) * b.w;
}
// Integral along one edge of a rectangle, projected onto the unit sphere.
// Coordinates are permuted so x points from the receiver to the face.
// atan(y/d) in [-pi/2,pi/2], with d positive.
vec4 bounceArc(vec4 y, vec4 d) {
  vec4 a = abs(y), t = min(a,d) / max(a,d);
  vec4 v = t * (.995354 + t*t * (-.288690 + t*t * .079340));
  return sign(y) * mix(v, 1.570796327 - v, step(d,a));
}
float bounceFace(vec3 q, vec3 n, vec3 h) {
  float x = abs(q.x) - h.x;
  if (x <= .0001) return 0.;
  vec4 edge = vec4(q.z - h.z, q.z + h.z, q.y - h.y, q.y + h.y);
  vec4 d = sqrt(x*x + edge*edge);
  vec4 start = edge.zzxx, stop = edge.wwyy;
  vec4 arc = (bounceArc(stop,d) - bounceArc(start,d)) / d;
  vec4 weight = x*n.zzyy - edge*(sign(q.x)*n.x);
  return dot(arc * weight, vec4(1.,-1.,1.,-1.)) * .159154943;
}
float bounceCover(vec3 p, vec3 n) {
  vec4 lo = bounceMotion[0], hi = bounceMotion[1];
  if (any(lessThan(p, lo.xyz)) || any(greaterThan(p, hi.xyz))) return 1.;
  float open = 1.;
  int i = 2;
  while (i < int(lo.w)) {
    vec4 group = bounceMotion[i], info = bounceMotion[i+1];
    int end = int(info.w);
    vec3 d = group.xyz - p;
    if (dot(d,d) < group.w) {
      float light = 1.;
      for (int j = i+2; j < end; j += 2)
        light *= 1. - bounceBone(p,n,bounceMotion[j],bounceMotion[j+1]);
      // A small raised foot still contributes to the broad shadow of the
      // whole pose. Fade at the group's boundary instead of cutting it off.
      float edge = smoothstep(.58 * group.w, group.w, dot(d,d));
      open *= mix(1., light, info.x * (1. - edge));
    }
    i = end;
  }
  for (; i < int(hi.w); i += 4) {
    vec4 centre = bounceMotion[i], u = bounceMotion[i+1], v = bounceMotion[i+2], w = bounceMotion[i+3];
    mat3 basis = mat3(u.xyz,v.xyz,w.xyz);
    vec3 q = (centre.xyz - p) * basis, h = vec3(u.w,v.w,w.w), normal = n * basis;
    vec3 gap = max(abs(q) - h, vec3(0.));
    float far = dot(gap,gap) / dot(h,h);
    if (far >= 2.25 || dot(abs(normal),h) + dot(q,normal) <= .0001) continue;
    float solid = bounceFace(q, normal, h) + bounceFace(q.yzx, normal.yzx, h.yzx) + bounceFace(q.zxy, normal.zxy, h.zxy);
    open *= 1. - clamp(solid, 0., .96) * (1. - smoothstep(.65,2.25,far)) * centre.w;
  }
  // Blocked directions see some light returned by the blockers themselves.
  return mix(.11, 1., open);
}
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
      else if (last.w == 0. && light.w > .99) light.w = -(bounceAt[3].w - 1.); // newly stationary face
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
  if (part <= 0.) return plane.w < 0. ? vec4(plane.rgb * bounceAt[1].w, -plane.w) : vec4(0.);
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
  vec4 light = sum.w > 0. ? vec4(sum.rgb / sum.w * bounceAt[1].w, part) : vec4(0.);
  if (plane.w < 0.) light = mix(light, vec4(plane.rgb * bounceAt[1].w, 1.), -plane.w);
  return light;
}
#endif
`, BEFORE = `
#if defined( ENGINE_BOUNCE ) && defined( RE_IndirectDiffuse )
  vec3 bounceFlat = irradiance;
  vec3 bouncePoint = ( vec4( geometryPosition - viewMatrix[ 3 ].xyz, 0. ) * viewMatrix ).xyz;
  vec3 bounceDirection = inverseTransformDirection( geometryNormal, viewMatrix );
  vec4 bounced = bounceLight( bouncePoint, bounceDirection ); bounced.a *= bounceAt[ 3 ].y;
  float bounceVisibility = 1.;
  if (bounceMotion[1].w > 0. && bounceAt[1].w > 0.) bounceVisibility = bounceCover(bouncePoint, bounceDirection);
  if (bounceCrowd.w > 0. && bounceAt[1].w > 0.) bounceVisibility *= bounceDistant(bouncePoint, bounceDirection);
  // Outside the volume the incoming diffuse light is the flat light. Leave
  // the explicit keep term and the input to specular occlusion untouched.
  float bounceOutside = mix(1., bounceVisibility, min(1.,bounceAt[1].w) * bounceAt[3].y);
  irradiance = mix( irradiance * bounceOutside, bounced.rgb * bounceVisibility + irradiance * bounceAt[3].x, bounced.a );
#endif
`, AFTER = `
#if defined( ENGINE_BOUNCE ) && defined( RE_IndirectDiffuse )
  #if defined( RE_IndirectSpecular )
    float bounceOpen = mix( 1., min( 1., dot( bounced.rgb, vec3( .3333 ) ) / max( 1e-4, dot( bounceFlat + iblIrradiance, vec3( .3333 ) ) ) + bounceAt[3].x ), bounced.a ); radiance *= bounceOpen; // what is dark has no bright sky in its reflections either
    #ifdef USE_CLEARCOAT
      clearcoatRadiance *= bounceOpen;
    #endif
    iblIrradiance *= mix( bounceOutside, bounceAt[3].x, bounced.a );
  #endif
#endif
`;
let patched = false; function patch(renderer) {
  if (patched) return; patched = true;
  if (renderer.capabilities?.maxFragmentUniforms < 512) { MOVERS = 3; SPARE = 2; BONES = OWN = 20; }
  const size = 2 + (MOVERS + SPARE) * 4 + BONES * 2; motion = new Float32Array(size * 4);
  for (const k of ['lights_physical_pars_fragment', 'lights_phong_pars_fragment', 'lights_lambert_pars_fragment', 'lights_toon_pars_fragment']) ShaderChunk[k] += PARS.replace('MOTION_SIZE', size); ShaderChunk.lights_fragment_maps = BEFORE + ShaderChunk.lights_fragment_maps + AFTER;
  for (const u of [UniformsLib.lights, ...['standard', 'physical', 'phong', 'lambert', 'toon'].map(k => ShaderLib[k].uniforms)]) Object.assign(u, {bounceAt: {value: AT}, bounceMap: {value: map}, bounceMotion: {value: motion}, bounceCrowd: {value: crowd}});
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


// A box leaving a plane exposes samples that used to be inside it. The new
// rays take a sweep. For that interval continue the surrounding light into
// the footprint. A short step keeps the previous layer for a dissolve.
// Never write into the solver's history.
function uncover(charts, atlas, previous, bounds) {
  const half = DataUtils.toHalfFloat, read = DataUtils.fromHalfFloat;
  const centre = bounds.getCenter(_p), size = bounds.getSize(_size).multiplyScalar(.5);
  const pad = Math.min(1, .85 * (size.x + size.y + size.z - Math.max(size.x, size.y, size.z)));
  const reach = a => Math.abs(a.x)*size.x + Math.abs(a.y)*size.y + Math.abs(a.z)*size.z;
  if (pad < .001) return;
  for (const {origin, u, v, facing, width, height, w, h, x, y} of charts) {
    const offset = _v.subVectors(centre, origin);
    const z = offset.dot(facing), depth = reach(facing);
    if (z + depth <= .001 || z - depth >= pad) continue;
    const cx = offset.dot(u) / width, cy = offset.dot(v) / height;
    const rx = reach(u) / width, ry = reach(v) / height;
    const dx = width / w, dy = height / h;
    const left = Math.floor((cx-rx-pad)/dx), right = Math.ceil((cx+rx+pad)/dx);
    const bottom = Math.floor((cy-ry-pad)/dy), top = Math.ceil((cy+ry+pad)/dy);
    for (let j = Math.max(0,bottom+1); j < Math.min(top,h); j++) {
      for (let i = Math.max(0,left+1); i < Math.min(right,w); i++) {
        const d = Math.max(0, z-depth, Math.abs((i+.5)*dx-cx)-rx, Math.abs((j+.5)*dy-cy)-ry) / pad;
        if (d >= 1) continue;
        const k = 1 - d*d*(3-2*d);
        const p = ((y+j)*W+x+i)*4;
        let sum = 0, red = 0, green = 0, blue = 0;
        for (let side = 0; side < 4; side++) {
          const a = side === 0 ? left : side === 1 ? right : i;
          const b = side === 2 ? bottom : side === 3 ? top : j;
          if (a < 0 || b < 0 || a >= w || b >= h) continue;
          const q = ((y+b)*W+x+a)*4;
          if (!atlas[q+3]) continue;
          const delta = (a-i)*dx + (b-j)*dy, weight = 1 / (delta*delta);
          sum += weight; red += weight*read(atlas[q]); green += weight*read(atlas[q+1]); blue += weight*read(atlas[q+2]);
        }
        if (!sum) continue;
        const blend = atlas[p+3] ? k : 1;
        for (let c = 0; c < 3; c++) {
          const value = blend * (c === 0 ? red : c === 1 ? green : blue) / sum;
          atlas[p+c] = half(read(atlas[p+c]) * (1-blend) + value);
          if (previous) previous[p+c] = atlas[p+c];
        }
        atlas[p+3] = half(1);
        if (previous) previous[p+3] = atlas[p+3];
      }
    }
  }
}

// ---------------------------------------------------------------- moving occluders
// The slow solver never sees a posed triangle. In bind space fit a capsule
// to each bone's vertices, then use the very same transform as skinning.
// A glTF with several materials often shares all its attributes across meshes.
function skinParts(position, indices, weights) {
  const boxes = [];
  for (let i = 0; i < position.count; i++) {
    let best = 0, bone = -1;
    for (let k = 0; k < 4; k++) {
      const w = weights.getComponent(i, k);
      if (w > best) { best = w; bone = indices.getComponent(i, k); }
    }
    if (bone < 0) continue;
    (boxes[bone] ??= new Box3()).expandByPoint(_p.fromBufferAttribute(position, i));
  }
  const parts = [];
  boxes.forEach((box, index) => {
    const size = box.getSize(new Vector3()).multiplyScalar(.5), a = box.getCenter(new Vector3()), b = a.clone();
    const axis = longest(size);
    const wide = size.getComponent(axis), radius = .5 * (size.getComponent((axis+1)%3) + size.getComponent((axis+2)%3));
    if (!(radius > 0)) return;
    const d = Math.max(0, wide - radius);
    a.setComponent(axis, a.getComponent(axis) - d); b.setComponent(axis, b.getComponent(axis) + d);
    parts.push({index, a, b, radius, area: wide * radius});
  });
  return parts.sort((a,b) => b.area - a.area);
}

const _skin = new Matrix4(), _pose = new Matrix4(), _size = new Vector3(), _axis = new Vector3();
function longest(size) {
  return size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);
}
function blocks(m) {
  return m && m.visible !== false && m.colorWrite !== false && m.depthWrite !== false && !(m.opacity < .9 || m.transmission > .5 || m.alphaHash);
}
function included(o) {
  for (; o; o = o.parent) if (!o.visible || o.userData.bounce === false || o.isInstancedLod || o.isOcean || o.isTerrain) return false;
  return true;
}
function put4(i, p, w) {
  motion[i*4] = p.x; motion[i*4+1] = p.y; motion[i*4+2] = p.z; motion[i*4+3] = w;
}
// Keep the best projected sizes, with room for the outgoing ones. No
// frustum cut: the floor can still see a person just outside the picture.
class Moving {
  constructor() {
    this.shapes = new WeakMap();
    this.rigs = new WeakMap();
    this.skins = new WeakMap();
    this.entries = new WeakMap();
    this.list = [];
    this.eye = new Vector3();
    this.bounds = new Box3();
    this.tick = 0;
  }
  start(camera) {
    this.tick++;
    this.list.length = 0;
    camera.updateWorldMatrix(true, false);
    this.eye.setFromMatrixPosition(camera.matrixWorld);
    this.ortho = camera.isOrthographicCamera;
  }
  // Most of a crowd's scene nodes are bones. A bare rig has no materials
  // to dress. Check its edges, including order, so a new attachment, even
  // in place of an old bone, will still be visited on its first frame.
  bare(root) {
    const known = this.rigs.get(root);
    if (known) {
      let next = 1;
      for (let i = 0; i < known.length; i++) {
        const children = known[i].children;
        for (let j = 0; j < children.length; j++) if (children[j] !== known[next++]) {
          this.rigs.delete(root);
          return false;
        }
      }
      if (next === known.length) return true;
      this.rigs.delete(root);
    }
    const nodes = [root];
    for (let i = 0; i < nodes.length; i++) {
      for (const c of nodes[i].children) {
        if (!c.isBone) return false;
        nodes.push(c);
      }
    }
    this.rigs.set(root, nodes);
    return true;
  }
  add(mesh, strength) {
    const g = mesh.geometry, {position, skinIndex, skinWeight} = g.attributes;
    if (!position || !g.drawRange.count || !(Array.isArray(mesh.material) ? mesh.material.some(blocks) : blocks(mesh.material))) return;
    let parts = null;
    if (mesh.isSkinnedMesh) {
      if (!mesh.skeleton || !skinIndex || !skinWeight) return;
      // SkeletonUtils.clone gives each material its own Skeleton wrapper
      // around the very same cloned bones.
      const root = mesh.skeleton.bones[0];
      if (!root) return;
      let used = this.skins.get(root);
      if (!used) this.skins.set(root, used = new WeakMap());
      if (used.get(position) === this.tick || !included(mesh)) return;
      used.set(position, this.tick);
      let shape = this.shapes.get(position);
      if (!shape || shape.indices !== skinIndex || shape.weights !== skinWeight || shape.version !== position.version ||
          shape.iv !== skinIndex.version || shape.wv !== skinWeight.version) {
        shape = {indices: skinIndex, weights: skinWeight, version: position.version, iv: skinIndex.version, wv: skinWeight.version,
          parts: skinParts(position, skinIndex, skinWeight)};
        this.shapes.set(position, shape);
      }
      parts = shape.parts;
      if (!parts.length) return;
      mesh.updateWorldMatrix(true, false);
    }
    if (!g.boundingBox) g.computeBoundingBox();
    const box = g.boundingBox, count = mesh.isInstancedMesh ? mesh.count : 1;
    let items = this.entries.get(mesh);
    if (!items) this.entries.set(mesh, items = []);
    if (items.length > count) items.length = count;
    for (let i = 0; i < count; i++) {
      const item = items[i] ??= {mesh, i, centre: new Vector3(), fade: 0, detail: 0, tick: 0};
      let matrix = mesh.matrixWorld;
      if (mesh.isInstancedMesh) { mesh.getMatrixAt(i, _m); matrix = _m.premultiply(matrix); }
      box.getCenter(item.centre).applyMatrix4(matrix);
      const radius = .5 * box.getSize(_size).length() * matrix.getMaxScaleOnAxis();
      if (!(radius > 1e-5 && Number.isFinite(radius + item.centre.lengthSq()))) continue;
      item.fresh = !item.tick || item.tick !== this.tick - 1;
      if (item.fresh) item.detail = item.fade = 0;
      item.tick = this.tick; item.strength = strength; item.parts = parts;
      item.score = radius * radius / (this.ortho ? 1 : .01 + item.centre.distanceToSquared(this.eye));
      if (item.fade) item.score *= 1.18;
      this.list.push(item);
    }
  }
  capsule(a, b, r, weight) {
    if (!(r > 1e-6 && Number.isFinite(r + a.lengthSq() + b.lengthSq()))) return;
    put4(this.at++, a, r); put4(this.at++, b, weight);
    this.range = Math.max(this.range, Math.sqrt(Math.max(a.distanceToSquared(this.centre), b.distanceToSquared(this.centre))) + 6.25 * r);
  }
  group(item, matrix) {
    const {mesh, parts, centre, detail} = item, first = this.at;
    this.at += 2; this.range = 0; this.centre = centre;
    if (detail) {
      const {bones, boneInverses} = mesh.skeleton;
      for (let k = 0; k < item.count; k++) {
        const {index, a, b, radius} = parts[k], bone = bones[index];
        if (!bone || !boneInverses[index]) continue;
        bone.updateWorldMatrix(true, false);
        _skin.multiplyMatrices(bone.matrixWorld, boneInverses[index]).multiply(mesh.bindMatrix);
        // Attached mode cancels matrixWorld against bindMatrixInverse.
        if (mesh.bindMode === DetachedBindMode) _skin.premultiply(_pose.multiplyMatrices(matrix, mesh.bindMatrixInverse));
        this.capsule(_p.copy(a).applyMatrix4(_skin), _v.copy(b).applyMatrix4(_skin), .88 * radius * _skin.getMaxScaleOnAxis(), detail);
      }
    }
    if (detail < 1) {
      // A distant character, or a round or irregular rigid body.
      const size = mesh.geometry.boundingBox.getSize(_size).multiplyScalar(.5);
      for (let k = 0; k < 3; k++) size.setComponent(k, size.getComponent(k) * _axis.setFromMatrixColumn(matrix,k).length());
      const axis = longest(size);
      const length = size.getComponent(axis), r = Math.min(parts ? .26 * length : length, .5 * (size.getComponent((axis+1)%3) + size.getComponent((axis+2)%3)));
      _axis.setFromMatrixColumn(matrix, axis).setLength(length - r);
      this.capsule(_p.copy(centre).sub(_axis), _v.copy(centre).add(_axis), r, 1 - detail);
    }
    put4(first, centre, this.range * this.range);
    put4(first+1, _v.set(item.fade * item.strength, 0, 0), this.at);
    this.bound(centre, this.range);
  }
  box(item, matrix) {
    put4(this.at++, item.centre, item.fade * item.strength);
    const size = item.mesh.geometry.boundingBox.getSize(_size).multiplyScalar(.5);
    let sum = 0;
    for (let k = 0; k < 3; k++) {
      _axis.setFromMatrixColumn(matrix, k);
      const h = size.getComponent(k) * _axis.length();
      sum += h * h;
      put4(this.at++, _axis.normalize(), h);
    }
    this.bound(item.centre, 2.5 * Math.sqrt(sum));
  }
  bound(p, r) {
    this.bounds.expandByPoint(_p.copy(p).addScalar(r));
    this.bounds.expandByPoint(_p.copy(p).addScalar(-r));
  }
  // Rows 0..5 of the PREVIOUS surface layer have no readers: only the
  // current layer needs plane indices. 1152 RGBA texels fit 16² lists of
  // eight indices, 512 balls and 512 fade weights. No extra sampler.
  distant(data, layer) {
    crowd.w = 0;
    const list = this.list, count = Math.min(512, list.length);
    if (count <= MOVERS) return;
    const half = DataUtils.toHalfFloat;
    this.fill ??= new Uint8Array(256);
    this.fill.fill(0);
    data.fill(0, 0, 2048);
    this.bounds.makeEmpty();
    for (let i = 0; i < count; i++) this.bounds.expandByPoint(list[i].centre);
    this.bounds.getSize(_size);
    // Keep cell boundaries fixed as the window scrolls. A compact group
    // needs smaller cells so adjacent rows do not crowd one another out.
    const span = Math.max(_size.x, _size.z);
    let cell = this.cell ?? .625;
    while (cell < 2.5 && span > cell * 14.5) cell *= 2;
    while (cell > .625 && span < cell * 6) cell *= .5;
    this.cell = cell;
    this.bounds.getCenter(_p).divideScalar(cell).round().multiplyScalar(cell);
    const scale = 1/cell;
    crowd.set(_p.x, _p.y, _p.z, scale);
    for (let i = 0; i < count; i++) {
      const a = list[i], fade = (1-a.fade) * a.strength;
      if (fade <= 0) continue;
      const mesh = a.mesh;
      let matrix = mesh.matrixWorld;
      if (mesh.isInstancedMesh) { mesh.getMatrixAt(a.i, _m); matrix = _m.premultiply(matrix); }
      const size = mesh.geometry.boundingBox.getSize(_size), e = matrix.elements;
      const h = .5 * (size.x * Math.abs(e[1]) + size.y * Math.abs(e[5]) + size.z * Math.abs(e[9]));
      const r = Math.min(.29, h * (a.parts ? .3 : 1));
      const x = a.centre.x-_p.x, y = a.centre.y-_p.y-h+r, z = a.centre.z-_p.z;
      const edge = 8 - Math.max(Math.abs(x), Math.abs(z)) * scale;
      if (!(r > .001 && Math.abs(y) < 65000 && edge > 0)) continue;
      const amount = Math.min(1, 2*edge) * fade;
      const p = 2048 + i*4;
      data[p] = half(x); data[p+1] = half(y); data[p+2] = half(z);
      data[p+3] = half(amount < 1 ? -r : r); data[4096+i] = half(amount);
      const id = half(i+1), d = 3*r+.02;
      const x0 = Math.max(0, Math.floor((x-d)*scale)+8), x1 = Math.min(15, Math.floor((x+d)*scale)+8);
      const z0 = Math.max(0, Math.floor((z-d)*scale)+8), z1 = Math.min(15, Math.floor((z+d)*scale)+8);
      for (let v = z0; v <= z1; v++) for (let u = x0; u <= x1; u++) {
        const dx = Math.max(0, Math.abs((u-7.5)*cell-x)-cell*.5), dz = Math.max(0, Math.abs((v-7.5)*cell-z)-cell*.5);
        if (dx*dx + dz*dz > d*d) continue;
        const k = u + v*16;
        if (this.fill[k] < 8) data[k*8 + this.fill[k]++] = id;
      }
    }
    map.addLayerUpdate(layer+1); map.needsUpdate = true;
  }
  finish() {
    const list = this.list;
    if (!list.length) { motion[7] = 0; return; }
    this.at = 2; this.bounds.makeEmpty();
    list.sort((a,b) => b.score - a.score);
    let left = BONES, wanted = BONES, used = 0;
    // Give an incumbent time to fade before reusing its space.
    for (const a of list) {
      if (a.fade) used++;
      if (a.detail) left -= a.count;
    }
    for (let i = 0; i < list.length; i++) {
      const a = list[i];
      if (i >= MOVERS) a.fade = Math.max(0, a.fade - .125);
      else if (a.fade || used < MOVERS + SPARE) {
        if (!a.fade) used++;
        a.fade = !a.fade && list.length <= MOVERS ? 1 : Math.min(1, a.fade + .125);
      }
      if (!a.fade) { a.detail = 0; continue; }
      if (a.parts) {
        const n = Math.min(a.parts.length, OWN); // leaves room for a second actor
        if (a.detail && n !== a.count) a.detail = 0;
        if (i < MOVERS && n <= wanted) {
          wanted -= n;
          if (a.detail || n <= left) {
            if (!a.detail) left -= n;
            a.count = n;
            a.detail = a.fresh && list.length <= MOVERS ? 1 : Math.min(1, a.detail + .125);
          }
        } else a.detail = Math.max(0, a.detail - .125);
      }
      a.box = !a.parts && a.mesh.geometry.type === 'BoxGeometry';
    }
    let firstBox = 2;
    for (let pass = 0; pass < 2; pass++) {
      for (const a of list) if (a.fade && a.box === !!pass) {
        const {mesh} = a;
        let matrix = mesh.matrixWorld;
        if (mesh.isInstancedMesh) { mesh.getMatrixAt(a.i, _m); matrix = _m.premultiply(matrix); }
        if (pass) this.box(a, matrix); else this.group(a, matrix);
      }
      if (!pass) firstBox = this.at;
    }
    put4(0, this.bounds.min, firstBox); put4(1, this.bounds.max, this.at);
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
function releaseMap() {
  // Drop three.js's disposal callbacks while the context still owns them.
  map.dispose();
  own.target?.dispose(); own.cube?.renderTarget.dispose();
  own.quad?.geometry.dispose(); own.quad?.material.dispose();
  for (const key in own) delete own[key];
}
function restoreMap() {
  // The new context has no copy of the unchanged layers.
  anew = true;
  map.clearLayerUpdates();
  map.needsUpdate = true;
}
function moved(mesh, r) {
  if (mesh.isInstancedMesh && mesh.instanceMatrix.version * 1e6 + mesh.count !== r.moves) return true;
  const e = mesh.matrixWorld.elements;
  for (let i = 0; i < 16; i++) if (Math.abs(r.matrix[i] - e[i]) > 1e-5) return true;
  return false;
}
export class Bounce {
  /** spacing: metres between the points (null: chosen); strength: 1 is as it is; keep: 0..1 of the flat light of AmbientLight and the like that stays everywhere; points: at most; budget: points looked at in one update; workers: in a browser; 0: all on the page's own thread, and everywhere the first light is worked out before update() returns. */
  constructor(renderer, scene, options = {}) {
    if (!renderer?.isWebGLRenderer) fail('BOUNCE_RENDERER', 'new Bounce(renderer, scene): the WebGLRenderer'); if (!scene?.isScene) fail('BOUNCE_SCENE', 'new Bounce(renderer, scene): the Scene');
    for (const k in options) if (!Object.hasOwn(DEFAULTS, k)) fail('BOUNCE_SETTING', `Bounce has no '${k}'. It has ${Object.keys(DEFAULTS).join(', ')}`); const o = this.settings = {...DEFAULTS, ...options}; for (const k in LIMITS) if (o[k] !== null && !(o[k] >= LIMITS[k][0] && o[k] <= LIMITS[k][1])) fail('BOUNCE_SETTING', `${k} is ${o[k]}; it is a number from ${LIMITS[k][0]} to ${LIMITS[k][1]}`);
    const prior = active; prior?._release(scene); active = this; patch(renderer); this.renderer = renderer; this.scene = scene; this.points = 0; this.spacing = 0; this.updates = 0; const native = globalThis.__engineBounce, s = this._solve = native ? native.create() : new BounceSolve(); this._batch = native ? n => { s.begin(n); } : n => { s.run(n); }; this._wait = native ? () => { s.finish(); } : () => {}; this._crew = null; this._opening = -1; this._shown = 0; this._hide = false; this._behind = !!native && o.workers !== 0 && !native.deterministic;
    if (!native && o.workers !== 0 && typeof Worker === 'function') try { this._crew = new Crew(s, o.workers ?? Math.min(6, Math.max(1, (globalThis.navigator?.hardwareConcurrency ?? 4) - 2)), {D: directions().D, W: directions().weight, K: directions().K, G: directions().G}); } catch { /* where there are none the page does it */ } this._budget = o.budget ?? (native ? 256 : this._crew ? 32 * this._crew.workers.length : 24);
    renderer.domElement?.addEventListener?.('webglcontextlost', releaseMap);
    renderer.domElement?.addEventListener?.('webglcontextrestored', restoreMap);
    this._materials = prior?.scene === scene ? prior._materials : new WeakSet();
    angles(s.C);
    const t = directions(); s.D.set(t.D); s.W.set(t.weight); s.K.set(t.K); s.G.set(t.G); this._moving = new Moving(); this._resolved = 0; this._known = new Map(); this._shapes = new Map(); this._grounds = new WeakMap(); this._pictures = new Map(); this._sent = 0; this._cursor = 0; this._rounds = 0; this._young = false; this._lights = []; this._lit = []; this._blend = 1; this._first = true; this._full = true; this._dress();
  }
  /** Whether light is still being worked out. */
  get busy() { return this._first || this._opening >= 0 || this._rounds > 0 || this._young || !!this._sent || !!this._crew?.list || !!this._evening || this._blend < 1; }
  /** await bounce.prepare(camera): everything worked out before the first picture. The page goes on meanwhile; without it the flat light is seen until they have done. */
  async prepare(camera) { this.update(camera); while (active === this && this._opening >= 0) { await new Promise(go => setTimeout(go, 3)); if (active === this) this.update(camera); } this._even(true); this._blend = this._shown = 1; if (active === this) this._tell(); return this; }
  /** Something has changed that cannot be seen from outside: a texture painted anew, a shape bent by the game. */
  changed() { this._moving = new Moving(); this._full = true; this._shapes.clear(); this._pictures.clear(); this._env = null; return this; }
  update(camera) {
    if (active !== this) fail('BOUNCE_DISPOSED', 'update() after dispose(), or after another Bounce has been made: there is one at a time'); if (!camera?.isCamera) fail('BOUNCE_CAMERA', 'update(camera): the camera of the picture');
    if (this._crew?.dead) { this._crew.dispose(); this._crew = null; this._preview = null; this._evening = null; this._budget = this.settings.budget ?? 24; this._O?.fill(0); this._first = true; this._opening = -1; }
    if (this._preview && !this._advancePreview()) { this._dress(camera); this._tell(); return this; }
    if (this._behind && this._opening >= 0 && this._sent && !this._solve.ready()) { this._dress(camera); this._fade(); return this; } // C# is at the first light: nothing of the solver may be touched
    this._take(this._hide); this._hide = false; this._even(); this._dress(camera);
    if (this._rescan || this._full || this.updates % LOOK === 0) this._scan();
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
  _nextBlend() {
    const step = 1 / Math.min(16, Math.ceil(this.points / this._budget));
    return Math.min(1, this._blend + (this._leaving === this._resolved ? Math.max(.25, step) : step));
  }
  _fade() {
    this._blend = this._nextBlend();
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
    this._blend = 1; this._young = false; this._begin();
    // A manual settle() can be followed by render() with no intervening
    // update(). _even() just replaced the previous layer, including its lists.
    if (active === this && crowd.w > 0) this._tell();
    return this;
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
  dispose() { this._release(); }
  _release(next) {
    if (active !== this) return;
    this._wait(); this._crew?.dispose(); active = null;
    this.renderer.domElement?.removeEventListener?.('webglcontextlost', releaseMap);
    this.renderer.domElement?.removeEventListener?.('webglcontextrestored', restoreMap);
    if (next !== this.scene) {
      const undo = m => {
        if (this._materials.has(m)) { delete m.defines.ENGINE_BOUNCE; m.needsUpdate = true; }
      };
      this.scene.traverse(o => { if (Array.isArray(o.material)) o.material.forEach(undo); else if (o.material) undo(o.material); });
    }
    motion.fill(0); crowd.w = 0; this._moving = null; AT[1].w = 0;
    releaseMap(); map.image = {data: new Uint16Array(4), width: 1, height: 1, depth: 1};
    map.clearLayerUpdates(); map.needsUpdate = true;
    this._known.clear(); this._shapes.clear(); this._pictures.clear();
  }

  /** Every lit material takes part; one that is new does so before it is drawn for the first time. */
  _dress(camera) {
    const moving = this._moving;
    if (camera) moving.start(camera);
    this._seen = 0;
    this._visit(this.scene, !!camera);
    if (this._seen < this._present) this._rescan = true;
    this._present = this._seen;
    if (camera) moving.finish();
  }
  _visit(o, updating) {
    if (o.isBone && this._moving.bare(o)) return;
    const m = o.material;
    if (m) {
      if (Array.isArray(m)) for (const one of m) this._dressed(one); else this._dressed(m);
      if (updating && o.isMesh && !o.isBatchedMesh && o.geometry?.attributes) {
        if (o.isSkinnedMesh) this._moving.add(o, 1);
        else this._rigid(o);
      }
    }
    const children = o.children;
    for (let i = 0; i < children.length; i++) this._visit(children[i], updating);
  }
  _rigid(o) {
    const r = this._known.get(o);
    if (!included(o)) return;
    if (!r) {
      // Pick up a newly added rigid body before its first move. LOD has a
      // different selection rule for tracing, so leave that to _walk.
      for (let parent = o; parent; parent = parent.parent) if (parent.isLOD) return;
      if (o.geometry.attributes.position) this._rescan = true;
      return;
    }
    this._seen++;
    o.updateWorldMatrix(true, false);
    r.tick = this._moving.tick;
    if (moved(o, r)) {
      if (!r.out) {
        this._rescan = true;
        // For a short first step dissolve the old contact over four frames.
        // A teleport, a new set of instances or a removal must clear at once.
        const e = o.matrixWorld.elements, old = r.matrix;
        if (this._visible && r.instances && this._charts.length && !o.isInstancedMesh &&
            Math.hypot(old[12]-e[12], old[13]-e[13], old[14]-e[14]) < .12 &&
            old.every((v,i) => Math.abs(v-e[i]) < .15)) {
          r.lift = this._resolved;
          this._dissolve = true;
        }
      }
      r.last = this.updates;
    }
    if (r.out || r.last === this.updates) {
      const fade = r.lift === this._resolved;
      this._moving.add(o, fade ? (r.out ? this._nextBlend() : .25) : 1);
    } else if (r.back !== undefined) {
      // Use the same fraction as _fade() will show in this picture.
      const weight = this._visible && this._charts.length ?
        1 - Math.min(1, Math.max(0, this._resolved - r.back - 1 + this._nextBlend())) :
        1 - (this.updates - r.last - REST) / 16;
      if (weight > 0) this._moving.add(o, weight);
      else r.back = undefined;
    }
  }
  _dressed(m) { if (m.defines?.ENGINE_BOUNCE === undefined && (LIT(m) || takesLight(m))) { this._materials.add(m); m.defines = {...m.defines, ENGINE_BOUNCE: ''}; m.needsUpdate = true; } }
  _walk(o, see, light) {
    if (o.isBone && this._moving.bare(o)) return;
    if (o.isTerrain) o.updateWorldMatrix(true, false); // ground() samples layers at world coordinates
    if (!o.visible) return; const own = o.userData.bounce; if (o.isLight) { if (own !== false) light(o); } else if (own === false || o.isInstancedLod || o.isOcean) return; else if (o.isTerrain) { let g = this._grounds.get(o); if (g?.version !== o.version) { g = {version: o.version, geometry: ground(o)}; this._grounds.set(o, g); } see(o, g.geometry, GROUND); return; }
    else if (o.isMesh && !o.isSkinnedMesh && !o.isBatchedMesh && o.geometry?.attributes?.position) see(o, o.geometry, o.material); if (o.isLOD) { for (const c of o.children) if (!o.levels.some((l, i) => i && l.object === c)) { const was = c.visible; if (c === o.levels[0]?.object) c.visible = true; this._walk(c, see, light); c.visible = was; } } else for (const c of o.children) this._walk(c, see, light);
  }
  _vacate(r) {
    if (!this._visible || r.out || !r.instances) return;
    this._vacated ??= [];
    for (let i = 0; i < r.instances && this._vacated.length < MOVERS; i++) {
      const at = r.first + i * THING + LOW;
      this._vacated.push(new Box3(new Vector3().fromArray(this._M, at), new Vector3().fromArray(this._M, at + 3)));
    }
  }
  /** What stands in the scene. What has just moved is left out until it has rested: a door counts again, a ball in the air never does. */
  _scan() {
    this._rescan = false;
    const known = this._known, turn = this._turn = (this._turn ?? 0) + 1; let change = this._full; this._full = false; this._lights.length = 0;
    this._walk(this.scene, (mesh, geometry, material) => {
      if (known.get(mesh)?.tick !== this._moving.tick) mesh.updateWorldMatrix(true, false);
      let key = `${geometry.id} ${geometry.attributes.position.version} ${geometry.drawRange.count} ${mesh.castShadow}`; const looks = [material].flat().map(m => lookOf(m, mesh.userData.bounce)); for (const l of looks) key += l ? ` ${l.color} ${l.glow} ${l.map?.uuid}${l.map?.version} ${l.glowMap?.uuid}${l.glowMap?.version} ${l.cut} ${l.side} ${l.tinted}` : ' -'; const e = mesh.matrixWorld.elements, moves = mesh.isInstancedMesh ? mesh.instanceMatrix.version * 1e6 + mesh.count : 0; let r = known.get(mesh);
      if (!r) { known.set(mesh, r = {matrix: e.slice(), moves, key: '', out: false}); change = true; }
      else if (moved(mesh, r)) {
        r.matrix = e.slice(); r.moves = moves; r.last = this.updates; r.back = undefined;
        if (!r.out) { this._vacate(r); r.out = true; change = true; }
      } else if (r.out && this.updates - r.last >= REST) {
        r.out = false; r.lift = undefined; r.back = this._resolved; change = true;
      }
      if (r.key !== key) { r.key = key; if (!r.out) change = true; } r.geometry = geometry; r.looks = looks; r.turn = turn;
    }, l => this._lights.push(l)); for (const [mesh, r] of known) if (r.turn !== turn) { this._vacate(r); known.delete(mesh); change = true; } if (change) this._build();
  }
  _picture(t) { if (!t) return -1; const key = `${t.uuid} ${t.version}`; let p = this._pictures.get(key); if (!p) this._pictures.set(key, p = {data: small(this.renderer, t), at: -1}); if (p.at < 0) { p.at = this._wanted.length; this._wanted.push(p); } return p.at; }
  _build() {
    const s = this._solve, things = [], used = []; let fresh = false, total = 0; this._wanted = []; for (const p of this._pictures.values()) p.at = -1;
    for (const [mesh, r] of this._known) if (!r.out) for (const [from, count, number] of partsOf(r.geometry, r.looks.length > 1)) { const look = r.looks[Math.min(number, r.looks.length - 1)]; if (!look) continue; const key = `${r.geometry.id} ${r.geometry.attributes.position.version} ${from} ${count}`; let shape = this._shapes.get(key); if (!shape) { this._shapes.set(key, shape = {geometry: r.geometry, from, count, root: -1}); fresh = true; } used.push(shape); things.push([mesh, shape, look]); }
    if (fresh) { const live = new Set(used); for (const [k, v] of this._shapes) if (!live.has(v)) this._shapes.delete(k); else total += v.count; const {T} = s.shapes(total); let at = 0; for (const v of this._shapes.values()) { triangles(v.geometry, v.from, v.count, T, at); v.first = at; at += v.count; if (!v.geometry.boundingBox) v.geometry.computeBoundingBox(); v.box = v.geometry.boundingBox; } for (const v of this._shapes.values()) v.root = s.shape(v.first, v.count); this.triangles = total; }
    let n = 0; for (const [mesh] of things) n += mesh.isInstancedMesh ? mesh.count : 1; const {M, L} = s.scenery(n, this._lit.length), box = this._bounds = [1e30, 1e30, 1e30, -1e30, -1e30, -1e30]; this._M = M; this._layout = []; this._L = L; this._was = null; let o = 0;
    for (const r of this._known.values()) r.instances = 0;
    for (const [mesh, shape, look] of things) {
      const record = this._known.get(mesh);
      record.first = o; record.instances = mesh.isInstancedMesh ? mesh.count : 1;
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
    if (this._vacated?.length) {
      if (this._dissolve) {
        this._previous.set(this._atlas);
        this._leaving = this._resolved;
        this._blend = 0;
      }
      for (const box of this._vacated) uncover(list, this._atlas, this._dissolve ? null : this._previous, box);
      this._vacated.length = 0;
      map.addLayerUpdate(this._layer + 1);
    }
    this._dissolve = false;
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
    this._resolved++; this._evening = null; this._previous.set(this._atlas); this._atlas.set(this._after); this._blend = 0;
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
  _tell() {
    this._moving.distant(this._previous, this._layer);
    if (anew) { map.clearLayerUpdates(); map.needsUpdate = true; } const c = this._corner, n = this._n, s = this._step; AT[0].set((c[0] + SHIFT) * s, (c[1] + SHIFT) * s, (c[2] + SHIFT) * s, s); AT[1].set(...n, this.settings.strength); AT[2].set(...c.map((v, i) => (v % n[i] + n[i]) % n[i]), this._whole ? 1 : 0); AT[3].set(this.settings.keep, this._shown, this._layer, this._visible && this._charts.length ? 1 + this._blend : 0); }
}
const GROUND = {isMeshStandardMaterial: true, visible: true, opacity: 1, color: new Color(1, 1, 1), side: 0, vertexColors: true};
