import {g, R, G, B, clear, px, check, target, program, draw} from '../common.js';
// Depth of a multisampled target, resolved inside the scissor rectangle only: left half 0, right half stays 1.
const rb = (n, f) => { const b = g.createRenderbuffer(); g.bindRenderbuffer(g.RENDERBUFFER, b); g.renderbufferStorageMultisample(g.RENDERBUFFER, n, f, 4, 4); return b; };
const depth = b => g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_STENCIL_ATTACHMENT, g.RENDERBUFFER, b), all = g.COLOR_BUFFER_BIT | g.DEPTH_BUFFER_BIT | g.STENCIL_BUFFER_BIT;
const dst = target(); depth(rb(0, g.DEPTH24_STENCIL8)); g.clearDepth(1); g.clearStencil(3); clear(R); g.clear(all);
const ms = g.createFramebuffer(); g.bindFramebuffer(g.FRAMEBUFFER, ms); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.RENDERBUFFER, rb(4, g.RGBA8)); depth(rb(4, g.DEPTH24_STENCIL8)); g.clearDepth(0); g.clearStencil(5); clear(B); g.clear(all);
g.bindFramebuffer(g.DRAW_FRAMEBUFFER, dst.f); g.enable(g.SCISSOR_TEST); g.scissor(0, 0, 2, 4); g.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, all, g.NEAREST); g.disable(g.SCISSOR_TEST); g.bindFramebuffer(g.FRAMEBUFFER, dst.f);
check('colour', [px(0), px(3)], [B, R]);
program(); g.enable(g.DEPTH_TEST); draw(); check('depth', [px(0), px(3)], [B, G]);
g.disable(g.DEPTH_TEST); g.enable(g.STENCIL_TEST); g.stencilFunc(g.EQUAL, 5, 255); draw(); clear(R); draw(); check('stencil', [px(0), px(3)], [G, R]); g.disable(g.STENCIL_TEST);
// A multisampled target into a layer of a 3D image; then a draw on part of that layer.
const t = g.createTexture(); g.bindTexture(g.TEXTURE_3D, t); g.texStorage3D(g.TEXTURE_3D, 2, g.RGBA8, 4, 4, 4);
const v = g.createFramebuffer(), at = (level, z) => { g.bindFramebuffer(g.FRAMEBUFFER, v); g.framebufferTextureLayer(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, t, level, z); };
at(0, 0); clear(R); at(1, 1); clear(G); at(0, 2); g.bindFramebuffer(g.READ_FRAMEBUFFER, ms); g.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, g.COLOR_BUFFER_BIT, g.NEAREST);
g.bindFramebuffer(g.FRAMEBUFFER, v); g.enable(g.SCISSOR_TEST); g.scissor(2, 0, 2, 4); draw(); g.disable(g.SCISSOR_TEST); check('layer 2', [px(0), px(3)], [B, G]);
at(0, 0); check('layer 0', px(), R); at(1, 1); check('level 1', px(), G); g.bindFramebuffer(g.FRAMEBUFFER, null);
g.texParameteri(g.TEXTURE_3D, g.TEXTURE_MIN_FILTER, g.NEAREST_MIPMAP_NEAREST);
program('uniform highp sampler3D u;out vec4 o;void main(){o=gl_FragCoord.x<2.?texelFetch(u,ivec3(0,0,2),0):texelFetch(u,ivec3(0,0,1),1);}'); draw(); check('sampled', [px(0), px(3)], [B, G]);
