// Ordinary three.js use of what the WebGL2 layer lacked: one small picture per case, all in one canvas (4 x 4 cells).
import * as THREE from 'three';
const c = document.getElementById('c'); c.width = c.height = 400; c.style.width = c.style.height = '400px';
const r = new THREE.WebGLRenderer({canvas: c, stencil: true, antialias: false, preserveDrawingBuffer: true}); r.setPixelRatio(1); r.setSize(400, 400, false); r.autoClear = false;
r.outputColorSpace = THREE.LinearSRGBColorSpace; r.setClearColor(0x102030, 1); r.clear();
let cell = 0; const at = () => [cell % 4 * 100, (cell / 4 | 0) * 100];
const flat = (color, o = {}) => new THREE.MeshBasicMaterial({color, ...o});
const cam = new THREE.OrthographicCamera(-1, 1, 1, -1, -10, 10);
function show(name, fill, camera = cam) {
  try { const s = new THREE.Scene(); fill(s); const [x, y] = at(); r.setRenderTarget(null); r.setViewport(x, y, 100, 100); r.setScissor(x, y, 100, 100); r.setScissorTest(true); r.render(s, camera); r.setScissorTest(false); console.log('three-mix ' + name + ' OK'); }
  catch (e) { console.log('three-mix ' + name + ' THROW ' + e.message); }
  cell++;
}
const quad = m => new THREE.Mesh(new THREE.PlaneGeometry(1.8, 1.8), m);
show('batched', s => { const b = new THREE.BatchedMesh(4, 200, 400, flat(0xffffff)); const g = [b.addGeometry(new THREE.CircleGeometry(.35, 12)), b.addGeometry(new THREE.PlaneGeometry(.6, .6))];
  for (let i = 0; i < 4; i++) { const k = b.addInstance(g[i % 2]); b.setMatrixAt(k, new THREE.Matrix4().makeTranslation(i % 2 - .5, (i >> 1) - .5, 0)); b.setColorAt(k, new THREE.Color([0xff4040, 0x40ff40, 0x4080ff, 0xffff40][i])); } s.add(b); });
const pts = [[-.8, -.6], [.7, -.8], [.8, .5], [-.2, .8]].map(p => new THREE.Vector3(...p, 0));
show('line loop', s => s.add(new THREE.LineLoop(new THREE.BufferGeometry().setFromPoints(pts), new THREE.LineBasicMaterial({color: 0xffffff}))));
show('line loop indexed', s => { const g = new THREE.BufferGeometry().setFromPoints(pts); g.setIndex([0, 2, 1, 3]); s.add(new THREE.LineLoop(g, new THREE.LineBasicMaterial({color: 0xffff00}))); });
show('stencil', s => { const w = flat(0xffffff, {colorWrite: false, depthWrite: false, stencilWrite: true, stencilRef: 1, stencilZPass: THREE.ReplaceStencilOp}); const a = new THREE.Mesh(new THREE.CircleGeometry(.6, 24), w); a.renderOrder = 0;
  const b = quad(flat(0xff8000, {stencilWrite: true, stencilRef: 1, stencilFunc: THREE.EqualStencilFunc})); b.renderOrder = 1; const d = quad(flat(0x0040c0, {stencilWrite: true, stencilRef: 1, stencilFunc: THREE.NotEqualStencilFunc, stencilZPass: THREE.IncrementStencilOp})); d.renderOrder = 2; s.add(a, b, d); });
for (const samples of [0, 4]) show('stencil target ' + samples, s => { const t = new THREE.WebGLRenderTarget(64, 64, {stencilBuffer: true, samples}); const q = new THREE.Scene();
  const a = new THREE.Mesh(new THREE.CircleGeometry(.7, 5), flat(0xffffff, {colorWrite: false, depthWrite: false, stencilWrite: true, stencilRef: 3, stencilZPass: THREE.ReplaceStencilOp})); const b = quad(flat(0x20ff80, {stencilWrite: true, stencilRef: 3, stencilFunc: THREE.EqualStencilFunc})); b.renderOrder = 1; q.add(a, b);
  r.setRenderTarget(t); r.clear(); r.render(q, cam); s.add(quad(flat(0xffffff, {map: t.texture}))); });
show('framebuffer copy', s => { const t = new THREE.FramebufferTexture(100, 100); r.setRenderTarget(null); r.copyFramebufferToTexture(t, new THREE.Vector2(0, 300)); s.add(quad(flat(0xffffff, {map: t}))); });
const data = (f, w = 4, h = 4, n = 4, T = Uint8Array) => { const a = new T(w * h * n); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) for (let k = 0; k < n; k++) a[(y * w + x) * n + k] = f(x, y, k); return a; };
const tex = (a, w, h, ...o) => { const t = new THREE.DataTexture(a, w, h, ...o); t.needsUpdate = true; return t; };
show('texture copy', s => { const a = tex(data((x, y, k) => k == 3 ? 255 : k == 0 ? x * 32 : k == 1 ? y * 32 : 80, 8, 8), 8, 8), b = tex(data((x, y, k) => k == 3 ? 255 : 30, 8, 8), 8, 8); r.initTexture(a); r.initTexture(b);
  r.copyTextureToTexture(a, b, new THREE.Box2(new THREE.Vector2(2, 1), new THREE.Vector2(7, 5)), new THREE.Vector2(1, 3)); s.add(quad(flat(0xffffff, {map: b}))); });
show('target copy', s => { const a = new THREE.WebGLRenderTarget(16, 16), b = new THREE.WebGLRenderTarget(16, 16); const q = new THREE.Scene(); q.add(new THREE.Mesh(new THREE.CircleGeometry(.8, 3), flat(0xff40ff))); r.setRenderTarget(a); r.clear(); r.render(q, cam); r.setRenderTarget(b); r.clear();
  r.copyTextureToTexture(a.texture, b.texture, new THREE.Box2(new THREE.Vector2(0, 0), new THREE.Vector2(12, 9)), new THREE.Vector2(3, 5)); s.add(quad(flat(0xffffff, {map: b.texture}))); });
show('red formats', s => { [[THREE.RedFormat, THREE.UnsignedByteType, Uint8Array, 1, 60], [THREE.RedFormat, THREE.FloatType, Float32Array, 1, .25], [THREE.RGFormat, THREE.HalfFloatType, null, 2, .25], [THREE.RGBFormat, THREE.UnsignedInt5999Type, 'e', 1, 0]].forEach(([f, ty, T, n, u], i) => {
  const a = T === null ? new Uint16Array(32).map((_, k) => THREE.DataUtils.toHalfFloat((k >> 1) % 4 * u)) : T === 'e' ? new Uint32Array(16).map((_, k) => (15 << 27 | (k % 4 * 100) << 18 | (k >> 2) * 120 << 9 | 200) >>> 0) : data((x, y) => x * u, 4, 4, n, T);
  const m = new THREE.Mesh(new THREE.PlaneGeometry(.8, .8), flat(0xffffff, {map: tex(a, 4, 4, f, ty)})); m.position.set(i % 2 - .5, (i >> 1) - .5, 0); s.add(m); }); });
show('packed colours', s => { [[THREE.RGBAFormat, THREE.UnsignedShort4444Type, k => (k % 4 * 5) << 12 | (k >> 2) * 5 << 8 | 0x8f], [THREE.RGBAFormat, THREE.UnsignedShort5551Type, k => (k % 4 * 10) << 11 | (k >> 2) * 10 << 6 | 31]].forEach(([f, ty, g], i) => {
  const m = new THREE.Mesh(new THREE.PlaneGeometry(.8, 1.6), flat(0xffffff, {map: tex(new Uint16Array(16).map((_, k) => g(k)), 4, 4, f, ty)})); m.position.x = i - .5; s.add(m); }); });
show('points', s => { const m = new THREE.ShaderMaterial({vertexShader: 'void main(){gl_Position=vec4(position,1.);gl_PointSize=60.;}', fragmentShader: 'void main(){gl_FragColor=vec4(gl_PointCoord,0.,1.);}'}); s.add(new THREE.Points(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3()]), m));
  });
show('points in a target', s => { const t = new THREE.WebGLRenderTarget(64, 64), q = new THREE.Scene(); const m = new THREE.ShaderMaterial({vertexShader: 'void main(){gl_Position=vec4(position,1.);gl_PointSize=50.;}', fragmentShader: 'void main(){gl_FragColor=vec4(gl_PointCoord,0.,1.);}'}); q.add(new THREE.Points(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3()]), m)); r.setRenderTarget(t); r.clear(); r.render(q, cam); s.add(quad(flat(0xffffff, {map: t.texture}))); });
show('per 2 instances, u8 indices', s => { const g = new THREE.InstancedBufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute([-.2, -.2, 0, .2, -.2, 0, .2, .2, 0, -.2, .2, 0], 3)); g.setIndex(new THREE.BufferAttribute(new Uint8Array([0, 1, 2, 0, 2, 3]), 1)); g.instanceCount = 4;
  g.setAttribute('tint', new THREE.InstancedBufferAttribute(new Float32Array([1, 0, 0, 0, 1, 1]), 3, false, 2)); g.setAttribute('at', new THREE.InstancedBufferAttribute(new Float32Array([-.7, .5, -.2, .5, .3, .5, .7, -.5]), 2));
  const m = new THREE.Mesh(g, new THREE.ShaderMaterial({vertexShader: 'attribute vec3 tint;attribute vec2 at;varying vec3 v;void main(){v=tint;gl_Position=vec4(position.xy+at,0.,1.);}', fragmentShader: 'varying vec3 v;void main(){gl_FragColor=vec4(v,1.);}'})); m.frustumCulled = false; s.add(m); });
show('float read', s => { const t = new THREE.WebGLRenderTarget(2, 2, {type: THREE.FloatType}); r.setRenderTarget(t); r.setClearColor(0x804020, 1); r.clear(); r.setClearColor(0x102030, 1); const a = new Float32Array(16); r.readRenderTargetPixels(t, 0, 0, 2, 2, a); console.log('three-mix float ' + (Math.abs(a[0] - 128 / 255) < .3 && a[3] === 1 ? 'OK' : 'DIFF') + ' ' + a.slice(0, 4)); s.add(quad(flat(0x336699))); });
