// A fire, a smoke or an explosion that was computed as a fluid beforehand (`engine bake fire src\fire.json`) and is shown here as a film.
//
//   import {Film, loadFilm} from '../js/engine/film.js';
//   const fire = new Film(await loadFilm('./fire.json'), {height: 1.5}); fire.position.set(0, 0, 0); scene.add(fire);   // stands on its place
//   const boom = new Film(await loadFilm('./boom.json'), {height: 6}); scene.add(boom);   boom.play(hitPoint);          // an explosion shows only after play()
//   each frame: fire.update(seconds); fire.power = .7;                                                                 // power 0..1: how well it burns
//   new Particles({film: await loadFilm('./boom.json'), size: 3, life: 1.5})                                            // or many small ones, each playing it over its life
//
// Plain three.js: the same in a browser. Docs: spec/js-effect-film-v1.md.
import {Heat} from './distort.js';
import {AddEquation, BufferAttribute, BufferGeometry, Color, CustomBlending, DoubleSide, LinearFilter, LinearMipmapLinearFilter, Mesh, NoColorSpace, OneFactor, OneMinusSrcAlphaFactor, RedFormat, ShaderMaterial, Sphere, TextureLoader, UniformsLib, UniformsUtils, Vector3} from 'three';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && v >= least && v <= most && Number.isFinite(v) ? v : fail('FILM_NUMBER', `${what} is ${v}; it is a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);

/** What `engine bake` wrote: its .json, and the picture beside it. The same file may serve many films. */
export async function loadFilm(url) {
  const answer = await fetch(url); if (!answer.ok) fail('FILM_FILE', `${url} is not there (${answer.status})`); let about; try { about = await answer.json(); } catch { fail('FILM_FILE', `${url} is not JSON`); }
  if (about?.film !== 1 || !(about.count > 0) || !about.image) fail('FILM_FILE', `${url} is not a film of 'engine bake'`);
  const slash = String(url).lastIndexOf('/'), map = await new TextureLoader().loadAsync(String(url).slice(0, slash + 1) + about.image); map.colorSpace = NoColorSpace; map.minFilter = LinearMipmapLinearFilter; map.magFilter = LinearFilter; map.anisotropy = 4;
  if (about.kind === 'fire') { map.format = RedFormat; } // heat alone: a quarter of the memory
  return Object.assign(about, {map, isFilm: true});
}

/** GLSL for a picture of a film: `filmAt` reads it at a moment (in pictures) and place (0..1), `filmFlame` gives the light of its red channel. */
export const FILM = `
uniform sampler2D map; uniform vec4 reel; // columns, rows, pictures, 1: goes round
vec3 filmOne(float n, vec2 uv) { vec2 cell = vec2(mod(n, reel.x), floor(n / reel.x)); return texture2D(map, vec2((cell.x + uv.x) / reel.x, 1. - (cell.y + 1. - uv.y) / reel.y)).rgb; }
vec3 filmAt(float moment, vec2 uv) { uv = clamp(uv, .004, .996); float n = floor(moment), m = reel.w > .5 ? mod(n + 1., reel.z) : min(n + 1., reel.z - 1.); return mix(filmOne(n, uv), filmOne(m, uv), moment - n); }
float filmHeat(vec3 film) { return film.r * film.r * 1.15; }
vec3 filmFlame(float heat, vec3 edge, vec3 body, vec3 core) { vec3 c = mix(mix(edge, body, smoothstep(.05, .4, heat)), core, smoothstep(.35, .9, heat)); return c * (.2 * heat + 3. * heat * heat); }
float filmHides(float heat) { return clamp(heat * 1.3, 0., .88); }`;
export const FLAMES = {edge: new Color().setRGB(.75, .05, .004), body: new Color().setRGB(1, .25, .015), core: new Color().setRGB(1, .48, .06)};

const VERTEX = `
#include <common>
#include <logdepthbuf_pars_vertex>
#include <lights_pars_begin>
attribute float layer;
uniform float power, foot; uniform vec2 size;
varying vec2 vUv; varying float vLayer, vFar; varying vec3 vLight;
void main() {
  // Turned to the camera about its own upright; seen from far above it leans back, so that it does not vanish.
  vec3 place = modelMatrix[3].xyz, eye = cameraPosition - place, up = normalize(modelMatrix[1].xyz); if (projectionMatrix[2][3] == 0.) eye = vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]);
  vec3 to = normalize(eye), across = normalize(cross(up, to) + vec3(1e-6, 0., 0.)), above = cross(to, across); float steep = smoothstep(.35, .95, abs(dot(to, up))), high = length(modelMatrix[1].xyz), wide = length(modelMatrix[0].xyz);
  above = normalize(mix(up, above, steep * .85));
  float grown = mix(.35, 1., power), side = position.x - (layer > .5 ? 1. - foot : foot); // the second layer is mirrored: lower, behind, at another time
  vec3 world = place + across * (side * mix(.45, 1., power) * (1. - .12 * layer) + .07 * layer) * size.x * wide + above * (position.y - .035) * grown * (1. - .28 * layer) * size.y * high - normalize(cross(across, up)) * .06 * layer * size.x * wide;
  vec4 view = viewMatrix * vec4(world, 1.); gl_Position = projectionMatrix * view; vUv = vec2(layer > .5 ? 1. - position.x : position.x, position.y); vLayer = layer; vFar = -view.z;
  vLight = vec3(PI);
#ifdef LIT
  vLight = ambientLightColor; vec3 sun = normalize(mat3(viewMatrix) * (to * .6 + up * .4));
  #if NUM_HEMI_LIGHTS > 0
  for (int n = 0; n < NUM_HEMI_LIGHTS; n++) vLight += mix(hemisphereLights[n].groundColor, hemisphereLights[n].skyColor, .5 + .5 * dot(sun, hemisphereLights[n].direction));
  #endif
  #if NUM_DIR_LIGHTS > 0
  for (int n = 0; n < NUM_DIR_LIGHTS; n++) vLight += directionalLights[n].color * (.35 + .65 * max(0., .5 + .5 * dot(sun, directionalLights[n].direction)));
  #endif
  #if NUM_POINT_LIGHTS > 0
  for (int n = 0; n < NUM_POINT_LIGHTS; n++) { vec3 far = pointLights[n].position - view.xyz; vLight += pointLights[n].color * getDistanceAttenuation(length(far), pointLights[n].distance, pointLights[n].decay) * .5; }
  #endif
  #ifdef ENGINE_LAMPS
  { uvec2 lamps = lampsAt(view.xyz); IncidentLight lamp; for (uint n = 0u; n < lamps.y; n++) if (!lampLight(lamps, n, view.xyz, lamp)) vLight += lamp.color * .5; } // many lamps: lamps.js
  #endif
#endif
  #include <logdepthbuf_vertex>
}`;
const FRAGMENT = `
#include <common>
#include <logdepthbuf_pars_fragment>
${FILM}
uniform float moment, power, brightness, opacity; uniform vec3 edge, body, core, smoke, fogColor; uniform float fogNear, fogFar, fogDensity;
varying vec2 vUv; varying float vLayer, vFar; varying vec3 vLight;
void main() {
  #include <logdepthbuf_fragment>
  vec3 film = filmAt(vLayer > .5 ? mod(moment + reel.z * .41, reel.z) : moment, vUv); float heat = filmHeat(film), burns = filmHides(heat), hides = 0., haze = 0.; vec3 dim = vec3(0.);
#ifdef USE_FOG
  #ifdef FOG_EXP2
  haze = 1. - exp(-fogDensity * fogDensity * vFar * vFar);
  #else
  haze = smoothstep(fogNear, fogFar, vFar);
  #endif
#endif
#ifdef SMOKY
  hides = film.g * opacity * (1. - burns); if (hides + burns < .004) discard;
  gl_FragColor = vec4(mix(smoke * vLight * RECIPROCAL_PI * (.25 + .75 * film.b), fogColor, haze), 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  dim = gl_FragColor.rgb;
#else
  if (burns < .004) discard;
#endif
  float here = smoothstep(0., .1, power); gl_FragColor = vec4(filmFlame(heat, edge, body, core) * brightness * (1. - haze) * here, 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  gl_FragColor = vec4(gl_FragColor.rgb + dim * hides * here, (burns * (1. - .6 * haze) + hides) * here);
}`;

const DEFAULTS = {height: null, power: 1, layers: null, speed: 1, start: 0, smoke: null, colors: null, brightness: 1, opacity: 1, lit: true, heat: false}, _p = new Vector3();

export class Film extends Mesh {
  /** @param film what loadFilm gives. height: metres from the foot to the top of the picture (the flames of a fire reach about two thirds of it); a larger one moves more slowly, as large fires do. */
  constructor(film, options = {}) {
    if (!film?.isFilm) fail('FILM_FILE', 'the first argument is what `await loadFilm(url)` gives'); for (const k in options) if (!Object.hasOwn(DEFAULTS, k)) fail('FILM_SETTING', `there is no '${k}'. There are ${Object.keys(DEFAULTS).join(', ')}`);
    const o = {...DEFAULTS, ...options}, layers = o.layers ?? (film.kind === 'fire' ? 2 : 1); if (layers !== 1 && layers !== 2) fail('FILM_SETTING', 'layers is 1 or 2'); if (layers === 2 && !film.loop) fail('FILM_SETTING', 'layers: 2 is for a film that goes round');
    const g = new BufferGeometry(), corners = [], layer = [], index = []; for (let n = layers - 1, at = 0; n >= 0; n--, at += 4) { corners.push(0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0); layer.push(n, n, n, n); index.push(at, at + 1, at + 2, at, at + 2, at + 3); }
    g.setAttribute('position', new BufferAttribute(new Float32Array(corners), 3)); g.setAttribute('layer', new BufferAttribute(new Float32Array(layer), 1)); g.setIndex(index); super(g); this.type = 'Film'; this.castShadow = this.receiveShadow = false; Object.assign(this.userData, {sight: false, navigation: false});
    this.film = film; this.height = number(o.height ?? film.height, 'height', 1e-3); this.power = o.power; this.speed = number(o.speed, 'speed', 0); this.time = number(o.start, 'start', 0); this.playing = film.loop; this.visible = film.loop; const wide = this.height * film.width / film.height; g.boundingSphere = new Sphere(new Vector3(0, this.height / 2, 0), Math.hypot(wide, this.height));
    const defines = {}, lit = o.lit && film.kind !== 'fire', colors = {...FLAMES, ...o.colors}; if (film.kind !== 'fire') defines.SMOKY = 1; if (lit) defines.LIT = 1;
    this.material = new ShaderMaterial({defines, vertexShader: VERTEX, fragmentShader: FRAGMENT, transparent: true, depthWrite: false, side: DoubleSide, forceSinglePass: true, fog: true, lights: lit, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneMinusSrcAlphaFactor, uniforms: {...(lit ? UniformsUtils.clone(UniformsLib.lights) : {}), ...UniformsUtils.clone(UniformsLib.fog),
      map: {value: film.map}, reel: {value: [film.columns, film.rows, film.count, film.loop ? 1 : 0]}, moment: {value: 0}, power: {value: 1}, foot: {value: film.foot}, size: {value: [wide, this.height]}, edge: {value: new Color(colors.edge)}, body: {value: new Color(colors.body)}, core: {value: new Color(colors.core)}, smoke: {value: new Color(o.smoke ?? (film.kind === 'explosion' ? '#6d6660' : '#b4b4b4'))}, brightness: {value: number(o.brightness, 'brightness', 0)}, opacity: {value: number(o.opacity, 'opacity', 0, 1)}}});
    if (o.heat !== false && !film.loop) fail('FILM_SETTING', 'heat is for a fire'); if (o.heat) { const h = this.height; this.add(this.heat = new Heat({width: wide * .8, height: h * 1.35, strength: .011 * h * (o.heat === true ? 1 : number(o.heat, 'heat', 0)), scale: .085 * h, speed: 1})); this.heat.position.y = h * .12; }
    this._show();
  }
  /** Seconds it lasts at this size; one round of a fire. */
  get duration() { return this.film.count / this.film.fps / this._pace(); }
  _pace() { return this.speed * Math.sqrt(this.film.height / this.height); }
  _show() { const {count, loop} = this.film, u = this.material.uniforms, n = this.time * this.film.fps * this._pace(); u.moment.value = loop ? n % count : Math.min(n, count - 1); u.power.value = Math.min(1.2, Math.max(0, number(this.power, 'power'))); return n; }
  /** From the start; an explosion is seen once and goes. at: a Vector3 in the coordinates of its parent. */
  play(at) { if (at) this.position.copy(at); this.time = 0; this.playing = this.visible = true; this._show(); return this; }
  update(seconds) { if (this.heat) { this.heat.power = Math.min(1.2, this.power); this.heat.update(seconds); } if (!this.playing) return; this.time += number(seconds, 'update: seconds', 0); if (this._show() >= this.film.count && !this.film.loop) this.playing = this.visible = false; }
  raycast() { }
  /** Not the picture: other films may show it. For that: film.map.dispose(). */
  dispose() { this.heat?.dispose(); this.geometry.dispose(); this.material.dispose(); }
}
