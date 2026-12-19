// J9b-1: the browser parts a plain three.js r174 page uses to load models and draw text, on the engine and in Chrome.
// The engine's check (Samples.ThreeJs j9b-check) compares it with Chrome (chrome/*.png, chrome/baselines.json). 640x360.
//   ?stage=gltf&model=URL   GLTFLoader (fetch, Blob, object URLs, createImageBitmap through ImageBitmapLoader): the Khronos
//         Fox (.glb with the image inside, or a .gltf with an outside .bin and image), its first clip at 0.5 s
//   ?stage=text             Canvas 2D text drawn into a CanvasTexture shown texel by texel: fonts, sizes, textAlign,
//         textBaseline, strokeText, maxWidth and measureText boxes; window.info.measure has the numbers
//   ?stage=cube             CubeTextureLoader: six generated PNG faces as scene.background and a mirror sphere's envMap
//   ?stage=parts            fetch / Blob / object URLs / createImageBitmap results (window.info.parts) and the bitmaps drawn
//   ?stage=mouse            OrbitControls, and every pointer / mouse / click / wheel / focus event in window.info.events
//         (the check sends the same input to the engine and to Chrome)
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';

const q = new URLSearchParams(location.search);
const stage = q.get('stage') || 'gltf';
const W = 640, H = 360;
const renderer = new THREE.WebGLRenderer({antialias: false});
renderer.setPixelRatio(1);
renderer.setSize(W, H);
document.body.appendChild(renderer.domElement);
const info = window.info = {stage};
const scene = new THREE.Scene();
let camera = new THREE.PerspectiveCamera(40, W / H, 0.1, 2000);
let ready = false, controls = null;
const done = () => { renderer.render(scene, camera); ready = true; window.ready = true; };

if (stage === 'gltf') {
  scene.background = new THREE.Color(0x30353c);
  scene.add(new THREE.HemisphereLight(0xffffff, 0x404040, 1.5));
  const sun = new THREE.DirectionalLight(0xffffff, 2); sun.position.set(1, 2, 1.5); scene.add(sun);
  const url = q.get('model') || new URL('./models/Fox.glb', import.meta.url).href;
  new GLTFLoader().load(url, gltf => {
    const root = gltf.scene;
    scene.add(root);
    const mixer = new THREE.AnimationMixer(root);
    if (gltf.animations.length) { mixer.clipAction(gltf.animations[0]).play(); mixer.setTime(0.5); }
    root.updateMatrixWorld(true);
    const box = new THREE.Box3().setFromObject(root), c = box.getCenter(new THREE.Vector3()), s = box.getSize(new THREE.Vector3()).length();
    camera.position.set(c.x + s * 0.55, c.y + s * 0.25, c.z + s * 0.75); camera.lookAt(c);
    camera.near = s / 100; camera.far = s * 10; camera.updateProjectionMatrix();
    let tex = null; root.traverse(o => { if (o.material && o.material.map) tex = o.material.map; });
    info.model = {url, animations: gltf.animations.map(a => a.name), image: tex && tex.image ? tex.image.constructor.name : null,
      imageSize: tex && tex.image ? [tex.image.width, tex.image.height] : null, flipY: tex ? tex.flipY : null};
    done();
  }, undefined, e => { info.error = String(e && e.message || e); console.error('gltf: ' + info.error); done(); });
} else if (stage === 'text') {
  const c = document.createElement('canvas'); c.width = W; c.height = H;
  const g = c.getContext('2d');
  g.fillStyle = '#1d2a38'; g.fillRect(0, 0, W, H);
  g.fillStyle = '#ffffff'; g.font = '48px Arial'; g.fillText('Hello, Engine.Js 123', 20, 58);
  g.fillStyle = '#ffd166'; g.font = 'bold 30px "Segoe UI"'; g.textAlign = 'center'; g.fillText('center / Segoe UI bold', 320, 102);
  g.fillStyle = '#9be7ff'; g.font = 'italic 28px "Times New Roman"'; g.textAlign = 'right'; g.fillText('right, italic serif', 620, 140);
  g.textAlign = 'left';
  g.strokeStyle = '#ff5050'; g.lineWidth = 1; g.beginPath(); g.moveTo(10, 160.5); g.lineTo(630, 160.5); g.stroke();
  g.fillStyle = '#c8f7c5'; g.font = '22px Consolas'; g.textBaseline = 'top'; g.fillText('top: Consolas 22px', 20, 161);
  // The six baselines along one red line.
  g.beginPath(); g.moveTo(10, 240.5); g.lineTo(630, 240.5); g.stroke();
  g.font = '26px Arial'; g.fillStyle = '#ffffff';
  ['top', 'hanging', 'middle', 'alphabetic', 'ideographic', 'bottom'].forEach((b, i) => { g.textBaseline = b; g.fillText('Ag' + b[0], 20 + i * 100, 241); });
  g.textBaseline = 'alphabetic';
  g.strokeStyle = '#ffa0ff'; g.lineWidth = 2; g.font = 'bold 44px Arial'; g.strokeText('Stroke', 20, 330);
  g.fillStyle = '#ffffff'; g.font = '26px Arial'; g.fillText('Squeezed into 150 px wide', 200, 330, 150);
  g.font = '24px "Yu Gothic UI"'; g.fillText('日本語の文字', 420, 300);
  // measureText: the actual bounding box of a string around its anchor, in green.
  g.font = '34px Georgia'; g.textAlign = 'center'; g.textBaseline = 'middle';
  const m = g.measureText('Box (jQ)');
  g.fillStyle = '#ffffff'; g.fillText('Box (jQ)', 500, 200);
  g.strokeStyle = '#40ff80'; g.lineWidth = 1;
  g.strokeRect(Math.round(500 - m.actualBoundingBoxLeft) + 0.5, Math.round(200 - m.actualBoundingBoxAscent) + 0.5,
    Math.round(m.actualBoundingBoxLeft + m.actualBoundingBoxRight), Math.round(m.actualBoundingBoxAscent + m.actualBoundingBoxDescent));
  // The numbers for the report (rounded to 1/100 px).
  const r = v => Math.round(v * 100) / 100, fields = ['width', 'actualBoundingBoxLeft', 'actualBoundingBoxRight', 'actualBoundingBoxAscent',
    'actualBoundingBoxDescent', 'fontBoundingBoxAscent', 'fontBoundingBoxDescent'];
  info.measure = {};
  for (const [font, text, align, base] of [['48px Arial', 'Hello, Engine.Js 123', 'left', 'alphabetic'], ['bold 30px "Segoe UI"', 'center / Segoe UI bold', 'center', 'alphabetic'],
    ['italic 28px "Times New Roman"', 'right, italic serif', 'right', 'alphabetic'], ['22px Consolas', 'top: Consolas 22px', 'left', 'top'],
    ['34px Georgia', 'Box (jQ)', 'center', 'middle'], ['26px Arial', 'Agm', 'left', 'hanging'], ['26px Arial', 'Agb', 'left', 'bottom'],
    ['20px sans-serif', 'generic sans-serif', 'left', 'alphabetic'], ['20px serif', 'generic serif', 'left', 'alphabetic'], ['20px monospace', 'generic monospace', 'left', 'alphabetic']]) {
    g.font = font; g.textAlign = align; g.textBaseline = base;
    const mm = g.measureText(text); info.measure[font + ' | ' + text + ' | ' + align + ' ' + base] = Object.fromEntries(fields.map(f => [f, r(mm[f])]));
  }
  g.font = '20px NoSuchFontFamily'; info.missingFamilyWidth = r(g.measureText('fallback').width);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace; tex.magFilter = tex.minFilter = THREE.NearestFilter; tex.generateMipmaps = false;
  camera = new THREE.OrthographicCamera(0, W, H, 0, -1, 1);
  const plane = new THREE.Mesh(new THREE.PlaneGeometry(W, H), new THREE.MeshBasicMaterial({map: tex}));
  plane.position.set(W / 2, H / 2, 0); scene.add(plane);
  done();
} else if (stage === 'cube') {
  const base = new URL('./cube/', import.meta.url).href;
  new THREE.CubeTextureLoader().setPath(base).load(['px.png', 'nx.png', 'py.png', 'ny.png', 'pz.png', 'nz.png'], cube => {
    cube.colorSpace = THREE.SRGBColorSpace;
    scene.background = cube;
    const sphere = new THREE.Mesh(new THREE.SphereGeometry(1, 64, 32), new THREE.MeshBasicMaterial({envMap: cube}));
    sphere.position.set(0.2, -0.3, -4); scene.add(sphere);
    camera = new THREE.PerspectiveCamera(90, W / H, 0.1, 100);
    camera.position.set(0, 0, 0); camera.lookAt(-0.6, 0.35, -1);
    info.cube = {images: cube.image.map(i => i.constructor.name + ' ' + i.width + 'x' + i.height)};
    done();
  }, undefined, e => { info.error = String(e && e.message || e); done(); });
} else if (stage === 'parts') {
  // fetch / Blob / object URLs / createImageBitmap: results in info.parts, and the bitmaps drawn as a grid of quads
  // (alpha blended over a checker): default, imageOrientation flipY, premultiplyAlpha premultiply / none, from a Blob,
  // from an <img> whose src is an object URL, from an ImageBitmap. texture.flipY stays true: WebGL ignores it for bitmaps.
  const parts = info.parts = [];
  const tryit = async (name, f) => { try { parts.push(name + ': ' + await f()); } catch (e) { parts.push(name + ': rejects ' + e.name + ' ' + e.message.split(':')[0]); } };
  (async () => {
    await tryit('fetch png', async () => { const r = await fetch(new URL('./cube/px.png', import.meta.url)); const b = await r.arrayBuffer(); return [r.ok, r.status, r.headers.get('content-type'), b.byteLength].join(' '); });
    await tryit('fetch missing', async () => { const r = await fetch(new URL('./cube/missing.png', import.meta.url)); return r.status; });
    await tryit('fetch http', async () => { const r = await fetch('http://127.0.0.1:9/x.json'); return r.status; });
    await tryit('fetch data json', async () => JSON.stringify(await (await fetch('data:application/json,{"a":[1,2]}')).json()));
    const blob = new Blob(['hello blob'], {type: 'text/plain'}), u = URL.createObjectURL(blob);
    await tryit('blob url', async () => { const r = await fetch(u); return [u.slice(0, 5), r.headers.get('content-type'), await r.text()].join(' '); });
    URL.revokeObjectURL(u);
    await tryit('revoked blob url', async () => (await fetch(u)).status);
    const c = document.createElement('canvas'); c.width = 64; c.height = 48;
    const g = c.getContext('2d');
    g.fillStyle = 'rgba(255, 60, 40, 0.5)'; g.fillRect(0, 0, 64, 24);
    g.fillStyle = '#30d050'; g.fillRect(0, 24, 32, 24);
    g.fillStyle = 'rgba(60, 120, 255, 0.25)'; g.fillRect(32, 24, 32, 24);
    g.fillStyle = '#ffffff'; g.fillRect(4, 4, 10, 10);
    const pngBlob = await (await fetch(new URL('./cube/pz.png', import.meta.url))).blob();
    const img = new Image(); const imgUrl = URL.createObjectURL(pngBlob); img.src = imgUrl; await img.decode();
    const bms = [
      ['canvas', await createImageBitmap(c)],
      ['canvas flipY', await createImageBitmap(c, {imageOrientation: 'flipY'})],
      ['canvas premultiply', await createImageBitmap(c, {premultiplyAlpha: 'premultiply'})],
      ['canvas none', await createImageBitmap(c, {premultiplyAlpha: 'none'})],
      ['blob', await createImageBitmap(pngBlob)],
      ['blob flipY', await createImageBitmap(pngBlob, {imageOrientation: 'flipY', colorSpaceConversion: 'none'})],
      ['img', await createImageBitmap(img)],
    ];
    bms.push(['bitmap of bitmap flipY', await createImageBitmap(bms[1][1], {imageOrientation: 'flipY', premultiplyAlpha: 'none'})]);
    parts.push('bitmaps: ' + bms.map(([n, b]) => n + ' ' + b.width + 'x' + b.height).join(', '));
    const closed = await createImageBitmap(c); closed.close(); parts.push('closed: ' + closed.width + 'x' + closed.height);
    camera = new THREE.OrthographicCamera(0, 4, 2, 0, -1, 1);
    const ck = document.createElement('canvas'); ck.width = ck.height = 8; const k = ck.getContext('2d');
    for (let y = 0; y < 8; y++) for (let x = 0; x < 8; x++) { k.fillStyle = (x + y) % 2 ? '#808080' : '#c0c0c0'; k.fillRect(x, y, 1, 1); }
    const ckt = new THREE.CanvasTexture(ck); ckt.magFilter = THREE.NearestFilter; ckt.colorSpace = THREE.SRGBColorSpace;
    const bg = new THREE.Mesh(new THREE.PlaneGeometry(4, 2), new THREE.MeshBasicMaterial({map: ckt})); bg.position.set(2, 1, -0.5); scene.add(bg);
    bms.forEach(([n, b], i) => {
      const t = new THREE.Texture(b); t.needsUpdate = true; t.colorSpace = THREE.SRGBColorSpace; t.magFilter = THREE.NearestFilter; t.minFilter = THREE.NearestFilter; t.generateMipmaps = false;
      const m = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.9), new THREE.MeshBasicMaterial({map: t, transparent: true}));
      m.position.set(0.5 + (i % 4), 1.5 - Math.floor(i / 4), 0); scene.add(m);
    });
    done();
  })().catch(e => { info.error = String(e && e.stack || e); done(); });
} else if (stage === 'mouse') {
  scene.background = new THREE.Color(0x223344);
  const grid = new THREE.GridHelper(10, 10, 0xffffff, 0x88aacc); scene.add(grid);
  const box = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2), [0xe05040, 0x40c060, 0x4080e0, 0xe0c040, 0xc040e0, 0x40e0e0].map(c => new THREE.MeshBasicMaterial({color: c})));
  box.position.y = 1; scene.add(box);
  camera.position.set(6, 5, 8); camera.lookAt(0, 1, 0);
  controls = new OrbitControls(camera, renderer.domElement);
  controls.target.set(0, 1, 0); controls.enableDamping = false; controls.update();
  const events = info.events = [];
  const keep = e => [e.type, e.currentTarget === window ? 'window' : e.currentTarget.localName, e.button, e.buttons, e.clientX, e.clientY, e.offsetX, e.offsetY,
    e.movementX, e.movementY, e.detail, e.shiftKey, e.ctrlKey, e.deltaY === undefined ? "" : Math.round(e.deltaY)].join(' ');
  for (const t of ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'mousedown', 'mousemove', 'mouseup', 'click', 'dblclick', 'auxclick', 'contextmenu', 'wheel'])
    renderer.domElement.addEventListener(t, e => {
      events.push(keep(e));
      // With Shift held, the canvas cancels pointerdown: Chrome then sends no mousedown/mousemove/mouseup, but click.
      if (t === 'pointerdown' && e.shiftKey) e.preventDefault();
      if (t === 'contextmenu') e.preventDefault();
    });
  for (const t of ['focus', 'blur']) window.addEventListener(t, e => events.push(t + ' window hasFocus=' + document.hasFocus()));
  info.camera = () => camera.position.toArray().map(v => Math.round(v * 1000) / 1000);
  done();
}

renderer.setAnimationLoop(() => { if (ready) renderer.render(scene, camera); });
