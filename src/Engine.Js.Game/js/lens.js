// A focus pull and a circular aperture, in linear light. One scene draw, also with VolumetricLight.
// const lens = new Lens(renderer, {focus: hero});  lens.render(scene, camera, dt);
import {BufferAttribute, BufferGeometry, Camera, DepthTexture, GLSL3, HalfFloatType, Mesh, NearestFilter,
  NoBlending, ShaderMaterial, Vector2, Vector3, Vector4, WebGLRenderTarget} from 'three';
import {Human} from './human.js';
import {discardTarget} from './targets.js';

const fail = (code, text) => { throw Object.assign(Error(code + ': ' + text), {code}); };
const defaults = {focus: 4, fStop: 2, focalLength: 50, sensorWidth: 36, pull: .28, samples: null, air: null};
const limits = {fStop: [.5, 64], focalLength: [1, 600], sensorWidth: [1, 200], pull: [0, 30]};
const point = new Vector3(), second = new Vector3(), size = new Vector2(), viewport = new Vector4();
const faces = new WeakMap();
function face(root) {
  if (faces.has(root)) return faces.get(root);
  const eyes = [], eyeBones = [];
  let head, bones = 0;
  root.traverse(o => {
    if (o.isBone) bones++;
    if (/(?:eye(?:ball)?s?|目|眼)(?:[._ -]?(?:left|right|[lr]|\d+))*$/i.test(o.name) && !/lid|brow|target|lash/i.test(o.name))
      (o.isBone ? eyeBones : eyes).push(o);
    if (/head$|頭$/i.test(o.name) && (!head || o.isBone)) head = o;
  });
  if (!eyeBones.length && !eyes.length && !head && bones >= 5) {
    try { head = new Human(root).bones.head; } catch (e) { if (e.code !== 'HUMAN_BONES') throw e; }
  }
  const result = eyeBones.length ? eyeBones : eyes.length ? eyes : [head ?? root];
  faces.set(root, result);
  return result;
}

function distance(focus, camera) {
  if (typeof focus === 'function') focus = focus(camera);
  if (typeof focus === 'number' && focus > 0 && Number.isFinite(focus)) return focus;
  if (focus?.isObject3D) {
    const targets = face(focus);
    point.set(0, 0, 0);
    for (const o of targets) point.add(o.getWorldPosition(second));
    point.multiplyScalar(1 / targets.length);
  } else if (focus?.isVector3) point.copy(focus);
  else if (Array.isArray(focus) && focus.length === 3 && focus.every(Number.isFinite)) point.fromArray(focus);
  else fail('LENS_FOCUS', 'focus needs metres (> 0), a world point, an Object3D or a function returning one');
  const z = -point.applyMatrix4(camera.matrixWorldInverse).z;
  if (!Number.isFinite(z)) fail('LENS_FOCUS', 'non-finite focus point');
  return z > 0 ? Math.max(camera.near, z) : null;
}

const vertexShader = `
varying vec2 at;
void main() { at = .5 + position.xy * .5; gl_Position = vec4(position.xy, 0., 1.); }`;
const optics = `
uniform sampler2D depth, picture;
uniform vec2 coc;
uniform bool multisampled;
// Signed radius in HALF-resolution pixels. Perspective depth is affine in 1/z.
float radius(float d) { return clamp(dot(coc, vec2(1., d - 1.)), -8., 8.); }
float atPixel(ivec2 p, ivec2 last) {
  return radius(texelFetch(depth, clamp(p, ivec2(0), last), 0).r);
}`;

// Keep a coverage count as well as a radius: a single hair should not fill its
// whole 2 x 2 block. Half float stores four integer counts with room for a
// fractional radius (0..8) in the same channel. Both colours stay linear.
const reduce = optics + `
layout(location=0) out vec4 back;
layout(location=1) out vec4 front;
void main() {
  ivec2 base = 2 * ivec2(gl_FragCoord.xy), last = textureSize(depth, 0) - 1;
  vec4 nearSum = vec4(0.), farSum = vec4(0.), sharp = vec4(0.);
  float lo = 0., hi = 0.;
  for (int j = 0; j < 4; j++) {
    ivec2 p = min(base + ivec2(j & 1, j >> 1), last);
    float r = radius(texelFetch(depth, p, 0).r);
    vec4 c = vec4(texelFetch(picture, p, 0).rgb, 1.);
    if (r < -.5) nearSum += c;
    else if (r > .5) farSum += c;
    else sharp += c;
    lo = min(lo, r); hi = max(hi, r);
  }
  front = vec4(nearSum.rgb * .25, nearSum.a > 0. ? 16. * nearSum.a - lo : 0.);
  if (farSum.a > .5) {
    // A resolve may return the background depth and a colour that still
    // contains foreground samples. Fill those blocks but never scatter them.
    bool mixed = false;
    if (multisampled) {
      mixed = farSum.a < 4.;
      for (int k = 0; k < 2; k++) {
        mixed = mixed || atPixel(base + ivec2(k,-1),last) <= .5 || atPixel(base + ivec2(k,2),last) <= .5
                      || atPixel(base + ivec2(-1,k),last) <= .5 || atPixel(base + ivec2(2,k),last) <= .5;
      }
    }
    back = vec4(farSum.rgb / farSum.a, mixed ? -2. - hi : hi);
  }
  else if (sharp.a > .5) back = vec4(sharp.rgb / sharp.a, 0.);
  else back = vec4(0.,0.,0.,-1.);
}`;

// One 8 x 8 tile can reach its eight neighbours. This keeps foreground work local.
const tiles = `
uniform sampler2D closeUp;
void main() {
  ivec2 base = 8 * ivec2(gl_FragCoord.xy), last = textureSize(closeUp, 0) - 1;
  float r = 0.;
  for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
    r = max(r, mod(texelFetch(closeUp, min(base + ivec2(x,y), last), 0).a, 16.));
  gl_FragColor = vec4(r);
}`;

// Integer tap locations never mix colours across a silhouette. Each of the
// four pixel parities integrates one quarter of a disc; finish joins them.
// A disc of radius <= 4 gets every tap to avoid missing a small highlight.
const gather = `
uniform sampler2D small, closeUp, reach;
layout(location=0) out vec4 backgroundLayer;
layout(location=1) out vec4 foregroundLayer;
void main() {
  ivec2 here = ivec2(gl_FragCoord.xy), tile = here / 8, endTile = textureSize(reach, 0) - 1;
  ivec2 last = textureSize(small, 0) - 1;
  float span = 0.;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
    span = max(span, texelFetch(reach, clamp(tile + ivec2(x,y), ivec2(0), endTile), 0).r);
  float r = texelFetch(small, here, 0).a;
  if (r < -2.) r = -2. - r;
  // Where the background was hidden, fill from the exposed side of the edge.
  // Elsewhere, only blur samples that are themselves away from focus.
  vec4 back = vec4(0.), front = vec4(0.);
  float aperture = r < 0. ? span : r;
  if (aperture > .5) {
    int stride = aperture > 4. ? 2 : 1;
    int n = int(ceil(aperture / float(stride)));
    for (int y = -n; y <= n; y++) for (int x = -n; x <= n; x++) {
      ivec2 delta = ivec2(x,y) * stride;
      vec4 s = texelFetch(small, clamp(here + delta, ivec2(0), last), 0);
      float d = length(vec2(delta));
      float w = r < 0. ? step(0., s.a) * clamp(aperture + .5 - d, 0., 1.)
        : smoothstep(0., 1., s.a) * clamp(min(s.a, aperture) + .5 - d, 0., 1.);
      back += vec4(s.rgb, 1.) * w;
    }
  }
  // Alpha zero at a focused pixel, even at upsampling time.
  backgroundLayer = back / max(.001, back.a);
  if (span > .5) {
    int n = int(ceil(span));
    for (int y = -n; y <= n; y++) for (int x = -n; x <= n; x++) {
      ivec2 delta = ivec2(x,y);
      vec4 s = texelFetch(closeUp, clamp(here + delta, ivec2(0), last), 0);
      float a = mod(s.a, 16.), coverage = floor(s.a / 16.) * .25;
      float w = smoothstep(.5, 1.3, a) * clamp(a + .5 - length(vec2(delta)), 0., 1.);
      front += vec4(s.rgb, coverage) * (w / max(1., 3.141593 * a * a));
    }
  }
  foregroundLayer = front / max(1., front.a);
}`;


const finish = optics + `
#include <common>
#include <dithering_pars_fragment>
uniform sampler2D frontLayer, backLayer;
varying vec2 at;
vec4 tent(sampler2D image, vec2 p, vec2 d) {
  return .25 * (texture2D(image, p + d) + texture2D(image, p - d)
             + texture2D(image, p + vec2(d.x,-d.y)) + texture2D(image, p - vec2(d.x,-d.y)));
}
void main() {
  vec2 texel = 1. / vec2(textureSize(backLayer, 0));
  vec2 p = at * vec2(textureSize(depth, 0)) * .5 * texel;
  gl_FragColor = texture2D(picture, at);
  float r = radius(texture2D(depth, at).r);
  vec4 back = tent(backLayer, p, .5 * texel);
  vec4 front = tent(frontLayer, p, .55 * texel);
  // Between two out-of-focus foreground surfaces a whole disc may be
  // foreground. Normalise it rather than exposing the sharp original.
  vec4 fill = back.a > .001 || r > 0. ? back : front;
  vec3 base = mix(gl_FragColor.rgb, fill.rgb / max(.001, fill.a), smoothstep(.5, 1.65, abs(r)) * step(.001, fill.a));
  // Keep the original subpixel coverage on the outside of a sharp silhouette.
  if (multisampled && r > .5) {
    ivec2 last = textureSize(depth, 0) - 1, i = ivec2(at * vec2(last + 1));
    float a = min(abs(atPixel(i + ivec2(-1,0), last)), abs(atPixel(i + ivec2(1,0), last)));
    float b = min(abs(atPixel(i + ivec2(0,-1), last)), abs(atPixel(i + ivec2(0,1), last)));
    base = mix(gl_FragColor.rgb, base, smoothstep(.25, .75, min(a,b)));
  }
  gl_FragColor.rgb = base * (1. - front.a) + front.rgb;
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  #include <dithering_fragment>
}`;


export class Lens {
  /** focalLength and sensorWidth in mm, focus in metres, pull in seconds to cover 90% of a change. */
  constructor(renderer, options = {}) {
    if (!renderer?.isWebGLRenderer || renderer.capabilities.logarithmicDepthBuffer || renderer.capabilities.reverseDepthBuffer)
      fail('LENS_RENDERER', 'use WebGLRenderer with ordinary perspective depth');
    for (const k in options) if (!Object.hasOwn(defaults, k)) fail('LENS_SETTING', 'unknown ' + k + ', use ' + Object.keys(defaults).join(', '));
    Object.assign(this, defaults, options);
    this.renderer = renderer;
    this.samples ??= renderer.getContext().getContextAttributes()?.antialias ? 4 : 0;
    if (![0, 2, 4].includes(this.samples)) fail('LENS_SETTING', 'samples must be 0, 2 or 4');
    this._check();
    this.distance = null;
    const buffer = extra => new WebGLRenderTarget(1, 1, {type: HalfFloatType, depthBuffer: false, ...extra});
    this.target = buffer({depthBuffer: true, samples: this.samples, depthTexture: new DepthTexture(1, 1)});
    this._lit = buffer();
    this._small = buffer({count: 2});
    this._tiles = buffer({minFilter: NearestFilter, magFilter: NearestFilter});
    this._layers = buffer({count: 2});
    const g = new BufferGeometry();
    g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 3, -1, 0, -1, 3, 0]), 3));
    const screen = (fragmentShader, uniforms, extra) => new ShaderMaterial({vertexShader, fragmentShader, uniforms,
      depthTest: false, depthWrite: false, blending: NoBlending, toneMapped: false, ...extra});
    const inputs = this._inputs = {picture: {value: null}, depth: {value: null}, coc: {value: new Vector2()}, multisampled: {value: false}};
    const small = {value: this._small.texture}, closeUp = {value: this._small.textures[1]};
    this._reduce = screen(reduce, inputs, {glslVersion: GLSL3});
    this._max = screen(tiles, {closeUp});
    this._gather = screen(gather, {small, closeUp, reach: {value: this._tiles.texture}}, {glslVersion: GLSL3});
    this._finish = screen(finish, {...inputs, backLayer: {value: this._layers.textures[0]}, frontLayer: {value: this._layers.textures[1]}},
      {toneMapped: true, dithering: true});
    this._mesh = new Mesh(g, this._reduce);
    this._mesh.frustumCulled = false;
    this._camera = new Camera();
  }
  _check() {
    for (const k in limits) {
      const [a, b] = limits[k];
      if (!Number.isFinite(this[k]) || this[k] < a || this[k] > b) fail('LENS_SETTING', k + ' must be between ' + a + ' and ' + b);
    }
    if (this.air && (this.air.renderer !== this.renderer || !this.air.target?.depthTexture || typeof this.air.over !== 'function'))
      fail('LENS_SETTING', 'air must be a VolumetricLight on this renderer');
  }

  /** On a cut, snap to the next focus. */
  reset() { this.distance = null; return this; }

  render(scene, camera, seconds) { this._render(null, scene, camera, seconds); }
  /** Read a finished linear scene with a depthTexture. Its owner keeps both textures. */
  over(input, scene, camera, seconds) {
    if (!input?.depthTexture || this.renderer.getRenderTarget() === input)
      fail('LENS_DEPTH', 'over needs a different render target with a depthTexture');
    this._render(input, scene, camera, seconds);
  }
  _render(input, scene, camera, seconds = 1 / 60) {
    this._check();
    if (!camera?.isPerspectiveCamera || !(camera.near > 0 && camera.far > camera.near))
      fail('LENS_RENDERER', 'use a PerspectiveCamera with 0 < near < far');
    if (!(Number.isFinite(seconds) && seconds >= 0)) fail('LENS_SETTING', 'pass elapsed seconds >= 0');
    const {renderer, air, target, _lit, _small, _tiles, _layers, _inputs: u} = this;
    const out = renderer.getRenderTarget(), auto = renderer.autoClear;
    if ((!input && out === target) || (air && (out === air.target || input === _lit)))
      fail('LENS_DEPTH', 'select a separate output target');
    const source = input ?? out;
    if (source) size.set(source.width, source.height); else renderer.getDrawingBufferSize(size);
    const w = Math.max(1, Math.floor(size.x)), h = Math.max(1, Math.floor(size.y));
    const x = Math.ceil(w / 2), y = Math.ceil(h / 2);
    _small.setSize(x, y); _tiles.setSize(Math.ceil(x / 8), Math.ceil(y / 8)); _layers.setSize(x, y);
    try {
      // Like VolumetricLight, let the scene borrow the canvas colour once the
      // multisample buffers exist. Never give up a partially drawn canvas.
      if (!out && !input && !air && auto && renderer.autoClearColor && target.width === w && target.height === h &&
          renderer.properties.get(target).__webglMultisampledFramebuffer && !renderer.getScissorTest() && !renderer.xr?.isPresenting) {
        const v = renderer.getCurrentViewport(viewport);
        if (!v.x && !v.y && v.z === w && v.w === h) {
          const gl = renderer.getContext();
          gl.invalidateFramebuffer(gl.DRAW_FRAMEBUFFER, [gl.COLOR]);
        }
      }
      if (!input) renderer.autoClear = true;
      if (air) {
        _lit.setSize(w, h);
        renderer.setRenderTarget(_lit);
        if (input) air.over(input, scene, camera);
        else air.render(scene, camera);
      } else if (!input) {
        target.setSize(w, h); renderer.setRenderTarget(target);
        renderer.render(scene, camera);
        discardTarget(renderer, target, {keepTextures: true});
      }
      const sceneTarget = input ?? air?.target ?? target;
      u.picture.value = air ? _lit.texture : sceneTarget.texture;
      u.depth.value = sceneTarget.depthTexture;
      u.multisampled.value = sceneTarget.samples > 0;
      const wanted = distance(this.focus, camera) ?? this.distance ?? 4;
      // Move the lens in dioptres. The same step changes the blur by the same
      // amount whether it crosses a few centimetres or several metres.
      const t = !this.distance || !this.pull ? 1 : 1 - Math.pow(.1, seconds / this.pull);
      this.distance = 1 / ((1 - t) / (this.distance ?? wanted) + t / wanted);
      const f = this.focalLength / 1000, d = Math.max(f + .001, this.distance);
      const scale = w * f * f * d / (4 * this.fStop * (this.sensorWidth / 1000) * (d - f));
      u.coc.value.set(scale * (1 / d - 1 / camera.far), scale * (1 / camera.near - 1 / camera.far));
      renderer.autoClear = false;
      const draw = (to, material) => {
        renderer.setRenderTarget(to); this._mesh.material = material;
        renderer.render(this._mesh, this._camera);
      };
      draw(_small, this._reduce);
      draw(_tiles, this._max);
      draw(_layers, this._gather);
      discardTarget(renderer, _small); discardTarget(renderer, _tiles);
      renderer.autoClear = auto;
      draw(out, this._finish);
      discardTarget(renderer, _layers);
      if (air) discardTarget(renderer, _lit);
      else if (!input) discardTarget(renderer, target);
    } finally {
      renderer.setRenderTarget(out); renderer.autoClear = auto;
      u.picture.value = u.depth.value = null;
    }
  }
  dispose() {
    for (const t of [this.target, this._lit, this._small, this._tiles, this._layers]) t.dispose();
    for (const m of [this._reduce, this._max, this._gather, this._finish]) m.dispose();
    this._mesh.geometry.dispose();
  }
}
