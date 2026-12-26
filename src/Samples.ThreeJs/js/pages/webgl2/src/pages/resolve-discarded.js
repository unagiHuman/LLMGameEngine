import {g, R, G, B, clear, px, check, target} from '../common.js';
// A target given up by invalidateFramebuffer has no image until it is written again. What is copied or resolved into it must arrive (three.js: every frame of a multisampled target).
const rb = (n, f) => { const b = g.createRenderbuffer(); g.bindRenderbuffer(g.RENDERBUFFER, b); g.renderbufferStorageMultisample(g.RENDERBUFFER, n, f, 4, 4); return b; };
const both = [g.COLOR_ATTACHMENT0, g.DEPTH_ATTACHMENT], bits = g.COLOR_BUFFER_BIT | g.DEPTH_BUFFER_BIT;
for (const samples of [4, 0]) {
  const dst = target(); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_ATTACHMENT, g.RENDERBUFFER, rb(0, g.DEPTH_COMPONENT24));
  const src = g.createFramebuffer(); g.bindFramebuffer(g.FRAMEBUFFER, src);
  g.framebufferRenderbuffer(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.RENDERBUFFER, rb(samples, g.RGBA8)); g.framebufferRenderbuffer(g.FRAMEBUFFER, g.DEPTH_ATTACHMENT, g.RENDERBUFFER, rb(samples, g.DEPTH_COMPONENT24));
  const copy = (colour, what) => {
    g.bindFramebuffer(g.FRAMEBUFFER, src); clear(colour); g.clear(g.DEPTH_BUFFER_BIT);
    g.bindFramebuffer(g.READ_FRAMEBUFFER, src); g.bindFramebuffer(g.DRAW_FRAMEBUFFER, dst.f); g.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, what, g.NEAREST);
    g.invalidateFramebuffer(g.READ_FRAMEBUFFER, both); g.bindFramebuffer(g.FRAMEBUFFER, dst.f);
  };
  const giveUp = () => { g.bindFramebuffer(g.FRAMEBUFFER, dst.f); g.invalidateFramebuffer(g.FRAMEBUFFER, both); };
  for (const [turn, colour] of [R, G, B].entries()) { copy(colour, bits); check(`samples ${samples} turn ${turn}`, [px(0, 0), px(3, 3)], [colour, colour]); giveUp(); }
  copy(G, g.COLOR_BUFFER_BIT); check(`samples ${samples} colour only`, [px(0, 0), px(3, 3)], [G, G]);
  // Only the left half is written; the rest of a target given up is undefined, so nothing is asked of it.
  giveUp(); g.bindFramebuffer(g.FRAMEBUFFER, src); clear(B); g.bindFramebuffer(g.DRAW_FRAMEBUFFER, dst.f); g.enable(g.SCISSOR_TEST); g.scissor(0, 0, 2, 4);
  g.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, g.COLOR_BUFFER_BIT, g.NEAREST); g.disable(g.SCISSOR_TEST); g.bindFramebuffer(g.FRAMEBUFFER, dst.f); check(`samples ${samples} left half`, [px(0, 0), px(1, 3)], [B, B]);
}
g.bindFramebuffer(g.FRAMEBUFFER, null);
