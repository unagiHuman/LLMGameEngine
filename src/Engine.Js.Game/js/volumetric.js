// Light that is seen in the air: sun shafts between trees, the beam of a torch, the glow of a fire in mist. Shadows cut through it.
//
//   import {VolumetricLight} from '../js/engine/volumetric.js';
//   const air = new VolumetricLight(renderer, {density: .02});
//   each frame, in place of renderer.render(scene, camera):   air.render(scene, camera);
//
// Every DirectionalLight, SpotLight and PointLight of the scene is seen in it, with the shadow map three.js has made for it (castShadow); light.userData.volumetric = 0 leaves one out, 2 is twice as strong.
// The scene is drawn into a target of its own, the light is worked out at half its size and added to it, then come tone mapping and colours of the canvas. For a game with its own passes: `over(target, scene, camera)`.
// WebGLRenderer; plain three.js: the same in a browser. Docs: spec/js-volumetric-v1.md.
import {BufferAttribute, BufferGeometry, Camera, Color, CustomBlending, AddEquation, Data3DTexture, DepthTexture, GreaterEqualDepth, Group, HalfFloatType, LessDepth, LinearFilter, Matrix4, Mesh, NearestFilter, NoBlending, OneFactor, RedFormat, RepeatWrapping, ShaderMaterial, UnsignedIntType, Vector2, Vector3, Vector4, VSMShadowMap, WebGLRenderTarget} from 'three';
import {shadowOf} from './lamp-shadows.js';
import {discardTarget} from './targets.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const DEFAULTS = {density: .02, reach: 60, ground: 0, height: 0, forward: .5, uneven: 0, scale: 4, wind: [.4, .05, .2], steps: 32, size: .5, samples: null};
const LIMITS = {density: [0, 10], reach: [.1, 1e5], ground: [-1e6, 1e6], height: [0, 1e6], forward: [-.95, .95], uneven: [0, 1], scale: [.01, 1e5], steps: [4, 128], size: [.1, 1]};

const TRIANGLE = `varying vec2 at; void main() { at = position.xy * .5 + .5; gl_Position = vec4(position.xy, 0., 1.); }`;
// From the eye through this point of the picture: where it begins, which way, how far to what is drawn there.
const RAY = `
uniform sampler2D depth; uniform mat4 unproject;
vec3 begin, way; float far;
void look(vec2 p) { vec4 a = unproject * vec4(p * 2. - 1., -1., 1.), b = unproject * vec4(p * 2. - 1., texture2D(depth, p).r * 2. - 1., 1.); begin = a.xyz / a.w; way = b.xyz / b.w - begin; far = max(length(way), 1e-4); way /= far; }`;

const MARCH = `
#include <common>
#include <packing>
${RAY}
varying vec2 at; uniform vec3 color, place, axis, wind; uniform float density, reach, ground, height, forward, uneven, waves, range, decay, cone, inner, now; uniform float steps;
#ifdef SHADOWED
uniform sampler2D shadowMap; uniform mat4 shadowMatrix; uniform vec4 shadowInfo; // bias, near, far, one texel of a cube's side
#ifdef TILED
uniform float tileSize; uniform vec2 tiles[6]; // one picture for the shadows of many lamps (lamp-shadows.js); a corner below 0: nothing there that casts
float depthAt(vec2 p) {
  vec2 corner = tiles[0];
#if KIND == 2
  p *= vec2(4., 2.); vec2 c = clamp(floor(p), vec2(0.), vec2(3., 1.)); p -= c; corner = tiles[c.y > .5 ? int(c.x) : c.x > 1.5 ? 5 : 4];
#endif
  if (corner.x < 0.) return 2.; return unpackRGBAToDepth(texelFetch(shadowMap, ivec2(corner + clamp(floor(p * tileSize), vec2(0.), vec2(tileSize - 1.))), 0));
}
#else
float depthAt(vec2 p) {
#ifdef VSM
  return unpackRGBATo2Half(texture2D(shadowMap, p)).x;
#else
  return unpackRGBAToDepth(texture2D(shadowMap, p));
#endif
}
#endif
#endif
#if KIND == 2
vec2 cubeToUV(vec3 v, float texel) { // as three.js lays the six sides out
  vec3 a = abs(v); float s = 1. / max(a.x, max(a.y, a.z)); a *= s; v *= s * (1. - 2. * texel); vec2 p = v.xy; float one = 1. - 1.5 * texel;
  if (a.z >= one) { if (v.z > 0.) p.x = 4. - v.x; } else if (a.x >= one) { float k = sign(v.x); p.x = v.z * k + 2. * k; } else if (a.y >= one) { float k = sign(v.y); p.x = v.x + 2. * k + 2.; p.y = v.z * k - 2.; }
  return vec2(.125, .25) * p + vec2(.375, .75);
}
#endif
float lit(vec3 p) {
#ifdef SHADOWED
#if KIND == 2
  vec3 v = p - place; float d = length(v); if (d > shadowInfo.z || d < shadowInfo.y) return 1.;
  return step((d - shadowInfo.y) / (shadowInfo.z - shadowInfo.y) + shadowInfo.x, depthAt(cubeToUV(v, shadowInfo.w)));
#else
  vec4 s = shadowMatrix * vec4(p, 1.); s.xyz /= s.w; if (any(lessThan(s.xyz, vec3(0.))) || any(greaterThan(s.xyz, vec3(1.)))) return 1.; // beyond the shadow map there is light, as on the ground
  return step(s.z + shadowInfo.x, depthAt(s.xy));
#endif
#else
  return 1.;
#endif
}
uniform highp sampler3D grain; // 32 x 32 x 32, repeats
float noise(vec3 p) { vec3 i = floor(p), f = p - i; return texture(grain, (i + f * f * (3. - 2. * f) + .5) / 32.).r; }
float thick(vec3 p) {
  float d = density; if (height > 0.) d *= exp(-max(0., p.y - ground) / height);
  if (uneven > 0.) { vec3 q = (p - wind * now) * waves; d *= mix(1., 2. * smoothstep(.25, .75, .65 * noise(q) + .35 * noise(q * 2.3 + 7.1)), uneven); }
  return d;
}
float through(float t) { // what is left of the light after t metres of this air
  if (height <= 0.) return exp(-density * t);
  float k = way.y / height, y = exp(-max(0., begin.y - ground) / height); return exp(-density * y * min(t * 8., abs(k * t) < 1e-3 ? t : (1. - exp(-clamp(k * t, -8., 8.))) / k));
}
float phase(float c) { float g = forward; return (1. - g * g) / (12.56637 * pow(1. + g * g - 2. * g * c, 1.5)); }
// 16 different beginnings in 4 x 4 points: the pass after this one puts them together
float order() { ivec2 p = ivec2(gl_FragCoord.xy) & 3; int x = p.x ^ p.y; return (float(((x & 1) << 3) | ((p.y & 1) << 2) | (x & 2) | ((p.y & 2) >> 1)) + .5) / 16.; }
void main() {
  look(at); float from = 0., to = min(far, reach), sum = 0., shift = order(); int n = int(steps);
#if KIND == 0
  float each = to / steps; for (int i = 0; i < n; i++) { float t = (float(i) + shift) * each; vec3 p = begin + way * t; sum += lit(p) * thick(p) * through(t); }
  sum *= each * phase(-dot(axis, way));
#else
  vec3 off = begin - place; float mid = -dot(off, way);
  if (range > 0.) { float h = range * range - dot(off, off) + mid * mid; if (h <= 0.) discard; h = sqrt(h); from = max(from, mid - h); to = min(to, mid + h); }
#if KIND == 1
  { // only the part inside the cone
    float c2 = cone * cone, wa = dot(way, axis), oa = dot(off, axis), a = wa * wa - c2, b = wa * oa - dot(way, off) * c2, c = oa * oa - dot(off, off) * c2, q = b * b - a * c; if (abs(a) < 1e-5) a = 1e-5;
    float r = sqrt(max(q, 0.)), t1 = (-b - r) / a, t2 = (-b + r) / a; vec4 e = vec4(from, clamp(min(t1, t2), from, to), clamp(max(t1, t2), from, to), to); float first = 1e9, last = -1e9;
    for (int i = 0; i < 3; i++) if (e[i + 1] > e[i]) { vec3 v = off + way * .5 * (e[i] + e[i + 1]); if (dot(v, axis) > cone * length(v)) { first = min(first, e[i]); last = max(last, e[i + 1]); } }
    from = first; to = last;
  }
#endif
  if (to <= from) discard;
  // Most points near the lamp, where most of the light is.
  float d = max(length(off + way * mid), .02), a = atan((from - mid) / d), b = atan((to - mid) / d);
  for (int i = 0; i < n; i++) {
    float s = d * tan(mix(a, b, (float(i) + shift) / steps)), t = mid + s, r = sqrt(d * d + s * s); vec3 p = begin + way * t, v = (p - place) / max(r, 1e-4);
    float light = 1. / max(pow(r, decay), .01); if (range > 0.) { float k = 1. - pow4(r / range); light *= k > 0. ? k * k : 0.; }
#if KIND == 1
    light *= smoothstep(cone, inner, dot(v, axis));
#endif
    if (light > 0.) sum += light * lit(p) * thick(p) * through(t) * phase(-dot(v, way)) * (d * d + s * s) / d;
  }
  sum *= (b - a) / steps;
#endif
  gl_FragColor = vec4(min(color * sum, vec3(1e3)), 0.);
}`;

// The 16 beginnings become one, but not across an edge; alpha: how far away it is.
const JOIN = `
${RAY}
varying vec2 at; uniform sampler2D light; uniform vec2 texel;
void main() {
  look(at); float here = far, all = 0.; vec3 sum = vec3(0.);
  for (int y = -1; y < 3; y++) for (int x = -1; x < 3; x++) { vec2 p = at + vec2(x, y) * texel; if (any(lessThan(p, vec2(0.))) || any(greaterThan(p, vec2(1.)))) continue; look(p); float w = exp(-abs(far - here) / (.12 * here + .02)) + 1e-5; sum += texture2D(light, p).rgb * w; all += w; }
  gl_FragColor = vec4(sum / all, min(here, 6e4));
}`;

// Is there something much nearer or farther beside this pixel?
const EDGE = `
float away(vec2 p, float d) { vec4 a = unproject * vec4(p * 2. - 1., -1., 1.), b = unproject * vec4(p * 2. - 1., d * 2. - 1., 1.); return min(distance(a.xyz / a.w, b.xyz / b.w), 6e4); }
float own, lo, hi, near, far9; bool edge;
void look9() {
  ivec2 here = ivec2(gl_FragCoord.xy), last = textureSize(depth, 0) - 1; own = lo = hi = texelFetch(depth, here, 0).r;
  for (int y = -1; y < 2; y++) for (int x = -1; x < 2; x++) { float d = texelFetch(depth, clamp(here + ivec2(x, y), ivec2(0), last), 0).r; lo = min(lo, d); hi = max(hi, d); }
  near = away(at, lo); far9 = away(at, hi); edge = far9 > near * 1.12 + .02;
}`;

const OVER = `
${RAY}
varying vec2 at; uniform sampler2D picture, light; uniform vec2 count; uniform float strength; uniform bool split; // split: the edges have theirs already
#include <common>
#include <dithering_pars_fragment>
${EDGE}
void main() {
  gl_FragColor = texture2D(picture, at);
  if (strength > 0.) {
    look(at); float power = strength; if (split) { look9(); if (edge) power = 0.; } vec2 p = at * count - .5, i = floor(p), f = p - i; vec4 sum = vec4(0.);
    for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++) { vec4 s = texture2D(light, (i + vec2(x, y) + .5) / count); float w = (x == 0 ? 1. - f.x : f.x) * (y == 0 ? 1. - f.y : f.y) * exp(-abs(s.a - min(far, 6e4)) / (.12 * far + .02)) + 1e-5; sum += vec4(s.rgb, 1.) * w; }
    gl_FragColor.rgb += power * sum.rgb / sum.a;
  }
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  #include <dithering_fragment>
}`;

// Into the samples of the scene's own target: at an edge a pixel holds some of what is near and some of what is far, and each gets its own light. LAYER 0: the near ones, 1: the far ones. All other pixels get theirs in OVER.
const INTO = `
#include <common>
varying vec2 at; uniform sampler2D depth, light; uniform mat4 unproject; uniform vec2 count; uniform float strength;
${EDGE}
void main() {
  look9();
  if (!edge) discard; float mine = LAYER == 0 ? near : far9; gl_FragDepth = .5 * (lo + hi);
  vec2 p = at * count - .5, i = floor(p), f = p - i; vec4 sum = vec4(0.);
  for (int y = -1; y < 3; y++) for (int x = -1; x < 3; x++) { // the four around it; the twelve beyond them only when none of those is as far away
    vec4 s = texture2D(light, (i + vec2(x, y) + .5) / count); vec2 k = max(1. - abs(vec2(x, y) - f), 0.); sum += vec4(s.rgb, 1.) * (k.x * k.y + 1e-3) * (exp(-abs(s.a - mine) / (.12 * mine + .02)) + 1e-6);
  }
  gl_FragColor = vec4(strength * sum.rgb / sum.a, 0.);
}`;

let _grain; // the same for all of them
const grain = () => { if (_grain) return _grain; const n = 32, a = new Uint8Array(n ** 3); let s = 20261228; for (let i = 0; i < a.length; i++) { s = Math.imul(s ^ s >>> 15, 0x2c1b3c6d) + 0x9e3779b9 | 0; a[i] = (s ^ s >>> 13) >>> 24; }
  _grain = new Data3DTexture(a, n, n, n); _grain.format = RedFormat; _grain.minFilter = _grain.magFilter = LinearFilter; _grain.wrapS = _grain.wrapT = _grain.wrapR = RepeatWrapping; _grain.unpackAlignment = 1; _grain.needsUpdate = true; return _grain; };

const _v = new Vector3(), _w = new Vector3(), _size = new Vector2(), _viewport = new Vector4(), _clear = new Color();
const kindOf = light => light.isDirectionalLight ? 0 : light.isSpotLight ? 1 : light.isPointLight ? 2 : -1;

// OVER replaces the whole canvas in this case. Give its old colour up before the scene borrows the memory.
function discardCanvasColor(renderer, size) {
  if (!renderer.autoClear || renderer.getScissorTest() || renderer.xr?.isPresenting) return;
  const v = renderer.getCurrentViewport(_viewport);
  if (v.x || v.y || v.z !== size.x || v.w !== size.y) return;
  const gl = renderer.getContext();
  gl.invalidateFramebuffer(gl.DRAW_FRAMEBUFFER, [gl.COLOR]);
}

// The first resolve gave us the depth for the march. Its colour can be scratch space until the resolve after INTO.
// Only with separate renderbuffers: with multisampled-render-to-texture this would lose the samples themselves.
function discardFirstResolve(renderer, target) {
  const f = renderer.properties.get(target);
  if (!f.__webglMultisampledFramebuffer || target.scissorTest) return;
  const gl = renderer.getContext(), was = gl.getParameter(gl.READ_FRAMEBUFFER_BINDING);
  gl.bindFramebuffer(gl.READ_FRAMEBUFFER, f.__webglFramebuffer);
  try { gl.invalidateFramebuffer(gl.READ_FRAMEBUFFER, [gl.COLOR_ATTACHMENT0]); }
  finally { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, was); }
}

export class VolumetricLight {
  /**
   * density: how much of the light one metre of air scatters (.005 clear, .02 haze, .1 mist, smoke more); reach: how far (m) it is followed; height and ground: thinner by 1/e every `height` metres above `ground` (0: the same everywhere);
   * forward: 0 the same from all sides, .5 brighter towards the light, .8 much; uneven 0..1, scale (m), wind [x, y, z] (m/s): drifts, moved by update(seconds);
   * steps per light; size: of the picture the light is worked out in; samples: of the scene's target (null: as the canvas). All but size and samples may be changed at any time.
   */
  constructor(renderer, options = {}) {
    if (!renderer?.isWebGLRenderer) fail('VOLUMETRIC_RENDERER', 'VolumetricLight needs a WebGLRenderer; for WebGPURenderer three.js has VolumeNodeMaterial');
    if (renderer.capabilities.logarithmicDepthBuffer || renderer.capabilities.reverseDepthBuffer) fail('VOLUMETRIC_RENDERER', 'VolumetricLight does not read a logarithmic or reversed depth buffer');
    for (const k in options) if (!Object.hasOwn(DEFAULTS, k)) fail('VOLUMETRIC_SETTING', `VolumetricLight has no '${k}'. It has ${Object.keys(DEFAULTS).join(', ')}`);
    Object.assign(this, DEFAULTS, options); this.wind = this.wind?.isVector3 ? this.wind.clone() : Array.isArray(this.wind) && this.wind.length === 3 ? new Vector3(...this.wind) : fail('VOLUMETRIC_SETTING', 'wind needs [x, y, z] or a Vector3');
    this.renderer = renderer; this.strength = 1; this.now = 0; this.lights = []; this._check();
    const of = (samples, depthBuffer) => new WebGLRenderTarget(1, 1, {type: HalfFloatType, samples, depthBuffer, minFilter: NearestFilter, magFilter: NearestFilter});
    this._canvasAA = renderer.getContext().getContextAttributes()?.antialias;
    this.samples = options.samples ?? (this._canvasAA ? 4 : 0);
    this.target = of(this.samples, true); this.target.depthTexture = new DepthTexture(1, 1, UnsignedIntType); this.target.texture.minFilter = this.target.texture.magFilter = LinearFilter; this._raw = of(0, false); this._even = of(0, false);
    const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 3, -1, 0, -1, 3, 0]), 3)); this._mesh = new Mesh(g); this._mesh.frustumCulled = false; this._camera = new Camera(); this._made = new Map();
    this._ray = {depth: {value: null}, unproject: {value: new Matrix4()}}; const screen = (fragmentShader, uniforms, more) => new ShaderMaterial({vertexShader: TRIANGLE, fragmentShader, uniforms: {...this._ray, ...uniforms}, depthTest: false, depthWrite: false, blending: NoBlending, toneMapped: false, ...more});
    this._screen = screen; this._join = screen(JOIN, {light: {value: this._raw.texture}, texel: {value: new Vector2()}}); this._over = screen(OVER, {picture: {value: null}, light: {value: this._even.texture}, count: {value: new Vector2()}, strength: {value: 1}, split: {value: false}}, {toneMapped: true, dithering: true});
    this._into = [GreaterEqualDepth, LessDepth].map((depthFunc, LAYER) => screen(INTO, {light: {value: this._even.texture}, count: this._over.uniforms.count, strength: this._over.uniforms.strength}, {defines: {LAYER}, depthTest: true, depthFunc, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneFactor}));
    // One render() for both depth tests, so three.js only resolves once and never overwrites depth between them.
    this._edges = new Group();
    for (const m of this._into) { const mesh = new Mesh(g, m); mesh.frustumCulled = false; this._edges.add(mesh); }
  }
  _check() { for (const k in LIMITS) { const v = this[k], [a, b] = LIMITS[k]; if (typeof v !== 'number' || !(v >= a && v <= b)) fail('VOLUMETRIC_NUMBER', `${k} is ${v}; it is a number from ${a} to ${b}`); } }
  /** Moves the drifts (uneven). */
  update(seconds) { if (!(seconds >= 0)) fail('VOLUMETRIC_NUMBER', `update() got ${seconds}`); this.now = (this.now + seconds) % 36000; return this; }

  /** In place of renderer.render(): the scene with the light in its air, on the canvas or in the render target that is set. */
  render(scene, camera) {
    const {renderer, target} = this, out = renderer.getRenderTarget(), size = out ? _size.set(out.width, out.height) : renderer.getDrawingBufferSize(_size); size.floor(); if (target.width !== size.x || target.height !== size.y) target.setSize(size.x, size.y);
    // On the first draw (also after resize) the scene still has private storage. Let it take the first shared
    // blocks next frame, so the smaller canvas buffers fit in them without a later move.
    if (!out && this._canvasAA && this.samples > 0 && renderer.properties.get(target).__webglMultisampledFramebuffer) discardCanvasColor(renderer, size);
    renderer.setRenderTarget(target); try { renderer.render(scene, camera); } finally { renderer.setRenderTarget(out); }
    this._light(target, scene, camera, out, this.samples > 0);
  }

  /** `input`: a render target (with a depthTexture) the scene has just been drawn into. It and the light in the air go to the render target that is set, or to the canvas. */
  over(input, scene, camera) {
    if (!input?.depthTexture) fail('VOLUMETRIC_DEPTH', 'over() needs a render target with a depthTexture');
    const {renderer} = this, out = renderer.getRenderTarget(); if (out === input) fail('VOLUMETRIC_DEPTH', 'over() cannot draw into the target it reads: set another one, or null for the canvas'); this._light(input, scene, camera, out, false);
  }
  _light(input, scene, camera, out, into) {
    const {renderer} = this;
    this._check(); const w = Math.max(1, Math.round(input.width * this.size)), h = Math.max(1, Math.round(input.height * this.size)), auto = renderer.autoClear, alpha = renderer.getClearAlpha(); renderer.getClearColor(_clear);
    if (this._raw.width !== w || this._raw.height !== h) { this._raw.setSize(w, h); this._even.setSize(w, h); this._join.uniforms.texel.value.set(1 / w, 1 / h); this._over.uniforms.count.value.set(w, h); }
    this._ray.depth.value = input.depthTexture; this._ray.unproject.value.multiplyMatrices(camera.matrixWorld, camera.projectionMatrixInverse); const u = this._over.uniforms; u.picture.value = input.texture;
    this.lights.length = 0; if (this.density > 0 && this.strength > 0) scene.traverseVisible(o => { if (o.isLight && kindOf(o) >= 0 && o.intensity > 0 && (o.userData.volumetric ?? 1) > 0) this.lights.push(o); });
    // Before the first light comes on there is no scratch image to allocate or bind.
    const lit = this.lights.length > 0;
    u.light.value = lit ? this._even.texture : null; u.strength.value = lit ? this.strength : 0; u.split.value = into && lit; renderer.autoClear = false;
    try {
      if (lit) {
        if (into) discardFirstResolve(renderer, input);
        renderer.setRenderTarget(this._raw); renderer.setClearColor(0, 0); renderer.clear(true, false, false); for (const light of this.lights) this._draw(this._of(light));
        renderer.setRenderTarget(this._even); this._draw(this._join); discardTarget(renderer, this._raw);
        if (into) { renderer.setRenderTarget(input); renderer.render(this._edges, this._camera); }
      }
      if (into) discardTarget(renderer, input, {keepTextures: true});
      renderer.setRenderTarget(out); this._draw(this._over);
    } finally { renderer.setRenderTarget(out); renderer.autoClear = auto; renderer.setClearColor(_clear, alpha); u.picture.value = this._ray.depth.value = null; }
  }
  _draw(material) { this._mesh.material = material; this.renderer.render(this._mesh, this._camera); }

  _of(light) {
    const kind = kindOf(light), {shadow} = light, casts = this.renderer.shadowMap.enabled && light.castShadow, tiled = casts && kind ? shadowOf(light) : undefined, map = tiled ? tiled.size ? tiled.texture : null : casts && shadow?.map ? shadow.map.texture : null, vsm = !!map && kind < 2 && this.renderer.shadowMap.type === VSMShadowMap, key = kind + (map ? 's' : '') + (vsm ? 'v' : '') + (map && tiled ? 't' : '');
    let m = this._made.get(key); if (!m) this._made.set(key, m = this._screen(MARCH, Object.fromEntries(Object.entries({color: new Color(), place: new Vector3(), axis: new Vector3(), wind: this.wind, grain: grain(), density: 0, reach: 0, ground: 0, height: 0, forward: 0, uneven: 0, waves: 0, range: 0, decay: 2, cone: 0, inner: 1, now: 0, steps: 8, shadowMap: null, shadowMatrix: null, shadowInfo: [0, 0, 1, 0], tileSize: 1, tiles: null}).map(([k, value]) => [k, {value}])),
      {defines: {KIND: kind, ...map && {SHADOWED: ''}, ...vsm && {VSM: ''}, ...map && tiled && {TILED: ''}}, blending: CustomBlending, blendEquation: AddEquation, blendSrc: OneFactor, blendDst: OneFactor}));
    const u = m.uniforms; for (const k of ['density', 'reach', 'ground', 'height', 'forward', 'uneven', 'now']) u[k].value = this[k]; u.waves.value = 1 / this.scale; u.wind.value = this.wind; u.steps.value = kind ? Math.max(4, Math.round(this.steps * (map ? .4 : .25))) : Math.round(this.steps);
    u.color.value.copy(light.color).multiplyScalar(light.intensity * (light.userData.volumetric ?? 1)); u.place.value.setFromMatrixPosition(light.matrixWorld);
    if (kind < 2) u.axis.value.copy(_v.setFromMatrixPosition(light.target.matrixWorld)).sub(_w.setFromMatrixPosition(light.matrixWorld)).normalize(); // the way the light goes
    if (kind) { u.range.value = light.distance; u.decay.value = light.decay; } if (kind === 1) { u.cone.value = Math.cos(light.angle); u.inner.value = Math.max(Math.cos(light.angle * (1 - light.penumbra)), u.cone.value + 1e-4); }
    if (map) { u.shadowMap.value = map; u.shadowMatrix.value = shadow.matrix; u.shadowInfo.value = [shadow.bias, shadow.camera.near, shadow.camera.far, 1 / (shadow.mapSize.y * 2)]; if (tiled) { u.tileSize.value = tiled.size; u.tiles.value = tiled.at.flatMap(a => a < 0 ? [-1, -1] : [a % 65536, Math.floor(a / 65536)]); u.shadowInfo.value = [shadow.bias, tiled.near, tiled.far, 1 / (tiled.size * 2)]; } } m.uniformsNeedUpdate = true; return m;
  }
  dispose() { this.target.depthTexture.dispose(); for (const t of [this.target, this._raw, this._even]) t.dispose(); for (const m of [...this._made.values(), this._join, this._over, ...this._into]) m.dispose(); this._mesh.geometry.dispose(); }
}
