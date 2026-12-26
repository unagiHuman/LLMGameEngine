import {g, R, clear, px, check, target, program, draw} from '../common.js';
target();
const rb=g.createRenderbuffer();g.bindRenderbuffer(g.RENDERBUFFER,rb);
g.renderbufferStorage(g.RENDERBUFFER,g.DEPTH24_STENCIL8,4,4);
g.framebufferRenderbuffer(g.FRAMEBUFFER,g.DEPTH_STENCIL_ATTACHMENT,g.RENDERBUFFER,rb);
clear(R);g.clearStencil(0);g.clear(g.STENCIL_BUFFER_BIT);
g.enable(g.STENCIL_TEST);g.stencilFunc(g.NEVER,0,255);g.stencilOp(g.KEEP,g.KEEP,g.KEEP);
program();draw();check('NEVER keeps red',px(),R);
