// The sky of a day: the sun and the light it gives, blue, dusk, stars, moon, clouds, haze, rain, snow, wet ground.
//
//   import {Sky} from '../js/engine/sky.js';
//   const sky = new Sky({time: 8.5}); scene.add(sky);        // hours. It brings its own sun, light of the sky and fog: no other lights are needed outdoors
//   sky.time = 18.2;   new Sky({time: 6, day: 20})           // day: minutes a whole day lasts; 0: it stands still
//   sky.setWeather('rain', 30);                              // clear fair cloudy overcast rain storm snow fog, within 30 seconds
//   each frame, after the camera moved: sky.update(camera, seconds);
//
// One number for the time and one word for the weather change everything together. A Terrain in the scene becomes wet, white and windy by itself; other things: sky.soak(house).
// The colours follow from light scattered in air (a picture of 64 x 32 made here when the sun has moved). Plain three.js: the same in a browser. Docs: spec/js-sky-v1.md.
import {BackSide, Box3, BufferAttribute, Color, DataTexture, DataUtils, DirectionalLight, FogExp2, HalfFloatType, HemisphereLight, InstancedBufferAttribute, InstancedBufferGeometry, LinearFilter, Mesh, Object3D, PMREMGenerator, RGBAFormat, Scene, ShaderMaterial, Sphere, SphereGeometry, Vector3, Vector4} from 'three';
import {clamp, dice, grains, HEIGHTS, hooked, smooth, soaked} from './outdoor.js';
import {Clouds} from './clouds.js';
import {HAZE, hook, ROUND, roundOf, TURNS} from './haze.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least && v <= most ? v : fail('SKY_NUMBER', `${what} is ${v}; it is a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);
const known = (options, defaults, who) => { for (const k in options) if (!Object.hasOwn(defaults, k)) fail('SKY_SETTING', `${who} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`); return {...defaults, ...options}; };
const W = 64, H = 32, PI = Math.PI, _v = new Vector3(), _x = new Vector3(), _y = new Vector3(), _z = new Vector3(), _c = new Color();

// ---------------------------------------------------------------- light in the air (single scattering; lengths in km)
const EARTH = 6360, TOP = 6420, RED = [.0058, .0135, .0331], DUST = .004, OZONE = [.00065, .00188, .00008], TH = 32, TM = 128; let table = null;
/** How much sunlight comes through the air down to a height, for a sun at an angle: worked out once. */
function through() {
  if (table) return table; table = new Float32Array(TH * TM * 3);
  for (let j = 0; j < TH; j++) for (let i = 0; i < TM; i++) { const r = EARTH + (j / (TH - 1)) ** 2 * (TOP - EARTH), mu = -.35 + 1.35 * i / (TM - 1), b = r * mu, ground = mu < 0 && r * r * (1 - mu * mu) < EARTH * EARTH, far = -b + Math.sqrt(Math.max(0, b * b - r * r + TOP * TOP)), n = 40, d = far / n; let a = 0, m = 0, o = 0; for (let k = 0; k < n; k++) { const t = (k + .5) * d, h = Math.max(0, Math.sqrt(r * r + t * t + 2 * r * mu * t) - EARTH); a += Math.exp(-h / 8) * d; m += Math.exp(-h / 1.2) * d; o += Math.max(0, 1 - Math.abs(h - 25) / 15) * d; } for (let c = 0; c < 3; c++) table[(j * TM + i) * 3 + c] = ground ? 0 : Math.exp(-(RED[c] * a + DUST * 1.1 * m + OZONE[c] * o)); }
  return table;
}
const sunAt = (h, mu, out) => { const t = through(), y = Math.sqrt(clamp(h / (TOP - EARTH), 0, 1)) * (TH - 1), x = clamp((mu + .35) / 1.35, 0, 1) * (TM - 1), j = Math.min(TH - 2, Math.floor(y)), i = Math.min(TM - 2, Math.floor(x)), v = y - j, u = x - i; for (let c = 0; c < 3; c++) { const a = (j * TM + i) * 3 + c; out[c] = (t[a] * (1 - u) + t[a + 3] * u) * (1 - v) + (t[a + TM * 3] * (1 - u) + t[a + TM * 3 + 3] * u) * v; } return out; };
const _s = [0, 0, 0];
/** Light from a direction of the clear sky for a sun of strength 1: up = sine of the height, turn = cosine of the angle between both on the horizon, s = sine of the sun's height. */
function scattered(up, turn, s, out) {
  const r0 = EARTH + .3, b = r0 * up, far = -b + Math.sqrt(b * b - r0 * r0 + TOP * TOP), n = 14, cosine = up * s + Math.sqrt(1 - up * up) * Math.sqrt(1 - s * s) * turn, pr = 3 / (16 * PI) * (1 + cosine * cosine), g = .76, pm = 3 / (8 * PI) * (1 - g * g) * (1 + cosine * cosine) / ((2 + g * g) * (1 + g * g - 2 * g * cosine) ** 1.5); let od = 0, om = 0, oo = 0, before = 0; out[0] = out[1] = out[2] = 0;
  for (let k = 0; k < n; k++) { const next = far * ((k + 1) / n) ** 2, d = next - before, t = before + d / 2; before = next; const r = Math.sqrt(r0 * r0 + t * t + 2 * b * t), h = Math.max(0, r - EARTH), a = Math.exp(-h / 8), m = Math.exp(-h / 1.2), o = Math.max(0, 1 - Math.abs(h - 25) / 15), mu = (r0 * s + t * cosine) / r; sunAt(h, mu, _s); for (let c = 0; c < 3; c++) { const lost = Math.exp(-(RED[c] * (od + a * d / 2) + DUST * 1.1 * (om + m * d / 2) + OZONE[c] * (oo + o * d / 2))); out[c] += lost * d * (_s[c] * (RED[c] * a * pr + DUST * m * pm) + (.012 * RED[c] / RED[2] + .022) * RED[c] * a * smooth(-.16, .25, s) * 2.2); } od += a * d; om += m * d; oo += o * d; }
  return out; // the last term: light scattered more than once
}

// ---------------------------------------------------------------- what is seen
const AIR = `
uniform sampler2D air; uniform vec3 sunward; uniform float gain;
vec3 airAt(vec3 d) { vec2 a = normalize(d.xz + 1e-5), s = normalize(sunward.xz + 1e-5); float t = acos(clamp(dot(a, s), -1., 1.)) / 3.14159265; return texture2D(air, vec2(t * ${((W - 1) / W).toFixed(6)} + ${(.5 / W).toFixed(6)}, sqrt(clamp(d.y, 0., 1.)) * ${((H - 1) / H).toFixed(6)} + ${(.5 / H).toFixed(6)})).rgb * gain; }`;
const DOME_V = 'varying vec3 vWay; void main() { vWay = position; vec4 p = projectionMatrix * vec4(mat3(viewMatrix) * position, 1.); gl_Position = vec4(p.xy, p.w * .9999999, p.w); }';
const DOME = `
#include <common>
#include <logdepthbuf_pars_fragment>
varying vec3 vWay; ${AIR} uniform sampler2D grains; uniform vec3 moonward, sunlight, moonlight, haze, base; uniform vec4 sky; // sky: clouds 0..1, night 0..1, how thick the haze is, the flash of lightning
uniform vec4 drift; uniform float turned, phase, grey, sunny; uniform mat3 stars;
#ifdef VOLUMETRIC
uniform sampler2D cloudFar; uniform vec4 cloudView; uniform bool solid;
#endif
#ifdef HAZE_ROUND
${HAZE}
#endif
float hash(vec3 p) { p = fract(p * .3183099 + vec3(.1, .2, .3)); p *= 17.; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float cloudAt(vec2 p) { float a = texture2D(grains, p * .013 + drift.xy).x, b = texture2D(grains, p * .041 + drift.xy * 2.1 + .3).x, c = texture2D(grains, p * .13 + drift.zw + .7).x, d = texture2D(grains, p * .37 + drift.zw * 1.7).y; return a * .52 + b * .27 + c * .14 + d * .07; }
vec3 starsAt(vec3 d) { d = stars * d; vec3 q = d * 90., c = floor(q), f = fract(q) - .5; float h = hash(c), k = step(.965, h); vec3 o = (vec3(hash(c + 1.7), hash(c + 5.3), hash(c + 9.1)) - .5) * .6; float bright = pow(hash(c + 3.3), 5.) * 1.6 + .12, r = length(f - o), w = max(.05, length(fwidth(q)) * .75); float band = exp(-pow(dot(d, normalize(vec3(.4, .7, -.55))) * 3.2, 2.)); return vec3(k * bright * smoothstep(w, 0., r)) * mix(vec3(1., .85, .7), vec3(.75, .87, 1.), hash(c + 7.7)) + band * vec3(.011, .012, .017) * (.5 + texture2D(grains, d.xz * 1.7 + d.y).x); }
void main() {
  #include <logdepthbuf_fragment>
  vec3 d = normalize(vWay); float up = d.y, s = dot(d, sunward), m = dot(d, moonward); vec3 c = airAt(d) + base * (1. + .8 * (1. - clamp(up, 0., 1.)));
  if (sky.y > .001) { c += starsAt(d) * sky.y * smoothstep(-.02, .2, up) * (1. - smoothstep(.99985, .9999, m));
    if (m > .9996) { vec3 mx = normalize(cross(moonward, vec3(.1, 1., .05))), my = cross(mx, moonward); vec2 q = vec2(dot(d, mx), dot(d, my)) / .0145; float r2 = dot(q, q); if (r2 < 1.) { vec3 n = vec3(q, sqrt(1. - r2)); float a = phase * 6.2832, lit = smoothstep(-.05, .15, dot(n, vec3(sin(a), 0., -cos(a)))); c = mix(c, vec3(.9, .92, 1.) * (.55 + .7 * texture2D(grains, q * .16 + .3).x) * 1.5 * lit + c * .6, smoothstep(1., .93, r2) * sky.y); } }
    c += moonlight * .035 * pow(max(m, 0.), 350.) * sky.y; }
  c += sunlight * sunny * (smoothstep(.99988, .99993, s) * 26. + pow(max(s, 0.), 1800.) * 1.4) * smoothstep(-.012, .004, up);
  float over = sky.x;
#ifdef VOLUMETRIC
  if (solid) over = 0.;
#endif
  vec3 dull = haze * mix(.72, 1.05, clamp(up, 0., 1.)) * mix(1., .62, grey); c = mix(c, dull, smoothstep(.75, 1., over) * .96);
  if (over > .01 && up > .0) { vec2 p = d.xz / (up + .09) * 9.; float edge = mix(.72, .3, over), k = cloudAt(p), thick = smoothstep(edge, edge + .2, k); if (thick > .001) {
    vec2 to = normalize(sunward.xz + 1e-4) * .9; float shade = clamp((cloudAt(p + to) - edge) * 3.2, 0., 1.) * .75 + thick * .25, near = pow(max(s, 0.), 6.); vec3 light = sunlight * mix(1., .3, smoothstep(.7, 1., over)) * (.24 + .5 * near * (1. - thick * .75)) + moonlight * .1 + haze * .62, dark = haze * mix(.66, .42, grey) + sunlight * .035; vec3 cloud = mix(light, dark, shade * mix(.8, 1., grey)); c = mix(c, cloud, thick * smoothstep(.0, .16, up) * .96); } }
  vec3 ahead = haze;
#ifdef HAZE_ROUND
  ahead = hazeToward(d, haze);
#endif
  c = mix(c, ahead, clamp(exp(-max(up, 0.) * mix(22., 1.2, sky.z)) + sky.z * sky.z * .9, 0., 1.)); if (up < 0.) c = ahead;
#ifdef VOLUMETRIC
  if (solid) { vec4 k = texture2D(cloudFar, (gl_FragCoord.xy - cloudView.xy) * cloudView.zw); c = c * k.a + k.rgb; }
#endif
  c += sky.w * vec3(.7, .8, 1.) * (.35 + .5 * over); gl_FragColor = vec4(c, 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;
const FALL_V = snow => `
#include <common>
#include <logdepthbuf_pars_vertex>
attribute vec4 seed; uniform vec4 fall; uniform vec3 blown, room; uniform vec4 roofs[16]; uniform float roofTops[16]; varying vec3 vDrop; // fall: seconds, how many (0..1), size, speed
void main() {
  vec3 p = seed.xyz * room, v = vec3(blown.x, -fall.w * (.8 + .4 * seed.w), blown.z); p += v * fall.x; ${snow ? 'p.xz += vec2(sin(fall.x * (.8 + seed.w) + seed.x * 40.), cos(fall.x * (.7 + seed.y) + seed.z * 40.)) * .35;' : ''}
  vec3 middle = cameraPosition, low = middle - room * .5; p = low + mod(p - low, room); vec3 to = p - cameraPosition; float far = length(to), here = step(seed.w * .999, fall.y);
  for (int i = 0; i < 16; i++) if (all(greaterThan(p.xz, roofs[i].xy)) && all(lessThan(p.xz, roofs[i].zw)) && p.y < roofTops[i]) here = 0.;
  ${snow ? 'vec3 right = vec3(viewMatrix[0].x, viewMatrix[1].x, viewMatrix[2].x), top = vec3(viewMatrix[0].y, viewMatrix[1].y, viewMatrix[2].y); vec3 at = p + (right * position.x + top * position.y) * fall.z * (.6 + .8 * seed.w) * here;' : 'vec3 along = normalize(v), side = normalize(cross(to, along)); vec3 at = p + (side * position.x * fall.z * (1. + far * .06) + along * position.y * length(v) * .028) * here;'}
  vDrop = vec3(position.xy, (1. - smoothstep(room.x * .32, room.x * .5, far)) * smoothstep(.25, 1.2, far)); vec4 mvPosition = viewMatrix * vec4(at, 1.); gl_Position = projectionMatrix * mvPosition;
  #include <logdepthbuf_vertex>
}`;
const FALL_F = snow => `
#include <common>
#include <logdepthbuf_pars_fragment>
varying vec3 vDrop; uniform vec3 color;
void main() {
  #include <logdepthbuf_fragment>
  float a = ${snow ? 'smoothstep(1., .35, length(vDrop.xy)) * .85' : '(1. - vDrop.x * vDrop.x) * (1. - vDrop.y * vDrop.y) * .5'} * vDrop.z; if (a < .004) discard; gl_FragColor = vec4(color, a);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;
const SPLASH_V = `
#include <common>
#include <logdepthbuf_pars_vertex>
${HEIGHTS}
attribute vec4 seed; uniform vec4 fall; uniform vec3 room, origin; uniform float level; uniform bool landed; uniform vec4 roofs[16]; uniform float roofTops[16]; varying vec3 vDrop;
void main() { float t = fall.x * 2.6 + seed.w * 7., n = floor(t), age = fract(t); vec2 q = fract(seed.xz + n * vec2(.6180, .7549)) * room.xz, low = cameraPosition.xz - room.xz * .5; q = low + mod(q - low, room.xz); float y = landed ? heightAt(q - origin.xz) + origin.y : level, here = step(seed.w * .999, fall.y);
  for (int i = 0; i < 16; i++) if (all(greaterThan(q, roofs[i].xy)) && all(lessThan(q, roofs[i].zw)) && y < roofTops[i]) here = 0.;
  float r = (.015 + .06 * age) * here; vec3 right = vec3(viewMatrix[0].x, 0., viewMatrix[2].x), at = vec3(q.x, y + .015 + position.y * .05 * sin(age * 3.1416) * here + .02, q.y) + right * position.x * r; vDrop = vec3(position.xy, (1. - age) * (1. - smoothstep(room.x * .2, room.x * .5, distance(at, cameraPosition)))); vec4 mvPosition = viewMatrix * vec4(at, 1.); gl_Position = projectionMatrix * mvPosition;
  #include <logdepthbuf_vertex>
}`;

/** Weather by name. clouds, rain, snow, fog, mist (lies in the valleys; volumetric) 0..1; wind metres a second; lightning: strokes a minute. */
export const weathers = {
  clear: {clouds: .12, rain: 0, snow: 0, fog: 0, mist: 0, wind: 2, lightning: 0}, fair: {clouds: .42, rain: 0, snow: 0, fog: 0, mist: 0, wind: 3, lightning: 0}, cloudy: {clouds: .68, rain: 0, snow: 0, fog: .04, mist: 0, wind: 4, lightning: 0}, overcast: {clouds: 1, rain: 0, snow: 0, fog: .08, mist: 0, wind: 4, lightning: 0},
  rain: {clouds: 1, rain: .55, snow: 0, fog: .16, mist: 0, wind: 5, lightning: 0}, storm: {clouds: 1, rain: 1, snow: 0, fog: .22, mist: 0, wind: 11, lightning: 7}, snow: {clouds: 1, rain: 0, snow: .7, fog: .2, mist: 0, wind: 2.5, lightning: 0}, fog: {clouds: .8, rain: 0, snow: 0, fog: 1, mist: 0, wind: .8, lightning: 0},
  mist: {clouds: .3, rain: 0, snow: 0, fog: 0, mist: .7, wind: .8, lightning: 0},
};
const _g = new Color();
const SKY = {time: 10, day: 0, latitude: 35, season: 172, north: 0, weather: 'clear', windTo: [1, .35], shadow: 90, shadowMap: 2048, sun: 4.2, moon: .5, haze: .35, hazeSun: 0, adapt: .55, fog: true, wet: 0, snowed: 0, seed: 1, volumetric: false, cloudBase: 900, cloudHeight: 900, beams: 1, cloudSteps: 48, cloudSize: .5, mistTop: null, mistSoft: null};
export class Sky extends Object3D {
  /**
   * time: hours 0..24, 12 is noon; day: minutes for 24 hours, 0 stands still; latitude degrees; season: day of the year (172 midsummer, 355 midwinter in the north); north: degrees the north is turned from -z.
   * volumetric: clouds with a body, mist in valleys, shadows of clouds (clouds.js). Then cloudBase and cloudHeight in metres, beams: how much the air shows sunlight that falls through gaps, 0 none; cloudSteps and cloudSize (of the picture, 0..1): quality; mistTop: how high the mist lies (null: by the Terrain), mistSoft: metres over which it ends.
   * weather: a name of `weathers` or its numbers; windTo [x, z]; shadow: metres round the camera that have shadows, 0 none; sun: strength of the sunlight; moon: 0 new, .5 full, 1 new; haze 0..1: how soon far things become pale; hazeSun 0..1: how much the haze has the colour of the sky behind it, red towards the evening sun, instead of one colour for the whole picture; adapt 0..1: how much the eye gets used to the dark (0: a night as dark as it is beside a day); fog: whether it sets scene.fog; wet, snowed 0..1: how the ground is at first.
   */
  constructor(options = {}) {
    super(); this.type = 'Sky'; this.name = 'sky'; const o = this.settings = known(options, SKY, 'Sky'); for (const [k, a, b] of [['day', 0], ['latitude', -90, 90], ['season', 0, 366], ['north'], ['shadow', 0], ['shadowMap', 64, 8192], ['sun', 0], ['moon', 0, 1], ['haze', 0, 1], ['hazeSun', 0, 1], ['adapt', 0, 1], ['wet', 0, 1], ['snowed', 0, 1], ['cloudBase'], ['cloudHeight', 50, 10000], ['beams', 0, 4], ['cloudSteps', 8, 256], ['cloudSize', .1, 1]]) number(o[k], k, a, b); this.time = o.time; this.userData.solid = this.userData.navigation = this.userData.sight = false;
    this.weather = {...this._weather(o.weather)}; this._from = {...this.weather}; this._to = {...this.weather}; this._change = 1; this._span = 0; this.wet = Math.max(o.wet, this.weather.rain > .1 ? .8 : 0); this.snowed = Math.max(o.snowed, this.weather.snow > .1 ? .6 : 0); this.seconds = 0; this.drift = new Vector4(.13, .37, .61, .05); this._random = dice(o.seed * 17 + 1); this._next = 2; this._flash = 0; this._strokes = []; this._soaked = {wet: {value: 0}, snowed: {value: 0}, skylight: {value: new Color()}}; this.lands = []; this._looked = 0; this._made = new Float32Array(4).fill(NaN);
    this.sunward = new Vector3(0, 1, 0); this.moonward = new Vector3(0, -1, 0); this._half = new Uint16Array(W * H * 4); this._light = new Float32Array(W * H * 3); const air = new DataTexture(this._half, W, H, RGBAFormat, HalfFloatType); air.magFilter = air.minFilter = LinearFilter; const color = () => ({value: new Color()});
    const u = this.uniforms = {air: {value: air}, sunward: {value: this.sunward}, moonward: {value: this.moonward}, sunlight: color(), moonlight: color(), haze: color(), base: color(), sky: {value: new Vector4()}, drift: {value: this.drift}, turned: {value: 0}, phase: {value: o.moon}, grey: {value: 0}, sunny: {value: 1}, gain: {value: 1}, stars: {value: null}, grains: {value: grains()}};
    this._turn = new Object3D(); u.stars.value = this._turn.normalMatrix; this.dome = new Mesh(new SphereGeometry(1, 48, 24), new ShaderMaterial({vertexShader: DOME_V, fragmentShader: DOME, uniforms: u, side: BackSide, depthWrite: false, transparent: true, fog: false})); this.dome.frustumCulled = false; this.dome.renderOrder = -1000; this.dome.raycast = () => {}; this.dome.name = 'dome'; this.add(this.dome);
    this.light = new DirectionalLight(0xffffff, 1); this.light.name = 'sun or moon'; this.ambient = new HemisphereLight(0xffffff, 0x888888, 1); this.add(this.light, this.light.target, this.ambient); if (o.shadow) { const s = this.light.shadow; this.light.castShadow = true; s.mapSize.set(o.shadowMap, o.shadowMap); s.bias = -.0004; s.normalBias = o.shadow / o.shadowMap * 1.2; Object.assign(s.camera, {left: -o.shadow, right: o.shadow, top: o.shadow, bottom: -o.shadow, near: 1, far: 800}); s.camera.updateProjectionMatrix(); }
    this.fog = new FogExp2(0xffffff, 0); if (o.hazeSun) { hook(); const m = this.dome.material; m.defines = {...m.defines, HAZE_ROUND: ''}; u.hazeRound = {value: ROUND}; } this.mistTop = o.mistTop ?? 8; o.mistSoft ??= 10; if (o.volumetric) { this.clouds = new Clouds(o); const m = this.dome.material; m.defines = {...m.defines, VOLUMETRIC: ''}; Object.assign(u, {cloudFar: this.clouds.far, cloudView: this.clouds.size, solid: {value: true}}); this.add(this.clouds.first, this.clouds.last); } this._roofs = {roofs: {value: Array.from({length: 16}, () => new Vector4(1, 1, 0, 0))}, roofTops: {value: new Float32Array(16)}}; this._shelters = []; this._falls = []; this._apply();
  }
  get isSky() { return true; }
  /** Hours, 0..24. */
  get time() { return this._time; }
  set time(v) { number(v, 'time'); this._time = (v % 24 + 24) % 24; }
  /** Whether the sun is up. */
  get daylight() { return this.sunward.y > 0; }
  _weather(w) { if (typeof w === 'string') return weathers[w] ?? fail('SKY_WEATHER', `there is no weather '${w}'. There are ${Object.keys(weathers).join(', ')}, or its numbers {${Object.keys(weathers.clear).join(', ')}}`); const o = known(w ?? {}, this.weather ?? weathers.clear, 'weather'); for (const k of ['clouds', 'rain', 'snow', 'fog', 'mist']) number(o[k], k, 0, 1); number(o.wind, 'wind', 0, 60); number(o.lightning, 'lightning', 0); return o; }
  /** Another weather, by name or as numbers ({rain: .2} keeps the others), reached within `seconds`. */
  setWeather(weather, seconds = 0) { const to = this._weather(weather); number(seconds, 'seconds', 0); this._from = {...this.weather}; this._to = {...to}; this._change = seconds ? 0 : 1; this._span = seconds; if (!seconds) this.weather = {...to}; return this; }
  /** Rain and snow do not fall in here: houses, a bridge (their boxes, at most 16 in all). Again when they have moved. */
  setShelter(...objects) { this._shelters = objects.flat(); if (this._shelters.some(o => !o?.isObject3D)) fail('SKY_OBJECT', 'setShelter: Object3Ds'); if (this._shelters.length > 16) fail('SKY_OBJECT', 'setShelter: at most 16 objects'); this._roofs.roofs.value.forEach((r, i) => { const s = this._shelters[i]; if (!s) { r.set(1, 1, 0, 0); return; } const b = boxOf(s); r.set(b.min.x, b.min.z, b.max.x, b.max.z); this._roofs.roofTops.value[i] = b.max.y; }); return this; }
  /** These become dark and shining in the rain and white in the snow, as a Terrain does by itself. Their materials are MeshStandardMaterials. */
  soak(...objects) { for (const r of objects.flat()) { if (!r?.isObject3D) fail('SKY_OBJECT', 'soak: Object3Ds'); r.traverse(o => { for (const m of [o.material].flat()) if (m?.isMeshStandardMaterial && !SOAKED.has(m)) { SOAKED.add(m); const own = Object.hasOwn(m, 'onBeforeCompile') ? m.onBeforeCompile : null, key = m.customProgramCacheKey(); hooked(m, s => soaked(s, this._soaked, m.alphaTest > 0), (m.alphaTest > 0 ? 'engine-soaked-leaves-' : 'engine-soaked-') + key, own); m.needsUpdate = true; } }); } return this; }
  _sun() {
    const o = this.settings, lat = o.latitude * PI / 180, tilt = .409 * Math.sin(2 * PI * (o.season - 80) / 365), at = (hours, d, to) => { const h = (hours - 12) * PI / 12, up = Math.sin(lat) * Math.sin(d) + Math.cos(lat) * Math.cos(d) * Math.cos(h), east = -Math.cos(d) * Math.sin(h), north = Math.cos(lat) * Math.sin(d) - Math.sin(lat) * Math.cos(d) * Math.cos(h), a = o.north * PI / 180; return to.set(east * Math.cos(a) + north * Math.sin(a), up, -north * Math.cos(a) + east * Math.sin(a)).normalize(); };
    at(this._time, tilt, this.sunward); at(this._time - o.moon * 24, tilt * (o.moon > .25 && o.moon < .75 ? -.8 : .5), this.moonward); this._turn.rotation.set(lat - PI / 2, 0, 0, 'YXZ'); this._turn.rotation.y = this._time / 12 * PI; this._turn.updateMatrix(); this.uniforms.stars.value.setFromMatrix4(this._turn.matrix);
  }
  _air() { const s = this.sunward.y; if (Math.abs(s - this._made[0]) < .0012) return; this._made[0] = s; const out = [0, 0, 0], h = this._half, l = this._light, strong = this.settings.sun; for (let j = 0; j < H; j++) for (let i = 0; i < W; i++) { scattered(Math.max(.002, (j / (H - 1)) ** 2), Math.cos(i / (W - 1) * PI), s, out); const k = j * W + i; for (let c = 0; c < 3; c++) h[k * 4 + c] = DataUtils.toHalfFloat(l[k * 3 + c] = out[c] * strong); h[k * 4 + 3] = 15360; } this.uniforms.air.value.needsUpdate = true; }
  /** Colour of the clear sky in a direction, as the dome has it. */
  _seen(up, turn, to) { const x = Math.acos(clamp(turn, -1, 1)) / PI * (W - 1), y = Math.sqrt(clamp(up, 0, 1)) * (H - 1), i = Math.min(W - 2, Math.floor(x)), j = Math.min(H - 2, Math.floor(y)), u = x - i, v = y - j, l = this._light, k = (j * W + i) * 3, f = c => (l[k + c] * (1 - u) + l[k + 3 + c] * u) * (1 - v) + (l[k + W * 3 + c] * (1 - u) + l[k + W * 3 + 3 + c] * u) * v; return to.setRGB(f(0), f(1), f(2)); }
  _apply(camera = null) {
    this._sun(); this._air(); const u = this.uniforms, solid = !!this.clouds, w = solid ? this.weather : {...this.weather, fog: Math.max(this.weather.fog, this.weather.mist * .4)}, s = this.sunward.y, o = this.settings, night = 1 - smooth(-.18, .02, s), grey = Math.max(w.rain, w.snow * .35, w.lightning ? .8 : 0), cover = solid ? smooth(.3, 1.05, w.clouds) : smooth(.55, 1, w.clouds), sunny = solid ? 1 : 1 - .985 * cover ** 1.5;
    sunAt(.3, Math.max(s, -.1), _s); const down = smooth(-.03, .02, s); u.sunlight.value.setRGB(_s[0] * o.sun * down, _s[1] * o.sun * down, _s[2] * o.sun * down); const full = 1 - Math.abs(o.moon - .5) * 2, moon = smooth(-.02, .12, this.moonward.y) * night * (.06 + .94 * full); u.moonlight.value.setRGB(.42, .56, 1).multiplyScalar(.42 * moon); u.base.value.setRGB(.0016, .0028, .0068).multiplyScalar(.6 + 1.6 * moon).multiplyScalar(night);
    // light from the whole sky, and its colour at the horizon where the camera looks
    let r = 0, g = 0, b = 0, n = 0; for (let j = 1; j < H; j += 3) for (let i = 1; i < W; i += 5) { const up = (j / (H - 1)) ** 2, part = 2 * j / (H - 1) * up, k = (j * W + i) * 3; r += this._light[k] * part; g += this._light[k + 1] * part; b += this._light[k + 2] * part; n += part; } const sky = _c.setRGB(r / n, g / n, b / n).add(u.base.value), lum = sky.r * .3 + sky.g * .55 + sky.b * .15, sunE = u.sunlight.value, dullness = (lum + (sunE.r + sunE.g + sunE.b) / 3 * Math.max(0, s) * .3 / PI) * (1 - .45 * grey); this.ambient.color.copy(sky).lerp(new Color(dullness * .93, dullness, dullness * 1.09), cover).lerp(_g.setScalar(lum), .4 * (1 - cover)) /* what comes back from the ground and from haze is not blue */.multiplyScalar(PI * 1.5); this.ambient.intensity = 1; /* 1.5: light that comes back from everything around */ const fall = Math.max(0, s) * (solid ? 1 - .85 * w.clouds ** 2 : sunny);
    this.ambient.groundColor.setRGB((sunE.r * fall + this.ambient.color.r) * .19, (sunE.g * fall + this.ambient.color.g) * .19, (sunE.b * fall + this.ambient.color.b) * .15).lerp(new Color(1, 1, 1).multiplyScalar((sunE.g * fall + this.ambient.color.g) * .6), this.snowed * .8);
    let turn = 0; if (camera) { camera.getWorldDirection(_v); const a = Math.hypot(_v.x, _v.z) || 1, c = Math.hypot(this.sunward.x, this.sunward.z) || 1; turn = (_v.x * this.sunward.x + _v.z * this.sunward.z) / a / c; } const haze = this._seen(.03, turn, u.haze.value); const pale = new Color(dullness * .95, dullness, dullness * 1.06).multiplyScalar(1.05), paled = Math.max(cover, w.fog * .8) * .96, over = c => c.add(_c.copy(u.base.value).multiplyScalar(1.8)).lerp(pale, paled); over(haze); const round = o.hazeSun ? TURNS.map(t => over(this._seen(.03, t, new Color()))) : [];
    // the eye gets used to the dark: all lights together, so that they keep their colours and shares
    const lightE = this.ambient.color.g + sunE.g * fall + u.moonlight.value.g * Math.max(0, this.moonward.y), gain = u.gain.value = clamp((4 / (lightE + .004)) ** o.adapt, 1, 14); for (const c of [this.ambient.color, this.ambient.groundColor, haze, sunE, u.moonlight.value, u.base.value, ...round]) c.multiplyScalar(gain);
    if (o.hazeSun) roundOf(round, this.sunward, o.hazeSun);
    this._flash = 0; for (const f of this._strokes) { const t = this.seconds - f.at; if (t >= 0 && t < .5) this._flash += f.power * (Math.exp(-t * 14) + .8 * Math.exp(-(((t - .16) * 26) ** 2)) + .4 * Math.exp(-(((t - .3) * 30) ** 2))); } this._strokes = this._strokes.filter(f => this.seconds - f.at < 1); const flash = Math.min(1.6, this._flash); this.ambient.intensity += flash * 2 / Math.max(.15, this.ambient.color.g);
    u.sky.value.set(w.clouds, night, clamp(w.fog * 1.1, 0, 1), flash); u.grey.value = grey; u.sunny.value = sunny * (1 - w.fog * .9); const moonly = s < -.035; this._ward = moonly ? this.moonward : this.sunward; this.light.color.copy(moonly ? u.moonlight.value : u.sunlight.value); const most = Math.max(this.light.color.r, this.light.color.g, this.light.color.b, 1e-6); this.light.color.multiplyScalar(1 / most); this.light.intensity = most < 1e-5 ? 0 : most * (sunny + .015) * (1 - w.fog * .85); this.light.visible = this.light.intensity > 0;
    this.fog.color.copy(haze); this.fog.density = .00012 + .0009 * o.haze + .0011 * Math.max(w.rain, w.snow * 1.6) + .034 * w.fog ** 2.2; const q = this._soaked; q.wet.value = this.wet; q.snowed.value = this.snowed; q.skylight.value.copy(this.ambient.color).multiplyScalar(this.ambient.intensity / PI);
  }
  /** Every frame, after the camera moved. */
  update(camera, seconds = 1 / 60) {
    if (!camera?.isCamera) fail('SKY_CAMERA', 'update(camera, seconds): the camera that is rendered with'); number(seconds, 'seconds', 0); const o = this.settings; this.seconds += seconds; if (o.day) this.time = this._time + seconds * 24 / (o.day * 60);
    if (this._change < 1) { this._change = Math.min(1, this._change + seconds / this._span); const k = smooth(0, 1, this._change); for (const n in this.weather) this.weather[n] = this._from[n] + (this._to[n] - this._from[n]) * k; } const w = this.weather, move = (v, to, by) => v < to ? Math.min(to, v + by * seconds) : Math.max(to, v - by * seconds); this.wet = w.rain > .02 ? move(this.wet, Math.min(1, .45 + w.rain), w.rain / 18) : move(this.wet, 0, (this.daylight ? .012 : .005) * (1 - w.clouds * .6)); this.snowed = w.snow > .02 ? move(this.snowed, 1, w.snow / 60) : this.snowed ? move(this.snowed, 0, .001 + w.rain / 60) : 0;
    const [wx, wz] = o.windTo, l = Math.hypot(wx, wz) || 1, pace = w.wind * seconds; this.drift.x -= wx / l * pace * .00022; this.drift.y -= wz / l * pace * .00022; this.drift.z -= wx / l * pace * .0009; this.drift.w -= wz / l * pace * .0009;
    if (w.lightning > 0) { this._next -= seconds * w.lightning / 60; if (this._next < 0) { this._next = .3 + 1.4 * this._random(); const far = 300 + 5000 * this._random() ** 1.5; this._strokes.push({at: this.seconds, power: clamp(1.5 - far / 4500, .25, 1.4)}); this.dispatchEvent({type: 'lightning', distance: far, thunder: far / 340}); } }
    let top = this; while (top.parent) top = top.parent; if (top !== this && this._looked-- <= 0) { this._looked = 60; this.lands = []; top.traverse(t => { if (t.isTerrain) this.lands.push(t); }); if (o.mistTop === null && this.lands.length) { const t = this.lands[0]; this.mistTop = t.matrixWorld.elements[13] + t.lowest + .22 * (t.highest - t.lowest); } if (o.fog && top.isScene && (!top.fog || top.fog === this.fog)) top.fog = this.fog; } camera.updateWorldMatrix(true, false); this._apply(camera); this.clouds?.set(this, seconds); for (const t of this.lands) { t.uniforms.wet.value = this.wet; t.uniforms.snowed.value = this.snowed; t.uniforms.skylight.value.copy(this._soaked.skylight.value); t.setWind([wx, wz], w.wind); }
    // the light looks at a place in front of the camera; it moves by whole points of its picture, so that shadows do not crawl
    const reach = o.shadow || 50, at = _v.setFromMatrixPosition(camera.matrixWorld); _x.set(0, 0, -1).transformDirection(camera.matrixWorld); _x.y = 0; at.addScaledVector(_x, reach * .6 * Math.min(1, _x.length())); const e = this.matrixWorld.elements, z = _z.copy(this._ward); if (z.y < .06) z.setY(.06).normalize(); _x.set(0, 1, 0).cross(z).normalize(); _y.crossVectors(z, _x); const dot = 2 * reach / o.shadowMap, snap = v => Math.round(v / dot) * dot; const px = snap(at.dot(_x)), py = snap(at.dot(_y)), pz = at.dot(z); this.light.target.position.set(0, 0, 0).addScaledVector(_x, px).addScaledVector(_y, py).addScaledVector(z, pz); this.light.position.copy(this.light.target.position).addScaledVector(z, 400); for (const p of [this.light.position, this.light.target.position]) { p.x -= e[12]; p.y -= e[13]; p.z -= e[14]; }
    this._drops(camera); return this;
  }
  /** The meshes of rain, snow and splashes: made when they are first needed. */
  _drops(camera) {
    const w = this.weather, land = this.lands.find(t => t.contains(_v.setFromMatrixPosition(camera.matrixWorld).x, _v.z)); const make = (name, count, vertex, fragment, room, size, speed) => { const g = new InstancedBufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 1, -1, 0, -1, 1, 0, 1, 1, 0]), 3)); g.setIndex([0, 1, 2, 1, 3, 2]); const random = dice(71 + this._falls.length); g.setAttribute('seed', new InstancedBufferAttribute(Float32Array.from({length: count * 4}, random), 4)); g.instanceCount = count; g.boundingSphere = new Sphere(new Vector3(), Infinity); const m = new Mesh(g, new ShaderMaterial({vertexShader: vertex, fragmentShader: fragment, transparent: true, depthWrite: false, side: 2, fog: false, uniforms: {fall: {value: new Vector4(0, 0, size, speed)}, blown: {value: new Vector3()}, room: {value: new Vector3(...room)}, color: {value: new Color()}, origin: {value: new Vector3()}, level: {value: -1e5}, landed: {value: false}, heights: {value: null}, slopes: {value: null}, land: {value: new Vector4()}, ...this._roofs}})); m.frustumCulled = false; m.raycast = () => {}; m.name = name; m.renderOrder = 5; this.add(m); this._falls.push(m); return m; };
    if (w.rain > .005) { this._rain ??= make('rain', 9000, FALL_V(false), FALL_F(false), [34, 18, 34], .0045, 9.5); this._splash ??= make('splashes', 2200, SPLASH_V, FALL_F(false), [26, 1, 26], 1, 1); } if (w.snow > .005) this._snow ??= make('snow', 9000, FALL_V(true), FALL_F(true), [30, 16, 30], .017, 1.3); const [wx, wz] = this.settings.windTo, l = Math.hypot(wx, wz) || 1, bright = this._soaked.skylight.value;
    for (const [m, much, blow] of [[this._rain, w.rain, .55], [this._splash, land ? w.rain : 0, 0], [this._snow, w.snow, .8]]) if (m) { m.visible = much > .005; const u = m.material.uniforms; u.fall.value.x = this.seconds; u.fall.value.y = much; u.blown.value.set(wx / l * w.wind * blow, 0, wz / l * w.wind * blow); u.color.value.copy(bright).multiplyScalar(m === this._snow ? 1.25 : 1.15); if (m === this._splash && land) { u.landed.value = true; u.heights.value = land.uniforms.heights.value; u.slopes.value = land.uniforms.slopes.value; u.land.value.copy(land.uniforms.land.value); u.origin.value.setFromMatrixPosition(land.matrixWorld); } }
  }
  /** The sky as light from all around, for metal and glass: scene.environment = sky.environment(renderer). Again when the time or weather has changed. */
  environment(renderer) { if (!renderer?.isWebGLRenderer) fail('SKY_CAMERA', 'environment(renderer): the WebGLRenderer'); const maker = this._maker ??= new PMREMGenerator(renderer), stage = this._stage ??= new Scene(), parent = this.dome.parent, sun = this.uniforms.sunny.value; this.uniforms.sunny.value = 0; if (this.clouds) this.uniforms.solid.value = false; stage.add(this.dome); const was = this._around; this._around = maker.fromScene(stage, 0, .1, 10); parent.add(this.dome); this.uniforms.sunny.value = sun; if (this.clouds) this.uniforms.solid.value = true; was?.dispose(); return this._around.texture; }
  dispose() { let top = this; while (top.parent) top = top.parent; if (top.fog === this.fog) top.fog = null; for (const m of [this.dome, ...this._falls]) { m.geometry.dispose(); m.material.dispose(); } this.uniforms.air.value.dispose(); this.clouds?.dispose(); this.light.dispose(); this._maker?.dispose(); this._around?.dispose(); }
}
const SOAKED = new WeakSet();
const boxOf = o => { o.updateWorldMatrix(true, true); return new Box3().setFromObject(o); };
Sky.prototype[Symbol.for('engine.part')] = true;
