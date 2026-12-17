// J2 scenes T1-T5 (unchanged pictures), used by Samples.ThreeJs on the engine WebGL2 backend. Unmodified three.js r174.
import * as THREE from 'three';
export const W = 800, H = 600, N5 = 100000;
// Fixed pattern for T4 (same bytes on both sides).
function pattern() {
  const s = 64, d = new Uint8Array(s * s * 4);
  for (let y = 0; y < s; y++) for (let x = 0; x < s; x++) {
    const k = (y * s + x) * 4, check = ((x >> 3) + (y >> 3)) & 1;
    d[k] = x * 4; d[k + 1] = y * 4; d[k + 2] = check ? 220 : 40; d[k + 3] = 255;
    if (x < 12 && y < 6) { d[k] = 255; d[k + 1] = 255; d[k + 2] = 0; } // marker at row 0 (first uploaded row)
  }
  return new THREE.DataTexture(d, s, s);
}
export function fillMatrices(m, frame) { // mirrors C# Fill (float32 math)
  const f = Math.fround, shift = f(f(Math.sin(f(frame / 60))) * f(0.06));
  for (let y = 0, k = 0; y < 250; y++) for (let x = 0; x < 400; x++, k += 16) {
    m.fill(0, k, k + 16); m[k] = m[k + 5] = m[k + 10] = m[k + 15] = 1;
    m[k + 12] = f(f(f(x - 199.5) * f(0.014)) + shift); m[k + 13] = f(f(y - 124.5) * f(0.014)); m[k + 14] = f(frame / 10000);
  }
}
export function createScene(canvas, mode, opts = {}) {
  const renderer = new THREE.WebGLRenderer({canvas, antialias: false, preserveDrawingBuffer: true});
  renderer.setPixelRatio(1);
  renderer.setSize(W, H, false);
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(60, W / H, 0.1, 100);
  camera.position.set(0, 0, 3);
  let update = () => {};
  let left = null;
  const extra = []; // render-to-texture passes
  if (mode === 1) {
    scene.background = new THREE.Color(0x101820);
    const box = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshBasicMaterial({color: 0x44bb88}));
    box.rotation.x = 0.5;
    scene.add(box);
    update = t => { box.rotation.y = t * 0.001; };
  } else if (mode === 2 || mode === 3) {
    scene.background = new THREE.Color(0x202830);
    const box = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshStandardMaterial({color: 0x4488ff, roughness: 0.5, metalness: 0.1}));
    box.position.x = -0.8; box.rotation.x = 0.5;
    const ball = new THREE.Mesh(new THREE.SphereGeometry(0.6, 32, 16), new THREE.MeshStandardMaterial({color: 0xff8844, roughness: 0.3, metalness: 0.0}));
    ball.position.x = 0.8;
    const sun = new THREE.DirectionalLight(0xffffff, 2.0);
    sun.position.set(3, 4, 5);
    scene.add(box, ball, sun, new THREE.AmbientLight(0xffffff, 0.3));
    if (mode === 3) {
      renderer.shadowMap.enabled = true;
      renderer.shadowMap.type = THREE.PCFShadowMap;
      const ground = new THREE.Mesh(new THREE.PlaneGeometry(8, 8), new THREE.MeshStandardMaterial({color: 0xaaaaaa, roughness: 0.9}));
      ground.rotation.x = -Math.PI / 2; ground.position.y = -0.7; ground.receiveShadow = true;
      scene.add(ground);
      box.castShadow = ball.castShadow = true; box.receiveShadow = ball.receiveShadow = true;
      sun.castShadow = true;
      sun.shadow.mapSize.set(1024, 1024);
      Object.assign(sun.shadow.camera, {left: -3, right: 3, top: 3, bottom: -3, near: 0.5, far: 20});
      camera.position.set(0, 1.6, 3.4); camera.lookAt(0, -0.2, 0);
    }
    update = t => { box.rotation.y = t * 0.001; };
  } else if (mode === 4) {
    scene.background = new THREE.Color(0x303030);
    const tex = pattern();
    tex.flipY = !!opts.flipY;
    tex.needsUpdate = true;
    left = new THREE.Mesh(new THREE.PlaneGeometry(1.6, 1.6), new THREE.MeshBasicMaterial({map: tex}));
    left.position.x = -0.9;
    // render-to-texture: a rotated box drawn into a target, then shown on the right plane
    const rt = new THREE.WebGLRenderTarget(256, 256);
    const rtScene = new THREE.Scene(); rtScene.background = new THREE.Color(0x2040a0);
    const rtCam = new THREE.PerspectiveCamera(50, 1, 0.1, 10); rtCam.position.z = 3;
    const rtBox = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshBasicMaterial({color: 0xffcc00}));
    rtBox.position.set(0.5, 0.5, 0); rtBox.rotation.set(0.4, 0.6, 0);
    const marker = new THREE.Mesh(new THREE.PlaneGeometry(0.4, 0.4), new THREE.MeshBasicMaterial({color: 0xff2020}));
    marker.position.set(-0.8, -0.8, 0);
    rtScene.add(rtBox, marker);
    const right = new THREE.Mesh(new THREE.PlaneGeometry(1.6, 1.6), new THREE.MeshBasicMaterial({map: rt.texture}));
    right.position.x = 0.9;
    scene.add(left, right);
    extra.push(() => { renderer.setRenderTarget(rt); renderer.render(rtScene, rtCam); renderer.setRenderTarget(null); });
    update = t => { rtBox.rotation.y = 0.6 + t * 0.0005; };
  } else if (mode === 5) {
    scene.background = new THREE.Color(0x101820);
    camera.position.set(0, 0, 4);
    const inst = new THREE.InstancedMesh(new THREE.BoxGeometry(0.01, 0.01, 0.01), new THREE.MeshBasicMaterial({color: 0x44bb88}), N5);
    inst.instanceMatrix.array = opts.matrices;
    inst.frustumCulled = false;
    scene.add(inst);
    update = (t, frame) => { if (opts.fill) opts.fill(frame); inst.instanceMatrix.needsUpdate = true; };
  }
  return {
    renderer, scene, camera, left, pattern,
    render(t, frame) { update(t, frame); for (const e of extra) e(); renderer.render(scene, camera); },
  };
}
