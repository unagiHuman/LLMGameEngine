// A canvas with antialias: what is read from it is the average of its samples; it stays drawable after it was read.
const c = document.getElementById('c'); c.width = c.height = 64; const g = c.getContext('webgl2', {antialias: true, stencil: true, preserveDrawingBuffer: true}); g.viewport(0, 0, c.width, c.height);
const check = (label, value, want) => console.log('antialias ' + label + ' ' + (JSON.stringify(value) === JSON.stringify(want) ? 'OK' : 'DIFF') + ' expected ' + JSON.stringify(want) + ' got ' + JSON.stringify(value));
const R = [255, 0, 0, 255], G = [0, 255, 0, 255], B = [0, 0, 255, 255], px = (x, y) => { const a = new Uint8Array(4); g.readPixels(x, y, 1, 1, g.RGBA, g.UNSIGNED_BYTE, a); return [...a]; };
const clear = (v, x, y, w, h) => { if (w) { g.enable(g.SCISSOR_TEST); g.scissor(x, y, w, h); } g.clearColor(...v.map(k => k / 255)); g.clear(g.COLOR_BUFFER_BIT); g.disable(g.SCISSOR_TEST); };
const program = g.createProgram(); for (const [kind, text] of [[g.VERTEX_SHADER, 'uniform vec4 r; uniform float z; void main(){vec2 p=vec2(gl_VertexID&1,gl_VertexID>>1); gl_Position=vec4(mix(r.xy,r.zw,p),z,1.);}'], [g.FRAGMENT_SHADER, 'uniform vec4 k; out vec4 o; void main(){o=k;}']]) { const s = g.createShader(kind); g.shaderSource(s, '#version 300 es\nprecision highp float;\n' + text); g.compileShader(s); g.attachShader(program, s); } g.linkProgram(program); g.useProgram(program); const at = n => g.getUniformLocation(program, n);
// A rectangle in pixels of a w x h target.
const rect = (x0, y0, x1, y1, k, z = 0, w = c.width, h = c.height) => { g.uniform4f(at('r'), x0 / w * 2 - 1, y0 / h * 2 - 1, x1 / w * 2 - 1, y1 / h * 2 - 1); g.uniform1f(at('z'), z); g.uniform4f(at('k'), ...k.map(v => v / 255)); g.drawArrays(g.TRIANGLE_STRIP, 0, 4); };
const half = v => v > 118 && v < 138, target = (w, h, depth) => { const f = g.createFramebuffer(), t = g.createTexture(); g.bindTexture(g.TEXTURE_2D, t); g.texStorage2D(g.TEXTURE_2D, 1, g.RGBA8, w, h); g.bindFramebuffer(g.FRAMEBUFFER, f); g.framebufferTexture2D(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, t, 0); if (depth) { const b = g.createRenderbuffer(); g.bindRenderbuffer(g.RENDERBUFFER, b); g.renderbufferStorage(g.RENDERBUFFER, g.DEPTH24_STENCIL8, w, h); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_STENCIL_ATTACHMENT, g.RENDERBUFFER, b); } return {f, t}; };

check('attributes', g.getContextAttributes().antialias, true); check('samples', [g.getParameter(g.SAMPLES) >= 4, g.getParameter(g.SAMPLE_BUFFERS)], [true, 1]);
clear(R); rect(0, 0, 10.5, 40, G); check('an edge through a pixel', [px(9, 3), half(px(10, 3)[0]), half(px(10, 3)[1]), px(11, 3), px(3, 41)], [G, true, true, R, R]);
rect(20, 0, 30, 8, B); check('drawn on after a read', [px(25, 2), px(9, 3), px(25, 9)], [B, G, R]);
const w = c.width, h = c.height, one = target(w, h); check('samples of a texture', [g.getParameter(g.SAMPLES), g.getParameter(g.SAMPLE_BUFFERS)], [0, 0]); clear(B);
g.bindFramebuffer(g.READ_FRAMEBUFFER, null); g.copyTexSubImage2D(g.TEXTURE_2D, 0, 0, 0, 0, 0, w, h); g.bindFramebuffer(g.FRAMEBUFFER, one.f); check('copyTexSubImage2D', [px(9, 3), half(px(10, 3)[0]), px(3, 41), px(25, 2)], [G, true, R, B]);
clear([0, 0, 0, 0]); g.bindFramebuffer(g.READ_FRAMEBUFFER, null); g.blitFramebuffer(0, 0, w, h, 0, 0, w, h, g.COLOR_BUFFER_BIT, g.NEAREST); g.bindFramebuffer(g.FRAMEBUFFER, one.f); check('blitFramebuffer from it', [px(9, 3), half(px(10, 3)[0]), px(3, 41), px(25, 2)], [G, true, R, B]);
// Read the untouched canvas depth between giving up its colour and the next draw on it.
const two = target(w, h, true); clear(R); g.clearDepth(.25); g.clear(g.DEPTH_BUFFER_BIT);
g.bindFramebuffer(g.READ_FRAMEBUFFER, null); g.invalidateFramebuffer(g.READ_FRAMEBUFFER, [g.COLOR]);
g.blitFramebuffer(0, 0, w, h, 0, 0, w, h, g.DEPTH_BUFFER_BIT, g.NEAREST);
g.bindFramebuffer(g.FRAMEBUFFER, two.f); g.enable(g.DEPTH_TEST); rect(0, 0, w, h, G); check('read initial depth after colour discard', px(3, 3), G);
// Colour and depth together: the lower half of the canvas is near.
g.bindFramebuffer(g.FRAMEBUFFER, null); g.clearDepth(1); g.clear(g.DEPTH_BUFFER_BIT); clear(R); rect(0, 0, w, h / 2, G, -.5);
g.bindFramebuffer(g.FRAMEBUFFER, two.f); clear(B); g.bindFramebuffer(g.READ_FRAMEBUFFER, null); while (g.getError()); g.blitFramebuffer(0, 0, w, h, 0, 0, w, h, g.COLOR_BUFFER_BIT | g.DEPTH_BUFFER_BIT, g.NEAREST); g.bindFramebuffer(g.FRAMEBUFFER, two.f); check('colour with depth', [px(5, 5), px(5, h - 5)], [G, R]); rect(0, 0, w, h, B, 0); check('its depth', [px(5, 5), px(5, h - 5)], [G, B]); g.disable(g.DEPTH_TEST);
// Into it: an error in WebGL2, nothing happens.
g.bindFramebuffer(g.DRAW_FRAMEBUFFER, null); clear(R); g.bindFramebuffer(g.READ_FRAMEBUFFER, one.f); g.blitFramebuffer(0, 0, w, h, 0, 0, w, h, g.COLOR_BUFFER_BIT, g.NEAREST); g.bindFramebuffer(g.FRAMEBUFFER, null); check('blitFramebuffer into it', px(9, 3), R);
g.invalidateFramebuffer(g.FRAMEBUFFER, [g.DEPTH, g.STENCIL]); rect(0, 0, 10.5, 40, G); check('after invalidateFramebuffer', [px(3, 3), half(px(10, 3)[1])], [G, true]);
c.width = 200; c.height = 100; g.viewport(0, 0, 200, 100); check('a new size is empty', px(3, 3), [0, 0, 0, 0]); clear(R); rect(0, 0, 10.5, 40, G); check('and drawn', [px(3, 3), half(px(10, 3)[0]), px(3, 41), px(199, 99)], [G, true, R, R]);
// A fullscreen effect gives up only the canvas colour. Depth starts at 1, then must keep what was drawn or cleared.
const replaceColour = () => { g.invalidateFramebuffer(g.DRAW_FRAMEBUFFER, [g.COLOR]); clear(R); };
const fill = k => rect(0, 0, c.width, c.height, k, 0, c.width, c.height);
replaceColour(); g.enable(g.DEPTH_TEST); fill(G); check('initial depth after colour discard', px(3, 3), G);
replaceColour(); fill(B); check('drawn depth after colour discard', px(3, 3), R);
c.width = 128; g.viewport(0, 0, c.width, c.height); g.clearDepth(.25); g.clear(g.DEPTH_BUFFER_BIT);
replaceColour(); fill(B); check('cleared depth after colour discard', px(3, 3), R);
c.width = 100; g.viewport(0, 0, c.width, c.height); g.disable(g.DEPTH_TEST); g.enable(g.STENCIL_TEST);
g.clearBufferiv(g.STENCIL, 0, new Int32Array([3])); g.stencilFunc(g.EQUAL, 3, 255);
replaceColour(); fill(B); check('stencil after colour discard', px(3, 3), B);
globalThis.__done = true;
