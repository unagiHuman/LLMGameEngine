// Fire, smoke, sparks, rain, dust: many small pictures that are born, fly and fade.
//
//   import {Particles, looks} from '../js/engine/particles.js';
//   const smoke = new Particles({...looks.smoke, rate: 12, ground: 0}); chimney.add(smoke);      // goes with what it is in; what has left it stays in the world
//   const sparks = new Particles({...looks.sparks, ground: 0}); scene.add(sparks);
//   sparks.burst(40, hitPoint, {direction: normal});
//   each frame: smoke.update(seconds); sparks.update(seconds);
//
// Where a particle is follows from how it was born and its age alone, so the GPU works it out: JavaScript only sends those that are born or gone, and the order of those that hide each other.
// Plain three.js: the same in a browser. Docs: spec/js-particles-v1.md.
import {Color, CustomBlending, AddEquation, OneFactor, OneMinusSrcAlphaFactor, DoubleSide, DynamicDrawUsage, InstancedBufferGeometry, InstancedInterleavedBuffer, InterleavedBufferAttribute, BufferAttribute, Matrix4, Mesh, Quaternion, ShaderMaterial, Sphere, UniformsLib, UniformsUtils, Vector2, Vector3} from 'three';
import {FILM, FLAMES} from './film.js';
import {hazy, hazyWay} from './haze.js';
import {BEHIND, BLEND, behind, behindUniforms} from './distort.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least ? v : fail('PARTICLES_NUMBER', `${what} is ${v}${least > -Infinity && v < least ? `, less than ${least}` : ', not a number'}`);
const vector = (v, what) => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite) ? new Vector3().fromArray(v) : v?.isVector3 ? v.clone() : fail('PARTICLES_VECTOR', `${what} needs [x, y, z] or a Vector3`);
const range = (v, what, least) => Array.isArray(v) && v.length === 2 ? [number(v[0], what, least), number(v[1], what, least)] : [number(v, what, least), v];

const SAMPLES = 32, STRIDE = 20, BOUNCES = 4, MOST = 100000;
// A particle's numbers: where its flight began 0..2, when 3; how fast 4..6, its life 7; size 8, angle 9, spin 10, chance 11; when it lands (after 3) 12, the height there 13, the ground below 14, its picture 15; tint 16..18, when it was born 19.
const START = 3, SPEED = 4, LIFE = 7, SIZE = 8, ANGLE = 9, SPIN = 10, CHANCE = 11, LANDS = 12, FLOOR = 13, GROUND = 14, FRAME = 15, TINT = 16, BORN = 19, NEVER = 1e6;

/** Looks to begin with: `new Particles({...looks.fire, rate: 80})`. Lengths in metres; `scale` makes all of it larger. */
export const looks = {
  fire: {rate: 55, life: [.5, 1.1], from: {disc: .22}, direction: [0, 1, 0], spread: .25, speed: [.5, 1.1], rise: 1.6, drag: 1, size: [.3, .52, .42, .2], color: ['#ff9028', '#ff9430', '#ff6014', '#b02406'], opacity: [0, .42, .36, 0], brightness: .7, glow: 1, shape: 'flame', facing: 'upright', turbulence: .12, vary: .35, soft: .12},
  smoke: {rate: 9, life: [3, 5], from: {disc: .15}, direction: [0, 1, 0], spread: .2, speed: [.4, .8], rise: .35, drag: .5, size: [.35, 1.1, 1.9, 2.5], color: ['#5c5a58', '#77767a', '#8d8f96'], opacity: [0, .38, .22, 0], shape: 'smoke', spin: [-.35, .35], turbulence: .35, vary: .3, lit: true, soft: .5},
  sparks: {rate: 0, life: [.4, 1.1], spread: 1.1, speed: [2.5, 7], gravity: 9.8, drag: .6, size: .035, stretch: .035, color: ['#ffd890', '#ff9a30', '#ff4a08'], opacity: [1, 1, 0], brightness: 2.5, glow: 1, shape: 'streak', vary: .4, bounce: .4},
  embers: {rate: 14, life: [1.5, 3.5], from: {disc: .25}, spread: .5, speed: [.5, 1.3], rise: .5, drag: .7, size: .028, color: ['#ffd890', '#ff8020', '#c02808'], opacity: [0, 1, 1, 0], brightness: 3, glow: 1, shape: 'dot', turbulence: .5, vary: .5, flicker: .6},
  dust: {rate: 0, life: [.6, 1.3], from: {disc: .2}, direction: 'out', spread: .5, speed: [.5, 1.3], rise: .15, drag: 2.5, size: [.18, .5, .75], color: '#a59a86', opacity: [0, .4, .15, 0], shape: 'smoke', spin: [-.8, .8], vary: .4, lit: true, soft: .25},
  rain: {rate: 2500, life: 2, from: {box: [30, 0, 30]}, direction: [0, -1, 0], spread: .02, speed: [11, 13], size: .012, stretch: .04, color: '#b8c8d8', opacity: .35, shape: 'streak', vary: .2, dies: true, warm: true, sort: false},
  snow: {rate: 260, life: 9, from: {box: [30, 0, 30]}, direction: [0, -1, 0], spread: .3, speed: [.9, 1.5], size: .05, color: '#ffffff', opacity: [0, .9, .9, 0], shape: 'dot', turbulence: .6, vary: .4, bounce: 0, warm: true, sort: false},
  splash: {rate: 0, life: [.4, .9], direction: [0, 1, 0], spread: .6, speed: [1.5, 3.5], gravity: 9.8, size: [.014, .02, .012], stretch: .012, color: '#dcecf4', opacity: [.9, .7, 0], shape: 'dot', vary: .5, dies: true},
  ripple: {rate: 0, life: [.4, .7], speed: 0, size: [.02, .22, .34], color: '#dcecf4', opacity: [.5, .25, 0], shape: 'ring', facing: 'flat', vary: .3},
  // These paint nothing: what is behind them is seen bent.
  heat: {rate: 14, life: [.7, 1.3], from: {disc: .15}, direction: [0, 1, 0], spread: .2, speed: [.7, 1.2], rise: .5, drag: .6, size: [.4, .7, .9], opacity: [0, 1, .6, 0], distort: .03, vary: .3, soft: .15},
  shock: {rate: 0, life: .5, speed: 0, size: [.5, 6, 9.5, 12], opacity: [1, .8, .4, 0], distort: .05, shape: 'ring'},
};

const DEFAULTS = {rate: 10, life: 1, from: 'point', direction: [0, 1, 0], spread: 0, speed: 1, gravity: 0, rise: 0, wind: null, drag: undefined, turbulence: 0, size: .1, color: '#ffffff', opacity: [1, 0], brightness: 1, glow: 0, shape: 'soft', map: null, film: null, frames: null, facing: 'camera', stretch: 0,
  distort: 0, angle: undefined, spin: 0, vary: 0, flicker: 0, lit: false, soft: 0, depth: null, ground: null, bounce: .3, dies: false, onLand: null, local: false, sort: undefined, warm: false, max: MOST, scale: 1, seed: 1, playing: true};
const SHAPES = ['soft', 'dot', 'smoke', 'flame', 'streak', 'ring'], FACINGS = ['camera', 'upright', 'flat'];

/** Stops over the life, evenly spaced (a value may also be a pair [when 0..1, value]), as SAMPLES values. */
function curve(stops, what, read, mix, make) {
  const list = (Array.isArray(stops) ? stops : [stops]).map((s, i, all) => Array.isArray(s) && s.length === 2 ? [number(s[0], `${what}: a time`, 0), read(s[1])] : [all.length > 1 ? i / (all.length - 1) : 0, read(s)]); if (!list.length) fail('PARTICLES_CURVE', `${what} is empty`);
  for (let i = 1; i < list.length; i++) if (list[i][0] < list[i - 1][0]) fail('PARTICLES_CURVE', `the times of ${what} do not go up`);
  return Array.from({length: SAMPLES}, (_, i) => { const t = i / (SAMPLES - 1); let n = list.findIndex(s => s[0] >= t); if (n < 0) n = list.length; if (n === 0) return make(list[0][1]); if (n === list.length) return make(list[n - 1][1]); const [a, x] = list[n - 1], [b, y] = list[n]; return mix(x, y, b > a ? (t - a) / (b - a) : 1); });
}

// ---------------------------------------------------------------- the flight, in GLSL and the same in _at()
const FLIGHT = `
uniform vec3 pull, wind; uniform float drag, turbulence, waves, bounce, now;
vec3 velocity;
vec3 flight(vec4 a, vec4 b, vec4 c, vec4 d) {
  float t = min(now - a.w, d.x), k = drag, x = k * t, e = x < .05 ? t * (1. - x * (.5 - x / 6.)) : (1. - exp(-x)) / k, h = x < .05 ? t * t * (.5 - x / 6.) : (t - e) / k, left = exp(-x);
  vec3 p = a.xyz + b.xyz * e + wind * (t - e) + pull * h; velocity = b.xyz * left + wind * (1. - left) + pull * e;
  if (turbulence > 0.) { vec3 q = a.xyz * waves + c.w * 1.3; float T = a.w + t; p += turbulence * (1. - exp(-1.5 * t)) * vec3(sin(q.y * 1.7 + q.z + T * 1.3) + .5 * sin(q.z * 2.9 - T * 2.1), d.x < ${NEVER.toFixed(1)} ? 0. : .5 * sin(q.x * 1.9 + T * 1.7), sin(q.x * 1.6 - q.y + T * 1.1) + .5 * sin(q.x * 3.1 + T * 2.3)); }
  float after = now - a.w - d.x;
  if (after > 0.) {
    float up = abs(velocity.y) * bounce, g = -pull.y; vec3 along = vec3(velocity.x, 0., velocity.z) * .6; p.y = d.y; velocity = vec3(0.);
    for (int i = 0; i < ${BOUNCES}; i++) { if (up < .15 || g < .01) break; float whole = 2. * up / g; if (after < whole) { p += along * after; p.y += up * after - .5 * g * after * after; velocity = along + vec3(0., up - g * after, 0.); break; } p += along * whole; after -= whole; up *= bounce; along *= .6; }
  }
  return p;
}`;

const VERTEX = `
#include <common>
#include <logdepthbuf_pars_vertex>
#include <lights_pars_begin>
attribute vec4 a, b, c, d, e;
uniform vec4 shades[${SAMPLES}]; uniform vec4 sizes[${SAMPLES / 4}]; uniform float stretch, flicker, soft; uniform vec4 reel; uniform vec2 pace; uniform bool local;
varying vec4 vColor; varying vec2 vAt; varying vec3 vMore; varying float vFar, vGround, vFrame;
#ifdef DISTORT
uniform float distort; varying vec4 vBend;
#endif
${FLIGHT}
float sizeAt(int i) { vec4 four = sizes[i / 4]; int n = i - i / 4 * 4; return n == 0 ? four.x : n == 1 ? four.y : n == 2 ? four.z : four.w; }
void main() {
  float age = clamp((now - e.w) / b.w, 0., 1.), at = age * ${(SAMPLES - 1).toFixed(1)}; int i = int(min(at, ${(SAMPLES - 2).toFixed(1)})); float part = at - float(i), size = c.x * mix(sizeAt(i), sizeAt(i + 1), part);
  vec4 shade = mix(shades[i], shades[i + 1], part); vColor = vec4(shade.rgb * e.rgb, shade.a); if (flicker > 0.) vColor.rgb *= 1. - flicker * (.5 + .5 * sin(now * (17. + 13. * c.w) + c.w * 80.));
  vec3 place = flight(a, b, c, d), speed = velocity; if (local) { place = (modelMatrix * vec4(place, 1.)).xyz; speed = mat3(modelMatrix) * speed; }
  vec2 corner = position.xy; float turn = c.y + c.z * (now - e.w); vec3 across, up, eye = cameraPosition - place, right = vec3(viewMatrix[0][0], viewMatrix[1][0], viewMatrix[2][0]), above = vec3(viewMatrix[0][1], viewMatrix[1][1], viewMatrix[2][1]); if (projectionMatrix[2][3] == 0.) eye = vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]);
#if FACING == 1
  above = vec3(0., 1., 0.); right = normalize(cross(above, eye) + vec3(1e-6, 0., 0.));
#elif FACING == 2
  above = vec3(0., 0., -1.); right = vec3(1., 0., 0.);
#endif
  float longer = 1.; across = cos(turn) * right + sin(turn) * above; up = cos(turn) * above - sin(turn) * right;
#ifdef STRETCH
  vec3 seen = speed - eye * dot(speed, eye) / max(dot(eye, eye), 1e-9); float fast = length(seen); if (fast > 1e-4) { up = seen / fast; across = normalize(cross(up, eye) + vec3(0., 0., 1e-9)); longer = 1. + fast * stretch / max(size, 1e-6); }
#endif
#ifdef PACE
  corner.x *= pace.y;
#endif
#if SHAPE == 3 && !defined(PICTURE)
  corner.y += .75; // a flame stands on its place
#endif
#ifdef DISTORT
  vec4 bendX = viewMatrix * vec4(across, 0.), bendY = viewMatrix * vec4(up, 0.);
  #if SHAPE == 5 && FACING == 0
  { float far = length(eye), nearer = min(size * .45, far * .8); if (projectionMatrix[2][3] != 0.) { place += eye / far * nearer; size *= 1. - nearer / far; } } // a wave is a ball: its near side is what is seen, so the ground does not cut it in half
  #endif
#endif
  vec3 world = place + (across * corner.x + up * corner.y * longer) * size * .5;
#if FACING == 2
  world.y += .004 + .004 * c.w;
#endif
  vec4 view = viewMatrix * vec4(world, 1.); gl_Position = projectionMatrix * view; if (now - e.w >= b.w || size <= 0.) gl_Position = vec4(2., 2., 2., 1.);
#ifdef DISTORT
  vec2 metre = .5 * size * distort * vec2(projectionMatrix[0][0], projectionMatrix[1][1]) / gl_Position.w; vBend = vec4(bendX.xy * metre, bendY.xy * metre);
#endif
  vAt = position.xy; vMore = vec3(c.w, age, longer); vFar = -view.z; vGround = world.y - d.z; vFrame = d.w;
#ifdef PACE
  vFrame = reel.w > .5 ? mod(d.w + now * pace.x, reel.z) : min(age * reel.z, reel.z - 1.);
#endif
#ifdef LIT
  vec3 normal = normalize(mat3(viewMatrix) * normalize(eye) * .7 + mat3(viewMatrix) * (across * corner.x + up * corner.y)), light = ambientLightColor;
  #if NUM_HEMI_LIGHTS > 0
  for (int n = 0; n < NUM_HEMI_LIGHTS; n++) light += mix(hemisphereLights[n].groundColor, hemisphereLights[n].skyColor, .5 + .5 * dot(normal, hemisphereLights[n].direction));
  #endif
  #if NUM_DIR_LIGHTS > 0
  for (int n = 0; n < NUM_DIR_LIGHTS; n++) light += directionalLights[n].color * (.35 + .65 * max(0., .5 + .5 * dot(normal, directionalLights[n].direction)));
  #endif
  #if NUM_POINT_LIGHTS > 0
  for (int n = 0; n < NUM_POINT_LIGHTS; n++) { vec3 to = pointLights[n].position - view.xyz; float far = length(to); light += pointLights[n].color * getDistanceAttenuation(far, pointLights[n].distance, pointLights[n].decay) * (.5 + .5 * dot(normal, to / max(far, 1e-4))); }
  #endif
  #ifdef ENGINE_LAMPS
  { uvec2 lamps = lampsAt(view.xyz); IncidentLight lamp; for (uint n = 0u; n < lamps.y; n++) if (!lampLight(lamps, n, view.xyz, lamp)) light += lamp.color * (.5 + .5 * dot(normal, lamp.direction)); } // many lamps: lamps.js
  #endif
  vColor.rgb *= light * RECIPROCAL_PI;
#endif
  #include <logdepthbuf_vertex>
}`;

const FRAGMENT = `
#include <common>
#include <logdepthbuf_pars_fragment>
uniform float brightness, glow, soft, nearest; uniform sampler2D depth;
#ifdef PACE
${FILM}
uniform vec3 edge, body, core;
#else
uniform sampler2D map;
#endif
uniform vec2 grid, clip, screen; uniform vec3 fogColor; uniform float fogNear, fogFar, fogDensity;
varying vec4 vColor; varying vec2 vAt; varying vec3 vMore; varying float vFar, vGround, vFrame;
#ifdef DISTORT
varying vec4 vBend; uniform float now;
${BEHIND}
#endif
float chance(vec2 p) { p = fract(p * vec2(.1031, .1030)); p += dot(p, p.yx + 33.33); return fract((p.x + p.y) * p.x); }
float noise(vec2 p) { vec2 i = floor(p), f = fract(p); f = f * f * (3. - 2. * f); return mix(mix(chance(i), chance(i + vec2(1., 0.)), f.x), mix(chance(i + vec2(0., 1.)), chance(i + 1.), f.x), f.y); }
void main() {
  #include <logdepthbuf_fragment>
  vec4 color = vColor; vec2 p = vAt; float r = length(p);
#ifdef DISTORT
  vec2 way;
#endif
#ifdef PICTURE
  float frame = floor(vFrame * 64. + .5) / 64.; // the same for all pixels: 11.9999 beside 12 would be another picture, and the smallest mip between them
#endif
#ifdef DISTORT
  #ifdef PICTURE
  vec2 cell = vec2(mod(frame, grid.x), floor(frame / grid.x)), uv = p * .5 + .5; vec4 bump = texture2D(map, vec2((cell.x + uv.x) / grid.x, 1. - (cell.y + 1. - uv.y) / grid.y)); way = -(bump.xy * 2. - 1.); color.a *= bump.a; // a normal map
  #elif SHAPE == 5
  float at = (r - .8) / .16; way = p / max(r, 1e-4) * -at * exp(-at * at) * 2.3; color.a *= exp(-at * at * .6) * (1. - smoothstep(.9, 1., r)); // before the front it is pressed together, behind it drawn apart
  #elif SHAPE == 1
  way = -p * r * 2.; color.a *= 1. - smoothstep(.8, 1., r); // a drop
  #else
  vec2 q = p * vec2(2.6, 1.7) + vMore.x * 91. - vec2(0., vMore.y * 1.5); way = vec2(noise(q) + .5 * noise(q * 2.1 + 5.), noise(q + 31.) + .5 * noise(q * 2.1 + 17.)) * 2. - 1.5; float s = max(0., 1. - r * r); color.a *= s * s;
  #endif
#elif defined(PACE)
  vec3 film = filmAt(frame, p * .5 + .5); float heat = filmHeat(film), burns = filmHides(heat);
#elif defined(PICTURE)
  vec2 cell = vec2(mod(frame, grid.x), floor(frame / grid.x)), uv = p * .5 + .5; color *= texture2D(map, vec2((cell.x + uv.x) / grid.x, 1. - (cell.y + 1. - uv.y) / grid.y));
#elif SHAPE == 0
  float s = max(0., 1. - r * r); color.a *= s * s;
#elif SHAPE == 1
  color.a *= 1. - smoothstep(.55, 1., r);
#elif SHAPE == 2
  if (r >= 1.) discard; vec2 q = p * 1.7 + vMore.x * 91.; float n = noise(q) * .55 + noise(q * 2.3 + 7.) * .3 + noise(q * 5.1 + 3.) * .15, body = 1. - r * r; color.a *= smoothstep(.0, .75, body * (.55 + n) - .25 * vMore.y * n); color.rgb *= .82 + .36 * n;
#elif SHAPE == 3
  float y = p.y * .5 + .5, seed = vMore.x * 37., sway = (noise(vec2(y * 2.2 - vMore.y * 3. + seed, seed)) - .5) * y * 1.3, n = noise(vec2(p.x * 2.6 + seed, y * 2.8 - vMore.y * 4.)) * .65 + noise(vec2(p.x * 6. - seed, y * 6. - vMore.y * 7.)) * .35, wide = .62 * smoothstep(-.05, .34, y) * pow(1. - y, .7); float body = clamp((wide - abs(p.x + sway)) * 2.2 + (n - .5) * (.5 + 1.6 * y), 0., 1.) * smoothstep(0., .22, y) * smoothstep(1., .75, y); body *= body * (3. - 2. * body); color.a *= body; color.rgb *= mix(vec3(1., .5, .3), vec3(1.15, 1.05, .95), body);
#elif SHAPE == 4
  float l = max(vMore.z, 1.), y = max(0., abs(p.y) * l - (l - 1.)); color.a *= max(0., 1. - p.x * p.x - y * y) * (.35 + .65 * (p.y * .5 + .5));
#else
  color.a *= smoothstep(.62, .84, r) * (1. - smoothstep(.86, 1., r));
#endif
  float fade = clamp((vFar - nearest) / max(nearest * 4., .15), 0., 1.);
#ifdef SOFT_GROUND
  fade *= smoothstep(0., 1., vGround / soft);
#endif
#ifdef SOFT_DEPTH
  float z = texture2D(depth, gl_FragCoord.xy / screen).x, behind = clip.x > 0. ? clip.x * clip.y / (clip.y - z * (clip.y - clip.x)) : -clip.x + z * (clip.y + clip.x); fade *= smoothstep(0., 1., (behind - vFar) / soft);
#endif
  color.a = min(1., color.a) * fade;
#ifdef DISTORT
  if (color.a < .004) discard; vec2 offset = (way.x * vBend.xy + way.y * vBend.zw) * color.a;
  #ifdef SOFT_DEPTH
  float there = texture2D(depth, gl_FragCoord.xy / screen + offset).x; if ((clip.x > 0. ? clip.x * clip.y / (clip.y - there * (clip.y - clip.x)) : -clip.x + there * (clip.y + clip.x)) < vFar) offset = vec2(0.); // that stands before it
  #endif
  float weight = smoothstep(0., .15, color.a); gl_FragColor = vec4(color.rgb, 1.);
  #include <colorspace_fragment>
  gl_FragColor = vec4(bent(offset) * gl_FragColor.rgb * weight, weight); return;
#endif
#ifdef PACE
  float hides = film.g * (1. - burns); color.rgb *= .25 + .75 * film.b; if (color.a * (burns + hides) < .002) discard;
#else
  if (color.a < .002) discard;
#endif
  gl_FragColor = vec4(color.rgb * brightness, color.a); float haze = 0.;
#ifdef USE_FOG
  #ifdef FOG_EXP2
  haze = 1. - exp(-fogDensity * fogDensity * vFar * vFar);
  #else
  haze = smoothstep(fogNear, fogFar, vFar);
  #endif
  gl_FragColor.rgb = mix(gl_FragColor.rgb, fogColor * (1. - glow), haze);
#endif
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  gl_FragColor = vec4(gl_FragColor.rgb * gl_FragColor.a, gl_FragColor.a * (1. - glow));
#ifdef PACE
  vec3 dim = gl_FragColor.rgb * hides; gl_FragColor = vec4(filmFlame(heat, edge, body, core) * (1. - haze), 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  gl_FragColor = vec4(gl_FragColor.rgb * color.a + dim, color.a * (burns + hides));
#endif
  gl_FragColor += (chance(gl_FragCoord.xy + vMore.x * 173.) - .5) / 255. * min(vec4(1.), gl_FragColor * 510.); // many thin layers would show the steps of 8 bits
}`;

const _m = new Matrix4(), _q = new Quaternion(), _q2 = new Quaternion(), _s = new Vector3(), _s2 = new Vector3(), _p = new Vector3(), _v = new Vector3(), _w = new Vector3(), _up = new Vector3(0, 1, 0), QUAD = new Float32Array([-1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0]);

export class Particles extends Mesh {
  /** @param options see DEFAULTS and the docs. Two numbers in life, speed, spin: between them by chance. Several values in size, color, opacity: over the life. */
  constructor(options = {}) {
    for (const k in options) if (!Object.hasOwn(DEFAULTS, k)) fail('PARTICLES_SETTING', `there is no '${k}'. There are ${Object.keys(DEFAULTS).join(', ')}`);
    const o = {...DEFAULTS, ...options}, film = o.film; if (film) { if (!film.isFilm) fail('PARTICLES_SETTING', 'film needs what `await loadFilm(url)` of film.js gives'); o.map = film.map; o.frames = [film.columns, film.rows]; }
    const scale = number(o.scale, 'scale', 1e-6), geometry = new InstancedBufferGeometry(); super(geometry); this.type = 'Particles'; this.frustumCulled = false; this.castShadow = this.receiveShadow = false; Object.assign(this.userData, {sight: false, navigation: false});
    geometry.setAttribute('position', new BufferAttribute(QUAD, 3)); geometry.setIndex([0, 1, 2, 0, 2, 3]); geometry.boundingSphere = new Sphere(new Vector3(), Infinity); geometry.instanceCount = 0;
    if (!SHAPES.includes(o.shape)) fail('PARTICLES_SETTING', `shape is one of ${SHAPES.join(', ')}, or give a map`); if (!FACINGS.includes(o.facing)) fail('PARTICLES_SETTING', `facing is one of ${FACINGS.join(', ')}`); if (o.map && !o.map.isTexture) fail('PARTICLES_SETTING', 'map needs a Texture');
    /** New ones per second; false in `playing`: none, and those there are fly on. */
    this.rate = number(o.rate, 'rate', 0); this.playing = o.playing; this.scale_ = scale; this.life = range(o.life, 'life', .001); this.speed = range(o.speed, 'speed'); this.spin = range(o.spin, 'spin'); this.spread = number(o.spread, 'spread', 0); this.vary = number(o.vary, 'vary', 0);
    this.direction = o.direction === 'out' ? 'out' : vector(o.direction, 'direction').normalize(); this.angle = o.angle ?? (o.facing === 'upright' || o.stretch ? 0 : null); this._from = this._source(o.from); this.ground = o.ground; if (o.ground !== null && typeof o.ground !== 'function') number(o.ground, 'ground');
    if (typeof o.gravity === 'number' && o.gravity < 0) fail('PARTICLES_GRAVITY', `gravity: ${o.gravity}: a number pulls down when it is above 0 (9.8); what floats up has rise`); this.gravity = typeof o.gravity === 'number' ? new Vector3(0, -number(o.gravity, 'gravity'), 0) : vector(o.gravity, 'gravity'); this.gravity.y += number(o.rise, 'rise') * scale;
    this.wind = o.wind ? vector(o.wind, 'wind') : new Vector3(); this.drag = number(o.drag ?? (o.wind ? 1 : 0), 'drag', 0); this.dies = o.dies; this.onLand = o.onLand; this.local = o.local; this.max = Math.floor(number(o.max, 'max', 1)); if (this.max > 131072 && (o.sort ?? o.glow < 1)) fail('PARTICLES_NUMBER', 'max is at most 131072 with sort'); this._bounce = number(o.bounce, 'bounce', 0); if (this._bounce > .95) fail('PARTICLES_NUMBER', 'bounce is at most 0.95');
    const distort = number(o.distort, 'distort', 0); if (distort && film) fail('PARTICLES_SETTING', 'distort goes with a shape or a normal map, not with a film'); if (distort) this.renderOrder = 900; /* after the smoke and the flames, which it bends too */ this.sort = o.sort ?? o.glow < 1; this.frames = o.frames ? o.frames.map(n => number(n, 'frames', 1)) : [1, 1]; this.random = o.seed | 0 || 1; this.time = 0; this.alive = 0; this.dropped = 0; this._rest = 0; this._warm = o.warm; this._last = null; this._capacity = 0; this._data = new Float32Array(0); this._keys = this._camera = null; this._sent = new Vector3(NaN); this._sentWind = new Vector3(); this._sentDrag = 0;
    const colors = curve(o.color, 'color', c => new Color(c), (a, b, k) => a.clone().lerp(b, k), c => c), alphas = curve(o.opacity, 'opacity', v => number(v, 'opacity', 0), (a, b, k) => a + (b - a) * k, v => v), sizes = curve(o.size, 'size', v => number(v, 'size', 0) * scale, (a, b, k) => a + (b - a) * k, v => v); this._largest = Math.max(...sizes) * (1 + this.vary);
    const defines = {SHAPE: SHAPES.indexOf(o.shape), FACING: FACINGS.indexOf(o.facing)}; if (o.map) defines.PICTURE = 1; if (film) defines.PACE = 1; if (distort) defines.DISTORT = 1; if (o.stretch) defines.STRETCH = 1; if (o.lit) defines.LIT = 1; if (o.soft > 0 && o.ground !== null) defines.SOFT_GROUND = 1; if (o.soft > 0 && o.depth) defines.SOFT_DEPTH = 1;
    this.material = new ShaderMaterial({defines, vertexShader: hazyWay(VERTEX, 'vFar = -view.z;', 'world - cameraPosition'), fragmentShader: hazyWay(hazy(FRAGMENT, 'vHazeWay', 'fogColor', 'fogColor * (1. - glow)')), transparent: true, depthWrite: false, side: DoubleSide, forceSinglePass: true, fog: true, lights: !!o.lit, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneMinusSrcAlphaFactor, ...(distort ? BLEND : {}), uniforms: {...(distort ? {...behindUniforms(), distort: {value: distort}} : {}), ...(o.lit ? UniformsUtils.clone(UniformsLib.lights) : {}), ...UniformsUtils.clone(UniformsLib.fog),
      pull: {value: new Vector3()}, wind: {value: new Vector3()}, drag: {value: 0}, turbulence: {value: number(o.turbulence, 'turbulence', 0) * scale}, waves: {value: 1 / scale}, bounce: {value: this._bounce}, now: {value: 0}, shades: {value: colors.flatMap((c, i) => [c.r, c.g, c.b, alphas[i]])}, sizes: {value: sizes}, stretch: {value: number(o.stretch, 'stretch', 0)},
      flicker: {value: number(o.flicker, 'flicker', 0)}, soft: {value: number(o.soft, 'soft', 0) * scale}, local: {value: !!o.local}, brightness: {value: number(o.brightness, 'brightness', 0)}, glow: {value: number(o.glow, 'glow', 0)}, nearest: {value: .1}, map: {value: o.map}, reel: {value: film ? [film.columns, film.rows, film.count, film.loop ? 1 : 0] : [1, 1, 1, 0]}, pace: {value: film ? [film.fps, film.width / film.height] : [0, 1]}, edge: {value: FLAMES.edge}, body: {value: FLAMES.body}, core: {value: FLAMES.core}, depth: {value: o.depth}, grid: {value: new Vector2(...this.frames)}, clip: {value: new Vector2()}, screen: {value: new Vector2(1, 1)}}});
    this._grow(Math.min(64, this.max));
  }
  raycast() { }
  _chance() { this.random = Math.imul(this.random ^ this.random >>> 15, 0x2c1b3c6d) + 0x6d2b79f5 | 0; let t = this.random; t = Math.imul(t ^ t >>> 15, t | 1); t ^= t + Math.imul(t ^ t >>> 7, t | 61); return ((t ^ t >>> 14) >>> 0) / 4294967296; }
  _between(r) { return r[0] === r[1] ? r[0] : r[0] + (r[1] - r[0]) * this._chance(); }

  /** Where they are born, in the space of this object: 'point', {sphere: r}, {ball: r}, {disc: r}, {ring: r}, {box: [x, y, z]}, {mesh}, or a function that fills a Vector3 (and a direction). */
  _source(from) {
    const s = this.scale_, turn = 2 * Math.PI, c = () => this._chance(); if (from === 'point') return p => p.set(0, 0, 0); if (typeof from === 'function') return from; const [[kind, v] = []] = Object.entries(from ?? {});
    if (kind === 'sphere' || kind === 'ball') { const r = number(v, kind, 0) * s; return (p, d) => { const y = 2 * c() - 1, a = turn * c(), q = Math.sqrt(1 - y * y); p.set(q * Math.cos(a), y, q * Math.sin(a)); d.copy(p); return p.multiplyScalar(kind === 'ball' ? r * Math.cbrt(c()) : r); }; }
    if (kind === 'disc' || kind === 'ring') { const r = number(v, kind, 0) * s; return (p, d) => { const a = turn * c(), q = kind === 'disc' ? r * Math.sqrt(c()) : r; d.set(Math.cos(a), 0, Math.sin(a)); return p.copy(d).multiplyScalar(q); }; }
    if (kind === 'box') { const b = vector(v, 'box').multiplyScalar(s); return (p, d) => { p.set((c() - .5) * b.x, (c() - .5) * b.y, (c() - .5) * b.z); d.copy(p); return p; }; }
    if (kind === 'mesh') return this._skin(v); return fail('PARTICLES_FROM', "from is 'point', {sphere: r}, {ball: r}, {disc: r}, {ring: r}, {box: [x, y, z]}, {mesh} or a function");
  }
  /** Anywhere on a mesh as it is now, moved and bent; the direction 'out' is its normal. */
  _skin(mesh) {
    const g = mesh?.geometry, at = g?.attributes.position; if (!at) fail('PARTICLES_FROM', '{mesh} needs a Mesh'); const n = (g.index ?? at).count / 3, sum = new Float64Array(n), v = [new Vector3(), new Vector3(), new Vector3()], corner = (t, k) => g.index ? g.index.getX(3 * t + k) : 3 * t + k; let all = 0;
    for (let t = 0; t < n; t++) { for (let k = 0; k < 3; k++) v[k].fromBufferAttribute(at, corner(t, k)); all += v[1].sub(v[0]).cross(v[2].sub(v[0])).length(); sum[t] = all; }
    return (p, d) => {
      const find = this._chance() * all; let lo = 0, hi = n - 1; while (lo < hi) { const m = lo + hi >> 1; if (sum[m] < find) lo = m + 1; else hi = m; } for (let k = 0; k < 3; k++) mesh.getVertexPosition(corner(lo, k), v[k]).applyMatrix4(mesh.matrixWorld);
      let a = this._chance(), b = this._chance(); if (a + b > 1) { a = 1 - a; b = 1 - b; } v[1].sub(v[0]); v[2].sub(v[0]); d.copy(v[1]).cross(v[2]).normalize(); p.copy(v[0]).addScaledVector(v[1], a).addScaledVector(v[2], b); return true; // in the world already
    };
  }

  // -------------------------------------------------------------- each frame
  /** The time goes on by `seconds`; new ones are born between where this object was and where it is. camera: for the order in the very first picture. */
  update(seconds, camera = null) {
    if (camera) this._camera = camera; number(seconds, 'update()', 0); this.updateWorldMatrix(true, false); const now = this.matrixWorld; this._last ??= now.clone(); this._change();
    if (this._warm) { this._warm = false; const long = this.life[1]; this.time += long; for (let i = 0, n = Math.floor(this.rate * long); i < n && this.playing; i++) this._birth(now, null, this.time - long * (i + this._chance()) / n, null); this._heard = this.time; }
    if (this.time > 2000) this._shift(Math.floor(this.time / (20 * Math.PI)) * 20 * Math.PI); const from = this.time; this.time += seconds;
    if (this.playing && this.rate > 0 && seconds > 0) {
      const n = this._rest + this.rate * seconds, whole = Math.floor(n); let first = (1 - this._rest) / this.rate; this._rest = n - whole; const moved = whole && !this._last.equals(now) && !this.local; if (moved) { this._last.decompose(_p, _q, _s); now.decompose(_v, _q2, _s2); this._a = [_p.clone(), _q.clone(), _s.clone()]; this._b = [_v.clone(), _q2.clone(), _s2.clone()]; }
      for (let i = 0; i < whole; i++) { const after = first + i / this.rate; let m = now; if (moved) { const k = Math.min(1, after / seconds), [a, b] = [this._a, this._b]; m = _m.compose(_p.lerpVectors(a[0], b[0], k), _q.slerpQuaternions(a[1], b[1], k), _s.lerpVectors(a[2], b[2], k)); } this._birth(m, null, from + after, null); }
    }
    this._last.copy(now); this._remove(); this._send(); return this;
  }
  /** Some at once, at a place of the world (or where this object is). more: direction, speed, color, spread for these. */
  burst(count, place = null, more = {}) {
    number(count, 'burst()', 0); for (const k in more) if (!['direction', 'speed', 'color', 'spread', 'size'].includes(k)) fail('PARTICLES_SETTING', `burst() has no '${k}'. It has direction, speed, color, spread, size`); if (place && !place.isVector3) place = vector(place, 'the place of burst()'); this.updateWorldMatrix(true, false); this._change();
    const m = {...more, ...(more.direction ? {direction: vector(more.direction, 'direction').normalize()} : {}), ...(more.color !== undefined ? {color: new Color(more.color)} : {}), ...(more.speed !== undefined ? {speed: range(more.speed, 'speed')} : {})}; for (let i = 0; i < count; i++) this._birth(this.matrixWorld, place, this.time, m); this._send(); return this;
  }
  /** Those there are are gone. */
  clear() { this.alive = 0; this._rest = 0; this._last = null; this.geometry.instanceCount = 0; return this; }
  dispose() { this.geometry.dispose(); this.material.dispose(); }

  _birth(matrix, place, when, more) {
    if (this.alive >= this._capacity) { if (this._capacity >= this.max) { if (!this.dropped++) console.warn(`PARTICLES_MOST: more than ${this.max} at once (max); the rest is left out`); return; } this._grow(Math.min(this.max, this._capacity * 2)); }
    const i = this.alive, d = this._data, o = i * STRIDE, c = () => this._chance(), dir = this.direction, given = more?.direction ?? null; _w.set(0, 1, 0); const world = this._from(_p, _w) === true;
    _v.copy(given ?? (dir === 'out' ? _w : dir)); if (_v.lengthSq() < 1e-12) _v.copy(_up); _v.normalize(); const inside = this.local; if (place) { if (!inside) { _p.applyMatrix4(_mr.extractRotation(matrix)).add(place); } else _p.add(_l.copy(place).applyMatrix4(_mr.copy(matrix).invert())); } else if (world) { if (inside) _p.applyMatrix4(_mr.copy(matrix).invert()); } else if (!inside) _p.applyMatrix4(matrix);
    if (!inside && !given && !(world && dir === 'out')) _v.transformDirection(matrix); else if (inside && (given || world && dir === 'out')) _v.transformDirection(_mr.copy(matrix).invert());
    const spread = more?.spread ?? this.spread; if (spread > 0) { const most = Math.min(spread, Math.PI), y = 1 - c() * (1 - Math.cos(most)), a = 2 * Math.PI * c(), r = Math.sqrt(Math.max(0, 1 - y * y)); _w.set(r * Math.cos(a), y, r * Math.sin(a)); _v.copy(_w.applyQuaternion(_q3.setFromUnitVectors(_up, _v))); }
    _v.multiplyScalar(this._between(more?.speed ?? this.speed) * this.scale_); let life = this._between(this.life);
    d[o] = _p.x; d[o + 1] = _p.y; d[o + 2] = _p.z; d[o + START] = when; d[o + SPEED] = _v.x; d[o + SPEED + 1] = _v.y; d[o + SPEED + 2] = _v.z; d[o + LIFE] = life; d[o + SIZE] = (1 + this.vary * (2 * c() - 1)) * (more?.size ?? 1); d[o + ANGLE] = this.angle ?? 2 * Math.PI * c(); d[o + SPIN] = this._between(this.spin); d[o + CHANCE] = c();
    d[o + LANDS] = NEVER; d[o + FLOOR] = 0; d[o + GROUND] = -NEVER; d[o + FRAME] = Math.floor(c() * this.frames[0] * this.frames[1]); const t = more?.color; d[o + TINT] = t ? t.r : 1; d[o + TINT + 1] = t ? t.g : 1; d[o + TINT + 2] = t ? t.b : 1; d[o + BORN] = when;
    if (this.ground !== null) this._landing(o); if (this.dies && d[o + LANDS] < life) d[o + LIFE] = d[o + LANDS]; this.alive++; this._touch(i);
  }
  _touch(i) { if (i < this._low) this._low = i; if (i > this._high) this._high = i; this._ends = Math.min(this._ends, this._data[i * STRIDE + BORN] + this._data[i * STRIDE + LIFE], this.onLand && this._data[i * STRIDE + LANDS] < NEVER ? this._data[i * STRIDE + START] + this._data[i * STRIDE + LANDS] : Infinity); }
  /** When and where the flight meets the ground. */
  _landing(o) {
    const d = this._data, g = this.ground, height = typeof g === 'function' ? (x, z) => { const y = g(x, z); return Number.isFinite(y) ? y : -NEVER; } : () => g, life = d[o + LIFE] - (d[o + START] - d[o + BORN]), above = t => { this._fly(o, t, _l); return _l.y - height(_l.x, _l.z); }; d[o + LANDS] = NEVER; d[o + GROUND] = height(d[o], d[o + 2]);
    let a = 0, first = above(0); if (first < 0) { d[o + GROUND] = Math.min(d[o + GROUND], d[o + 1]); if (d[o + SPEED + 1] <= 0) { d[o + LANDS] = 0; d[o + FLOOR] = d[o + 1]; return; } } const steps = 24, still = typeof g !== 'function' && this._sent.y >= 0 && d[o + SPEED + 1] >= 0 && this._sentWind.y >= 0; if (still) return;
    for (let i = 1, out = first >= 0; i <= steps; i++) { const b = life * i / steps, h = above(b); if (h > 0) out = true; else if (out && h <= 0) { let lo = a, hi = b; for (let k = 0; k < 20; k++) { const m = (lo + hi) / 2; if (above(m) > 0) lo = m; else hi = m; } above(hi); d[o + LANDS] = hi; d[o + FLOOR] = d[o + GROUND] = height(_l.x, _l.z); return; } a = b; }
  }
  /** The flight before it lands, without the turbulence: as in FLIGHT. */
  _fly(o, t, out, speed) {
    const d = this._data, k = this._sentDrag, x = k * t, e = x < .05 ? t * (1 - x * (.5 - x / 6)) : (1 - Math.exp(-x)) / k, h = x < .05 ? t * t * (.5 - x / 6) : (t - e) / k, w = this._sentWind, g = this._sent;
    out.set(d[o] + d[o + 4] * e + w.x * (t - e) + g.x * h, d[o + 1] + d[o + 5] * e + w.y * (t - e) + g.y * h, d[o + 2] + d[o + 6] * e + w.z * (t - e) + g.z * h); if (speed) { const l = Math.exp(-x); speed.set(d[o + 4] * l + w.x * (1 - l) + g.x * e, d[o + 5] * l + w.y * (1 - l) + g.y * e, d[o + 6] * l + w.z * (1 - l) + g.z * e); } return out;
  }
  /** Where the particle i is now (in the world, or in this object's space when `local`): as in FLIGHT. */
  positionOf(i, out = new Vector3(), speed = _sp) {
    const d = this._data, o = i * STRIDE, u = this.material.uniforms, lands = d[o + LANDS], t = Math.min(this.time - d[o + START], lands); this._fly(o, t, out, speed); const turbulence = u.turbulence.value;
    if (turbulence > 0) { const f = u.waves.value, c = d[o + CHANCE] * 1.3, qx = d[o] * f + c, qy = d[o + 1] * f + c, qz = d[o + 2] * f + c, T = d[o + START] + t, m = turbulence * (1 - Math.exp(-1.5 * t)); out.x += m * (Math.sin(qy * 1.7 + qz + T * 1.3) + .5 * Math.sin(qz * 2.9 - T * 2.1)); if (lands >= NEVER) out.y += m * .5 * Math.sin(qx * 1.9 + T * 1.7); out.z += m * (Math.sin(qx * 1.6 - qy + T * 1.1) + .5 * Math.sin(qx * 3.1 + T * 2.3)); }
    let after = this.time - d[o + START] - lands; if (after > 0) { let up = Math.abs(speed.y) * this._bounce, ax = speed.x * .6, az = speed.z * .6; const g = -this._sent.y; out.y = d[o + FLOOR]; speed.set(0, 0, 0); for (let n = 0; n < BOUNCES; n++) { if (up < .15 || g < .01) break; const whole = 2 * up / g; if (after < whole) { out.x += ax * after; out.z += az * after; out.y += up * after - .5 * g * after * after; speed.set(ax, up - g * after, az); break; } out.x += ax * whole; out.z += az * whole; after -= whole; up *= this._bounce; ax *= .6; az *= .6; } }
    return out;
  }
  /** The wind, the gravity or the drag is another one: those in the air go on from where they are. */
  _change() {
    if (this._sent.equals(this.gravity) && this._sentWind.equals(this.wind) && this._sentDrag === this.drag) return; const u = this.material.uniforms, d = this._data, turbulence = u.turbulence.value, list = [], waves = new Map();
    if (this.alive) { if (turbulence > 0) for (let i = 0; i < this.alive; i++) waves.set(i * STRIDE, this._sway(i * STRIDE)); u.turbulence.value = 0; for (let i = 0; i < this.alive; i++) { const o = i * STRIDE, s = new Vector3(), p = this.positionOf(i, new Vector3(), s); list.push([o, p, s, this.time - d[o + START] >= d[o + LANDS] && s.lengthSq() === 0]); } u.turbulence.value = turbulence; }
    this._sent.copy(this.gravity); this._sentWind.copy(this.wind); this._sentDrag = this.drag; u.pull.value.copy(this.gravity); u.wind.value.copy(this.wind); u.drag.value = this.drag;
    for (const [o, p, s, rests] of list) {
      const wave = turbulence > 0 ? waves.get(o) : null; p.toArray(d, o); s.toArray(d, o + SPEED); d[o + START] = this.time; if (wave) { d[o] += wave.x; d[o + 1] += wave.y; d[o + 2] += wave.z; }
      if (rests) { d[o + LANDS] = 0; d[o + FLOOR] = d[o + 1]; } else if (this.ground !== null) { const gone = this.time - d[o + BORN]; if (this.dies) d[o + LIFE] = Math.max(this.life[1], gone); this._landing(o); if (this.dies && d[o + LANDS] < NEVER) d[o + LIFE] = Math.min(d[o + LIFE], gone + d[o + LANDS]); } this._touch(o / STRIDE);
    }
    this._heard = Math.max(this._heard, this.time); // what has landed was told of
  }
  _sway(o) { const i = o / STRIDE, a = this.positionOf(i, new Vector3()), u = this.material.uniforms.turbulence, v = u.value; u.value = 0; const b = this.positionOf(i, new Vector3()); u.value = v; return a.sub(b); }
  /** Takes out those whose time is over; the last one takes the free place. */
  _remove() {
    if (this.time < this._ends) return; const d = this._data; let ends = Infinity, landed = null;
    for (let i = 0; i < this.alive; i++) {
      const o = i * STRIDE, lands = d[o + START] + d[o + LANDS]; if (this.onLand && d[o + LANDS] < NEVER && d[o + LANDS] >= 0 && this.time >= lands && lands > this._heard) { this._fly(o, d[o + LANDS], _l); (landed ??= []).push(new Vector3(_l.x, d[o + FLOOR], _l.z)); }
      const end = d[o + BORN] + d[o + LIFE]; if (this.time >= end) { const last = --this.alive; if (i < last) { d.copyWithin(o, last * STRIDE, last * STRIDE + STRIDE); if (i < this._low) this._low = i; if (i > this._high) this._high = i; } i--; continue; } if (end < ends) ends = end; if (this.onLand && lands > this.time && lands < ends) ends = lands;
    }
    this._ends = ends; this._heard = this.time; if (landed) for (const p of landed) this.onLand(p);
  }
  /** Small numbers for the time, so that a float still knows the thousandths of a second. */
  _shift(by) { const d = this._data; for (let i = 0; i < this.alive; i++) { d[i * STRIDE + START] -= by; d[i * STRIDE + BORN] -= by; } this.time -= by; this._ends -= by; this._heard -= by; this._low = 0; this._high = this.alive - 1; }
  _grow(n) {
    const data = new Float32Array(n * STRIDE); data.set(this._data.subarray(0, this.alive * STRIDE)); this._data = data; this._capacity = n; const shown = this._shown = this.sort ? new Float32Array(n * STRIDE) : data; if (this.sort) { this._keys = new Float64Array(n); this._order = new Int32Array(n).fill(-1); this._first = Infinity; this._final = -1; }
    if (this._buffer) this.geometry.dispose(); const b = this._buffer = new InstancedInterleavedBuffer(shown, STRIDE); b.setUsage(DynamicDrawUsage); b.onUpload(() => { if (this.sort) { this._first = Infinity; this._final = -1; } else { this._low = Infinity; this._high = -1; } }); ['a', 'b', 'c', 'd', 'e'].forEach((name, i) => this.geometry.setAttribute(name, new InterleavedBufferAttribute(b, 4, 4 * i))); this._low = 0; this._high = this.alive - 1; this._ends ??= Infinity; this._heard ??= -Infinity;
  }

  // -------------------------------------------------------------- to the GPU. three.js sends the numbers before onBeforeRender, so they are ready at the end of update()
  _send() {
    const n = this.alive; this.geometry.instanceCount = n; this.material.uniforms.now.value = this.time; if (this.sort) { this._sorted(); return; } const high = Math.min(this._high, n - 1); if (high < this._low) return;
    const b = this._buffer; b.clearUpdateRanges(); b.addUpdateRange(this._low * STRIDE, (high - this._low + 1) * STRIDE); b.needsUpdate = true;
  }
  /** The farthest first, as seen from the camera of the last picture. */
  _sorted() {
    const n = this.alive, d = this._data, to = this._shown, keys = this._keys, camera = this._camera; if (!n) return; let e = null; if (camera) { camera.updateWorldMatrix(true, false); _m.copy(camera.matrixWorld).invert(); if (this.local) _m.multiply(this.matrixWorld); e = _m.elements; }
    if (e) { for (let i = 0; i < n; i++) { this.positionOf(i, _l); keys[i] = Math.round((Math.min(Math.max(e[2] * _l.x + e[6] * _l.y + e[10] * _l.z, -1e5), 1e5) + 1e5) * 1000) * 131072 + i; } keys.subarray(0, n).sort(); }
    // Only the places that show another particle than before, or one whose numbers changed, are written and sent.
    const order = this._order, low = this._low, high = this._high; this._low = Infinity; this._high = -1;
    for (let i = 0; i < n; i++) { const who = e ? keys[i] % 131072 : i; if (order[i] === who && (who < low || who > high)) continue; order[i] = who; if (i < this._first) this._first = i; if (i > this._final) this._final = i; const from = who * STRIDE, at = i * STRIDE; for (let k = 0; k < STRIDE; k++) to[at + k] = d[from + k]; }
    if (this._final >= n) { order.fill(-1, n, this._final + 1); this._final = n - 1; } const final = this._final; if (final < this._first) return; this._buffer.clearUpdateRanges(); this._buffer.addUpdateRange(this._first * STRIDE, (final - this._first + 1) * STRIDE); this._buffer.needsUpdate = true;
  }
  onBeforeRender(renderer, scene, camera) {
    if (!camera.isArrayCamera) this._camera = camera; const u = this.material.uniforms, target = renderer.getRenderTarget(); u.nearest.value = camera.near; if (target) u.screen.value.set(target.width, target.height); else renderer.getDrawingBufferSize(u.screen.value);
    u.clip.value.set(camera.isPerspectiveCamera ? camera.near : -camera.near, camera.far); this.material.uniformsNeedUpdate = true; if (u.distort && this.alive) behind(renderer, u);
  }
}
const _l = new Vector3(), _sp = new Vector3(), _mr = new Matrix4(), _q3 = new Quaternion();
Particles.prototype[Symbol.for('engine.part')] = true; // of a saved game only its place is a part
