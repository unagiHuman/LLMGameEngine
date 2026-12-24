// A scene drawn with fewer pixels and made large from the frames before it (AMD FSR 2, 'engine/motion'). Where the engine has no
// such thing (a browser, a Mac) the scene is drawn at full size with antialiasing.
import * as THREE from 'three';
import {motionOf, upscalerOf} from 'engine/motion';

export class Picture {
  // scale: 0.5 to 1, the part of the width and height that is drawn.
  constructor(renderer, {scale = 0.67, sharpness = 0.5} = {}) {
    const small = {type: THREE.HalfFloatType, depthTexture: new THREE.DepthTexture(1, 1, THREE.UnsignedIntType)};
    this.renderer = renderer; this.scale = scale; this.sharpness = sharpness;
    this.target = new THREE.WebGLRenderTarget(1, 1, small);
    this.motion = motionOf(renderer, this.target);
    this.up = upscalerOf(renderer, this.target, this.motion);
    if (!this.up) this.scale = 1, this.target.samples = 4;
    // To the screen: three.js applies renderer.toneMapping and sRGB here, not in the target.
    this.screen = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.MeshBasicMaterial({map: (this.up ?? this.target).texture, depthTest: false, depthWrite: false, fog: false}));
    this.page = new THREE.Scene().add(this.screen); this.flat = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
    this.size = new THREE.Vector2(); this.cut = true;
  }
  // After a jump of the camera to another place: the frames before are of no use.
  reset() { this.cut = true; }
  render(scene, camera, seconds) {
    const {renderer, target, motion, up, size} = this;
    renderer.getDrawingBufferSize(size);
    const w = Math.max(1, Math.round(size.x * this.scale)), h = Math.max(1, Math.round(size.y * this.scale));
    if (target.width !== w || target.height !== h) { target.setSize(w, h); this.cut = true; }
    if (up && (up.target.width !== size.x || up.target.height !== size.y)) up.setSize(size.x, size.y);
    if (up) { motion.begin(); up.jitter(camera); }
    renderer.setRenderTarget(target); renderer.render(scene, camera);
    if (up) { up.unjitter(camera); up.run(camera, seconds, {sharpness: this.sharpness, reset: this.cut}); this.cut = false; }
    renderer.setRenderTarget(null); renderer.render(this.page, this.flat);
  }
}
