import {g, R, G, clear, px, check, target} from '../common.js';
const dst=target();clear(R);
function blit(src,label) {
  g.bindFramebuffer(g.READ_FRAMEBUFFER,src);
  g.bindFramebuffer(g.DRAW_FRAMEBUFFER,dst.f);
  g.enable(g.SCISSOR_TEST);g.scissor(0,0,2,4);
  g.blitFramebuffer(0,0,4,4,0,0,4,4,g.COLOR_BUFFER_BIT,g.NEAREST);
  g.disable(g.SCISSOR_TEST);g.bindFramebuffer(g.FRAMEBUFFER,dst.f);
  check(label,[px(0),px(3)],[G,R]);
}
const src=target();clear(G);blit(src.f,'copy');
clear(R);
const ms=g.createFramebuffer();g.bindFramebuffer(g.FRAMEBUFFER,ms);
const rb=g.createRenderbuffer();g.bindRenderbuffer(g.RENDERBUFFER,rb);
g.renderbufferStorageMultisample(g.RENDERBUFFER,4,g.RGBA8,4,4);
g.framebufferRenderbuffer(g.FRAMEBUFFER,g.COLOR_ATTACHMENT0,g.RENDERBUFFER,
  rb);
clear(G);blit(ms,'4x resolve');
