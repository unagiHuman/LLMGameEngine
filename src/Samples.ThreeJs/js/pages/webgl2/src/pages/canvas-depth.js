// Depth copied from a canvas without antialias keeps its direction.
import {c, g, R, G, B, px, check} from '../common.js';
c.width = c.height = 32; g.viewport(0, 0, 32, 32); const clear = (v, y, h, z) => { g.scissor(0, y, 32, h); g.clearColor(...v.map(k => k / 255)); g.clearDepth(z); g.clear(g.COLOR_BUFFER_BIT | g.DEPTH_BUFFER_BIT); };
g.enable(g.SCISSOR_TEST); g.enable(g.DEPTH_TEST); clear(R, 0, 32, 1); clear(G, 0, 16, .2);
const f = g.createFramebuffer(), t = g.createTexture(), b = g.createRenderbuffer(); g.bindTexture(g.TEXTURE_2D, t); g.texStorage2D(g.TEXTURE_2D, 1, g.RGBA8, 32, 32); g.bindRenderbuffer(g.RENDERBUFFER, b); g.renderbufferStorage(g.RENDERBUFFER, g.DEPTH24_STENCIL8, 32, 32); g.bindFramebuffer(g.FRAMEBUFFER, f); g.framebufferTexture2D(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, t, 0); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_STENCIL_ATTACHMENT, g.RENDERBUFFER, b);
clear(B, 0, 32, 1); g.bindFramebuffer(g.READ_FRAMEBUFFER, null); g.blitFramebuffer(0, 0, 32, 32, 0, 0, 32, 32, g.COLOR_BUFFER_BIT, g.NEAREST); while (g.getError()); g.blitFramebuffer(0, 0, 32, 32, 0, 0, 32, 32, g.DEPTH_BUFFER_BIT, g.NEAREST); const error = g.getError();
const p = g.createProgram(); for (const [kind, text] of [[g.VERTEX_SHADER, 'void main(){gl_Position=vec4(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.,0.,1.);}'], [g.FRAGMENT_SHADER, 'out vec4 o;void main(){o=vec4(0,0,1,1);}']]) { const s = g.createShader(kind); g.shaderSource(s, '#version 300 es\nprecision highp float;\n' + text); g.compileShader(s); g.attachShader(p, s); } g.linkProgram(p); g.useProgram(p);
g.bindFramebuffer(g.FRAMEBUFFER, f); g.drawArrays(g.TRIANGLES, 0, 3);
if (error) console.log('canvas-depth this canvas has another depth format OK'); else check('the lower half is near', [px(3, 3), px(3, 28)], [G, B]);
globalThis.__done = true;
