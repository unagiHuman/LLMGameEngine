// Samples.ThreeJs entry: three.js r174 (unmodified) on the engine WebGL2 backend through Engine.Js.
import {browser} from './engine/dom.js';
import {environment} from './engine/gl.js';
import {createScene, W, H, N5} from './scene.js';
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
const host = globalThis.__host;
const info = JSON.parse(host.info());
const dom = browser({width: W, height: H});
globalThis.__dom = dom;
const env = environment({host, ring: globalThis.__ring, partWords: globalThis.__partWords, info, width: W, height: H, canvas: dom.canvas});
const mode = globalThis.scenario;
const opts = {flipY: !!globalThis.flipY};
if (mode === 5) {
  opts.matrices = new Float32Array(globalThis.shared);
  if (opts.matrices.length !== 16 * N5) throw Error('shared size');
}
const s = createScene(dom.canvas, mode, opts);
let controls = null;
if (globalThis.orbit) { controls = new OrbitControls(s.camera, dom.canvas); controls.target.set(0, -0.2, 0); controls.update(); }
const zlib = process.getBuiltinModule('node:zlib'), fs = process.getBuiltinModule('node:fs');
let jsTicks = 0;
globalThis.frame = (t, frame, base) => {
  env.begin(base);
  dom.runAnimationFrame(t);
  if (controls) controls.update();
  s.render(t, frame);
  return env.endFrame();
};
// Events from C# (GameWindow values): what JS received, read back per frame with takeEvents().
const received = [];
const note = e => received.push(e.type === 'resize' ? {type: e.type, innerWidth: window.innerWidth, innerHeight: window.innerHeight}
  : {type: e.type, code: e.code, key: e.key, repeat: e.repeat});
dom.document.addEventListener('keydown', note);
dom.document.addEventListener('keyup', note);
// Like a page: the canvas (drawing buffer) follows the window, and the camera its aspect.
window.addEventListener('resize', e => {
  note(e);
  s.renderer.setSize(window.innerWidth, window.innerHeight, false);
  s.camera.aspect = window.innerWidth / window.innerHeight; s.camera.updateProjectionMatrix();
});
globalThis.takeEvents = () => JSON.stringify({received: received.splice(0), canvas: [dom.canvas.width, dom.canvas.height],
  drawingBuffer: [env.gl.drawingBufferWidth, env.gl.drawingBufferHeight]});
// three.js-side resize like a page: the canvas follows the window (CSS) size.
globalThis.setSize = (w, h, base) => { env.begin(base); s.renderer.setSize(w, h, false); s.camera.aspect = w / h; s.camera.updateProjectionMatrix(); return env.endFrame(); };
// T4 lifetime: replace the left texture with a new one (old one disposed through gl.deleteTexture).
globalThis.recreateTexture = () => { const old = s.left.material.map; const t = s.pattern(); t.flipY = old.flipY; t.needsUpdate = true; s.left.material.map = t; old.dispose(); };
globalThis.cameraState = () => JSON.stringify({position: s.camera.position.toArray(), target: controls ? controls.target.toArray() : null});
globalThis.capture = (file, base) => { // readPixels through the command-ring gl, then PNG (top row first)
  env.begin(base);
  const w = env.gl.drawingBufferWidth, h = env.gl.drawingBufferHeight;
  const px = new Uint8Array(w * h * 4);
  env.gl.readPixels(0, 0, w, h, env.gl.RGBA, env.gl.UNSIGNED_BYTE, px);
  if (file) fs.writeFileSync(file, png(px, w, h, zlib));
  globalThis.__lastPixels = px;
  return env.endFrame();
};
globalThis.takeStats = () => JSON.stringify(env.take());
globalThis.finish = () => JSON.stringify({three: THREE.REVISION, node: process.version, unknown: env.unknown(), ext: env.stats(),
  info: s.renderer.info.render, memory: s.renderer.info.memory, programs: s.renderer.info.programs.length});
export function png(px, w, h, zlib) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; Buffer.from(px.buffer, px.byteOffset + (h - 1 - y) * w * 4, w * 4).copy(raw, y * (w * 4 + 1) + 1); }
  const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]);
    const crc = Buffer.alloc(4); crc.writeUInt32BE(zlib.crc32(td) >>> 0); return Buffer.concat([len, td, crc]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw, {level: 6})), chunk('IEND', Buffer.alloc(0))]);
}
