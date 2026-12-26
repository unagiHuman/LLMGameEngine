// Giving up the contents of render targets that the next frame draws again anyway. On the engine other targets then use their
// memory until they are drawn into; in a browser it is the WebGL2 call gl.invalidateFramebuffer, which phones use to save work.
//
//   import {discardTarget} from '../js/engine/targets.js';
//   renderer.setRenderTarget(reflection); renderer.render(scene, mirrorCamera);
//   discardTarget(renderer, reflection, {keepTextures: true}); // drawn and resolved: only its textures are read from now on
//   ... the passes that read reflection.texture ...
//   discardTarget(renderer, reflection);                       // after the last of them
//   discardTarget(renderer, null);                             // the canvas's depth, after the frame's last draw to it
//
// Only for a target that is cleared, or drawn over whole, before it is read again. A shadow map or mirror that is not redrawn
// every frame, the previous frame of an effect, and a target drawn by several render() calls that is not finished yet must stay.
//
// What is read of a target after that is nothing to rely on: the engine gives zeros and names it (WEBGL2_DISCARDED_TARGET_READ), a
// browser gives what its driver left there and says nothing. Array and 3D targets are left as they are.
//
// Docs: js-backend.md, "Render targets that share memory".

const lists = new Map(); // the lists of attachments, one per kind of target

/**
 * @param {import('three').WebGLRenderer} renderer
 * @param {import('three').WebGLRenderTarget | null} target null: the canvas (its depth and stencil; its colour is shown)
 * @param {{keepTextures?: boolean}} [options] keepTextures: give up only the multisampled buffers and the depth buffer, not
 *   target.textures and target.depthTexture
 */
export function discardTarget(renderer, target, {keepTextures = false} = {}) {
  const gl = renderer.getContext();
  const drawn = target ? renderer.properties.get(target) : null;
  if (target && !drawn.__webglFramebuffer) return; // never drawn into
  if (target?.textures.some(t => t.isDataArrayTexture || t.isData3DTexture || t.isArrayTexture)) return; // one framebuffer goes round their layers: nothing says which are done with
  let before; // asked for only when there is something to give up: some browsers answer slowly
  const give = (framebuffer, colours, depth) => {
    const key = (framebuffer ? 0 : 1) | (depth ? target?.stencilBuffer ? 4 : 2 : 0) | colours << 3;
    let list = lists.get(key);
    if (!list) {
      list = framebuffer ? Array.from({length: colours}, (_, k) => gl.COLOR_ATTACHMENT0 + k) : [gl.DEPTH, gl.STENCIL];
      if (framebuffer && depth) list.push(target.stencilBuffer ? gl.DEPTH_STENCIL_ATTACHMENT : gl.DEPTH_ATTACHMENT);
      lists.set(key, list);
    }
    if (!list.length) return;
    if (before === undefined) before = gl.getParameter(gl.READ_FRAMEBUFFER_BINDING);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, framebuffer);
    gl.invalidateFramebuffer(gl.READ_FRAMEBUFFER, list);
  };
  if (!target) give(null, 0, true);
  else {
    const count = target.textures.length, samples = drawn.__webglMultisampledFramebuffer;
    if (samples) give(samples, count, target.depthBuffer);
    // The framebuffer three.js reads from: the textures, and the depth texture or buffer. A cube target (a list) stays.
    if (!Array.isArray(drawn.__webglFramebuffer)) give(drawn.__webglFramebuffer, keepTextures ? 0 : count, target.depthBuffer && !(keepTextures && target.depthTexture));
  }
  if (before !== undefined) gl.bindFramebuffer(gl.READ_FRAMEBUFFER, before);
}
