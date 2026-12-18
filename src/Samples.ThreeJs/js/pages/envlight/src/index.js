// J17a: environment light (PMREM CubeUV) on the engine vs Chrome. Plain three.js r174, no page-specific branches.
// The engine's check (Samples.ThreeJs envlight-check) compares it with Chrome baselines (chrome/*.png). &w=&h= canvas size (default 1280x720).
//   ?stage=scene (default)  spheres: rows metalness 0 / 1, columns roughness 0 .. 1, a rough floor
//         &env=0|1 (default 1) scene.environment from PMREMGenerator.fromScene of a coloured room
//         &sun=0|1 (default 0) one DirectionalLight
//   ?stage=atlas            the PMREM render target, one texel per pixel (texelFetch, linear values x scale)
//   ?stage=cubeuv           textureCubeUV over all directions (lat-long), 6 bands of roughness 0, .2, .4, .6, .8, 1
//   ?stage=source           the coloured room seen by a 90 degree camera from the centre (what PMREM renders)
//   ?stage=rt&type=half|byte&scissor=0|1   a quad of 4 colours drawn into a 768x1024 render target (as PMREM: depthBuffer off,
//         autoClear off, the target's scissor test on), shown texel by texel like the atlas
//         &depth=rb|tex&z=Z   the target also has a depth renderbuffer / DepthTexture that is never cleared, the quad at depth Z:
//         WebGL starts a new depth attachment at 1.0, so the quad shows for Z <= 1 (LessEqual)
//   &at=N   make the environment (or the rt) at frame N instead of at load (diagnosis only)
//   ?stage=image            J16c: textures from <img> (TextureLoader): img/ramp.jpg (RGB, sRGB, magnified and minified with
//         mipmaps), img/wheel.png (RGBA, alpha blended over a colour; flipY true and false), img/app13.jpg (a JPEG with a
//         Photoshop APP13 block whose odd-sized resource has no pad byte: Chrome shows it, WIC's metadata reader refused it)
//         drawn by a RawShaderMaterial in GLSL ES 1.00 (no #version: attribute, varying, texture2D, gl_FragColor; as
//         three's OutputPass) and by a MeshBasicMaterial. ready once all three have loaded
//   ?stage=a2c              J16d: Material.alphaToCoverage (SAMPLE_ALPHA_TO_COVERAGE) into a 4x multisampled target (as fins in
//         an EffectComposer target): a ShaderMaterial with alpha 0, 1/4 .. 1 in steps, a MeshBasicMaterial at opacity 0.5 over
//         it, a turned quad at alpha 1 (multisampled edges); the resolved target shown texel by texel
import * as THREE from 'three';

const q = new URLSearchParams(location.search);
const stage = q.get('stage') || 'scene', env = q.get('env') !== '0', sun = q.get('sun') === '1';
const W = Number(q.get('w') || 1280), H = Number(q.get('h') || 720);
const renderer = new THREE.WebGLRenderer({antialias: false});
renderer.setPixelRatio(1);
renderer.setSize(W, H);
document.body.appendChild(renderer.domElement);

// The room: a box seen from inside with a colour per face and a bright window, values <= 1.
function room() {
  const s = new THREE.Scene();
  const faces = [0xd04030, 0x30a040, 0x6aa8e8, 0x806040, 0xe0c060, 0x4050c0].map(c => new THREE.MeshBasicMaterial({color: c, side: THREE.BackSide}));
  s.add(new THREE.Mesh(new THREE.BoxGeometry(10, 10, 10), faces));
  const win = new THREE.Mesh(new THREE.PlaneGeometry(3, 3), new THREE.MeshBasicMaterial({color: 0xffffff}));
  win.position.set(0, 4.9, 0); win.rotation.x = Math.PI / 2; s.add(win);
  return s;
}
const at = Number(q.get('at') || 0);
let envTex = null, atlasU = null;
if (stage === 'rt') {
  const rt = new THREE.WebGLRenderTarget(768, 1024, {type: q.get('type') === 'byte' ? THREE.UnsignedByteType : THREE.HalfFloatType, format: THREE.RGBAFormat,
    depthBuffer: false, generateMipmaps: false, magFilter: THREE.LinearFilter, minFilter: THREE.LinearFilter});
  rt.scissorTest = q.get('scissor') !== '0';
  if (q.get('depth')) { rt.depthBuffer = true; if (q.get('depth') === 'tex') rt.depthTexture = new THREE.DepthTexture(768, 1024); }
  envTex = rt.texture;
  const s = new THREE.Scene(), cam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  const g = new THREE.PlaneGeometry(2, 2); g.setAttribute('color', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 0], 3));
  const qm = new THREE.Mesh(g, new THREE.MeshBasicMaterial({vertexColors: true})); qm.position.z = -Number(q.get('z') || 0); s.add(qm);
  envTex.draw = () => {
    const ac = renderer.autoClear; renderer.autoClear = false;
    rt.viewport.set(0, 0, 256, 256); rt.scissor.set(0, 0, 256, 256);
    renderer.setRenderTarget(rt); renderer.render(s, cam);
    rt.viewport.set(256, 256, 256, 256); rt.scissor.set(256, 256, 256, 256);
    renderer.setRenderTarget(rt); renderer.render(s, cam);
    renderer.setRenderTarget(null); renderer.autoClear = ac;
  };
} else if (stage === 'a2c') {
  const rt = new THREE.WebGLRenderTarget(W, H, {samples: 4});
  envTex = rt.texture;
  const s = new THREE.Scene(), cam = new THREE.OrthographicCamera(0, 1, 1, 0, -1, 1);
  s.background = new THREE.Color(0x203048);
  const stepsMat = new THREE.ShaderMaterial({alphaToCoverage: true,
    vertexShader: 'varying vec2 vUv; void main(){ vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
    fragmentShader: 'varying vec2 vUv; void main(){ gl_FragColor = vec4(0.95, 0.55, 0.2, floor(vUv.x * 5.0) / 4.0); }'});
  const a = new THREE.Mesh(new THREE.PlaneGeometry(0.8, 0.3), stepsMat); a.position.set(0.5, 0.68, 0); s.add(a);
  const b = new THREE.Mesh(new THREE.PlaneGeometry(0.3, 0.55), new THREE.MeshBasicMaterial({color: 0x40c0ff, opacity: 0.5, alphaToCoverage: true}));
  b.position.set(0.32, 0.45, 0.2); s.add(b);
  const c = new THREE.Mesh(new THREE.PlaneGeometry(0.25, 0.25), new THREE.MeshBasicMaterial({color: 0xf0f0f0, alphaToCoverage: true}));
  c.position.set(0.75, 0.25, 0.1); c.rotation.z = 0.4; s.add(c);
  envTex.draw = () => { renderer.setRenderTarget(rt); renderer.render(s, cam); renderer.setRenderTarget(null); };
} else if (stage === 'image') {
  envTex = {image: {width: 0, height: 0}};
} else {
  const pmrem = new THREE.PMREMGenerator(renderer);
  // &steps=faces: only PMREM's face render (_sceneToCubeUV), no blur (diagnosis; private three.js methods, called as fromScene does)
  const make = () => {
    if (q.get('steps') !== 'faces') return pmrem.fromScene(room(), 0, 0.1, 100).texture;
    pmrem._setSize(256); const rt = pmrem._allocateTargets(); rt.depthBuffer = true;
    pmrem._sceneToCubeUV(room(), 0.1, 100, rt, new THREE.Vector3()); pmrem._cleanup(rt); return rt.texture;
  };
  if (at === 0) envTex = make(); else { envTex = {image: {width: 768, height: 1024}}; envTex.draw = () => { atlasU.t.value = make(); }; }
}

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(40, W / H, 0.1, 100);
const quad = (material) => { const m = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material); m.frustumCulled = false; scene.add(m); };
const info = {stage, env, sun, envWidth: envTex.image.width, envHeight: envTex.image.height, envType: envTex.type, mapping: envTex.mapping};

if (stage === 'scene') {
  scene.background = new THREE.Color(0x202020);
  if (env) scene.environment = envTex;
  if (sun) { const d = new THREE.DirectionalLight(0xffffff, 2); d.position.set(3, 5, 4); scene.add(d); }
  const g = new THREE.SphereGeometry(0.42, 64, 32);
  for (let row = 0; row < 2; row++) for (let k = 0; k < 5; k++) {
    const m = new THREE.Mesh(g, new THREE.MeshStandardMaterial({color: 0xffffff, metalness: row, roughness: k / 4}));
    m.position.set((k - 2) * 1.0, row === 0 ? 0.55 : -0.45, 0); scene.add(m);
  }
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(8, 3), new THREE.MeshStandardMaterial({color: 0xb0b0b0, roughness: 0.9}));
  floor.rotation.x = -Math.PI / 2; floor.position.y = -1.0; scene.add(floor);
  camera.position.set(0, 0.6, 5.2); camera.lookAt(0, -0.1, 0);
} else if (stage === 'atlas' || stage === 'rt' || stage === 'a2c') {
  const s = Number(q.get('scale') || 1);
  atlasU = {t: {value: envTex.isTexture ? envTex : null}, s: {value: s}};
  quad(new THREE.ShaderMaterial({uniforms: atlasU, vertexShader: 'void main(){ gl_Position = vec4(position.xy, 0.0, 1.0); }',
    fragmentShader: 'uniform sampler2D t; uniform float s; void main(){ ivec2 p = ivec2(gl_FragCoord.xy); ivec2 n = textureSize(t, 0);' +
      ' gl_FragColor = (p.x < n.x && p.y < n.y) ? vec4(texelFetch(t, p, 0).rgb * s, 1.0) : vec4(1.0, 0.0, 1.0, 1.0); }'}));
} else if (stage === 'cubeuv') {
  const h = envTex.image.height, maxMip = Math.log2(h) - 2;
  quad(new THREE.ShaderMaterial({uniforms: {envMap: {value: envTex}}, vertexShader: 'varying vec2 vUv; void main(){ vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }',
    defines: {ENVMAP_TYPE_CUBE_UV: '', CUBEUV_TEXEL_WIDTH: 1 / (3 * Math.max(Math.pow(2, maxMip), 7 * 16)), CUBEUV_TEXEL_HEIGHT: 1 / h, CUBEUV_MAX_MIP: maxMip.toFixed(1)},
    fragmentShader: 'uniform sampler2D envMap; varying vec2 vUv;\n#include <cube_uv_reflection_fragment>\n' +
      'void main(){ float band = floor((1.0 - vUv.y) * 6.0); float v = fract((1.0 - vUv.y) * 6.0);' +
      ' float phi = vUv.x * 6.2831853, th = v * 3.1415927; vec3 d = vec3(sin(th) * cos(phi), cos(th), sin(th) * sin(phi));' +
      ' gl_FragColor = vec4(textureCubeUV(envMap, d, band / 5.0).rgb, 1.0); }'}));
} else if (stage === 'image') {
  scene.background = new THREE.Color(0x3060a0);
  const cam = new THREE.OrthographicCamera(0, W, H, 0, -1, 1);
  camera.copy(cam);
  const loader = new THREE.TextureLoader();
  const put = (tex, x, y, w, h, opts = {}) => {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({map: tex, transparent: !!opts.transparent}));
    m.position.set(x + w / 2, y + h / 2, 0); scene.add(m);
  };
  const s = W / 1280;
  info.loaded = 0;
  loader.load(new URL('./img/ramp.jpg', import.meta.url).href, t => {
    t.colorSpace = THREE.SRGBColorSpace;
    put(t, 40 * s, 360 * s, 640 * s, 320 * s);                          // magnified 2.5x (linear)
    put(t, 720 * s, 560 * s, 96 * s, 48 * s);                           // minified (mipmaps)
    const n = t.clone(); n.magFilter = THREE.NearestFilter; n.minFilter = THREE.NearestFilter; n.generateMipmaps = false;
    put(n, 720 * s, 360 * s, 512 * s, 160 * s);                          // nearest
    info.ramp = [t.image.width, t.image.height]; info.loaded++;
  });
  loader.load(new URL('./img/wheel.png', import.meta.url).href, t => {
    t.colorSpace = THREE.SRGBColorSpace;
    put(t, 40 * s, 40 * s, 256 * s, 256 * s, {transparent: true});       // alpha blended, flipY true (default)
    const f = t.clone(); f.flipY = false;
    put(f, 340 * s, 40 * s, 256 * s, 256 * s, {transparent: true});      // flipY false
    put(t, 640 * s, 40 * s, 64 * s, 64 * s, {transparent: true});        // minified with alpha
    info.wheel = [t.image.width, t.image.height]; info.loaded++;
  });
  loader.load(new URL('./img/app13.jpg', import.meta.url).href, t => {
    const raw = new THREE.RawShaderMaterial({uniforms: {tDiffuse: {value: t}},
      vertexShader: 'precision highp float;\nuniform mat4 modelViewMatrix;\nuniform mat4 projectionMatrix;\nattribute vec3 position;\nattribute vec2 uv;\n' +
        'varying vec2 vUv;\nvoid main() { vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
      fragmentShader: 'precision highp float;\nuniform sampler2D tDiffuse;\nvarying vec2 vUv;\n' +
        'void main() { vec4 c = texture2D(tDiffuse, vUv); gl_FragColor = vec4(c.bgr, 1.0); }'});
    const m = new THREE.Mesh(new THREE.PlaneGeometry(256 * s, 256 * s), raw);
    m.position.set((760 + 128) * s, (40 + 128) * s, 0); scene.add(m);           // GLSL ES 1.00, channels swapped
    put(t, 1040 * s, 40 * s, 192 * s, 192 * s);                               // the same image through MeshBasicMaterial
    info.app13 = [t.image.width, t.image.height]; info.loaded++;
  });
} else if (stage === 'source') {
  scene.add(room());
  camera.fov = 90; camera.aspect = W / H; camera.updateProjectionMatrix(); camera.position.set(0, 0, 0); camera.lookAt(1, 0.3, 0.6);
}

if (envTex.draw && at === 0) envTex.draw();
window.info = info;
let frames = 0;
function frame() {
  if (envTex.draw && at > 0 && frames === at) envTex.draw();
  renderer.render(scene, camera);
  if (frames >= at + 3 && (stage !== 'image' || info.loaded === 3)) window.ready = true;
  ++frames;
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
