import * as C from 'three'; import * as N from 'three/webgpu'; import {motionOf} from 'engine/motion';
const Q = new URLSearchParams(location.search), node = Q.get('r') === 'node', THREE = node ? N : C;
const r = node ? new N.WebGPURenderer({forceWebGL: true}) : new C.WebGLRenderer(); document.body.appendChild(r.domElement); r.setSize(innerWidth, innerHeight); if (node) await r.init();
const W = 256, RT = node ? N.RenderTarget : C.WebGLRenderTarget, target = new RT(W, W, {type: THREE.HalfFloatType}), motion = motionOf(r, target), out = new RT(W, W, {depthBuffer: false, minFilter: 1003, magFilter: 1003});
const scene = new THREE.Scene(), cam = new THREE.PerspectiveCamera(90, 1, 0.1, 100); cam.position.z = 5; // at z=0 the screen is 10 units
const M = node ? N.MeshBasicNodeMaterial : C.MeshStandardMaterial, mat = o => new M({color: 0xffffff, ...o}), box = new THREE.PlaneGeometry(1, 1), shared = mat();
const put = (o, x, y) => { o.position.set(x, y, 0); o.frustumCulled = false; scene.add(o); return o; };
const still = put(new THREE.Mesh(box, shared), -4, 4), right = put(new THREE.Mesh(box, shared), -2, 4), up = put(new THREE.Mesh(box, shared), 0, 4);
const skinGeo = box.clone(), n = 4; skinGeo.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(new Uint16Array(n * 4), 4)); skinGeo.setAttribute('skinWeight', new THREE.Float32BufferAttribute(Array.from({length: n}, () => [1, 0, 0, 0]).flat(), 4));
const bone = new THREE.Bone(), skin = put(new THREE.SkinnedMesh(skinGeo, mat()), -3, 0); skin.add(bone); skin.updateMatrixWorld(true); skin.bind(new THREE.Skeleton([bone]));
const inst = put(new THREE.InstancedMesh(box, mat(), 2), 0, 0); 
const edit = put(new THREE.Mesh(box.clone(), mat()), -3, -3), wave = {value: 0}, waveMat = mat();
if (!node) waveMat.onBeforeCompile = s => { s.uniforms.wave = wave; s.vertexShader = 'uniform float wave;\n' + s.vertexShader.replace('#include <begin_vertex>', '#include <begin_vertex>\ntransformed.x += wave;'); };
const waved = put(new THREE.Mesh(box, waveMat), 1, -3), glass = null;
if (!node) scene.add(new THREE.AmbientLight(0xffffff, 1));
// shows motion * 256 px / 8 + 0.5
let show; { const s = new THREE.Scene(), oc = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1); let m;
  if (node) { const {texture, uv, vec4} = await import('three/tsl'); m = new N.NodeMaterial(); m.fragmentNode = vec4(texture(motion.texture, uv()).rg.mul(W / 16).add(0.5), 0, 1); }
  else m = new C.ShaderMaterial({uniforms: {t: {value: motion.texture}}, vertexShader: 'varying vec2 u; void main(){ u = uv; gl_Position = vec4(position.xy, 0., 1.); }', fragmentShader: 'uniform sampler2D t; varying vec2 u; void main(){ gl_FragColor = vec4(texture2D(t, u).rg * ' + (W / 16).toFixed(1) + ' + 0.5, 0., 1.); }'});
  const q = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), m); q.frustumCulled = false; s.add(q); show = () => { r.setRenderTarget(out); r.render(s, oc); r.setRenderTarget(null); }; }
const m4 = new THREE.Matrix4(), D = 0.05; let k = 0; // per frame 0.05 units = 1.28 px
const at = (x, y) => [Math.round((x + 5) / 10 * W), node ? Math.round((5 - y) / 10 * W) : Math.round((y + 5) / 10 * W)];
async function frame() {
  k++; const s = D * (k % 8);
  // the two that share everything swap their order in depth in every frame
  right.position.set(-2 + s, 4, k % 2 * 0.0002); up.position.set(0, 4 - s, (k + 1) % 2 * 0.0002); still.position.z = k % 3 * 0.0001;
  bone.position.x = s; inst.setMatrixAt(0, m4.makeTranslation(-0.5, s, 0)); inst.setMatrixAt(1, m4.makeTranslation(0.9, 0, 0)); inst.instanceMatrix.needsUpdate = true;
  const p = edit.geometry.attributes.position; for (let i = 0; i < 4; i++) p.setX(i, (i % 2 ? 0.5 : -0.5) + s); p.needsUpdate = true; wave.value = s;
  motion.begin(); r.setRenderTarget(target); r.render(scene, cam); show();
  if (k === 30) { const px = async (name, x, y) => { const [i, j] = at(x, y), b = node ? await r.readRenderTargetPixelsAsync(out, i, j, 1, 1) : await r.readRenderTargetPixelsAsync(out, i, j, 1, 1, new Uint8Array(4)); console.log('PX ' + name + ' ' + [0, 1].map(c => ((b[c] / 255 - 0.5) * 16).toFixed(2)).join(' ')); };
    await Promise.all([px('still', -4, 4), px('right', -2 + s, 4), px('down', 0, 4 - s), px('skin', -3 + s, 0), px('instanceUp', -0.5, s), px('instanceStill', 0.9, 0), px('verticesRight', -3 + s, -3), px('waveRight', 1 + s, -3)]); console.log('PX refused ' + JSON.stringify(motion.stats().refused)); }
}
r.setAnimationLoop(() => { frame().catch(e => console.log('PX FAIL ' + e.stack)); });
