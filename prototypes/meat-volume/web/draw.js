// Draws the restaurant with WebGL 2 from the lists the game hands over, in the order and with the light of the engine:
// shadow, depth, solid things, a copy of them, clear things, tones, smooth edges, words.
// Pictures lie in memory with their upper row first, as in the engine, so that the materials see the same slopes and places; only the last step turns them over.
'use strict';
const FRAME = `
layout(std140) uniform Frame { mat4 f_eyeView; mat4 f_sunView; vec4 f_eye; vec4 f_way; vec4 f_toSun; vec4 f_sun; vec4 f_tone; vec4 f_depth; vec4 f_lamps[32]; };`;
const HEAD = `#version 300 es
precision highp float; precision highp int; precision highp sampler2D; precision highp samplerCube;`;
const VERTEX = HEAD + FRAME + `
layout(location=0) in vec3 position; layout(location=1) in vec3 normal; layout(location=2) in vec2 uv; layout(location=3) in vec4 color;
uniform mat4 u_world; uniform mat3 u_turn; out vec3 i_world, i_normal; out vec2 i_uv; out vec4 i_color; invariant gl_Position;
void main() { vec4 w = u_world * vec4(position, 1.0); i_world = w.xyz; i_normal = u_turn * normal; i_uv = uv; i_color = color; vec4 c = f_eyeView * vec4(w.xyz, 1.0); gl_Position = vec4(c.xy, 2.0 * c.z - c.w, c.w); }`;
const DEPTH_VERTEX = shadow => HEAD + FRAME + `
layout(location=0) in vec3 position; uniform mat4 u_world; invariant gl_Position;
void main() { vec4 w = u_world * vec4(position, 1.0); vec4 c = ${shadow ? 'f_sunView' : 'f_eyeView'} * vec4(w.xyz, 1.0); gl_Position = vec4(c.xy, 2.0 * c.z - c.w, c.w); }`;
const NOTHING = HEAD + 'void main() {}';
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
  float lit = 0.0, all = 0.0; vec2 pixel = uv * 512.0 - 0.5, low = floor(pixel), f = pixel - low;
  for (int y = -1; y <= 2; y++) for (int x = -1; x <= 2; x++) {
    float w = (x == -1 ? 1.0 - f.x : x == 2 ? f.x : 1.0) * (y == -1 ? 1.0 - f.y : y == 2 ? f.y : 1.0); vec2 cell = clamp(low + vec2(x, y), 0.0, 511.0), tap = (cell + 0.5) / 512.0;
    lit += (p.z + clamp(dot(slope, tap - uv), -0.02, 0.02) - 0.001 <= texelFetch(e_shadow, ivec2(cell), 0).r ? 1.0 : 0.0) * w; all += w;
  } return lit / all;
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
const EDGES = HEAD + `uniform sampler2D u_from; out vec4 o; float luma(vec3 v) { return dot(v, vec3(0.299, 0.587, 0.114)); }
vec3 line(vec3 s) { return mix(pow((s + 0.055) / 1.055, vec3(2.4)), s / 12.92, lessThanEqual(s, vec3(0.04045))); }
void main() {
  vec2 size = vec2(textureSize(u_from, 0)); ivec2 p = ivec2(gl_FragCoord.xy), hi = ivec2(size) - 1;
  #define AT(x, y) texelFetch(u_from, clamp(p + ivec2(x, y), ivec2(0), hi), 0).rgb
  #define TAP(d) textureLod(u_from, (gl_FragCoord.xy + (d)) / size, 0.0).rgb
  vec3 m = AT(0, 0); float lm = luma(m), a = luma(AT(-1, -1)), b = luma(AT(1, -1)), c = luma(AT(-1, 1)), d = luma(AT(1, 1)), lo = min(lm, min(min(a, b), min(c, d))), up = max(lm, max(max(a, b), max(c, d)));
  if (up - lo >= max(0.0312, up * 0.125)) {
    vec2 way = vec2(-((a + b) - (c + d)), (a + c) - (b + d)); way = clamp(way / (min(abs(way.x), abs(way.y)) + max((a + b + c + d) * 0.03125, 1.0 / 128.0)), vec2(-8.0), vec2(8.0));
    vec3 near = 0.5 * (TAP(way * (1.0 / 3.0 - 0.5)) + TAP(way * (2.0 / 3.0 - 0.5))), wide = near * 0.5 + 0.25 * (TAP(way * -0.5) + TAP(way * 0.5)); float w = luma(wide); m = w < lo || w > up ? near : wide;
  }
  o = vec4(line(m), 1.0);
}`;
const WORDS_VERTEX = HEAD + `layout(location=0) in vec2 at; layout(location=1) in vec2 uv; layout(location=2) in vec4 color; out vec2 i_uv; out vec4 i_color; void main() { gl_Position = vec4(at, 0.0, 1.0); i_uv = uv; i_color = color; }`;
const WORDS = HEAD + `uniform sampler2D u_from; in vec2 i_uv; in vec4 i_color; out vec4 o; void main() { o = textureLod(u_from, i_uv, 0.0) * i_color; }`;
const SHOW = HEAD + `uniform sampler2D u_from; uniform vec2 u_size; out vec4 o; vec3 srgb(vec3 l) { return mix(1.055 * pow(l, vec3(1.0 / 2.4)) - 0.055, l * 12.92, lessThanEqual(l, vec3(0.0031308))); }
void main() { vec2 p = gl_FragCoord.xy / u_size; o = vec4(srgb(textureLod(u_from, vec2(p.x, 1.0 - p.y), 0.0).rgb), 1.0); }`;

class MeatPage {
  constructor(canvas, light) {
    const gl = this.gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, powerPreference: 'high-performance' }); if (!gl) throw Error('WebGL 2 が使えません');
    if (!gl.getExtension('EXT_color_buffer_float') && !gl.getExtension('EXT_color_buffer_half_float')) throw Error('この端末では描画に必要な形式が使えません');
    this.canvas = canvas; this.programs = new Map(); this.materials = []; this.textures = new Map(); this.meshes = new Map(); this.made = new Map(); this.pictures = 0; this.sent = 0; this.drawn = 0; this.light = light; this.sheet = document.createElement('canvas');
    this.sheet.style.cssText = 'position:fixed;left:-9999px;-webkit-font-smoothing:antialiased'; document.body.append(this.sheet); /* thin letters, as in the engine; it counts only for a canvas on the page */ this.pen = this.sheet.getContext('2d'); this.build();
    canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); this.gone = true; this.lost?.(); });
    canvas.addEventListener('webglcontextrestored', () => { this.rebuild(); this.gone = false; this.back?.(); if (this.waiting) { this.waiting = false; requestAnimationFrame(this.round); } });
  }
  // Everything that does not depend on the game.
  build() {
    const gl = this.gl; if (!gl.getExtension('EXT_color_buffer_float')) gl.getExtension('EXT_color_buffer_half_float');
    this.empty = gl.createVertexArray(); this.words = gl.createVertexArray(); this.wordList = gl.createBuffer(); gl.bindVertexArray(this.words); gl.bindBuffer(gl.ARRAY_BUFFER, this.wordList);
    for (const [n, size, at] of [[0, 2, 0], [1, 2, 8], [2, 4, 16]]) { gl.enableVertexAttribArray(n); gl.vertexAttribPointer(n, size, gl.FLOAT, false, 32, at); }
    this.frame = gl.createBuffer(); gl.bindBuffer(gl.UNIFORM_BUFFER, this.frame); gl.bufferData(gl.UNIFORM_BUFFER, 224 + 512, gl.DYNAMIC_DRAW); gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, this.frame);
    this.solid = this.link(DEPTH_VERTEX(false), NOTHING); this.dark = this.link(DEPTH_VERTEX(true), NOTHING); this.tone = this.link(SCREEN, TONE); this.edges = this.link(SCREEN, EDGES); this.word = this.link(WORDS_VERTEX, WORDS); this.show = this.link(SCREEN, SHOW);
    this.texture(0, 1, 1, new Uint8Array([255, 255, 255, 255]), 0, 0, 0); this.night = this.cubes(this.light.night); this.room = this.cubes(this.light.room);
    this.dfg = this.plain(gl.RGBA8, 16, 16, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(this.light.table), gl.LINEAR);
    this.shadow = this.plain(gl.DEPTH_COMPONENT32F, 512, 512, gl.DEPTH_COMPONENT, gl.FLOAT, null, gl.NEAREST); this.shadowInto = this.into([], this.shadow);
  }
  // The graphics card forgot everything: the same programs and images again; the meshes come with the next picture.
  rebuild() {
    this.meshes.clear(); this.textures.clear(); this.own = this.ways = this.printed = undefined; this.w = this.h = 0; this.build(); for (const [name, p] of this.programs) this.programs.set(name, Object.assign(this.link(p.from[0], p.from[1], name), { glsl: p.glsl })); for (const again of [...this.made.values()]) again(); this.renew?.();
  }
  link(vertex, fragment, name) {
    const gl = this.gl; if (gl.isContextLost()) return { name, at: {}, units: {}, from: [vertex, fragment] }; const p = gl.createProgram(); for (const [kind, text] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) { const s = gl.createShader(kind); gl.shaderSource(s, text); gl.compileShader(s); gl.attachShader(p, s); p[kind] = s; }
    gl.linkProgram(p); p.name = name; p.at = {}; p.from = [vertex, fragment]; return p;
  }
  ready(p) {
    if (p.ok) return p; const gl = this.gl; if (gl.isContextLost()) { p.units = {}; return p; } if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw Error((p.name ?? '') + ' ' + gl.getProgramInfoLog(p) + gl.getShaderInfoLog(p[gl.VERTEX_SHADER]) + gl.getShaderInfoLog(p[gl.FRAGMENT_SHADER]));
    for (let n = 0, many = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); n < many; n++) { const u = gl.getActiveUniform(p, n); p.at[u.name] = gl.getUniformLocation(p, u.name); }
    const block = gl.getUniformBlockIndex(p, 'Frame'); if (block !== gl.INVALID_INDEX) gl.uniformBlockBinding(p, block, 0); gl.useProgram(p); let unit = 0; p.units = {}; for (const name in p.at) if (!/^u_(world|turn|size)$/.test(name)) { gl.uniform1i(p.at[name], unit); p.units[name] = unit++; }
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
    const p = this.link(VERTEX, HEAD + INPUTS + behind + text + (lit ? LIGHT(lamps) : CLEAR), name); p.glsl = glsl; this.programs.set(name, p);
  }
  material(number, line, clear) { const [name, ...pairs] = line.split(' '); this.materials[number] = { name, clear, images: pairs.map(p => p.split('=')).map(([k, v]) => [k, +v]) }; }
  texture(number, w, h, rgba, srgb, mips, repeat) {
    if (!this.made.has(number)) { rgba = rgba.slice(); this.made.set(number, () => this.texture(number, w, h, rgba, srgb, mips, repeat)); }
    const gl = this.gl, t = this.plain(srgb ? gl.SRGB8_ALPHA8 : gl.RGBA8, w, h, gl.RGBA, gl.UNSIGNED_BYTE, rgba, gl.LINEAR); if (repeat) { gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT); }
    if (mips) { gl.generateMipmap(gl.TEXTURE_2D); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); } this.textures.set(number, t);
  }
  freeTexture(number) { this.gl.deleteTexture(this.textures.get(number)); this.textures.delete(number); this.made.delete(number); }
  text(number, text, size, w, h, middle, weight) {
    this.made.set(number, () => this.text(number, text, size, w, h, middle, weight));
    const c = this.sheet, pen = this.pen, gl = this.gl; if (c.width !== w || c.height !== h) { c.width = w; c.height = h; } else pen.clearRect(0, 0, w, h);
    pen.font = `${weight - 100} ${size}px "Hiragino Sans","Hiragino Kaku Gothic ProN","Yu Gothic UI","Yu Gothic","Meiryo","Noto Sans JP","Noto Sans CJK JP",sans-serif`; pen.fillStyle = '#fff'; pen.textAlign = middle ? 'center' : 'left'; pen.textBaseline = 'alphabetic'; pen.fillText(text, middle ? w / 2 : 4, 4 + size * MeatPage.ascent);
    const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, c); for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v); this.textures.set(number, t);
  }
  mesh(heap, slot, vertices, count, indices, many, colors, tinted) {
    const gl = this.gl; let m = this.meshes.get(slot); if (!m) { m = { list: gl.createVertexArray(), v: gl.createBuffer(), c: gl.createBuffer(), i: gl.createBuffer() }; this.meshes.set(slot, m); gl.bindVertexArray(m.list); gl.bindBuffer(gl.ARRAY_BUFFER, m.v); for (const [n, size, at] of [[0, 3, 0], [1, 3, 12], [2, 2, 24]]) { gl.enableVertexAttribArray(n); gl.vertexAttribPointer(n, size, gl.FLOAT, false, 32, at); } gl.bindBuffer(gl.ARRAY_BUFFER, m.c); gl.vertexAttribPointer(3, 4, gl.FLOAT, false, 16, 0); }
    gl.bindVertexArray(m.list); gl.bindBuffer(gl.ARRAY_BUFFER, m.v); gl.bufferData(gl.ARRAY_BUFFER, heap, gl.DYNAMIC_DRAW, vertices, count * 32); this.sent += count * 32;
    if (indices) { gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, m.i); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, heap, gl.STATIC_DRAW, indices, many * 4); this.sent += many * 4; }
    if (colors) { gl.bindBuffer(gl.ARRAY_BUFFER, m.c); gl.bufferData(gl.ARRAY_BUFFER, heap, gl.DYNAMIC_DRAW, colors, count * 16); this.sent += count * 16; } if (tinted) gl.enableVertexAttribArray(3); else gl.disableVertexAttribArray(3); gl.bindVertexArray(null);
  }
  freeMesh(slot) { const gl = this.gl, m = this.meshes.get(slot); gl.deleteVertexArray(m.list); gl.deleteBuffer(m.v); gl.deleteBuffer(m.c); gl.deleteBuffer(m.i); this.meshes.delete(slot); }

  // ---- one picture ----
  sized(w, h) {
    if (this.w === w && this.h === h) return; const gl = this.gl; for (const t of this.own ?? []) gl.deleteTexture(t); for (const f of this.ways ?? []) gl.deleteFramebuffer(f); this.w = w; this.h = h;
    const color = () => this.plain(gl.RGBA16F, w, h, gl.RGBA, gl.HALF_FLOAT, null, gl.LINEAR), depth = () => this.plain(gl.DEPTH_COMPONENT24, w, h, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT, null, gl.NEAREST);
    this.hdr = color(); this.far = depth(); this.copy = color(); this.copyFar = depth(); this.toned = this.plain(gl.RGBA8, w, h, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR); this.final = this.plain(gl.SRGB8_ALPHA8, w, h, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR); this.own = [this.hdr, this.far, this.copy, this.copyFar, this.toned, this.final];
    this.hdrInto = this.into([this.hdr], this.far); this.copyInto = this.into([this.copy], this.copyFar); this.tonedInto = this.into([this.toned]); this.finalInto = this.into([this.final]); this.ways = [this.hdrInto, this.copyInto, this.tonedInto, this.finalInto];
  }
  draw(heap, ints, floats, view, items, many, lamps, lit, corners, points, runs, count) {
    if (this.gl.isContextLost()) return;
    const gl = this.gl, w = this.canvas.width, h = this.canvas.height; this.sized(w, h); this.pictures++; gl.bindBuffer(gl.UNIFORM_BUFFER, this.frame); gl.bufferSubData(gl.UNIFORM_BUFFER, 0, heap, view, 224); if (lit) gl.bufferSubData(gl.UNIFORM_BUFFER, 224, heap, lamps, lit * 32);
    const all = []; for (let n = 0, at = items >> 2; n < many; n++, at += 20) { const material = this.materials[ints[at + 1]]; all.push({ mesh: this.meshes.get(ints[at]), material, program: this.programs.get(material.name), count: ints[at + 2], shadow: ints[at + 3], world: at + 4 }); } this.drawn = many;
    const place = (p, one) => { const a = one.world; gl.uniformMatrix4fv(p.at.u_world, false, floats, a, 16); if (p.at.u_turn) gl.uniformMatrix3fv(p.at.u_turn, false, MeatPage.turned(floats, a)); }, put = one => { gl.bindVertexArray(one.mesh.list); gl.drawElements(gl.TRIANGLES, one.count, gl.UNSIGNED_INT, 0); };
    const plain = (p, list) => { this.ready(p); gl.useProgram(p); for (const one of list) { place(p, one); put(one); } };
    const solid = all.filter(o => !o.material.clear), clear = all.filter(o => o.material.clear), around = floats[(view >> 2) + 39] ? this.night : this.room;
    gl.vertexAttrib4f(3, 1, 1, 1, 1); gl.disable(gl.BLEND); gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.depthFunc(gl.LESS); gl.colorMask(true, true, true, true);
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.shadowInto); gl.viewport(0, 0, 512, 512); gl.clearDepth(1); gl.clear(gl.DEPTH_BUFFER_BIT); plain(this.dark, all.filter(o => o.shadow));
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.hdrInto); gl.viewport(0, 0, w, h); gl.clearColor(0, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); gl.colorMask(false, false, false, false); plain(this.solid, solid); gl.colorMask(true, true, true, true);
    gl.depthMask(false); gl.depthFunc(gl.LEQUAL); let last; const use = one => {
      const p = this.ready(one.program); if (last !== one.material) { last = one.material; gl.useProgram(p); gl.uniform2f(p.at.u_size, w, h); for (const [name, number] of one.material.images) this.bind(p, name, this.textures.get(number)); this.bind(p, 'e_shadow', this.shadow); this.bind(p, 'e_dfg', this.dfg); this.bind(p, 'e_diffuse', around.soft, gl.TEXTURE_CUBE_MAP); this.bind(p, 'e_specular', around.sharp, gl.TEXTURE_CUBE_MAP); this.bind(p, 'e_solid', this.copy); this.bind(p, 'e_solidDepth', this.copyFar); }
      place(p, one); put(one); };
    solid.forEach(use);
    if (clear.length) {
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.hdrInto); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, this.copyInto); gl.blitFramebuffer(0, 0, w, h, 0, 0, w, h, gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT, gl.NEAREST);
      gl.bindFramebuffer(gl.FRAMEBUFFER, this.hdrInto); gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA); clear.forEach(use);
    }
    gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND); this.whole(this.tone, this.hdr, this.tonedInto); this.whole(this.edges, this.toned, this.finalInto);
    if (points) {
      const p = this.ready(this.word); gl.useProgram(p); gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA); gl.bindVertexArray(this.words); gl.bindBuffer(gl.ARRAY_BUFFER, this.wordList); gl.bufferData(gl.ARRAY_BUFFER, heap, gl.STREAM_DRAW, corners, points * 32);
      for (let n = 0, at = runs >> 2; n < count; n++, at += 3) { this.bind(p, 'u_from', this.textures.get(ints[at])); gl.drawArrays(gl.TRIANGLES, ints[at + 1], ints[at + 2]); } gl.disable(gl.BLEND);
    }
    this.whole(this.show, this.final, null); gl.bindVertexArray(null);
  }
  whole(p, from, to, w = this.w, h = this.h) { const gl = this.gl; gl.bindFramebuffer(gl.FRAMEBUFFER, to); gl.viewport(0, 0, w, h); this.ready(p); gl.useProgram(p); this.bind(p, 'u_from', from); if (p.at.u_size) gl.uniform2f(p.at.u_size, w, h); gl.bindVertexArray(this.empty); gl.drawArrays(gl.TRIANGLES, 0, 3); }
  // The last picture for the book of the evening, 1920 by 1080, upper row first.
  read(rgba) { const all = this.pixels(); for (let y = 0; y < 1080; y++) rgba.set(all.subarray((1079 - y) * 7680, (1080 - y) * 7680), y * 7680); }
  photo(text) { const all = this.pixels(), gl = this.gl; gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.deleteFramebuffer(this.printInto); gl.deleteTexture(this.printed); this.printed = this.printInto = null; this.album?.take(all, text); }
  pixels() {
    const gl = this.gl; if (!this.printed) { this.printed = this.plain(gl.RGBA8, 1920, 1080, gl.RGBA, gl.UNSIGNED_BYTE, null, gl.LINEAR); this.printInto = this.into([this.printed]); } this.whole(this.show, this.final, this.printInto, 1920, 1080); const all = new Uint8Array(1920 * 1080 * 4); gl.readPixels(0, 0, 1920, 1080, gl.RGBA, gl.UNSIGNED_BYTE, all); return all;
  }
  static turned(m, a) {
    const x = m[a], y = m[a + 1], z = m[a + 2], b = m[a + 4], c = m[a + 5], d = m[a + 6], e = m[a + 8], f = m[a + 9], g = m[a + 10], t = MeatPage.turn;
    t[0] = c * g - d * f; t[1] = d * e - b * g; t[2] = b * f - c * e; t[3] = z * f - y * g; t[4] = x * g - z * e; t[5] = y * e - x * f; t[6] = y * d - z * c; t[7] = z * b - x * d; t[8] = x * c - y * b; const det = x * t[0] + y * t[1] + z * t[2]; if (det) for (let n = 0; n < 9; n++) t[n] /= det; return t;
  }

  // ---- the hands and the clock ----
  run(frame, pointer, key, wheel, renew, hear) {
    this.renew = renew; const c = this.canvas, kinds = { Move: 0, Down: 1, Up: 2, Cancel: 3, CancelAll: 4 }, at = e => { const r = c.getBoundingClientRect(); return [(e.clientX - r.left) / r.width, (e.clientY - r.top) / r.height]; }, fingers = new Map();
    const finger = e => { if (e.pointerType === 'mouse') return; e.preventDefault(); const kind = { pointerdown: 1, pointermove: 0, pointerup: 2, pointercancel: 3 }[e.type]; if (kind === 1) { let n = 0; while ([...fingers.values()].includes(n)) n++; fingers.set(e.pointerId, n); try { c.setPointerCapture(e.pointerId); } catch {} } const who = fingers.get(e.pointerId); if (who === undefined) return; pointer(who, kind, 0, ...at(e)); if (kind > 1) fingers.delete(e.pointerId); };
    for (const k of ['pointerdown', 'pointermove', 'pointerup', 'pointercancel']) c.addEventListener(k, finger, { passive: false });
    c.addEventListener('lostpointercapture', e => {
      const who = fingers.get(e.pointerId);
      if (who === undefined) return; // normal pointerup already consumed it
      fingers.delete(e.pointerId);
      pointer(who, kinds.Cancel, 0, ...at(e));
    });
    const button = e => e.button === 2 ? -2 : e.button === 1 ? -3 : -1; let held = 0, touched = 0; addEventListener('touchstart', () => touched = performance.now(), { passive: true }); const real = () => performance.now() - touched > 1000; // a finger is followed by an invented mouse
    c.addEventListener('mousedown', e => { if (!real()) return; e.preventDefault(); held++; focus(); pointer(button(e), 1, 0, ...at(e)); }); addEventListener('mouseup', e => { if (!held) return; held--; pointer(button(e), 2, 0, ...at(e)); }); addEventListener('mousemove', e => { if (held && !e.buttons) { held = 0; pointer(-1, 2, -1, ...at(e)); } /* let go outside the frame of the page */ if (real()) pointer(-1, 0, 0, ...at(e)); });
    c.addEventListener('contextmenu', e => e.preventDefault()); c.addEventListener('wheel', e => { e.preventDefault(); wheel(-e.deltaY * (e.deltaMode ? 30 : 1)); }, { passive: false }); addEventListener('blur', () => { held = 0; fingers.clear(); pointer(-1, 4, 0, 0, 0); });
    const names = ['Escape', 'KeyR', 'KeyF', 'KeyM', 'Space', 'Enter', 'KeyT', 'KeyQ', 'KeyE']; for (const [type, down] of [['keydown', 1], ['keyup', 0]]) addEventListener(type, e => { const n = names.indexOf(e.code); if (n >= 0 && !e.repeat && !e.metaKey && !e.ctrlKey) { e.preventDefault(); key(n, down); } });
    this.times = []; let before = 0; const round = this.round = now => {
      if (this.gone) { this.waiting = true; return; } if (this.album?.open) { before = now; requestAnimationFrame(round); return; } this.store.picture();
      const from = performance.now(); let end; try { end = frame(); this.heard = performance.now(); if (end === 2) { (this.making ??= []).push(performance.now() - from); requestAnimationFrame(this.round); return; } if (end >= 0) this.sound.picture(hear); this.heard = performance.now() - this.heard; } catch (e) { this.stopped?.(e); throw e; } const to = performance.now(); if (this.keep) this.times.push([now - before, to - from, this.sent, this.drawn, this.heard]); before = now; this.sent = 0; if (end < 0) { this.stopped?.(Error('ゲームが止まりました')); return; } if (this.pictures === 1) this.first?.(); requestAnimationFrame(round); };
    requestAnimationFrame(round);
  }
}
MeatPage.turn = new Float32Array(9); MeatPage.ascent = 1.13; // the line of letters as macOS places it: ascent and half of the gap
