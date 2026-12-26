import {g, R, clear, px, check, target, program, draw} from '../common.js';
target();
const rb=g.createRenderbuffer();g.bindRenderbuffer(g.RENDERBUFFER,rb);
g.renderbufferStorage(g.RENDERBUFFER,g.DEPTH_COMPONENT16,4,4);
g.framebufferRenderbuffer(g.FRAMEBUFFER,g.DEPTH_ATTACHMENT,g.RENDERBUFFER,rb);
program();g.enable(g.DEPTH_TEST);g.depthFunc(g.LESS);
for(let i=0;i<2;i++){
  clear(R);g.clearDepth(0);g.clear(g.DEPTH_BUFFER_BIT);
  // There is no stencil attachment. The existing depth 0 must survive.
  g.invalidateFramebuffer(g.FRAMEBUFFER,[g.STENCIL_ATTACHMENT]);
  draw();check('z 0.5 fails LESS at '+i,px(),R);
}
