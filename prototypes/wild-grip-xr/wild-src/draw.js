// Draws the restaurant with WebGL 2 from the lists the game hands over, in the order and with the light of the engine:
// shadow, optional depth prepass, solid things, a copy of them, clear things, tones, smooth edges, words.
// Pictures lie in memory with their upper row first, as in the engine, so that the materials see the same slopes and places; only the last step turns them over.
'use strict';
const FRAME = `
layout(std140) uniform Frame { mat4 f_eyeView; mat4 f_sunView; vec4 f_eye; vec4 f_way; vec4 f_toSun; vec4 f_sun; vec4 f_tone; vec4 f_depth; vec4 f_lamps[32]; };`;
const HEAD = `#version 300 es
precision highp float; precision highp int; precision highp sampler2D; precision highp samplerCube;`;
// The hand controls only a small neighbourhood of the *current* sample.
// Remove the snapshot blend there too, so pulling the newest sample toward
// the hand doesn't leave half of the previous sample's delay at the grip.
const GRIP = `
#ifdef XR_GRIP
uniform vec4 u_grip;
uniform vec3 u_pull;
float gripWeight(vec3 root) {
  return 1.0 - smoothstep(0.12, 1.0, length(root - u_grip.xyz) * u_grip.w);
}
#endif
`;
// All three geometry passes must produce identical clip positions. Keep UVs
// and colours from the new sample: the materials also use them as discrete IDs.
const POSE = GRIP + `
layout(location=0) in vec3 position;
#ifdef SNAPSHOTS
layout(location=4) in vec3 priorPosition;
uniform float u_blend;
vec3 posed(vec3 previous, vec3 current) {
  return u_blend >= 1.0 ? current : mix(previous, current, u_blend);
}
#define POSITION posed(priorPosition, position)
#else
#define POSITION position
#endif
uniform mat4 u_world;
vec4 worldPosition() {
  vec4 w = u_world * vec4(POSITION, 1.0);
#ifdef XR_GRIP
  if (u_grip.w > 0.0) {
    vec3 now = (u_world * vec4(position, 1.0)).xyz;
    w.xyz = mix(w.xyz, now + u_pull, gripWeight(now));
  }
#endif
  return w;
}
`;
const VERTEX = HEAD + FRAME + POSE + `
layout(location=1) in vec3 normal; layout(location=2) in vec2 uv; layout(location=3) in vec4 color;
#ifdef SNAPSHOTS
layout(location=5) in vec3 priorNormal;
#define NORMAL posed(priorNormal, normal)
#else
#define NORMAL normal
#endif
uniform mat3 u_turn; out vec3 i_world, i_normal; out vec2 i_uv; out vec4 i_color; invariant gl_Position;
void main() { vec4 w = worldPosition(); i_world = w.xyz; i_normal = u_turn * NORMAL; i_uv = uv; i_color = color; vec4 c = f_eyeView * vec4(w.xyz, 1.0); gl_Position = vec4(c.xy, 2.0 * c.z - c.w, c.w); }`;
const DEPTH_VERTEX = shadow => HEAD + FRAME + POSE + `
invariant gl_Position;
void main() { vec4 w = worldPosition(); vec4 c = ${shadow ? 'f_sunView' : 'f_eyeView'} * vec4(w.xyz, 1.0); gl_Position = vec4(c.xy, 2.0 * c.z - c.w, c.w); }`;
const NOTHING = HEAD + 'void main() {}';
// One instance is a triangle of leather. Each row of the static float
// texture holds the local guides for that triangle, four texels per hair.
// The three passes use the same construction and the same snapshot phase.
const HAIR_VERTEX = pass => HEAD + FRAME + GRIP + `
uniform sampler2D u_guides;
uniform mat4 u_world;
invariant gl_Position;
layout(location=0) in vec4 base0;
layout(location=1) in vec4 edge1;
layout(location=2) in vec4 edge2;
layout(location=3) in vec4 tangent;
layout(location=4) in vec4 faceUp;
layout(location=5) in vec4 smoothUp;
layout(location=6) in vec4 clear1;
layout(location=7) in vec4 clear2;
#ifdef SNAPSHOTS
uniform float u_blend;
layout(location=8) in vec4 oldBase;
layout(location=9) in vec4 oldE1;
layout(location=10) in vec4 oldE2;
layout(location=11) in vec4 oldT;
layout(location=12) in vec4 oldN;
layout(location=13) in vec4 oldUp;
layout(location=14) in vec4 oldC1;
layout(location=15) in vec4 oldC2;
#else
// Browser WebGL requires a non-instanced input. Only the XR host pairs poses.
layout(location=8) in float cornerIndex;
#endif
${pass === 'lit' ? 'uniform mat3 u_turn; out vec3 i_world, i_normal; out vec2 i_uv; out vec4 i_color;' : ''}

float clearance(int blade, float first, vec4 low, vec4 high) {
  // The 14-hair coat packs its last ten clearances in pairs of 12 bits.
  if (blade >= 4 && textureSize(u_guides, 0).x > 36) {
    int pair = (blade - 4) / 2;
    int bits = int(pair == 0 ? low.w : high[pair - 1]);
    return float((bits >> (12 * (blade & 1))) & 4095) / 4095.0;
  }
  if (blade == 0) return first;
  return blade < 5 ? low[blade - 1] : high[blade - 5];
}

vec3 hairPoint(int blade, int corner, vec4 guide, vec4 tip, vec3 spread,
    vec4 origin, vec4 e, vec4 h, vec4 along, vec4 normal, vec4 up, vec4 lo, vec4 hi,
    out vec3 shine, out float tone) {
  vec3 across = cross(normal.xyz, along.xyz);
  vec3 d = tip.xyz;
  float reach = tip.w >= 1.0 ? origin.w : e.w;
  float burnt = abs(along.w);
  tone = guide.z;
  if (burnt > 0.02) {
    if (along.w < 0.0) {
      reach *= 1.0 - burnt * (0.63 + 0.24 * guide.x);
      d.y += d.x * (guide.w * 3.1 + guide.y - 0.5) * burnt;
      d.z += 0.0024 * burnt * guide.x;
      float soot = min(1.0, (1.05 + 0.28 * guide.y) * burnt);
      tone = normal.w > 0.0 ? tone + 2.0 * roundEven(16.0 * soot) : -2.0 - soot;
    } else {
      reach *= 1.0 - 0.78 * burnt * (0.7 + 0.3 * tone);
      tone = -min(1.0, burnt * 1.3);
    }
  }
  if (tone >= 0.0) tone += normal.w;
  shine = up.xyz + across * guide.w;
  vec3 root = origin.xyz + e.xyz * guide.x + h.xyz * guide.y;
  vec3 wide = along.xyz * spread.x + across * spread.y + normal.xyz * spread.z;
  vec3 p = corner == 1
    ? root + (along.xyz * d.x + across * d.y + normal.xyz * d.z) * (reach * h.w)
    : (corner == 0 ? root - wide : root + wide);
  float left = clearance(blade, up.w, lo, hi);
  if (left < 1.0) p = mix(((root - wide) + (root + wide)) * 0.5, p, left);
  return p;
}
void main() {
#ifdef SNAPSHOTS
  int vertex = gl_VertexID;
#else
  int vertex = int(cornerIndex);
#endif
  int blade = vertex / 3, corner = vertex % 3;
  ivec2 at = ivec2(blade * 4, gl_InstanceID);
  vec4 guide = texelFetch(u_guides, at, 0);
  vec4 tip = texelFetch(u_guides, at + ivec2(1, 0), 0);
  vec3 spread = texelFetch(u_guides, at + ivec2(2, 0), 0).xyz;
  vec3 shine; float tone;
  vec3 p = hairPoint(blade, corner, guide, tip, spread, base0, edge1, edge2,
                     tangent, faceUp, smoothUp, clear1, clear2, shine, tone);
#ifdef XR_GRIP
  vec3 currentPoint = p;
#endif
#ifdef SNAPSHOTS
  if (u_blend < 1.0) {
    vec3 oldShine; float unusedTone;
    vec3 oldPoint = hairPoint(blade, corner, guide, tip, spread, oldBase, oldE1, oldE2,
                              oldT, oldN, oldUp, oldC1, oldC2, oldShine, unusedTone);
    p = mix(oldPoint, p, u_blend);
    shine = mix(oldShine, shine, u_blend);
  }
#endif
  vec4 w = u_world * vec4(p, 1.0);
#ifdef XR_GRIP
  if (u_grip.w > 0.0) {
    // Keep the three vertices of a strand together, using its leather root.
    vec3 root = base0.xyz + edge1.xyz * guide.x + edge2.xyz * guide.y;
    vec3 anchor = (u_world * vec4(root, 1.0)).xyz;
    vec3 now = (u_world * vec4(currentPoint, 1.0)).xyz;
    w.xyz = mix(w.xyz, now + u_pull, gripWeight(anchor));
  }
#endif
  ${pass === 'lit' ? `i_world = w.xyz; i_normal = u_turn * shine;
  i_uv = vec2(corner == 1 ? 11.0 : 10.0, tone);
  i_color = texelFetch(u_guides, at + ivec2(3, 0), 0);` : ''}
  vec4 c = ${pass === 'shadow' ? 'f_sunView' : 'f_eyeView'} * vec4(w.xyz, 1.0);
  gl_Position = vec4(c.xy, 2.0 * c.z - c.w, c.w);
}`;
const SCREEN = HEAD + `void main() { gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, 0.0, 1.0); }`;
const INPUTS = FRAME + `
in vec3 i_world, i_normal; in vec2 i_uv; in vec4 i_color; out vec4 o_color; uniform vec2 u_size;
vec3 vNormal, vWorldPosition, vViewDirection; vec2 vUv, vScreenUv; vec4 vColor; float vViewDepth;
vec3 e_unit(vec3 v, vec3 other) { float s = dot(v, v); return s > 1e-20 ? v * inversesqrt(s) : other; }
void e_inputs() { vNormal = e_unit(i_normal, vec3(0.0, 0.0, 1.0)); vWorldPosition = i_world; vUv = i_uv; vColor = i_color; vViewDirection = e_unit(f_eye.xyz - i_world, vNormal); vScreenUv = gl_FragCoord.xy / u_size; vViewDepth = max(0.0, dot(i_world - f_eye.xyz, -f_way.xyz)); }
`;
// After pipeline/hdr, scene-environment-bindings, environment-multiscatter and forward-scene-lights of the engine.
const LIGHT = lamps => `
uniform sampler2D e_shadow, e_dfg; uniform samplerCube e_diffuse, e_specular;
vec2 e_plane(vec3 at) {
  vec4 c = f_sunView * vec4(at, 1.0); vec3 p = c.xyz / c.w; vec2 uv = p.xy * 0.5 + 0.5, du = dFdx(uv), dv = dFdy(uv); float x = dFdx(p.z), y = dFdy(p.z), d = du.x * dv.y - du.y * dv.x;
  return abs(d) > 1e-12 ? vec2(x * dv.y - y * du.y, du.x * y - dv.x * x) / d : vec2(0.0);
}
float e_seen(vec3 at, vec2 slope) {
  vec4 c = f_sunView * vec4(at, 1.0); vec3 p = c.xyz / c.w; vec2 uv = p.xy * 0.5 + 0.5; if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))) || p.z < 0.0 || p.z > 1.0) return 1.0;
  vec2 pixel = uv * 512.0 - 0.5, low = floor(pixel), f = pixel - low;
${globalThis.EngineXR ? `
  // Native Vulkan (GLSL ES 3.10). Four gathers cover the original 16
  // clamped taps. Keep the individual slope bias at the shadow-map edges.
  vec4 a = textureGather(e_shadow, low / 512.0);
  vec4 b = textureGather(e_shadow, (low + vec2(2, 0)) / 512.0);
  vec4 c0 = textureGather(e_shadow, (low + vec2(0, 2)) / 512.0);
  vec4 d = textureGather(e_shadow, (low + 2.0) / 512.0);
  vec4 dx = (clamp(low.x + vec4(-1, 0, 1, 2), 0.0, 511.0) + 0.5) / 512.0 - uv.x;
  vec4 dy = (clamp(low.y + vec4(-1, 0, 1, 2), 0.0, 511.0) + 0.5) / 512.0 - uv.y;
  vec4 wx = vec4(1.0 - f.x, 1.0, 1.0, f.x);
  vec4 z = slope.x * dx;
  vec4 rows = vec4(
    dot(wx, step(p.z + clamp(z + slope.y * dy.x, -0.02, 0.02) - 0.001, vec4(a.wz, b.wz))),
    dot(wx, step(p.z + clamp(z + slope.y * dy.y, -0.02, 0.02) - 0.001, vec4(a.xy, b.xy))),
    dot(wx, step(p.z + clamp(z + slope.y * dy.z, -0.02, 0.02) - 0.001, vec4(c0.wz, d.wz))),
    dot(wx, step(p.z + clamp(z + slope.y * dy.w, -0.02, 0.02) - 0.001, vec4(c0.xy, d.xy))));
  return dot(rows, vec4(1.0 - f.y, 1.0, 1.0, f.y)) / 9.0;
` : `
  float lit = 0.0, all = 0.0;
  for (int y = -1; y <= 2; y++) for (int x = -1; x <= 2; x++) {
    float w = (x == -1 ? 1.0 - f.x : x == 2 ? f.x : 1.0) * (y == -1 ? 1.0 - f.y : y == 2 ? f.y : 1.0); vec2 cell = clamp(low + vec2(x, y), 0.0, 511.0), tap = (cell + 0.5) / 512.0;
    lit += (p.z + clamp(dot(slope, tap - uv), -0.02, 0.02) - 0.001 <= texelFetch(e_shadow, ivec2(cell), 0).r ? 1.0 : 0.0) * w; all += w;
  } return lit / all;
`}
}
vec2 e_table(float rough, float nv) { vec4 t = textureLod(e_dfg, vec2(rough, nv), 0.0); return (t.rg * 256.0 + t.ba) / 257.0; }
vec3 e_many(vec3 single, vec3 average, float missing) { return single * average * missing / max(1.0 - average * missing, vec3(1e-5)); }
vec3 e_lit() {
  vec2 slope = e_plane(i_world); vec3 base = materialBaseColor * vColor.rgb, n = e_unit(materialWorldNormal, vNormal), v = vViewDirection; float metal = materialMetallic, rough = max(materialRoughness, 0.045);
  vec3 l = f_toSun.xyz, h = e_unit(v + l, n), f0 = mix(vec3(0.04), base, metal), sum = vec3(0.0); float nv = max(dot(n, v), 0.0), nl = max(dot(n, l), 0.0);
  if (nl > 0.0 && f_toSun.w > 0.0) {
    float nh = max(dot(n, h), 0.0), vh = max(dot(v, h), 0.0), a = rough * rough, a2 = a * a, q = nh * nh * (a2 - 1.0) + 1.0, d = a2 / (3.141592653589793 * q * q), k = (rough + 1.0) * (rough + 1.0) / 8.0, g = (nv / (nv * (1.0 - k) + k)) * (nl / (nl * (1.0 - k) + k)), one = 1.0 - vh;
    vec3 f = f0 + (1.0 - f0) * one * one * one * one * one, diffuse = (1.0 - f) * (1.0 - metal) * base / 3.141592653589793, shine = nv > 0.0 ? d * g * f / max(4.0 * nv * nl, 0.0001) : vec3(0.0);
    sum += (diffuse + shine) * f_sun.rgb * f_toSun.w * nl * e_seen(i_world, slope);
  }
  sum += base * f_sun.w;
  { float s = min(nv, 1.0), r4 = rough * rough * rough * rough; vec3 back = normalize(mix(reflect(-v, n), n, r4)); vec3 soft = textureLod(e_diffuse, n, 0.0).rgb, sharp = textureLod(e_specular, back, 3.0 * rough * (2.0 - rough)).rgb;
    vec2 t = e_table(rough, s); float missing = clamp(1.0 - t.x - t.y, 0.0, 1.0); vec3 sd = vec3(0.04 * t.x + t.y), md = e_many(sd, vec3(0.04 + 0.96 / 21.0), missing), sm = base * t.x + t.y, mm = e_many(sm, base + (1.0 - base) / 21.0, missing);
    sum += sharp * mix(sd, sm, metal) + soft * (mix(md, mm, metal) + base * (1.0 - metal) * max(1.0 - sd - md, 0.0)); }
${lamps ? `
  { float s = min(nv, 1.0); vec3 change = max(abs(dFdx(n)), abs(dFdy(n))); rough = min(1.0, rough + max(change.x, max(change.y, change.z))); vec2 t = e_table(rough, s); vec3 more = 1.0 + f0 * (1.0 / max(t.x + t.y, 1e-5) - 1.0), diffuse = base * (1.0 - metal) * 0.3183098861837907; float a = rough * rough, a2 = a * a;
    for (int i = 0; i < int(f_depth.z); i++) {
      vec4 at = f_lamps[i * 2]; vec3 way = at.xyz - i_world; float far = length(way); if (far <= 0.0) continue; vec3 l = way / far; float nl = clamp(dot(n, l), 0.0, 1.0); if (nl <= 0.0) continue;
      float r = far / at.w, w = clamp(1.0 - r * r * r * r, 0.0, 1.0), fall = w * w / max(far * far, 0.01); if (fall <= 0.0) continue; vec3 h = e_unit(l + v, n); float nh = clamp(dot(n, h), 0.0, 1.0), vh = clamp(dot(v, h), 0.0, 1.0), fw = exp2((-5.55473 * vh - 6.98316) * vh);
      float q = nh * nh * (a2 - 1.0) + 1.0, d = 0.3183098861837907 * a2 / (q * q), see = 0.5 / max(nl * sqrt((1.0 - a2) * s * s + a2) + s * sqrt((1.0 - a2) * nl * nl + a2), 1e-6);
      sum += f_lamps[i * 2 + 1].rgb * (nl * fall) * (diffuse * (1.0 - mix(0.04, 1.0, fw)) + mix(f0, vec3(1.0), fw) * more * (d * see));
    } }` : ''}
  return max((sum + materialEmission) * f_eye.w, vec3(0.0));
}
void main() { e_inputs(); materialBaseColor = vec3(1.0); materialEmission = vec3(0.0); materialWorldNormal = vNormal; materialRoughness = 1.0; materialMetallic = 0.0; e_material(); o_color = vec4(e_lit(), 1.0); }`;
const CLEAR = `
void main() { e_inputs(); e_material(); float a = clamp(e_out.a, 0.0, 1.0); o_color = vec4(e_out.rgb * f_eye.w * a, a); }`;
const TONE = HEAD + FRAME + `uniform sampler2D u_from; out vec4 o; vec3 srgb(vec3 l) { return mix(1.055 * pow(l, vec3(1.0 / 2.4)) - 0.055, l * 12.92, lessThanEqual(l, vec3(0.0031308))); }
void main() { vec3 c = texelFetch(u_from, ivec2(gl_FragCoord.xy), 0).rgb * f_tone.x; float l = dot(c, vec3(0.2126, 0.7152, 0.0722)); c = max((mix(vec3(l), c, f_tone.z) - 0.18) * f_tone.y + 0.18, 0.0); o = vec4(clamp(srgb(c / (1.0 + c)), 0.0, 1.0), 1.0); }`;
const EDGES = stereo => HEAD + `uniform sampler2D u_from;
${stereo ? 'uniform sampler2D u_right; flat in highp int layer;' : ''}
out vec4 o; float luma(vec3 v) { return dot(v, vec3(0.299, 0.587, 0.114)); }
vec3 line(vec3 s) { return mix(pow((s + 0.055) / 1.055, vec3(2.4)), s / 12.92, lessThanEqual(s, vec3(0.04045))); }
vec3 filtered(sampler2D eye, vec2 pixel, vec2 size) {
  ivec2 p = ivec2(pixel), hi = ivec2(size) - 1;
  #define AT(x, y) texelFetch(eye, clamp(p + ivec2(x, y), ivec2(0), hi), 0).rgb
  #define TAP(d) textureLod(eye, (pixel + (d)) / size, 0.0).rgb
  vec3 m = AT(0, 0); float lm = luma(m), a = luma(AT(-1, -1)), b = luma(AT(1, -1)), c = luma(AT(-1, 1)), d = luma(AT(1, 1)), lo = min(lm, min(min(a, b), min(c, d))), up = max(lm, max(max(a, b), max(c, d)));
  if (up - lo >= max(0.0312, up * 0.125)) {
    vec2 way = vec2(-((a + b) - (c + d)), (a + c) - (b + d)); way = clamp(way / (min(abs(way.x), abs(way.y)) + max((a + b + c + d) * 0.03125, 1.0 / 128.0)), vec2(-8.0), vec2(8.0));
    vec3 near = 0.5 * (TAP(way * (1.0 / 3.0 - 0.5)) + TAP(way * (2.0 / 3.0 - 0.5))), wide = near * 0.5 + 0.25 * (TAP(way * -0.5) + TAP(way * 0.5)); float w = luma(wide); m = w < lo || w > up ? near : wide;
  }
  return line(m);
}
void main() {
  vec2 size = vec2(textureSize(u_from, 0)), pixel = gl_FragCoord.xy;
  ${stereo ? 'pixel.y = size.y - pixel.y;' : ''}
  o = vec4(${stereo ? 'layer == 0 ? filtered(u_from, pixel, size) : filtered(u_right, pixel, size)' : 'filtered(u_from, pixel, size)'}, 1.0);
}`;
const WORDS_VERTEX = HEAD + `uniform mat4 u_panel; layout(location=0) in vec2 at; layout(location=1) in vec2 uv; layout(location=2) in vec4 color; out vec2 i_uv; out vec4 i_color; void main() { gl_Position = u_panel * vec4(at, 0.0, 1.0); i_uv = uv; i_color = color; }`;
const WORDS = HEAD + `uniform sampler2D u_from; in vec2 i_uv; in vec4 i_color; out vec4 o; void main() { o = textureLod(u_from, i_uv, 0.0) * i_color; }`;
const SCREEN_OUTPUT = HEAD + `uniform sampler2D u_from; uniform vec2 u_size; out vec4 o; vec3 srgb(vec3 l) { return mix(1.055 * pow(l, vec3(1.0 / 2.4)) - 0.055, l * 12.92, lessThanEqual(l, vec3(0.0031308))); }
void main() { vec2 p = gl_FragCoord.xy / u_size; o = vec4(srgb(textureLod(u_from, vec2(p.x, 1.0 - p.y), 0.0).rgb), 1.0); }`;

// Vulkan OpenXR uses an R8G8B8A8_SRGB swapchain. A texture fetch on our sRGB
// resolve already returns linear light. Only the desktop canvas needs encoding.
const SHOW = globalThis.EngineXR ? SCREEN_OUTPUT.replace('vec4(srgb(textureLod', 'vec4((textureLod') : SCREEN_OUTPUT;

// Guide roots are barycentric. Bound the three corners of each face, padded
// by a conservative maximum guide displacement including the singed curl.
function hairReach(guides) {
  let radius = 0;
  for (let i=0;i<guides.length;i+=16) {
    const curl=Math.abs(guides[i+3]*3.1 + guides[i+1] - .5);
    const tip=Math.abs(guides[i+4])*(1+curl)+Math.abs(guides[i+5])+Math.abs(guides[i+6])+.0024;
    const width=Math.abs(guides[i+8])+Math.abs(guides[i+9])+Math.abs(guides[i+10]);
    radius=Math.max(radius,tip,width);
  }
  return radius;
}
function hairBounds(v, radius) {
  const box=new Array(6);
  for (let k=0;k<3;k++) {
    let low=Infinity, high=-Infinity;
    for (let i=k;i<v.length;i+=32) {
      const a=v[i], b=a+v[i+4], c=a+v[i+8];
      low=Math.min(low,a,b,c); high=Math.max(high,a,b,c);
    }
    box[k]=(low+high)*.5; box[k+3]=(high-low)*.5+radius;
  }
  return box;
}

// Only positions determine clip coordinates in both the material and depth
// programs. Build bounds at upload time so an animated mesh never keeps the
// previous pose's bounds. Very small meshes cost less to draw than to test.
function meshBounds(v) {
  if (v.length < 8 * 80) return null;
  let l=Infinity,b=Infinity,n=Infinity,r=-Infinity,t=-Infinity,f=-Infinity;
  for(let i=0;i<v.length;i+=8) {
    const x=v[i],y=v[i+1],z=v[i+2];
    l=Math.min(l,x);r=Math.max(r,x);
    b=Math.min(b,y);t=Math.max(t,y);
    n=Math.min(n,z);f=Math.max(f,z);
  }
  return [(l+r)*.5,(b+t)*.5,(n+f)*.5,(r-l)*.5,(t-b)*.5,(f-n)*.5];
}

// A position mixed between two samples lies inside the union of their bounds.
function sweptBounds(a,b) {
  if (!a || !b) return null;
  const box = new Array(6);
  for (let i=0;i<3;i++) {
    const lo=Math.min(a[i]-a[i+3],b[i]-b[i+3]);
    const hi=Math.max(a[i]+a[i+3],b[i]+b[i+3]);
    box[i]=(lo+hi)*.5; box[i+3]=(hi-lo)*.5;
  }
  return box;
}

// Extract local clip planes from view * world. The game uses 0 <= z <= w
// before its final GL depth remap. Keep boxes crossing any frustum edge.
function visible(box, world, a, view, offset) {
  if (!box) return true;
  for (let plane=0;plane<6;plane++) {
    const k=offset+(plane>>1), sign=(plane&1)?-1:1;
    const x=sign*view[k]    +(plane===4?0:view[offset+3]);
    const y=sign*view[k+4]  +(plane===4?0:view[offset+7]);
    const z=sign*view[k+8]  +(plane===4?0:view[offset+11]);
    const d=sign*view[k+12] +(plane===4?0:view[offset+15]);
    const i=x*world[a]+y*world[a+1]+z*world[a+2];
    const j=x*world[a+4]+y*world[a+5]+z*world[a+6];
    const h=x*world[a+8]+y*world[a+9]+z*world[a+10];
    const center=i*box[0]+j*box[1]+h*box[2]+x*world[a+12]+y*world[a+13]+z*world[a+14]+d;
    if (center + Math.abs(i)*box[3]+Math.abs(j)*box[4]+Math.abs(h)*box[5] < -1e-4) return false;
  }
  return true;
}

// Input is in game-world metres. A short, smooth displacement keeps the
// preview bounded even when the worker stalls or the controller teleports.
function preview(grip) {
  if (!grip) return null;
  const {at,delta,radius=.065,limit=.035}=grip;
  if (!(radius>0 && limit>0 && Number.isFinite(radius) && Number.isFinite(limit))) return null;
  for(let k=0;k<3;k++) if(!Number.isFinite(at?.[k]) || !Number.isFinite(delta?.[k])) return null;
  const length=Math.hypot(delta[0],delta[1],delta[2]);
  const max=Math.min(limit,radius*.54);
  return {at,delta,radius,scale:length>max ? max/length : 1};
}
function nearGrip(box,m,a,{at,radius}) {
  if (!box) return true;
  let distance2=0;
  for(let k=a;k<a+3;k++) {
    const center=m[k]*box[0]+m[k+4]*box[1]+m[k+8]*box[2]+m[k+12];
    const half=Math.abs(m[k])*box[3]+Math.abs(m[k+4])*box[4]+Math.abs(m[k+8])*box[5];
    const d=Math.max(0,Math.abs(center-at[k-a])-half);
    distance2+=d*d;
  }
  return distance2<=radius*radius;
}

export class WebGL2Renderer {
  // These helpers are pure. The simulation can compute the bounds while
  // copying the upload, using the same rules as the synchronous renderer.
  static meshBounds = meshBounds;
  static hairBounds = hairBounds;
  static hairReach = hairReach;
  blend = 1;
  blendedDraws = 0;
  blendedSkinDraws = 0;
  gpuHairDraws = 0;
  grip = null;
  colorOnly = true;
  gripDraws = 0;
  gripHairDraws = 0;
  pulled = new Set();
  // The bridge may use Object.create(renderer). Mutate a shared clock so
  // both that adapter and the eye renderer refer to the same sample.
  samples = { serial:null, epoch:0, consecutive:false, phase:0 };
  beginSnapshot(serial) {
    const s=this.samples;
    s.consecutive = s.serial !== null && serial === s.serial + 1;
    s.serial=serial; s.epoch++; s.phase=0;
  }

  constructor(canvas, light) {
    const gl = this.gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, powerPreference: 'high-performance' }); if (!gl) throw Error('WebGL 2 が使えません');
    if (!gl.getExtension('EXT_color_buffer_float') && !gl.getExtension('EXT_color_buffer_half_float')) throw Error('この端末では描画に必要な形式が使えません');
    this.canvas = canvas; this.programs = new Map(); this.materials = []; this.textures = new Map(); this.meshes = new Map(); this.made = new Map(); this.light = light; this.sheet = document.createElement('canvas');
    this.sheet.style.cssText = 'position:fixed;left:-9999px;-webkit-font-smoothing:antialiased';  /* thin letters, as in the engine; it counts only for a canvas on the page */ this.pen = this.sheet.getContext('2d'); this.build();
  }
  onContext(lost, restored) {
    this.canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); lost(); });
    this.canvas.addEventListener('webglcontextrestored', restored);
  }
  // Everything that does not depend on the game.
  build() {
    const gl = this.gl; if (!gl.getExtension('EXT_color_buffer_float')) gl.getExtension('EXT_color_buffer_half_float');
    const attributes = gl.getParameter(gl.MAX_VERTEX_ATTRIBS);
    this.canBlend = attributes >= 6 && typeof gl.uniform1f === 'function';
    this.gpuHair = attributes >= 9 && gl.getParameter(gl.MAX_VERTEX_TEXTURE_IMAGE_UNITS) > 0 &&
      typeof gl.vertexAttribDivisor === 'function' && typeof gl.drawArraysInstanced === 'function';
    this.hairBlend = !!globalThis.EngineXR && this.canBlend && attributes >= 16;
    this.hairCorners = null;
    if (this.gpuHair && !this.hairBlend) {
      this.hairCorners = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER,this.hairCorners);
      gl.bufferData(gl.ARRAY_BUFFER,Float32Array.from({length:3*14},(_,i)=>i),gl.STATIC_DRAW);
    }
    this.empty = gl.createVertexArray(); this.words = gl.createVertexArray(); this.wordList = gl.createBuffer(); gl.bindVertexArray(this.words); gl.bindBuffer(gl.ARRAY_BUFFER, this.wordList);
    for (const [n, size, at] of [[0, 2, 0], [1, 2, 8], [2, 4, 16]]) { gl.enableVertexAttribArray(n); gl.vertexAttribPointer(n, size, gl.FLOAT, false, 32, at); }
    this.frame = gl.createBuffer(); gl.bindBuffer(gl.UNIFORM_BUFFER, this.frame); gl.bufferData(gl.UNIFORM_BUFFER, 224 + 512, gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, this.frame);
    this.dual = this.dualWord = undefined;
    this.xrOpaque = !!globalThis.EngineXR;
    this.shadowKey = null;
    this.shadowPasses = this.shadowHits = this.depthPasses = 0;
    this.solid = this.sceneProgram(DEPTH_VERTEX(false), NOTHING); this.dark = this.sceneProgram(DEPTH_VERTEX(true), NOTHING); this.tone = this.link(SCREEN, TONE); this.edges = this.link(SCREEN, EDGES(false)); this.word = this.link(WORDS_VERTEX, WORDS); this.show = this.link(SCREEN, SHOW);
    this.texture(0, 1, 1, new Uint8Array([255, 255, 255, 255]), 0, 0, 0); this.night = this.cubes(this.light.night); this.room = this.cubes(this.light.room);
    this.dfg = this.plain(gl.RGBA8, 16, 16, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(this.light.table), gl.LINEAR);
    this.shadow = this.plain(gl.DEPTH_COMPONENT32F, 512, 512, gl.DEPTH_COMPONENT, gl.FLOAT, null, gl.NEAREST); this.shadowInto = this.into([], this.shadow);
  }
  // The graphics card forgot everything: the same programs and images again; the meshes come with the next picture.
  rebuild() {
    this.meshes.clear(); this.textures.clear(); this.own = this.ways = this.printed = undefined; this.w = this.h = 0; this.build(); for (const [name, p] of this.programs) this.programs.set(name, Object.assign(this.sceneProgram(p.from[0], p.from[1], name), { glsl: p.glsl, backgroundMask: p.backgroundMask })); for (const again of [...this.made.values()]) again();
  }
  sceneProgram(vertex, fragment, name) {
    const grip = !!globalThis.EngineXR && (name==='skin' || name==='meat' || vertex!==VERTEX);
    const variant = (v, blend) => v.replace('#version 300 es', '#version 300 es'+
      (blend?'\n#define SNAPSHOTS 1':'')+(grip?'\n#define XR_GRIP 1':''));
    const source = variant(vertex,this.canBlend);
    const p=this.link(source, fragment, name);
    p.from[0]=vertex; // rebuild re-evaluates the device's vertex input limit
    // Link all three variants even if the shader collection run never
    // happens to show a casting tuft. Context restore uses this path too.
    if (this.gpuHair) {
      const pass=vertex===DEPTH_VERTEX(true) ? 'shadow' : vertex===DEPTH_VERTEX(false) ? 'depth' :
        vertex===VERTEX && name==='skin' ? 'lit' : null;
      if (pass) {
        const vs=HAIR_VERTEX(pass);
        p.hair=this.link(variant(vs,this.hairBlend),fragment,'hair '+pass);
      }
    }
    return p;
  }
  link(vertex, fragment, name) {
    const gl = this.gl; if (gl.isContextLost()) return { name, at: {}, units: {}, from: [vertex, fragment] }; const p = gl.createProgram(); for (const [kind, text] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) { const s = gl.createShader(kind); gl.shaderSource(s, text); gl.compileShader(s); gl.attachShader(p, s); p[kind] = s; }
    gl.linkProgram(p); p.name = name; p.at = {}; p.from = [vertex, fragment]; return p;
  }
  ready(p) {
    if (p.ok) return p; const gl = this.gl; if (gl.isContextLost()) { p.units = {}; return p; } if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw Error((p.name ?? '') + ' ' + gl.getProgramInfoLog(p) + gl.getShaderInfoLog(p[gl.VERTEX_SHADER]) + gl.getShaderInfoLog(p[gl.FRAGMENT_SHADER]));
    for (let n = 0, many = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); n < many; n++) { const u = gl.getActiveUniform(p, n); p.at[u.name] = gl.getUniformLocation(p, u.name); }
    const block = gl.getUniformBlockIndex(p, 'Frame'); if (block !== gl.INVALID_INDEX) gl.uniformBlockBinding(p, block, 0); gl.useProgram(p); let unit = 0; p.units = {}; for (const name in p.at) if (p.at[name] && !/^u_(world|turn|size|panel|panelRight|blend|grip|pull)$/.test(name)) { gl.uniform1i(p.at[name], unit); p.units[name] = unit++; }
    p.ok = true; return p;
  }
  bind(p, name, texture, kind) { const unit = p.units[name]; if (unit === undefined) return; const gl = this.gl; gl.activeTexture(gl.TEXTURE0 + unit); gl.bindTexture(kind ?? gl.TEXTURE_2D, texture); }
  plain(inside, w, h, format, type, data, filter) { const gl = this.gl, t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, inside, w, h, 0, format, type, data); for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, filter], [gl.TEXTURE_MAG_FILTER, filter], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v); return t; }
  into(colors, depth) { const gl = this.gl, f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f); colors.forEach((t, n) => gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + n, gl.TEXTURE_2D, t, 0)); if (depth) gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, depth, 0); if (!colors.length) { gl.drawBuffers([gl.NONE]); gl.readBuffer(gl.NONE); } const s = gl.checkFramebufferStatus(gl.FRAMEBUFFER); if (s !== gl.FRAMEBUFFER_COMPLETE && !gl.isContextLost()) throw Error('framebuffer ' + s); return f; }
  // Faces from right, left, up, down, back, front; half floats; 16 points of soft light, then 64, 32, 16 and 8 of mirrored light.
  cubes(data) {
    const gl = this.gl, half = new Uint16Array(data); let at = 0; const cube = sizes => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_CUBE_MAP, t); sizes.forEach((size, level) => { for (let f = 0; f < 6; f++) { gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X + f, level, gl.RGBA16F, size, size, 0, gl.RGBA, gl.HALF_FLOAT, half.subarray(at, at + size * size * 4)); at += size * size * 4; } });
      for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, sizes.length > 1 ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE], [gl.TEXTURE_MAX_LEVEL, sizes.length - 1]]) gl.texParameteri(gl.TEXTURE_CUBE_MAP, k, v); return t; };
    return { soft: cube([16]), sharp: cube([64, 32, 16, 8]) };
  }

  // ---- what the game hands over once ----
  program(name, glsl, lit, lamps) {
    const known = this.programs.get(name); if (known?.glsl === glsl) return; let text = glsl.replace(/^\s*varying [^;]*;/gm, '').replace(/^\s*uniform sampler2D opaque\w+;/gm, '').replace(/void\s+main\s*\(\s*\)/, 'void e_material()').replace(/\bgl_FragColor\b/g, 'e_out').replace(/\btexture2D\b/g, 'texture').replace(/textureLod\(\s*opaqueViewDepth\s*,/g, 'e_far(').replace(/\bopaqueColor\b/g, 'e_solid');
    const behind = lit ? 'vec3 materialBaseColor, materialEmission, materialWorldNormal; float materialRoughness, materialMetallic;\n' : `uniform sampler2D e_solid, e_solidDepth; vec4 e_out;
vec4 e_far(vec2 uv, float lod) { ivec2 size = textureSize(e_solidDepth, 0); float d = texelFetch(e_solidDepth, min(ivec2(clamp(uv, 0.0, 1.0) * vec2(size)), size - 1), 0).r; return vec4(d >= 1.0 ? 1000000.0 : f_depth.y / (d + f_depth.x), 0.0, 0.0, 1.0); }
`;
    const p = this.sceneProgram(VERTEX, HEAD + INPUTS + behind + text + (lit ? LIGHT(lamps) : CLEAR), name);
    // Test the material body before the shared sampler declarations are added.
    p.backgroundMask = (/\be_solid\b/.test(text) ? this.gl.COLOR_BUFFER_BIT : 0) |
      (/\b(e_far|e_solidDepth)\b/.test(text) ? this.gl.DEPTH_BUFFER_BIT : 0);
    p.glsl = glsl; this.programs.set(name, p);
  }
  /** @param {RenderMaterial} value */
  material(number, value) { this.materials[number] = value; }
  texture(number, w, h, rgba, srgb, mips, repeat) {
    if (!this.made.has(number)) { rgba = rgba.slice(); this.made.set(number, () => this.texture(number, w, h, rgba, srgb, mips, repeat)); }
    const gl = this.gl, t = this.plain(srgb ? gl.SRGB8_ALPHA8 : gl.RGBA8, w, h, gl.RGBA, gl.UNSIGNED_BYTE, rgba, gl.LINEAR); if (repeat) { gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT); }
    if (mips) { gl.generateMipmap(gl.TEXTURE_2D); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); } this.textures.set(number, t);
  }
  freeTexture(number) { this.gl.deleteTexture(this.textures.get(number)); this.textures.delete(number); this.made.delete(number); }
  // Cook a bounded list of fixed labels on the same device and font stack
  // as ordinary text. The game still controls their lifetime and visibility.
  warmLabels(labels) {
    this.prefetched=new Map();
    for(const args of labels) {
      const key=JSON.stringify(args);
      if(this.prefetched.has(key)) continue;
      const temporary=Symbol();
      this.text(temporary,...args);
      this.prefetched.set(key,temporary);
    }
  }
  text(number, text, size, w, h, middle, weight) {
    this.made.set(number, () => this.text(number, text, size, w, h, middle, weight));
    if (this.prefetched?.size && typeof number==='number') {
      const key=JSON.stringify([text,size,w,h,middle,weight]), prior=this.prefetched.get(key);
      if (prior!==undefined && this.textures.has(prior)) {
        this.textures.set(number,this.textures.get(prior));
        this.textures.delete(prior);
        this.made.delete(prior);
        this.prefetched.delete(key);
        return;
      }
    }
    const c = this.sheet, pen = this.pen, gl = this.gl; if (c.width !== w || c.height !== h) { c.width = w; c.height = h; } else pen.clearRect(0, 0, w, h);
    pen.font = `${weight - 100} ${size}px "Hiragino Sans","Hiragino Kaku Gothic ProN","Yu Gothic UI","Yu Gothic","Meiryo","Noto Sans JP","Noto Sans CJK JP",sans-serif`; pen.fillStyle = '#fff'; pen.textAlign = middle ? 'center' : 'left'; pen.textBaseline = 'alphabetic'; pen.fillText(text, middle ? w / 2 : 4, 4 + size * WebGL2Renderer.ascent);
    const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, c); for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v); this.textures.set(number, t);
  }
  hairArray(current, prior) {
    const gl=this.gl, list=gl.createVertexArray();
    gl.bindVertexArray(list);
    for (let i=0;i<(this.hairBlend ? 16 : 8);i++) {
      if ((i&7)===0) gl.bindBuffer(gl.ARRAY_BUFFER,i===0 ? current : prior);
      gl.vertexAttribPointer(i,4,gl.FLOAT,false,128,(i&7)*16);
      gl.vertexAttribDivisor(i,1);
      gl.enableVertexAttribArray(i);
    }
    if (!this.hairBlend) {
      gl.bindBuffer(gl.ARRAY_BUFFER,this.hairCorners);
      gl.vertexAttribPointer(8,1,gl.FLOAT,false,4,0);
      gl.enableVertexAttribArray(8);
    }
    gl.bindVertexArray(null);
    return list;
  }
  hairMesh(slot,{vertices,colors,density,box:bounds,radius,poseSpans}) {
    const gl=this.gl, s=this.samples;
    let m=this.meshes.get(slot);
    // Restore the current pose before rotating the two GPU buffers. The
    // inactive buffer may be two updates old after an alternating pull.
    if(poseSpans){
      if(colors || !m?.pose || m.density!==density || (poseSpans.length&1))throw Error('Missing hair pose baseline');
      let k=0;
      for(let i=0;i<poseSpans.length;i+=2){
        const start=poseSpans[i],end=poseSpans[i+1];
        if(start<0 || end<=start || end>m.pose.length || k+end-start>vertices.length)throw Error('Invalid pose span');
        m.pose.set(vertices.subarray(k,k+end-start),start);
        k+=end-start;
      }
      if(k!==vertices.length)throw Error('Invalid pose length');
      vertices=m.pose;
    }
    const faces=vertices.length/32;
    if (!this.gpuHair || !Number.isInteger(faces) || !faces || !Number.isInteger(density) ||
        density<1 || density>14 || (colors && colors.length!==faces*density*16))
      throw Error('Invalid hair controls for slot '+slot);
    if (m && (m.density!==density || m.length!==vertices.length)) {
      this.freeMesh(slot);
      m=null;
    }
    if (!m) {
      if (!colors) throw Error('Missing hair guides for slot '+slot);
      const v=gl.createBuffer();
      m={density,faces,length:vertices.length,v,list:this.hairArray(v,v)};
      // The first hand motion can touch a dozen tufts together. Prepare
      // their double buffers now, but never sample an unfilled prior pose.
      if(this.hairBlend){
        m.back=gl.createBuffer();
        gl.bindBuffer(gl.ARRAY_BUFFER,m.back);
        gl.bufferData(gl.ARRAY_BUFFER,vertices.byteLength,gl.DYNAMIC_DRAW);
        m.waiting=this.hairArray(v,m.back);
        m.other=this.hairArray(m.back,v);
      }
      this.meshes.set(slot,m);
    }
    if(!poseSpans){
      if(m.pose)m.pose.set(vertices);
      else m.pose=vertices.slice();
    }
    // Guide changes include topology changes. Never blend unrelated tufts,
    // even when the face count happens to be equal.
    const paired=this.hairBlend && !colors && s.consecutive &&
      m.seen===s.epoch-1 && m.updated!==s.epoch;
    if (paired) {
      if(m.waiting){m.initial=m.list;m.list=m.waiting;m.waiting=null;}
      // Swap two preconfigured arrays, not sixteen attribute bindings.
      const v=m.v, list=m.list;
      m.v=m.back; m.back=v; m.list=m.other; m.other=list;
    }
    if (colors) {
      if (m.guides) {
        gl.bindTexture(gl.TEXTURE_2D,m.guides);
        gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,density*4,faces,gl.RGBA,gl.FLOAT,colors);
      } else m.guides=this.plain(gl.RGBA32F,density*4,faces,gl.RGBA,gl.FLOAT,colors,gl.NEAREST);
      m.radius=radius ?? hairReach(colors);
    }
    const box=bounds ?? hairBounds(vertices,m.radius);
    m.sweep=paired ? sweptBounds(m.box,box) : null;
    m.box=box; m.updated=s.epoch; m.prior=paired;
    m.geometry=(m.geometry??0)+1;
    gl.bindBuffer(gl.ARRAY_BUFFER,m.v);
    gl.bufferData(gl.ARRAY_BUFFER,vertices,gl.DYNAMIC_DRAW);
  }
  // A cut can replace several MB of geometry at once. Pre-upload only
  // self-contained meshes; a delta needs its predecessor in the live map.
  stageCut(commands, bytes) {
    const staging=Object.create(this);
    staging.meshes=new Map();
    let staged=0;
    for (const cmd of commands) {
      const [op,slot,u]=cmd;
      if (op!=='mesh' || !u.vertices || staging.meshes.has(slot) || (u.patch && !u.patch.initialize)) continue;
      if (u.density ? !u.colors : !u.indices || (u.tinted && !u.colors)) continue;
      staging.mesh(slot,u);
      cmd[0]='adoptMesh';
      cmd[2]=staging.meshes.get(slot);
      staged+=u.vertices.byteLength+(u.indices?.byteLength||0)+(u.colors?.byteLength||0);
      if (staged>=bytes/2) break;
    }
    return staged;
  }
  adoptMesh(slot,mesh) {
    this.freeMesh(slot);
    mesh.updated=this.samples.epoch;
    this.meshes.set(slot,mesh);
  }
  uploadSpan(target,buffer,data,range,initialize){
    const gl=this.gl,{length,offset,capacity}=range;
    if((data?.byteLength??0)!==length || offset<0 || offset+length>capacity)
      throw Error('Invalid mesh upload span');
    if(!initialize && !length)return;
    gl.bindBuffer(target,buffer);
    if(initialize)gl.bufferData(target,capacity,gl.DYNAMIC_DRAW);
    if(length)gl.bufferSubData(target,offset,data);
  }
  /** @param {MeshUpload} upload */
  mesh(slot, upload) {
    if (upload.density) return this.hairMesh(slot,upload);
    const { vertices, indices, colors, tinted, patch } = upload;
    const gl = this.gl, s=this.samples;
    let m = this.meshes.get(slot);
    if (patch && (!vertices || !tinted || (!patch.initialize &&
        (m?.streams?.indices.capacity!==patch.indices.capacity || m?.streams?.colors.capacity!==patch.colors.capacity))))
      throw Error('Missing mesh update baseline for slot '+slot);
    if (!vertices && (!m || m.density || indices || !colors || !tinted || colors.length*2 !== m.length))
      throw Error('Invalid color update for mesh '+slot);
    if (m?.density) { this.freeMesh(slot); m=null; }
    if (!m) {
      m = { list:gl.createVertexArray(), v:gl.createBuffer(), c:gl.createBuffer(), i:gl.createBuffer() };
      this.meshes.set(slot,m);
      gl.bindVertexArray(m.list);
      gl.bindBuffer(gl.ARRAY_BUFFER,m.c);
      gl.vertexAttribPointer(3,4,gl.FLOAT,false,16,0);
      gl.enableVertexAttribArray(0); gl.enableVertexAttribArray(1); gl.enableVertexAttribArray(2);
    } else gl.bindVertexArray(m.list);
    // Send omits the index stream only if the very same index array remains
    // bound. A newly supplied one may represent a cut or a recycled hunt slot,
    // even when the vertex and index counts happen to match.
    const paired = !!vertices && this.canBlend && s.consecutive && m.seen === s.epoch-1 &&
      m.updated !== s.epoch && m.length === vertices.length && m.tinted === tinted &&
      !indices && !colors && !patch;
    if (paired) {
      const previous=m.v;
      m.v=m.prior ?? gl.createBuffer();
      m.prior=previous;
      gl.bindBuffer(gl.ARRAY_BUFFER,previous);
      gl.vertexAttribPointer(4,3,gl.FLOAT,false,32,0);
      gl.vertexAttribPointer(5,3,gl.FLOAT,false,32,12);
      gl.enableVertexAttribArray(4); gl.enableVertexAttribArray(5);
    } else if (m.prior) {
      gl.disableVertexAttribArray(4); gl.disableVertexAttribArray(5);
      gl.deleteBuffer(m.prior); m.prior=null;
    }
    const box=vertices ? (upload.box === undefined ? meshBounds(vertices) : upload.box) : m.box;
    m.sweep=paired ? sweptBounds(m.box,box) : null;
    m.box=box; m.updated=s.epoch; m.tinted=tinted;
    if(vertices||indices)m.geometry=(m.geometry??0)+1;
    if (vertices) {
      gl.bindBuffer(gl.ARRAY_BUFFER,m.v);
      if(patch){
        // Geometry grows and shrinks as temporary seam threads appear.
        if(!m.vCapacity || m.vCapacity<vertices.byteLength || patch.initialize){
          m.vCapacity=vertices.byteLength+16384;
          gl.bufferData(gl.ARRAY_BUFFER,m.vCapacity,gl.DYNAMIC_DRAW);
        }
        gl.bufferSubData(gl.ARRAY_BUFFER,0,vertices);
      }else{
        m.vCapacity=0;
        gl.bufferData(gl.ARRAY_BUFFER, vertices, gl.DYNAMIC_DRAW);
      }
    }
    if (paired || m.length === undefined) {
      gl.vertexAttribPointer(0,3,gl.FLOAT,false,32,0);
      gl.vertexAttribPointer(1,3,gl.FLOAT,false,32,12);
      gl.vertexAttribPointer(2,2,gl.FLOAT,false,32,24);
    }
    if (vertices) m.length=vertices.length;
    m.streams=patch;
    if(patch){
      this.uploadSpan(gl.ELEMENT_ARRAY_BUFFER,m.i,indices,patch.indices,patch.initialize);
      this.uploadSpan(gl.ARRAY_BUFFER,m.c,colors,patch.colors,patch.initialize);
    }else{
      if (indices) { gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, m.i); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW); }
      if (colors) { gl.bindBuffer(gl.ARRAY_BUFFER, m.c); gl.bufferData(gl.ARRAY_BUFFER, colors, gl.DYNAMIC_DRAW); }
    }
    if (tinted) gl.enableVertexAttribArray(3); else gl.disableVertexAttribArray(3); gl.bindVertexArray(null);
  }
  freeMesh(slot) {
    const gl=this.gl, m=this.meshes.get(slot);
    if (!m) return;
    gl.deleteVertexArray(m.list); gl.deleteBuffer(m.v);
    if (m.density) {
      if (m.other) {
        gl.deleteVertexArray(m.initial||m.waiting);
        gl.deleteVertexArray(m.other);
        gl.deleteBuffer(m.back);
      }
      gl.deleteTexture(m.guides);
    } else {
      if (m.prior) gl.deleteBuffer(m.prior);
      gl.deleteBuffer(m.c); gl.deleteBuffer(m.i);
    }
    this.meshes.delete(slot);
  }

  // ---- one picture ----
  sized(w, h) {
    if (this.w === w && this.h === h) return; const gl = this.gl; for (const t of this.own ?? []) gl.deleteTexture(t); for (const f of this.ways ?? []) gl.deleteFramebuffer(f); this.w = w; this.h = h;
    const color = () => this.plain(gl.RGBA16F, w, h, gl.RGBA, gl.HALF_FLOAT, null, gl.LINEAR), depth = () => this.plain(gl.DEPTH_COMPONENT24, w, h, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT, null, gl.NEAREST);
    this.hdr = color(); this.far = depth(); this.copy = color(); this.copyFar = depth(); this.toned = this.plain(gl.RGBA8, w, h, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR);
    this.hdrInto = this.into([this.hdr], this.far); this.copyInto = this.into([this.copy], this.copyFar); this.tonedInto = this.into([this.toned]);
    this.own = [this.hdr, this.far, this.copy, this.copyFar, this.toned];
    this.ways = [this.hdrInto, this.copyInto, this.tonedInto];
    this.final = this.finalInto = this.pair = this.lastStereo = null;
  }
  resolveEye(frame, panel) {
    const gl = this.gl;
    if (!this.final) {
      this.final = this.plain(gl.SRGB8_ALPHA8, this.w, this.h, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR);
      this.finalInto = this.into([this.final]);
      this.own.push(this.final); this.ways.push(this.finalInto);
    }
    this.whole(this.edges, this.toned, this.finalInto);
    this.drawOverlay(frame, panel);
  }
  /** @param {SceneFrame} frame */
  draw(frame) {
    if (this.gl.isContextLost()) return false;
    const gl = this.gl, w = this.canvas.width, h = this.canvas.height;
    this.sized(w, h);
    gl.bindBuffer(gl.UNIFORM_BUFFER, this.frame);
    gl.bufferSubData(gl.UNIFORM_BUFFER, 0, frame.view);
    if (frame.lights.length) gl.bufferSubData(gl.UNIFORM_BUFFER, frame.view.byteLength, frame.lights);
    this.drawScene(frame, w, h);
    gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND); this.whole(this.tone, this.hdr, this.tonedInto);
    if (this.offscreen) { this.overlay = frame; return true; }
    this.lastStereo = null;
    this.resolveEye(frame, this.panel);
    this.whole(this.show, this.final, null); gl.bindVertexArray(null);
    return true;
  }
  drawOverlay(frame, panel, right) {
    const gl = this.gl;
    if (frame.corners.length) {
      const p = this.ready(right ? (this.dualWord ??= this.link(wordsStereo, WORDS, 'OpenXR panel')) : this.word);
      gl.useProgram(p); gl.uniformMatrix4fv(p.at.u_panel,false,panel);
      if (right) gl.uniformMatrix4fv(p.at.u_panelRight,false,right);
      gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA); gl.bindVertexArray(this.words); gl.bindBuffer(gl.ARRAY_BUFFER, this.wordList); gl.bufferData(gl.ARRAY_BUFFER, frame.corners, gl.STREAM_DRAW);
      for (const run of frame.runs) {
        this.bind(p, 'u_from', this.textures.get(run.image));
        gl.drawArrays(gl.TRIANGLES, run.first, run.count);
      }
      gl.disable(gl.BLEND);
    }
  }
  copyBackground(w, h, mask) {
    const gl = this.gl;
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.hdrInto);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, this.copyInto);
    gl.blitFramebuffer(0, 0, w, h, 0, 0, w, h, mask, gl.NEAREST);
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.hdrInto);
  }
  // The shadow camera is independent of the headset. Reuse its depth only
  // when every input to the shadow vertex shaders is unchanged. Numeric
  // slots can be reassigned and the worker recycles transform buffers.
  sameShadow(frame, casters) {
    if (!this.xrOpaque) return false;
    const key=this.shadowKey??={view:new Float32Array(16),items:[],valid:false};
    const {view,transforms}=frame;
    let same=key.valid && casters.length===key.items.length;
    key.valid=false;
    for(let k=0;k<16;k++){
      const value=view[16+k];
      if(key.view[k]!==value)same=false;
      key.view[k]=value;
    }
    key.items.length=casters.length;
    for(let i=0;i<casters.length;i++){
      const one=casters[i], mesh=this.meshes.get(one.slot);
      // Hand deformation is evaluated in the shader at display frequency.
      if(this.pulled.has(one))return false;
      const entry=key.items[i]??={world:new Float32Array(16)};
      if(entry.mesh!==mesh || entry.geometry!==mesh.geometry ||
         entry.count!==one.count || entry.phase!==mesh.phase)same=false;
      entry.mesh=mesh;entry.geometry=mesh.geometry;
      entry.count=one.count;entry.phase=mesh.phase;
      for(let k=0;k<16;k++){
        const value=transforms[one.worldOffset+k];
        if(entry.world[k]!==value)same=false;
        entry.world[k]=value;
      }
    }
    key.valid=true;
    return same;
  }
  /** @param {SceneFrame} frame */
  drawScene(frame, w, h) {
    const gl = this.gl;
    const solid = [], clear = [], shadow = [], around = frame.night ? this.night : this.room;
    const s = this.samples;
    const grip=preview(this.grip), pulled=this.pulled;
    pulled.clear();
    // Only a new worker sample may start a new blend. The two eye draws and
    // the light-space pass use the same phase, even when the worker is late.
    s.phase = Math.max(s.phase, Number.isFinite(this.blend) ? Math.min(1,this.blend) : 1);
    for (const one of frame.items) {
      const mesh=this.meshes.get(one.slot);
      if (mesh.seen !== s.epoch) {
        mesh.animate = !!mesh.prior && mesh.updated === s.epoch &&
          mesh.material === one.material && mesh.count === one.count;
        mesh.seen=s.epoch; mesh.material=one.material; mesh.count=one.count;
      }
      mesh.phase = mesh.animate ? s.phase : 1;
      let box=mesh.phase < 1 ? mesh.sweep : mesh.box;
      if (grip && this.materials[one.material].name===(this.grip.leg?'meat':'skin') &&
          nearGrip(mesh.box,frame.transforms,one.worldOffset,grip)) {
        pulled.add(one);
        box=null; // The preview may bring a nearby tuft back into either eye.
      }
      // The sun is independent of both eyes. Off-screen casters still cast.
      if (!this.reuseShadow && one.shadow && visible(box,frame.transforms,one.worldOffset,frame.view,16)) shadow.push(one);
      if (visible(box,frame.transforms,one.worldOffset,frame.view,0))
        (this.materials[one.material].clear ? clear : solid).push(one);
    }
    const place = (p, one) => {
      // Leather panels, their fur and most scenery share a transform.
      // Uniforms persist per linked program, including between the eyes.
      const data=frame.transforms, at=one.worldOffset;
      if (p.lastWorld) {
        let k=0;
        while(k<16 && p.lastWorld[k]===data[at+k]) k++;
        if(k===16) return;
      } else p.lastWorld=new Float32Array(16);
      for (let k=0;k<16;k++) p.lastWorld[k]=data[at+k];
      gl.uniformMatrix4fv(p.at.u_world, false, data, at, 16);
      if (p.at.u_turn) gl.uniformMatrix3fv(p.at.u_turn, false, WebGL2Renderer.turned(data, at));
    };
    const put = (p,one,mesh) => {
      if (p.at.u_grip) {
        const g=grip && pulled.has(one) ? grip : null;
        // Depth shaders also draw non-skin objects. Explicitly clear the
        // previous uniform on the first unaffected draw, including release.
        if (p.grip !== g) {
          if (g) {
            const {at,delta,scale,radius}=g;
            gl.uniform4f(p.at.u_grip,at[0],at[1],at[2],1/radius);
            gl.uniform3f(p.at.u_pull,delta[0]*scale,delta[1]*scale,delta[2]*scale);
          } else gl.uniform4f(p.at.u_grip,0,0,0,0);
          p.grip=g;
        }
        if (g) {
          this.gripDraws++;
          if (mesh.density) this.gripHairDraws++;
        }
      }
      if (p.at.u_blend && mesh.phase < .999) {
        this.blendedDraws++;
        if(this.materials[one.material].name==='skin') this.blendedSkinDraws++;
      }
      if (p.at.u_blend && p.phase !== mesh.phase) {
        gl.uniform1f(p.at.u_blend,mesh.phase);
        p.phase=mesh.phase;
      }
      gl.bindVertexArray(mesh.list);
      if (mesh.density) {
        this.bind(p,'u_guides',mesh.guides);
        // As with the leather, both faces are visible (culling is off).
        gl.drawArraysInstanced(gl.TRIANGLES,0,mesh.density*3,mesh.faces);
        this.gpuHairDraws++;
      } else gl.drawElements(gl.TRIANGLES, one.count, gl.UNSIGNED_INT, 0);
    };
    const plain = (base, list) => {
      let current;
      for (const one of list) {
        const mesh=this.meshes.get(one.slot), p=mesh.density ? base.hair : base;
        if (current!==p) { this.ready(p); gl.useProgram(p); current=p; }
        place(p,one); put(p,one,mesh);
      }
    };
    gl.vertexAttrib4f(3, 1, 1, 1, 1); gl.disable(gl.BLEND); gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.depthFunc(gl.LESS); gl.colorMask(true, true, true, true);
    if(!this.reuseShadow){
      if(this.sameShadow(frame,shadow))this.shadowHits++;
      else {
        gl.bindFramebuffer(gl.FRAMEBUFFER,this.shadowInto);
        gl.viewport(0,0,512,512);
        gl.clearDepth(1);gl.clear(gl.DEPTH_BUFFER_BIT);
        plain(this.dark,shadow);
        this.shadowPasses++;
      }
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.hdrInto); gl.viewport(0, 0, w, h); gl.clearColor(.018, .0196, .0228, 1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    // XR draws every opaque surface, including the instanced hair, just
    // once per eye. Keep LEQUAL and draw order for coincident surfaces.
    if(!this.xrOpaque){
      gl.colorMask(false,false,false,false);
      plain(this.solid,solid);
      gl.colorMask(true,true,true,true);
      gl.depthMask(false);
      this.depthPasses++;
    }
    gl.depthFunc(gl.LEQUAL);
    let last,lastProgram; const use = one => {
      const material=this.materials[one.material], mesh=this.meshes.get(one.slot);
      const base=this.programs.get(material.name), p=mesh.density ? base.hair : base;
      if (last !== material || lastProgram !== p) {
        last=material; lastProgram=p; this.ready(p); gl.useProgram(p);
        gl.uniform2f(p.at.u_size, w, h);
        for (const [name, number] of material.images) this.bind(p, name, this.textures.get(number));
        this.bind(p,'e_shadow',this.shadow); this.bind(p,'e_dfg',this.dfg);
        this.bind(p,'e_diffuse',around.soft,gl.TEXTURE_CUBE_MAP);
        this.bind(p,'e_specular',around.sharp,gl.TEXTURE_CUBE_MAP);
        this.bind(p,'e_solid',this.copy); this.bind(p,'e_solidDepth',this.copyFar);
      }
      place(p,one); put(p,one,mesh);
    };
    solid.forEach(use);
    if(this.xrOpaque)gl.depthMask(false);
    if (clear.length) {
      let mask = 0;
      for (const one of clear) mask |= this.programs.get(this.materials[one.material].name).backgroundMask;
      if (mask) this.copyBackground(w, h, mask);
      gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA); clear.forEach(use);
    }
  }
  whole(p, from, to, w = this.w, h = this.h) { const gl = this.gl; gl.bindFramebuffer(gl.FRAMEBUFFER, to); gl.viewport(0, 0, w, h); this.ready(p); gl.useProgram(p); this.bind(p, 'u_from', from); if (p.at.u_size) gl.uniform2f(p.at.u_size, w, h); gl.bindVertexArray(this.empty); gl.drawArrays(gl.TRIANGLES, 0, 3); }
  pixels(release) {
    const gl = this.gl;
    if (this.lastStereo) this.resolveEye(this.lastStereo, this.lastStereo.panel);
    if (!this.printed) {
      this.printed = this.plain(gl.RGBA8, 1920, 1080, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR);
      this.printInto = this.into([this.printed]);
    }
    this.whole(this.show, this.final, this.printInto, 1920, 1080);
    const all = new Uint8Array(1920 * 1080 * 4);
    gl.readPixels(0, 0, 1920, 1080, gl.RGBA, gl.UNSIGNED_BYTE, all);
    if (release) {
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      gl.deleteFramebuffer(this.printInto);
      gl.deleteTexture(this.printed);
      this.printed = this.printInto = null;
    }
    return all;
  }
  static turned(m, a) {
    const x = m[a], y = m[a + 1], z = m[a + 2], b = m[a + 4], c = m[a + 5], d = m[a + 6], e = m[a + 8], f = m[a + 9], g = m[a + 10], t = WebGL2Renderer.turn;
    t[0] = c * g - d * f; t[1] = d * e - b * g; t[2] = b * f - c * e; t[3] = z * f - y * g; t[4] = x * g - z * e; t[5] = y * e - x * f; t[6] = y * d - z * c; t[7] = z * b - x * d; t[8] = x * c - y * b; const det = x * t[0] + y * t[1] + z * t[2]; if (det) for (let n = 0; n < 9; n++) t[n] /= det; return t;
  }
}
WebGL2Renderer.turn = new Float32Array(9); WebGL2Renderer.ascent = 1.13; // the line of letters as macOS places it: ascent and half of the gap

// Keep the opaque/depth copies eye-local for the original refraction and soft fire.
// The two HDR scenes share the light-space depth texture. Only presentation is multiview.
const screenStereo = SCREEN.replace('#version 300 es', '#version 300 es\n#extension GL_EXT_multiview : require\nflat out highp int layer;')
  .replace('void main() {','void main() { layer = int(gl_ViewIndex);');
const wordsStereo = WORDS_VERTEX.replace('#version 300 es', '#version 300 es\n#extension GL_EXT_multiview : require')
  .replace('uniform mat4 u_panel;', 'uniform mat4 u_panel, u_panelRight;')
  .replace('u_panel * vec4(at, 0.0, 1.0);', '(int(gl_ViewIndex) == 0 ? u_panel : u_panelRight) * vec4(at, 0.0, 1.0); gl_Position.y = -gl_Position.y;');

WebGL2Renderer.prototype.stereo = function(width,height,draw) {
  const gl=this.gl;
  if(gl.isContextLost()) return;
  this.sized(width,height);
  if(!this.pair || this.pair.left!==this.toned) {
    const target=this.plain(gl.RGBA8,width,height,gl.RGBA,gl.UNSIGNED_BYTE,null,gl.LINEAR);
    const into=this.into([target]);
    this.own.push(target); this.ways.push(into);
    this.pair={left:this.toned,leftInto:this.tonedInto,right:target,rightInto:into};
  }
  const pair=this.pair;
  let leftPanel,leftMarkers;
  this.offscreen=true;
  try {
    draw(0);
    leftPanel=this.panel;
    leftMarkers=this.overlay.markers;
    this.toned=pair.right;
    this.tonedInto=pair.rightInto;
    draw(1);
  } finally {
    this.toned=pair.left;
    this.tonedInto=pair.leftInto;
    this.offscreen=false;
  }
  const p=this.ready(this.dual??=this.link(screenStereo,EDGES(true),'OpenXR FXAA'));
  gl.useProgram(p);
  this.bind(p,'u_right',pair.right);
  this.whole(p,pair.left,null,width,height);
  this.drawOverlay(this.overlay,leftPanel,this.panel);
  if(leftMarkers || this.overlay.markers) {
    // Discard the other eye by placing all its vertices outside the frustum.
    const hidden=new Float32Array(16);hidden[12]=4;hidden[15]=1;
    if(leftMarkers)this.drawOverlay(leftMarkers,leftPanel,hidden);
    if(this.overlay.markers)this.drawOverlay(this.overlay.markers,hidden,this.panel);
  }
  this.lastStereo={corners:this.overlay.corners,runs:this.overlay.runs,panel:leftPanel};
  this.overlay=null;
  gl.bindVertexArray(null);
};
