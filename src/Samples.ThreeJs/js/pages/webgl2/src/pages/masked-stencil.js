import {g, R, G, B, check, px, target, program, draw, clear} from '../common.js';
target(); const rb = g.createRenderbuffer(); g.bindRenderbuffer(g.RENDERBUFFER, rb); g.renderbufferStorage(g.RENDERBUFFER, g.DEPTH24_STENCIL8, 4, 4); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_STENCIL_ATTACHMENT, g.RENDERBUFFER, rb);
clear(R); g.clearStencil(0xF0); g.clear(g.STENCIL_BUFFER_BIT); g.stencilMask(0x0F); g.clearStencil(0xA5); g.clear(g.STENCIL_BUFFER_BIT | g.DEPTH_BUFFER_BIT); g.stencilMask(0xFF);
g.enable(g.STENCIL_TEST); g.stencilFunc(g.EQUAL, 0xF5, 0xFF); program(); draw(); check('half of the bits', px(), G); g.disable(g.STENCIL_TEST);
g.enable(g.SCISSOR_TEST); g.scissor(0, 0, 2, 4); g.colorMask(true, false, true, true); clear(B); g.colorMask(true, true, true, true); g.disable(g.SCISSOR_TEST); check('colours under a mask, inside the scissor', [px(0, 0), px(3, 0)], [[0, 255, 255, 255], G]);
draw(); check('a draw after it', px(0, 0), G);
