// js/engine/prepare.js: after it, everything is shown and drawn, and only what three.js makes for the shadows may be new (3 to 6; 26 to 32 without it).
// ?r=gl|nodes  ?t=canvas|target|pass  ?bad=1: one shader that cannot be made  ?plain=1: without prepare  ?top=1: awaited at the top of the module
import {prepare} from '../js/engine/prepare.js';
const Q = new URLSearchParams(location.search), nodes = Q.get('r') === 'nodes', where = Q.get('t') ?? 'canvas', tag = `prepare ${nodes ? 'nodes' : 'gl'} ${where}`;
const THREE = await (nodes ? import('three/webgpu') : import('three')), say = (what, ok, more = '') => console.log(`${tag} ${what} ${ok ? 'OK' : 'DIFF'} ${more}`);
const renderer = nodes ? new THREE.WebGPURenderer({antialias: true}) : new THREE.WebGLRenderer({antialias: true}); if (nodes) await renderer.init();
renderer.setSize(innerWidth, innerHeight); renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.shadowMap.enabled = true; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, .1, 100); camera.position.set(0, 4, 12); camera.lookAt(0, 0, 0);
scene.background = new THREE.Color(0x203040); scene.fog = new THREE.Fog(0x203040, 5, 40); scene.add(new THREE.HemisphereLight(0xffffff, 0x334433, 1));
const sun = new THREE.DirectionalLight(0xffffff, 2); sun.position.set(3, 8, 5); sun.castShadow = true; scene.add(sun);
const off = new THREE.Group(); off.visible = false; off.add(new THREE.PointLight(0xff0000, 9)); scene.add(off); // a light that is out: it must not count
const image = new THREE.DataTexture(new Uint8Array([255, 80, 40, 255]), 1, 1); image.needsUpdate = true; let at = 0;
const put = (o, to = scene) => { o.position.set(at % 7 * 2 - 6, 0, -Math.floor(at++ / 7) * 2); o.castShadow = o.receiveShadow = !o.isSprite; to.add(o); return o; };
const G = () => new THREE.SphereGeometry(.7, 12, 8), M = (type, more) => new THREE[type]({color: 0x88aacc, ...more});
for (const type of ['MeshBasicMaterial', 'MeshLambertMaterial', 'MeshPhongMaterial', 'MeshStandardMaterial', 'MeshPhysicalMaterial', 'MeshToonMaterial', 'MeshNormalMaterial']) put(new THREE.Mesh(G(), M(type)));
put(new THREE.Mesh(G(), M('MeshStandardMaterial', {map: image}))); put(new THREE.Mesh(G(), M('MeshStandardMaterial', {transparent: true, opacity: .5, side: THREE.DoubleSide}))); put(new THREE.Mesh(G(), M('MeshPhysicalMaterial', {clearcoat: 1})));
put(new THREE.Points(G(), M('PointsMaterial', {size: .1}))); put(new THREE.LineSegments(new THREE.WireframeGeometry(G()), M('LineBasicMaterial'))); put(new THREE.Sprite(M('SpriteMaterial')));
const many = put(new THREE.InstancedMesh(G(), M('MeshStandardMaterial'), 3)); for (let i = 0; i < 3; i++) many.setMatrixAt(i, new THREE.Matrix4().makeTranslation(0, i, 0));
const two = new THREE.BoxGeometry(); put(new THREE.Mesh(two, [M('MeshBasicMaterial', {fog: false}), M('MeshLambertMaterial', {flatShading: true}), M('MeshBasicMaterial', {wireframe: true}), M('MeshLambertMaterial'), M('MeshLambertMaterial'), M('MeshLambertMaterial')]));
put(new THREE.Mesh(G(), M('MeshPhongMaterial', {emissive: 0x330000, map: image})), off).visible = false; put(new THREE.Mesh(G(), M('MeshToonMaterial', {map: image}))).position.set(0, 0, 60); // hidden twice; behind the camera
const lod = put(new THREE.LOD()); lod.addLevel(new THREE.Mesh(G(), M('MeshLambertMaterial', {map: image})), 0); lod.addLevel(new THREE.Mesh(G(), M('MeshBasicMaterial', {map: image})), 50);
const child = put(new THREE.Mesh(G(), M('MeshNormalMaterial', {flatShading: true}))); child.add(new THREE.Mesh(G(), M('MeshPhongMaterial', {flatShading: true})));
const wears = scene.children.find(o => o.material?.isMeshBasicMaterial || o.material?.isMeshBasicNodeMaterial), other = M('MeshPhysicalMaterial', {sheen: 1});
if (Q.has('bad')) { let m; if (nodes) { const {wgslFn, glslFn, uv} = await import('three/tsl'); m = new THREE.MeshBasicNodeMaterial(); m.colorNode = (renderer.backend.isWebGLBackend ? glslFn('vec3 wrong(vec2 a) { return a + nothing; }') : wgslFn('fn wrong(a: vec2<f32>) -> vec3<f32> { return a + nothing; }'))(uv()); } else m = new THREE.ShaderMaterial({fragmentShader: 'void main() { gl_FragColor = nothing; }'}); m.name = 'broken'; put(new THREE.Mesh(G(), m)).name = 'the bad one'; }

let made = 0; const gl = nodes ? renderer.backend.gl : renderer.getContext(), device = renderer.backend?.device;
if (gl) { const link = gl.linkProgram; gl.linkProgram = function (p) { made++; return link.call(gl, p); }; }
if (device) for (const n of ['createRenderPipeline', 'createRenderPipelineAsync']) { const make = device[n], proto = Object.getPrototypeOf(device), was = proto[n]; proto[n] = function (d) { made++; return was.call(this, d); }; }
let target = null, post = null; if (where === 'target') target = new THREE.RenderTarget ? new THREE.RenderTarget(200, 200, {type: THREE.HalfFloatType}) : new THREE.WebGLRenderTarget(200, 200, {type: THREE.HalfFloatType});
if (where === 'pass') { const {pass, mrt, output, normalView} = await import('three/tsl'); target = pass(scene, camera); target.setMRT(mrt({output, normal: normalView})); post = new THREE.PostProcessing(renderer); post.outputNode = target.getTextureNode('output'); }
const state = () => { const s = []; scene.traverse(o => s.push([o.visible, o.layers.mask, o.frustumCulled, o.autoUpdate, [o.material].flat().map(m => m?.uuid)])); return JSON.stringify([s, renderer.getRenderTarget() === null]); };
const draw = () => { if (post) post.render(); else { renderer.setRenderTarget(target); renderer.render(scene, camera); renderer.setRenderTarget(null); } };
const before = state(), bar = document.getElementById('bar'), told = []; let frames = 0, going = true, slow = 0, was = performance.now(); (function count(t) { if (!going) return; frames++; const n = performance.now(); slow = Math.max(slow, n - was); was = n; requestAnimationFrame(count); })();
function after(r) {
  going = false; const asked = made; say('nothing of the scene has changed', state() === before); say('progress', Q.has('plain') || told.at(-1) === 1 && told.every((k, i) => !i || k >= told[i - 1]), told.length);
  if (Q.has('bad')) { say('the broken one is named', nodes && !device ? true : !nodes || r.failed.length === 1 && r.failed[0].name === 'the bad one (broken)', JSON.stringify(r.failed).slice(0, 200)); }
  scene.traverse(o => { if (o !== off && !o.isLight) { o.visible = true; o.frustumCulled = false; } }); off.children[0].visible = false; off.visible = true; lod.autoUpdate = false; for (const l of lod.levels) l.object.visible = true;
  const own = [wears.material, renderer.shadowMap.enabled]; const t = performance.now(); draw(); const first = performance.now() - t; if (device) globalThis.pictureDone = device.queue.onSubmittedWorkDone().then(() => performance.now()); else if (gl.fenceSync && !globalThis.__host) { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4)); globalThis.pictureDone = performance.now(); }
  wears.material = other; draw(); const all = made - asked; made = 0; draw(); const later = made;
  say('new at the first pictures', all <= +(Q.get('new') ?? 6), `${all}, asked before ${asked}, kinds ${r?.kinds}, ${r?.seconds.toFixed(2)} s, ${frames} frames, longest ${slow.toFixed(0)} ms, first picture ${first.toFixed(0)} ms`); say('nothing more', later === 0, later);
  bar.remove(); globalThis.done = true; renderer.setAnimationLoop(draw);
}
const work = () => Q.has('plain') ? Promise.resolve({kinds: 0, seconds: 0, failed: []}) : prepare(renderer, scene, camera, {target, also: [[wears, other]], progress: k => { told.push(k); bar.style.width = k * 200 + 'px'; }});
if (Q.has('top')) after(await work()); else work().then(after, e => { say('THROW', false, e.stack); });
