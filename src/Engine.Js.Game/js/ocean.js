// The sea, a lake, a pond: waves, foam, what is under the water, a mirror, and things that float.
//
//   import {Ocean} from '../js/engine/ocean.js';
//   const sea = new Ocean({wind: 6, ground: terrain}); scene.add(sea);          // to the horizon; its position.y is the level. A lake: size: [80, 60], wind: 2
//   sea.float(boat);                                                             // an Object3D rides on the waves: its x, z and rotation.y stay yours
//   sea.float(crateBody);                                                        // a cannon-es body swims or sinks by its mass
//   sea.heightAt(x, z);                                                          // where the water is now
//   each frame: sea.update(seconds);   before world.step(...) and renderer.render(...)
//
// The waves are the same sum of Gerstner waves on the GPU and here, so what floats lies on what is seen. What is under water is drawn once more, only its depth, for the colour of the water and the foam round posts and hulls.
// Plain three.js: the same in a browser. Docs: spec/js-ocean-v1.md.
import {AddEquation, Box3, BufferAttribute, BufferGeometry, Color, CubeCamera, CustomBlending, DataTexture, DataUtils, DepthTexture, DoubleSide, HalfFloatType, LinearFilter, LinearMipmapLinearFilter, Matrix4, Mesh, MeshBasicMaterial, NearestFilter, OneFactor, PerspectiveCamera, Plane, Quaternion, RedFormat, RepeatWrapping, RGBAFormat, ShaderMaterial, Sphere, UniformsLib, UniformsUtils, UnsignedIntType, Vector2, Vector3, Vector4, WebGLCubeRenderTarget, WebGLRenderTarget, ZeroFactor} from 'three';
import {BEHIND, behind, behindUniforms} from './distort.js';
import {hazy} from './haze.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least && v <= most ? v : fail('OCEAN_NUMBER', `${what} is ${v}; it is a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);
const known = (options, defaults, who) => { for (const k in options) if (!Object.hasOwn(defaults, k)) fail('OCEAN_SETTING', `${who} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`); return {...defaults, ...options}; };
const G = 9.81, COUNT = 20, CELLS = 256, TURN = 2 * Math.PI, dice = seed => () => { seed = seed + 0x6d2b79f5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };

// ---------------------------------------------------------------- pictures made here: foam, light on the ground, ripples
let shared = null;
/** r: foam, g: the net of light under water, b a: the slope of ripples. It goes round without a seam. */
function pattern() {
  if (shared) return shared; const n = 256, data = new Uint8Array(n * n * 4), random = dice(7), layers = [[8, .5], [17, .3], [37, .2]].map(([cells, weight]) => ({cells, weight, at: Float32Array.from({length: cells * cells * 2}, random)}));
  const near = (l, x, y) => { const c = l.cells, X = x * c, Y = y * c, i = Math.floor(X), j = Math.floor(Y); let a = 9, b = 9; for (let v = -1; v < 2; v++) for (let u = -1; u < 2; u++) { const p = ((i + u + c) % c + (j + v + c) % c * c) * 2, dx = i + u + l.at[p] - X, dy = j + v + l.at[p + 1] - Y, d = dx * dx + dy * dy; if (d < a) { b = a; a = d; } else if (d < b) b = d; } return [Math.sqrt(a), Math.sqrt(b)]; };
  const sines = Array.from({length: 34}, () => { const a = TURN * random(), k = 3 + 26 * random() ** 1.6, kx = Math.round(k * Math.cos(a)), ky = Math.round(k * Math.sin(a)); return [kx, ky, TURN * random(), 1 / (1 + .12 * Math.hypot(kx, ky))]; });
  for (let j = 0, o = 0; j < n; j++) for (let i = 0; i < n; i++, o += 4) {
    const x = i / n, y = j / n; let foam = 0, net = 0, sx = 0, sy = 0; layers.forEach((l, k) => { const [a, b] = near(l, x, y); foam += l.weight * Math.min(1, a * 1.15); if (k < 2) net += (k ? .4 : .6) * Math.max(0, 1 - (b - a) * 3.2) ** 2; });
    for (const [kx, ky, p, w] of sines) { const c = Math.cos(TURN * (kx * x + ky * y) + p) * w; sx += c * kx; sy += c * ky; } data[o] = 255 * Math.min(1, foam * 1.35); data[o + 1] = 255 * Math.min(1, net * 1.5); data[o + 2] = Math.max(0, Math.min(255, 127.5 + sx * 1.9)); data[o + 3] = Math.max(0, Math.min(255, 127.5 + sy * 1.9));
  }
  const t = new DataTexture(data, n, n, RGBAFormat); t.wrapS = t.wrapT = RepeatWrapping; t.magFilter = LinearFilter; t.minFilter = LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 8; t.needsUpdate = true; return shared = t;
}

// ---------------------------------------------------------------- GLSL
const WAVES = `
uniform vec4 waves[${COUNT}]; uniform float steep, level; uniform sampler2D ground; uniform vec4 area; uniform bool shored; uniform float high;
float deepAt(vec2 p) { if (!shored) return 1e3; vec2 q = (p - area.xy) * area.zw, o = max(abs(q - .5) - .5, 0.); return mix(level - texture2D(ground, q).x, max(20., high * 3.), min(1., max(o.x, o.y) * 8.)); } // beyond the ground it becomes deep
float tallAt(float deep) { return clamp(deep * .65 / max(high, .01), 0., 1.); } // a wave is no higher than about two thirds of the depth`; // waves: k x, k z, height, phase
const VERTEX = `
#include <common>
#include <logdepthbuf_pars_vertex>
${WAVES}
uniform bool endless; uniform float start, reach; uniform mat4 mirrored;
varying vec3 vWorld; varying vec2 vRest; varying vec4 vMirror; varying float vDeep;
void main() {
  vec2 p; float space = position.y;
  if (endless) { float r = min(position.y * start, reach); p = cameraPosition.xz + position.xz * r; space = r * .06 + .02; } else p = (modelMatrix * vec4(position.x, 0., position.z, 1.)).xz;
  vRest = p; vDeep = deepAt(p); float tall = tallAt(vDeep); vec3 at = vec3(p.x, level, p.y);
  for (int i = 0; i < ${COUNT}; i++) { vec4 w = waves[i]; float K = length(w.xy), a = w.z * tall * (1. - smoothstep(.2, .45, space * K / 6.2832)), t = dot(w.xy, p) - w.w; at.y += a * cos(t); at.xz -= w.xy / K * a * steep * sin(t); }
  vWorld = at; vMirror = mirrored * vec4(at.x, level, at.z, 1.); vec4 mvPosition = viewMatrix * vec4(at, 1.); gl_Position = projectionMatrix * mvPosition;
  #include <logdepthbuf_vertex>
}`;
const SEEN = `
${BEHIND}
uniform sampler2D below; uniform vec3 clip; uniform sampler2D pattern; uniform vec3 color, absorb; uniform float now, bright;
/** How far the ground or a thing is behind this place of the picture, along the axis of the camera. */
float farAt(vec2 uv) { float z = texture2D(below, uv).x; return clip.x > 0. ? (clip.z > 0. ? exp2(z * clip.z) - 1. : clip.x * clip.y / (clip.y - z * (clip.y - clip.x))) : -clip.x + z * (clip.y + clip.x); }
float netAt(vec2 p) { p += (texture2D(pattern, p * .05 + now * .006).ab - .5) * 1.4; float a = texture2D(pattern, p * .19 + vec2(now * .021, now * .013)).g, b = texture2D(pattern, p.yx * .23 - vec2(now * .017, -now * .024) + .37).g; return sqrt(a * b); }
vec3 shown(vec3 c) { gl_FragColor = vec4(c, 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  return gl_FragColor.rgb; }
vec3 coded(vec3 c) { gl_FragColor = vec4(c, 1.);
  #include <colorspace_fragment>
  return gl_FragColor.rgb; }
/** Two lights together, when the picture holds what a screen gets. */
vec3 both(vec3 a, vec3 b) { return coded(vec3(.5)).r > .6 ? coded(pow(a, vec3(2.2)) + pow(b, vec3(2.2))) : a + b; }`;
const LIGHTS = `
vec3 daylight() { vec3 light = ambientLightColor;
  #if NUM_HEMI_LIGHTS > 0
  for (int i = 0; i < NUM_HEMI_LIGHTS; i++) light += mix(hemisphereLights[i].groundColor, hemisphereLights[i].skyColor, .85);
  #endif
  #if NUM_DIR_LIGHTS > 0
  for (int i = 0; i < NUM_DIR_LIGHTS; i++) light += directionalLights[i].color * max(0., dot(directionalLights[i].direction, viewMatrix[1].xyz)) * .8;
  #endif
  return light * RECIPROCAL_PI * bright; }`;
const FRAGMENT = `
#include <common>
#include <logdepthbuf_pars_fragment>
#include <lights_pars_begin>
${WAVES}${SEEN}${LIGHTS}
uniform mat4 projectionMatrix; uniform float foam, ripples, white; uniform vec2 drift; uniform bool mirror; uniform sampler2D reflection; uniform samplerCube sky; uniform vec3 fogColor; uniform float fogNear, fogFar, fogDensity;
varying vec3 vWorld; varying vec2 vRest; varying vec4 vMirror; varying float vDeep;
void main() {
  #include <logdepthbuf_fragment>
  // The slope here, wave by wave; what is smaller than a pixel makes the glitter wider instead.
  float pixel = max(length(dFdx(vRest)), length(dFdy(vRest))), rough = .0016; vec2 slope = vec2(0.); vec3 pressed = vec3(0.);
  float tall = tallAt(vDeep); for (int i = 0; i < ${COUNT}; i++) { vec4 w = waves[i]; float K = length(w.xy), a = w.z * tall, keep = 1. - smoothstep(.12, .5, pixel * K / 6.2832), t = dot(w.xy, vRest) - w.w; rough += a * a * K * K * (1. - keep) * .35; a *= keep; slope -= w.xy * a * sin(t); pressed += vec3(w.x * w.x, w.y * w.y, w.x * w.y) / K * a * steep * cos(t); }
  float room = (1. - pressed.x) * (1. - pressed.y) - pressed.z * pressed.z; slope /= max(room, .45);
  vec4 r1 = texture2D(pattern, vRest * .31 + drift * now * .11), r2 = texture2D(pattern, vRest.yx * .113 - drift.yx * now * .05); vec2 small = (r1.ba - .5) * .34 + (r2.ab - .5) * .26; slope += small * ripples;
  vec3 n = normalize(vec3(-slope.x, 1., -slope.y)), eye = cameraPosition - vWorld; if (projectionMatrix[2][3] == 0.) eye = vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]); float away = length(eye); eye /= away;
  vec3 axis = -vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]); float along = max(1e-3, dot(-eye, axis)), here = -(viewMatrix * vec4(vWorld, 1.)).z; vec2 uv = gl_FragCoord.xy * view.xy, metre = .5 * vec2(projectionMatrix[0][0], projectionMatrix[1][1]) / (projectionMatrix[2][3] == 0. ? 1. : here); vec3 nv = (viewMatrix * vec4(n.x, 0., n.z, 0.)).xyz;
  vec3 day = daylight(), light, seen; float hides = 0.;
  if (gl_FrontFacing) {
    float thick = max(0., farAt(uv) - here) / along; vec2 bend = nv.xy * metre * min(thick, 2.) * .45; float other = farAt(clamp(uv + bend, within.xy, within.zw)); if (other < here) bend = vec2(0.); else thick = max(0., other - here) / along; // not what stands before the water
    vec3 floorAt = vWorld - eye * thick; float under = vWorld.y - floorAt.y, wet = smoothstep(0., .06, under); vec3 through = exp(-absorb * (floorAt.y < level - 900. || thick > clip.y * .8 ? thick : min(thick, (max(vDeep, 0.) + max(0., vWorld.y - level)) * 1.5))); // light that goes in turns down
    float facing = max(0., dot(n, eye)), f = (.02 + .98 * pow(1. - facing, 5.)) * wet; f = mix(f, min(f, .55), clamp(rough * 12., 0., 1.)); vec3 r = reflect(-eye, n); r.y = abs(r.y);
    vec3 above = vec3(0.); if (mirror) { vec2 m = vMirror.xy / vMirror.w + nv.xy * vec2(.28, .7); float smear = (sqrt(rough) * .55 + pixel * .02) * .5; for (int i = 0; i < 5; i++) { float k = (float(i) - 2.) * .5; above += min(texture2D(reflection, clamp(m + vec2(small.x * .12 * k, k * smear), .002, .998)).rgb, vec3(12.)) * (i == 2 ? .3 : i == 1 || i == 3 ? .22 : .13); } } else above = textureCube(sky, r * vec3(-1., 1., 1.)).rgb;
    light = color * day * 1.1 * (1. - through) * (1. + 1.6 * clamp(vWorld.y - level, 0., 2.) * pow(1. - facing, 2.)) * (1. - f) + above * f;
    float rr = clamp(rough * 1.6, .002, .25);
    #if NUM_DIR_LIGHTS > 0
    for (int i = 0; i < NUM_DIR_LIGHTS; i++) { vec3 sun = inverseTransformDirection(directionalLights[i].direction, viewMatrix), h = normalize(sun + eye); float d = max(0., dot(n, h)), e = d * d * (rr - 1.) + 1.; if (sun.y > 0.) light += directionalLights[i].color * min(40., rr / (3.14159 * e * e) * .25) * (.02 + .98 * pow(1. - max(0., dot(h, eye)), 5.)) * wet * smoothstep(0., .1, sun.y) * max(.1, dot(n, sun)) / max(.25, facing); }
    #endif
    // Foam: where waves are pressed together, and round what stands in the water.
    float lace = texture2D(pattern, vRest * .19 + small * .05 + drift * now * .012).r * .6 + texture2D(pattern, vRest.yx * .47 - drift * now * .02).r * .4, touch = under, band = clamp(high * .55, .05, .7), edge = 1. - smoothstep(0., band, touch + (lace - .5) * band * .5), rings = .5 + .5 * sin(under / band * 7. + now * 1.7 + lace * 4.);
    float much = max(smoothstep(.88, .62, room) * white, min(.8, max(edge * edge, edge * rings * .8))) * foam; hides = smoothstep(1. - much, 1.45 - much, lace) * wet * min(1., much * 3.) * (.55 + .45 * smoothstep(.25, .7, texture2D(pattern, vRest * .9 + small * .1).r)); hides *= mix(1., .7, smoothstep(30., 200., away)); light = mix(light, vec3(.82, .87, .89) * day, hides);
    seen = bent(bend) * coded(through) * (1. - f) * (1. - hides); float sunny = exp(-under / 5.) * smoothstep(.03, .4, under); seen *= 1. + sunny * (netAt(floorAt.xz + floorAt.y * .3) * .85 - .16) * (1. - smoothstep(10., 60., away) * .8);
  } else { // from below: through a round window, and beside it the water itself
    vec3 m = -n, r = refract(-eye, m, 1.333); float out_ = dot(r, r) > 0. ? 1. - pow(1. - clamp(dot(r, -m), 0., 1.), 4.) : 0.; seen = bent(nv.xy * metre * 1.2) * out_; light = color * day * 1.2 * (1. - out_);
  }
#ifdef USE_FOG
  #ifdef FOG_EXP2
  float haze = 1. - exp(-fogDensity * fogDensity * here * here);
  #else
  float haze = smoothstep(fogNear, fogFar, here);
  #endif
  light = mix(light, fogColor, haze); seen *= 1. - haze;
#endif
  vec3 mine = shown(light); gl_FragColor = vec4(both(mine, seen), 1.);
}`;
// Under water: everything through the water between.
const UNDER_VERTEX = `
uniform float dips; varying vec2 vScreen; void main() { vScreen = position.xy; gl_Position = vec4(position.xy, 0., 1.) * dips + vec4(2., 2., 2., 1.) * (1. - dips); }`;
const UNDER_FRAGMENT = `
#include <common>
#include <lights_pars_begin>
${WAVES}${SEEN}${LIGHTS}
uniform mat4 unproject, unview; varying vec2 vScreen;
void main() {
  vec4 near = unproject * vec4(vScreen, -1., 1.); near /= near.w; vec3 lens = (unview * vec4(near.xyz, 1.)).xyz, eye = unview[3].xyz, way = unproject[2][3] == 0. ? -unview[2].xyz : normalize(lens - eye); float along = max(1e-3, dot(way, -unview[2].xyz)), top = level, tall = tallAt(deepAt(lens.xz));
  for (int i = 0; i < ${COUNT}; i++) { vec4 w = waves[i]; top += w.z * tall * cos(dot(w.xy, lens.xz) - w.w); }
  if (lens.y > top) discard; vec2 uv = gl_FragCoord.xy * view.xy; float far = farAt(uv) / along, up = way.y > 1e-3 ? (top - lens.y) / way.y : 1e6, path = min(far, up); vec3 at = eye + way * far, through = exp(-absorb * path), day = daylight();
  float shaft = 0.; for (int i = 1; i < 6; i++) { vec3 p = lens + way * min(path, 14.) * float(i) / 6.; shaft += netAt(p.xz + p.y * .35) * exp(-max(0., top - p.y) * .12); } // light that comes down
  vec3 light = color * day * (1. - through) * (1.1 + .5 * way.y + shaft * .35 * max(0., .35 + way.y)); vec3 seen = bent(vec2(sin(uv.y * 23. + now * 1.6), cos(uv.x * 19. + now * 1.3)) * .0016); if (far < up) seen *= 1. + exp(-max(0., top - at.y) / 6.) * (netAt(at.xz + at.y * .3) * 1.3 - .2);
  float line = smoothstep(0., .012, top - lens.y); vec3 mine = shown(light); gl_FragColor = vec4(both(seen * coded(through), mine) * mix(.55, 1., line), 1.);
}`;

const _m = new Matrix4(), _v = new Vector3(), _w = new Vector3(), _at = new Vector3(), _in = new Vector3(), _q = new Quaternion(), _size = new Vector2(), _four = new Vector4(), _plane = new Plane(), _sphere = new Sphere(), _black = new Color(0);
const DEFAULTS = {wind: 6, direction: [1, .35], waves: 1, size: null, ground: null, groundSize: 400, color: '#0a4a5a', clarity: 7, foam: 1, ripples: 1, mirror: true, seed: 1};

export class Ocean extends Mesh {
  /**
   * wind (m/s) makes the waves: 2 a lake, 6 a fresh day, 12 a storm; direction [x, z]: where it blows to; waves: times as high. size: null to the horizon, or [width, depth] in metres. ground: a Mesh or Group, a list of them, a height, or (x, z) => height
   * (within groundSize metres): the waves become lower towards the shore. color: of deep water; clarity: metres one sees through; mirror: true draws what is reflected again, false only the sky as it is at first (`refresh()`).
   */
  constructor(options = {}) {
    const o = known(options, DEFAULTS, 'Ocean'), wide = o.size === null ? null : (Array.isArray(o.size) ? o.size : [o.size, o.size]).map(v => number(v, 'size', .1)); super(wide ? sheet(...wide) : rings());
    this.type = 'Ocean'; this.frustumCulled = !!wide; this.castShadow = this.receiveShadow = false; this.renderOrder = -1; /* before smoke and glass above it */ this.name = 'Ocean'; Object.assign(this.userData, {sight: false, navigation: false}); this.time = 0; this.under = false; this.mirror = !!o.mirror; this._size = wide; this._floating = []; this._made = false; this._hidden = []; this._others = [];
    this._wind = number(o.wind, 'wind', 0, 40); this._times = number(o.waves, 'waves', 0); const d = Array.isArray(o.direction) && o.direction.length === 2 && o.direction.every(Number.isFinite) && Math.hypot(...o.direction) > 0 ? o.direction : fail('OCEAN_SETTING', 'direction needs [x, z]'); this._heading = Math.atan2(d[1], d[0]); this._seed = number(o.seed, 'seed') | 0;
    const c = new Color(o.color), most = Math.max(c.r, c.g, c.b, 1e-4), clear = number(o.clarity, 'clarity', .01), absorb = new Vector3(...[c.r, c.g, c.b].map(v => (2.6 - 1.7 * v / most) / clear)); const shared = {...behindUniforms(), waves: {value: Array.from({length: COUNT}, () => new Vector4())}, steep: {value: 0}, level: {value: 0}, ground: {value: null}, area: {value: new Vector4()}, shored: {value: false}, high: {value: 0}, below: {value: null}, clip: {value: new Vector3()}, pattern: {value: pattern()}, color: {value: c}, absorb: {value: absorb}, now: {value: 0}, bright: {value: 1}};
    const lit = () => UniformsUtils.clone(UniformsLib.lights), solid = {transparent: true, side: DoubleSide, forceSinglePass: true, lights: true, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: ZeroFactor, blendSrcAlpha: ZeroFactor, blendDstAlpha: OneFactor}; this.uniforms = shared;
    this.material = new ShaderMaterial({...solid, depthWrite: true, fog: true, vertexShader: VERTEX, fragmentShader: hazy(FRAGMENT, '-eye', 'fogColor', 'light = mix(light, fogColor, haze);'), uniforms: {...lit(), ...UniformsUtils.clone(UniformsLib.fog), ...shared, endless: {value: !wide}, start: {value: 1}, reach: {value: 1000}, mirrored: {value: new Matrix4()}, white: {value: 0}, foam: {value: number(o.foam, 'foam', 0)}, ripples: {value: number(o.ripples, 'ripples', 0)}, drift: {value: new Vector2(-Math.cos(this._heading), -Math.sin(this._heading))}, mirror: {value: this.mirror}, reflection: {value: null}, sky: {value: null}}});
    const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 3, -1, 0, -1, 3, 0]), 3)); const under = this._under = new Mesh(g, new ShaderMaterial({...solid, depthWrite: false, depthTest: false, vertexShader: UNDER_VERTEX, fragmentShader: UNDER_FRAGMENT, uniforms: {...lit(), ...shared, dips: {value: 0}, unproject: {value: new Matrix4()}, unview: {value: new Matrix4()}}}));
    under.frustumCulled = false; under.renderOrder = 950; under.raycast = () => {}; under.name = 'OceanUnder'; Object.assign(under.userData, {sight: false, navigation: false}); under.onBeforeRender = (renderer, scene, camera) => { const u = under.material.uniforms; u.dips.value = this._dips === camera ? 1 : 0; if (this._dips !== camera) return; u.unproject.value.copy(camera.projectionMatrixInverse); u.unview.value.copy(camera.matrixWorld); behind(renderer, u, 1, true); under.material.uniformsNeedUpdate = true; }; this.add(under);
    this._spectrum(); if (o.ground !== null) this.setGround(o.ground, number(o.groundSize, 'groundSize', 1));
  }
  get wind() { return this._wind; } set wind(v) { this._wind = number(v, 'wind', 0, 40); this._spectrum(); }
  get waves() { return this._times; } set waves(v) { this._times = number(v, 'waves', 0); this._spectrum(); }
  get level() { this.updateWorldMatrix(true, false); return this.matrixWorld.elements[13]; }
  /** Height from trough to crest of the higher waves (m). */
  get waveHeight() { return this._high; }

  /** The waves the wind makes (Pierson and Moskowitz), on a lake no longer than it allows. */
  _spectrum() {
    const random = dice(this._seed * 977 + 13), wind = Math.max(this._wind, .4), least = this._size ? Math.sqrt(TURN * G / Math.max(1, Math.min(...this._size) * .25)) : 0, peak = Math.max(.855 * G / wind, least), low = peak * .72, high = Math.max(peak * 3, Math.min(peak * 7, Math.sqrt(TURN * G / .5))), w = this.uniforms.waves.value, step = Math.pow(high / low, 1 / COUNT); let sum = 0, slope = 0; this._speeds = []; this._starts = [];
    for (let i = 0; i < COUNT; i++) { const from = low * step ** i, omega = from * step ** (.2 + .6 * random()), part = from * (step - 1), energy = 8.1e-3 * G * G / omega ** 5 * Math.exp(-1.25 * (peak / omega) ** 4), a = Math.sqrt(2 * energy * part) * this._times * (this._wind > 0 ? 1 : 0), K = omega * omega / G, spread = Math.min(1.25, .3 + .28 * (omega / peak - .72)), turn = this._heading + (2 * random() - 1) * spread; w[i].set(K * Math.cos(turn), K * Math.sin(turn), a, 0); this._speeds.push(omega); this._starts.push(TURN * random()); sum += a * a / 2; slope += K * a; }
    this._high = this.uniforms.high.value = 4 * Math.sqrt(sum); this._most = w.reduce((s, v) => s + v.z, 0); if (this.material.uniforms.white) this.material.uniforms.white.value = Math.min(1, Math.max(0, (this._wind - 4) / 7)); this.uniforms.steep.value = slope > 0 ? Math.min(1, 1.15 / slope) : 0; this._turn();
  }
  _turn() { const w = this.uniforms.waves.value; for (let i = 0; i < COUNT; i++) w[i].w = (this._speeds[i] * this.time + this._starts[i]) % TURN; this.uniforms.now.value = this.time % 3600; }

  /** The bottom and the shore: read once into a grid of heights; again when the ground has changed. */
  setGround(ground, size = 400) {
    this._ground = [ground, size];
    const u = this.uniforms, n = CELLS, heights = new Float32Array(n * n); let box = null;
    if (ground?.isTerrain) { ground.updateWorldMatrix(true, false); const e = ground.matrixWorld.elements, s = ground.size; box = [e[12] - s / 2, e[14] - s / 2, s, s]; for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) heights[j * n + i] = ground.heightAt(box[0] + (i + .5) / n * s, box[1] + (j + .5) / n * s); }
    else if (typeof ground === 'function' || typeof ground === 'number') { this.updateWorldMatrix(true, false); const e = this.matrixWorld.elements; box = [e[12] - size / 2, e[14] - size / 2, size, size]; for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) { const y = typeof ground === 'number' ? ground : ground(box[0] + (i + .5) / n * size, box[1] + (j + .5) / n * size); heights[j * n + i] = Number.isFinite(y) ? y : -1e3; } }
    else {
      const meshes = []; for (const g of Array.isArray(ground) ? ground : [ground]) { if (!g?.isObject3D) fail('OCEAN_GROUND', 'ground is a Mesh or a Group, a list of them, a number or (x, z) => height'); g.updateWorldMatrix(true, true); g.traverse(m => { if (m.isMesh && m.geometry?.attributes.position && !m.isSkinnedMesh) meshes.push(m); }); } if (!meshes.length) fail('OCEAN_GROUND', 'there is no mesh in ground');
      const all = new Box3(), one = new Box3(); for (const m of meshes) { m.geometry.computeBoundingBox(); all.union(one.copy(m.geometry.boundingBox).applyMatrix4(m.matrixWorld)); } box = [all.min.x, all.min.z, Math.max(all.max.x - all.min.x, .01), Math.max(all.max.z - all.min.z, .01)]; heights.fill(-1e3); for (const m of meshes) press(m, heights, n, box); fill(heights, n);
    }
    const half = new Uint16Array(n * n); for (let i = 0; i < n * n; i++) half[i] = DataUtils.toHalfFloat(heights[i] = Math.max(-1e3, Math.min(1e3, heights[i]))); u.ground.value?.dispose(); const t = u.ground.value = new DataTexture(half, n, n, RedFormat, HalfFloatType); t.magFilter = t.minFilter = LinearFilter; t.needsUpdate = true;
    this._heights = heights; this._box = box; u.area.value.set(box[0], box[1], 1 / box[2], 1 / box[3]); u.shored.value = true; return this;
  }
  /** How deep it is at rest (m); below 0 is land. */
  depthAt(x, z) {
    const h = this._heights; if (!h) return 1e3; const n = CELLS, b = this._box, X = Math.min(Math.max((x - b[0]) / b[2] * n - .5, 0), n - 1), Z = Math.min(Math.max((z - b[1]) / b[3] * n - .5, 0), n - 1), out = Math.min(1, 8 * Math.max(0, Math.abs((x - b[0]) / b[2] - .5) - .5, Math.abs((z - b[1]) / b[3] - .5) - .5)), i = Math.min(Math.floor(X), n - 2), j = Math.min(Math.floor(Z), n - 2), s = X - i, t = Z - j, o = j * n + i; const deep = this.uniforms.level.value - ((h[o] * (1 - s) + h[o + 1] * s) * (1 - t) + (h[o + n] * (1 - s) + h[o + n + 1] * s) * t); return deep + (Math.max(20, this._high * 3) - deep) * out;
  }
  /** Height of the water at this place of the world now. speed: a Vector3 that gets how fast the water moves there. */
  heightAt(x, z, speed = null) {
    if (speed) speed.set(0, 0, 0); const level = this.uniforms.level.value, s = this._size; if (s) { _in.set(x, level, z); this.worldToLocal(_in); if (Math.abs(_in.x) > s[0] / 2 || Math.abs(_in.z) > s[1] / 2) return -Infinity; }
    const w = this.uniforms.waves.value, steep = this.uniforms.steep.value; let px = x, pz = z, high = 0; // the place that the waves have moved here
    for (let round = 0; round < 4; round++) { const tall = Math.min(1, Math.max(0, this.depthAt(px, pz) * .65 / Math.max(this._high, .01))); let mx = 0, mz = 0; high = 0; for (let i = 0; i < COUNT; i++) { const v = w[i], K = this._speeds[i] ** 2 / G, a = v.z * tall, t = v.x * px + v.y * pz - v.w, sin = Math.sin(t) * a; high += a * Math.cos(t); mx -= v.x / K * steep * sin; mz -= v.y / K * steep * sin; if (speed && round === 3) { const q = this._speeds[i], c = q * a * Math.cos(t) * steep / K; speed.x += v.x * c; speed.z += v.y * c; speed.y += q * sin; } } if (round < 3) { px = x - mx; pz = z - mz; } }
    return level + high;
  }

  // -------------------------------------------------------------- what floats
  /**
   * An Object3D: it goes up and down and leans with the waves; x, z and rotation.y stay yours. draft: how deep it lies (m from the foot of its box); length, width: of the hull; lean: 0..1. lid: a mesh that closes the hull at the top edge: no water is seen inside.
   * A cannon-es body: it is pushed up by what of it is under water, so its mass decides; drag: how much the water holds it.
   */
  float(thing, options = {}) {
    if (thing?.isObject3D) {
      const o = known(options, {draft: null, length: null, width: null, lean: 1, lid: null}, 'float()'); if (this._floating.some(f => f.thing === thing)) fail('OCEAN_FLOAT', 'this floats already'); const before = [thing.position.clone(), thing.quaternion.clone()]; // its box as it stands without turning
      const box = new Box3(); { const {position, quaternion} = thing; position.set(0, 0, 0); quaternion.identity(); const parent = thing.parent; thing.parent = null; box.setFromObject(thing, true); thing.parent = parent; position.copy(before[0]); quaternion.copy(before[1]); thing.updateWorldMatrix(true, true); } if (box.isEmpty()) box.set(new Vector3(-.5, 0, -.5), new Vector3(.5, .5, .5));
      const wide = box.max.x - box.min.x, tall = box.max.y - box.min.y, long = box.max.z - box.min.z, draft = number(o.draft ?? Math.min(tall * .35, Math.min(wide, long) * .25), 'draft', 0), f = {thing, foot: box.min.y, draft, x: number(o.width ?? wide, 'width', .001) * .36, z: number(o.length ?? long, 'length', .001) * .36, mx: (box.min.x + box.max.x) / 2, mz: (box.min.z + box.max.z) / 2, lean: number(o.lean, 'lean', 0), y: null, vy: 0, a: 0, va: 0, b: 0, vb: 0, tilt: new Matrix4(), lid: o.lid};
      f.quick = Math.min(7, Math.sqrt(G / Math.max(draft + Math.min(wide, long) * .12, .05))); const own = thing.updateMatrix; Object.defineProperty(thing, 'updateMatrix', {configurable: true, writable: true, enumerable: false, value: f.hook = function () { own.call(this); this.matrix.multiply(f.tilt); }}); f.own = own;
      if (o.lid) { if (!o.lid.isMesh) fail('OCEAN_FLOAT', 'lid needs a Mesh'); o.lid.material = LID; o.lid.renderOrder = -2; o.lid.castShadow = false; o.lid.raycast = () => {}; } this._floating.push(f); this._ride(f, 0); return this;
    }
    if (typeof thing?.applyForce === 'function' && thing.position && Array.isArray(thing.shapes)) {
      const o = known(options, {drag: 1}, 'float() of a body'); if (this._floating.some(f => f.thing === thing)) fail('OCEAN_FLOAT', 'this floats already'); const f = {thing, body: true, drag: number(o.drag, 'drag', 0), world: null, step: null, parts: null}; this._floating.push(f); this._hang(f); return this;
    }
    return fail('OCEAN_FLOAT', 'float() needs an Object3D or a cannon-es Body with its shapes');
  }
  /** It does not float any more. */
  release(thing) { const i = this._floating.findIndex(f => f.thing === thing); if (i < 0) return this; const [f] = this._floating.splice(i, 1); if (f.body) f.world?.removeEventListener('preStep', f.step); else if (thing.updateMatrix === f.hook) { if (Object.getPrototypeOf(thing).updateMatrix === f.own) delete thing.updateMatrix; else thing.updateMatrix = f.own; } return this; }

  _ride(f, seconds) {
    const t = f.thing, parent = t.parent; t.updateWorldMatrix(true, false); _v.set(f.mx, 0, f.mz); // where it stands and looks to, without the leaning
    _m.compose(t.position, t.quaternion, _w.set(1, 1, 1)); if (parent) _m.premultiply(parent.matrixWorld); const e = _m.elements, X = _v.x, Z = _v.z, at = (x, z) => this.heightAt(e[0] * x + e[8] * z + e[12], e[2] * x + e[10] * z + e[14]), l = at(X - f.x, Z), r = at(X + f.x, Z), b = at(X, Z - f.z), a = at(X, Z + f.z), high = (l + r + a + b) / 4;
    if (!Number.isFinite(high)) return; const wantA = -Math.atan2(a - b, 2 * f.z) * f.lean, wantB = Math.atan2(r - l, 2 * f.x) * f.lean, want = high - f.foot - f.draft; if (f.y === null) { f.y = want; f.a = wantA; f.b = wantB; f.vy = f.va = f.vb = 0; }
    // A spring that does not swing over, exact for any step.
    const go = (at, v, to) => { const q = f.quick, x = at - to, k = (v + q * x) * seconds, d = Math.exp(-q * seconds); return [to + (x + k) * d, (v - q * k) * d]; }; [f.y, f.vy] = go(f.y, f.vy, want); [f.a, f.va] = go(f.a, f.va, wantA); [f.b, f.vb] = go(f.b, f.vb, wantB);
    if (parent) { _w.set(e[12], f.y, e[14]); parent.worldToLocal(_w); t.position.y = _w.y; } else t.position.y = f.y; const h = f.foot + f.draft; f.tilt.makeRotationX(f.a).multiply(_m.makeRotationZ(f.b)); _m.makeTranslation(f.mx, h, f.mz); f.tilt.premultiply(_m); f.tilt.multiply(_m.makeTranslation(-f.mx, -h, -f.mz)); // about the waterline
  }
  /** Each step of the physics, also when there are several in a frame. */
  _hang(f) { const world = f.thing.world ?? null; if (world === f.world) return; f.world?.removeEventListener('preStep', f.step); f.world = world; if (world) world.addEventListener('preStep', f.step = () => this._lift(f, world)); }
  _lift(f, world) {
    const b = f.thing; if (b.world !== world || !(b.mass > 0) || b.sleepState === 2) return; const p = f.parts ??= columns(b); const q = _q.set(b.quaternion.x, b.quaternion.y, b.quaternion.z, b.quaternion.w), c = b.position; if (c.y - p.reach > this.uniforms.level.value + this._most) return; // far above
    const thick = Math.min(1000, b.mass / (.22 * p.volume)), dt = world.dt > 0 ? world.dt : 1 / 60, g = Math.abs(world.gravity.y) || G; let wet = 0; // light things swim a fifth deep: a stiffer spring than that shakes
    for (const s of p.list) {
      _w.copy(s.at).applyQuaternion(q); const x = _w.x, y = _w.y, z = _w.z, water = this.heightAt(c.x + x, c.z + z, _v), deep = Math.min(1, Math.max(0, (water - (c.y + y - s.half)) / (2 * s.half))); if (!deep || water === -Infinity) continue; wet += deep * s.share;
      const w = b.angularVelocity, vx = b.velocity.x + w.y * z - w.z * y - _v.x, vy = b.velocity.y + w.z * x - w.x * z - _v.y, vz = b.velocity.z + w.x * y - w.y * x - _v.z, m = b.mass * s.share * deep, side = Math.min(.5 / dt, .9 * f.drag), up = Math.min(.5 / dt, 3.2 * f.drag);
      _F.set(-vx * m * side, thick * p.volume * s.share * deep * g - vy * m * up, -vz * m * side); _R.set(x, y - s.half + deep * s.half, z); b.applyForce(_F.clone(), _R.clone());
    }
    if (wet > 0) { const hold = Math.max(0, 1 - Math.min(.5, .8 * f.drag * wet * dt)), a = b.angularVelocity; a.set(a.x * hold, a.y * hold, a.z * hold); }
  }

  /** The time goes on, and what floats goes with it. */
  update(seconds) {
    this.time += number(seconds, 'update()', 0); this.uniforms.level.value = this.level; this._turn(); for (const f of this._floating) if (f.body) this._hang(f); else this._ride(f, seconds); return this;
  }
  /** With mirror: false: the sky and what is around are taken again for the reflection. */
  refresh() { this._made = false; return this; }
  raycast(ray, hits) { // the water at rest and then the wave there: good enough to click on
    const y = this.uniforms.level.value, r = ray.ray; if (Math.abs(r.direction.y) < 1e-6) return; let t = (y - r.origin.y) / r.direction.y; for (let i = 0; i < 4; i++) { r.at(t, _v); const h = this.heightAt(_v.x, _v.z); if (h === -Infinity) return; t = (h - r.origin.y) / r.direction.y; } if (t < ray.near || t > ray.far) return; hits.push({distance: t, point: r.at(t, new Vector3()), object: this});
  }

  // -------------------------------------------------------------- the pictures it needs, just before it is drawn
  onBeforeRender(renderer, scene, camera) {
    const m = this.material.uniforms, target = renderer.getRenderTarget(), w = target ? target.width : Math.floor(renderer.getDrawingBufferSize(_size).x), h = target ? target.height : Math.floor(_size.y), at = _at.setFromMatrixPosition(camera.matrixWorld); m.level.value = this.matrixWorld.elements[13];
    const top = this.heightAt(at.x, at.z); this.under = at.y < top; const dips = at.y < top + camera.near * 2 + .05 && at.y > (this._size ? this.level - 1e3 : -Infinity), reflects = this.mirror && !this.under && at.y > m.level.value; this._dips = dips ? camera : null; m.start.value = Math.max(.35, Math.abs(at.y - m.level.value) * .12) * .06; m.reach.value = camera.far * .97; m.mirror.value = this.mirror;
    const auto = renderer.shadowMap.autoUpdate, xr = renderer.xr.enabled, visible = this.visible; renderer.shadowMap.autoUpdate = false; renderer.xr.enabled = false; this.visible = false; const others = this._others; others.length = 0; scene.traverseVisible(o => { if (o.isOcean) others.push(o); }); for (const o of others) o.visible = false; // one water is not seen in the mirror of another
    try { this._depth(renderer, scene, camera, w, h, dips); if (reflects) this._reflect(renderer, scene, camera, w, h); else if (!this.mirror && !this._made) this._sky(renderer, scene, camera); }
    finally { renderer.shadowMap.autoUpdate = auto; renderer.xr.enabled = xr; this.visible = visible; for (const o of others) o.visible = true; others.length = 0; renderer.setRenderTarget(target); if (camera.viewport) renderer.state.viewport(camera.viewport); }
    behind(renderer, m, 1, true); this.material.uniformsNeedUpdate = true;
  }
  /** Only the depth of what is under water (all of it, when the camera is). */
  _depth(renderer, scene, camera, w, h, all) {
    let d = this._deep; if (!d || d.width !== w || d.height !== h) { d?.dispose(); d?.depthTexture.dispose(); d = this._deep = new WebGLRenderTarget(w, h, {depthTexture: new DepthTexture(w, h, UnsignedIntType), minFilter: NearestFilter, magFilter: NearestFilter, generateMipmaps: false}); } this.uniforms.below.value = d.depthTexture; const log = renderer.capabilities.logarithmicDepthBuffer; this.uniforms.clip.value.set(camera.isPerspectiveCamera ? camera.near : -camera.near, camera.far, log ? Math.log2(camera.far + 1) : 0);
    const top = this.uniforms.level.value + this._most + .3, hidden = this._hidden, shaped = []; hidden.length = 0;
    scene.traverseVisible(o => {
      if (!o.isMesh && !o.isPoints && !o.isLine && !o.isSprite) return; let out = o.userData.ownShape === true || !o.isMesh || o.material === LID || (Array.isArray(o.material) ? o.material.every(clear) : clear(o.material));
      if (!out && !all && !o.isSkinnedMesh && !o.isInstancedMesh && !o.isBatchedMesh && o.geometry?.attributes.position) { if (!o.geometry.boundingSphere) o.geometry.computeBoundingSphere(); _sphere.copy(o.geometry.boundingSphere).applyMatrix4(o.matrixWorld); out = _sphere.center.y - _sphere.radius > top; } if (out) { if (o.userData.ownShape && o.customDepthMaterial) shaped.push(o, o.material, o.layers.mask); hidden.push(o, o.layers.mask); o.layers.mask = 0; }
    });
    const before = scene.background, over = scene.overrideMaterial, matrix = scene.matrixWorldAutoUpdate, clip = renderer.autoClear; scene.background = null; scene.overrideMaterial = ONLY_DEPTH; scene.matrixWorldAutoUpdate = false; renderer.autoClear = true;
    try { renderer.setRenderTarget(d); renderer.state.buffers.depth.setMask(true); renderer.render(scene, camera);
      if (shaped.length) { scene.traverseVisible(o => { if (o.layers.mask) { hidden.push(o, o.layers.mask); o.layers.mask = 0; } }); scene.overrideMaterial = null; renderer.autoClear = false; for (let i = 0; i < shaped.length; i += 3) { shaped[i].material = shaped[i].customDepthMaterial; shaped[i].layers.mask = shaped[i + 2]; } try { renderer.render(scene, camera); } finally { for (let i = 0; i < shaped.length; i += 3) shaped[i].material = shaped[i + 1]; } } // a Terrain: its points follow its own shader
    } finally { scene.background = before; scene.overrideMaterial = over; scene.matrixWorldAutoUpdate = matrix; renderer.autoClear = clip; for (let i = hidden.length - 2; i >= 0; i -= 2) hidden[i].layers.mask = hidden[i + 1]; hidden.length = 0; }
  }
  /** The scene as seen from under the water's level, upside down (as three.js's Reflector). */
  _reflect(renderer, scene, camera, w, h) {
    const W = Math.max(1, w >> 1), H = Math.max(1, h >> 1); let r = this._glass; if (!r || r.width !== W || r.height !== H) { r?.dispose(); r = this._glass = new WebGLRenderTarget(W, H, {type: HalfFloatType}); } this.material.uniforms.reflection.value = r.texture;
    const c = this._eye ??= new PerspectiveCamera(), y = this.uniforms.level.value, e = camera.matrixWorld.elements, flip = v => v.set(v.x, -v.y, v.z); c.matrixAutoUpdate = true; c.position.set(e[12], 2 * y - e[13], e[14]); const look = flip(_v.set(-e[8], -e[9], -e[10])).clone().normalize().add(c.position); c.up.set(-e[4], e[5], -e[6]); c.lookAt(look); c.near = camera.near; c.far = camera.far; c.layers.mask = camera.layers.mask; c.updateMatrixWorld(); c.projectionMatrix.copy(camera.projectionMatrix);
    this.material.uniforms.mirrored.value.set(.5, 0, 0, .5, 0, .5, 0, .5, 0, 0, .5, .5, 0, 0, 0, 1).multiply(c.projectionMatrix).multiply(c.matrixWorldInverse); _plane.setComponents(0, 1, 0, -(y - Math.min(.25, this._high * .3) - .02)).applyMatrix4(c.matrixWorldInverse); const p = c.projectionMatrix.elements, cut = _four.set(_plane.normal.x, _plane.normal.y, _plane.normal.z, _plane.constant);
    if (camera.isPerspectiveCamera) { const qx = (Math.sign(cut.x) + p[8]) / p[0], qy = (Math.sign(cut.y) + p[9]) / p[5], qw = (1 + p[10]) / p[14]; cut.multiplyScalar(2 / (cut.x * qx + cut.y * qy - cut.z + cut.w * qw)); p[2] = cut.x; p[6] = cut.y; p[10] = cut.z + 1; p[14] = cut.w; } c.projectionMatrixInverse.copy(c.projectionMatrix).invert();
    const matrix = scene.matrixWorldAutoUpdate; scene.matrixWorldAutoUpdate = false; try { renderer.setRenderTarget(r); renderer.state.buffers.depth.setMask(true); if (!renderer.autoClear) renderer.clear(); renderer.render(scene, c); } finally { scene.matrixWorldAutoUpdate = matrix; }
  }
  _sky(renderer, scene, camera) { const s = this._cube ??= new CubeCamera(.5, camera.far, new WebGLCubeRenderTarget(256, {type: HalfFloatType, generateMipmaps: true, minFilter: LinearMipmapLinearFilter})); s.position.setFromMatrixPosition(camera.matrixWorld); s.position.y = Math.max(s.position.y, this.uniforms.level.value + 2); s.updateMatrixWorld(); s.update(renderer, scene); this.material.uniforms.sky.value = s.renderTarget.texture; this._made = true; }
  dispose() { for (const f of [...this._floating]) this.release(f.thing); this._deep?.depthTexture.dispose(); this._deep?.dispose(); this._glass?.dispose(); this._cube?.renderTarget.dispose(); this.uniforms.ground.value?.dispose(); this.geometry.dispose(); this.material.dispose(); this._under.geometry.dispose(); this._under.material.dispose(); }
}
Ocean.prototype.isOcean = true; Ocean.prototype[Symbol.for('engine.part')] = true; // of a saved game only its place is a part
const clear = m => !m || m.transparent || m.visible === false || m.colorWrite === false, ONLY_DEPTH = new MeshBasicMaterial({color: _black, side: DoubleSide}), LID = new MeshBasicMaterial({colorWrite: false, transparent: true, side: DoubleSide}), _F = new Vector3(), _R = new Vector3();

// ---------------------------------------------------------------- shapes
/** Rings round the camera, wider and wider: position is (cos, radius, sin). */
function rings() {
  const around = 224, count = 150, at = new Float32Array((count + 1) * around * 3), index = new Uint32Array(count * around * 6); let o = 0, r = 0, wide = 1; for (let j = 0; j <= count; j++) { for (let i = 0; i < around; i++, o += 3) { const a = TURN * (i + (j % 2) / 2) / around; at[o] = Math.cos(a); at[o + 1] = j === count ? 1e7 : r; at[o + 2] = Math.sin(a); } r += wide; wide *= 1.055; }
  o = 0; for (let j = 0; j < count; j++) for (let i = 0; i < around; i++) { const n = (i + 1) % around, a = j * around + i, b = j * around + n, c = a + around, d = b + around; if (j % 2) { index.set([a, b, d, a, d, c], o); } else index.set([a, b, c, b, d, c], o); o += 6; } const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(at, 3)); g.setIndex(new BufferAttribute(index, 1)); g.boundingSphere = new Sphere(new Vector3(), Infinity); return g;
}
/** A flat piece: position.y is how far its points are apart. */
function sheet(w, d) {
  const step = Math.max(.12, Math.max(w, d) / 220), n = Math.max(1, Math.round(w / step)), m = Math.max(1, Math.round(d / step)), at = new Float32Array((n + 1) * (m + 1) * 3), index = new Uint32Array(n * m * 6); let o = 0; for (let j = 0; j <= m; j++) for (let i = 0; i <= n; i++, o += 3) { at[o] = (i / n - .5) * w; at[o + 1] = step; at[o + 2] = (j / m - .5) * d; }
  o = 0; for (let j = 0; j < m; j++) for (let i = 0; i < n; i++, o += 6) { const a = j * (n + 1) + i, c = a + n + 1; index.set([a, c, a + 1, a + 1, c, c + 1], o); } const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(at, 3)); g.setIndex(new BufferAttribute(index, 1)); g.boundingSphere = new Sphere(new Vector3(), Math.hypot(w, d) / 2 + 3); return g;
}
/** The triangles of a mesh from above into the grid: the highest one counts. */
function press(mesh, heights, n, box) {
  const g = mesh.geometry, at = g.attributes.position, count = (g.index ?? at).count, a = [new Vector3(), new Vector3(), new Vector3()], one = new Matrix4();
  for (let k = 0, many = mesh.isInstancedMesh ? mesh.count : 1; k < many; k++) { if (mesh.isInstancedMesh) { mesh.getMatrixAt(k, one); one.premultiply(mesh.matrixWorld); } else one.copy(mesh.matrixWorld);
    for (let t = 0; t + 2 < count; t += 3) {
      for (let c = 0; c < 3; c++) { const v = a[c].fromBufferAttribute(at, g.index ? g.index.getX(t + c) : t + c).applyMatrix4(one); v.x = (v.x - box[0]) / box[2] * n - .5; v.z = (v.z - box[1]) / box[3] * n - .5; }
      const [p, q, r] = a, area = (q.x - p.x) * (r.z - p.z) - (r.x - p.x) * (q.z - p.z); if (Math.abs(area) < 1e-12) continue; const x0 = Math.max(0, Math.ceil(Math.min(p.x, q.x, r.x) - 1e-6)), x1 = Math.min(n - 1, Math.floor(Math.max(p.x, q.x, r.x) + 1e-6)), z0 = Math.max(0, Math.ceil(Math.min(p.z, q.z, r.z) - 1e-6)), z1 = Math.min(n - 1, Math.floor(Math.max(p.z, q.z, r.z) + 1e-6));
      for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) { const u = ((x - p.x) * (r.z - p.z) - (r.x - p.x) * (z - p.z)) / area, v = ((q.x - p.x) * (z - p.z) - (x - p.x) * (q.z - p.z)) / area; if (u < -1e-6 || v < -1e-6 || u + v > 1 + 1e-6) continue; const y = p.y + u * (q.y - p.y) + v * (r.y - p.y), o = z * n + x; if (y > heights[o]) heights[o] = y; }
    } }
}
/** Cells no triangle covers take the lowest height there is: open water. */
function fill(heights, n) { let low = Infinity; for (const h of heights) if (h > -1e3 && h < low) low = h; if (low === Infinity) return; for (let i = 0; i < n * n; i++) if (heights[i] <= -1e3) heights[i] = low; }
/** A body as nine columns (its box, a third each way), each with its share. */
function columns(body) {
  const low = new Vector3(Infinity, Infinity, Infinity), high = low.clone().negate(), q = new Quaternion(), v = new Vector3(); let volume = 0;
  body.shapes.forEach((s, i) => {
    const o = body.shapeOffsets?.[i] ?? {x: 0, y: 0, z: 0}, r = body.shapeOrientations?.[i] ?? {x: 0, y: 0, z: 0, w: 1}; q.set(r.x, r.y, r.z, r.w); const take = (x, y, z) => { v.set(x, y, z).applyQuaternion(q); v.x += o.x; v.y += o.y; v.z += o.z; low.min(v); high.max(v); };
    if (s.halfExtents) { const h = s.halfExtents; for (let k = 0; k < 8; k++) take(k & 1 ? h.x : -h.x, k & 2 ? h.y : -h.y, k & 4 ? h.z : -h.z); volume += 8 * h.x * h.y * h.z; } else if (s.vertices?.length) { for (const p of s.vertices) take(p.x, p.y, p.z); const own = typeof s.volume === 'function' ? s.volume() : 0; volume += own > 0 && Number.isFinite(own) ? own : 0; }
    else { const R = s.radius ?? s.boundingSphereRadius ?? .5; low.min(v.set(o.x - R, o.y - R, o.z - R)); high.max(v.set(o.x + R, o.y + R, o.z + R)); volume += 4 / 3 * Math.PI * R ** 3; }
  });
  if (!(high.x > low.x)) fail('OCEAN_FLOAT', 'the body has no shapes yet: addShape() before float()'); const size = high.clone().sub(low); volume = Math.min(volume || Infinity, size.x * size.y * size.z); const list = []; for (let i = -1; i < 2; i++) for (let k = -1; k < 2; k++) list.push({at: new Vector3((low.x + high.x) / 2 + i * size.x / 3, (low.y + high.y) / 2, (low.z + high.z) / 2 + k * size.z / 3), half: size.y / 2, share: 1 / 9}); return {list, volume, reach: Math.max(low.length(), high.length())};
}
