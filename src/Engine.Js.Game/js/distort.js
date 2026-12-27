// What is behind is seen bent: hot air over a fire, a shield, water, glass, somebody invisible.
//
//   import {DistortionMaterial, Heat} from '../js/engine/distort.js';
//   const heat = new Heat({width: 1.2, height: 2.5}); fire.add(heat);                                      // hot air, stands on its place, turns to the camera
//   const shield = new THREE.Mesh(new THREE.SphereGeometry(2), new DistortionMaterial({rim: '#60c0ff'})); scene.add(shield);   // any mesh, also a skinned one
//   shield.material.hit(shield, point);                                                                     // rings run over it from there
//   each frame: heat.update(seconds); shield.material.update(seconds);
//
// A shock wave and heat that stays behind what moves: `Particles` with looks.shock, looks.heat. An explosion: `new Impacts({distort: true})`. A baked fire: `new Film(fire, {heat: true})`.
// The picture behind is copied just before the first of them is drawn, once for all of them. Nothing else has to be set up.
// Plain three.js: the same in a browser. Docs: spec/js-distort-v1.md.
import {AddEquation, BufferAttribute, BufferGeometry, Color, CustomBlending, DoubleSide, FloatType, FramebufferTexture, LinearFilter, Matrix4, Mesh, NearestFilter, OneFactor, OneMinusSrcAlphaFactor, ShaderMaterial, Sphere, Vector2, Vector3, Vector4, WebGLRenderTarget, ZeroFactor} from 'three';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least && v <= most ? v : fail('DISTORT_NUMBER', `${what} is ${v}; it is a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);
const known = (options, defaults, who) => { for (const k in options) if (!Object.hasOwn(defaults, k)) fail('DISTORT_SETTING', `${who} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`); return {...defaults, ...options}; };

// ---------------------------------------------------------------- the picture so far
const copies = new WeakMap(), _view = new Vector4(), _size = new Vector2();
/**
 * What has been drawn in this picture up to now, as a texture. Called in onBeforeRender by what bends it; `draws`: how many draw calls that will be.
 * As long as only such things are drawn one after another they share one copy; when something else was drawn in between, there is a new one.
 * `paints`: this one also has colours of its own (a shield), so the next one, unless it is of the same material, has to see it.
 * The colours are those of the canvas (after tone mapping) or of the render target, so they go back as they are.
 */
export function behind(renderer, uniforms, draws = 1, paints = false) {
  let mine = copies.get(renderer); if (!mine) copies.set(renderer, mine = {list: [], frame: -1, calls: -1, now: null, made: 0});
  const target = renderer.getRenderTarget(), {frame, calls} = renderer.info.render;
  if (mine.frame !== frame || mine.calls !== calls || mine.target !== target || mine.painted && mine.painted !== uniforms) { mine.now = copy(renderer, mine, target, frame); mine.made++; mine.target = target; mine.frame = frame; }
  mine.calls = calls + draws; mine.painted = paints ? uniforms : null; const {width, height} = mine.now; renderer.getCurrentViewport(_view);
  uniforms.picture.value = mine.now.texture; uniforms.view.value.set(1 / width, 1 / height, 0, 0); // one view of a split screen does not look into the other
  uniforms.within.value.set((_view.x + .5) / width, (_view.y + .5) / height, (_view.x + _view.z - .5) / width, (_view.y + _view.w - .5) / height);
}
/** How many copies were made: for tests and for a look at the cost. */
export const copiesOf = renderer => copies.get(renderer)?.made ?? 0;

function copy(renderer, mine, target, frame) {
  const t = target?.texture, {width, height} = target ?? renderer.getDrawingBufferSize(_size), w = target ? width : Math.floor(_size.x), h = target ? height : Math.floor(_size.y);
  const key = [w, h, t?.type, t?.format, t?.internalFormat, t?.colorSpace].join(); let c = mine.list.find(c => c.key === key);
  if (!c) {
    mine.list = mine.list.filter(o => o.used > frame - 200 || (o.own.dispose(), false)); // a window of another size
    if (target) { const filter = t.type === FloatType ? NearestFilter : LinearFilter; c = {own: new WebGLRenderTarget(w, h, {type: t.type, format: t.format, internalFormat: t.internalFormat, colorSpace: t.colorSpace, minFilter: filter, magFilter: filter, generateMipmaps: false, depthBuffer: false})}; c.texture = c.own.texture; }
    else { c = {own: new FramebufferTexture(w, h)}; c.texture = c.own; c.own.minFilter = c.own.magFilter = LinearFilter; }
    Object.assign(c, {key, width: w, height: h}); mine.list.push(c);
  }
  c.used = frame; if (!target) { renderer.state.activeTexture(33984); /* three.js copies into whatever is on the active unit when this texture is on unit 0 already */ renderer.copyFramebufferToTexture(c.texture); return c; }
  // A render target may have several samples per pixel: those can only be put together with a blit.
  const gl = renderer.getContext(), {state, properties} = renderer, of = properties.get(target), from = (target.samples > 0 && of.__webglMultisampledFramebuffer) || of.__webglFramebuffer; renderer.initRenderTarget(c.own);
  state.bindFramebuffer(gl.READ_FRAMEBUFFER, from); state.bindFramebuffer(gl.DRAW_FRAMEBUFFER, properties.get(c.own).__webglFramebuffer); gl.blitFramebuffer(0, 0, w, h, 0, 0, w, h, gl.COLOR_BUFFER_BIT, gl.NEAREST);
  state.bindFramebuffer(gl.READ_FRAMEBUFFER, null); state.bindFramebuffer(gl.FRAMEBUFFER, from); return c;
}

/** GLSL: `bent(offset)` is the picture behind, seen `offset` away (0..1 of the picture). A place that lies in front of this one is not looked at when there is a depth. */
export const BEHIND = `
uniform sampler2D picture; uniform vec4 view, within;
vec3 bent(vec2 offset) { return texture2D(picture, clamp(gl_FragCoord.xy * view.xy + offset, within.xy, within.zw)).rgb; }`;
export const behindUniforms = () => ({picture: {value: null}, view: {value: new Vector4()}, within: {value: new Vector4()}});
/** Colour over what is there by the weight in alpha; the alpha of the canvas stays. */
export const BLEND = {transparent: true, depthWrite: false, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneMinusSrcAlphaFactor, blendSrcAlpha: ZeroFactor, blendDstAlpha: OneFactor};

const NOISE = `
float chance(vec3 p) { p = fract(p * vec3(.1031, .1030, .0973)); p += dot(p, p.yzx + 33.33); return fract((p.x + p.y) * p.z); }
float noise(vec3 p) { vec3 i = floor(p), f = fract(p); f = f * f * (3. - 2. * f); vec2 e = vec2(0., 1.); return mix(mix(mix(chance(i), chance(i + e.yxx), f.x), mix(chance(i + e.xyx), chance(i + e.yyx), f.x), f.y), mix(mix(chance(i + e.xxy), chance(i + e.yxy), f.x), mix(chance(i + e.xyy), chance(i + 1.), f.x), f.y), f.z); }
vec2 swirl(vec3 p) { return vec2(noise(p) + .5 * noise(p * 2.1 + 5.2), noise(p + 31.7) + .5 * noise(p * 2.1 + 17.3)) - .75; }`;

// ---------------------------------------------------------------- on a mesh
const HITS = 4, SURFACE = {strength: .06, scale: .5, speed: 1, flow: [0, 1, 0], lens: 0, color: '#ffffff', opacity: 1, rim: null, rimWidth: 3, ring: 1.2, side: DoubleSide};
export class DistortionMaterial extends ShaderMaterial {
  /**
   * For any mesh. strength: how far what is behind moves (m); scale: how large the waves are (m); speed and flow: how fast they go and where to; lens: bends along the surface like glass or a drop (m, at the edge);
   * color: a tint; opacity: 0 is not there, 1 all of it bent; rim: a glow where the surface is seen from the side; ring: how far (m) the rings of hit() run.
   */
  constructor(options = {}) {
    const o = known(options, SURFACE, 'DistortionMaterial'), flow = Array.isArray(o.flow) && o.flow.length === 3 && o.flow.every(Number.isFinite) ? new Vector3().fromArray(o.flow) : o.flow?.isVector3 ? o.flow.clone() : fail('DISTORT_SETTING', 'flow needs [x, y, z] or a Vector3');
    super({...BLEND, side: o.side, forceSinglePass: false /* the far side first */, uniforms: {...behindUniforms(), now: {value: 0}, strength: {value: number(o.strength, 'strength', 0)}, waves: {value: 1 / number(o.scale, 'scale', 1e-4)}, flow: {value: flow}, lens: {value: number(o.lens, 'lens')}, tint: {value: new Color(o.color)}, opacity: {value: number(o.opacity, 'opacity', 0, 1)},
      rim: {value: new Color(o.rim ?? 0)}, rimWidth: {value: number(o.rimWidth, 'rimWidth', .01)}, ring: {value: number(o.ring, 'ring', .01)}, hits: {value: Array.from({length: HITS}, () => new Vector4(0, 0, 0, 1e6))}},
    vertexShader: `
#include <common>
#include <batching_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
varying vec3 vAt, vNormal, vEye; varying vec2 vMetre;
void main() {
  #include <batching_vertex>
  #include <beginnormal_vertex>
  #include <morphinstance_vertex>
  #include <morphnormal_vertex>
  #include <skinbase_vertex>
  #include <skinnormal_vertex>
  #include <defaultnormal_vertex>
  #include <begin_vertex>
  vAt = position; // the waves and rings stay on the body when it moves
  #include <morphtarget_vertex>
  #include <skinning_vertex>
  #include <project_vertex>
  vNormal = transformedNormal; vEye = projectionMatrix[2][3] == 0. ? vec3(0., 0., 1.) : -mvPosition.xyz; vMetre = .5 * vec2(projectionMatrix[0][0], projectionMatrix[1][1]) / gl_Position.w; // of the picture, for one metre here
  #include <logdepthbuf_vertex>
}`,
    fragmentShader: `
#include <common>
#include <logdepthbuf_pars_fragment>
${BEHIND}${NOISE}
uniform float now, strength, waves, lens, opacity, rimWidth, ring; uniform vec3 flow, tint, rim; uniform vec4 hits[${HITS}];
varying vec3 vAt, vNormal, vEye; varying vec2 vMetre;
void main() {
  #include <logdepthbuf_fragment>
  vec3 n = normalize(vNormal), eye = normalize(vEye); if (!gl_FrontFacing) n = -n; float edge = 1. - clamp(abs(dot(n, eye)), 0., 1.), lit = 0.;
  vec2 way = swirl(vAt * waves - flow * now * waves) * strength - n.xy * lens;
  for (int i = 0; i < ${HITS}; i++) { float age = hits[i].w; if (age >= 1.) continue; vec3 to = vAt - hits[i].xyz; float far = length(to), wide = .12 * ring, wave = (far - age * ring) / wide, high = exp(-wave * wave) * (1. - age) * (1. - age); way += n.xy * high * -wave * strength * 1.5 + swirl(vAt * waves * 3.) * high * strength; lit += high; }
  float most = edge * edge; way *= 1. - .6 * most; // at the edge a metre of the surface is little of the picture
  gl_FragColor = vec4(tint, 1.);
  #include <colorspace_fragment>
  vec3 seen = bent(way * vMetre) * gl_FragColor.rgb; gl_FragColor = vec4(rim * (pow(edge, rimWidth) + .8 * lit), 1.);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  gl_FragColor = vec4((seen + gl_FragColor.rgb) * opacity, opacity);
}`});
    this.type = 'DistortionMaterial'; this.opacity = o.opacity; this._next = 0;
  }
  get strength() { return this.uniforms.strength.value; } set strength(v) { this.uniforms.strength.value = number(v, 'strength', 0); }
  get color() { return this.uniforms?.tint.value; } get rim() { return this.uniforms?.rim.value; }
  /** Rings run over `mesh` from this place of the world. */
  hit(mesh, place) { if (!mesh?.isObject3D || !place?.isVector3) fail('DISTORT_SETTING', 'hit() needs the mesh and a Vector3 of the world'); mesh.updateWorldMatrix(true, false); mesh.worldToLocal(_p.copy(place)); this.uniforms.hits.value[this._next].set(_p.x, _p.y, _p.z, 0); this._next = (this._next + 1) % HITS; return this; }
  update(seconds) { number(seconds, 'update()', 0); this.uniforms.now.value = (this.uniforms.now.value + seconds) % 3600; for (const h of this.uniforms.hits.value) h.w += seconds / .7; return this; }
  copy(source) { const u = source.uniforms, {value} = u.picture; u.picture.value = null; super.copy(source); u.picture.value = value; this.uniforms.hits.value = u.hits.value.map(h => h.clone()); return this; }
  onBeforeRender(renderer) { this.uniforms.opacity.value = this.opacity; behind(renderer, this.uniforms, this.side === DoubleSide && !this.forceSinglePass ? 2 : 1, true); this.uniformsNeedUpdate = true; }
}
const _p = new Vector3();

// ---------------------------------------------------------------- hot air
const HEAT = {width: 1, height: 2, strength: .02, scale: .16, speed: 1};
export class Heat extends Mesh {
  /** Hot air that rises from its place. width, height (m); strength: how far what is behind moves (m); scale: how large the streaks are (m); speed: 1 is about 1.2 m/s. `power` 0..1: how hot. */
  constructor(options = {}) {
    const o = known(options, HEAT, 'Heat'), g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-.5, 0, 0, .5, 0, 0, .5, 1, 0, -.5, 1, 0]), 3)); g.setIndex([0, 1, 2, 0, 2, 3]);
    const width = number(o.width, 'width', .001), height = number(o.height, 'height', .001); g.boundingSphere = new Sphere(new Vector3(0, height / 2, 0), Math.hypot(width, height) / 2);
    super(g, new ShaderMaterial({...BLEND, side: DoubleSide, forceSinglePass: true, uniforms: {...behindUniforms(), now: {value: 0}, power: {value: 1}, size: {value: new Vector2(width, height)}, strength: {value: number(o.strength, 'strength', 0)}, waves: {value: 1 / number(o.scale, 'scale', 1e-4)}},
      vertexShader: `
#include <common>
#include <logdepthbuf_pars_vertex>
uniform vec2 size; varying vec2 vUv, vMetre;
void main() {
  vec3 place = modelMatrix[3].xyz, eye = cameraPosition - place, up = normalize(modelMatrix[1].xyz); if (projectionMatrix[2][3] == 0.) eye = vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2]);
  vec3 to = normalize(eye), across = normalize(cross(up, to) + vec3(1e-6, 0., 0.)), above = normalize(mix(up, cross(to, across), smoothstep(.35, .95, abs(dot(to, up))) * .85));
  vec4 mvPosition = viewMatrix * vec4(place + across * position.x * size.x * length(modelMatrix[0].xyz) + above * position.y * size.y * length(modelMatrix[1].xyz), 1.); gl_Position = projectionMatrix * mvPosition;
  vUv = vec2(position.x * 2., position.y); vMetre = .5 * vec2(projectionMatrix[0][0], projectionMatrix[1][1]) / gl_Position.w;
  #include <logdepthbuf_vertex>
}`,
      fragmentShader: `
#include <common>
#include <logdepthbuf_pars_fragment>
${BEHIND}${NOISE}
uniform float now, power, strength, waves; uniform vec2 size; varying vec2 vUv, vMetre;
void main() {
  #include <logdepthbuf_fragment>
  float side = max(0., 1. - vUv.x * vUv.x), hot = side * side * smoothstep(0., .18, vUv.y) * pow(1. - vUv.y, .8) * power; if (hot < .004) discard;
  vec2 at = vec2(vUv.x * .5 * size.x, vUv.y * size.y); vec2 way = swirl(vec3(at.x * waves, (at.y - now * 1.2) * waves * .55, now * .9)) * vec2(1., .6) * strength * hot * 2.;
  float w = smoothstep(0., .12, hot); gl_FragColor = vec4(bent(way * vMetre) * w, w);
}`})); this.type = 'Heat'; this.speed = number(o.speed, 'speed', 0); this.power = 1; this.renderOrder = 900; this.castShadow = this.receiveShadow = false; Object.assign(this.userData, {sight: false, navigation: false});
  }
  raycast() { }
  update(seconds) { const u = this.material.uniforms; u.now.value = (u.now.value + number(seconds, 'update()', 0) * this.speed) % 600; u.power.value = Math.min(1.5, number(this.power, 'power', 0)); return this; }
  onBeforeRender(renderer) { behind(renderer, this.material.uniforms); this.material.uniformsNeedUpdate = true; }
  dispose() { this.geometry.dispose(); this.material.dispose(); }
}
Heat.prototype[Symbol.for('engine.part')] = true; // of a saved game only its place is a part
