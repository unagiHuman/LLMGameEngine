// Clouds with a body, mist that lies in valleys, and the shadows of clouds on the land. Part of sky.js: new Sky({volumetric: true}). Pages do not import this.
//
// Three pictures are made before the scene is drawn, out of the same clouds:
//   far:   what stands in every direction behind everything, at half size. The dome of the sky shows it.
//   near:  the picture at a sixth of its size (at most 320 x 180), for 32 distances: how much light the air up to there adds and how much it lets through. Every material that takes scene.fog looks up its own distance,
//          so nothing has to know the depth of the scene: edges, glass, particles and four samples a pixel are right by themselves, and renderer.render() stays what it is.
//   shade: how much sunlight comes through the clouds, seen from above. Every material lit by a DirectionalLight looks it up.
// Haze (the fog of the sky) is laid over in the same place, before tone mapping, as it is on the dome. Plain three.js: the same in a browser. Docs: spec/js-clouds-v1.md.
import {HAZE as ROUNDS, ROUND as TURNS} from './haze.js';
import {BufferAttribute, BufferGeometry, Camera, ClampToEdgeWrapping, Color, HalfFloatType, LinearFilter, Matrix4, Mesh, NearestFilter, NoBlending, REVISION, RepeatWrapping, ShaderChunk, ShaderLib, ShaderMaterial, UniformsLib, Vector2, Vector3, Vector4, WebGL3DRenderTarget, WebGLRenderTarget} from 'three';

const TILES = [8, 4], SLICES = 32, SHAPE = 128 /* also in shapeAt */, WIDE = 512, SHADE = 512;
const same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
const AT = [0, 1, 2, 3, 4].map(() => same(new Vector4())), HAZE = same(new Color());
const target = (type, filter) => { const t = new WebGLRenderTarget(1, 1, {type, depthBuffer: false, minFilter: filter, magFilter: filter}); t.texture.generateMipmaps = false; return t; };
// These two are looked up by every material, whichever sky is drawn. (three.js does not copy the texture of a target into the uniforms of a material: so it is not told that they are.)
const NEAR = target(HalfFloatType, LinearFilter), SHADES_OF = target(undefined, LinearFilter); SHADES_OF.setSize(SHADE, SHADE); for (const t of [NEAR, SHADES_OF]) { same(t.texture); t.texture.isRenderTargetTexture = false; } let made = null; // made: whose clouds they hold

// ---------------------------------------------------------------- what every material gets
const PARS = `
#ifndef ENGINE_CLOUDS
#define ENGINE_CLOUDS
uniform highp vec4 cloudAt[5]; // on, first distance, 1 / log of the step, thickness of the haze | the picture: x, y, 1 / width, 1 / height | half a point of a tile, height of the shadows' plane | middle of the shadows, 1 / size, what comes through beyond | towards the sun
#endif
`, FOG_PARS = `${PARS}
#ifdef USE_FOG
uniform sampler2D cloudNear; uniform vec3 cloudHaze; bool cloudDone = false;
vec4 cloudTile(vec2 p, float k) { return texture2D(cloudNear, (p + vec2(mod(k, ${TILES[0]}.), floor(k / ${TILES[0]}.))) / vec2(${TILES[0]}., ${TILES[1]}.)); }
vec3 cloudOver(vec3 c, float z) {
  float h = cloudAt[0].w * z; vec3 ahead = cloudHaze;
#ifdef ENGINE_HAZE
  ahead = hazeToward(vHazeWay, ahead);
#endif
  c = mix(ahead, c, exp(-h * h));
  float k = z > cloudAt[0].y ? min(1. + log(z / cloudAt[0].y) * cloudAt[0].z, ${SLICES}.) : z / cloudAt[0].y; if (k <= 0.) return c;
  vec2 p = clamp((gl_FragCoord.xy - cloudAt[1].xy) * cloudAt[1].zw, cloudAt[2].xy, 1. - cloudAt[2].xy); float i = floor(k), f = k - i;
  vec4 a = i < 1. ? vec4(0., 0., 0., 1.) : cloudTile(p, i - 1.), b = f > 0. ? cloudTile(p, i) : a; a = mix(a, b, f); return c * a.a + a.rgb;
}
#endif
`, SHADE_PARS = `${PARS}
uniform sampler2D cloudShade;
float cloudLight(vec3 p) { if (cloudAt[0].x < .5) return 1.; vec3 w = ((p - viewMatrix[3].xyz) * mat3(viewMatrix)) / dot(viewMatrix[0].xyz, viewMatrix[0].xyz), s = cloudAt[4].xyz; float up = cloudAt[2].z - w.y; vec2 q = (w.xz + s.xz / max(s.y, .12) * max(up, 0.) - cloudAt[3].xy) * cloudAt[3].z; vec2 e = smoothstep(.42, .5, abs(q)); return mix(mix(texture2D(cloudShade, q + .5).r, cloudAt[3].w, max(e.x, e.y)), 1., clamp(-up / 600., 0., 1.)); }
`;
const INFO = 'getDirectionalLightInfo( directionalLight, directLight );'; let hookedUp = false;
function hook() {
  if (hookedUp) return; if (REVISION !== '174' || !ShaderChunk.lights_fragment_begin.includes(INFO)) throw Object.assign(Error(`SKY_THREE: volumetric needs the shaders of three.js r174, this is r${REVISION}`), {code: 'SKY_THREE'}); hookedUp = true;
  const c = ShaderChunk; c.fog_pars_fragment += FOG_PARS; c.lights_pars_begin = SHADE_PARS + c.lights_pars_begin; c.lights_fragment_begin = c.lights_fragment_begin.replace(INFO, INFO + '\n\t\tdirectLight.color *= cloudLight( geometryPosition );');
  c.opaque_fragment += '\n#ifdef USE_FOG\n\tif ( cloudAt[ 0 ].x > .5 ) { gl_FragColor.rgb = cloudOver( gl_FragColor.rgb, vFogDepth ); cloudDone = true; }\n#endif';
  // a shader of the page's own that has only the fog of three.js: there the colours are those of the canvas already
  c.fog_fragment = `#ifdef USE_FOG\n\tif ( cloudAt[ 0 ].x > .5 ) { if ( ! cloudDone ) { vec3 air = cloudOver( vec3( 0. ), vFogDepth ), left = cloudOver( vec3( 1. ), vFogDepth ) - air; float much = clamp( 1. - left.g, 0., 1. ); air /= max( much, 1e-4 );\n#if defined( TONE_MAPPING )\n\t\tvec3 seen = toneMapping( air );\n#else\n\t\tvec3 seen = air;\n#endif\n\t\tgl_FragColor.rgb = mix( gl_FragColor.rgb, linearToOutputTexel( vec4( seen, 1. ) ).rgb, much ); } } else {\n#endif\n${c.fog_fragment}\n#ifdef USE_FOG\n\t}\n#endif`;
  const all = {cloudAt: {value: AT}, cloudNear: {value: NEAR.texture}, cloudHaze: {value: HAZE}, cloudShade: {value: SHADES_OF.texture}}; for (const u of [UniformsLib.fog, UniformsLib.lights, ...Object.values(ShaderLib).map(s => s.uniforms).filter(u => u.fogColor || u.directionalLights)]) Object.assign(u, all);
}

// ---------------------------------------------------------------- the clouds
const TRIANGLE = 'varying vec2 at; void main() { at = position.xy * .5 + .5; gl_Position = vec4(position.xy, 0., 1.); }';
// r: lumps with smooth hollows between them, g: finer lumps. WIDE_ONE: one flat picture, wide and soft, for where there are clouds at all. It goes round without a seam in all three directions.
const SHAPES = `
varying vec2 at; uniform float layer;
uvec3 mixed(uvec3 v) { v = v * 1664525u + 1013904223u; v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y; v ^= v >> 16u; v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y; return v; }
vec3 chance(vec3 c, float n) { return vec3(mixed(uvec3(mod(c + .5, n)) + uvec3(uint(n) * 7u)) >> 8u) / 16777215.; }
float lumps(vec3 p, float n) { p *= n; vec3 i = floor(p), f = p - i; float d = 9.; for (int z = -1; z < 2; z++) for (int y = -1; y < 2; y++) for (int x = -1; x < 2; x++) { vec3 o = vec3(x, y, z), r = o + chance(i + o + n, n) - f; d = min(d, dot(r, r)); } return 1. - min(sqrt(d), 1.); }
float slope(vec3 c, vec3 f, vec3 o, float n) { return dot(chance(c + o + n, n) * 2. - 1., f - o); }
float waves(vec3 p, float n) { p *= n; vec3 i = floor(p), f = p - i, u = f * f * f * (f * (f * 6. - 15.) + 10.); vec2 e = vec2(0., 1.);
  return mix(mix(mix(slope(i, f, e.xxx, n), slope(i, f, e.yxx, n), u.x), mix(slope(i, f, e.xyx, n), slope(i, f, e.yyx, n), u.x), u.y), mix(mix(slope(i, f, e.xxy, n), slope(i, f, e.yxy, n), u.x), mix(slope(i, f, e.xyy, n), slope(i, f, e.yyy, n), u.x), u.y), u.z); }
void main() {
#ifdef WIDE_ONE
  vec3 q = vec3(at, .37); gl_FragColor = vec4(.5 + .8 * (waves(q, 4.) + .5 * waves(q, 9.) + .28 * waves(q, 19.)), 0., 0., 1.); return;
#endif
  vec3 p = vec3(at, layer); float w = clamp(.5 + .9 * (waves(p, 4.) + .5 * waves(p, 8.) + .25 * waves(p, 16.)), 0., 1.), a = lumps(p, 4.) * .625 + lumps(p, 8.) * .25 + lumps(p, 16.) * .125, b = lumps(p, 8.) * .625 + lumps(p, 16.) * .25 + lumps(p, 32.) * .125;
  gl_FragColor = vec4(clamp((w - (1. - a)) / max(a, 1e-3) * .7 + a * .45, 0., 1.), b, 0., 1.);
}`;
const CLOUDS = `
precision highp sampler3D;
#include <common>
varying vec2 at; uniform sampler3D shape; uniform sampler2D wide; uniform vec4 layer, mist; // layer: base, thickness, how much of the sky, how thick | mist: top, how soft it ends, how thick, unevenness
uniform vec4 blown; uniform vec3 toSun, sunColor, skyTop, skyLow, hazeColor; uniform float hazy; vec3 ahead; // blown: metres the wind has carried the clouds (xy) and the mist (zw)
const float ROUND = 1. / 12.7e6, SHADED = .45;
float size() { return clamp(layer.y / 900., .15, 2.); } // thin clouds are small ones
float amount(vec2 q) { q += blown.xy; float k = textureLod(wide, q / (14000. * sqrt(size())), 0.).r, e = mix(.76, .0, layer.z); return smoothstep(e, e + .3, k); }
// The noise lies aslant, and its points are joined softly: straight joints along the axes would show as corners. All three axes rise by 35 degrees: along a level one the rows of the noise would meet at the horizon and show as a seam.
const mat3 ASLANT = mat3(.8165, -.4082, -.4082, .5774, .5774, .5774, 0., .7071, -.7071);
vec4 shapeAt(vec3 p) { p = p * 128. - .5; vec3 i = floor(p), f = p - i; return textureLod(shape, (i + mix(f, f * f * (3. - 2. * f), .7) + .5) / 128., 0.); }
/** How much cloud is in a metre of air: p in the world, y already bent with the earth. */
float cloudIn(vec3 p, bool fine) {
  float h = (p.y - layer.x) / layer.y; if (h <= 0. || h >= 1.) return 0.; float c = amount(p.xz); if (c <= .01) return 0.;
  vec3 q = vec3(p.xz + blown.xy + h * layer.y * .2, p.y).xzy / size(); q = ASLANT * q; float s = shapeAt(q / 2600.).r, tall = mix(.3, 1., c * c), g = smoothstep(0., .1, h) * (1. - smoothstep(tall * .45, tall, h)), d = clamp((s * g - (1. - c) * .82) / max(1. - (1. - c) * .82, .05), 0., 1.) * mix(.6, 1., c); d = max(d, g * .5 * smoothstep(.8, 1., layer.z)); if (d <= 0.) return 0.;
  if (fine) { vec3 r = q + vec3(blown.x, -blown.x * .3, blown.y) * .25 / size(); float w = shapeAt(r / 720.).g * .6 + textureLod(shape, r / 210., 0.).g * .4; w = mix(1. - w, w, clamp(h * 5., 0., 1.)); d = clamp(d - (1. - d) * (1. - w) * .62, 0., 1.); } else d = clamp(d - (1. - d) * .25, 0., 1.);
  return smoothstep(0., .3, d) * layer.w;
}
float mistIn(vec3 p) { if (mist.z <= 0. || p.y > mist.x + mist.y) return 0.; vec3 q = vec3(p.x + blown.z, p.y * 1.6, p.z + blown.w); float n = textureLod(shape, q / 420., 0.).r * .6 + textureLod(shape, q / 130., 0.).g * .4, top = mist.x + (n - .5) * mist.y * 1.4 * mist.w; return mist.z * (1. - smoothstep(top - mist.y, top + mist.y * .3, p.y)) * mix(1., clamp(n * 2.2 - .35, .12, 1.7), mist.w); }
float phase(float c, float g) { return (1. - g * g) / (12.56637 * pow(max(1. + g * g - 2. * g * c, 1e-4), 1.5)); }
/** Sunlight that is thrown about in a cloud comes further than light that goes straight: three terms, each weaker, wider and longer. */
vec3 sunIn(float deep, float c) { float sum = 0., a = 1., b = 1., g = 1.; for (int i = 0; i < 3; i++) { sum += b * exp(-deep * a) * mix(phase(c, .78 * g), phase(c, -.25 * g), .35); a *= .28; b *= .62; g *= .5; } return sunColor * sum * 2.3; }
float towardsSun(vec3 p) { float deep = 0., step = layer.y * .06, t = 0.; for (int i = 0; i < 3; i++) { deep += cloudIn(p + toSun * (t + step * .5), i < 1) * step; t += step; step *= 2.7; } return deep; }
struct Air { vec3 light; float left; }; float thick = 0., sunny = -1.; // thick: cloud in a metre at the last step | how deep the light has come: every second step takes that of the one before
/** One step of d metres, t metres from the eye. */
void go(inout Air a, vec3 p, float d, float t, float c, bool fog, bool cloud) {
  float k = cloud ? cloudIn(p, t < 7000.) : 0., m = fog ? mistIn(p) : 0.; thick = k; if (k + m <= 1e-7) return; float gone = exp(-(k + m) * d); vec3 light = vec3(0.);
  if (k > 0.) { float h = clamp((p.y - layer.x) / layer.y, 0., 1.); if (sunny < 0.) sunny = towardsSun(p); light += k * (sunIn(sunny, c) + mix(skyLow * .55, skyTop, .3 + .7 * h) / (1. + (1. - h) * k / layer.w * 1.3)); }
  if (m > 0.) { float deep = mist.z * max(mist.x - p.y, 0.) / max(toSun.y, .08); light += m * (sunColor * (exp(-deep * .5) * phase(c, .72) + .4 * exp(-deep * .12) * phase(c, .2)) * 1.6 + mix(skyLow, skyTop, .7) * mix(.75, 1., exp(-deep * .2))); }
  light /= k + m; float f = hazy * t; light = mix(ahead, light, exp(-f * f)); a.light += a.left * (1. - gone) * light; a.left *= gone;
}
uniform sampler2D shades; uniform vec4 beams; // beams: middle of the shadows (x, z), 1 / size, how much the air scatters
/** Sunlight in the air under the clouds. Between 0 and 1: where the sun comes through. */
float open(vec3 p) { vec2 q = (p.xz + toSun.xz / max(toSun.y, .12) * max(layer.x - p.y, 0.) - beams.xy) * beams.z, e = smoothstep(.4, .5, abs(q)); return mix(textureLod(shades, q + .5, 0.).r, 1. - layer.z * .85, max(e.x, e.y)); }
void beam(inout Air a, vec3 p, float d, float t, float c) { if (p.y > layer.x) return; float f = hazy * t, gone = 1. - exp(-beams.w * exp(-max(p.y, 0.) / 1400. - f * f) * d); a.light += a.left * gone * (ahead * SHADED + open(p) * sunColor * (1.5 * phase(c, .62) + .5 * phase(c, .1))); a.left *= 1. - gone; } // in the shadow the air is darker than the haze behind it
uniform mat4 unproject; vec3 begin, end;
void look(vec2 p) { vec4 a = unproject * vec4(p * 2. - 1., -1., 1.), b = unproject * vec4(p * 2. - 1., 1., 1.); begin = a.xyz / a.w; end = b.xyz / b.w; }
`;
const AHEAD = way => `ahead = hazeColor;
#ifdef HAZE_ROUND
  ahead = hazeToward(${way}, hazeColor);
#endif
`;
const FAR = `#ifdef HAZE_ROUND
${ROUNDS}
#endif
${CLOUDS}
/** Where a way that starts at height y and climbs with up crosses the height h of the round earth: both places, or -1. */
vec2 crosses(float y, float up, float h) { float a = (1. - up * up) * ROUND + 1e-12, q = up * up + 4. * a * (h - y); if (q < 0.) return vec2(-1.); q = sqrt(q); return vec2(-up - q, -up + q) / (2. * a); }
void through(inout Air air, vec3 d, float from, float to, int n, float shift) {
  float c = dot(d, toSun), each = (to - from) / float(n); for (int i = 0; i < n; i++) { float t = from + (float(i) + shift) * each; vec3 p = begin + d * t; p.y += t * t * (1. - d.y * d.y) * ROUND; go(air, p, each, t, c, true, false); if (air.left < .008) { air.left = 0.; break; } }
}
/** The air under the clouds, from the eye on: steps that grow. */
void under(inout Air air, vec3 d, float to, float shift) { float c = dot(d, toSun), before = 0.; for (int i = 0; i < 28; i++) { float f = (float(i) + 1.) / 28., next = to * f * f, t = mix(before, next, shift); vec3 p = begin + d * t; p.y += t * t * (1. - d.y * d.y) * ROUND; beam(air, p, next - before, t, c); before = next; } }
/** Through the clouds: long steps where there are none, short ones inside. */
void along(inout Air air, vec3 d, float from, float to, float shift) {
  float c = dot(d, toSun), wide = clamp((to - from) / 22., 70., 420.), fine = clamp(wide * .16, 14., 45.), t = from + shift * min(fine, from == 0. ? 4. : fine); int none = 0, deep = 0; bool in_ = from == 0.;
  for (int i = 0; i < STEPS * 2 && t < to; i++) { float each = max(fine * (1. + float(i) * .045), t * .0075); if (in_) { each *= min(1., .2 + .13 * float(deep++)); each = min(each, max(THIN / max(thick, 1e-4), t * .003)); } // short at the skin, or its steps are seen as ribs
    vec3 p = begin + d * t; p.y += t * t * (1. - d.y * d.y) * ROUND;
    if (!in_ || (deep & 1) == 1) sunny = -1.; if (!in_) { if (cloudIn(p, false) > 0.) { in_ = true; none = deep = 0; thick = 0.; float back = max(wide, each), a = 0., b = 1.; for (int n = 0; n < 4; n++) { float m = (a + b) * .5; vec3 q = begin + d * (t - back * (1. - m)); q.y += t * t * (1. - d.y * d.y) * ROUND; if (cloudIn(q, false) > 0.) b = m; else a = m; } t = max(t - back * (1. - a), from) + shift * each * .2; } else t += max(wide, each); continue; }
    float before = air.left; go(air, p, each, t, c, false, true); if (air.left < .03) { air.left = 0.; break; } if (air.left == before) { if (++none > 5) in_ = false; } else none = 0; t += each; }
}
float order() { ivec2 p = ivec2(gl_FragCoord.xy) & 1; return (float(((p.x ^ p.y) << 1) | p.y) + .5) / 4.; }
void main() {
  look(at); vec3 d = normalize(end - begin); ${AHEAD('d')}  float y = begin.y, low = layer.x, high = layer.x + layer.y, from = -1., to = -1., shift = order(); Air air = Air(vec3(0.), 1.);
  vec2 a = crosses(y, d.y, low), b = crosses(y, d.y, high);
  if (y < low) { from = a.y; to = b.y; } else if (y <= high) { from = 0.; to = a.x > 0. ? a.x : b.y; } else if (b.x > 0.) { from = b.x; to = a.x > 0. ? a.x : b.y; }
  bool clouds = layer.z > .005 && from >= 0. && to > from && from < 60000.; to = min(to, from + 9000.);
  float m0 = 0., m1 = -1., top = mist.x + mist.y; if (mist.z > 0.) { vec2 t = crosses(y, d.y, top); if (y < top) m1 = t.y; else if (t.x > 0.) { m0 = t.x; m1 = t.y; } m1 = min(m1, m0 + min(6. / mist.z, 8000.)); }
  if (beams.w > 0. && y < low) under(air, d, min(from >= 0. ? from : 9000., 9000.), shift);
  bool first = m1 > m0 && (!clouds || m0 <= from); if (first) through(air, d, m0, m1, 14, shift); if (clouds && air.left > .008) along(air, d, from, to, shift); if (!first && m1 > m0 && air.left > .008) through(air, d, m0, m1, 14, shift);
  gl_FragColor = vec4(min(air.light, vec3(1e3)), air.left);
}`;
// the 4 different beginnings become one
const JOIN = 'varying vec2 at; uniform sampler2D raw; uniform vec2 texel; void main() { vec4 sum = vec4(0.); for (int y = -1; y < 2; y++) for (int x = -1; x < 2; x++) sum += texture2D(raw, at + vec2(x, y) * texel) * float((2 - abs(x)) * (2 - abs(y))); gl_FragColor = sum / 16.; }';
const TILE = `vec2 whole = at * vec2(${TILES[0]}., ${TILES[1]}.), tile = floor(whole), here = whole - tile; float k = tile.x + tile.y * ${TILES[0]}.;`;
const PARTS = `#ifdef HAZE_ROUND
${ROUNDS}
#endif
${CLOUDS}
uniform vec4 reach; uniform vec2 ends; // first distance, step | near and far of the camera
float edge(float k) { return k < 1. ? 0. : reach.x * pow(reach.y, k - 1.); }
void main() {
  ${TILE} look(here); vec3 way = end - begin; ${AHEAD('way')}  float z0 = max(edge(k), ends.x), z1 = max(edge(k + 1.), ends.x), far = length(way) / (ends.y - ends.x), c = dot(normalize(way), toSun); Air air = Air(vec3(0.), 1.); if (z1 > z0) {
  if (beams.w > 0.) for (int i = 0; i < 2; i++) { float z = mix(z0, z1, (float(i) + .5) / 2.), t = z * far; vec3 p = begin + way * (z - ends.x) / (ends.y - ends.x); beam(air, p, (z1 - z0) * far / 2., t, c); }
  vec3 u = normalize(way), a = begin + way * (z0 - ends.x) / (ends.y - ends.x), b = begin + way * (z1 - ends.x) / (ends.y - ends.x); float lo = min(a.y, b.y), hi = max(a.y, b.y) + z1 * z1 * far * far * ROUND; bool cloud = layer.z > .005 && hi > layer.x && lo < layer.x + layer.y, fog = mist.z > 0. && lo < mist.x + mist.y;
  if (cloud || fog) for (int i = 0; i < 4; i++) { float z = mix(z0, z1, (float(i) + .5) / 4.), t = z * far; vec3 p = begin + way * (z - ends.x) / (ends.y - ends.x); if ((i & 1) == 0) sunny = -1.; p.y += t * t * (1. - u.y * u.y) * ROUND; go(air, p, (z1 - z0) * far / 4., t, c, fog, cloud); } }
  gl_FragColor = vec4(min(air.light, vec3(1e3)), air.left);
}`;
const SUM = `
varying vec2 at; uniform sampler2D raw;
void main() { ${TILE} ivec2 size = textureSize(raw, 0) / ivec2(${TILES[0]}, ${TILES[1]}), p = ivec2(here * vec2(size)); vec4 a = vec4(0., 0., 0., 1.); for (int i = 0; i <= int(k); i++) { vec4 s = texelFetch(raw, p + size * ivec2(i % ${TILES[0]}, i / ${TILES[0]}), 0); a.rgb += a.a * s.rgb; a.a *= s.a; } gl_FragColor = a; }`;
const SHADES = `${CLOUDS}
uniform vec3 middle; // x, z, metres on a side
void main() { vec3 s = toSun; s.y = max(s.y, .12); s /= s.y; vec3 p = vec3(middle.x + (at.x - .5) * middle.z, layer.x, middle.y + (at.y - .5) * middle.z); float deep = 0., d = layer.y / 10.; for (int i = 0; i < 10; i++) deep += cloudIn(p + s * (float(i) + .5) * d, false) * d; deep *= length(s); gl_FragColor = vec4(vec3(.68 * exp(-deep * .7) + .32 * exp(-deep * .06)), 1.); }`;

const ease = (a, b, x) => { const t = Math.min(1, Math.max(0, (x - a) / (b - a))); return t * t * (3 - 2 * t); }, _size = new Vector2(), _view = new Vector4();
/** What Sky keeps when it is volumetric. */
export class Clouds {
  constructor(settings) {
    hook(); this.settings = settings; this.blown = new Vector4(settings.seed * 1371 % 17000, settings.seed * 2913 % 17000, 0, 0); this.renderer = null; this.key = ''; this.on = true; this.middle = new Vector3(0, 0, 16000);
    const v = value => ({value}); this.uniforms = {shape: v(null), wide: v(null), layer: v(new Vector4()), mist: v(new Vector4()), blown: v(this.blown), toSun: v(new Vector3(0, 1, 0)), sunColor: v(new Color()), skyTop: v(new Color()), skyLow: v(new Color()), hazeColor: v(new Color()), hazy: v(0), shades: v(null), beams: v(new Vector4()), unproject: v(new Matrix4())};
    const round = settings.hazeSun ? {HAZE_ROUND: ''} : {}; if (settings.hazeSun) this.uniforms.hazeRound = v(TURNS);
    this.far = v(null); this.size = v(new Vector4()); const g = this.geometry = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([-1, -1, 0, 3, -1, 0, -1, 3, 0]), 3)); this._mesh = new Mesh(g); this._mesh.frustumCulled = false; this._camera = new Camera();
    const pass = (fragmentShader, uniforms, defines = {}) => new ShaderMaterial({vertexShader: TRIANGLE, fragmentShader, uniforms, defines, depthTest: false, depthWrite: false, blending: NoBlending, toneMapped: false});
    this._raw = target(HalfFloatType, NearestFilter); this._far = target(HalfFloatType, LinearFilter); this._parts = target(HalfFloatType, NearestFilter); this._wide = target(HalfFloatType, LinearFilter); this._wide.setSize(WIDE, WIDE); this._wide.texture.wrapS = this._wide.texture.wrapT = RepeatWrapping; this.uniforms.wide.value = this._wide.texture; this.uniforms.shades.value = SHADES_OF.texture; this.far.value = this._far.texture;
    this._passes = {shapes: pass(SHAPES, {layer: v(0)}), wide: pass(SHAPES, {layer: v(0)}, {WIDE_ONE: ''}), far: pass(FAR, this.uniforms, {STEPS: settings.cloudSteps, THIN: '.35', ...round}), join: pass(JOIN, {raw: v(this._raw.texture), texel: v(new Vector2())}), parts: pass(PARTS, {...this.uniforms, reach: v(new Vector4()), ends: v(new Vector2())}, round), sum: pass(SUM, {raw: v(this._parts.texture)}), shade: pass(SHADES, {...this.uniforms, shades: v(null), middle: v(this.middle)})};
    // The first and the last thing of the scene: between them the materials see these clouds, elsewhere none.
    const none = new BufferGeometry(); none.setAttribute('position', new BufferAttribute(new Float32Array(9), 3)); none.setDrawRange(0, 0); const plain = more => new ShaderMaterial({vertexShader: 'void main() { gl_Position = vec4(0.); }', fragmentShader: 'void main() { gl_FragColor = vec4(0.); }', depthTest: false, depthWrite: false, colorWrite: false, ...more});
    this.first = new Mesh(none, plain()); this.last = new Mesh(none, plain({transparent: true})); for (const [m, order] of [[this.first, -1e9], [this.last, 1e9]]) { m.frustumCulled = false; m.renderOrder = order; m.raycast = () => {}; m.name = 'clouds'; }
    this.first.onBeforeRender = (renderer, scene, camera) => this._make(renderer, camera); this.last.onAfterRender = () => { AT[0].x = 0; };
  }
  /** Every frame, from Sky.update: the weather and the light. */
  set(sky, seconds) {
    const u = this.uniforms, s = this.settings, w = sky.weather, a = sky.uniforms, [wx, wz] = s.windTo, l = Math.hypot(wx, wz) || 1, pace = w.wind * seconds; this.blown.x = (this.blown.x - wx / l * pace * 2.5) % 1.274e6; this.blown.y = (this.blown.y - wz / l * pace * 2.5) % 1.274e6; this.blown.z = (this.blown.z - wx / l * pace * .5) % 5460; this.blown.w = (this.blown.w - wz / l * pace * .5) % 5460;
    const grey = a.grey.value; u.layer.value.set(s.cloudBase, s.cloudHeight, w.clouds, .05 + .03 * grey); u.mist.value.set(sky.mistTop, s.mistSoft, .03 * w.mist ** 1.5, .75); u.toSun.value.copy(sky._ward); const sun = u.sunColor.value.copy(sky._ward === sky.moonward ? a.moonlight.value : a.sunlight.value).multiplyScalar(1 - w.fog * .85);
    u.skyTop.value.copy(sky.ambient.color).multiplyScalar(1 / Math.PI / 1.5); u.skyLow.value.copy(sky.ambient.groundColor).multiplyScalar(1 / Math.PI); const flash = a.sky.value.w; if (flash > 0) { u.skyTop.value.addScalar(flash * 1.6); u.skyLow.value.addScalar(flash * .9); } u.hazeColor.value.copy(a.haze.value); u.hazy.value = sky.fog.density * .16;
    this.haze = sky.fog.density; this.version = `${sky.seconds} ${sky.time} ${sun.r} ${w.clouds} ${w.mist} ${w.fog} ${sky.mistTop}`;
  }
  _draw(pass, target) { const {renderer} = this; this._mesh.material = this._passes[pass]; renderer.setRenderTarget(target); renderer.render(this._mesh, this._camera); }
  _make(renderer, camera) {
    if (!this.on) { AT[0].x = 0; return; } const view = renderer.getCurrentViewport(_view), key = `${this.version} ${view.x} ${view.y} ${view.z} ${view.w} ${camera.matrixWorld.elements} ${camera.projectionMatrix.elements}`, u = this.uniforms, reach = this._passes.parts.uniforms.reach.value, most = Math.min(camera.far, 24000), first = 4, step = Math.max(most / first, 2) ** (1 / (SLICES - 1));
    if (key !== this.key || renderer !== this.renderer || made !== this) {
      const out = renderer.getRenderTarget(), face = renderer.getActiveCubeFace(), level = renderer.getActiveMipmapLevel(), auto = renderer.autoClear, xr = renderer.xr.enabled; renderer.autoClear = false; renderer.xr.enabled = false; AT[0].x = 0;
      try {
        if (renderer !== this.renderer) { this.renderer = renderer; this._shapes?.dispose(); const t = this._shapes = new WebGL3DRenderTarget(SHAPE, SHAPE, SHAPE, {depthBuffer: false, minFilter: LinearFilter, magFilter: LinearFilter, generateMipmaps: false}); t.texture.wrapS = t.texture.wrapT = t.texture.wrapR = RepeatWrapping; this._mesh.material = this._passes.shapes; for (let i = 0; i < SHAPE; i++) { this._passes.shapes.uniforms.layer.value = (i + .5) / SHAPE; renderer.setRenderTarget(t, i); renderer.render(this._mesh, this._camera); } u.shape.value = t.texture; this._draw('wide', this._wide); }
        const fit = (t, w, h) => { if (t.width !== w || t.height !== h) t.setSize(w, h); }, s = this.settings.cloudSize * Math.min(1, Math.sqrt(2073600 / (view.z * view.w))), w = Math.max(4, Math.round(view.z * s)), h = Math.max(4, Math.round(view.w * s)), part = Math.min(1 / 6, Math.sqrt(57600 / (view.z * view.w))), nw = Math.max(8, Math.round(view.z * part)), nh = Math.max(8, Math.round(view.w * part));
        fit(this._raw, w, h); fit(this._far, w, h); fit(this._parts, nw * TILES[0], nh * TILES[1]); fit(NEAR, nw * TILES[0], nh * TILES[1]); u.unproject.value.multiplyMatrices(camera.matrixWorld, camera.projectionMatrixInverse); this._passes.join.uniforms.texel.value.set(1 / w, 1 / h); this._passes.parts.uniforms.ends.value.set(camera.near, camera.far); reach.set(first, step, 0, 0);
        const e = camera.matrixWorld.elements, dot = this.middle.z / SHADE; this.middle.x = Math.round(e[12] / dot) * dot; this.middle.y = Math.round(e[14] / dot) * dot; const l = u.layer.value.z; u.beams.value.set(this.middle.x, this.middle.y, 1 / this.middle.z, this.settings.beams * 6.5e-5 * ease(.3, .6, l) * (1 - ease(.85, 1, l)));
        this._draw('shade', SHADES_OF); this._draw('far', this._raw); this._draw('join', this._far); this._draw('parts', this._parts); this._draw('sum', NEAR);
      } finally { renderer.setRenderTarget(out, face, level); renderer.autoClear = auto; renderer.xr.enabled = xr; } this.key = key; made = this;
    }
    this.size.value.set(view.x, view.y, 1 / view.z, 1 / view.w); HAZE.copy(u.hazeColor.value); const c = u.layer.value.z;
    AT[0].set(1, first, 1 / Math.log(step), this.haze); AT[1].copy(this.size.value); AT[2].set(.5 * TILES[0] / NEAR.width, .5 * TILES[1] / NEAR.height, u.layer.value.x, 0); AT[3].set(this.middle.x, this.middle.y, 1 / this.middle.z, 1 - c * .85); AT[4].copy(u.toSun.value);
  }
  dispose() { for (const t of [this._raw, this._far, this._parts, this._shapes, this._wide]) t?.dispose(); for (const m of [...Object.values(this._passes), this.first.material, this.last.material]) m.dispose(); this.geometry.dispose(); this.first.geometry.dispose(); AT[0].x = 0; if (made === this) { made = null; NEAR.dispose(); SHADES_OF.dispose(); } }
}
