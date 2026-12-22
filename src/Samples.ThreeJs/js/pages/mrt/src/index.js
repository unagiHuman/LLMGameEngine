import * as THREE from 'three';
// MRT cases whose pixels are read back and printed; run in Chrome and in the engine, the lines must be equal.
const r = new THREE.WebGLRenderer(); r.setSize(innerWidth, innerHeight); document.body.appendChild(r.domElement);
const gl = r.getContext(), px = new Uint8Array(4), lines = [];
const say = s => { lines.push(s); console.log(s); };
const cam = new THREE.Camera(), q = new THREE.Mesh(new THREE.PlaneGeometry(2, 2)), s = new THREE.Scene(); q.frustumCulled = false; s.add(q);
const VS = 'uniform float z; void main(){gl_Position=vec4(position.xy,z,1.0);}';
const mk = (f, o = {}) => new THREE.ShaderMaterial({glslVersion: THREE.GLSL3, vertexShader: VS, fragmentShader: f, depthTest: false, depthWrite: false, blending: THREE.NoBlending, ...o, uniforms: {z: {value: 0}, ...o.uniforms}});
const go = (m, t) => { q.material = m; r.setRenderTarget(t); r.render(s, cam); };
const c = new THREE.WebGLRenderTarget(8, 8, {depthBuffer: false});
const show = mk('uniform sampler2D t; uniform ivec2 p; out vec4 o; void main(){ o=texelFetch(t, p, 0); }', {uniforms: {t: {value: null}, p: {value: new THREE.Vector2()}}});
const read = (t, x = 2, y = 2) => t.textures.map(tex => { show.uniforms.t.value = tex; show.uniforms.p.value.set(x, y); go(show, c); r.readRenderTargetPixels(c, 0, 0, 1, 1, px); return [...px].join(','); }).join(' | ');
const N = {minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter};
const out3 = 'layout(location=0) out vec4 a; layout(location=1) out vec4 b; layout(location=2) out vec4 c3;';
const three = (x, o) => mk(out3 + `void main(){ a=vec4(${x},0.0,0.0,0.4); b=vec4(0.0,${x},0.0,0.4); c3=vec4(0.0,0.0,${x},0.4); }`, o);
const test = (name, f) => { try { say(name + ': ' + f()); } catch (e) { say(name + ': THROW ' + e.message); } r.setRenderTarget(null); r.setClearColor(0, 0); r.autoClear = true; };

test('limits>=4', () => [gl.getParameter(gl.MAX_DRAW_BUFFERS) >= 4, gl.getParameter(gl.MAX_COLOR_ATTACHMENTS) >= 4].join());
test('clear all', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, ...N}); r.setClearColor(0x336699, 1); r.setRenderTarget(t); r.clear(); return read(t); });
test('mixed formats', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, ...N, depthBuffer: false}); t.textures[1].type = THREE.HalfFloatType; t.textures[2].type = THREE.FloatType; go(three('0.6'), t); return read(t); });
test('blend over', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, ...N, depthBuffer: false}); r.setClearColor(0xffffff, 1); go(three('0.6', {blending: THREE.NormalBlending, transparent: true}), t); return read(t); });
test('blend add', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, ...N, depthBuffer: false}); r.setClearColor(0x202020, 1); go(three('0.6', {blending: THREE.AdditiveBlending, transparent: true}), t); return read(t); });
test('depth test', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, ...N}); const d = {depthTest: true, depthWrite: true}; go(three('0.2', {...d, uniforms: {z: {value: -0.5}}}), t); r.autoClear = false; go(three('0.8', {...d, uniforms: {z: {value: 0.5}}}), t); return read(t); });
test('scissor viewport', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 2, ...N, depthBuffer: false}); t.viewport.set(0, 0, 4, 4); go(mk('layout(location=0) out vec4 a; layout(location=1) out vec4 b; void main(){ a=vec4(1.0,0.0,0.0,1.0); b=vec4(gl_FragCoord.xy/8.0,0.0,1.0); }'), t); return read(t, 1, 3) + ' ; ' + read(t, 5, 5); });
for (const samples of [4]) for (const depthBuffer of [false, true]) for (const [n, type] of [['byte', THREE.UnsignedByteType], ['half', THREE.HalfFloatType]])
  test(`msaa ${samples} depth=${depthBuffer} ${n}`, () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 3, samples, type, depthBuffer, ...N}); go(three('0.6'), t); const a = read(t); go(three('0.2'), t); return a + ' ; ' + read(t); });
test('msaa edge', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 2, samples: 4, depthBuffer: false, ...N}); const g = q.geometry; q.geometry = new THREE.PlaneGeometry(1, 1).rotateZ(0.3); go(mk('layout(location=0) out vec4 a; layout(location=1) out vec4 b; void main(){ a=vec4(1.0,0.0,0.0,1.0); b=vec4(0.0,1.0,0.0,1.0); }'), t); q.geometry = g; return read(t, 4, 4) + ' ; ' + read(t, 0, 0); });
test('mips', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 2, depthBuffer: false, generateMipmaps: true, minFilter: THREE.LinearMipmapLinearFilter}); go(mk('layout(location=0) out vec4 a; layout(location=1) out vec4 b; void main(){ a=vec4(0.2); b=vec4(0.8); }'), t); const m = mk('uniform sampler2D t; out vec4 o; void main(){ o=textureLod(t, vec2(0.5), 2.0); }', {uniforms: {t: {value: null}}}); return t.textures.map(x => { m.uniforms.t.value = x; go(m, c); r.readRenderTargetPixels(c, 0, 0, 1, 1, px); return [...px].join(','); }).join(' | '); });
test('extra output into one target', () => { const t = new THREE.WebGLRenderTarget(8, 8, {depthBuffer: false, ...N}); go(three('0.6'), t); return read(t); });
test('output array', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 2, depthBuffer: false, ...N}); go(mk('layout(location=0) out vec4 o[2]; void main(){ o[0]=vec4(0.2,0.4,0.6,1.0); o[1]=vec4(0.8,0.6,0.4,1.0); }'), t); return read(t); });
test('missing output (draw is an error)', () => { const t = new THREE.WebGLRenderTarget(8, 8, {count: 2, depthBuffer: false, ...N}); r.setClearColor(0x336699, 1); go(new THREE.MeshBasicMaterial({color: 0xffffff}), t); return read(t); });
// Raw WebGL2: drawBuffers with NONE, readBuffer, attachments out of the list.
const raw = (list, after) => {
  const fb = gl.createFramebuffer(), tex = [0, 1, 2].map(() => { const x = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, x); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, 4, 4); return x; });
  gl.bindFramebuffer(gl.FRAMEBUFFER, fb); tex.forEach((x, i) => gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + i, gl.TEXTURE_2D, x, 0));
  if (list) gl.drawBuffers(list.map(i => i < 0 ? gl.NONE : gl.COLOR_ATTACHMENT0 + i));
  const sh = (t, src) => { const x = gl.createShader(t); gl.shaderSource(x, src); gl.compileShader(x); return x; };
  const p = gl.createProgram(); gl.attachShader(p, sh(gl.VERTEX_SHADER, '#version 300 es\nvoid main(){ vec2 p=vec2(gl_VertexID==1?3.0:-1.0, gl_VertexID==2?3.0:-1.0); gl_Position=vec4(p,0.0,1.0); }'));
  gl.attachShader(p, sh(gl.FRAGMENT_SHADER, '#version 300 es\nprecision highp float; ' + out3 + ' void main(){ a=vec4(0.2,0.0,0.0,1.0); b=vec4(0.0,0.4,0.0,1.0); c3=vec4(0.0,0.0,0.6,1.0); }')); gl.linkProgram(p);
  gl.bindVertexArray(null); gl.useProgram(p); gl.disable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE); gl.disable(gl.BLEND); gl.disable(gl.SCISSOR_TEST); gl.colorMask(true, true, true, true); gl.viewport(0, 0, 4, 4);
  gl.clearColor(1, 1, 1, 1); gl.clear(gl.COLOR_BUFFER_BIT); if (after) after(); gl.drawArrays(gl.TRIANGLES, 0, 3);
  const res = [0, 1, 2].map(i => { gl.readBuffer(gl.COLOR_ATTACHMENT0 + i); gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px); return [...px].join(','); }).join(' | ');
  gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.deleteFramebuffer(fb); r.resetState(); return res;
};
test('raw default list', () => raw(null));
test('raw [0,1,2]', () => raw([0, 1, 2]));
test('raw [0,NONE,2]', () => raw([0, -1, 2]));
test('raw [NONE,1]', () => raw([-1, 1]));
test('raw [NONE]', () => raw([-1]));
test('raw change between draws', () => raw([0, 1, 2], () => gl.drawBuffers([gl.NONE, gl.COLOR_ATTACHMENT1])));
document.title = 'done'; window.mrtLines = lines;
r.setRenderTarget(null); r.setAnimationLoop(() => { r.setClearColor(0x204060, 1); r.render(new THREE.Scene(), cam); });
