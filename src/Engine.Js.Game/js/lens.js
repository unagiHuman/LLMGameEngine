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

// The small kernel runs at full resolution. As a circle grows, transfer the
// source gradually to the near layer. Its complement is available as a
// background estimate for pixels hidden by a more defocused foreground.
const farWeight = `float farWeight(float r) { return smoothstep(.5, 1.4, r); }`;
const filters = `
float nearWeight(float r) { return smoothstep(.65, 1.65, -r); }
float peak(vec3 c) { return max(max(c.r, c.g), max(c.b, 0.)); }

// At grazing angles even a fraction of a pixel can carry a very bright
// reflection. Roll off only the excess unsupported by either axis. Leave
// the energy of large circles alone: it sets the brightness of the bokeh.
vec3 limitGlint(ivec2 p, ivec2 last, vec3 c, float r) {
  if (peak(c) < .04 || abs(r) >= 3.) return c;
  vec3 l = texelFetch(picture, max(p - ivec2(1,0), ivec2(0)), 0).rgb;
  vec3 h = texelFetch(picture, min(p + ivec2(1,0), last), 0).rgb;
  vec3 t = texelFetch(picture, max(p - ivec2(0,1), ivec2(0)), 0).rgb;
  vec3 b = texelFetch(picture, min(p + ivec2(0,1), last), 0).rgb;
  vec3 connected = max(vec3(0.), max(min(l,h), min(t,b)));
  vec3 shoulder = .04 + .15 * connected;
  vec3 excess = max(vec3(0.), c - connected - shoulder);
  vec3 limited = min(c, connected + shoulder) + shoulder * log(1. + excess / shoulder);
  return mix(limited, c, smoothstep(1.3, 3., abs(r)));
}`;

const reduce = optics + filters + `
layout(location=0) out vec4 back;
layout(location=1) out vec4 front;

// A far point light can shine between focused wires. Reject mixed MSAA
// pixels if the light could instead have come from a sharp emitter. A
// corner can touch a sample even when the four axial neighbours miss it.
float backgroundLight(ivec2 p, ivec2 last, float value) {
  float foreground = 0.;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
    ivec2 q = clamp(p + ivec2(x,y), ivec2(0), last);
    if (radius(texelFetch(depth, q, 0).r) <= .5)
      foreground = max(foreground, peak(texelFetch(picture, q, 0).rgb));
  }
  return smoothstep(foreground, 1.3 * foreground + 1., value);
}
void main() {
  ivec2 base = 2 * ivec2(gl_FragCoord.xy), last = textureSize(depth, 0) - 1;
  vec4 nearSum = vec4(0.), farSum = vec4(0.), other = vec4(0.);
  float nearRadius = 0., hi = 0.;
  for (int j = 0; j < 4; j++) {
    ivec2 p = min(base + ivec2(j & 1, j >> 1), last);
    float r = radius(texelFetch(depth, p, 0).r);
    vec4 c = vec4(limitGlint(p, last, texelFetch(picture, p, 0).rgb, r), 1.);
    // Resolved colour may contain a nearer surface than the depth sample.
    // Such a pixel is a poor source for either layer.
    float m = r;
    if (multisampled) {
      m = min(min(atPixel(p + ivec2(-1,0), last), atPixel(p + ivec2(1,0), last)),
              min(atPixel(p + ivec2(0,-1), last), atPixel(p + ivec2(0,1), last)));
    }
    float valid = 1. - nearWeight(m) * smoothstep(.65, 1.65, r - m);
    float a = nearWeight(r) * valid;
    nearSum += c * a;
    nearRadius -= a * r;
    if (r > .5) {
      if (multisampled && peak(c.rgb) > 1.) {
        float light = backgroundLight(p, last, peak(c.rgb));
        if (light > 0.) farSum += vec4(c.rgb * light, 1.);
      } else if (m > .5) farSum += c;
      hi = max(hi, r);
    } else other += c * (valid - a);
  }
  // RGB is premultiplied by the same area the gather will decode. Store
  // missing area in units of 1/32 above the radius. This keeps the full
  // half-float precision for the radius of a fully covered block.
  float area = floor(nearSum.a * 8. + .5);
  front = area > 0. ? vec4(nearSum.rgb * (area / (32. * nearSum.a)),
                          (32. - area) * 16. + nearRadius / nearSum.a) : vec4(0.,0.,0.,512.);
  // Alpha 0..1: local fill; >=16: far sample count and radius, including
  // empty blocks that need a far colour but must not contribute one.
  back = hi > .5 ? vec4(farSum.rgb * .25, (1. + farSum.a) * 16. + hi) : other * .25;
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

const gather = farWeight + `
uniform sampler2D small, closeUp, reach;
layout(location=0) out vec4 backgroundLayer;
layout(location=1) out vec4 foregroundLayer;
void main() {
  ivec2 here = ivec2(gl_FragCoord.xy), tile = here / 8, endTile = textureSize(reach, 0) - 1;
  ivec2 last = textureSize(small, 0) - 1;
  float span = 0.;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
    span = max(span, texelFetch(reach, clamp(tile + ivec2(x,y), ivec2(0), endTile), 0).r);

  // Near focus, extend exposed colour into the hole under a foreground
  // object. Further back, integrate the actual discs. Cross-fade so a
  // slight depth change cannot turn off the fill at the silhouette.
  float r = texelFetch(small, here, 0).a;
  float farRadius = r > 1. ? mod(r, 16.) : 0.;
  float farField = farWeight(farRadius);
  float nearRadius = mod(texelFetch(closeUp, here, 0).a, 16.);
  float local = max(min(span, 2.), nearRadius);
  float hidden = smoothstep(1., 4., nearRadius);
  float aperture = max(farRadius, local * (1. - farField));
  vec4 back = vec4(0.), front = vec4(0.);
  if (aperture > .5) {
    int n = int(ceil(aperture));
    for (int y = -n; y <= n; y++) for (int x = -n; x <= n; x++) {
      ivec2 delta = ivec2(x,y);
      vec4 s = texelFetch(small, clamp(here + delta, ivec2(0), last), 0);
      float d = length(vec2(delta));
      float coverage = s.a > 1. ? .25 * (floor(s.a / 16.) - 1.) : s.a;
      // Continue a distant disc underneath a blurred foreground. Using
      // just the local fill here would split a partially hidden light.
      float sourceRadius = s.a > 1. ? mod(s.a, 16.) : 0.;
      float disc = s.a > 1. ? clamp(min(aperture, sourceRadius) + .5 - d, 0., 1.) : 0.;
      float extend = hidden * smoothstep(.5 * aperture, aperture, sourceRadius);
      float w = mix(1. - smoothstep(0., aperture + 1., d), disc, max(farField, extend));
      back += vec4(s.rgb, coverage) * w;
    }
  }
  // Keep confidence in alpha. Normalising a tiny contribution all the way
  // to opaque would turn a single glint into a bright rectangle.
  float minimum = mix(.055 * (aperture + 1.) * (aperture + 1.), .25, farField);
  backgroundLayer = back / max(minimum, back.a);
  if (span > .5) {
    int n = int(ceil(span));
    for (int y = -n; y <= n; y++) for (int x = -n; x <= n; x++) {
      ivec2 delta = ivec2(x,y);
      vec4 s = texelFetch(closeUp, clamp(here + delta, ivec2(0), last), 0);
      float a = mod(s.a, 16.), coverage = 1. - floor(s.a / 16.) / 32.;
      float w = clamp(a + .5 - length(vec2(delta)), 0., 1.);
      front += vec4(s.rgb, coverage) * (w / max(1., 3.141593 * a * a));
    }
  }
  foregroundLayer = front / max(1., front.a);
}`;

const finish = optics + filters + farWeight + `
#include <common>
#include <dithering_pars_fragment>
uniform sampler2D frontLayer, backLayer, reach;
varying vec2 at;
vec4 tent(sampler2D image, vec2 p, vec2 d) {
  return .25 * (texture2D(image, p + d) + texture2D(image, p - d)
             + texture2D(image, p + vec2(d.x,-d.y)) + texture2D(image, p - vec2(d.x,-d.y)));
}

// Fit c = bg + a * (fg - bg) in linear RGB, attenuating poor matches.
float fraction(vec3 c, vec3 fg, vec3 bg) {
  vec3 d = fg - bg;
  float a = clamp(dot(c - bg, d) / max(.0001, dot(d,d)), 0., 1.);
  vec3 e = c - mix(bg, fg, a);
  return a * (.002 + dot(d,d)) / (.002 + dot(d,d) + 4. * dot(e,e));
}

// Resolve small circles and fine lines without a half-resolution round trip.
// The neighbourhood also tells us whether to replace the centre sample:
// it might contain a blurred foreground, or a sharp edge over a far light.
vec3 localColour(ivec2 i, ivec2 last, vec3 c, float r, vec4 back, out float occlusion) {
  float spread = smoothstep(.1, 1.1, abs(r));
  float available = smoothstep(0., .25, back.a);
  vec3 farColour = back.rgb / max(.001, back.a);
  float farMix = farWeight(r) * smoothstep(0., .4, back.a);
  vec3 silhouette = vec3(0.), sum = vec3(0.);
  float total = 0., edge = 0., sharp = 0., contrast = 0., beyond = 0., farPeak = 0.;
  vec4 border = vec4(0.);
  occlusion = 0.;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
    if (x == 0 && y == 0) continue;
    ivec2 p = clamp(i + ivec2(x,y), ivec2(0), last);
    float a = radius(texelFetch(depth, p, 0).r);
    vec3 q = texelFetch(picture, p, 0).rgb;
    float w = x*y == 0 ? 1. : mix(.45, .75, spread);
    float closer = smoothstep(.55, 1.55, -a);
    edge = max(edge, closer);
    occlusion = max(occlusion, smoothstep(1.5, 2.5, -a) * smoothstep(.5, 1.5, r - a));
    contrast = max(contrast, peak(abs(c - q)) / (.08 + max(peak(c), peak(q))));

    // In both directions soften the transition at the focused silhouette.
    // Weight down HDR neighbours so a single mixed sample cannot dominate.
    float remote = smoothstep(.8, 1.65, a);
    farPeak = max(farPeak, peak(q) * remote);
    beyond += w * remote;
    float focus = 1. - smoothstep(.45, .75, abs(a));
    border += vec4(q, 1.) * (w * focus / max(1., peak(q)));
    if (multisampled && farMix > 0. && focus > 0.) {
      ivec2 other = clamp(i - ivec2(x,y), ivec2(0), last);
      vec3 bg = texelFetch(picture, other, 0).rgb;
      float coverage = fraction(c, q, bg) * focus * (1. - smoothstep(1., 3., peak(c)));
      if (coverage > sharp) { sharp = coverage; silhouette = q; }
    }
    w *= (1. - closer) * (1. - smoothstep(.65, 1.65, a));
    w /= 1. + 2. * peak(q);
    sum += w * q;
    total += w;
  }
  vec3 filtered = limitGlint(i, last, c, r);
  float detail = mix(38., 7., smoothstep(.08, .28, contrast));
  float center = mix(detail, .95, spread) / (1. + 2. * peak(filtered));
  if (multisampled) center *= 1. - edge * smoothstep(.01, .35, total);
  vec3 small = (sum + filtered * center) / max(.0001, total + center);
  if (multisampled) {
    float glare = smoothstep(1., 3., peak(c)) * smoothstep(peak(c), 1.5 * peak(c) + .01, farPeak);
    small = mix(small, farColour, glare * available);
  }
  vec3 blurred = mix(farColour, silhouette, sharp);
  blurred = mix(blurred, border.rgb / max(.001, border.a), .075 * border.a);
  small = mix(small, farColour, .065 * beyond * available * (1. - smoothstep(.45, .75, abs(r))));
  return mix(small, blurred, farMix);
}

// A filament can cover MSAA samples without winning the resolved depth
// in a 3x3 neighbourhood. Only between agreeing, near-focus samples remove
// residual colour pointing towards a strongly defocused strand.
vec3 removeStrand(vec3 base, vec3 nearColour, ivec2 i, ivec2 last) {
  float best = 0.;
  vec3 clean = base;
  for (int j = 0; j < 2; j++) {
    ivec2 d = j == 0 ? ivec2(3,0) : ivec2(0,3);
    ivec2 p = min(i + d, last), q = max(i - d, ivec2(0));
    vec3 a = texelFetch(picture, p, 0).rgb, b = texelFetch(picture, q, 0).rgb;
    vec3 mean = .5 * (a + b);
    float error = peak(abs(a - b)), change = peak(abs(base - mean));
    float w = smoothstep(error + .003, error + .025, change) * smoothstep(.001, .02, fraction(base, nearColour, mean));
    w *= smoothstep(.1, .4, peak(abs(mean - nearColour)));
    w *= 1. - smoothstep(.9, 1.4, max(abs(atPixel(p,last)), abs(atPixel(q,last))));
    if (w > best) { best = w; clean = mean; }
  }
  return mix(base, clean, best);
}
void main() {
  ivec2 dims = textureSize(depth, 0), i = min(ivec2(at * vec2(dims)), dims - 1);
  vec2 texel = 1. / vec2(textureSize(backLayer, 0));
  vec2 p = at * vec2(dims) * .5 * texel;
  gl_FragColor = texture2D(picture, at);
  float r = radius(texture2D(depth, at).r);
  vec4 back = tent(backLayer, p, .45 * texel);
  vec4 front = tent(frontLayer, p, .48 * texel);
  // If no background was visible, extend the blurred foreground colour.
  // Never show a sharp copy through holes in the foreground coverage.
  vec3 nearColour = front.rgb / max(.001, front.a);
  vec3 behind = nearColour * (1. - back.a) + back.rgb;
  vec3 base = behind;
  if (r > -1.65) {
    float occlusion;
    vec3 small = localColour(i, dims - 1, gl_FragColor.rgb, r, back, occlusion);
    base = mix(small, behind, max(nearWeight(r), occlusion * back.a));
  }
  if (multisampled && front.a > .002 && front.a < .42) {
    // Include adjacent tiles when the search straddles a tile boundary.
    ivec2 lo = max(i - 3, ivec2(0)) / 16, hi = min(i + 3, dims - 1) / 16;
    float extent = max(max(texelFetch(reach, lo, 0).r, texelFetch(reach, hi, 0).r),
                       max(texelFetch(reach, ivec2(lo.x,hi.y), 0).r, texelFetch(reach, ivec2(hi.x,lo.y), 0).r));
    float large = smoothstep(2., 4., extent);
    if (large > 0.) {
      float sparse = smoothstep(.002, .02, front.a) * (1. - smoothstep(.19, .42, front.a));
      base = mix(base, removeStrand(base, nearColour, i, dims - 1), sparse * large);
    }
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
    const reach = {value: this._tiles.texture};
    this._gather = screen(gather, {small, closeUp, reach}, {glslVersion: GLSL3});
    this._finish = screen(finish, {...inputs, reach, backLayer: {value: this._layers.textures[0]}, frontLayer: {value: this._layers.textures[1]}},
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
      discardTarget(renderer, _small);
      renderer.autoClear = auto;
      draw(out, this._finish);
      discardTarget(renderer, _layers); discardTarget(renderer, _tiles);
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
