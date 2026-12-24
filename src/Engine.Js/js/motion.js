// 'engine/motion': how far every pixel of a three.js scene moved since the last frame, made by the engine from the page's own
// shaders. Materials, meshes and compute stay as they are: whatever moves the vertices is in it (matrices, bones, instances, time
// in a node or uniform, buffers a compute kernel fills). Not in it: what only changes colour in place (a flowing texture, a moving
// shadow) and transparent materials; there the motion is that of the opaque surface behind. Morph targets count as standing still.
// For three.js' WebGLRenderer and for WebGPURenderer({forceWebGL: true}).
//   import {motionOf} from 'engine/motion';
//   const motion = motionOf(renderer, target);   // target: a THREE.RenderTarget with one texture and samples 0
//   every frame: motion.begin(); renderer.setRenderTarget(target); renderer.render(scene, camera);
//   motion.texture: RG half float, in texture coordinates, y down as uv() of a full-screen pass: the point was at uv() + motion. x > 50: nothing drawn.
// motion.still(mesh): counts as standing still in the world, only the camera moves. For a mesh whose vertices or instances stand for
// other places in every frame: a patch of ground that follows the player in steps, plants chosen anew every frame.
// Null where there is no such thing (a browser, a Mac): the page goes on without it.

// The GL objects behind three.js' targets and textures.
function glOf(renderer) {
  if (renderer.isWebGLRenderer) {
    const of = renderer.properties;
    return {gl: renderer.getContext(), classic: true, texture: t => of.get(t).__webglTexture, framebuffer: t => of.get(t).__webglFramebuffer};
  }
  const of = renderer.backend;
  return {gl: of?.gl, classic: false, texture: t => of.get(t).textureGPU, framebuffer: t => Object.values(of.get(t).framebuffers ?? {})[0]};
}

const HALF = 1016, NEAREST = 1003, LINEAR = 1006, RG = 1030;

export function motionOf(renderer, target) {
  const on = glOf(renderer), ext = on.gl?.getExtension?.('ENGINE_motion');
  if (!ext) return null;
  if (target.samples > 0 || target.textures.length !== 1) throw Error('JS_MOTION_TARGET: motionOf needs a RenderTarget with one texture and samples 0');
  const to = new target.constructor(target.width, target.height, {type: HALF, format: RG, depthBuffer: false, minFilter: NEAREST, magFilter: NEAREST});
  to.texture.name = 'motion';
  if (on.classic && !renderer.renderBufferDirect.motion) {
    // Which object a draw belongs to: WebGLRenderer has no buffer of its own for each.
    const draw = renderer.renderBufferDirect;
    renderer.renderBufferDirect = function (camera, scene, geometry, material, object, group) { ext.object(object.id); draw.call(this, camera, scene, geometry, material, object, group); ext.object(0); };
    renderer.renderBufferDirect.motion = true;
  }
  return {
    texture: to.texture, target: to, stats: () => ext.stats(),
    begin() {
      if (to.width !== target.width || to.height !== target.height) to.setSize(target.width, target.height);
      const before = renderer.getRenderTarget();
      // three.js makes a target's GL objects at its first use
      for (const t of [to, target]) { renderer.setRenderTarget(t); renderer.clear(); }
      renderer.setRenderTarget(before);
      ext.frame(on.framebuffer(target), on.texture(to.texture));
    },
    still(mesh) {
      const {onBeforeRender: before, onAfterRender: after} = mesh;
      mesh.onBeforeRender = function (...a) { ext.still(true); before.apply(this, a); }; mesh.onAfterRender = function (...a) { after.apply(this, a); ext.still(false); };
    },
    end() { const fb = on.framebuffer(target); if (fb) ext.frame(fb, null); },
    dispose() { this.end(); to.dispose(); },
  };
}

// A picture drawn small, made large and smooth from the frames before it (AMD FSR 2.2). In place of antialiasing.
//   const up = upscalerOf(renderer, target, motion);           // target: HDR colour before tone mapping, with a depthTexture
//   on a resize: up.setSize(width, height);                    // of up.texture, the picture it makes (HDR, for bloom and tone mapping)
//   every frame: motion.begin(); up.jitter(camera); renderer.setRenderTarget(target); renderer.render(scene, camera); up.unjitter(camera);
//                up.run(camera, seconds, {sharpness: 0..1, reset: true after a cut});
// Null where there is no such thing (a browser, a Mac): draw at full size then. Transparent things that move leave a trail, and so
// do crowds of thin fast ones. Example: examples/js-upscale.
export function upscalerOf(renderer, target, motion) {
  const on = glOf(renderer), ext = motion && on.gl?.getExtension?.('ENGINE_upscale');
  if (!ext) return null;
  if (!target.depthTexture || target.texture.type !== HALF) throw Error('JS_UPSCALE_TARGET: upscalerOf needs a HalfFloat RenderTarget with a depthTexture');
  if (renderer.logarithmicDepthBuffer || renderer.capabilities?.logarithmicDepthBuffer) throw Error('JS_UPSCALE_DEPTH: upscalerOf does not read a logarithmic depth buffer');
  const out = new target.constructor(target.width, target.height, {type: HALF, depthBuffer: false, minFilter: LINEAR, magFilter: LINEAR});
  out.texture.name = 'upscaled';
  const halton = (i, b) => { let f = 1, r = 0; while (i > 0) { f /= b; r += f * (i % b); i = Math.floor(i / b); } return r; };
  const plain = camera => { if (!camera.isPerspectiveCamera) throw Error('JS_UPSCALE_CAMERA: upscalerOf needs a PerspectiveCamera'); return camera.projectionMatrix.clone(); };
  let index = 0, x = 0, y = 0, straight = null, inverse = null, before = null, madeFor = 0; const numbers = new Float32Array(7);
  ext.link();
  return {
    texture: out.texture, target: out,
    setSize(w, h) { out.setSize(w, h); },
    jitter(camera) {
      const phases = Math.max(1, Math.floor(8 * (out.width / target.width) ** 2)); index = (index + 1) % phases;
      x = halton(index + 1, 2) - 0.5; y = halton(index + 1, 3) - 0.5;
      straight = plain(camera); inverse = camera.projectionMatrixInverse.clone();
      const e = camera.projectionMatrix.elements; e[8] -= 2 * x / target.width; e[9] -= 2 * y / target.height;
      camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert();
    },
    unjitter(camera) { camera.projectionMatrix.copy(straight); camera.projectionMatrixInverse.copy(inverse); },
    run(camera, seconds, {sharpness = 0.8, reset = false} = {}) {
      // what is infinitely far away only turns: the last frame's place on the screen of this frame's direction
      const turn = camera.matrixWorldInverse.clone().setPosition(0, 0, 0).premultiply(camera.projectionMatrix), far = turn.clone().invert().premultiply(before ?? turn); before = turn;
      if (!on.texture(out.texture) || madeFor !== out.width * 65536 + out.height) { const was = renderer.getRenderTarget(); renderer.setRenderTarget(out); renderer.clear(); renderer.setRenderTarget(was); madeFor = out.width * 65536 + out.height; }
      numbers.set([x, y, camera.near, camera.far, 2 * Math.atan(1 / camera.projectionMatrix.elements[5]), seconds * 1000, sharpness]);
      ext.run(on.texture(target.texture), on.texture(target.depthTexture), on.texture(motion.texture), on.texture(out.texture), numbers, reset, far.elements);
    },
    dispose() { out.dispose(); },
  };
}
